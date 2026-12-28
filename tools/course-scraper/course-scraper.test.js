// Testes do course-scraper.js:  npm test  (nesta pasta)  ou  node --test tools/course-scraper/course-scraper.test.js
//
// Os testes de ponta a ponta sobem dois servidores locais (curso + player em outra origem, que só serve a
// playlist com o Referer do player, como a Bunny) e só rodam se o playwright-core estiver instalado e houver um
// Chromium: COURSE_SCRAPER_CHROMIUM aponta um executável; sem ele, usa o Chrome instalado (channel "chrome").
"use strict";

const { spawn } = require("node:child_process");
const test = require("node:test");
const assert = require("node:assert/strict");
const fs = require("node:fs");
const http = require("node:http");
const os = require("node:os");
const path = require("node:path");
const cs = require("./course-scraper.js");
const chromium = process.env.COURSE_SCRAPER_CHROMIUM;

test("mediaKind", () => {
  assert.equal(cs.mediaKind("https://vz-1.b-cdn.net/abc/playlist.m3u8?token=x"), "hls");
  assert.equal(cs.mediaKind("https://cdn.x/a/manifest.mpd"), "dash");
  assert.equal(cs.mediaKind("https://cdn.x/play?id=1", "application/vnd.apple.mpegurl; charset=utf-8"), "hls");
  assert.equal(cs.mediaKind("https://cdn.x/seg1.ts", "application/vnd.apple.mpegurl"), null);
  assert.equal(cs.mediaKind("https://cdn.x/video.mp4"), null);
  assert.equal(cs.mediaKind("https://user:pw@cdn.x/a.m3u8"), null);
  assert.equal(cs.mediaKind("blob:https://x/abc"), null);
});

test("sameMediaPath", () => {
  assert.ok(cs.sameMediaPath("https://a/x/p.m3u8?token=1", "https://a/x/p.m3u8?token=2"));
  assert.ok(!cs.sameMediaPath("https://a/x/p.m3u8", "https://a/y/p.m3u8"));
});

test("playlist mestre e DRM", () => {
  assert.ok(cs.isMasterPlaylist("#EXTM3U\n#EXT-X-STREAM-INF:BANDWIDTH=1\nv.m3u8"));
  assert.ok(!cs.isMasterPlaylist("#EXTM3U\n#EXTINF:4,\nseg.ts"));
  assert.ok(cs.hasDrm('#EXT-X-KEY:METHOD=SAMPLE-AES,URI="skd://x",KEYFORMAT="com.apple.streamingkeydelivery"'));
  assert.ok(!cs.hasDrm('#EXT-X-KEY:METHOD=AES-128,URI="key.bin"'));
});

test("pickHeaders", () => {
  const raw = { referer: "https://iframe.mediadelivery.net/embed/1/2", origin: "https://iframe.mediadelivery.net",
    "user-agent": "UA", authorization: "Bearer x", accept: "*/*" };
  assert.deepEqual(cs.pickHeaders(raw, "a=1"), { Referer: "https://iframe.mediadelivery.net/embed/1/2",
    Origin: "https://iframe.mediadelivery.net", "User-Agent": "UA", Cookie: "a=1" });
  assert.deepEqual(cs.pickHeaders({ referer: "nada", cookie: "a=1\nb" }), {});
});

test("tokenExpiry", () => {
  assert.equal(cs.tokenExpiry("https://a/p.m3u8?token=x&expires=1798000000").getUTCFullYear(), 2026);
  assert.equal(cs.tokenExpiry("https://a/p.m3u8?expires=abc"), null);
});

test("courseFromTitle", () => {
  assert.equal(cs.courseFromTitle("Aula 1 | Formação Node | Rocketseat"), "Formação Node");
  assert.equal(cs.courseFromTitle("Meu curso"), "Meu curso");
});

test("parseRange", () => {
  assert.deepEqual(cs.parseRange(undefined, 3), [0, 1, 2]);
  assert.deepEqual(cs.parseRange("1-2,5,7-", 8), [0, 1, 4, 6, 7]);
  assert.deepEqual(cs.parseRange("-2", 5), [0, 1]);
  assert.throws(() => cs.parseRange("a-b", 5));
});

test("buildManifest deixa de fora aulas sem link e mantém a ordem", () => {
  const m = cs.buildManifest("C", [
    { ordem: 1, titulo: "A", url: "https://x/1.m3u8", tipo: "hls", modulo: "M1", cabecalhos: { Referer: "https://p/" } },
    { ordem: 2, titulo: "B", erro: "x" },
    { ordem: 3, titulo: "C", url: "https://x/3.m3u8", tipo: "hls", expira: "2026" },
  ], "mkv");
  assert.deepEqual(m.aulas.map((a) => a.ordem), [1, 3]);
  assert.equal(m.formato, "mkv");
  assert.ok(!("expira" in m.aulas[1]));
  assert.deepEqual(m.aulas[0].cabecalhos, { Referer: "https://p/" });
});

test("cleanModules: sem subpasta para título genérico ou módulo único", () => {
  const one = cs.cleanModules([{ modulo: "Conteúdo" }, { modulo: "Conteúdo" }]);
  assert.deepEqual(one.map((l) => l.modulo), ["", ""]);
  const single = cs.cleanModules([{ modulo: "Módulo 1" }, { modulo: "Módulo 1" }]);
  assert.deepEqual(single.map((l) => l.modulo), ["", ""]);
  const two = cs.cleanModules([{ modulo: "Módulo 1" }, { modulo: "Conteúdo" }, { modulo: "Módulo 2" }]);
  assert.deepEqual(two.map((l) => l.modulo), ["Módulo 1", "", "Módulo 2"]);
  // Sem subpastas o módulo não se perde: vai em "nivel", para o Studio unir um MP4 por módulo.
  const flat = cs.cleanModules([{ modulo: "A" }, { modulo: "B" }], false);
  assert.deepEqual(flat.map((l) => [l.modulo, l.nivel]), [["", "A"], ["", "B"]]);
  assert.deepEqual(cs.buildManifest("C", [{ ordem: 1, titulo: "x", url: "u", ...flat[0] }]).aulas, [{ ordem: 1, titulo: "x", url: "u", nivel: "A" }]);
});

