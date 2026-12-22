#!/usr/bin/env node
// Captura a lista de aulas de um curso e o link HLS/DASH de cada aula, com Playwright (Node).
//
// Alternativa à extensão Video Downloader Capture: usa o Chrome ou o Edge que você já tem aberto e logado
// (--navegador-aberto) ou abre um navegador com um perfil próprio (onde você faz login uma vez), lê a lista de aulas da
// tela, abre aula por aula e registra pela rede (inclusive dentro do iframe do player) a playlist de cada
// aula com Referer, Origin, User-Agent e Cookie. O resultado é o JSON que o Video Downloader Studio importa
// (curso, aulas[] com ordem, titulo, url, modulo, tipo e cabecalhos).
//
// Use somente em cursos que você tem direito de acessar. Conteúdo com DRM não é baixável e é sinalizado.
"use strict";

const fs = require("node:fs");
const net = require("node:net");
const os = require("node:os");
const path = require("node:path");
const { parseArgs } = require("node:util");

const LESSON_LIST_JS = fs.readFileSync(path.join(__dirname, "lesson_list.js"), "utf8");
const DEFAULT_PROFILE = path.join(os.homedir(), ".video-downloader-scraper", "perfil");
const KEPT_HEADERS = ["Referer", "Origin", "User-Agent", "Cookie"];
const HLS_TYPES = new Set(["application/vnd.apple.mpegurl", "application/x-mpegurl", "audio/mpegurl", "audio/x-mpegurl"]);
const DASH_TYPES = new Set(["application/dash+xml"]);
const MEDIA_URL = /\.(m3u8|mpd)(?:$|[?#])/i;
const DRM_MARKERS = ["SAMPLE-AES", "com.widevine", "com.apple.streamingkeydelivery", "skd://", "com.microsoft.playready",
  "urn:uuid:edef8ba9", "urn:uuid:9a04f079", "cenc:default_KID"];
const EXPIRY_KEYS = ["expires", "exp", "expiry", "Expires", "token_expires"];
const FORMATS = ["mp4", "mkv", "webm", "mp3", "m4a", "opus"];
const BROWSERS = ["chrome", "msedge", "chromium"];
const BROWSER_NAMES = { chrome: "Google Chrome", msedge: "Microsoft Edge", chromium: "Chromium" };
/** Tempo para você responder "Permitir" na pergunta que o navegador mostra a cada conexão. */
const PERMISSION_TIMEOUT = 90_000;

// ---------------------------------------------------------------- funções puras (testadas sem navegador)

/** "hls" ou "dash" pela extensão do caminho ou pelo Content-Type; null para o resto (segmentos etc.). */
function mediaKind(rawUrl, contentType) {
  let url;
  try { url = new URL(rawUrl); } catch { return null; }
  if (!/^https?:$/.test(url.protocol) || url.username || url.password) return null;
  const p = url.pathname.toLowerCase();
  if (p.endsWith(".m3u8")) return "hls";
  if (p.endsWith(".mpd")) return "dash";
  if (/\.(ts|m4s|mp4|m4a|aac|vtt|key|js|css|json|html?|jpe?g|png|gif|svg|webp)$/.test(p)) return null;
  const type = String(contentType || "").split(";")[0].trim().toLowerCase();
  if (HLS_TYPES.has(type)) return "hls";
  if (DASH_TYPES.has(type)) return "dash";
  return null;
}

/** Mesma playlist com token renovado: só a query mudou. */
function sameMediaPath(a, b) {
  try { const x = new URL(a), y = new URL(b); return x.origin === y.origin && x.pathname === y.pathname; } catch { return false; }
}

const isMasterPlaylist = (body) => !!body && (body.includes("#EXT-X-STREAM-INF") || body.includes("<MPD"));
const hasDrm = (body) => !!body && DRM_MARKERS.some((m) => body.toLowerCase().includes(m.toLowerCase()));

/** Só Referer, Origin, User-Agent e Cookie (o Studio descarta o resto), sem quebras de linha. */
function pickHeaders(raw, cookieFallback = "") {
  const lower = {};
  for (const [k, v] of Object.entries(raw || {})) lower[k.toLowerCase()] = v;
  const out = {};
  for (const name of KEPT_HEADERS) {
    let value = String(lower[name.toLowerCase()] || "").trim();
    if (name === "Cookie" && !value) value = String(cookieFallback || "").trim();
    if (!value || /[\x00-\x1f\x7f]/.test(value)) continue;
    if ((name === "Referer" || name === "Origin") && !/^https?:\/\//i.test(value)) continue;
    out[name] = value.slice(0, name === "Cookie" ? 16384 : 4096);
  }
  return out;
}

const cookieHeader = (cookies) => (cookies || []).filter((c) => c.name).map((c) => `${c.name}=${c.value}`).join("; ");

/** Data de expiração do token quando o link traz expires=<epoch> (Bunny, CloudFront, Akamai etc.). */
function tokenExpiry(rawUrl) {
  let url;
  try { url = new URL(rawUrl); } catch { return null; }
  for (const key of EXPIRY_KEYS) {
    for (const value of url.searchParams.getAll(key)) {
      if (/^\d+$/.test(value) && +value >= 1e9 && +value <= 99999999999) return new Date(+value * 1000);
    }
  }
  return null;
}

function normalizeTitle(text) {
  return String(text || "").normalize("NFD").replace(/[\u0300-\u036f]/g, "").toLowerCase().replace(/[^a-z0-9]+/g, " ").trim();
}

/** "Aula 1 | Curso X | Rocketseat" -> "Curso X" quando há 3+ partes; senão a primeira parte. */
function courseFromTitle(title) {
  const parts = String(title || "").split(/\s+[|–—-]\s+/).map((p) => p.trim()).filter(Boolean);
  if (parts.length >= 3) return parts[parts.length - 2];
  return parts[0] || "";
}

/** "1-5,8,10-" -> índices 0-based. Vazio = todas. */
function parseRange(spec, total) {
  if (!spec) return [...Array(total).keys()];
  const picked = [];
  for (let chunk of spec.split(",")) {
    chunk = chunk.trim();
    if (!chunk) continue;
    const m = /^(?:(\d+)?\s*-\s*(\d+)?|(\d+))$/.exec(chunk);
    if (!m) throw new Error(`Intervalo inválido: "${chunk}". Use, por exemplo, 1-5,8,10-`);
    const start = m[3] ? +m[3] : +(m[1] || 1);
    const end = m[3] ? +m[3] : +(m[2] || total);
    for (let n = Math.max(start, 1); n <= Math.min(end, total); n++) if (!picked.includes(n - 1)) picked.push(n - 1);
  }
  return picked;
}

/** JSON no formato do Studio. Aulas sem link ficam de fora (o Studio exige URL); a ordem original é mantida. */
function buildManifest(course, lessons, format) {
  const aulas = [];
  for (const lesson of lessons) {
    if (!lesson.url) continue;
    const item = { ordem: lesson.ordem, titulo: lesson.titulo, url: lesson.url };
    for (const key of ["duracao", "modulo", "tipo"]) if (lesson[key]) item[key] = lesson[key];
    if (lesson.cabecalhos && Object.keys(lesson.cabecalhos).length) item.cabecalhos = lesson.cabecalhos;
    aulas.push(item);
  }
  const manifest = { curso: course || "Curso", aulas };
  if (format) manifest.formato = format;
  return manifest;
}

const GENERIC_MODULE = /^(conte[uú]dos?( do curso)?|aulas?|lista de aulas|m[oó]dulos?|cronograma|curr[ií]culo|playlist|grade( do curso)?|course content|contents?|lessons?)$/i;

/** Módulo vira subpasta no Studio: tira títulos genéricos da lista ("Conteúdo") e, se sobrar um módulo só, nenhum. */
function cleanModules(lessons, keep = true) {
  for (const l of lessons) if (!keep || GENERIC_MODULE.test(String(l.modulo || "").trim())) l.modulo = "";
  if (new Set(lessons.map((l) => l.modulo).filter(Boolean)).size <= 1) for (const l of lessons) l.modulo = "";
  return lessons;
}

function safeFileName(value) {
  const name = String(value || "").replace(/[\x00-\x1f<>:"/\\|?*]/g, "_").trim().replace(/\.+$/, "");
  return (name || "curso").slice(0, 100);
}

// ---------------------------------------------------------------- captura pela rede

/** Ouve as requisições da página e dos iframes de outras origens (como o player Bunny). */
class NetworkCapture {
  /** source: o contexto ou, no navegador do dia a dia, só a aba da captura (as suas outras abas ficam de fora). */
  constructor(context, source = context) {
    this.context = context;
    this.candidates = [];
    this.active = false;
    source.on("request", (request) => this.onRequest(request));
    source.on("response", (response) => this.onResponse(response));
  }
  reset() { this.candidates = []; this.active = true; }
  stop() { this.active = false; }
  onRequest(request) {
    if (!this.active) return;
    const kind = mediaKind(request.url());
    if (kind && !this.candidates.some((c) => c.url === request.url())) this.candidates.push({ url: request.url(), kind, request, response: null, body: undefined });
  }
  onResponse(response) {
    if (!this.active) return;
    const url = response.url();
    const hit = this.candidates.find((c) => c.url === url);
    if (hit) { hit.response = response; return; }
    // Playlist sem extensão: decide pelo Content-Type.
    const kind = mediaKind(url, response.headers()["content-type"]);
    if (kind) this.candidates.push({ url, kind, request: response.request(), response, body: undefined });
  }
  fresh(taken) { return this.candidates.filter((c) => !taken.some((t) => sameMediaPath(c.url, t))); }
}

async function readBody(candidate) {
  if (candidate.body !== undefined) return candidate.body;
  candidate.body = null;
  try {
    if (candidate.response && candidate.response.status() === 200) candidate.body = (await candidate.response.text()).slice(0, 2_000_000);
  } catch { /* corpo indisponível (iframe fechado etc.) */ }
  return candidate.body;
}

/** Prefere a playlist mestre (todas as qualidades); senão a primeira vista. */
async function choose(candidates) {
  if (!candidates.length) return null;
  for (const c of candidates) if (isMasterPlaylist(await readBody(c))) return c;
  const named = candidates.find((c) => /\/(playlist|master|index)\.m3u8$|\/manifest\.mpd$/i.test(new URL(c.url).pathname));
  return named || candidates[0];
}

// ---------------------------------------------------------------- navegador

const log = (message) => console.log(message);
const EVENT_PREFIX = "::studio::";
let eventsOn = false;
/** Com --eventos, uma linha JSON por etapa para o Studio acompanhar o progresso (o texto normal continua). */
function emit(event) { if (eventsOn) console.log(EVENT_PREFIX + JSON.stringify(event)); }
const sleep = (ms) => new Promise((r) => setTimeout(r, ms));
const now = () => performance.now() / 1000;

function evaluateList(page, opts, mode = "read", extra = {}) {
  return page.evaluate(`(${LESSON_LIST_JS.trim().replace(/;\s*$/, "")})(${JSON.stringify({
    mode, lessonSelector: opts.seletorAulas || "", moduleSelector: opts.seletorModulos || "", ...extra,
  })})`);
}

/** Há um player de vídeo na página: iframe de serviço de vídeo conhecido ou um <video> em qualquer frame. */
async function hasPlayer(page, listing) {
  if (listing.player) return true;
  for (const frame of page.frames()) {
    try { if (await frame.evaluate(() => !!document.querySelector("video"))) return true; } catch { /* frame saiu */ }
  }
  return false;
}

async function waitForList(page, opts, timeoutSeconds) {
  const deadline = now() + timeoutSeconds;
  let last = {};
  while (now() < deadline) {
    try {
      last = await evaluateList(page, opts);
      // Com --login, só aceita a lista de uma aula aberta (com player de vídeo na página), para não confundir
      // links ou cards da página inicial (eventos com horário "19:00") com aulas enquanto você ainda está entrando.
      if ((last.aulas || []).length >= 2 && (!opts.login || (await hasPlayer(page, last)))) {
        await sleep(1000); // a lista costuma terminar de renderizar logo depois
        return await evaluateList(page, opts);
      }
    } catch (error) {
      if (String(error).includes("Seletor CSS")) throw error; // senão: navegação em andamento
    }
    await sleep(1000);
  }
  // Lista que não passou nos critérios (ex.: sem player com --login) não vale.
  return opts.login ? { ...last, aulas: [] } : last;
}

/** Abre seções recolhidas (aria-expanded=false) para que todas as aulas apareçam na tela. */
function expandModules(page) {
  return page.evaluate(() => {
    let n = 0;
    for (const el of document.querySelectorAll('[aria-expanded="false"]')) {
      if (el.closest('header,nav[aria-label*="menu" i]')) continue;
      el.click(); n++;
    }
    return n;
  });
}

/** Alguns players só pedem a playlist ao dar play: clica no botão de play dentro dos frames. */
async function tryPlay(page) {
  for (const frame of page.frames()) {
    for (const selector of ["button[aria-label*='play' i]", ".plyr__control--overlaid", ".vjs-big-play-button", "video"]) {
      try {
        const loc = frame.locator(selector).first();
        if ((await loc.count()) && (await loc.isVisible())) { await loc.click({ timeout: 1500 }); return; }
      } catch { /* tenta o próximo */ }
    }
  }
}

async function heading(page, timeout = 1000) {
  try { return (await page.locator("h1").first().innerText({ timeout })).trim(); } catch { return ""; }
}

/** Lê a lista inteira da página: abre cada seção recolhível (sanfona que abre uma de cada vez) e junta as aulas. */
async function readPage(page, opts) {
  const sections = opts.seletorAulas ? [] : await evaluateList(page, opts, "sections");
  if (!sections.length) return evaluateList(page, opts);
  let base = null;
  const aulas = [], seen = new Set();
  for (const section of sections) {
    if (await evaluateList(page, opts, "expand", { label: section.label })) await sleep(1200);
    const listing = await evaluateList(page, opts);
    base = base || listing;
    for (const a of listing.aulas || []) {
      // Seção da aula: a que tem o título de módulo lido junto da aula; senão a que acabou de abrir.
      const owner = sections.find((s) => a.modulo && normalizeTitle(s.label).includes(normalizeTitle(a.modulo))) || section;
      const key = `${normalizeTitle(owner.label)}|${normalizeTitle(a.titulo)}`;
      if (seen.has(key)) continue;
      seen.add(key);
      aulas.push({ ...a, secao: owner.label });
    }
  }
  return { ...base, aulas, source: "seções" };
}

/** Nome do módulo de uma página do curso: "Fundamentos | Curso X | Escola" -> "Fundamentos". */
function pageModule(listing) {
  const parts = String(listing.title || "").split(/\s+[|–—]\s+/).map((p) => p.trim()).filter(Boolean);
  return (parts.length >= 3 ? parts[0] : "") || String(listing.heading || "").trim();
}

/** Mesmo curso: os dois primeiros segmentos do caminho iguais (/jornada/curso-x/...). Evita seguir para outro curso. */
function sameCourse(a, b) {
  try {
    const x = new URL(a), y = new URL(b);
    if (x.origin !== y.origin) return false;
    const px = x.pathname.split("/").filter(Boolean), py = y.pathname.split("/").filter(Boolean);
    return px.length >= 2 && py.length >= 2 ? px[0] === py[0] && px[1] === py[1] : true;
  } catch { return false; }
}

/**
 * Página de módulo no formato /<seção>/<curso>/<tipo>/<módulo>[/...] (ex.: /jornada/curso-x/sala/fundamentos/aula/y):
 * devolve o molde "/jornada/curso-x/sala/" e a chave do módulo "/jornada/curso-x/sala/fundamentos". Senão, null.
 */
function moduleKey(rawUrl) {
  try {
    const url = new URL(rawUrl);
    const parts = url.pathname.split("/").filter(Boolean);
    if (parts.length < 4) return null;
    const template = `${url.origin}/${parts.slice(0, 3).join("/")}/`;
    return { template, key: template + parts[3] };
  } catch { return null; }
}

/** Endereços dos módulos do curso, na ordem da página que lista mais deles (a página de conteúdos do curso). */
function orderModules(startKey, found) {
  const best = found.slice().sort((a, b) => b.length - a.length)[0] || [];
  const order = [...best];
  for (const list of [[startKey], ...found]) for (const key of list) if (!order.includes(key)) order.push(key);
  return order;
}

/**
 * Lê as aulas de todas as páginas (níveis/módulos) do curso. Segue "Próximo conteúdo - módulo" (que pode passar por um
 * atalho como /classroom/x ou pela página de conteúdos do curso) só para descobrir os endereços dos módulos com o mesmo
 * molde da página inicial; depois abre cada módulo nessa ordem. Sem esse molde, lê as páginas pela própria corrente.
 */
async function readCourse(page, opts, first) {
  const start = moduleKey(page.url());
  const pages = [];
  const add = async (listing) => {
    const full = await readPage(page, opts);
    if (!(full.aulas || []).length) return;
    pages.push({ url: page.url(), modulo: pageModule(full), listing: full });
    log(`Página ${pages.length}: ${pageModule(full) || "(sem nome)"} - ${full.aulas.length} aulas`);
    emit({ tipo: "modulo", nome: pageModule(full), aulas: full.aulas.length, pagina: pages.length });
  };
  if (opts.soEstaPagina || !(first.aulas || []).length) { if ((first.aulas || []).length) await add(first); return pages; }

  // 1) Descoberta: percorre a corrente de "próximo" juntando links de módulos com o mesmo molde.
  const firstUrl = page.url();
  const found = [];
  const chain = []; // páginas da corrente com lista (para cursos sem molde)
  const visited = new Set();
  const collect = async () => {
    let hrefs = [];
    try { hrefs = await evaluateList(page, opts, "hrefs"); } catch { /* navegando */ }
    const keys = [];
    for (const href of [page.url(), ...hrefs]) {
      const m = moduleKey(href);
      if (m && start && m.template === start.template && !keys.includes(m.key)) keys.push(m.key);
    }
    found.push(keys);
  };
  await collect();
  for (let hop = 0; hop < 8; hop++) {
    visited.add(page.url().split("#")[0]);
    let next = "";
    try { next = await evaluateList(page, opts, "next"); } catch { /* página trocando */ }
    if (!next || visited.has(next.split("#")[0])) break;
    await page.goto(next, { waitUntil: "domcontentloaded" });
    if (!sameCourse(firstUrl, page.url()) && !(start && found.flat().length)) break; // saiu do curso sem molde
    await sleep(2500); // páginas de app (Next.js) terminam de montar os links depois do carregamento
    const listing = await waitForList(page, { ...opts, login: false }, 8);
    if (!start) { if (sameCourse(firstUrl, page.url()) && (listing.aulas || []).length) chain.push(page.url()); else break; }
    await collect();
    // Página sem aulas que lista vários módulos = página de conteúdos do curso: já dá a ordem completa.
    if (start && !(listing.aulas || []).length && found[found.length - 1].length >= 2) break;
  }

  // 2) Leitura: cada módulo na ordem (ou a corrente, sem molde).
  const urls = start ? orderModules(start.key, found) : [firstUrl, ...chain];
  for (const [i, url] of urls.entries()) {
    const target = i === 0 && start && url === start.key ? firstUrl : url;
    await page.goto(target, { waitUntil: "domcontentloaded" });
    const listing = await waitForList(page, { ...opts, login: false }, 30);
    if ((listing.aulas || []).length) await add(listing);
    else log(`Sem lista de aulas em ${url} (ignorado).`);
  }
  return pages;
}

async function openLesson(page, opts, lesson, index) {
  const beforeUrl = page.url();
  const beforeH1 = await heading(page);
  if (lesson.link) { await page.goto(lesson.link, { waitUntil: "domcontentloaded" }); return; }
  if (lesson.secao && (await evaluateList(page, opts, "expand", { label: lesson.secao }))) await sleep(800);
  if (!(await evaluateList(page, opts, "click", { title: lesson.titulo, index })))
    throw new Error("não encontrei a linha da aula na lista para clicar");
  const deadline = now() + 10;
  while (now() < deadline) {
    await sleep(300);
    const h1 = await heading(page, 500);
    if (page.url() !== beforeUrl || (h1 && h1 !== beforeH1)) return;
  }
}

async function waitForPlaylist(page, capture, opts, taken) {
  const deadline = now() + opts.tempo;
  let played = false, firstSeen = null;
  while (now() < deadline) {
    await sleep(250);
    const fresh = capture.fresh(taken);
    if (fresh.length && firstSeen === null) firstSeen = now();
    if (firstSeen !== null) {
      // Espera um pouco depois da 1ª playlist para a mestre (se vier depois) entrar também.
      if (now() - firstSeen > 2) return true;
      for (const c of fresh) if (isMasterPlaylist(await readBody(c))) return true;
    }
    if (!played && now() > deadline - opts.tempo / 2) { await tryPlay(page); played = true; }
  }
  return capture.fresh(taken).length > 0;
}

async function isLocked(page, opts) {
  try { return !!(await evaluateList(page, opts)).locked; } catch { return false; }
}

async function captureLesson(page, capture, opts, lesson, index, taken) {
  capture.reset();
  await openLesson(page, opts, lesson, index);
  for (let attempt = 0; attempt < 2; attempt++) {
    if (attempt) {
      if (await isLocked(page, opts)) break;
      // A aula já estava aberta (ou o player não recarregou): recarrega a página uma vez.
      await page.reload({ waitUntil: "domcontentloaded" });
    }
    if (await waitForPlaylist(page, capture, opts, taken)) break;
  }
  capture.stop();
  const result = { ...lesson };
  const h1 = await heading(page);
  if (opts.tituloDaPagina && h1) result.titulo = h1.slice(0, 250);
  const fresh = capture.fresh(taken);
  const chosen = await choose(fresh);
  if (!chosen) {
    result.erro = (await isLocked(page, opts)) ? "aula bloqueada (sem acesso)" : "nenhuma playlist HLS/DASH apareceu na rede";
    return result;
  }
  let headers = {};
  try { headers = await chosen.request.allHeaders(); } catch { headers = chosen.request.headers(); }
  const cookies = cookieHeader(await capture.context.cookies([chosen.url]));
  Object.assign(result, { url: chosen.url, tipo: chosen.kind, cabecalhos: pickHeaders(headers, cookies) });
  if (hasDrm(await readBody(chosen))) result.aviso = "a playlist indica DRM; o download provavelmente não vai funcionar";
  const expiry = tokenExpiry(chosen.url);
  if (expiry) result.expira = expiry.toISOString();
  // Todas as playlists desta aula (mestre e qualidades) ficam reservadas para não irem para a próxima.
  taken.push(...fresh.map((c) => c.url));
  return result;
}

function loadPlaywright() {
  for (const name of ["playwright-core", "playwright"]) {
    try { return require(name); } catch { /* tenta o próximo */ }
  }
  return null;
}

/** Pasta de dados padrão do navegador, a do dia a dia (mesma regra do Playwright). */
function userDataDir(browser, platform = process.platform, env = process.env, home = os.homedir()) {
  if (platform === "win32") {
    const local = env.LOCALAPPDATA || path.join(home, "AppData", "Local");
    return path.join(local, ...(browser === "msedge" ? ["Microsoft", "Edge"] : ["Google", "Chrome"]), "User Data");
  }
  if (platform === "darwin") {
    return path.join(home, "Library", "Application Support", ...(browser === "msedge" ? ["Microsoft Edge"] : ["Google", "Chrome"]));
  }
  return env.CHROME_USER_DATA_DIR ||
    path.join(env.CHROME_CONFIG_HOME || env.XDG_CONFIG_HOME || path.join(home, ".config"), browser === "msedge" ? "microsoft-edge" : "google-chrome");
}

/** Porta do arquivo DevToolsActivePort, que o navegador grava quando a depuração remota está ativada. */
function activePort(text) {
  const port = Number(String(text || "").split("\n")[0].trim());
  return Number.isInteger(port) && port > 0 && port < 65536 ? port : 0;
}

/** O arquivo pode ter sobrado de uma execução anterior: confere se alguém responde na porta. */
function portOpen(port) {
  return new Promise((resolve) => {
    const socket = net.createConnection(port, "127.0.0.1");
    const done = (value) => { socket.destroy(); resolve(value); };
    socket.once("connect", () => done(true));
    socket.once("error", () => done(false));
    socket.setTimeout(500, () => done(false));
  });
}

/** Chrome e Edge abertos com a depuração remota ativada, começando pelo preferido. Não conecta nem pergunta nada. */
async function openBrowsers(preferred, dirOf = (name) => userDataDir(name)) {
  const found = [];
  for (const name of preferred === "msedge" ? ["msedge", "chrome"] : ["chrome", "msedge"]) {
    const dir = dirOf(name);
    if (found.some((f) => f.dir === dir)) continue;
    let port = 0;
    try { port = activePort(fs.readFileSync(path.join(dir, "DevToolsActivePort"), "utf8")); } catch { /* desativada ou não instalado */ }
    if (port && (await portOpen(port))) found.push({ name, dir });
  }
  return found;
}

/** Mesmo site, contando subdomínios: app.escola.com.br e www.escola.com.br. */
function sameSite(a, b) {
  const site = (raw) => {
    const url = new URL(raw);
    if (!/^https?:$/.test(url.protocol)) return "";
    if (/^[\d.]+$/.test(url.hostname) || url.hostname.includes(":")) return url.hostname;
    const labels = url.hostname.split(".");
    const last = labels.length;
    const size = last > 2 && labels[last - 1].length === 2 && labels[last - 2].length <= 3 ? 3 : 2;
    return labels.slice(-size).join(".");
  };
  try { const x = site(a); return !!x && x === site(b); } catch { return false; }
}

/**
 * Conecta ao Chrome ou ao Edge do dia a dia, já logado, pela opção oficial do navegador (chrome://inspect/#remote-debugging).
 * O navegador pergunta a cada conexão, e só continua se você permitir. Com os dois disponíveis, vale o que tem uma aba da
 * plataforma do curso aberta. Devolve null, com o motivo no log, quando não dá.
 */
async function connectOpenBrowser(playwright, opts) {
  const found = await openBrowsers(opts.navegador);
  let chosen = null, reason = "";
  for (const { name, dir } of found) {
    const label = BROWSER_NAMES[name];
    emit({ tipo: "permissao", nome: label });
    log(`${label} aberto. Se ele perguntar "Permitir a depuração remota?" (Allow remote debugging?), clique em Permitir (Allow).`);
    let browser;
    try {
      const target = `remote-debugging://${name}?userDataDir=${encodeURIComponent(dir)}`;
      // noDefaults: não mexe em downloads, fontes e tema do seu navegador.
      browser = await playwright.chromium.connectOverCDP(target, { timeout: PERMISSION_TIMEOUT, noDefaults: true });
    } catch {
      reason = `o ${label} não autorizou a conexão (cancelada, sem resposta ou bloqueada)`;
      log(`Sem conexão: ${reason}.`);
      continue;
    }
    const context = browser.contexts().find((c) => c.pages().some((p) => sameSite(p.url(), opts.url)));
    if (!context && !browser.contexts().length) { await browser.close(); continue; }
    if (context || !chosen) {
      if (chosen) await chosen.browser.close();
      chosen = { browser, context: context || browser.contexts()[0], label, tab: !!context };
    } else await browser.close();
    if (context) break;
  }
  if (chosen) {
    emit({ tipo: "navegador", nome: chosen.label, aberto: true, motivo: "" });
    log(`Usando o ${chosen.label} que já estava aberto${chosen.tab ? ", onde a plataforma do curso já está aberta" : ""}. A captura roda numa aba nova.`);
    return chosen;
  }
  const setup = reason ? "" : ` Para ativar, abra ${opts.navegador === "msedge" ? "edge" : "chrome"}://inspect/#remote-debugging no seu navegador`
    + ` e marque "Allow remote debugging for this browser instance".`;
  if (!reason) reason = "nenhum Chrome ou Edge aberto com a depuração remota ativada";
  emit({ tipo: "navegador", nome: BROWSER_NAMES[opts.navegador], aberto: false, motivo: reason });
  log(`Não deu para usar o navegador já aberto: ${reason}. Abrindo uma janela própria.${setup}`);
  return null;
}

/** Roda dentro da página: tira o som das aulas, sem deixar o player gravar "mudo" como sua preferência. */
function silenceMedia() {
  const mute = (event) => { if (event.target instanceof HTMLMediaElement) event.target.muted = true; };
  for (const type of ["loadstart", "play", "playing"]) window.addEventListener(type, mute, true);
  window.addEventListener("volumechange", (event) => event.stopImmediatePropagation(), true);
}

async function launch(playwright, opts) {
  const passThrough = (route) => route.continue();
  let shared = null;
  if (opts.cdp) {
    const browser = await playwright.chromium.connectOverCDP(opts.cdp, { noDefaults: true });
    shared = { browser, context: browser.contexts()[0] || (await browser.newContext()) };
  } else if (opts.navegadorAberto) {
    shared = await connectOpenBrowser(playwright, opts);
  }
  if (shared) {
    // É o seu navegador do dia a dia: escuta e intercepta só a aba nova, e no fim fecha só ela.
    const { browser, context } = shared;
    const page = await context.newPage();
    await page.route(MEDIA_URL, passThrough);
    await page.addInitScript(silenceMedia);
    return { context, page, source: page, close: async () => {
      try { if (!page.isClosed()) await page.close(); } catch { /* navegador já fechou */ }
      await browser.close(); // numa conexão CDP só desconecta; o navegador continua aberto
    } };
  }
  fs.mkdirSync(opts.perfil, { recursive: true });
  const options = { headless: opts.headless, viewport: null, args: ["--autoplay-policy=no-user-gesture-required", "--mute-audio"] };
  if (opts.navegador !== "chromium") options.channel = opts.navegador;
  if (opts.executavel) options.executablePath = opts.executavel;
  const context = await playwright.chromium.launchPersistentContext(opts.perfil, options);
  // Com interceptação ativa o Chromium não usa o cache HTTP: as playlists voltam 200, nunca 304.
  await context.route(MEDIA_URL, passThrough);
  const page = context.pages()[0] || (await context.newPage());
  return { context, page, source: context, close: () => context.close() };
}

/** Fecha a aba (ou a janela própria) da captura em andamento; usado ao parar pelo Studio. */
let closeCapture = null;

async function run(opts) {
  const playwright = loadPlaywright();
  if (!playwright) {
    log("Playwright não está instalado. Rode  npm install  nesta pasta (tools/course-scraper).");
    return 2;
  }
  const { context, page, source, close } = await launch(playwright, opts);
  closeCapture = close;
  try {
    const capture = new NetworkCapture(context, source);
    log(`Abrindo ${opts.url}`);
    await page.goto(opts.url, { waitUntil: "domcontentloaded" });
    let listTimeout = opts.tempoLista ?? 30;
    if (opts.login) {
      listTimeout = opts.tempoLista ?? 900;
      emit({ tipo: "login", segundos: listTimeout });
      log("Faça login e abra uma aula do curso, com a lista de aulas visível, na janela do navegador."
        + " A captura começa sozinha quando a lista aparecer (espera até 15 min).");
    }
    if (opts.expandirModulos) {
      log(`Seções abertas: ${await expandModules(page)}`);
      await sleep(1500);
    }
    const listing = await waitForList(page, opts, listTimeout);
    if (!(listing.aulas || []).length) {
      log("Não encontrei a lista de aulas na tela. Abra uma aula com a lista lateral visível (use --login),"
        + " ou informe --seletor-aulas com o seletor CSS das aulas.");
      return 3;
    }
    const course = opts.curso || courseFromTitle(listing.title) || "Curso";
    // Abre as seções recolhidas e segue "Próximo conteúdo - módulo" até a última página do curso.
    const pages = await readCourse(page, opts, listing);
    const lessons = [];
    pages.forEach((p, pageIndex) => p.listing.aulas.forEach((lesson, rowIndex) => lessons.push({ ...lesson, pagina: pageIndex, linha: rowIndex,
      // Curso em várias páginas (níveis): o módulo é a página; numa página só, o título de seção da lista.
      modulo: pages.length > 1 ? p.modulo || lesson.modulo : lesson.modulo })));
    log(`Curso: ${course} | ${lessons.length} aulas encontradas em ${pages.length} página(s) (${listing.source})`);
    emit({ tipo: "lista", curso: course, aulas: lessons.length, paginas: pages.length });
    lessons.forEach((lesson, i) => { lesson.ordem = i + 1; });
    cleanModules(lessons, !opts.semModulos);
    const pad = (n) => String(n).padStart(3, "0");
    if (opts.somenteLista) {
      for (const l of lessons) log(`${pad(l.ordem)}  ${(l.modulo || "-").slice(0, 30).padEnd(30)}  ${(l.duracao || "").padStart(8)}  ${l.titulo}`);
      return 0;
    }

    const picked = parseRange(opts.aulas, lessons.length);
    emit({ tipo: "inicio", total: picked.length });
    const results = [];
    const taken = [];
    let current = pages.length - 1; // a leitura terminou na última página
    // Números escritos em --aulas além do fim da lista (faixas abertas como "10-" não contam).
    const missing = [...String(opts.aulas || "").matchAll(/\d+/g)].map((m) => +m[0]).filter((n) => n > lessons.length);
    if (missing.length) log(`Aviso: a lista tem ${lessons.length} aulas; estas posições não existem: ${[...new Set(missing)].join(", ")}`);
    for (const [n, idx] of picked.entries()) {
      if (page.isClosed()) { log("A aba da captura foi fechada; as aulas restantes ficaram sem link."); results.push(...picked.slice(n).map((i) => ({ ...lessons[i], erro: "a aba da captura foi fechada" }))); break; }
      const lesson = lessons[idx];
      let result;
      try {
        if (lesson.pagina !== current) {
          await page.goto(pages[lesson.pagina].url, { waitUntil: "domcontentloaded" });
          await waitForList(page, { ...opts, login: false }, 30);
          current = lesson.pagina;
        }
        result = await captureLesson(page, capture, opts, lesson, lesson.linha, taken);
      } catch (error) {
        result = { ...lesson, erro: String(error.message || error).split("\n")[0].slice(0, 200) };
      }
      results.push(result);
      const status = result.url ? `OK ${result.tipo.toUpperCase()}` : `FALHOU: ${result.erro}`;
      log(`[${n + 1}/${picked.length}] ${pad(lesson.ordem)} ${lesson.titulo.slice(0, 70)} -> ${status}${result.aviso ? ` (${result.aviso})` : ""}`);
      emit({ tipo: "aula", atual: n + 1, total: picked.length, ordem: lesson.ordem, titulo: lesson.titulo, ok: !!result.url, erro: result.erro || "", aviso: result.aviso || "" });
      await sleep(opts.pausa * 1000);
    }

    const manifest = buildManifest(course, results, opts.formato);
    const ok = manifest.aulas.length;
    if (!ok) {
      log(`\nNenhuma das ${picked.length} aulas teve link; nenhum JSON foi gravado.`);
      return 4;
    }
    const out = opts.saida ? path.resolve(opts.saida) : path.join(process.cwd(), `${safeFileName(course)}.json`);
    fs.writeFileSync(out, JSON.stringify(manifest, null, 2), "utf8");
    log(`\n${ok} de ${picked.length} aulas com link. JSON salvo em: ${out}`);
    const failed = results.filter((r) => !r.url);
    if (failed.length) log(`Sem link: ${failed.map((r) => pad(r.ordem)).join(", ")}  (rode de novo com --aulas para tentar só essas)`);
    const expiries = results.map((r) => r.expira).filter(Boolean).sort();
    emit({ tipo: "fim", arquivo: out, ok, total: picked.length, semLink: failed.map((r) => r.ordem), expira: expiries[0] || "" });
    if (expiries.length) log(`Os links expiram a partir de ${expiries[0]} (UTC). Importe no Studio e baixe antes disso.`);
    const withCookie = manifest.aulas.some((a) => a.cabecalhos && a.cabecalhos.Cookie);
    log(withCookie ? "O arquivo contém cookies da sua sessão e links com token: não compartilhe e apague depois de importar."
      : "Os links têm token de acesso: não compartilhe o arquivo e apague depois de importar.");
    return 0;
  } finally {
    closeCapture = null;
    await close();
  }
}

const HELP = `Uso: node course-scraper.js <url> [opções]

Captura a lista de aulas e os links HLS/DASH de um curso e gera o JSON do Video Downloader Studio.

  <url>                    Página de uma aula do curso, com a lista de aulas visível
  --curso NOME             Nome do curso no JSON (padrão: tirado do título da página)
  --saida ARQUIVO          Arquivo JSON de saída (padrão: <curso>.json na pasta atual)
  --aulas 1-5,8,10-        Quais aulas capturar, pela posição na lista (padrão: todas)
  --login                  Espera (até 15 min) você fazer login e abrir uma aula com a lista visível
  --perfil PASTA           Pasta do perfil do navegador (padrão: ${DEFAULT_PROFILE})
  --navegador NOME         chrome (padrão), msedge ou chromium
  --executavel CAMINHO     Caminho de um Chromium/Chrome específico
  --navegador-aberto       Usa o Chrome ou o Edge já aberto e logado, se a depuração remota estiver ativada nele
                           (chrome://inspect/#remote-debugging); senão, abre a janela com o perfil próprio
  --cdp URL                Conecta a um Chrome já aberto com --remote-debugging-port (ex.: http://127.0.0.1:9222)
  --headless               Sem janela (só depois que o login estiver salvo no perfil)
  --tempo S                Segundos de espera pela playlist de cada aula (padrão: 25)
  --tempo-lista S          Segundos de espera pela lista de aulas (padrão: 30; com --login, 900)
  --pausa S                Pausa entre aulas, em segundos (padrão: 1)
  --seletor-aulas CSS      Seletor CSS das aulas, se a lista não for detectada sozinha
  --seletor-modulos CSS    Seletor CSS dos títulos de módulo
  --expandir-modulos       Abre módulos recolhidos antes de ler a lista
  --titulo-da-pagina       Usa o h1 da aula aberta como título, em vez do texto da lista
  --sem-modulos            Não preenche módulo: todas as aulas ficam direto na pasta escolhida no Studio
  --so-esta-pagina         Não segue o link "Próximo conteúdo - módulo" (curso dividido em várias páginas)
  --formato F              Formato sugerido ao Studio: ${FORMATS.join(", ")}
  --somente-lista          Só mostra a lista de aulas detectada, sem capturar links
  --eventos                Também escreve o progresso em linhas JSON (${EVENT_PREFIX}{...}), para o Studio
  --parar-pela-entrada     Para e fecha a aba da captura quando a entrada padrão fechar (usado pelo Studio)
  -h, --help               Mostra esta ajuda`;

function parseCli(argv) {
  const { values, positionals } = parseArgs({
    args: argv, allowPositionals: true, strict: true,
    options: {
      curso: { type: "string" }, saida: { type: "string" }, aulas: { type: "string" }, login: { type: "boolean" },
      perfil: { type: "string" }, navegador: { type: "string" }, executavel: { type: "string" }, cdp: { type: "string" },
      headless: { type: "boolean" }, tempo: { type: "string" }, "tempo-lista": { type: "string" }, pausa: { type: "string" },
      "seletor-aulas": { type: "string" }, "seletor-modulos": { type: "string" }, "expandir-modulos": { type: "boolean" },
      "titulo-da-pagina": { type: "boolean" }, "sem-modulos": { type: "boolean" }, formato: { type: "string" }, "somente-lista": { type: "boolean" },
      "navegador-aberto": { type: "boolean" }, "parar-pela-entrada": { type: "boolean" }, eventos: { type: "boolean" }, "so-esta-pagina": { type: "boolean" }, help: { type: "boolean", short: "h" },
    },
  });
  if (values.help) return { help: true };
  if (positionals.length !== 1) throw new Error("Informe a URL da aula (uma só).");
  const number = (name, fallback) => {
    if (values[name] === undefined) return fallback;
    const n = Number(values[name]);
    if (!Number.isFinite(n) || n < 0) throw new Error(`--${name} precisa ser um número.`);
    return n;
  };
  const navegador = values.navegador || "chrome";
  if (!BROWSERS.includes(navegador)) throw new Error(`--navegador: use ${BROWSERS.join(", ")}.`);
  if (values.formato && !FORMATS.includes(values.formato)) throw new Error(`--formato: use ${FORMATS.join(", ")}.`);
  return {
    url: positionals[0], curso: values.curso, saida: values.saida, aulas: values.aulas, login: !!values.login,
    perfil: path.resolve(values.perfil || DEFAULT_PROFILE), navegador, executavel: values.executavel, cdp: values.cdp,
    headless: !!values.headless, tempo: number("tempo", 25), tempoLista: number("tempo-lista", undefined), pausa: number("pausa", 1),
    seletorAulas: values["seletor-aulas"], seletorModulos: values["seletor-modulos"], expandirModulos: !!values["expandir-modulos"],
    tituloDaPagina: !!values["titulo-da-pagina"], formato: values.formato, somenteLista: !!values["somente-lista"], semModulos: !!values["sem-modulos"],
    eventos: !!values.eventos, soEstaPagina: !!values["so-esta-pagina"],
    navegadorAberto: !!values["navegador-aberto"], pararPelaEntrada: !!values["parar-pela-entrada"],
  };
}

async function main(argv = process.argv.slice(2)) {
  let opts;
  try {
    opts = parseCli(argv);
  } catch (error) {
    log(`${error.message}\n\n${HELP}`);
    return 1;
  }
  if (opts.help) { log(HELP); return 0; }
  eventsOn = !!opts.eventos;
  if (!opts.pararPelaEntrada) return run(opts);
  const stop = async () => {
    try { if (closeCapture) await closeCapture(); } catch { /* navegador já fechou */ }
    process.exit(130);
  };
  process.stdin.once("end", stop);
  process.stdin.resume();
  try { return await run(opts); } finally { process.stdin.off("end", stop); process.stdin.destroy(); }
}

module.exports = {
  mediaKind, sameMediaPath, isMasterPlaylist, hasDrm, pickHeaders, cookieHeader, tokenExpiry, normalizeTitle,
  courseFromTitle, parseRange, buildManifest, cleanModules, safeFileName, parseCli, main, EVENT_PREFIX, pageModule, sameCourse, moduleKey, orderModules,
  userDataDir, activePort, openBrowsers, sameSite,
};

if (require.main === module) {
  process.on("SIGINT", () => { log("\nInterrompido."); process.exit(130); });
  main().then((code) => { process.exitCode = code; }, (error) => { log(`Erro: ${error.stack || error}`); process.exitCode = 1; });
}
