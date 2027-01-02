// Testes do course-scraper.js:  npm test  (nesta pasta)  ou  node --test tools/course-scraper/course-scraper.test.js
//
// Os testes de ponta a ponta sobem dois servidores locais (curso + player em outra origem, que só serve a
// playlist com o Referer do player, como a Bunny) e só rodam se o playwright-core estiver instalado e houver um
// Chromium: COURSE_SCRAPER_CHROMIUM aponta um executável; sem ele, usa o Chrome instalado (channel "chrome").
"use strict";

const { spawn } = require("node:child_process");
const nodeTest = require("node:test");
const assert = require("node:assert/strict");
const fs = require("node:fs");
const http = require("node:http");
const os = require("node:os");
const path = require("node:path");
const cs = require("./course-scraper.js");
const chromium = process.env.COURSE_SCRAPER_CHROMIUM;

// Os testes com navegador passam quase todo o tempo esperando páginas. Cada um roda no próprio processo, porque a
// captura usa estado global (console.log, abas em uso), e vários rodam ao mesmo tempo. COURSE_SCRAPER_JOBS muda
// quantos (1 = um por vez); acima do padrão, a máquina fica lenta e a captura desiste de ler páginas a tempo. COURSE_SCRAPER_TEST="nome" roda só um, neste processo, com a saída completa.
const ONLY = process.env.COURSE_SCRAPER_TEST;
const JOBS = Math.max(1, Number(process.env.COURSE_SCRAPER_JOBS) || Math.round(os.availableParallelism() * (process.platform === "win32" ? 1 : 1.5)));
const withBrowser = [];
function test(name, options, fn) {
  if (ONLY) { if (name === ONLY) nodeTest(name, options, fn); return; }
  if (typeof options === "function" || options.skip) nodeTest(name, options, fn);
  else withBrowser.push(name);
}
function runAlone(name) {
  return new Promise((resolve, reject) => {
    const env = { ...process.env, COURSE_SCRAPER_TEST: name };
    delete env.NODE_TEST_CONTEXT; // senão o resultado sai no formato interno do node --test
    const child = spawn(process.execPath, [__filename], { env, stdio: ["ignore", "pipe", "pipe"] });
    let output = "";
    for (const stream of [child.stdout, child.stderr]) stream.setEncoding("utf8").on("data", (text) => { output += text; });
    child.on("error", reject);
    child.on("close", (code) => code === 0 && /^(?:#|ℹ) pass 1$/m.test(output) ? resolve() : reject(new Error(`código ${code}\n${output}`)));
  });
}

test("falha da captura: motivo em português, sem o rastro interno", async (t) => {
  const launch = "browserType.launchPersistentContext: ";
  for (const [message, expected] of [
    ["page.goto: Timeout 30000ms exceeded.\nCall log:\n\x1b[2m  - navigating to x\x1b[22m", /demorou demais para responder/],
    ["page.goto: net::ERR_NAME_NOT_RESOLVED at https://x/", /não foi encontrado\. Confira/],
    ["page.goto: net::ERR_EMPTY_RESPONSE at https://x/", /não respondeu como esperado \(ERR_EMPTY_RESPONSE\)/],
    ["page.goto: Download is starting", /abre um arquivo/],
    ["page.evaluate: Execution context was destroyed, most likely because of a navigation", /trocou de endereço/],
    ["page.evaluate: Target page, context or browser has been closed", /foi fechada antes do fim/],
    [launch + "Opening in existing browser session. This usually means that the profile is already in use", /captura anterior ainda está aberta/],
    [launch + "Chromium distribution 'chrome' is not found at /opt/google/chrome/chrome", /O Google Chrome não foi encontrado/],
    [launch + "Target page, context or browser has been closed\nBrowser logs:", /O Google Chrome não abriu/],
    ["page.evaluate: Error: Seletor CSS inválido: [x", /^Seletor CSS inválido: \[x$/],
    ["Há capturas demais ao mesmo tempo. Aguarde uma delas terminar.", /^Há capturas demais/],
    ["page.click: something internal", /^Erro inesperado durante a captura\.$/],
  ]) assert.match(cs.failureReason(new Error(message), "Google Chrome"), expected);
  assert.equal(cs.failureReason(new TypeError("x is not a function")), "Erro inesperado durante a captura.");
  assert.equal(cs.failureReason(Object.assign(new Error("ENOSPC: no space left"), { code: "ENOSPC" })), "Erro inesperado durante a captura (ENOSPC).");
  const detail = cs.failureDetail(new Error("page.goto: net::ERR_FAILED at https://site.com/aula?token=segredo"));
  assert.ok(detail.includes("https://site.com") && !detail.includes("segredo") && detail.includes("    at "));

  // O endereço não responde: código 1, com o motivo no evento e nenhuma linha solta do rastro.
  if (!hasPlaywright()) return;
  const site = await listen((req) => req.socket.destroy());
  const tmp = fs.mkdtempSync(path.join(os.tmpdir(), "scraper-falha-"));
  const lines = [], original = console.log;
  t.after(() => { console.log = original; site.close(); fs.rmSync(tmp, { recursive: true, force: true, maxRetries: 10, retryDelay: 300 }); });
  for (const mode of [["--detectar"], ["--detectar", "--automatico"], []]) {
    lines.length = 0;
    console.log = (m) => lines.push(String(m));
    let code;
    try {
      code = await cs.main([`http://127.0.0.1:${site.address().port}/curso?token=segredo`, "--headless", "--eventos", "--perfil", path.join(tmp, "perfil"), ...mode,
        ...(chromium ? ["--navegador", "chromium", "--executavel", chromium] : [])]);
    } finally { console.log = original; }
    assert.equal(code, 1);
    const event = JSON.parse(lines.find((l) => l.includes('"tipo":"erro"')).slice(cs.EVENT_PREFIX.length));
    assert.match(event.motivo, /^A página não abriu/);
    assert.ok(!event.detalhe.includes("segredo"));
    assert.ok(!lines.some((l) => !l.startsWith(cs.EVENT_PREFIX) && /^\s*at |Call log/m.test(l)));
  }
});

test("visit: página lenta não derruba a captura, e a página anterior nunca é lida no lugar", async () => {
  const fake = (goto, load = async () => {}) => ({ at: "https://a/", url() { return this.at; }, isClosed: () => false, goto(u, o) { return goto.call(this, u, o); }, waitForLoadState: load });
  const original = console.log;
  console.log = () => {};
  try {
    await cs.visit(fake(async function (u) { this.at = u; }, async () => { throw new Error("page.waitForLoadState: Timeout 30000ms exceeded."); }), "https://b/");
    await cs.visit(fake(async function () { this.at = "https://login/"; throw new Error("page.goto: net::ERR_ABORTED at https://b/"); }), "https://b/");
  } finally { console.log = original; }
  await assert.rejects(cs.visit(fake(async () => { throw new Error("page.goto: net::ERR_ABORTED at https://b/"); }), "https://b/"), /ERR_ABORTED/);
  await assert.rejects(cs.visit(fake(async () => { throw new Error("page.goto: Timeout 30000ms exceeded."); }), "https://b/"), /Timeout/);
});

test("mediaKind", () => {
  assert.equal(cs.mediaKind("https://vz-1.b-cdn.net/abc/playlist.m3u8?token=x"), "hls");
  assert.equal(cs.mediaKind("https://cdn.x/a/manifest.mpd"), "dash");
  assert.equal(cs.mediaKind("https://cdn.x/play?id=1", "application/vnd.apple.mpegurl; charset=utf-8"), "hls");
  assert.equal(cs.mediaKind("https://cdn.x/seg1.ts", "application/vnd.apple.mpegurl"), null);
  assert.equal(cs.mediaKind("https://cdn.x/video.mp4"), null);
  assert.equal(cs.mediaKind("https://user:pw@cdn.x/a.m3u8"), null);
  assert.equal(cs.mediaKind("blob:https://x/abc"), null);
});

test("directKind: só o arquivo pedido pelo próprio <video>", () => {
  assert.equal(cs.directKind("https://cdn.x/aula.mp4?token=1", true), "video");
  assert.equal(cs.directKind("https://cdn.x/aula.webm", true), "video");
  assert.equal(cs.directKind("https://cdn.x/chunk-1.mp4", false, "video/mp4"), null); // pedaço pedido por script
  assert.equal(cs.directKind("https://cdn.x/arquivo?id=1", true), null); // sem extensão: espera o Content-Type
  assert.equal(cs.directKind("https://cdn.x/arquivo?id=1", true, "video/mp4"), "video");
  assert.equal(cs.directKind("https://cdn.x/seg.ts", true, "video/mp2t"), null);
  assert.equal(cs.directKind("https://cdn.x/som", true, "audio/mpeg"), null);
  assert.equal(cs.directKind("blob:https://x/abc", true, "video/mp4"), null);
});

test("embedSource: players que o Studio baixa pelo endereço", () => {
  for (const host of ["www.youtube.com", "www.youtube-nocookie.com"])
    assert.deepEqual(cs.embedSource(`https://${host}/embed/aqz-KE-bpKQ?rel=0`), { url: "https://www.youtube.com/watch?v=aqz-KE-bpKQ", kind: "youtube" });
  assert.deepEqual(cs.embedSource("https://player.vimeo.com/video/76979871?h=8272103f6e#t=1"), { url: "https://player.vimeo.com/video/76979871?h=8272103f6e", kind: "pagina" });
  assert.equal(cs.embedSource("https://www.loom.com/embed/43d05f362f734614a2e81b4694a3a523").kind, "pagina");
  for (const other of ["https://www.youtube.com/embed/videoseries?list=PL1", "https://www.youtube.com/live_chat?v=aqz-KE-bpKQ", "https://player.vimeo.com/api/x",
    "https://iframe.mediadelivery.net/embed/1/2", "https://player.vimeo.com.evil.test/video/1", "https://players.brightcove.net/1/x_default/index.html", "about:blank"])
    assert.equal(cs.embedSource(other), null, other);
});

test("sameMediaPath", () => {
  assert.ok(cs.sameMediaPath("https://a/v.mp4?id=1", "https://a/v.mp4?id=2"));
  assert.ok(cs.sameMediaPath("https://a/video?id=1&token=x", "https://a/video?token=y&id=1"));
  assert.ok(!cs.sameMediaPath("https://a/video?id=1", "https://a/video?id=2"));
  assert.ok(!cs.sameMediaPath("https://www.youtube.com/watch?v=a", "https://www.youtube.com/watch?v=b"));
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
  assert.equal(cs.tokenExpiry("https://s3/a.mp4?X-Amz-Date=20261229T230000Z&X-Amz-Expires=7200").toISOString(), "2026-12-30T01:00:00.000Z");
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

test("moduleSummary e moduleOfLesson: aulas de cada módulo e atribuição sem chute", () => {
  const lessons = [["Começo", "Introdução", "https://x/c/1"], ["Começo", "Prática", "https://x/c/2"], ["Final", "Introdução", "https://x/c/3"], ["", "Bônus", "https://x/c/4"]]
    .map(([modulo, titulo, link]) => ({ modulo, titulo, link }));
  assert.deepEqual(cs.moduleSummary(lessons), [{ nome: "Começo", aulas: 2 }, { nome: "Final", aulas: 1 }]);
  assert.deepEqual(["https://x/c/3#video", "https://x/c/1", "https://x/c/4"].map((u) => cs.moduleOfLesson(lessons, u, "Introdução")), ["Final", "Começo", ""]);
  const plain = lessons.map(({ modulo, titulo }) => ({ modulo, titulo }));
  assert.equal(cs.moduleOfLesson(plain, "https://x/c/2", "PRÁTICA"), "Começo");
  assert.equal(cs.moduleOfLesson(plain, "https://x/c/3", "Introdução"), ""); // o mesmo título em dois módulos: não inventa
  assert.equal(cs.moduleOfLesson(plain, "https://x/c/9", ""), "");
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
  assert.deepEqual({ ...locked, atual: 0 }, { tipo: "aula", atual: 0, total: 2, ordem: 3, titulo: "Aula bloqueada", ok: false, erro: "vídeo bloqueado (sem acesso)", aviso: "" });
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

test("recusa do site descarta o arquivo de vídeo, mas não o player incorporado, que é baixado de outro jeito", () => {
  const page = Object.assign(new (require("node:events"))(), { url: () => "https://escola.test/aula/1", frames: () => [] });
  const capture = new cs.NetworkCapture(page);
  capture.reset();
  const top = { page: () => page, parentFrame: () => null, url: () => page.url() };
  const inner = { page: () => page, parentFrame: () => top, url: () => "https://player.vimeo.com/video/1" };
  const visit = (url, frame, type) => {
    const request = { url: () => url, frame: () => frame, resourceType: () => type, isNavigationRequest: () => type === "document" };
    page.emit("request", request);
    page.emit("response", { url: () => url, status: () => 403, headers: () => ({}), request: () => request });
  };
  visit("https://player.vimeo.com/video/1", inner, "document");
  visit("https://escola.test/v/1.mp4", top, "media");
  assert.deepEqual(capture.fresh([]).map((c) => c.url), ["https://player.vimeo.com/video/1"]);
});

test("ponta a ponta: arquivo direto, players incorporados e DRM", { skip: !hasPlaywright() && "playwright-core não instalado" }, async (t) => {
  const lessons = ["Arquivo MP4", "Sem extensão", "Com redirecionamento", "Várias qualidades", "YouTube", "Vimeo", "HLS com pedaços MP4", "Protegido", "Só texto"];
  const media = (n) => ({
    1: `<video src="/fundo.mp4" autoplay loop width="900" height="500"></video><video src="/v/1.mp4?token=a" controls width="640" height="360"></video>`,
    2: `<video src="/arquivo?id=2" controls width="640" height="360"></video>`,
    3: `<video src="/ir/3" controls width="640" height="360"></video>`,
    4: `<video controls width="640" height="360"><source src="/v/4-360.mp4" size="360"><source src="/v/4-1080.mp4" size="1080"></video>`,
    5: `<iframe src="https://www.youtube-nocookie.com/embed/aqz-KE-bpKQ?rel=0"></iframe>`,
    6: `<iframe src="https://player.vimeo.com/video/0?h=8272103f6e"></iframe>`, // vídeo que não existe: com internet, um de verdade pediria a própria playlist
    7: `<video src="/previa.mp4" width="640" height="360"></video><script>setTimeout(() => fetch("/v/7/master.m3u8").then(() => fetch("/v/7/init.mp4")), 1500)</script>`,
    8: `<video></video><script>fetch("/v/8/master.m3u8")</script>`,
    9: `<p>Leitura</p>`,
  })[n];
  const site = await listen((req, res) => {
    const file = req.url.split("?")[0], n = +(/^\/curso\/aula\/(\d)/.exec(file) || [])[1];
    const send = (type, body) => { res.writeHead(200, { "Content-Type": type }); res.end(body); };
    if (n) return send("text/html; charset=utf-8", `<!doctype html><title>Aula | Mistura | Escola</title><main><h1>${lessons[n - 1]}</h1>${media(n)}</main>
      <aside><h3>Conteúdo</h3>${lessons.map((l, i) => `<a class="l" href="/curso/aula/${i + 1}"><span>${l}</span><span>00:0${i + 1}:00</span></a>`).join("")}</aside>`);
    if (file === "/ir/3") { res.writeHead(302, { Location: "/v/3.mp4?assinatura=z" }); return res.end(); }
    if (file.endsWith("master.m3u8")) return send("application/vnd.apple.mpegurl", "#EXTM3U\n#EXT-X-STREAM-INF:BANDWIDTH=1\nv.m3u8\n"
      + (file.includes("/8/") ? '#EXT-X-SESSION-KEY:METHOD=SAMPLE-AES,URI="skd://x",KEYFORMAT="com.apple.streamingkeydelivery"\n' : ""));
    return send("video/mp4", "x");
  });
  const tmp = fs.mkdtempSync(path.join(os.tmpdir(), "scraper-"));
  t.after(() => { site.close(); fs.rmSync(tmp, { recursive: true, force: true }); });
  const origin = `http://127.0.0.1:${site.address().port}`, out = path.join(tmp, "curso.json");
  const args = [`${origin}/curso/aula/1`, "--headless", "--perfil", path.join(tmp, "perfil"), "--tempo", "8", "--pausa", "0", "--saida", out, "--eventos"];
  if (chromium) args.push("--navegador", "chromium", "--executavel", chromium);
  const lines = [], original = console.log;
  console.log = (m) => lines.push(String(m));
  let code;
  try { code = await cs.main(args); } finally { console.log = original; }
  assert.equal(code, 0, lines.join("\n"));
  const aulas = Object.fromEntries(JSON.parse(fs.readFileSync(out, "utf8")).aulas.map((a) => [a.ordem, a]));
  assert.deepEqual(Object.values(aulas).map((a) => [a.ordem, a.tipo, a.url.replace(origin, "")]), [
    [1, "video", "/v/1.mp4?token=a"], [2, "video", "/arquivo?id=2"], [3, "video", "/v/3.mp4?assinatura=z"], [4, "video", "/v/4-1080.mp4"],
    [5, undefined, "https://www.youtube.com/watch?v=aqz-KE-bpKQ"], [6, "pagina", "https://player.vimeo.com/video/0?h=8272103f6e"],
    [7, "hls", "/v/7/master.m3u8"]], lines.join("\n"));
  assert.equal(aulas[1].cabecalhos.Referer, `${origin}/curso/aula/1`);
  assert.deepEqual(aulas[6].cabecalhos, { Referer: `${origin}/curso/aula/6` });
  const errors = lines.filter((l) => l.startsWith(cs.EVENT_PREFIX)).map((l) => JSON.parse(l.slice(cs.EVENT_PREFIX.length))).filter((e) => e.tipo === "aula" && !e.ok);
  assert.match(errors.find((e) => e.ordem === 8).erro, /protegido por DRM/);
  assert.match(errors.find((e) => e.ordem === 9).erro, /nenhum vídeo reconhecido/);
});

for (const entry of ["pela aula", "pela página do curso, com login", "por níveis sem links"]) test(`ponta a ponta: curso em níveis com seções em sanfona e próximo módulo (${entry})`, { skip: !hasPlaywright() && "playwright-core não instalado" }, async (t) => {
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

  const titles = ["Introdução", "Arquitetura", "Gateway A", "Gateway B", "Gateway C", "Fila", "Retry", "Unitários", "Ponta a ponta"];
  const expected = [11, 12, 13, 14, 15, 21, 22, 31, 32].map((n, i) => [i + 1, titles[i], `Nível ${String(n)[0]}`, `/v/${n}/playlist.m3u8`]);
  const lean = (list) => list.map((a) => [a.ordem, a.titulo, a.modulo, new URL(a.url).pathname]);
  const contents = [base[0].replace("/sala/nivel-1", "/conteudos"), ...base.slice(1)];
  const capture = async (args) => {
    const out = path.join(tmp, "niveis.json");
    assert.equal(await cs.main([...args, "--saida", out]), 0);
    return JSON.parse(fs.readFileSync(out, "utf8"));
  };

  if (entry === "pela aula") {
    assert.deepEqual(lean((await capture(base)).aulas), expected);
    // Só a primeira página, com as seções como módulos.
    assert.deepEqual(lean((await capture([...base, "--so-esta-pagina", "--aulas", "3"])).aulas), [[3, "Gateway A", "API Gateway", "/v/13/playlist.m3u8"]]);
  } else if (entry === "pela página do curso, com login") {
    // Abre cada nível recolhido e chega às mesmas aulas, na mesma ordem.
    gated = true; // e com o login no caminho: a plataforma leva para a página inicial, e o scraper volta para o curso
    const fromContents = await capture([...contents, "--login", "--tempo-lista", "60"]);
    assert.equal(fromContents.curso, "Curso em Níveis");
    assert.deepEqual(lean(fromContents.aulas), expected);
  } else {
    plain = true; // entra pela primeira aula
    assert.deepEqual(lean((await capture([...contents, "--login", "--tempo-lista", "60", "--aulas", "1,9"])).aulas), [expected[0], expected[8]]);
  }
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

test("ponta a ponta: parar no meio grava as aulas já capturadas, sem a que pode estar com o vídeo de outra", { skip: !hasPlaywright() && "playwright-core não instalado" }, async (t) => {
  // A aula 3 recebe o vídeo da 1; a 4 é texto; a 6 em diante nunca responde, para a captura ficar no meio.
  const names = ["Início", "Dois", "Três", "Quatro", "Cinco", "Seis", "Sete", "Oito"];
  const site = await listen((req, res) => {
    const file = req.url.split("?")[0], n = +(/^\/aula\/(\d)/.exec(file) || [])[1];
    res.setHeader("Content-Type", n ? "text/html; charset=utf-8" : "application/vnd.apple.mpegurl");
    if (!n) return res.end(VOD);
    if (n >= 6) return undefined;
    return res.end(`<!doctype html><title>${names[n - 1]} | Violão | Escola</title><main><h1>${names[n - 1]}</h1>${n === 4 ? `<p>${"Leitura sem vídeo. ".repeat(20)}</p>` : `<video width="640" height="360"></video><script>fetch("/v${n === 3 ? 1 : n}/playlist.m3u8?expires=1999999999")</script>`}</main>
      <aside>${[1, 2, 3, 4, 5, 6, 7, 8].map((i) => `${{ 1: "<section><h3>Começo</h3>", 5: "</section><section><h3>Final</h3>" }[i] || ""}<a href="/aula/${i}"><span>${names[i - 1]}</span><span>00:0${i}:00</span></a>`).join("")}</aside>`);
  });
  const tmp = fs.mkdtempSync(path.join(os.tmpdir(), "parar-"));
  t.after(() => { site.closeAllConnections(); site.close(); fs.rmSync(tmp, { recursive: true, force: true, maxRetries: 5 }); });
  const start = (name, stopAt) => {
    const out = path.join(tmp, name + ".json"), events = [];
    const args = [path.join(__dirname, "course-scraper.js"), `http://127.0.0.1:${site.address().port}/aula/1`, "--headless", "--eventos", "--parar-pela-entrada", "--tempo", "5", "--saida", out, "--perfil", path.join(tmp, name)];
    if (chromium) args.push("--navegador", "chromium", "--executavel", chromium);
    const child = require("node:child_process").spawn(process.execPath, args);
    t.after(() => child.kill());
    let text = "";
    child.stdout.setEncoding("utf8").on("data", (d) => {
      const lines = (text += d).split("\n"); text = lines.pop();
      for (const l of lines) if (l.startsWith(cs.EVENT_PREFIX)) events.push(JSON.parse(l.slice(cs.EVENT_PREFIX.length)));
      if (stopAt(events) && !child.stdin.writableEnded) child.stdin.end();
    });
    return new Promise((r) => child.on("exit", (code) => r({ code, out, events })));
  };
  const [half, early] = await Promise.all([start("meio", (e) => e.filter((x) => x.tipo === "aula").length === 5), start("cedo", (e) => e.some((x) => x.tipo === "inicio"))]);
  assert.equal(half.code, 130);
  const saved = JSON.parse(fs.readFileSync(half.out, "utf8"));
  assert.equal(saved.curso, "Violão");
  assert.deepEqual(saved.aulas.map((a) => [a.ordem, a.titulo, a.modulo, new URL(a.url).pathname]), [[2, "Dois", "Começo", "/v2/playlist.m3u8"], [5, "Cinco", "Final", "/v5/playlist.m3u8"]]);
  const end = half.events.at(-1); // depois do fim, a captura interrompida não escreve mais nada
  assert.deepEqual([end.tipo, end.ok, end.total, end.parcial, end.semLink, end.expira], ["fim", 2, 7, true, [1, 3], "2033-05-18T03:33:19.000Z"]);
  // Sem nenhum link ainda, não há o que gravar.
  assert.equal(early.code, 130);
  assert.ok(!fs.existsSync(early.out) && !early.events.some((e) => e.tipo === "fim"));
});

for (const starts of [["/curso/unica/aula", "/curso/menu/sala/m3/aula/2", "/curso/menu/sala/m2"], ["/curso/semlink/sala/m2", "/jornada/niveis/sala/m3/aula/2"],
  ["/jornada/niveis/sala/m2", "/curso/corrente/sala/m3", "/c/passos/3"]]) test(`ponta a ponta: partindo do meio ou do fim, a lista começa pela primeira aula do curso (${starts.join(", ")})`, { skip: !hasPlaywright() && "playwright-core não instalado" }, async (t) => {
  const names = { 1: ["Boas-vindas", "Instalação"], 2: ["Variáveis", "Funções"], 3: ["Projeto", "Encerramento"] };
  const lessons = (list) => list.map((x) => `<button><span>${x}</span><span>00:01:00</span></button>`).join("");
  const link = (href, text) => `<a href="${href}">${text}</a>`;
  const next = (href) => link(href, "Próximo conteúdo - módulo");
  const site = await listen((req, res) => {
    const route = req.url.split("?")[0], [, kind, course, , id] = route.split("/"), n = +(/^m(\d)$/.exec(id || "") || [])[1];
    const at = (k) => `/${kind}/${course}/sala/m${k}`;
    let body = "";
    if (route === "/jornada/niveis/conteudos") {
      // Página do curso com os níveis recolhidos, um de cada vez.
      body = `<main><h1>Curso</h1>${[1, 2, 3].map((k) => `<div><button aria-expanded="false" data-n="${k}">NÍVEL ${k}<span>2 AULAS</span></button><div></div></div>`).join("")}</main>
        <script>for (const b of document.querySelectorAll("button")) b.onclick = () => { for (const o of document.querySelectorAll("button")) {
          o.setAttribute("aria-expanded", o === b); o.nextElementSibling.innerHTML = o === b ? '<a href="/jornada/niveis/sala/m' + o.dataset.n + '">Aulas</a>' : ""; } };</script>`;
    } else if (kind === "curso" && course === "unica") {
      body = `<main><h1>Aula</h1><video></video></main><aside>${lessons([...names[1], ...names[2], ...names[3]])}</aside>`;
    } else if (n) {
      const extra = {
        // Menu com todos os módulos, depois do caminho da página, que aponta o módulo atual.
        menu: `<nav>${link(at(n), "Módulo atual")}</nav><ul>${[1, 2, 3].map((k) => `<li>${link(at(k), "Módulo " + k)}</li>`).join("")}</ul>`,
        // O módulo aberto aparece no menu sem link.
        semlink: `<ul>${[1, 2, 3].map((k) => `<li>${k === n ? "Módulo " + k : link(at(k), "Módulo " + k)}</li>`).join("")}</ul>`,
        // Só o "Próximo"; o do último nível leva a outro curso.
        niveis: next(n < 3 ? at(n + 1) : "/jornada/outro/visao-geral"),
        // Só "anterior" e "próximo", sem página do curso.
        corrente: (n > 1 ? link(at(n - 1), "Módulo anterior") : "") + (n < 3 ? next(at(n + 1)) : ""),
      }[course];
      body = `<main><h1>Módulo ${n}</h1><video></video></main><aside>${lessons(names[n])}${extra}</aside>`;
    } else if (/^\/c\/passos\/\d$/.test(route)) {
      // Endereços sem o molde de módulo.
      const k = +route.slice(-1);
      body = `<main><h1>Módulo ${k}</h1><video></video></main><aside>${lessons(names[k])}${k > 1 ? link(`/c/passos/${k - 1}`, "Módulo anterior") : ""}${k < 3 ? next(`/c/passos/${k + 1}`) : ""}</aside>`;
    }
    res.writeHead(body ? 200 : 404, { "Content-Type": "text/html; charset=utf-8" });
    res.end(`<!doctype html><title>Curso</title>${body || "<p>Não encontrada</p>"}`);
  });
  const tmp = fs.mkdtempSync(path.join(os.tmpdir(), "scraper-inicio-"));
  t.after(() => { site.close(); fs.rmSync(tmp, { recursive: true, force: true, maxRetries: 5 }); });
  const engine = process.env.COURSE_SCRAPER_FIREFOX ? ["--navegador", "firefox"] : chromium ? ["--navegador", "chromium", "--executavel", chromium] : [];
  const wrong = [];
  for (const start of starts) {
    const out = path.join(tmp, "lista.json");
    fs.rmSync(out, { force: true });
    const code = await cs.main([`http://127.0.0.1:${site.address().port}${start}`, "--headless", "--perfil", path.join(tmp, "perfil"), "--tempo-lista", "8", "--somente-lista", "--saida", out, ...engine]);
    const got = code ? [] : JSON.parse(fs.readFileSync(out, "utf8")).aulas.map((a) => a.titulo);
    if (got.join() !== [...names[1], ...names[2], ...names[3]].join()) wrong.push(`${start}: ${got.join(", ")}`);
  }
  assert.deepEqual(wrong, []);
});

// Um curso de formatos diferentes de página: [nome do formato, cabeçalho do módulo, como as aulas entram no bloco].
const MODULE_COURSE = [["Boas-vindas", 2], ["Primeiros acordes", 5], ["Ritmo", 1], ["Ritmo avançado", 4], ["Repertório", 3]]
  .map(([name, n], m) => ({ name, lessons: Array.from({ length: n }, (_, i) => `Tema ${m + 1}.${i + 1}`) }));
const MODULE_PAGES = (() => {
  const time = (i) => `00:0${i + 1}:07`, li = (t, i) => `<li><span>${t}</span><span>${time(i)}</span></li>`;
  const link = (t, i) => `<a href="/curso/aula/${t.replace(/\D/g, "")}">${t}</a>`, div = (t, i) => `<div class="linha"><p>${t}</p><small>${time(i)}</small></div>`;
  const each = (f) => MODULE_COURSE.map(f).join(""), top = "<h1>Violão</h1><h2>Conteúdo do curso</h2><p>Estude no seu ritmo.</p>";
  return {
    "div sem título semântico": top + each((m) => `<div class="mod"><div class="cab">${m.name}</div><ul>${m.lessons.map(li).join("")}</ul></div>`),
    "quantidade colada ao nome": top + each((m) => `<div><button>${m.name}<span>${m.lessons.length}</span></button><ul>${m.lessons.map(li).join("")}</ul></div>`),
    "quantidade e tempo no cabeçalho": top + each((m) => `<div><div class="cab"><span>${m.name}</span><span>${m.lessons.length} aulas</span><span>01:10:00</span></div><ul>${m.lessons.map(li).join("")}</ul></div>`),
    "quantidade no mesmo texto": top + each((m) => `<section><h3>${m.name} (${m.lessons.length} aulas)</h3>${m.lessons.map(div).join("")}</section>`),
    "só o primeiro com título semântico": top + each((m, i) => `<div>${i ? `<div class="cab">${m.name}</div>` : `<h3>${m.name}</h3>`}<ul>${m.lessons.map(li).join("")}</ul></div>`),
    "módulo aberto com outras classes": top + each((m, i) => `<div><div class="p-4 flex ${i === 1 ? "bg-blue" : "bg-gray"}"><strong>${m.name}</strong></div><ul>${m.lessons.map(li).join("")}</ul></div>`),
    "soltos no mesmo bloco": `${top}<div>${each((m) => `<div class="t">${m.name}</div>${m.lessons.map(div).join("")}`)}</div>`,
    "descrição em cada módulo": top + each((m) => `<div><div class="cab">${m.name}</div><div><p>Sobre ${m.name.toLowerCase()}, com exercícios.</p><ul>${m.lessons.map(li).join("")}</ul></div></div>`),
    "etiqueta repetida": top + each((m, i) => `<div><div><span>Trilha básica</span><b>Módulo ${i + 1}</b><span>${m.name}</span></div><ul>${m.lessons.map(li).join("")}</ul></div>`),
    "tópicos dentro do módulo": top + each((m, i) => `<div><div>Módulo ${i + 1} - ${m.name}</div><div>${m.lessons.map((t, n) => (n % 2 ? "" : `<h5>Tópico ${n}</h5>`) + div(t, n)).join("")}</div></div>`),
    "links sem duração": top + each((m) => `<div><div class="cab">${m.name}</div><nav>${m.lessons.map(link).join("")}</nav></div>`),
    "tabela": `${top}<table>${each((m) => `<tr><th colspan="2">${m.name}</th></tr>${m.lessons.map((t, i) => `<tr class="aula"><td>${t}</td><td>${time(i)}</td></tr>`).join("")}`)}</table>`,
    "módulos fechados no CSS": top + each((m, i) => `<div><div class="cab">${m.name}<i>${m.lessons.length}</i></div><ul style="display:${i ? "none" : "block"}">${m.lessons.map(li).join("")}</ul></div>`),
    "details": top + each((m, i) => `<details ${i ? "" : "open"}><summary>${m.name}</summary><ul>${m.lessons.map(li).join("")}</ul></details>`),
    "aula assistida com outra classe": top + each((m) => `<div><div class="cab">${m.name}</div><ul>${m.lessons.map((t, i) => li(t, i).replace("<li>", `<li class="item${i ? "" : " completed"}">`)).join("")}</ul></div>`),
    "aula solta antes do primeiro módulo": `${top}<div>${div("Aviso", 0)}${each((m) => `<h4>${m.name}</h4>${m.lessons.map(div).join("")}`)}</div>`,
    "sem módulos": `${top}<ul>${each((m) => m.lessons.map(li).join(""))}</ul>`,
  };
})();
test("módulos: o cabeçalho de cada grupo de aulas é reconhecido em qualquer formato de página", { skip: !hasPlaywright() && "playwright-core não instalado" }, async (t) => {
  const engine = process.env.COURSE_SCRAPER_FIREFOX ? "firefox" : "chromium", playwright = cs.loadPlaywright();
  const browser = await playwright[engine].launch(engine === "chromium" && (chromium ? { executablePath: chromium } : { channel: "chrome" }) || {});
  t.after(() => browser.close());
  const page = await browser.newPage(), site = await listen((_, res) => { res.setHeader("Content-Type", "text/html; charset=utf-8"); res.end("<!doctype html><title>Curso</title><main></main>"); });
  t.after(() => site.close());
  await page.goto(`http://127.0.0.1:${site.address().port}/curso`);
  const wrong = {};
  for (const [shape, html] of Object.entries(MODULE_PAGES)) {
    await page.evaluate((body) => { document.querySelector("main").innerHTML = body; }, html);
    const aulas = cs.cleanModules((await cs.evaluateList(page, {})).aulas);
    const got = aulas.map((a) => `${a.modulo} > ${a.titulo}`), name = (m, i) => shape === "sem módulos" ? "" : shape === "tópicos dentro do módulo" ? `Módulo ${i + 1} - ${m.name}` : m.name;
    const expected = [...(/^aula solta/.test(shape) ? [" > Aviso"] : []), ...MODULE_COURSE.flatMap((m, i) => m.lessons.map((l) => `${name(m, i)} > ${l}`))];
    if (got.join("|") !== expected.join("|")) wrong[shape] = got;
  }
  // Módulos que só mostram as aulas ao abrir, um de cada vez e sem nada na página que diga que são recolhíveis.
  const opening = {
    "blocos clicáveis": (m, i, rows, open) => `<div><div class="cab ${open ? "aberto" : ""}" style="cursor:pointer" onclick="abrir(${i})"><p>${m.name}</p><span>${m.lessons.length}</span></div>${open ? `<div><ul>${rows}</ul></div>` : ""}</div>`,
    "botões soltos": (m, i, rows, open) => `<button onclick="abrir(${i})">${m.name}</button>${open ? `<ul>${rows}</ul>` : ""}`,
    "details vazio": (m, i, rows, open) => `<details ${open ? "open" : ""}><summary onclick="event.preventDefault(); abrir(${i})">${m.name}</summary>${open ? `<ul>${rows}</ul>` : ""}</details>`,
  };
  const row = (l, i) => `<li><span>${l}</span><span>00:0${i + 1}:07</span></li>`;
  for (const [shape, block] of Object.entries(opening)) {
    const states = MODULE_COURSE.map((_, on) => "<h1>Violão</h1><div>" + MODULE_COURSE.map((m, i) => block(m, i, m.lessons.map(row).join(""), i === on)).join("") + "</div>");
    await page.evaluate((all) => { window.abrir = (i) => { document.querySelector("main").innerHTML = all[i]; }; window.abrir(1); }, states);
    const got = cs.cleanModules((await cs.readPage(page, {})).aulas).map((a) => `${a.modulo} > ${a.titulo}`);
    if (got.join("|") !== MODULE_COURSE.flatMap((m) => m.lessons.map((l) => `${m.name} > ${l}`)).join("|")) wrong[shape] = got;
  }
  // Abas acima de uma lista sem módulos não são módulos, e nada é clicado.
  await page.evaluate((rows) => { document.querySelector("main").innerHTML = `<div><button onclick="window.clicou = 1">Aulas</button><button onclick="window.clicou = 1">Materiais</button><button onclick="window.clicou = 1">Comentários</button><ul>${rows}</ul></div>`; }, MODULE_COURSE[1].lessons.map(row).join(""));
  const tabs = cs.cleanModules((await cs.readPage(page, {})).aulas);
  if (tabs.length !== 5 || tabs.some((a) => a.modulo) || (await page.evaluate(() => window.clicou))) wrong.abas = tabs;
  assert.deepEqual(wrong, {});
});

const SHAPE_GROUPS = [["id", "slug", "solto"], ["semtempo", "umporvez", "sanfona"], ["botoes", "livre"], ["livrecontada", "livresanfona"]];
for (const group of SHAPE_GROUPS) test(`ponta a ponta: aula não vira módulo, seja qual for o endereço das aulas na plataforma (${group.join(", ")})`, { skip: !hasPlaywright() && "playwright-core não instalado" }, async (t) => {
  // 24 módulos com números diferentes de aulas, como no curso em que cada aula era contada como um módulo.
  const sizes = Array.from({ length: 24 }, (_, i) => 2 + (i % 3));
  const modules = sizes.map((n, m) => ({ name: `Módulo ${m + 1} - Assunto ${m + 1}`, lessons: Array.from({ length: n }, (_, i) => ({ id: m * 10 + i + 1, m, title: `${String(i + 1).padStart(2, "0")}. Tema ${m + 1}.${i + 1}` })) }));
  // Módulos sem número no nome, de 3 a 31 aulas, com um opcional: formato comum nas páginas públicas dos cursos.
  const topics = ["Primeiros passos", "Fundamentos da ferramenta", "Projeto - Atendimento com aprovação", "Integrações", "Bancos de dados", "(Opcional) Publicação automática", "Encerramento"];
  const named = [3, 13, 8, 31, 6, 5, 17].map((n, m) => ({ name: topics[m], lessons: Array.from({ length: n }, (_, i) => ({ id: m * 40 + i + 1, m, title: `Conteúdo ${m + 1}.${i + 1}` })) }));
  const courseOf = (kind) => /^livre/.test(kind) ? named : modules;
  const lessonsOf = (kind) => courseOf(kind).flatMap((m) => m.lessons);
  const time = (l) => `00:${String(l.id % 60).padStart(2, "0")}:07`;
  const shapes = {
    id: (l) => `/curso/id/aula/${l.id}`, // cada aula no endereço em que outras plataformas põem o módulo
    slug: (l) => `/curso/slug/aula/${l.id}/tema-${l.id}`,
    solto: (l) => `/curso/solto/aula/${l.id}`, // títulos dos módulos soltos no mesmo bloco das aulas
    semtempo: (l) => `/curso/semtempo/modulo-${l.m + 1}/aula-${l.id}`,
    umporvez: (l) => `/curso/umporvez/aula/${l.id}`, // o menu só traz as aulas do módulo aberto, e links soltos para as outras
    sanfona: (l) => `/curso/sanfona/aula/${l.id}`, // só o módulo da aula aberto; os outros, sem o número de aulas, carregados ao abrir
    botoes: (l) => `/curso/botoes/aula/${l.id}`, // linhas sem link, com o título da aula aberta diferente
    livre: (l) => `/curso/livre/aula/${l.id}`,
    livrecontada: (l) => `/curso/livrecontada/aula/${l.id}`, // sanfona com o número de aulas de cada módulo
    livresanfona: (l) => `/curso/livresanfona/aula/${l.id}`, // sanfona sem número no nome nem quantidade
  };
  assert.deepEqual(SHAPE_GROUPS.flat(), Object.keys(shapes)); // nenhum formato fica sem teste
  let visits = 0;
  const site = await listen((req, res) => {
    const route = req.url.split("?")[0], kind = route.split("/")[2], href = shapes[kind], modules = courseOf(kind), all = lessonsOf(kind);
    const open = href && all.find((l) => href(l) === route);
    res.writeHead(href ? 200 : 404, { "Content-Type": "text/html; charset=utf-8" });
    if (!href) { res.end("<p>Não encontrada</p>"); return; }
    visits++;
    const row = (l) => kind === "botoes" ? `<div class="linha"><span>${l === open ? "Assistindo agora: " : ""}${l.title}</span><span>${time(l)}</span></div>`
      : `<a class="aula" href="${href(l)}"><span>${l.title}</span>${kind === "semtempo" ? "" : `<span>${time(l)}</span>`}</a>`;
    const block = (m) => kind === "solto" ? `<h3>${m.name}</h3>${m.lessons.map(row).join("")}`
      : /sanfona|contada/.test(kind) ? `<div><button aria-expanded="${m.lessons.includes(open)}">${m.name}${kind === "livrecontada" ? `<span>${m.lessons.length} aulas</span>` : ""}</button><div data-html='${m.lessons.map(row).join("")}'>${m.lessons.includes(open) ? m.lessons.map(row).join("") : ""}</div></div>`
      : `<section><h3>${m.name}</h3><div class="lista">${m.lessons.map(row).join("")}</div></section>`;
    const menu = kind === "umporvez" && open ? block(modules[open.m]) + `<p>${all.map((l) => `<a href="${href(l)}">${l.id}</a>`).join(" ")}</p>` : modules.map(block).join("")
      + (kind === "botoes" ? `<p>${all.map((l) => `<a href="${href(l)}">${l.id}</a>`).join(" ")}</p>` : "");
    res.end(`<!doctype html><title>${open ? open.title : "Curso n8n"}</title><style>span { display: block }</style>${open ? `<main><h1>${open.title}</h1><video></video></main>` : "<h1>Curso n8n</h1>"}<aside><h2>Conteúdo do curso</h2>${menu}</aside>
      <script>for (const b of document.querySelectorAll("button")) b.onclick = () => { b.setAttribute("aria-expanded", "true"); b.nextElementSibling.innerHTML = b.nextElementSibling.dataset.html; };</script>`);
  });
  const tmp = fs.mkdtempSync(path.join(os.tmpdir(), "scraper-modulos-"));
  t.after(() => { site.close(); fs.rmSync(tmp, { recursive: true, force: true, maxRetries: 5 }); });
  const engine = process.env.COURSE_SCRAPER_FIREFOX ? ["--navegador", "firefox"] : chromium ? ["--navegador", "chromium", "--executavel", chromium] : [];
  const wrong = [];
  const only = (process.env.COURSE_SCRAPER_SHAPES || "").split(",").filter(Boolean); // para repetir só alguns casos
  for (const [kind, start] of [...Object.keys(shapes).map((k) => [k, shapes[k](lessonsOf(k)[40])]), ["id", "/curso/id"]].filter(([k]) => group.includes(k) && (!only.length || only.includes(k)))) {
    const out = path.join(tmp, "lista.json");
    const expected = courseOf(kind).flatMap((m) => m.lessons.map((l) => `${m.name} > ${l.title}`));
    fs.rmSync(out, { force: true });
    visits = 0;
    const code = await cs.main([`http://127.0.0.1:${site.address().port}${start}`, "--headless", "--perfil", path.join(tmp, "perfil"), "--tempo-lista", "15", "--somente-lista", "--saida", out, ...engine]);
    const got = code ? [] : JSON.parse(fs.readFileSync(out, "utf8")).aulas.map((a) => `${a.modulo} > ${a.titulo.replace("Assistindo agora: ", "")}`);
    const limit = kind === "umporvez" ? 26 : 4; // uma página por módulo, nunca uma por aula
    if (got.join("|") !== expected.join("|") || visits > limit)
      wrong.push(`${start}: ${got.length} aulas, ${new Set(got.map((g) => g.split(" > ")[0])).size} módulos, ${visits} páginas; ${got.filter((g, i) => g !== expected[i]).slice(0, 2)}`);
  }
  assert.deepEqual(wrong, []);
});

test("ponta a ponta: PDF, documentos e aulas de texto ficam de fora, sem virar falha", { skip: !hasPlaywright() && "playwright-core não instalado" }, async (t) => {
  const text = `<p>${"Texto para ler com calma. ".repeat(12)}</p>`;
  const pages = {
    1: ["Lendo PDF com Python", `<video src="/v/1.mp4" controls width="640" height="360"></video><p>${text}</p><a href="/apoio.pdf">Material</a>`],
    2: ["Artigo", text],
    3: ["Apostila", '<iframe src="/apostila.pdf" width="640" height="480"></iframe>'],
    4: ["Exercícios", '<p>Baixe o arquivo.</p><a href="/exercicios.docx?v=1">Baixar</a>'],
    5: ["Player desconhecido", `<iframe src="/quadro" width="640" height="360"></iframe>${text}`],
    6: ["Player demorado", `${text}<div id="p"></div><script>setTimeout(() => { p.innerHTML = '<video src="/v/6.mp4" controls width="640" height="360"></video>'; }, 6000)</script>`],
  };
  const site = await listen((req, res) => {
    const file = req.url.split("?")[0], n = +(/^\/curso\/aula\/(\d)$/.exec(file) || [])[1];
    res.writeHead(200, { "Content-Type": file.endsWith(".mp4") ? "video/mp4" : file.endsWith(".pdf") ? "text/plain" : "text/html; charset=utf-8" });
    res.end(!n ? "x" : `<!doctype html><title>Aula | Mistura | Escola</title><main><h1>${pages[n][0]}</h1>${pages[n][1]}</main>
      <aside>${Object.keys(pages).map((k) => `<a href="/curso/aula/${k}">${pages[k][0]}</a>`).join("")}<a href="/curso/aula/resumo.pdf">Resumo em PDF</a></aside>`);
  });
  const tmp = fs.mkdtempSync(path.join(os.tmpdir(), "scraper-texto-"));
  t.after(() => { site.close(); fs.rmSync(tmp, { recursive: true, force: true, maxRetries: 5 }); });
  const out = path.join(tmp, "curso.json");
  const args = [`http://127.0.0.1:${site.address().port}/curso/aula/3`, "--headless", "--perfil", path.join(tmp, "perfil"), "--tempo", "10", "--pausa", "0", "--saida", out, "--eventos"];
  if (process.env.COURSE_SCRAPER_FIREFOX) args.push("--navegador", "firefox");
  else if (chromium) args.push("--navegador", "chromium", "--executavel", chromium);
  const lines = [], original = console.log;
  console.log = (m) => lines.push(String(m));
  let code;
  try { code = await cs.main(args); } finally { console.log = original; }
  assert.equal(code, 0, lines.join("\n"));
  assert.deepEqual(JSON.parse(fs.readFileSync(out, "utf8")).aulas.map((a) => [a.ordem, a.titulo]), [[1, "Lendo PDF com Python"], [6, "Player demorado"]], lines.join("\n"));
  const events = lines.filter((l) => l.startsWith(cs.EVENT_PREFIX)).map((l) => JSON.parse(l.slice(cs.EVENT_PREFIX.length)));
  const end = events.find((e) => e.tipo === "fim");
  assert.deepEqual([end.ok, end.total, end.semLink], [2, 3, [5]], lines.join("\n"));
  for (const n of [2, 3, 4]) assert.deepEqual(events.filter((e) => e.tipo === "aula" && e.ordem === n).map((e) => e.erro), ["item sem vídeo (texto ou documento), ignorado"]);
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

test("isListedLesson, overlap e isLessonPage: aula não é módulo", () => {
  const at = "https://a.com/curso/x", list = (...links) => ({ listing: { aulas: links.map((l, i) => ({ titulo: "Aula " + i, link: l && at + l })) } });
  assert.ok(cs.isListedLesson(at + "/aula/2", [list("/aula/1", "/aula/2")]));
  assert.ok(cs.isListedLesson(at + "/aula/2/nome", [list("/aula/1/a", "/aula/2/b")]));
  assert.ok(!cs.isListedLesson(at + "/aula/3", [list("/aula/1", "/aula/2")]));
  // Módulo de verdade: várias aulas dentro do mesmo endereço.
  assert.ok(!cs.isListedLesson(at + "/sala/m1", [list("/sala/m1/aula/1", "/sala/m1/aula/2", "/sala/m2/aula/1", "/sala/m2/aula/2")]));
  assert.ok(!cs.isListedLesson(at + "/sala/m2", [list("", "")]));
  const ids = (...links) => cs.lessonIds(list(...links).listing.aulas).ids;
  assert.equal(cs.overlap(ids("/a?s=1", "/b?s=1"), ids("/a?s=2", "/b?s=2", "/c?s=2")), 1); // só a sessão mudou
  assert.equal(cs.overlap(ids("/ver?id=1", "/ver?id=2"), ids("/ver?id=3", "/ver?id=4")), 0);
  assert.ok(cs.isLessonPage(at + "/aula/1", list("/aula/1", "/aula/2").listing));
  assert.ok(!cs.isLessonPage(at + "/sala/m1", { ...list("/sala/m1/aula/1", "/sala/m1/aula/2").listing, title: "Aula 0 | Curso | Escola", heading: "Aula 0" }));
});

test("moduleKey e orderModules", () => {
  assert.deepEqual(cs.moduleKey("https://a.com/jornada/x/sala/fund/grupo/g/aula/1"), { template: "https://a.com/jornada/x/sala/", key: "https://a.com/jornada/x/sala/fund" });
  assert.equal(cs.moduleKey("https://a.com/classroom/x"), null);
  assert.deepEqual(cs.orderModules("s/2", [["s/2"], ["s/1", "s/2", "s/3"]]), ["s/1", "s/2", "s/3"]);
  assert.deepEqual(cs.orderModules("s/1", [["s/1"]]), ["s/1"]);
  // O módulo aberto, sem link no próprio menu, entra ao lado do vizinho.
  assert.deepEqual(cs.orderModules("s/2", [["s/1", "s/3"], ["s/2", "s/3"]]), ["s/1", "s/2", "s/3"]);
  assert.deepEqual(cs.orderModules("s/2", [["s/1", "s/3"], ["s/1", "s/2"]]), ["s/1", "s/2", "s/3"]);
  assert.deepEqual(cs.menuOrder([3, 1, 2, 3], 3), [1, 2, 3]);
  assert.deepEqual(cs.menuOrder([2, 1, 2, 3, 3], 2), [1, 2, 3]);
  assert.deepEqual(cs.menuOrder([1, 2, 3, 1], 2), [1, 2, 3]);
  assert.deepEqual(cs.menuOrder([], 1), []);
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

test("Flatpak: acha o navegador instalado e a pasta de dados dele", async (t) => {
  const home = fs.mkdtempSync(path.join(os.tmpdir(), "scraper-flatpak-"));
  t.after(() => fs.rmSync(home, { recursive: true, force: true }));
  const env = { FLATPAK_SYSTEM_DIR: path.join(home, "sistema") };
  const data = path.join(home, ".var", "app", "com.google.Chrome", "config", "google-chrome");
  assert.deepEqual(cs.userDataDirs("chrome", "linux", {}, home), [path.join(home, ".config", "google-chrome"), data]);
  assert.deepEqual(cs.userDataDirs("chrome", "linux", { CHROME_USER_DATA_DIR: "/x" }, home), ["/x"]);
  assert.equal(cs.userDataDirs("chrome", "win32", { LOCALAPPDATA: "L" }, "H").length, 1);
  assert.equal(cs.flatpakBrowser("chrome", "linux", env, home), undefined);
  fs.mkdirSync(path.join(home, ".local", "share", "flatpak", "app", "com.google.Chrome", "current"), { recursive: true });
  fs.mkdirSync(path.join(home, "sistema", "app", "com.brave.Browser", "current"), { recursive: true });
  assert.equal(cs.flatpakBrowser("chrome", "linux", env, home), "com.google.Chrome");
  assert.equal(cs.flatpakBrowser("brave", "linux", env, home), "com.brave.Browser");
  assert.equal(cs.flatpakBrowser("chrome", "win32", env, home), undefined);
  assert.equal(cs.flatpakBrowser("firefox", "linux", env, home), undefined);

  // O Chrome do Flatpak aberto, com a depuração remota ativada, é encontrado como o do sistema.
  const live = await listen(() => {});
  t.after(() => live.close());
  fs.mkdirSync(data, { recursive: true });
  fs.writeFileSync(path.join(data, "DevToolsActivePort"), `${live.address().port}\n/devtools/browser/x`);
  assert.deepEqual(await cs.openBrowsers("chrome", (name) => cs.userDataDirs(name, "linux", {}, home)), [{ name: "chrome", dir: data }]);
});

test("Flatpak: abre a janela própria, guarda o login e fecha o navegador",
  { skip: (!hasPlaywright() && "playwright-core não instalado") || (!chromium && "defina COURSE_SCRAPER_CHROMIUM") || (process.platform !== "linux" && "só Linux") }, async (t) => {
  const tmp = fs.mkdtempSync(path.join(os.tmpdir(), "scraper-flatpak-"));
  t.after(() => fs.rmSync(tmp, { recursive: true, force: true, maxRetries: 10, retryDelay: 300 }));
  const site = await listen((req, res) => { res.writeHead(200, { "Content-Type": "text/html", "Set-Cookie": "sessao=abc; Max-Age=9999" }); res.end(req.headers.cookie || "sem login"); });
  t.after(() => site.close());
  // No lugar do flatpak: confere os argumentos dele e abre o Chromium com o resto.
  const fake = path.join(tmp, "flatpak"), profile = path.join(tmp, "perfil");
  fs.writeFileSync(fake, `#!/bin/sh\n[ "$1 $2 $3 $4" = "run --die-with-parent --filesystem=${profile} com.google.Chrome" ] || exit 9\nshift 4\nexec "${chromium}" --no-sandbox "$@"\n`, { mode: 0o755 });
  fs.mkdirSync(profile);
  const { chromium: type } = require(fs.existsSync(path.join(__dirname, "node_modules", "playwright-core")) ? "playwright-core" : "playwright");
  const visit = async () => {
    const own = await cs.launchFlatpak({ chromium: type }, "com.google.Chrome", profile, [], true, fake);
    const page = own.context.pages()[0] || (await own.context.newPage());
    await page.goto(`http://127.0.0.1:${site.address().port}/`);
    const text = await page.textContent("body");
    const port = cs.activePort(fs.readFileSync(path.join(profile, "DevToolsActivePort"), "utf8"));
    await own.close();
    await assert.rejects(fetch(`http://127.0.0.1:${port}/json/version`)); // não sobra navegador aberto
    return text;
  };
  assert.equal(await visit(), "sem login");
  assert.equal(await visit(), "sessao=abc");
  await assert.rejects(cs.launchFlatpak({ chromium: type }, "com.outro.App", profile, [], true, fake), /^Error: Failed to launch/);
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

test("claim: uma captura por aba e por perfil; a marca de uma captura encerrada não vale", async (t) => {
  const dir = fs.mkdtempSync(path.join(os.tmpdir(), "scraper-uso-"));
  const other = spawn(process.execPath, ["-e", "setInterval(() => {}, 1000)"], { stdio: "ignore" });
  const gone = new Promise((resolve) => other.once("exit", resolve));
  t.after(() => { other.kill(); fs.rmSync(dir, { recursive: true, force: true }); });
  assert.ok(cs.claim("aba-A", dir));
  assert.ok(!cs.othersCapturing(dir)); // a desta própria captura não conta
  fs.writeFileSync(path.join(dir, "aba-B"), String(other.pid));
  fs.writeFileSync(path.join(dir, "perfil-perfil"), String(other.pid));
  assert.ok(cs.othersCapturing(dir));
  assert.ok(!cs.claim("aba-B", dir));
  cs.release("aba-B", dir); // só quem marcou pode soltar
  assert.ok(fs.existsSync(path.join(dir, "aba-B")));
  assert.deepEqual(cs.freeProfile(path.join("p", "perfil"), dir), { folder: path.join("p", "perfil") + "-janela2", number: 2 });
  other.kill(); await gone;
  assert.ok(!cs.othersCapturing(dir));
  assert.ok(cs.claim("aba-B", dir));
  assert.deepEqual(cs.freeProfile(path.join("p", "perfil"), dir), { folder: path.join("p", "perfil"), number: 1 });
  cs.release("aba-A", dir);
  assert.deepEqual(fs.readdirSync(dir).sort(), ["aba-B", "perfil-perfil", "perfil-perfil-janela2"]);
});

test("duas capturas ao mesmo tempo: abas próprias no navegador já aberto e perfis próprios sem ele",
  { skip: (!hasPlaywright() && "playwright-core não instalado") || (!chromium && "defina COURSE_SCRAPER_CHROMIUM") || (process.platform !== "linux" && "só Linux") }, async (t) => {
  let playerOrigin = "";
  const player = await listen((req, res) => {
    const id = req.url.split("?")[0].split("/")[2];
    const media = req.url.startsWith("/v/");
    res.writeHead(200, { "Content-Type": media ? "application/vnd.apple.mpegurl" : "text/html" });
    res.end(media ? "#EXTM3U\n#EXT-X-STREAM-INF:BANDWIDTH=1000\n720p/video.m3u8\n" : EMBED_HTML.replace(/N/g, id));
  });
  playerOrigin = `http://localhost:${player.address().port}`;
  // Dois cursos da mesma plataforma; os vídeos de cada um têm o nome do curso.
  const site = await listen((req, res) => {
    res.writeHead(200, { "Content-Type": "text/html; charset=utf-8" });
    const course = req.url.split("/")[2] || "";
    res.end(course ? COURSE_HTML.replaceAll("/curso/aula/", `/jornada/${course}/aula/`).replaceAll("PLAYER/embed/", `PLAYER/embed/${course}-`).replaceAll("PLAYER", playerOrigin) : "<title>Início</title>");
  });
  const origin = `http://127.0.0.1:${site.address().port}`;
  const tmp = fs.mkdtempSync(path.join(os.tmpdir(), "scraper-duas-"));
  const data = path.join(tmp, "dados");
  const browser = spawn(chromium, ["--headless", "--no-sandbox", "--no-first-run", "--remote-debugging-port=0", `--user-data-dir=${data}`, `${origin}/jornada/alfa/aula/1`], { stdio: "ignore" });
  const exited = new Promise((resolve) => browser.once("exit", resolve));
  t.after(async () => { browser.kill(); await exited; player.close(); site.close(); fs.rmSync(tmp, { recursive: true, force: true, maxRetries: 10, retryDelay: 300 }); });
  const portFile = path.join(data, "DevToolsActivePort");
  for (let i = 0; i < 100 && !fs.existsSync(portFile); i++) await new Promise((r) => setTimeout(r, 100));
  const port = cs.activePort(fs.readFileSync(portFile, "utf8"));
  const targets = async () => (await (await fetch(`http://127.0.0.1:${port}/json/list`)).json()).filter((x) => x.type === "page").map((x) => `${x.id} ${x.url}`).sort();
  for (let i = 0; i < 50 && !(await targets()).some((x) => x.includes("/jornada/")); i++) await new Promise((r) => setTimeout(r, 100));
  const opened = await targets();

  // HOME próprio: as marcas e os perfis das capturas ficam na pasta do teste.
  const start = (course, extra, env = {}) => {
    const out = path.join(tmp, `${course}.json`);
    const child = spawn(process.execPath, [path.join(__dirname, "course-scraper.js"), `${origin}/jornada/${course}/aula/1`, "--eventos", "--tempo", "8", "--saida", out, ...extra],
      { stdio: ["ignore", "pipe", "pipe"], env: { ...process.env, HOME: tmp, CHROME_USER_DATA_DIR: data, ...env } });
    const run = { text: "", out };
    let begun;
    run.begun = new Promise((resolve) => { begun = resolve; });
    child.stdout.on("data", (d) => { run.text += d; if (run.text.includes('"tipo":"aula"')) begun(); });
    child.stderr.on("data", (d) => { run.text += d; });
    run.ended = new Promise((resolve) => child.once("exit", (code) => { begun(); resolve(code); }));
    run.videos = () => JSON.parse(fs.readFileSync(out, "utf8")).aulas.map((a) => new URL(a.url).pathname.split("/")[2]);
    return run;
  };
  const both = async (extra) => {
    const first = start("alfa", [...extra, "--pausa", "3"]);
    await first.begun;
    const second = start("beta", [...extra, "--pausa", "0.1"]);
    assert.equal(await second.ended, 0, second.text);
    assert.equal(await first.ended, 0, first.text);
    assert.deepEqual(first.videos(), ["alfa-1", "alfa-2", "alfa-4"]);
    assert.deepEqual(second.videos(), ["beta-1", "beta-2", "beta-4"]);
    assert.deepEqual(fs.readdirSync(path.join(tmp, ".video-downloader-scraper", "em-uso")), []);
    return [first.text, second.text];
  };
  const [, parallel] = await both(["--navegador-aberto"]);
  assert.match(parallel, /numa janela nova do navegador, em paralelo/);
  assert.deepEqual(await targets(), opened); // a aba do primeiro voltou e a janela do segundo fechou

  const [, separate] = await both(["--headless", "--navegador", "chromium", "--executavel", chromium]);
  assert.match(separate, /perfil separado \(2\)/);
  assert.ok(fs.existsSync(path.join(tmp, ".video-downloader-scraper", "perfil-chromium-janela2")));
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
  assert.deepEqual(await cs.openBrowsers("chrome", (name) => cs.userDataDirs(name, process.platform, { LOCALAPPDATA: tmp, XDG_CONFIG_HOME: tmp }, tmp)), []);
  const live = await listen(() => {});
  t.after(() => live.close());
  fs.writeFileSync(path.join(dir, "DevToolsActivePort"), `${live.address().port}\n/devtools/browser/x`);
  assert.deepEqual((await cs.openBrowsers("msedge", (name) => cs.userDataDirs(name, process.platform, { LOCALAPPDATA: tmp, XDG_CONFIG_HOME: tmp }, tmp))).map((b) => b.name), ["chrome"]);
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

test("catálogo: páginas de curso de outras plataformas", { skip: !hasPlaywright() && "playwright-core não instalado" }, async (t) => {
  const faq = '<h2>Perguntas frequentes</h2><details><summary>Tem certificado?</summary><ul><li>Sim, digital</li><li>Sim, impresso</li></ul></details>';
  const pages = {
    // Módulos com aria-expanded, conteúdo criado só ao abrir, seções escondidas atrás de um botão (como na Udemy).
    "/curso-de-react": `<nav><button aria-expanded="false">Categorias</button></nav><main><h1>React do zero</h1><h2>Conteúdo do curso</h2><div id="l"></div><button id="m">Mais 2 seções</button></main>${faq}<script>
      const data=[["Introdução",[["Boas-vindas","02:05"],["Instalando o Node","1:05:30"]]],["Hooks",[["useState","07:00"],["Material de apoio",""]]],["Rotas",[["Router","09:41"]]]];
      const add=([n,a],i)=>{l.insertAdjacentHTML("beforeend",'<div class="panel"><div><button aria-controls="p'+i+'" aria-expanded="false"><span>'+n+'</span></button><span>'+a.length+' aulas • 1h 7m</span></div><div id="p'+i+'"></div></div>');
        l.lastChild.querySelector("button").onclick=(e)=>{const b=e.currentTarget,o=b.getAttribute("aria-expanded")!=="true";b.setAttribute("aria-expanded",o);setTimeout(()=>{document.getElementById("p"+i).innerHTML=o?"<ul>"+a.map(([x,d])=>"<li><div><span>"+x+"</span><button>Visualizar</button><span>"+d+"</span></div></li>").join("")+"</ul>":""},150)}};
      add(data[0],0);m.onclick=()=>{add(data[1],1);add(data[2],2);m.remove()}</script>`,
    // details/summary, com o tempo em minutos e uma aula com o título partido.
    "/curso-de-java": `<main><h1>Java completo</h1><details open><summary>Módulo 1 - Básico</summary><ul><li><a href="#">Variáveis</a> <small>12min</small></li><li>Usando <code>switch</code><small>1h 5min</small></li></ul></details>
      <details><summary>Módulo 2 - Objetos</summary><ul><li>Classes <small>8 min</small></li></ul></details>${faq}</main>`,
    // Ementa sempre aberta, sem tempo nas aulas: links com o mesmo caminho, módulo pelo título.
    "/formacao/css": `<main><h1>CSS moderno</h1><h3>Seletores</h3><ul><li><a href="/formacao/css/aula/1">Classes e ids</a></li><li><a href="/formacao/css/aula/2">Pseudoclasses</a></li></ul><h3>Layout</h3><ul><li><a href="/formacao/css/aula/3">Flexbox</a></li><li><a href="/formacao/css/aula/4">Grid</a></li></ul></main>`,
    // Lista de vídeos com tempo exato e título em h3 dentro do link (parece um cartão de catálogo).
    "/playlist": `<main><h1>Playlist de Git</h1>${[["Commit", "4:07"], ["Branch", "12:30"], ["Merge", "9:59"]].map(([n, d], i) => `<div class="v"><a href="/watch/v${i}"><span>${d}</span><h3>${n}</h3></a></div>`).join("")}</main>`,
    // Catálogo cujos cartões também mostram um tempo.
    "/cursos": `<main><h1>Cursos</h1>${["react", "java"].map((x) => `<a href="/curso-de-${x}"><h3>Curso de ${x}</h3><span>45 min</span></a>`).join("")}<a href="/curso-vazio"><h3>Curso futuro</h3><span>30 min</span></a></main>`,
    // Recortes da estrutura de sites reais (dezembro de 2026).
    "/alura": `<main><h1>HTML e CSS</h1><div>${[["O editor de código VSCode", ["Criando um arquivo", "Instalando o VS Code"]], ["Documentação e HTML", ["Tags"]]].map(([n, a]) => `<div><h3><button aria-expanded="false" onclick="this.setAttribute('aria-expanded',true);const r=this.parentElement.nextElementSibling;r.hidden=false;r.innerHTML='<div><ul>${a.map((x) => `<li>${x}</li>`).join("")}</ul></div>'"><div>${n}</div></button></h3><div hidden role="region"></div></div>`).join("")}</div></main>`,
    "/coursera": `<main><h1>Machine Learning</h1><div><button aria-expanded="false"><h3>Semana 1: Introdução</h3><div>Semana 1<span>•</span><span>7 horas</span> para concluir</div></button><div role="region" hidden><button aria-controls="c1" aria-expanded="false">Mostrar informações sobre o conteúdo do módulo</button>
      <div id="c1" role="region"><div><h5>2 vídeos • Total de 7 minutos</h5><ul><li>Bem-vindo!<span>•</span><span><span>3 minutos</span></span></li><li>Aplicações<span>•</span><span><span>4 minutos</span></span></li></ul></div><div><h5><span>5 leituras</span><span>•</span><span>Total de 10 minutos</span></h5><ul>${["Regras", "Ajuda", "Recursos", "Notas", "Links"].map((x) => `<li>${x}<span>•</span><span><span>2 minutos</span></span></li>`).join("")}</ul></div></div></div></div>
      <div><div><button aria-expanded="false"><h3>Semana 2: Regressão</h3></button></div><div hidden><h4>Incluso</h4><button aria-expanded="false">Mostrar informações sobre o conteúdo do módulo</button><div role="region"><div><h5>1 vídeo</h5><ul><li>Vetorização<span>•</span><span><span>5 minutos</span></span></li></ul></div></div></div></div></main>`,
    "/domestika": `<main><h1>Design</h1><h3><button aria-controls="d1" aria-expanded="false"><span>Módulo 1</span><p>Introdução e inspiração</p><p>Sobre o curso</p><p>2 aulas (6m)</p></button></h3><div id="d1" role="region"><a href="/pt/courses/1/lessons/1-a"><span>1</span><p>Introdução</p><p>Quem é a professora do curso</p><p>1m</p></a><a href="/pt/courses/1/lessons/2-b"><span>2</span><p>Inspiração / Silvia</p><p>Referências</p><p>5m</p></a></div></main>`,
    "/balta": `<main><h1>C#</h1><details><summary><div>Português</div></summary></details><div><details><summary><div>Linguagens e Compiladores</div></summary></details><div><div><p>Apresentação</p></div><p>6m</p></div><div><div><p>Linguagens</p></div><p>2m</p></div></div></main>`,
    "/platzi": `<main><h1>Curso de HTML</h1><article><h3><span>Fundamentos</span></h3><ul><li><a href="/cursos/html/a/"><span>1</span><div><h4>HTML semántico</h4><span>00:35<!-- --> <!-- -->min</span></div></a></li><li><a href="/cursos/html/b/"><span>2</span><div><h4>Cómo funciona la web</h4><span>10:32<!-- --> <!-- -->min</span></div></a></li></ul></article><article><h3><span>Etiquetas</span></h3><ul><li><a href="/cursos/html/c/"><span>3</span><div><h4>Formularios</h4><span>08:10 min</span></div></a></li></ul></article><h2>Rutas</h2>${["Diseño", "Web"].map((x) => `<div><h3>${x}</h3><div><span><span>44 horas</span></span><span><span>6 Profes</span></span></div></div>`).join("")}</main>`,
    "/hotmart": `<main><h1>Pacote Office</h1><ul><li>Acesso vitalício</li><li>Garantia</li></ul>${["A", "B", "C"].map((x) => `<a href="/produto/${x}"><h3>Outro curso ${x}</h3></a>`).join("")}${[["01", "Introdução", ["Aula 1 - Cursos", "Aula 2 - Certificado"]], ["02", "Word", ["Aula 1 - Fontes"]], ["03", "Introdução", ["Aula 1 - Excel"]]].map(([i, n, a]) => `<hot-collapse><div role="button" aria-label="Conteúdo ${n}"><span>${i}</span><div><span>${n}</span></div></div><div hidden><ul>${a.map((x) => `<li>${x}</li>`).join("")}</ul></div></hot-collapse>`).join("")}</main>`,
    "/dio": `<main><h1>Python</h1><h2>O que você vai estudar</h2><ol>${["Ambiente", "Variáveis", "Funções"].map((x) => `<li><button><div><h3>${x}</h3></div></button></li>`).join("")}</ol></main>`,
    // Verificação que a pessoa resolve na janela; depois a lista aparece no mesmo endereço.
    "/verificacao": `<title>Just a moment...</title><main><a href="/x/1"><h3>Ajuda</h3></a></main><script>setTimeout(()=>{document.title="Curso";document.querySelector("main").innerHTML='<h1>Liberado</h1><h2>Conteúdo do curso</h2><ul><li>Primeira</li><li>Segunda</li><li>Terceira</li></ul>'},4000)</script>`,
    // Playlist longa: carrega de 30 em 30 ao rolar.
    "/youtube": `<div id="content"><h1>Playlist C</h1><div id="l"></div><div id="end">.</div></div><script>let n=0;const more=()=>{for(let i=0;i<30&&n<75;i++){n++;l.insertAdjacentHTML("beforeend",'<yt-lockup style="display:block;height:90px"><div aria-label="x">1:'+String(n%60).padStart(2,"0")+'</div><h3 title="Vídeo número '+n+'"><a href="/watch?v=k'+n+'&index='+n+'"><span>Vídeo núm…</span></a></h3></yt-lockup>')}};more();new IntersectionObserver((e)=>{if(e[0].isIntersecting)setTimeout(more,100)}).observe(end);</script>`,
    "/curso-vazio": `<main><h1>Em breve</h1>${faq}</main>`,
  };
  const site = http.createServer((req, res) => { res.setHeader("content-type", "text/html; charset=utf-8"); res.end(pages[req.url] || ""); });
  await new Promise((r) => site.listen(0, "127.0.0.1", r));
  const tmp = fs.mkdtempSync(path.join(os.tmpdir(), "cursos-"));
  t.after(() => { site.close(); fs.rmSync(tmp, { recursive: true, force: true }); });
  const out = path.join(tmp, "c.json");
  const rest = ["--headless", "--catalogo", "--perfil", path.join(tmp, "perfil"), "--saida", out];
  if (chromium) rest.push("--navegador", "chromium", "--executavel", chromium);
  const read = async (url, ...more) => {
    assert.equal(await cs.main([`http://127.0.0.1:${site.address().port}${url}`, ...rest, ...more]), 0, url);
    const m = JSON.parse(fs.readFileSync(out, "utf8"));
    return [m.curso, m.aulas.map((a) => [a.modulo, a.titulo, a.duracao])];
  };

  assert.deepEqual(await read("/curso-de-react"), ["React do zero", [["Introdução", "Boas-vindas", "00:02:05"], ["Introdução", "Instalando o Node", "01:05:30"],
    ["Hooks", "useState", "00:07:00"], ["Hooks", "Material de apoio", undefined], ["Rotas", "Router", "00:09:41"]]]);
  assert.deepEqual(await read("/curso-de-java"), ["Java completo", [["Módulo 1 - Básico", "Variáveis", "00:12:00"], ["Módulo 1 - Básico", "Usando switch", "01:05:00"], ["Módulo 2 - Objetos", "Classes", "00:08:00"]]]);
  assert.deepEqual((await read("/formacao/css"))[1].map((a) => a.slice(0, 2)), [["Seletores", "Classes e ids"], ["Seletores", "Pseudoclasses"], ["Layout", "Flexbox"], ["Layout", "Grid"]]);
  assert.deepEqual((await read("/playlist"))[1], [["Playlist de Git", "Commit", "4:07"], ["Playlist de Git", "Branch", "12:30"], ["Playlist de Git", "Merge", "9:59"]]);
  const titles = async (url) => (await read(url))[1].map((a) => [a[0].replace(/^.*? - /, ""), a[1], a[2]]);
  assert.deepEqual(await titles("/alura"), [["O editor de código VSCode", "Criando um arquivo", undefined], ["O editor de código VSCode", "Instalando o VS Code", undefined], ["Documentação e HTML", "Tags", undefined]]);
  assert.deepEqual(await titles("/coursera"), [["Semana 1: Introdução", "Bem-vindo!", "00:03:00"], ["Semana 1: Introdução", "Aplicações", "00:04:00"], ["Semana 2: Regressão", "Vetorização", "00:05:00"]]);
  assert.deepEqual((await read("/domestika"))[1].map((a) => a.slice(1)), [["Introdução", "00:01:00"], ["Inspiração / Silvia", "00:05:00"]]);
  assert.deepEqual((await read("/balta"))[1].map((a) => a.slice(1)), [["Apresentação", "00:06:00"], ["Linguagens", "00:02:00"]]);
  assert.deepEqual(await titles("/platzi"), [["Fundamentos", "HTML semántico", "00:00:35"], ["Fundamentos", "Cómo funciona la web", "00:10:32"], ["Etiquetas", "Formularios", "00:08:10"]]);
  assert.deepEqual(await titles("/hotmart"), [["Introdução", "Aula 1 - Cursos", undefined], ["Introdução", "Aula 2 - Certificado", undefined], ["Word", "Aula 1 - Fontes", undefined], ["Introdução (2)", "Aula 1 - Excel", undefined]]);
  assert.deepEqual((await read("/dio"))[1].map((a) => a[1]), ["Ambiente", "Variáveis", "Funções"]);
  assert.deepEqual((await read("/verificacao"))[1].map((a) => a[1]), ["Primeira", "Segunda", "Terceira"]);
  const videos = (await read("/youtube"))[1];
  assert.deepEqual([videos.length, videos[74][1]], [75, "Vídeo número 75"]);
  const [, all] = await read("/cursos");
  assert.deepEqual([...new Set(all.map((a) => a[0]))], ["Curso de react - Introdução", "Curso de react - Hooks", "Curso de react - Rotas", "Curso de java - Módulo 1 - Básico", "Curso de java - Módulo 2 - Objetos"]);
  assert.equal(await cs.main([`http://127.0.0.1:${site.address().port}/curso-vazio`, ...rest, "--tempo-lista", "4"]), 3);
});

const MASTER = `#EXTM3U
#EXT-X-STREAM-INF:BANDWIDTH=900000,RESOLUTION=1280x720
720/v.m3u8?t=1
#EXT-X-STREAM-INF:BANDWIDTH=300000,RESOLUTION=640x360
360/v.m3u8?t=1
`;
const VOD = "#EXTM3U\n#EXT-X-TARGETDURATION:60\n#EXTINF:60,\na.ts\n#EXTINF:5.4,\nb.ts\n#EXT-X-ENDLIST\n";

test("detecção: qualidades, duração, ao vivo e DRM de uma playlist", () => {
  const master = cs.playlistInfo(MASTER, "https://cdn.test/x/master.m3u8");
  assert.deepEqual([master.master, master.alturas, master.variantes.map((v) => v.url)], [true, [720, 360], ["https://cdn.test/x/720/v.m3u8?t=1", "https://cdn.test/x/360/v.m3u8?t=1"]]);
  assert.equal(cs.pickQuality(master, 0), null);
  assert.equal(cs.pickQuality(master, 480).altura, 360);
  assert.equal(cs.pickQuality(master, 1080).altura, 720);
  assert.equal(cs.pickQuality(master, 240), null); // nada tão baixo: vai a principal
  // Com o áudio num arquivo à parte, a qualidade sozinha sairia muda.
  const split = cs.playlistInfo('#EXTM3U\n#EXT-X-MEDIA:TYPE=AUDIO,GROUP-ID="a",NAME="pt",URI="audio.m3u8"\n#EXT-X-STREAM-INF:BANDWIDTH=9,RESOLUTION=1x360,AUDIO="a"\nv.m3u8\n', "https://cdn.test/m.m3u8");
  assert.equal(cs.pickQuality(split, 360), null);
  assert.deepEqual(split.filhos, ["https://cdn.test/audio.m3u8", "https://cdn.test/v.m3u8"]);
  const vod = cs.playlistInfo(VOD, "https://cdn.test/v.m3u8");
  assert.deepEqual([vod.master, vod.aoVivo, Math.round(vod.duracao), vod.drm], [false, false, 65, false]);
  assert.equal(cs.playlistInfo(VOD.replace("#EXT-X-ENDLIST\n", ""), "https://cdn.test/v.m3u8").aoVivo, true);
  const dash = cs.playlistInfo('<MPD type="static" mediaPresentationDuration="PT1H2M3.5S"><Representation id="1" height="720"/><Representation id="2" height="1080"/></MPD>', "https://cdn.test/m.mpd");
  assert.deepEqual([dash.duracao, dash.alturas, dash.aoVivo], [3723.5, [1080, 720], false]);
  assert.equal(cs.playlistInfo("#EXTM3U\n#EXT-X-KEY:METHOD=SAMPLE-AES,URI=\"x\"\n", "https://cdn.test/v.m3u8").drm, true);
  // A qualidade que o player abriu e o iframe que mostrou a playlist não viram itens repetidos.
  const items = [{ url: "https://cdn.test/x/master.m3u8", playlist: true, info: master, player: "https://www.loom.com/embed/1" },
    { url: "https://cdn.test/x/720/v.m3u8?t=2", playlist: true, info: vod }, { url: "https://www.loom.com/embed/1", embed: true }, { url: "https://player.vimeo.com/video/2", embed: true }];
  assert.deepEqual(cs.visibleMedia(items).map((i) => items.indexOf(i)), [0, 3]);
});

test("detecção: escolha digitada", () => {
  assert.deepEqual(cs.parseChoice("usar 1, 3 720"), { ids: [1, 3], altura: 720, modulos: new Map() });
  assert.deepEqual(cs.parseChoice("2,2\r"), { ids: [2], altura: 0, modulos: new Map() });
  assert.deepEqual([...cs.parseChoice('usar 1,2 480 {"1":" Introdu\\u00e7\\u00e3o  {1} ","2":""}').modulos], [[1, "Introdução {1}"], [2, ""]]);
  for (const bad of ["", "usar", "x 1", "1;2", "usar 1 {x}", undefined]) assert.equal(cs.parseChoice(bad), null);
});

test("ponta a ponta: detectar vídeos de uma página e gravar só os escolhidos", { skip: !hasPlaywright() && "playwright-core não instalado" }, async (t) => {
  const cdn = await listen((req, res) => {
    const file = req.url.split("?")[0];
    res.setHeader("Access-Control-Allow-Origin", "*");
    res.setHeader("Content-Type", file.endsWith(".mp4") ? "video/mp4" : "application/vnd.apple.mpegurl");
    res.end(file.endsWith("master.m3u8") ? MASTER : file === "/drm.m3u8" ? '#EXTM3U\n#EXT-X-KEY:METHOD=SAMPLE-AES,URI="skd://x"\n#EXTINF:1,\na.ts\n#EXT-X-ENDLIST\n' : file.endsWith(".mp4") ? "x" : VOD);
  });
  const media = `http://localhost:${cdn.address().port}`;
  const site = await listen((req, res) => {
    res.setHeader("Content-Type", "text/html; charset=utf-8");
    res.setHeader("Set-Cookie", "sessao=abc; Path=/");
    res.end(req.url === "/" ? `<title>Início | Site</title><h1>Aula de violão</h1><aside><section>${[["Acordes", "/", "Aula de violão"], ["Acordes", "/b", "Pestana"], ["Ritmo", "/c", "Batida"], ["Ritmo", "/d", "Compasso"]].map(([m, l, a], i) => `${i % 2 ? "" : `</section><section><h3>${m}</h3>`}<a href="${l}"><span>${a}</span><span>00:01:0${i}</span></a>`).join("")}</aside><script>(async()=>{for(const u of ["/master.m3u8?expires=1999999999","/720/v.m3u8?t=9","/drm.m3u8"])await fetch("${media}"+u);setTimeout(()=>location="/dois",2500)})()</script>`
      : `<title>Aula de violão</title><video src="${media}/direto.mp4" autoplay muted></video>`);
  });
  const tmp = fs.mkdtempSync(path.join(os.tmpdir(), "detectar-")), out = path.join(tmp, "c.json");
  t.after(() => { site.close(); cdn.close(); fs.rmSync(tmp, { recursive: true, force: true }); });
  const args = [path.join(__dirname, "course-scraper.js"), `http://127.0.0.1:${site.address().port}/`, "--detectar", "--headless", "--eventos", "--parar-pela-entrada", "--saida", out];
  if (chromium) args.push("--navegador", "chromium", "--executavel", chromium);
  const start = (profile) => {
    const child = require("node:child_process").spawn(process.execPath, [...args, "--perfil", path.join(tmp, profile)]), events = [];
    let text = "";
    child.stdout.setEncoding("utf8").on("data", (d) => {
      const lines = (text += d).split("\n"); text = lines.pop();
      for (const l of lines) if (l.startsWith(cs.EVENT_PREFIX)) events.push(JSON.parse(l.slice(cs.EVENT_PREFIX.length)));
    });
    return { child, events, exit: new Promise((r) => child.on("exit", r)), items: () => events.filter((e) => e.tipo === "midias").at(-1)?.itens || [] };
  };
  const wait = async (check) => { for (let i = 0; i < 100 && !check(); i++) await new Promise((r) => setTimeout(r, 200)); assert.ok(check(), "tempo esgotado"); };
  const run = start("a");
  t.after(() => run.child.kill());
  await wait(() => run.items().length === 3); // a lista continua depois de trocar de página
  assert.deepEqual(run.items().map((m) => [m.id, m.titulo, m.formato, m.alturas, m.duracao, m.drm, m.site]).filter((m) => m[2] === "hls"), [
    [1, "Aula de violão", "hls", [720, 360], "00:01:05", false, "localhost"], [3, "Aula de violão", "hls", [], "00:00:01", true, "localhost"]]);
  const direct = run.items().find((m) => m.formato === "video");
  assert.deepEqual([run.items().find((m) => m.id === 1).modulo, direct.modulo], ["Acordes", ""]); // só a primeira página mostra a lista do curso
  assert.ok(!JSON.stringify(run.events).includes("expires=") && !JSON.stringify(run.events).includes("sessao")); // sem links nem cookies nos eventos
  run.child.stdin.write("bobagem\nusar 1,3," + direct.id + ` 480 {"${direct.id}":"Extras"}\n`); // o 3, protegido, fica de fora
  assert.equal(await run.exit, 0);
  const { curso, aulas } = JSON.parse(fs.readFileSync(out, "utf8"));
  assert.equal(curso, "Aula de violão");
  assert.deepEqual(aulas.map((a) => [a.ordem, a.titulo, a.url, a.tipo]), [
    [1, "Aula de violão", `${media}/360/v.m3u8?t=1`, "hls"], [2, "Aula de violão (2)", `${media}/direto.mp4`, "video"]]);
  assert.deepEqual(aulas.map((a) => a.modulo), ["Acordes", "Extras"]);
  assert.match(aulas[0].cabecalhos.Referer, /^http:\/\/127\.0\.0\.1/);
  assert.deepEqual([run.events.at(-1).tipo, run.events.at(-1).ok], ["fim", 2]);

  fs.rmSync(out);
  const stopped = start("b"), denied = start("c");
  await wait(() => stopped.items().length > 1 && denied.items().length > 1);
  stopped.child.stdin.end(); // Parar no Studio: encerra sem gravar
  denied.child.stdin.write("usar 3\n"); // só o protegido por DRM
  assert.deepEqual([await stopped.exit, await denied.exit], [130, 4]);
  assert.ok(!fs.existsSync(out));
});

test("ponta a ponta: detecção manual lê os módulos do curso antes de atribuir as aulas", { skip: !hasPlaywright() && "playwright-core não instalado" }, async (t) => {
  // Só o módulo da aula aberta aparece; o título "Introdução" se repete nos três módulos.
  const modules = [["Primeiros acordes", 3], ["Ritmo", 4], ["Repertório", 2]];
  let id = 0;
  const course = modules.map(([name, n]) => ({ name, lessons: Array.from({ length: n }, (_, i) => ({ id: ++id, title: i ? `Tema ${id}` : "Introdução" })) }));
  const site = await listen((req, res) => {
    const [, , kind, , n] = req.url.split("?")[0].split("/");
    if (/m3u8/.test(req.url)) { res.setHeader("Content-Type", "application/vnd.apple.mpegurl"); return res.end(VOD); }
    res.setHeader("Content-Type", "text/html; charset=utf-8");
    const row = (l) => `<a href="/curso/${kind}/aula/${l.id}"><span>${l.title}</span><span>00:0${l.id}:00</span></a>`;
    const all = course.flatMap((m) => m.lessons), open = all.find((l) => l.id === +n);
    if (!open) { res.statusCode = 404; return res.end(); }
    // "blocos": os mesmos módulos, em blocos clicáveis que não dizem que abrem e fecham, com a quantidade colada ao nome.
    const blocks = () => course.map((m) => { const here = m.lessons.includes(open), rows = m.lessons.map(row).join("");
      return `<div><div class="cab" style="cursor:pointer"><b>${m.name}</b><i>${m.lessons.length}</i></div><div data-html='${rows}'>${here ? rows : ""}</div></div>`; }).join("");
    const menu = kind === "blocos" ? blocks() : kind === "semmodulos" ? all.map(row).join("") : course.map((m) => { const here = m.lessons.includes(open), rows = m.lessons.map(row).join("");
      return `<div><button aria-expanded="${here}">${m.name}<span>${m.lessons.length} aulas</span></button><div data-html='${rows}'>${here ? rows : ""}</div></div>`; }).join("");
    return res.end(`<!doctype html><title>${open.title} | Violão | Escola</title><style>span { display: block }</style><main><h1>${open.title}</h1><video width="640" height="360"></video></main><aside><h2>Conteúdo do curso</h2>${menu}</aside>
      <script>for (const b of document.querySelectorAll("button")) b.onclick = () => { const on = b.getAttribute("aria-expanded") !== "true"; for (const o of document.querySelectorAll("button")) { o.setAttribute("aria-expanded", o === b && on); o.nextElementSibling.innerHTML = o === b && on ? o.nextElementSibling.dataset.html : ""; } };
      for (const b of document.querySelectorAll(".cab")) b.onclick = () => { for (const o of document.querySelectorAll(".cab")) o.nextElementSibling.innerHTML = o === b && !o.nextElementSibling.innerHTML ? o.nextElementSibling.dataset.html : ""; };
      fetch("/v${n}/v.m3u8"); if (${kind === "sanfona" && +n === 4}) setTimeout(() => location = "/curso/sanfona/aula/8", 9000)</script>`);
  });
  const tmp = fs.mkdtempSync(path.join(os.tmpdir(), "detectar-modulos-"));
  t.after(() => { site.close(); fs.rmSync(tmp, { recursive: true, force: true, maxRetries: 5 }); });
  const start = (kind) => {
    const out = path.join(tmp, kind + ".json");
    const args = [path.join(__dirname, "course-scraper.js"), `http://127.0.0.1:${site.address().port}/curso/${kind}/aula/4`, "--detectar", "--headless", "--eventos", "--parar-pela-entrada", "--saida", out, "--perfil", path.join(tmp, kind)];
    if (chromium) args.push("--navegador", "chromium", "--executavel", chromium);
    const child = spawn(process.execPath, args), events = [];
    let text = "";
    child.stdout.setEncoding("utf8").on("data", (d) => {
      const lines = (text += d).split("\n"); text = lines.pop();
      for (const l of lines) if (l.startsWith(cs.EVENT_PREFIX)) events.push(JSON.parse(l.slice(cs.EVENT_PREFIX.length)));
    });
    t.after(() => child.kill());
    return { child, events, out, exit: new Promise((r) => child.on("exit", r)), items: () => events.filter((e) => e.tipo === "midias").at(-1)?.itens || [], lists: () => events.filter((e) => e.tipo === "lista") };
  };
  const wait = async (check, what) => { for (let i = 0; i < 150 && !check(); i++) await new Promise((r) => setTimeout(r, 200)); assert.ok(check(), "tempo esgotado: " + what()); };
  const known = start("sanfona"), plain = start("semmodulos"), blocks = start("blocos");
  await wait(() => known.items().length === 2 && known.items().every((m) => m.modulo), () => JSON.stringify(known.events));
  assert.deepEqual(known.items().map((m) => m.modulo), ["Ritmo", "Repertório"]);
  assert.deepEqual(known.lists().map((e) => [e.aulas, e.modulos, e.detalhe]), [[9, 3, modules.map(([nome, aulas]) => ({ nome, aulas }))]]); // lida uma vez só
  await wait(() => plain.lists().length && plain.items().length, () => JSON.stringify(plain.events));
  assert.deepEqual([plain.lists()[0].aulas, plain.lists()[0].detalhe, plain.items()[0].modulo], [9, [], ""]); // sem módulos na página: nada é repetido
  await wait(() => blocks.items().length && blocks.items().every((m) => m.modulo), () => JSON.stringify(blocks.events));
  assert.deepEqual([blocks.items()[0].modulo, blocks.lists().map((e) => e.detalhe)], ["Ritmo", [modules.map(([nome, aulas]) => ({ nome, aulas }))]]);
  known.child.stdin.write("usar 1,2\n"); plain.child.stdin.end(); blocks.child.stdin.end();
  assert.deepEqual([await known.exit, await plain.exit, await blocks.exit], [0, 130, 130]);
  assert.deepEqual(JSON.parse(fs.readFileSync(known.out, "utf8")).aulas.map((a) => a.modulo), ["Ritmo", "Repertório"]);
});

test("playlist que demora a responder ou some do navegador ainda mostra as qualidades", async () => {
  const response = { status: () => 200, text: async () => MASTER }, late = { url: "https://cdn.test/a/master.m3u8", kind: "hls", response: null, seen: 0 };
  setTimeout(() => { late.response = response; }, 3000);
  assert.ok(await cs.waitForMedia({}, { fresh: () => [late] }, { tempo: 20 }, []));
  assert.equal(await cs.readBody(late), MASTER);

  const asked = [], lost = (status, kind = "hls") => ({ url: "https://cdn.test/b/master.m3u8", kind,
    response: { status: () => 200, text: async () => { throw new Error("No resource with given identifier found"); } },
    request: { allHeaders: async () => ({ referer: "https://curso.test/", ":path": "/b" }),
      frame: () => ({ page: () => ({ context: () => ({ request: { get: async (url, o) => { asked.push([url, o.headers]); return { status: () => status, text: async () => MASTER }; } } }) }) }) } });
  const found = lost(200);
  assert.deepEqual([await cs.readBody(found), await cs.readBody(found)], [MASTER, MASTER]);
  assert.deepEqual(asked, [["https://cdn.test/b/master.m3u8", { Referer: "https://curso.test/" }]]);
  assert.equal(await cs.readBody(lost(403)), null);
  assert.equal(await cs.readBody(lost(200, "mp4")), null);
  assert.equal(asked.length, 2); // o arquivo de vídeo inteiro nunca é pedido de novo
});

test("ponta a ponta: detecção automática percorre as aulas e grava só as escolhidas", { skip: !hasPlaywright() && "playwright-core não instalado" }, async (t) => {
  const names = ["Abertura", "Prática", "Leitura", "Revisão", "Encerramento"];
  const site = await listen((req, res) => {
    const file = req.url.split("?")[0], n = +(/^\/aula\/(\d)/.exec(file) || [])[1];
    res.setHeader("Content-Type", n ? "text/html; charset=utf-8" : "application/vnd.apple.mpegurl");
    if (!n) return res.end(file.endsWith("master.m3u8") ? MASTER : VOD);
    return res.end(`<!doctype html><title>${names[n - 1]} | Violão | Escola</title><main><h1>${names[n - 1]}</h1>${n === 3 ? `<p>${"Leitura sem vídeo. ".repeat(20)}</p>` : `<video width="640" height="360"></video><script>fetch("/v${n}/master.m3u8?expires=1999999999")</script>`}</main>
      <aside>${names.map((l, i) => `${{ 0: "<section><h3>Começo</h3>", 3: "</section><section><h3>Final</h3>" }[i] || ""}<a href="/aula/${i + 1}"><span>${l}</span><span>00:0${i + 1}:00</span></a>`).join("")}</aside>`);
  });
  const tmp = fs.mkdtempSync(path.join(os.tmpdir(), "automatico-"));
  t.after(() => { site.close(); fs.rmSync(tmp, { recursive: true, force: true }); });
  const start = (name, ...more) => {
    const out = path.join(tmp, name + ".json");
    const args = [path.join(__dirname, "course-scraper.js"), `http://127.0.0.1:${site.address().port}/aula/1`, "--detectar", "--automatico", "--headless", "--eventos", "--parar-pela-entrada",
      "--tempo", "5", "--saida", out, "--perfil", path.join(tmp, name), ...more];
    if (chromium) args.push("--navegador", "chromium", "--executavel", chromium);
    const child = require("node:child_process").spawn(process.execPath, args), events = [];
    let text = "";
    child.stdout.setEncoding("utf8").on("data", (d) => {
      const lines = (text += d).split("\n"); text = lines.pop();
      for (const l of lines) if (l.startsWith(cs.EVENT_PREFIX)) events.push(JSON.parse(l.slice(cs.EVENT_PREFIX.length)));
    });
    t.after(() => child.kill());
    return { child, events, exit: new Promise((r) => child.on("exit", r)), read: () => JSON.parse(fs.readFileSync(out, "utf8")), out, items: () => events.filter((e) => e.tipo === "midias").at(-1)?.itens || [] };
  };
  const wait = async (check) => { for (let i = 0; i < 200 && !check(); i++) await new Promise((r) => setTimeout(r, 200)); assert.ok(check(), "tempo esgotado"); };
  const all = start("tudo"), early = start("antes", "--abas", "1"), stopped = start("parado", "--abas", "1");
  await wait(() => early.items().length && stopped.items().length);
  early.child.stdin.write("usar 1\n"); // escolher no meio da leitura encerra o resto
  stopped.child.stdin.end();
  assert.deepEqual([await early.exit, await stopped.exit], [0, 130]);
  assert.deepEqual(early.read().aulas.map((a) => a.titulo), ["Abertura"]);
  assert.ok(!early.events.some((e) => e.tipo === "pronto") && !fs.existsSync(stopped.out));

  await wait(() => all.events.some((e) => e.tipo === "pronto"));
  assert.deepEqual(all.items().map((m) => [m.id, m.titulo, m.formato, m.alturas, m.duracao]), [1, 2, 4, 5].map((n) => [n, names[n - 1], "hls", [720, 360], `00:0${n}:00`]));
  assert.deepEqual(all.events.find((e) => e.tipo === "pronto"), { tipo: "pronto", ok: 4, total: 4, faltam: 0 });
  assert.ok(!JSON.stringify(all.events).includes("expires="));
  assert.deepEqual(all.items().map((m) => m.modulo), ["Começo", "Começo", "Final", "Final"]);
  const listed = all.events.findIndex((e) => e.tipo === "lista"); // os módulos vêm antes do primeiro vídeo
  assert.ok(listed >= 0 && listed < all.events.findIndex((e) => e.tipo === "midias"));
  assert.deepEqual(all.events[listed].detalhe, [{ nome: "Começo", aulas: 3 }, { nome: "Final", aulas: 2 }]);
  all.child.stdin.write('usar 5,2 480 {"5":"Fim"}\n');
  assert.equal(await all.exit, 0);
  const saved = all.read();
  assert.equal(saved.curso, "Violão");
  assert.deepEqual(saved.aulas.map((a) => [a.ordem, a.titulo, a.tipo]), [[1, "Prática", "hls"], [2, "Encerramento", "hls"]]);
  assert.deepEqual(saved.aulas.map((a) => a.modulo), ["Começo", "Fim"]);
  assert.ok(saved.aulas.every((a) => a.url.includes("/360/") && a.cabecalhos.Referer));
});

test("ponta a ponta: a detecção automática não recomeça no fim, dá play sem o mouse e, parada, mantém o que achou", { skip: !hasPlaywright() && "playwright-core não instalado" }, async (t) => {
  // A aula 3 recebe o vídeo da 1 na primeira vez; a 4 só pede o vídeo depois do play; a 5 nunca mostra o dela; no endereço /lento, a 3 em diante não responde.
  const names = ["Um", "Dois", "Três", "Quatro", "Cinco", "Seis"], asked = {}, visits = [], trusted = [];
  const site = await listen((req, res) => {
    const url = new URL(req.url, "http://x"), [, course, , number] = url.pathname.split("/"), n = +number;
    if (url.pathname === "/play") { trusted.push(url.searchParams.get("t")); return res.end(); }
    res.setHeader("Content-Type", n ? "text/html; charset=utf-8" : "application/vnd.apple.mpegurl");
    if (!n) return res.end(url.pathname.endsWith("master.m3u8") ? MASTER : VOD);
    if (course === "lento" && n >= 3) return undefined;
    const key = `${course}${n}`;
    asked[key] = (asked[key] || 0) + 1;
    if (course === "curso") visits.push(n);
    const load = `fetch("/v${n === 3 && asked[key] === 1 ? 1 : n}/master.m3u8")`;
    return res.end(`<!doctype html><title>${names[n - 1]} | Violão | Escola</title><main><h1>${names[n - 1]}</h1><video width="640" height="360"></video>${n === 4 ? '<button aria-label="Play">Assistir</button>' : ""}
      <script>${n === 5 ? "" : n === 4 ? `document.querySelector("button").onclick = (e) => { fetch("/play?t=" + e.isTrusted); ${load}; };` : load}</script></main>
      <aside>${names.map((l, i) => `<a href="/${course}/aula/${i + 1}"><span>Aula ${l}</span><span>00:0${i + 1}:00</span></a>`).join("")}</aside>`);
  });
  const tmp = fs.mkdtempSync(path.join(os.tmpdir(), "recomeco-"));
  t.after(() => { site.closeAllConnections(); site.close(); fs.rmSync(tmp, { recursive: true, force: true, maxRetries: 5 }); });
  const start = (name, course, ...more) => {
    const out = path.join(tmp, name + ".json"), events = [];
    const args = [path.join(__dirname, "course-scraper.js"), `http://127.0.0.1:${site.address().port}/${course}/aula/1`, "--detectar", "--headless", "--eventos", "--parar-pela-entrada", "--tempo", "5", "--saida", out, "--perfil", path.join(tmp, name), ...more];
    if (chromium) args.push("--navegador", "chromium", "--executavel", chromium);
    const child = spawn(process.execPath, args);
    t.after(() => child.kill());
    let text = "";
    child.stdout.setEncoding("utf8").on("data", (d) => {
      const lines = (text += d).split("\n"); text = lines.pop();
      for (const l of lines) if (l.startsWith(cs.EVENT_PREFIX)) events.push(JSON.parse(l.slice(cs.EVENT_PREFIX.length)));
    });
    return { child, events, exit: new Promise((r) => child.on("exit", r)), titles: () => JSON.parse(fs.readFileSync(out, "utf8")).aulas.map((a) => [a.titulo, new URL(a.url).pathname]), items: () => events.filter((e) => e.tipo === "midias").at(-1)?.itens || [] };
  };
  const wait = async (check) => { for (let i = 0; i < 300 && !check(); i++) await new Promise((r) => setTimeout(r, 200)); assert.ok(check(), "tempo esgotado"); };
  const full = start("tudo", "curso", "--automatico", "--abas", "1"), slow = start("parada", "lento", "--automatico", "--abas", "1"), manual = start("manual", "lento");

  // Parar: os vídeos já achados continuam valendo, com o navegador já fechado.
  await wait(() => slow.items().length === 2 && manual.items().length === 1);
  slow.child.stdin.write("parar\n"); manual.child.stdin.write("parar\n");
  await wait(() => [slow, manual].every((r) => r.events.some((e) => e.tipo === "parado")));
  assert.deepEqual([slow, manual].map((r) => r.events.find((e) => e.tipo === "parado").ok), [2, 1]);
  await new Promise((r) => setTimeout(r, 1500)); // nada muda depois de parar
  assert.ok([slow, manual].every((r) => r.events.at(-1).tipo === "parado" && r.child.exitCode === null));
  slow.child.stdin.write("usar 1,2\n"); manual.child.stdin.write("usar 1\n");
  assert.deepEqual([await slow.exit, await manual.exit], [0, 0]);
  assert.deepEqual(slow.titles(), [["Aula Um", "/v1/master.m3u8"], ["Aula Dois", "/v2/master.m3u8"]]);
  assert.equal(manual.titles().length, 1);

  await wait(() => full.events.some((e) => e.tipo === "pronto"));
  const ended = full.events.findIndex((e) => e.tipo === "aula" && e.atual === 6);
  assert.deepEqual(full.events.slice(ended).map((e) => e.tipo).filter((k) => k === "aula"), ["aula"]); // a última aula é a última
  assert.equal(visits.at(-1), 6);
  assert.equal(visits.filter((n) => n === 2).length, 1); // só volta à aula em dúvida
  assert.deepEqual([...new Set(trusted)], ["false"]); // clique de mouse traria o navegador para a frente do Studio
  full.child.stdin.write("usar 1,2,3,4,6\n");
  assert.equal(await full.exit, 0);
  assert.deepEqual(full.titles().map(([, file]) => file), [1, 2, 3, 4, 6].map((n) => `/v${n}/master.m3u8`));
});

test("ponta a ponta: a detecção automática nunca reabre as aulas anteriores e conta o módulo de boas-vindas", { skip: !hasPlaywright() && "playwright-core não instalado" }, async (t) => {
  // Curso em que a aula 3 repete de propósito o vídeo da 2 e a 6 nunca mostra o dela: com um endereço por aula ou numa página só, que abre sempre na primeira.
  // O curso grande tem 25 módulos numerados pela página, com as boas-vindas no 01, e 426 aulas.
  const visits = { links: [], pagina: [] }, video = (n) => (n === 3 ? 2 : n);
  const item = (n, href) => (href ? `<a href="${href}"><span>${n}. Assunto ${n}</span><span>0${n % 10}:00</span></a>` : `<button class="aula" data-n="${n}"><span>${n}. Assunto ${n}</span><span>0${n % 10}:00</span></button>`);
  const site = await listen((req, res) => {
    const [, course, number] = new URL(req.url, "http://x").pathname.split("/"), n = +number || 0;
    const media = /^v\d$/.test(course);
    res.setHeader("Content-Type", media ? "application/vnd.apple.mpegurl" : "text/html; charset=utf-8");
    if (media) return res.end(number === "master.m3u8" ? MASTER : VOD);
    if (course === "grande") {
      const sizes = Array.from({ length: 25 }, (_, i) => (i === 0 ? 2 : i === 1 ? 3 : i === 24 ? 16 : i < 21 ? 18 : 21));
      let at = 0;
      return res.end(`<!doctype html><title>Grande</title><main><h1>1. Assunto 1</h1><video></video></main><aside>${sizes.map((size, i) => `<section><h3>${String(i + 1).padStart(2, "0")}. ${i ? `Caso ${i}` : "(Comece por aqui) Boas Vindas"}</h3>${Array.from({ length: size }, () => item(++at, `/grande/${at}`)).join("")}</section>`).join("")}</aside>`);
    }
    if (!visits[course]) { res.statusCode = 404; return res.end(); }
    visits[course].push(n);
    return res.end(`<!doctype html><title>Curso</title><main><h1>${n || 1}. Assunto ${n || 1}</h1><video width="640" height="360"></video></main>
      <aside>${[1, 2, 3, 4, 5, 6, 7, 8].map((l) => item(l, n ? `/links/${l}` : "")).join("")}</aside>
      <script>const video = ${video}, load = (n) => { document.querySelector("h1").textContent = n + ". Assunto " + n; if (n !== 6) fetch("/v" + video(n) + "/master.m3u8"); };
        document.querySelectorAll("button.aula").forEach((b) => { b.onclick = () => load(+b.dataset.n); }); load(${n || 1});</script>`);
  });
  const tmp = fs.mkdtempSync(path.join(os.tmpdir(), "anteriores-")), children = [];
  t.after(async () => { for (const c of children) c.kill(); site.closeAllConnections(); site.close(); await new Promise((r) => setTimeout(r, 300)); fs.rmSync(tmp, { recursive: true, force: true, maxRetries: 5 }); });
  const run = (name, address, until, ...more) => new Promise((resolve) => {
    const args = [path.join(__dirname, "course-scraper.js"), `http://127.0.0.1:${site.address().port}/${address}`, "--headless", "--eventos", "--tempo", "5", "--perfil", path.join(tmp, name), "--saida", path.join(tmp, name + ".json"), ...more];
    if (chromium) args.push("--navegador", "chromium", "--executavel", chromium);
    const child = spawn(process.execPath, args), events = [];
    children.push(child);
    let text = "";
    child.stdout.setEncoding("utf8").on("data", (d) => {
      const lines = (text += d).split("\n"); text = lines.pop();
      for (const l of lines) if (l.startsWith(cs.EVENT_PREFIX)) events.push(JSON.parse(l.slice(cs.EVENT_PREFIX.length)));
      if (events.at(-1)?.tipo === until) { child.kill(); resolve(events); }
    });
    child.on("exit", () => resolve(events));
  });
  const automatic = ["--detectar", "--automatico"];
  const [links, pagina, grande] = await Promise.all([run("links", "links/1", "pronto", ...automatic, "--abas", "3"), run("pagina", "pagina", "pronto", ...automatic, "--abas", "1"), run("grande", "grande/1", "lista", "--somente-lista")]);
  const seen = (events) => events.filter((e) => e.tipo === "aula"), failed = (events) => seen(events).filter((e) => !e.ok).map((e) => e.ordem).sort();
  for (const events of [links, pagina]) assert.deepEqual(seen(events).map((e) => e.atual), [1, 2, 3, 4, 5, 6, 7, 8]); // cada aula é contada uma vez
  assert.equal(new Set(seen(links).map((e) => e.ordem)).size, 8);
  // Com três abas, a 2 e a 3 abrem juntas: só a que chegou depois é conferida, e a outra não abre de novo.
  const opened = (n) => visits.links.filter((v) => v === n).length;
  assert.equal(Math.min(opened(2), opened(3)), 1, `aulas abertas: ${visits.links}`);
  assert.deepEqual(failed(links), [6]);
  assert.match(seen(links).find((e) => e.aviso)?.aviso || "", /mesmo vídeo de "[23]\. Assunto [23]"/);
  // Numa página só, abrir de novo é voltar à primeira aula: uma vez por aula em dúvida, e nenhuma recarga a mais.
  assert.deepEqual(failed(pagina), [3, 6]); // com uma aba, o vídeo repetido é tomado pelo da aula anterior
  assert.ok(visits.pagina.length <= 5, `a página abriu ${visits.pagina.length} vezes`);
  const list = grande.at(-1);
  assert.deepEqual([list.aulas, list.modulos, list.detalhe.length, list.detalhe[0]], [426, 25, 25, { nome: "01. (Comece por aqui) Boas Vindas", aulas: 2 }]);
});

test("retryAfter: segundos ou data", () => {
  const at = Date.parse("2027-01-02T12:00:00Z");
  assert.deepEqual([cs.retryAfter("90", at), cs.retryAfter("Sat, 02 Jan 2027 12:02:00 GMT", at), cs.retryAfter("Sat, 02 Jan 2027 11:00:00 GMT", at), cs.retryAfter("x", at), cs.retryAfter(undefined, at)], [90, 120, 0, 0, 0]);
  assert.deepEqual(cs.parseCli(["u", "--esperas", "1,2"]).esperas, [1, 2]);
  assert.throws(() => cs.parseCli(["u", "--esperas", "1,x"]));
});

/**
 * Site de teste que pode parar de entregar os vídeos: a página abre, mas o player mostra o erro dele. state(curso, aula) diz o que fazer
 * com cada pedido de vídeo: "ok", "erro" (só a mensagem, sem código), "limite" (429) ou "login" (a página pede a senha).
 */
async function unreliableSite(t, count, state) {
  const visits = [], site = await listen((req, res) => {
    const [, course, kind, number] = new URL(req.url, "http://x").pathname.split("/"), n = parseInt(number, 10);
    if (kind === "video") { res.setHeader("Content-Type", "video/mp4"); return res.end("video"); }
    if (kind === "dados") {
      const now = state(course, n);
      res.statusCode = now === "limite" ? 429 : 200;
      res.setHeader("Content-Type", "application/json");
      return res.end(JSON.stringify(now === "ok" ? { url: `/${course}/video/${n}.mp4` } : { erro: true }));
    }
    if (kind !== "aula") { res.statusCode = 404; return res.end(); }
    visits.push(`${course}${n}`);
    res.setHeader("Content-Type", "text/html; charset=utf-8");
    if (state(course, n, true) === "login") return res.end('<!doctype html><title>Entrar</title><form><input type="email"><input type="password"></form>');
    return res.end(`<!doctype html><title>Aula ${n} | Violão | Escola</title><main><h1>Aula ${n}</h1><div id="player"></div><p>${"Descrição da aula, com bastante texto. ".repeat(8)}</p></main>
      <aside>${Array.from({ length: count }, (_, i) => `<a href="/${course}/aula/${i + 1}"><span>Aula ${i + 1}</span><span>00:0${i % 9 + 1}:00</span></a>`).join("")}</aside>
      <script>fetch("/${course}/dados/${n}").then((r) => r.json()).then((d) => { document.querySelector("#player").innerHTML = d.url ? '<video width="640" height="360" src="' + d.url + '"></video>'
        : '<div><span>Não foi possível carregar o vídeo. Tente recarregar.</span> <button>Tentar novamente</button></div>'; });</script>`);
  });
  const tmp = fs.mkdtempSync(path.join(os.tmpdir(), "instavel-")), children = [];
  t.after(async () => { for (const c of children) c.kill(); site.closeAllConnections(); site.close(); await new Promise((r) => setTimeout(r, 300)); fs.rmSync(tmp, { recursive: true, force: true, maxRetries: 5 }); });
  const start = (course, ...more) => {
    const out = path.join(tmp, course + ".json"), events = [];
    const args = [path.join(__dirname, "course-scraper.js"), `http://127.0.0.1:${site.address().port}/${course}/aula/1`, "--detectar", "--automatico", "--headless", "--eventos", "--parar-pela-entrada", "--saida", out, "--perfil", path.join(tmp, course), ...more];
    if (chromium) args.push("--navegador", "chromium", "--executavel", chromium);
    const child = spawn(process.execPath, args);
    children.push(child);
    let text = "";
    child.stdout.setEncoding("utf8").on("data", (d) => {
      const lines = (text += d).split("\n"); text = lines.pop();
      for (const l of lines) if (l.startsWith(cs.EVENT_PREFIX)) events.push({ ...JSON.parse(l.slice(cs.EVENT_PREFIX.length)), em: Date.now() });
    });
    const of = (kind) => events.filter((e) => e.tipo === kind);
    const until = async (kind, times = 1) => { for (let i = 0; i < 450 && of(kind).length < times; i++) await new Promise((r) => setTimeout(r, 200)); assert.ok(of(kind).length >= times, `sem "${kind}": ${JSON.stringify(events.slice(-4))}`); return of(kind)[times - 1]; };
    return { child, events, of, until, send: (line) => child.stdin.write(line + "\n"), ids: () => (of("midias").at(-1)?.itens || []).map((m) => m.id),
      exit: new Promise((r) => child.on("exit", r)), urls: () => JSON.parse(fs.readFileSync(out, "utf8")).aulas.map((a) => new URL(a.url).pathname) };
  };
  return { start, visits };
}
const MESSAGE = "Não foi possível carregar o vídeo. Tente recarregar.";

test("ponta a ponta: quando a página para de carregar os vídeos, a detecção espera e continua da mesma aula", { skip: !hasPlaywright() && "playwright-core não instalado" }, async (t) => {
  // O site entrega cinco vídeos e recusa até ficar 10 s sem pedidos. No outro curso, só a aula 3 está quebrada: não é motivo para esperar.
  let served = 0, last = 0, fixed = false;
  const { start, visits } = await unreliableSite(t, 10, (course, n, page) => {
    if (page) return "ok";
    if (course === "quebrada") return n === 3 && !fixed ? "erro" : "ok";
    if (served >= 5 && Date.now() - last > 10000) served = -100;
    last = Date.now();
    return served++ < 5 ? "ok" : "erro";
  });
  const all = Array.from({ length: 10 }, (_, i) => i + 1);
  const pausing = start("pausa", "--esperas", "11,11,11");
  await pausing.until("inicio");
  const broken = start("quebrada", "--aulas", "1-6", "--abas", "1");

  const pause = await pausing.until("pausa");
  assert.deepEqual([pause.motivo, pause.codigo, pause.mensagem, pause.segundos], ["pagina", 0, MESSAGE, 11]);
  await pausing.until("retomada");
  const ready = await pausing.until("pronto");
  assert.deepEqual([ready.ok, ready.total, ready.faltam], [10, 10, 0]);
  assert.deepEqual(pausing.ids(), all);
  assert.deepEqual(pausing.of("aula").map((e) => e.atual), all); // cada vídeo é contado uma vez, mesmo tentado de novo
  assert.ok(pausing.of("aula").every((e) => e.ok));
  pausing.send("usar " + all.join(","));
  assert.equal(await pausing.exit, 0);
  assert.deepEqual(pausing.urls(), all.map((n) => `/pausa/video/${n}.mp4`));

  const end = await broken.until("pronto");
  assert.deepEqual([end.ok, end.total, end.faltam, broken.of("pausa").length], [5, 6, 1, 0]);
  const failed = broken.of("aula").find((e) => !e.ok);
  assert.equal(failed.ordem, 3);
  assert.match(failed.erro, /a página não carregou o vídeo: "Não foi possível/); // e não "item sem vídeo, ignorado"
  // Depois de três arquivos diretos seguidos, não espera mais 4 s por uma playlist que não vem.
  const times = broken.of("aula"), gap = times.at(-1).em - times.at(-2).em;
  assert.ok(gap < 4000, `a última aula levou ${gap} ms`);
  // Continuar lê só a que falta, com o navegador já fechado.
  fixed = true;
  broken.send("continuar");
  const again = await broken.until("pronto", 2);
  assert.deepEqual([again.ok, again.faltam, broken.of("aula").at(-1).atual], [6, 0, 6]);
  assert.equal(visits.filter((v) => v === "quebrada2").length, 1);
  broken.send("usar 3,1");
  assert.equal(await broken.exit, 0);
  assert.deepEqual(broken.urls(), ["/quebrada/video/1.mp4", "/quebrada/video/3.mp4"]);
});

test("ponta a ponta: a detecção que o site interrompe guarda a lista e continua de onde parou", { skip: !hasPlaywright() && "playwright-core não instalado" }, async (t) => {
  let freed = false;
  const { start, visits } = await unreliableSite(t, 6, (course, n, page) => {
    if (freed || n <= 2) return "ok";
    return course === "sessao" && page ? "login" : course === "preso" && !page ? "limite" : course === "lento" && !page ? "erro" : "ok";
  });
  // Cada navegador só abre depois que o anterior carregou a página: três abrindo juntos, com os outros testes rodando,
  // deixaram o Windows do CI sem abrir a primeira página em 30 s.
  const stuck = start("preso", "--abas", "1", "--esperas", "2");
  await stuck.until("inicio");
  const session = start("sessao", "--abas", "1");
  await session.until("inicio");
  const slow = start("lento", "--abas", "1", "--esperas", "600");

  // 429: espera na primeira recusa; recusando de novo, para e avisa.
  const pause = await stuck.until("pausa");
  assert.deepEqual([pause.motivo, pause.codigo, pause.faltam], ["limite", 429, 4]);
  const cut = await stuck.until("interrompido");
  assert.deepEqual([cut.motivo, cut.ok, cut.faltam, stuck.ids()], ["limite", 2, 4, [1, 2]]);
  assert.equal(visits.filter((v) => v === "preso4").length, 0); // não insiste com as outras aulas

  // Sessão encerrada: esperar não resolve, avisa na hora.
  const out = await session.until("interrompido");
  assert.deepEqual([out.motivo, out.ok, session.of("pausa").length], ["login", 2, 0]);

  // Parar durante uma espera longa mantém a lista; continuar volta a ler.
  await slow.until("pausa");
  slow.send("parar");
  const stopped = await slow.until("parado");
  assert.deepEqual([stopped.ok, stopped.faltam], [2, 4]);

  freed = true;
  for (const run of [stuck, session, slow]) run.send("continuar");
  for (const [name, run] of Object.entries({ preso: stuck, sessao: session, lento: slow })) {
    const ready = await run.until("pronto");
    assert.deepEqual([name, ready.ok, ready.faltam, run.ids()], [name, 6, 0, [1, 2, 3, 4, 5, 6]]);
    assert.equal(visits.filter((v) => v === name + "2").length, 1); // as que já estavam na lista não abrem de novo
    run.send("usar 6");
    assert.equal(await run.exit, 0);
    assert.deepEqual(run.urls(), [`/${name}/video/6.mp4`]);
  }
});

// No fim do arquivo: a lista já tem todos os testes com navegador.
if (withBrowser.length) nodeTest.describe("com navegador", { concurrency: JOBS }, () => {
  for (const name of withBrowser) nodeTest(name, () => runAlone(name));
});