test("parseCli", () => {
  const o = cs.parseCli(["https://x/aula/1", "--aulas", "2-3", "--tempo", "5", "--navegador", "msedge", "--login"]);
  assert.equal(o.url, "https://x/aula/1");
  assert.equal(o.aulas, "2-3");
  assert.equal(o.tempo, 5);
  assert.equal(o.abas, 3);
  assert.equal(cs.parseCli(["u", "--abas", "1"]).abas, 1);
  for (const bad of ["0", "7", "2.5", "x"]) assert.throws(() => cs.parseCli(["u", "--abas", bad]));
  assert.equal(o.navegador, "msedge");
  assert.ok(o.login);
  assert.throws(() => cs.parseCli([]));
  assert.throws(() => cs.parseCli(["u", "--navegador", "unknown"]));
  for (const browser of ["chrome","msedge","firefox","opera","brave","vivaldi","chromium"]) {
    const opt = cs.parseCli(["https://x", "--navegador", browser, "--navegador-aberto"]);
    assert.equal(opt.navegador, browser);
    assert.equal(opt.navegadorAberto, ["chrome","msedge"].includes(browser));
    assert.equal(opt.perfil, cs.defaultProfile(browser));
  }
  assert.throws(() => cs.parseCli(["https://x", "--navegador", "firefox", "--cdp", "http://localhost:9222"]));
  assert.notEqual(cs.defaultProfile("chrome"), cs.defaultProfile("firefox"));
});

test("browserExecutable locates native browser paths and isolates profiles", () => {
  const root = fs.mkdtempSync(path.join(os.tmpdir(), "studio-native-browser-"));
  try {
    const exe = path.join(root, "opera"); fs.writeFileSync(exe, ""); fs.chmodSync(exe, 0o755);
    assert.equal(cs.browserExecutable("opera", "linux", { PATH: root }), exe);
    assert.equal(cs.browserExecutable("firefox", "linux", { PATH: root }), undefined);
    assert.notEqual(cs.defaultProfile("msedge"), cs.defaultProfile("opera"));
  } finally { fs.rmSync(root, { recursive: true, force: true }); }
});

// ---------------------------------------------------------------- ponta a ponta com servidores locais

const COURSE_HTML = `<!doctype html><html><head><title>Aula | Curso de Teste | Escola</title></head><body>
<main><h1 id="h">Boas-vindas</h1><div id="player"></div><p id="lock"></p></main>
<aside><h3>Conteúdo</h3>
 <section><h4>Módulo 1 - Fundamentos</h4><div class="list">
  <button data-n="1"><span>Boas-vindas</span><span>00:05:10</span></button>
  <button data-n="2"><span>Instalando o ambiente</span><span>00:12:31</span></button>
 </div></section>
 <section><h4>Módulo 2 - Prática</h4><div class="list">
  <button data-n="3"><span>Aula bloqueada</span><span>00:03:00</span></button>
  <button data-n="4"><span>Primeiro projeto</span><span>01:02:03</span></button>
 </div></section>
</aside>
<script>
function open(n, title){
  history.pushState({}, "", "/curso/aula/" + n);
  document.getElementById("h").textContent = title;
  const lock = document.getElementById("lock"), player = document.getElementById("player");
  player.innerHTML = ""; lock.textContent = "";
  if (n === 3) { lock.textContent = "Desbloquear agora"; return; }
  const f = document.createElement("iframe"); f.src = "PLAYER/embed/" + n; player.appendChild(f);
}
for (const b of document.querySelectorAll("button[data-n]"))
  b.addEventListener("click", () => open(+b.dataset.n, b.querySelector("span").textContent));
open(1, "Boas-vindas");
</script></body></html>`;

const EMBED_HTML = `<!doctype html><html><body><video></video><script>
fetch("/v/N/playlist.m3u8?token=t&expires=1798000000").then(r => r.text()).then(() => fetch("/v/N/720p/video.m3u8?token=t"));
</script></body></html>`;

// Página inicial antes do login: links de primeiro nível não podem virar "aulas".
const HOME_HTML = `<!doctype html><title>Escola</title><nav><a href="/entrar">Entrar</a><a href="/cadastro">Comece grátis</a>
<a href="/planos">Planos</a><a href="/blog">Blog</a></nav>
<div><a href="/catalogo/contexto/tag/beginner">Iniciante</a><a href="/catalogo/contexto/tag/intermediate">Intermediário</a>
<a href="/catalogo/contexto/tag/angular">Angular</a><a href="/catalogo/contexto/tag/ingles-2">Inglês</a></div>
<iframe src="about:blank#consentcdn.cookiebot.com"></iframe>`;

const EVENTS_HTML = `<!doctype html><title>Transforme sua carreira</title><h1>Olá</h1><section><h2>Eventos</h2><ul>
<li><a href="#"><strong>Live de Node</strong><span>DEZ</span><span>19:00</span></a></li>
<li><a href="#"><strong>Live de React</strong><span>DEZ</span><span>20:00</span></a></li>
<li><a href="#"><strong>Live de IA</strong><span>DEZ</span><span>18:30</span></a></li></ul></section>`;

// Curso em níveis (como a jornada da Rocketseat): cada nível é uma página (/jornada/c/sala/<n>), as aulas ficam em
// seções que abrem uma de cada vez, e o fim da lista tem "Próximo conteúdo - módulo".
function levelHtml(level, player) {
  const sections = level === 1
    ? [["Fundamentos", ["Introdução", "Arquitetura"]], ["API Gateway", ["Gateway A", "Gateway B", "Gateway C"]]]
    : level === 2 ? [["Mensageria", ["Fila", "Retry"]]] : [["Testes", ["Unitários", "Ponta a ponta"]]];
  // Como na Rocketseat: o nível 1 aponta um atalho que mostra o nível 2 sem mudar a URL, o nível 2 aponta a
  // página de conteúdos (em inglês), e o nível 3 aponta outro curso.
  const next = level === 1 ? '<a href="/classroom/nivel-2">Próximo conteúdo - módulo<br>Nível dois</a>'
    : level === 2 ? '<a href="/journey/curso/contents">Próximo conteúdo - módulo<br>Quiz</a>'
    : '<a href="/jornada/outro-curso/visao-geral">Próximo conteúdo - módulo<br>Outro curso</a>';
  let n = 0;
  const html = sections.map(([name, lessons], i) => `<div class="sec"><button class="toggle" aria-expanded="${i === 0}" data-i="${i}">` +
    `<div>${i + 1}</div><div>${name}</div><div>${lessons.length} aulas</div><div>10:00</div></button><div class="body" ${i === 0 ? "" : "hidden"}>` +
    lessons.map((t) => `<button class="lesson" data-n="${level * 10 + ++n}"><span>${t}</span><span>00:0${n}:00</span></button>`).join("") + "</div></div>").join("");
  return `<!doctype html><html><head><title>Nível ${level} | Curso em Níveis | Escola</title></head><body>
<main><h1 id="h">Nível ${level}</h1><div id="player"></div></main><aside><h3>Conteúdo</h3>${html}${next}</aside>
<script>
for (const t of document.querySelectorAll(".toggle")) t.addEventListener("click", () => {
  for (const o of document.querySelectorAll(".toggle")) { const open = o === t; o.setAttribute("aria-expanded", open); o.nextElementSibling.hidden = !open; }
});
function open(n, title) {
  document.getElementById("h").textContent = title;
  const f = document.createElement("iframe"); f.src = "PLAYER/embed/" + n;
  const p = document.getElementById("player"); p.innerHTML = ""; p.appendChild(f);
}
for (const b of document.querySelectorAll(".lesson")) b.addEventListener("click", () => {
  history.pushState({}, "", location.pathname.split("/aula/")[0] + "/aula/" + b.dataset.n); open(+b.dataset.n, b.querySelector("span").textContent);
});
open(${level * 10 + 1}, "x");
</script></body></html>`.replace(/PLAYER/g, player);
}

function listen(handler) {
  return new Promise((resolve) => { const s = http.createServer(handler); s.listen(0, "127.0.0.1", () => resolve(s)); });
}

function hasPlaywright() {
  for (const name of ["playwright-core", "playwright"]) { try { require.resolve(name); return true; } catch { /* próximo */ } }
  return false;
}

test("ponta a ponta: lista de botões, player em outra origem que exige o Referer", { skip: !hasPlaywright() && "playwright-core não instalado" }, async (t) => {
  let playerOrigin = "";
  const player = await listen((req, res) => {
    const parts = req.url.split("?")[0].split("/");
    let body, type;
    if (req.url.startsWith("/embed/")) {
      body = EMBED_HTML.replace(/N/g, parts[2]); type = "text/html";
    } else if (req.url.startsWith("/v/")) {
      // Como a Bunny: sem o Referer do próprio player, 403.
      if (!String(req.headers.referer || "").startsWith(playerOrigin + "/embed/")) { res.writeHead(403); res.end(); return; }
      body = req.url.split("?")[0].endsWith("playlist.m3u8") ? "#EXTM3U\n#EXT-X-STREAM-INF:BANDWIDTH=1000\n720p/video.m3u8\n"
        : "#EXTM3U\n#EXTINF:4,\nseg0.ts\n#EXT-X-ENDLIST\n";
      type = "application/vnd.apple.mpegurl";
    } else { res.writeHead(404); res.end(); return; }
    res.writeHead(200, { "Content-Type": type, "Cache-Control": "max-age=3600" });
    res.end(body);
  });
  // Outra origem: localhost x 127.0.0.1.
  playerOrigin = `http://localhost:${player.address().port}`;
  const course = await listen((req, res) => {
    res.writeHead(200, { "Content-Type": "text/html; charset=utf-8", "Set-Cookie": "sessao=abc; Path=/" });
    res.end(req.url === "/" ? HOME_HTML : req.url === "/eventos" ? EVENTS_HTML : COURSE_HTML.replace("PLAYER", playerOrigin));
  });
  const tmp = fs.mkdtempSync(path.join(os.tmpdir(), "scraper-"));
  t.after(() => { player.close(); course.close(); fs.rmSync(tmp, { recursive: true, force: true }); });

  const courseUrl = `http://127.0.0.1:${course.address().port}/curso/aula/1`;
  const base = [courseUrl, "--headless", "--perfil", path.join(tmp, "perfil"), "--tempo", "8", "--pausa", "0.2"];
  if (process.env.COURSE_SCRAPER_FIREFOX) base.push("--navegador", "firefox");
  else if (process.env.COURSE_SCRAPER_CHROMIUM) base.push("--navegador", "chromium", "--executavel", process.env.COURSE_SCRAPER_CHROMIUM);

  const out = path.join(tmp, "curso.json");
  assert.equal(await cs.main([...base, "--saida", out]), 0);
  const manifest = JSON.parse(fs.readFileSync(out, "utf8"));
  assert.equal(manifest.curso, "Curso de Teste");
  const aulas = manifest.aulas;
  assert.deepEqual(aulas.map((a) => a.ordem), [1, 2, 4]); // a 3 está bloqueada
  assert.deepEqual(aulas.map((a) => a.titulo), ["Boas-vindas", "Instalando o ambiente", "Primeiro projeto"]);
  assert.deepEqual(aulas.map((a) => a.modulo), ["Módulo 1 - Fundamentos", "Módulo 1 - Fundamentos", "Módulo 2 - Prática"]);
  assert.equal(aulas[2].duracao, "01:02:03");
  for (const [i, n] of [1, 2, 4].entries()) {
    assert.ok(aulas[i].url.startsWith(`${playerOrigin}/v/${n}/playlist.m3u8`), aulas[i].url); // mestre, não a 720p
    assert.equal(aulas[i].tipo, "hls");
    assert.equal(aulas[i].cabecalhos.Referer, `${playerOrigin}/embed/${n}`);
    assert.ok(aulas[i].cabecalhos["User-Agent"]);
  }

  const partial = path.join(tmp, "parcial.json");
  assert.equal(await cs.main([...base, "--aulas", "4", "--saida", partial, "--curso", "X"]), 0);
  assert.deepEqual(JSON.parse(fs.readFileSync(partial, "utf8")).aulas.map((a) => [a.ordem, a.titulo]), [[4, "Primeiro projeto"]]);
  const listed = path.join(tmp, "lista.json");
  assert.equal(await cs.main([...base, "--somente-lista", "--saida", listed]), 0);
  const list = JSON.parse(fs.readFileSync(listed, "utf8")).aulas; // sem links: só para preencher módulos no Studio
  assert.ok(list.length >= 4 && list.every((a) => a.titulo && !("url" in a) && !a.cabecalhos) && list[3].ordem === 4);
  assert.ok(new Set(list.map((a) => a.modulo)).size > 1);

  // --eventos: o Studio acompanha o progresso pelas linhas JSON.
  const lines = [], original = console.log;
  console.log = (m) => lines.push(String(m));
  let code;
  try { code = await cs.main([...base, "--aulas", "3-4", "--saida", path.join(tmp, "eventos.json"), "--eventos", "--sem-modulos"]); }
  finally { console.log = original; }
  assert.equal(code, 0);
  const events = lines.filter((l) => l.startsWith(cs.EVENT_PREFIX)).map((l) => JSON.parse(l.slice(cs.EVENT_PREFIX.length)));
  assert.deepEqual(events.map((e) => e.tipo), ["modulo", "lista", "inicio", "aula", "aula", "fim"]);
  events.shift();
  // Com várias abas, a ordem de chegada varia; a contagem segue o que já terminou.
  assert.deepEqual(events.slice(2, 4).map((e) => e.atual), [1, 2]);
  const [locked, opened] = events.slice(2, 4).sort((a, b) => a.ordem - b.ordem);
  assert.deepEqual({ ...locked, atual: 0 }, { tipo: "aula", atual: 0, total: 2, ordem: 3, titulo: "Aula bloqueada", ok: false, erro: "aula bloqueada (sem acesso)", aviso: "" });
  assert.equal(opened.ok, true);
  assert.deepEqual([events[4].ok, events[4].total, events[4].semLink, events[4].arquivo], [1, 2, [3], path.join(tmp, "eventos.json")]);
  assert.ok(!JSON.parse(fs.readFileSync(path.join(tmp, "eventos.json"), "utf8")).aulas[0].modulo);

  const home = [`http://127.0.0.1:${course.address().port}/`, ...base.slice(1), "--tempo-lista", "3"];
  assert.equal(await cs.main([...home, "--somente-lista"]), 3); // nenhuma lista de aulas na página inicial
  // Página inicial logada com cards de eventos ("19:00"): sem player, --login não aceita como lista.
  const eventsPage = [`http://127.0.0.1:${course.address().port}/eventos`, ...base.slice(1), "--tempo-lista", "3"];
  assert.equal(await cs.main([...eventsPage, "--somente-lista"]), 0); // sem --login a lista "parece" de aulas
  assert.equal(await cs.main([...eventsPage, "--somente-lista", "--login"]), 3);
  // Com --login numa aula de verdade (player Bunny-like), segue normalmente.
  assert.equal(await cs.main([...base, "--somente-lista", "--login", "--tempo-lista", "5"]), 0);
});

test("ponta a ponta: curso em níveis com seções em sanfona e próximo módulo", { skip: !hasPlaywright() && "playwright-core não instalado" }, async (t) => {
  let playerOrigin = "";
  const player = await listen((req, res) => {
    const parts = req.url.split("?")[0].split("/");
    if (req.url.startsWith("/embed/")) { res.writeHead(200, { "Content-Type": "text/html" }); res.end(EMBED_HTML.replace(/N/g, parts[2])); return; }
    if (req.url.startsWith("/v/") && String(req.headers.referer || "").startsWith(playerOrigin + "/embed/")) {
      res.writeHead(200, { "Content-Type": "application/vnd.apple.mpegurl" });
      res.end(req.url.split("?")[0].endsWith("playlist.m3u8") ? "#EXTM3U\n#EXT-X-STREAM-INF:BANDWIDTH=1000\n720p/video.m3u8\n" : "#EXTM3U\n#EXTINF:4,\nseg0.ts\n#EXT-X-ENDLIST\n");
      return;
    }
    res.writeHead(403); res.end();
  });
  playerOrigin = `http://localhost:${player.address().port}`;
  let gated = false, plain = false;
  const site = await listen((req, res) => {
    const path = req.url.split("?")[0];
    const m = /^\/jornada\/curso\/sala\/nivel-(\d)/.exec(path) || /^\/classroom\/nivel-(\d)/.exec(path);
    res.writeHead(200, { "Content-Type": "text/html; charset=utf-8" });
    // Página do curso como a da Rocketseat: níveis recolhidos, um certificado com cadeado e um "Continuar" no topo.
    if (path === "/jornada/curso/conteudos" && !String(req.headers.cookie || "").includes("sessao=abc") && gated) {
      res.end("<!doctype html><title>Entrar</title><form><input type=email><input type=password></form>" +
        "<script>if (location.pathname !== '/entrar') location.replace('/entrar');</script>");
      return;
    }
    if (path === "/entrar") {
      res.end("<!doctype html><title>Entrar</title><form><input type=email><input type=password></form>" +
        "<script>setTimeout(() => { document.cookie = 'sessao=abc; path=/'; location.href = '/inicio'; }, 2500);</script>");
      return;
    }
    if (path === "/inicio") { res.end('<!doctype html><title>Início</title><a href="/jornada/outro/sala/a">Outro</a>'); return; }
    if (path === "/jornada/curso/conteudos") {
      res.end(`<!doctype html><title>Conteúdos | Curso em Níveis | Escola</title><main><h1>Curso em Níveis</h1><a href="/jornada/curso/sala/nivel-2/aula/22">Continuar</a>
        ${[1, 2, 3].map((n) => `<div><button aria-expanded="false" data-n="${n}">NÍVEL ${n}<h3>Nome ${n}</h3><span>${n + 1} AULAS</span></button><div></div></div>`).join("")}
        <div><button aria-expanded="true">NÍVEL 4<h3>Certificado final</h3></button><a href="/jornada/curso/sala/certificado">Certificado</a></div></main>
        <script>for (const b of document.querySelectorAll("button[data-n]")) b.onclick = () => {
          for (const o of document.querySelectorAll("button[data-n]")) { const on = o === b; o.setAttribute("aria-expanded", on);
            o.nextElementSibling.innerHTML = on && LINKS ? '<a href="/jornada/curso/sala/nivel-' + o.dataset.n + '/grupo/g/aula/1">Aulas</a>' : on ? '<button onclick="location.href=\\'/jornada/curso/sala/nivel-' + o.dataset.n + '\\'"><span>Introdução</span><span>00:01:00</span></button><button><span>Outra aula</span><span>00:02:00</span></button>' : ""; }
        };</script>`.replace("LINKS", String(!plain)).replace(plain ? /<a href[^>]*>(Continuar|Certificado)<\/a>/g : /$^/, ""));
      return;
    }
    if (path === "/jornada/curso/sala/certificado") { res.end("<!doctype html><title>Certificado</title><p>Conclua o curso.</p>"); return; }
    if (path === "/journey/curso/contents") {
      res.end(`<!doctype html><title>Curso em Níveis</title><h1>Conteúdos</h1>${[1, 2, 3].map((n) => `<a href="/jornada/curso/sala/nivel-${n}">Nível ${n}</a>`).join("")}
        <a href="/jornada/outro-curso/visao-geral">Outro curso</a>`);
      return;
    }
    res.end(m ? levelHtml(+m[1], playerOrigin) : "<!doctype html><title>Outro</title><p>Outro curso</p>");
  });
  const tmp = fs.mkdtempSync(path.join(os.tmpdir(), "scraper-niveis-"));
  t.after(() => { player.close(); site.close(); fs.rmSync(tmp, { recursive: true, force: true }); });
  const base = [`http://127.0.0.1:${site.address().port}/jornada/curso/sala/nivel-1`, "--headless", "--perfil", path.join(tmp, "perfil"), "--tempo", "8", "--pausa", "0.1"];
  if (process.env.COURSE_SCRAPER_FIREFOX) base.push("--navegador", "firefox");
  else if (process.env.COURSE_SCRAPER_CHROMIUM) base.push("--navegador", "chromium", "--executavel", process.env.COURSE_SCRAPER_CHROMIUM);

  const out = path.join(tmp, "niveis.json");
  assert.equal(await cs.main([...base, "--saida", out]), 0);
  const aulas = JSON.parse(fs.readFileSync(out, "utf8")).aulas;
  assert.deepEqual(aulas.map((a) => a.titulo), ["Introdução", "Arquitetura", "Gateway A", "Gateway B", "Gateway C", "Fila", "Retry", "Unitários", "Ponta a ponta"]);
  assert.deepEqual(aulas.map((a) => a.ordem), [1, 2, 3, 4, 5, 6, 7, 8, 9]);
  assert.deepEqual(aulas.map((a) => a.modulo), ["Nível 1", "Nível 1", "Nível 1", "Nível 1", "Nível 1", "Nível 2", "Nível 2", "Nível 3", "Nível 3"]);
  assert.deepEqual(aulas.map((a) => new URL(a.url).pathname), [11, 12, 13, 14, 15, 21, 22, 31, 32].map((n) => `/v/${n}/playlist.m3u8`));

  // Só com o endereço da página do curso: abre cada nível recolhido e chega às mesmas aulas, na mesma ordem.
  const lean = (list) => list.map((a) => [a.ordem, a.titulo, a.modulo, new URL(a.url).pathname]);
  const contents = [base[0].replace("/sala/nivel-1", "/conteudos"), ...base.slice(1)];
  const all = path.join(tmp, "conteudos.json");
  gated = true; // e com o login no caminho: a plataforma leva para a página inicial, e o scraper volta para o curso
  assert.equal(await cs.main([...contents, "--login", "--tempo-lista", "60", "--saida", all]), 0);
  const fromContents = JSON.parse(fs.readFileSync(all, "utf8"));
  assert.equal(fromContents.curso, "Curso em Níveis");
  assert.deepEqual(lean(fromContents.aulas), lean(aulas));
  gated = false; plain = true; // níveis sem links: entra pela primeira aula
  const clicked = path.join(tmp, "sem-links.json");
  assert.equal(await cs.main([...contents, "--login", "--tempo-lista", "60", "--aulas", "1,9", "--saida", clicked]), 0);
  assert.deepEqual(lean(JSON.parse(fs.readFileSync(clicked, "utf8")).aulas), lean([aulas[0], aulas[8]]));

  // Só a primeira página, com as seções como módulos.
  const one = path.join(tmp, "um.json");
  assert.equal(await cs.main([...base, "--saida", one, "--so-esta-pagina", "--aulas", "3"]), 0);
  assert.deepEqual(JSON.parse(fs.readFileSync(one, "utf8")).aulas.map((a) => [a.ordem, a.titulo, a.modulo, new URL(a.url).pathname]),
    [[3, "Gateway A", "API Gateway", "/v/13/playlist.m3u8"]]);
});

test("ponta a ponta: várias abas ao mesmo tempo, sem trocar vídeos entre aulas nem baixar segmentos", { skip: !hasPlaywright() && "playwright-core não instalado" }, async (t) => {
  // Player na própria página, sem endereço por aula, que pede a playlist com atraso: o caso mais fácil de confundir.
  // Na 1ª vez a aula 5 recebe o vídeo da 2, e a 6 fica sem vídeo: a conferência no fim corrige.
  const asked = {};
  let playing = 0, most = 0, segments = 0;
  const site = await listen((req, res) => {
    const url = new URL(req.url, "http://x"), n = +url.searchParams.get("n");
    if (url.pathname === "/video") {
      asked[n] = (asked[n] || 0) + 1;
      most = Math.max(most, ++playing);
      setTimeout(() => {
        playing--;
        res.writeHead(200);
        res.end(n === 6 && asked[n] === 1 ? "" : `/v/${n === 5 && asked[n] === 1 ? 2 : n}/playlist.m3u8`);
      }, 400);
    } else if (url.pathname.endsWith(".m3u8")) {
      res.writeHead(200, { "Content-Type": "application/vnd.apple.mpegurl" });
      res.end("#EXTM3U\n#EXT-X-STREAM-INF:BANDWIDTH=1000\n720p/video.m3u8\n");
    } else if (url.pathname.endsWith(".ts")) { segments++; res.writeHead(200); res.end("x"); }
    else {
      res.writeHead(200, { "Content-Type": "text/html; charset=utf-8" });
      res.end(`<!doctype html><title>Aula | Curso | Escola</title><main><h1 id="h"></h1><video></video></main><aside>
        ${["Um", "Dois", "Três", "Quatro", "Cinco", "Seis", "Sete"].map((x, i) => `<button data-n="${i + 1}"><span>Aula ${x}</span><span>00:01:00</span></button>`).join("")}</aside>
        <script>for (const b of document.querySelectorAll("button")) b.onclick = async () => {
          document.getElementById("h").textContent = b.querySelector("span").textContent;
          const url = await (await fetch("/video?n=" + b.dataset.n)).text();
          if (url) { await fetch(url); fetch(url.replace("playlist.m3u8", "seg0.ts")).catch(() => 0); }
        }; document.querySelector("button").click();</script>`);
    }
  });
  const tmp = fs.mkdtempSync(path.join(os.tmpdir(), "scraper-abas-"));
  t.after(() => { site.close(); fs.rmSync(tmp, { recursive: true, force: true, maxRetries: 5 }); });
  const out = path.join(tmp, "curso.json");
  const args = [`http://127.0.0.1:${site.address().port}/curso/x/aula`, "--headless", "--perfil", path.join(tmp, "perfil"), "--tempo", "3", "--pausa", "0", "--saida", out];
  if (process.env.COURSE_SCRAPER_FIREFOX) args.push("--navegador", "firefox");
  else if (chromium) args.push("--navegador", "chromium", "--executavel", chromium);
  assert.equal(await cs.main(args), 0);
  assert.deepEqual(JSON.parse(fs.readFileSync(out, "utf8")).aulas.map((a) => [a.ordem, new URL(a.url).pathname]),
    [1, 2, 3, 4, 5, 6, 7].map((n) => [n, `/v/${n}/playlist.m3u8`]));
  assert.ok(most >= 2, `no máximo ${most} aula(s) ao mesmo tempo`);
  assert.equal(segments, 0);
});

test("repeatedMedia: aulas diferentes com o mesmo vídeo", () => {
  assert.deepEqual(cs.repeatedMedia([{ url: "https://a/1.m3u8?t=1" }, { erro: "x" }, { url: "https://a/2.m3u8" }, { url: "https://a/1.m3u8?t=2" }]), [0, 3]);
});

test("pageModule e sameCourse", () => {
  assert.equal(cs.pageModule({ title: "Fundamentos | Microsserviços com Node | Rocketseat" }), "Fundamentos");
  assert.equal(cs.pageModule({ title: "Curso", heading: "Aula 1" }), "Aula 1");
  assert.ok(cs.sameCourse("https://a.com/jornada/x/sala/1", "https://a.com/jornada/x/sala/2"));
  assert.ok(!cs.sameCourse("https://a.com/jornada/x/sala/1", "https://a.com/jornada/y/visao-geral"));
  assert.ok(!cs.sameCourse("https://a.com/jornada/x/sala/1", "https://b.com/jornada/x/sala/2"));
});

test("courseModules: só módulos deste curso, no molde mais comum", () => {
  const at = "https://a.com/jornada/x/conteudos";
  assert.deepEqual(cs.courseModules(["https://a.com/jornada/x/sala/1/aula/9", "https://a.com/jornada/x/sala/2", "https://a.com/jornada/x/sala/1", "https://a.com/jornada/y/sala/3",
    "https://a.com/jornada/x/forum/topico", "https://a.com/inicio", ""], at), ["https://a.com/jornada/x/sala/1", "https://a.com/jornada/x/sala/2"]);
  assert.deepEqual(cs.courseModules(["https://a.com/jornada/x/sala/1"], "https://a.com/"), []);
});

test("moduleKey e orderModules", () => {
  assert.deepEqual(cs.moduleKey("https://a.com/jornada/x/sala/fund/grupo/g/aula/1"), { template: "https://a.com/jornada/x/sala/", key: "https://a.com/jornada/x/sala/fund" });
  assert.equal(cs.moduleKey("https://a.com/classroom/x"), null);
  assert.deepEqual(cs.orderModules("s/2", [["s/2"], ["s/1", "s/2", "s/3"]]), ["s/1", "s/2", "s/3"]);
  assert.deepEqual(cs.orderModules("s/1", [["s/1"]]), ["s/1"]);
});

test("userDataDir, activePort e sameSite", () => {
  assert.equal(cs.userDataDir("chrome", "linux", {}, "/home/v"), path.join("/home/v", ".config", "google-chrome"));
  assert.equal(cs.userDataDir("msedge", "linux", { XDG_CONFIG_HOME: "/cfg" }, "/home/v"), path.join("/cfg", "microsoft-edge"));
  assert.equal(cs.userDataDir("msedge", "win32", { LOCALAPPDATA: "L" }, "H"), path.join("L", "Microsoft", "Edge", "User Data"));
  assert.equal(cs.userDataDir("chrome", "win32", { LOCALAPPDATA: "L" }, "H"), path.join("L", "Google", "Chrome", "User Data"));
  assert.equal(cs.activePort("9222\n/devtools/browser/x"), 9222);
  assert.equal(cs.activePort("0\n/x"), 0);
  assert.equal(cs.activePort(undefined), 0);
  assert.ok(cs.sameSite("https://app.escola.com.br/a", "https://www.escola.com.br/"));
  assert.ok(!cs.sameSite("https://a.com.br/", "https://b.com.br/"));
  assert.ok(!cs.sameSite("https://10.0.0.1/", "https://20.0.0.1/"));
  assert.ok(!cs.sameSite("chrome://newtab/", "chrome://newtab/"));
});

test("tabRank: aula, curso, plataforma", () => {
  const url = "https://app.escola.com/jornada/x/sala/1";
  assert.equal(cs.tabRank("https://app.escola.com/jornada/x/sala/1?t=9#a", url), 3);
  assert.equal(cs.tabRank("https://app.escola.com/jornada/x/sala/2", url), 2);
  assert.equal(cs.tabRank("https://app.escola.com/inicio", url), 1);
  assert.equal(cs.tabRank("https://blog.escola.com/jornada/x/sala/1", url), 0);
  assert.equal(cs.tabRank("chrome://newtab/", url), 0);
  assert.equal(cs.tabRank("", url), 0);
});

test("navegador já aberto: captura na aba do curso e a devolve; sem ela, usa uma aba nova e a fecha",
  { skip: (!hasPlaywright() && "playwright-core não instalado") || (!chromium && "defina COURSE_SCRAPER_CHROMIUM") || (process.platform !== "linux" && "só Linux") }, async (t) => {
  let playerOrigin = "";
  const player = await listen((req, res) => {
    const parts = req.url.split("?")[0].split("/");
    const media = req.url.startsWith("/v/");
    res.writeHead(200, { "Content-Type": media ? "application/vnd.apple.mpegurl" : "text/html" });
    res.end(media ? "#EXTM3U\n#EXT-X-STREAM-INF:BANDWIDTH=1000\n720p/video.m3u8\n" : EMBED_HTML.replace(/N/g, parts[2]));
  });
  playerOrigin = `http://localhost:${player.address().port}`;
  // Só quem tem o cookie da sessão vê o curso. A outra aba pede uma playlist própria sem parar.
  const site = await listen((req, res) => {
    const headers = { "Content-Type": "text/html; charset=utf-8" };
    if (req.url === "/outra") {
      res.writeHead(200, { ...headers, "Set-Cookie": "sessao=abc; Path=/" });
      res.end("<title>Outra</title><script>setInterval(() => fetch('/outra-aba/playlist.m3u8').catch(() => 0), 100)</script>");
      return;
    }
    res.writeHead(200, headers);
    const opened = req.url.endsWith("/2") ? 'open(2, "Instalando o ambiente");' : 'open(1, "Boas-vindas");';
    res.end(String(req.headers.cookie || "").includes("sessao=abc") ? COURSE_HTML.replace("PLAYER", playerOrigin).replace('open(1, "Boas-vindas");', opened) : HOME_HTML);
  });
  const origin = `http://127.0.0.1:${site.address().port}`;
  const tmp = fs.mkdtempSync(path.join(os.tmpdir(), "scraper-aberto-"));
  const data = path.join(tmp, "dados");
  const browser = spawn(chromium, ["--headless", "--no-sandbox", "--no-first-run", "--remote-debugging-port=0", `--user-data-dir=${data}`, `${origin}/outra`], { stdio: "ignore" });
  const exited = new Promise((resolve) => browser.once("exit", resolve));
  const previous = process.env.CHROME_USER_DATA_DIR;
  process.env.CHROME_USER_DATA_DIR = data;
  t.after(async () => {
    if (previous === undefined) delete process.env.CHROME_USER_DATA_DIR; else process.env.CHROME_USER_DATA_DIR = previous;
    browser.kill(); await exited; // os processos filhos ainda podem gravar no perfil por um instante
    player.close(); site.close(); fs.rmSync(tmp, { recursive: true, force: true, maxRetries: 10, retryDelay: 300 });
  });
  const portFile = path.join(data, "DevToolsActivePort");
  for (let i = 0; i < 100 && !fs.existsSync(portFile); i++) await new Promise((r) => setTimeout(r, 100));
  const port = cs.activePort(fs.readFileSync(portFile, "utf8"));
  const tabs = async () => (await (await fetch(`http://127.0.0.1:${port}/json/list`)).json()).filter((x) => x.type === "page").map((x) => x.url);
  const waitTabs = async (n) => { for (let i = 0; i < 50 && (await tabs()).filter((u) => u.startsWith("http")).length !== n; i++) await new Promise((r) => setTimeout(r, 100)); };
  await waitTabs(1); // o modo sem janela só aceita um endereço ao iniciar
  const open = (url) => fetch(`http://127.0.0.1:${port}/json/new?${encodeURIComponent(url)}`, { method: "PUT" });
  await open(`${origin}/curso/aula/2`); await waitTabs(2);
  const targets = async () => (await (await fetch(`http://127.0.0.1:${port}/json/list`)).json()).filter((x) => x.type === "page").map((x) => `${x.id} ${x.url}`).sort();
  const opened = await targets();

  const out = path.join(tmp, "curso.json");
  const args = [`${origin}/curso/aula/1`, "--login", "--navegador-aberto", "--eventos", "--perfil", path.join(tmp, "perfil"), "--tempo", "8", "--pausa", "0.1", "--saida", out];
  let lines = [];
  const capture = async (list) => {
    lines = [];
    const original = console.log;
    console.log = (m) => lines.push(String(m));
    try { return await cs.main(list); } finally { console.log = original; }
  };
  const browserEvents = () => lines.filter((l) => l.startsWith(cs.EVENT_PREFIX)).map((l) => JSON.parse(l.slice(cs.EVENT_PREFIX.length))).slice(0, 2);
  assert.equal(await capture(args), 0);
  assert.deepEqual(browserEvents(), [{ tipo: "permissao", nome: "Google Chrome" }, { tipo: "navegador", nome: "Google Chrome", aberto: true, abaExistente: true, motivo: "" }]);
  assert.ok(lines.some((l) => l.includes("onde a plataforma do curso já está aberta")));
  const aulas = JSON.parse(fs.readFileSync(out, "utf8")).aulas;
  assert.deepEqual(aulas.map((a) => new URL(a.url).pathname), ["/v/1/playlist.m3u8", "/v/2/playlist.m3u8", "/v/4/playlist.m3u8"]);
  assert.ok(!fs.existsSync(path.join(tmp, "perfil"))); // não abriu a janela própria
  assert.deepEqual(await targets(), opened); // nenhuma aba nova nem fechada, e a do curso voltou para a aula 2

  // Parar no meio (o Studio fecha a entrada do processo): a aba também volta, e continua aberta.
  const child = spawn(process.execPath, [path.join(__dirname, "course-scraper.js"), ...args, "--pausa", "3", "--parar-pela-entrada"], { stdio: ["pipe", "pipe", "ignore"] });
  const ended = new Promise((resolve) => child.once("exit", resolve));
  await new Promise((resolve) => { let text = ""; child.stdout.on("data", (d) => { text += d; if (text.includes('"tipo":"aula"')) resolve(); }); child.once("exit", resolve); });
  const stopping = Date.now();
  child.stdin.end();
  assert.equal(await ended, 130);
  assert.ok(Date.now() - stopping < 5000);
  assert.deepEqual(await targets(), opened);

  // Sem aba do curso, vale outra da mesma plataforma, que também volta para onde estava.
  const close = async (url) => { for (const x of await (await fetch(`http://127.0.0.1:${port}/json/list`)).json()) if (x.url === url) await fetch(`http://127.0.0.1:${port}/json/close/${x.id}`); };
  await close(`${origin}/curso/aula/2`); await waitTabs(1);
  const left = await targets();
  assert.equal(await capture([...args, "--aulas", "1"]), 0);
  assert.equal(browserEvents()[1].abaExistente, true);
  assert.deepEqual(await targets(), left);

  // Nenhuma aba da plataforma: abre uma nova e fecha só ela.
  await open(`${playerOrigin}/embed/9`); await waitTabs(2);
  await close(`${origin}/outra`); await waitTabs(1);
  const foreign = await targets();
  assert.equal(await capture([...args, "--aulas", "1"]), 0);
  assert.equal(browserEvents()[1].abaExistente, false);
  assert.deepEqual(await targets(), foreign);
});

test("navegador já aberto: arquivo de porta que sobrou não conta", async (t) => {
  const tmp = fs.mkdtempSync(path.join(os.tmpdir(), "scraper-porta-"));
  t.after(() => fs.rmSync(tmp, { recursive: true, force: true }));
  const closed = await listen(() => {});
  const port = closed.address().port;
  await new Promise((resolve) => closed.close(resolve));
  const dir = cs.userDataDir("chrome", process.platform, { LOCALAPPDATA: tmp, XDG_CONFIG_HOME: tmp }, tmp);
  fs.mkdirSync(dir, { recursive: true });
  fs.writeFileSync(path.join(dir, "DevToolsActivePort"), `${port}\n/devtools/browser/x`);
  assert.deepEqual(await cs.openBrowsers("chrome", (name) => cs.userDataDir(name, process.platform, { LOCALAPPDATA: tmp, XDG_CONFIG_HOME: tmp }, tmp)), []);
  const live = await listen(() => {});
  t.after(() => live.close());
  fs.writeFileSync(path.join(dir, "DevToolsActivePort"), `${live.address().port}\n/devtools/browser/x`);
  assert.deepEqual((await cs.openBrowsers("msedge", (name) => cs.userDataDir(name, process.platform, { LOCALAPPDATA: tmp, XDG_CONFIG_HOME: tmp }, tmp))).map((b) => b.name), ["chrome"]);
});

test("catálogo: nome e filtro das trilhas", () => {
  assert.equal(cs.trackName("NLW #15 - React", "NLW #15 - React", false), "NLW #15 - React");
  assert.equal(cs.trackName("NLW #15 - React", "Aulas", false), "NLW #15 - React");
  assert.equal(cs.trackName("NLW #1", "Bônus", true), "NLW #1 - Bônus");
  assert.equal(cs.trackName("", "Aulas", true), "Aulas");
  const cards = ["NLW #15 Unite - React", "NLW #1 React", "Café 2015"].map((nome) => ({ nome }));
  assert.deepEqual(cs.filterCards(cards, "nlw 15").map((c) => c.nome), ["NLW #15 Unite - React"]);
  assert.equal(cs.filterCards(cards, "").length, 3);
});

test("catálogo com rolagem infinita e aulas bloqueadas", { skip: !hasPlaywright() && "playwright-core não instalado" }, async (t) => {
  const names = Array.from({ length: 30 }, (_, i) => `NLW #${i + 1} - Trilha`);
  const lesson = (title, time) => `<button class="row"><div><svg></svg><span class="cut" title="${title}">${title}</span></div><span>${time}</span></button>`;
  const section = (id, title, rows, open) => `<div><button aria-controls="${id}" aria-expanded="${open}" onclick="const o=this.getAttribute('aria-expanded')!=='true';this.setAttribute('aria-expanded',o);document.getElementById('${id}').innerHTML=o?this.nextElementSibling.innerHTML:''">
    <strong>${title}</strong><div><span>${rows.length} aulas</span><i></i><span>02:50:08</span></div></button><template>${rows.join("")}</template><div id="${id}">${open ? rows.join("") : ""}</div></div>`;
  const opened = [];
  const site = http.createServer((req, res) => {
    const url = new URL(req.url, "http://x");
    res.setHeader("content-type", "text/html; charset=utf-8");
    if (url.pathname === "/catalogo") {
      // Carrega 12 por vez, só quando o fim volta a aparecer na tela; quem rola é o main, não a janela, como na Rocketseat.
      return res.end(`<style>body{margin:0;height:100vh;overflow:hidden}main{height:100vh;overflow-y:auto}</style><nav><a href="/catalogo/a"><h3>Menu</h3></a></nav><main><h1>Eventos</h1><div id="l"></div><div style="height:80px"></div><div id="end" style="height:10px"></div></main><script>
        const names=${JSON.stringify(names)};let n=0;
        const more=()=>{for(const x of names.slice(n,n+12)){n++;l.insertAdjacentHTML("beforeend",'<a style="display:block;height:300px" href="/jornada/j'+n+'/sala/s'+n+'/visao-geral"><span>EVENTO</span><h3>'+x+'</h3></a>')}};
        setTimeout(more,200);new IntersectionObserver((e)=>{if(e[0].isIntersecting&&n)setTimeout(more,100)}).observe(end);</script>`);
    }
    opened.push(url.pathname);
    const id = +url.pathname.match(/sala\/s(\d+)/)[1];
    if (id === 2) return res.end("<main><h1>Em breve</h1></main>");
    // Aulas sem duração, como no Talent Space.
    if (id === 6) return res.end(`<main>${section("a", names[5], [lesson("Com duração", "10:00"), '<button><div><svg></svg><span title="Sem duração">Sem duração</span></div></button>'], true)}</main>`);
    const rows = [lesson("Criando as funcionalidades com o JavaScript", "01:02:13"), lesson("Finalizando ", "00:44:32")];
    res.end(`<style>.cut{display:inline-block;width:40px;overflow:hidden;text-overflow:ellipsis;white-space:nowrap}</style><main><h1>x</h1>${id === 3
      ? section("a", "Aulas", rows, true) + section("b", "Bônus", [lesson("Extra", "10:00")], false) : section("a", names[id - 1], id === 4 ? rows.slice(0, 1) : rows, true)}</main>`);
  });
  await new Promise((r) => site.listen(0, "127.0.0.1", r));
  const tmp = fs.mkdtempSync(path.join(os.tmpdir(), "catalogo-"));
  t.after(() => { site.close(); fs.rmSync(tmp, { recursive: true, force: true }); });
  const origin = `http://127.0.0.1:${site.address().port}`, out = path.join(tmp, "c.json");
  const rest = ["--headless", "--catalogo", "--perfil", path.join(tmp, "perfil"), "--saida", out];
  if (chromium) rest.push("--navegador", "chromium", "--executavel", chromium);
  const read = () => JSON.parse(fs.readFileSync(out, "utf8")).aulas;

  assert.equal(await cs.main([`${origin}/catalogo`, ...rest]), 0);
  const aulas = read();
  assert.equal(new Set(opened).size, 30); // a página inteira, e só as visões gerais
  assert.equal(new Set(aulas.map((a) => a.modulo)).size, 30); // 30 cartões, um sem aulas e um com duas seções
  assert.deepEqual(aulas.slice(0, 2).map((a) => [a.ordem, a.titulo, a.duracao, a.modulo]), [
    [1, "Criando as funcionalidades com o JavaScript", "01:02:13", "NLW #1 - Trilha"], [2, "Finalizando", "00:44:32", "NLW #1 - Trilha"]]);
  assert.deepEqual(aulas.filter((a) => a.modulo.startsWith("NLW #3 ")).map((a) => [a.titulo, a.modulo]).at(-1), ["Extra", "NLW #3 - Trilha - Bônus"]);
  assert.equal(aulas.filter((a) => a.modulo.startsWith("NLW #4 ")).length, 1);
  assert.ok(aulas.every((a) => !("url" in a)));
  assert.deepEqual(aulas.filter((a) => a.modulo.startsWith("NLW #6 ")).map((a) => [a.titulo, a.duracao]), [["Com duração", "10:00"], ["Sem duração", undefined]]);

  opened.length = 0;
  assert.equal(await cs.main([`${origin}/catalogo`, ...rest, "--filtro", "nlw 5"]), 0);
  assert.deepEqual([...new Set(read().map((a) => a.modulo))], ["NLW #5 - Trilha"]);
  assert.equal(opened.length, 1);
  assert.equal(await cs.main([`${origin}/jornada/j7/sala/s7/visao-geral`, ...rest]), 0); // direto na trilha
  assert.deepEqual(read().map((a) => a.modulo), ["NLW #7 - Trilha", "NLW #7 - Trilha"]);
});
