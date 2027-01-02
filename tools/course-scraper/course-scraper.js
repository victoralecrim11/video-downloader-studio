#!/usr/bin/env node
// Captura a lista de aulas de um curso e o vídeo de cada aula (HLS, DASH, arquivo direto ou player de hospedagem), com Playwright (Node).
//
// Alternativa à extensão Video Downloader Capture: usa o Chrome ou o Edge que você já tem aberto e logado
// (--navegador-aberto) ou abre um navegador com um perfil próprio (onde você faz login uma vez), lê a lista de aulas da
// tela, abre aula por aula e registra pela rede (inclusive dentro do iframe do player) a playlist ou o arquivo de cada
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
/** Pedaços do vídeo: a captura só precisa da playlist, e baixá-los em cada aula ocupava a internet à toa. */
const SEGMENT_URL = /^https?:\/\/[^?#]+\.(ts|m4s|m4v|m4a|mp4|aac|webm|mov|ogv)(?:$|[?#])/i;
/** Arquivo de vídeo inteiro. Só conta quando quem pede é o próprio <video>: pedaços de HLS/DASH são pedidos por script. */
const VIDEO_PATH = /\.(mp4|m4v|webm|mov|ogv|mkv)$/;
const DEFAULT_TABS = 3;
const MAX_TABS = 6;
/** Falhas seguidas que fazem a captura voltar a uma aba só (a plataforma pode limitar aulas abertas ao mesmo tempo). */
const STRIKES = 4;
const LOCKED = "vídeo bloqueado (sem acesso)";
const PROTECTED = "vídeo protegido por DRM (não pode ser baixado)";
const NOT_FOUND = "nenhum vídeo reconhecido (HLS, DASH, arquivo de vídeo ou player de hospedagem)";
const NO_VIDEO = "item sem vídeo (texto ou documento), ignorado";
/** Motivos que não mudam ao tentar de novo. */
const FINAL = new Set([LOCKED, PROTECTED, NO_VIDEO]);
/** Segundos que um arquivo direto ou um player incorporado espera por uma playlist, que tem preferência. */
const PLAYLIST_GRACE = 4;
/** Depois de três aulas seguidas só com arquivo direto, o curso é assim: a espera pela playlist cai para isto. */
const SHORT_GRACE = 1;
/** Esperas, em segundos, quando o site para de entregar os vídeos na detecção automática; depois da última, ela é interrompida. */
const WAITS = [120, 300, 900];
/** Espera pedida pelo site (Retry-After) maior que isto: não segura a detecção, avisa e para. */
const LONGEST_WAIT = 1800;
/** Intervalo mínimo entre aulas depois que o site parou de entregar os vídeos uma vez. */
const SLOW_PAUSE = 3;
const DRM_SYSTEMS = ["com.widevine", "com.apple.streamingkeydelivery", "skd://", "com.microsoft.playready",
  "urn:uuid:edef8ba9", "urn:uuid:9a04f079", "urn:uuid:94ce86fb", "cenc:default_KID"];
const EXPIRY_KEYS = ["expires", "exp", "expiry", "Expires", "token_expires"];
const FORMATS = ["mp4", "mkv", "webm", "mp3", "m4a", "opus"];
const BROWSERS = ["chrome", "msedge", "firefox", "opera", "brave", "vivaldi", "chromium"];
const BROWSER_NAMES = { chrome: "Google Chrome", msedge: "Microsoft Edge", firefox: "Firefox", opera: "Opera", brave: "Brave", vivaldi: "Vivaldi", chromium: "Chromium" };
const supportsOpenBrowser = (name) => name === "chrome" || name === "msedge";
const defaultProfile = (name) => name === "chrome" ? DEFAULT_PROFILE : DEFAULT_PROFILE + "-" + name;

/** Only native browser executables, never the daily-use profile. Flatpak installs are found by flatpakBrowser. */
function browserExecutable(browser, platform = process.platform, env = process.env) {
  const names = {
    opera: ["opera", "opera-stable"],
    brave: ["brave-browser", "brave-browser-stable", "brave"],
    vivaldi: ["vivaldi", "vivaldi-stable"],
    chromium: ["chromium", "chromium-browser"],
  }[browser];
  if (!names) return undefined;
  const candidates = [];
  if (platform === "win32") {
    const roots = [env.LOCALAPPDATA, env.ProgramFiles, env["ProgramFiles(x86)"], env.PROGRAMFILES].filter(Boolean);
    const sub = {
      opera: ["Programs/Opera/opera.exe", "Opera/opera.exe"],
      brave: ["BraveSoftware/Brave-Browser/Application/brave.exe"],
      vivaldi: ["Vivaldi/Application/vivaldi.exe"],
      chromium: ["Chromium/Application/chrome.exe"],
    }[browser];
    for (const root of roots) for (const rel of sub) candidates.push(path.join(root, rel));
    if (browser === "opera") for (const root of roots) for (const rel of ["Programs/Opera", "Opera"]) {
      const dir = path.join(root, rel);
      try {
        const versions = fs.readdirSync(dir).filter(n => /^\d+(?:\.\d+)+$/.test(n));
        versions.sort((a,b) => b.localeCompare(a, undefined, { numeric: true }));
        for (const version of versions) candidates.push(path.join(dir, version, "opera.exe"));
      } catch { /* Opera not installed here */ }
    }
  } else if (platform === "darwin") {
    const apps = { opera: "Opera", brave: "Brave Browser", vivaldi: "Vivaldi", chromium: "Chromium" };
    candidates.push(path.join("/Applications", apps[browser] + ".app", "Contents", "MacOS", apps[browser]));
  } else {
    for (const dir of (env.PATH || "").split(path.delimiter).filter(Boolean))
      for (const name of names) candidates.push(path.resolve(dir, name));
    for (const name of names) candidates.push(path.join("/usr/bin", name), path.join("/usr/local/bin", name));
  }
  return candidates.find(file => {
    try { fs.accessSync(file, fs.constants.X_OK); return fs.statSync(file).isFile(); } catch { return false; }
  });
}

/** Navegadores do Flathub: o identificador do aplicativo e a pasta de dados dentro de ~/.var/app/<id>/config. */
const FLATPAKS = {
  chrome: { id: "com.google.Chrome", data: "google-chrome" }, msedge: { id: "com.microsoft.Edge", data: "microsoft-edge" },
  opera: { id: "com.opera.Opera" }, brave: { id: "com.brave.Browser" }, vivaldi: { id: "com.vivaldi.Vivaldi" }, chromium: { id: "org.chromium.Chromium" },
};

/** Identificador do navegador instalado pelo Flatpak, para o usuário ou para o sistema todo; undefined quando não há. */
function flatpakBrowser(browser, platform = process.platform, env = process.env, home = os.homedir()) {
  const id = FLATPAKS[browser]?.id;
  if (platform !== "linux" || !id) return undefined;
  const roots = [env.FLATPAK_USER_DIR || path.join(env.XDG_DATA_HOME || path.join(home, ".local", "share"), "flatpak"), env.FLATPAK_SYSTEM_DIR || "/var/lib/flatpak"];
  return roots.some((root) => fs.existsSync(path.join(root, "app", id, "current"))) ? id : undefined;
}

/** Chrome e Edge instalados por pacote no Linux, nos caminhos em que o Playwright os procura. */
const SYSTEM_BROWSERS = { chrome: "/opt/google/chrome/chrome", msedge: "/opt/microsoft/msedge/msedge" };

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

/** "video" para um arquivo de vídeo inteiro pedido pelo próprio <video> (fromElement); null para pedaços e o resto. */
function directKind(rawUrl, fromElement, contentType) {
  if (!fromElement) return null;
  let url;
  try { url = new URL(rawUrl); } catch { return null; }
  if (!/^https?:$/.test(url.protocol) || url.username || url.password) return null;
  const p = url.pathname.toLowerCase();
  if (VIDEO_PATH.test(p)) return "video";
  if (/\.(ts|m4s|m3u8|mpd)$/.test(p)) return null;
  const type = String(contentType || "").split(";")[0].trim().toLowerCase();
  return type.startsWith("video/") && type !== "video/mp2t" ? "video" : null;
}

/**
 * Players de hospedagens que o yt-dlp do Studio sabe abrir pelo endereço do iframe. Servem quando a rede não mostra uma
 * playlist (YouTube, Vimeo). Bunny, Panda, Cloudflare e Mux mostram, e ficam de fora.
 */
const EMBEDS = [
  [/^player\.vimeo\.com$/, /^\/video\/\d+/],
  [/^(www\.)?dailymotion\.com$/, /^\/embed\/video\/\w+/],
  [/^geo\.dailymotion\.com$/, /^\/player/, "video"],
  [/^(www\.)?loom\.com$/, /^\/embed\/[\da-f]{32}/],
  [/^fast\.wistia\.(net|com)$/, /^\/embed\/iframe\/\w+/],
  [/^streamable\.com$/, /^\/[es]\/\w+/],
  [/^players\.brightcove\.net$/, /\/index\.html$/, "videoId"],
  [/^play\.vidyard\.com$/, /^\/[\w-]{8,}/],
  [/^videos\.sproutvideo\.com$/, /^\/embed\/[\da-f]+/],
  [/^drive\.google\.com$/, /^\/file\/d\/[\w-]+\/preview/],
];

/** Endereço para o Studio baixar o vídeo deste iframe: { url, kind: "youtube" | "pagina" }, ou null. */
function embedSource(rawUrl) {
  let url;
  try { url = new URL(rawUrl); } catch { return null; }
  if (url.protocol !== "https:" || url.username || url.password) return null;
  if (/^(www\.)?youtube(-nocookie)?\.com$/.test(url.hostname)) {
    const id = /^\/embed\/([\w-]{11})$/.exec(url.pathname.replace(/\/$/, ""));
    return id && id[1] !== "videoseries" ? { url: `https://www.youtube.com/watch?v=${id[1]}`, kind: "youtube" } : null;
  }
  const known = EMBEDS.some(([host, path, param]) => host.test(url.hostname) && path.test(url.pathname) && (!param || url.searchParams.get(param)));
  return known ? { url: url.href.split("#")[0], kind: "pagina" } : null;
}

const ID_PARAMS = ["v", "id", "video", "videoid", "video_id", "file", "media", "key", "name", "path", "aula", "lesson"];
/**
 * Mesma mídia com token renovado: só a query mudou. Num endereço sem extensão (/watch?v=, /arquivo?id=), o vídeo pode estar
 * na query: um identificador diferente é outro vídeo.
 */
function sameMediaPath(a, b) {
  try {
    const x = new URL(a), y = new URL(b);
    if (x.origin !== y.origin || x.pathname !== y.pathname) return false;
    if (/\.(m3u8|mpd|mp4|m4v|webm|mov|ogv|mkv)$/i.test(x.pathname)) return true;
    const ids = (u) => JSON.stringify([...u.searchParams].filter(([k]) => ID_PARAMS.includes(k.toLowerCase())).sort());
    return ids(x) === ids(y);
  } catch { return false; }
}

const isMasterPlaylist = (body) => !!body && (body.includes("#EXT-X-STREAM-INF") || body.includes("<MPD"));
const hasDrm = (body) => !!body && DRM_SYSTEMS.some((m) => body.toLowerCase().includes(m.toLowerCase()));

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
  // S3 e compatíveis: data de emissão + validade em segundos.
  const issued = /^(\d{4})(\d\d)(\d\d)T(\d\d)(\d\d)(\d\d)Z$/.exec(url.searchParams.get("X-Amz-Date") || "");
  const valid = url.searchParams.get("X-Amz-Expires") || "";
  if (issued && /^\d{1,7}$/.test(valid)) {
    const [y, mo, d, h, mi, s] = issued.slice(1).map(Number);
    return new Date(Date.UTC(y, mo - 1, d, h, mi, s) + valid * 1000);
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

/** JSON no formato do Studio. Aulas sem link ficam de fora (o Studio exige URL), menos em listOnly; a ordem original é mantida. */
function buildManifest(course, lessons, format, listOnly = false) {
  const aulas = [];
  for (const lesson of lessons) {
    if (!lesson.url && !listOnly) continue;
    const item = { ordem: lesson.ordem, titulo: lesson.titulo };
    if (lesson.url) item.url = lesson.url;
    for (const key of ["duracao", "modulo", "nivel", "tipo"]) if (lesson[key]) item[key] = lesson[key];
    if (lesson.cabecalhos && Object.keys(lesson.cabecalhos).length) item.cabecalhos = lesson.cabecalhos;
    aulas.push(item);
  }
  const manifest = { curso: course || "Curso", aulas };
  if (format) manifest.formato = format;
  return manifest;
}

const GENERIC_MODULE = /^(conte[uú]dos?( do curso)?|aulas?|lista de aulas|m[oó]dulos?|cronograma|curr[ií]culo|playlist|grade( do curso)?|course content|contents?|lessons?)$/i;

/**
 * Módulo vira subpasta no Studio: tira títulos genéricos da lista ("Conteúdo") e, se sobrar um módulo só, nenhum.
 * Com --sem-modulos (keep = false), o nome vai para "nivel", que o Studio da v1.1.61 usa só para gerar um MP4 por módulo.
 */
function cleanModules(lessons, keep = true) {
  for (const l of lessons) if (GENERIC_MODULE.test(String(l.modulo || "").trim())) l.modulo = "";
  if (new Set(lessons.map((l) => l.modulo).filter(Boolean)).size <= 1) for (const l of lessons) l.modulo = "";
  if (!keep) for (const l of lessons) { l.nivel = l.modulo; l.modulo = ""; }
  return lessons;
}

/** Módulos do curso, na ordem, com o número de aulas de cada um. */
function moduleSummary(lessons) {
  const count = new Map();
  for (const l of lessons) if (l.modulo) count.set(l.modulo, (count.get(l.modulo) || 0) + 1);
  return [...count].map(([nome, aulas]) => ({ nome, aulas }));
}

/** Módulo da aula aberta: pelo endereço ou, sem ele, pelo título. Título repetido em módulos diferentes não decide: "". */
function moduleOfLesson(lessons, url, title) {
  const here = String(url || "").split("#")[0], name = normalizeTitle(title);
  const linked = lessons.filter((l) => l.link && l.link.split("#")[0] === here), named = name ? lessons.filter((l) => normalizeTitle(l.titulo) === name) : [];
  const both = linked.filter((l) => named.includes(l));
  const modules = new Set((both.length ? both : linked.length ? linked : named).map((l) => l.modulo || ""));
  return modules.size === 1 ? [...modules][0] : "";
}

function safeFileName(value) {
  const name = String(value || "").replace(/[\x00-\x1f<>:"/\\|?*]/g, "_").trim().replace(/\.+$/, "");
  return (name || "curso").slice(0, 100);
}

// ---------------------------------------------------------------- captura pela rede

/** Ouve as requisições de uma aba e dos iframes de outras origens (como o player Bunny). */
class NetworkCapture {
  /**
   * source: o contexto (janela própria, inclui service workers) ou só a aba (navegador do dia a dia e abas extras).
   * others: abas extras, que têm a própria escuta e ficam de fora desta.
   */
  constructor(page, source = page, others = new Set()) {
    this.page = page;
    this.others = others;
    this.candidates = [];
    this.active = false;
    this.staleFrames = new Map();
    this.baseline = [];
    this.refused = null;
    this.listen(source);
  }
  listen(source) {
    source.on("request", (request) => this.onRequest(request));
    source.on("response", (response) => this.onResponse(response));
  }
  /** baseline: playlists da aula que a página mostrou sozinha; vistas de novo na própria página, podem ser dela ainda. */
  reset(baseline = []) { this.refused = null; this.candidates = []; this.staleFrames = new Map(); this.baseline = baseline; this.active = true; }
  stop() { this.active = false; }
  /** Players abertos agora: o que eles ainda pedirem depois da troca é da aula anterior. */
  markFrames() { this.staleFrames = new Map(this.page.frames().filter((f) => f.parentFrame()).map((f) => [f, f.url()])); }
  add(url, kind, request, response) {
    let stale = false;
    try {
      const frame = request.frame();
      if (this.others.has(frame.page())) return;
      stale = frame.parentFrame() ? this.staleFrames.get(frame) === frame.url() : this.baseline.some((u) => sameMediaPath(u, url));
    } catch { /* service worker ou frame que já saiu */ }
    this.candidates.push({ url, kind, request, response, body: undefined, stale, seen: now() });
  }
  onRequest(request) {
    if (!this.active) return;
    this.addEmbed(request);
    const kind = mediaKind(request.url()) || directKind(request.url(), request.resourceType() === "media");
    if (kind && !this.candidates.some((c) => c.url === request.url())) this.add(request.url(), kind, request, null);
  }
  onResponse(response) {
    if (!this.active) return;
    this.noteRefusal(response);
    const url = response.url();
    const hit = this.candidates.find((c) => c.url === url);
    if (hit) { hit.response = response; return; }
    // Mídia sem extensão: decide pelo Content-Type.
    const type = response.headers()["content-type"], request = response.request();
    const kind = mediaKind(url, type) || (response.status() < 300 ? directKind(url, request.resourceType() === "media", type) : null);
    if (kind) this.add(url, kind, request, response);
  }
  /** Guarda a resposta em que o site recusou a página, os dados ou o vídeo desta aula. O excesso de acessos (429) vale mais que as outras. */
  noteRefusal(response) {
    const codigo = response.status();
    if (codigo < 400 || codigo === 404 || this.refused?.codigo === 429) return;
    const request = response.request(), type = request.resourceType();
    if (!["document", "xhr", "fetch", "media"].includes(type)) return;
    try {
      const frame = request.frame();
      if (this.others.has(frame.page())) return;
      const documento = type === "document" && !frame.parentFrame();
      const video = type === "media" || !!mediaKind(response.url());
      if (!documento && !video && codigo !== 429 && !sameSite(response.url(), this.page.url())) return; // estatísticas e anúncios de terceiros
      this.refused = { codigo, documento, espera: retryAfter(response.headers()["retry-after"]) };
    } catch { /* service worker ou frame que já saiu */ }
  }
  /** Iframe de uma hospedagem conhecida abrindo: é uma navegação nova, então nunca é o player da aula anterior. */
  addEmbed(request) {
    const source = request.isNavigationRequest() && embedSource(request.url());
    if (!source) return;
    try {
      const frame = request.frame(), parent = frame.parentFrame();
      if (!parent || this.others.has(frame.page()) || this.candidates.some((c) => c.url === source.url)) return;
      this.candidates.push({ ...source, embed: true, parent: parent.url(), request, response: null, body: null, stale: false, seen: now() });
    } catch { /* frame que já saiu */ }
  }
  /**
   * Playlists que ainda não são de outra aula. As que parecem ser do player que já estava aberto antes da troca só valem se
   * nenhuma outra aparecer em 4 s (há plataformas que trocam o vídeo dentro do mesmo iframe).
   */
  fresh(taken) {
    // Vídeo que o próprio site recusou não serve: o link iria quebrado para a lista. O player incorporado é só a página da hospedagem,
    // que pode recusar este navegador e ainda assim ser baixada.
    const open = this.candidates.filter((c) => !(!c.embed && c.response && c.response.status() >= 400) && !taken.some((t) => sameMediaPath(c.url, t)));
    const own = open.filter((c) => !c.stale);
    return own.length ? own : open.filter((c) => now() - c.seen > 4);
  }
}

async function readBody(candidate) {
  if (candidate.body !== undefined) return candidate.body;
  if (!candidate.response) return null; // ainda não respondeu: tenta de novo na próxima consulta
  candidate.body = null;
  try {
    const text = candidate.response.status() === 200 && (await Promise.race([bodyText(candidate), sleep(6000)]));
    if (text) candidate.body = text.slice(0, 2_000_000);
  } catch { /* corpo indisponível (iframe fechado etc.) */ }
  return candidate.body;
}

/** Com o computador ocupado, o navegador às vezes descarta a resposta antes da leitura: a playlist é pedida mais uma vez. */
async function bodyText(candidate) {
  try { return await candidate.response.text(); } catch (error) { if (!isPlaylist(candidate)) throw error; }
  const { request } = candidate;
  const again = await request.frame().page().context().request.get(candidate.url, { headers: pickHeaders(await request.allHeaders()), timeout: 3000 });
  return again.status() === 200 ? again.text() : null;
}

const isPlaylist = (c) => c.kind === "hls" || c.kind === "dash";

/** Roda dentro do frame: os <video> com endereço próprio, com as qualidades oferecidas em <source>. */
function listVideos() {
  return [...document.querySelectorAll("video")].map((v) => {
    const box = v.getBoundingClientRect();
    const sources = [...v.querySelectorAll("source[src]")].map((s) => ({ url: s.src,
      size: +(/\d{3,4}/.exec(s.getAttribute("size") || s.getAttribute("res") || s.getAttribute("label") || "") || [0])[0] }));
    return { urls: [v.src, v.currentSrc, ...sources.map((s) => s.url)].filter(Boolean), sources, loop: v.loop, area: box.width * box.height };
  });
}

/** O arquivo do maior <video> da página, na melhor qualidade que ele oferece. Vídeo em repetição é enfeite da página, não aula. */
async function chooseVideo(page, candidates) {
  const videos = [];
  for (const frame of page.frames()) { try { videos.push(...(await frame.evaluate(listVideos))); } catch { /* frame saiu */ } }
  const ranked = [];
  for (const c of candidates) {
    let first = c.request;
    while (first.redirectedFrom()) first = first.redirectedFrom(); // a página tem o endereço de antes do redirecionamento
    const video = videos.find((v) => v.urls.includes(c.url) || v.urls.includes(first.url()));
    if (!video || !video.loop) ranked.push({ c, video, area: video ? video.area : 0 });
  }
  ranked.sort((a, b) => b.area - a.area);
  if (!ranked.length) return null;
  const { c, video } = ranked[0];
  const best = ((video && video.sources) || []).filter((s) => s.size && directKind(s.url, true, "video/mp4")).sort((a, b) => b.size - a.size)[0];
  return best ? { ...c, url: best.url } : c;
}

/** Playlist primeiro (a mestre, com todas as qualidades); depois o player de hospedagem; por último o arquivo direto. */
async function choose(page, all) {
  const candidates = all.filter(isPlaylist);
  if (!candidates.length) return all.find((c) => c.embed) || chooseVideo(page, all.filter((c) => c.kind === "video"));
  for (const c of candidates) if (isMasterPlaylist(await readBody(c))) return c;
  const named = candidates.find((c) => /\/(playlist|master|index)\.m3u8$|\/manifest\.mpd$/i.test(new URL(c.url).pathname));
  return named || candidates[0];
}

// ---------------------------------------------------------------- navegador

/** Depois de parar pelo Studio, a captura ainda em andamento não escreve mais nada: nem mensagens, nem por cima do JSON. */
let stopped = false;
const log = (message) => { if (!stopped) console.log(message); };
const EVENT_PREFIX = "::studio::";
let eventsOn = false;
/** Com --eventos, uma linha JSON por etapa para o Studio acompanhar o progresso (o texto normal continua). */
function emit(event) { if (eventsOn && !stopped) console.log(EVENT_PREFIX + JSON.stringify(event)); }
const sleep = (ms) => new Promise((r) => setTimeout(r, ms));
const now = () => performance.now() / 1000;

/**
 * O motivo de uma falha, em português e numa frase, para a janela do Studio. Os textos do Playwright são em inglês e trazem
 * o rastro interno; os erros criados aqui já são explicações e passam como estão.
 */
function failureReason(error, browser = "navegador") {
  const text = String(error?.message ?? error).replace(/\x1b\[[\d;]*m/g, ""), first = text.split("\n")[0].trim();
  if (/^browserType\./.test(first) || /^Failed to launch/.test(first)) {
    if (/distribution '[^']*' is not found|executable doesn't exist|ENOENT/i.test(text)) return `O ${browser} não foi encontrado neste computador. Instale-o ou escolha outro navegador.`;
    if (/existing browser session|ProcessSingleton|profile (?:appears to be|is already) in use|user data directory is already in use/i.test(text))
      return `A janela do ${browser} de uma captura anterior ainda está aberta. Feche essa janela e tente de novo.`;
    return `O ${browser} não abriu para a captura. Feche as janelas dele que uma captura anterior deixou abertas e tente de novo, ou escolha outro navegador.`;
  }
  if (/has been closed|Target closed|Browser closed|Target crashed|Page crashed/i.test(first)) return "O navegador ou a aba da captura foi fechada antes do fim.";
  if (/Download is starting/.test(first)) return "O endereço abre um arquivo para baixar, não uma página.";
  if (/ERR_NAME_NOT_RESOLVED|NS_ERROR_UNKNOWN_HOST/.test(first)) return "O endereço não foi encontrado. Confira se ele está certo.";
  if (/ERR_INTERNET_DISCONNECTED|NS_ERROR_OFFLINE/.test(first)) return "O computador está sem internet.";
  if (/ERR_CERT_|ERR_SSL_|SEC_ERROR_|SSL_ERROR_/.test(first)) return "O navegador recusou o certificado de segurança do site.";
  const code = /(?:net::|\b)((?:ERR|NS_ERROR)_[A-Z_]+)/.exec(first);
  if (code) return `A página não abriu: o site não respondeu como esperado (${code[1]}).`;
  if (/interrupted by another navigation|Execution context was destroyed|frame (?:was|got) detached/i.test(first)) return "A página trocou de endereço durante a leitura. Espere ela terminar de carregar e tente de novo.";
  if (/^\w+\.goto: Timeout/.test(first)) return "A página demorou demais para responder. Confira o endereço e a internet e tente de novo.";
  const css = /Seletor CSS.*/.exec(first);
  if (css) return css[0];
  if (first && error?.name === "Error" && !error.code && !/^\w+\.\w+: /.test(first)) return first;
  return `Erro inesperado durante a captura${error?.code ? ` (${error.code})` : ""}.`;
}

/** O rastro da falha para o registro, sem cores e sem o caminho dos endereços, que pode ter token. */
function failureDetail(error) {
  return String(error?.stack || error).replace(/\x1b\[[\d;]*m/g, "").replace(/\b((?:https?|wss?):\/\/[^\s/"'?#]+)[^\s"']*/g, "$1").slice(0, 4000);
}

/** Para o Studio, o motivo e o rastro vão num evento, e só o motivo aparece na janela; no terminal, o motivo vem por último. */
function reportFailure(error, opts) {
  const motivo = failureReason(error, BROWSER_NAMES[opts?.navegador]);
  if (eventsOn) emit({ tipo: "erro", motivo, detalhe: failureDetail(error) });
  else log(`${failureDetail(error)}\n\nErro: ${motivo}`);
  return 1;
}

/**
 * Abre um endereço e espera a página carregar. Uma página que já respondeu, mas demora a terminar, não derruba a captura:
 * quem chama já espera a lista de aulas aparecer. O mesmo vale quando a plataforma troca de endereço no meio.
 */
async function visit(page, url) {
  const before = page.url();
  try { await page.goto(url, { waitUntil: "commit" }); }
  catch (error) {
    if (!/interrupted by another navigation|net::ERR_ABORTED|NS_BINDING_ABORTED/.test(error.message)) throw error;
    // Só segue se a página mudou mesmo: na sua aba, ficar na anterior seria ler outro curso.
    for (const limit = now() + 5; page.url() === before && now() < limit;) await sleep(100);
    if (page.url() === before) throw error;
  }
  try { await page.waitForLoadState("domcontentloaded"); }
  catch (error) {
    if (page.isClosed() || !/Timeout/.test(error.message)) throw error;
    log("A página está demorando para terminar de carregar. Continuando com o que já apareceu.");
  }
}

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

const INDEX_PATH = /\/(conte[uú]dos?|contents?|m[oó]dulos?|modules?|aulas|lessons|curr[ií]culo|curriculum|visao-geral|overview)\/?$/i;

/** Módulos (níveis) do curso entre estes endereços, em ordem: links do mesmo curso com o molde mais comum. */
function courseModules(hrefs, courseUrl) {
  const groups = new Map();
  for (const href of hrefs) {
    const m = inCourse(href, courseUrl) && moduleKey(href);
    if (!m) continue;
    if (!groups.has(m.template)) groups.set(m.template, []);
    if (!groups.get(m.template).includes(m.key)) groups.get(m.template).push(m.key);
  }
  return [...groups.values()].sort((a, b) => b.length - a.length)[0] || [];
}

/** Endereço dentro do curso de courseUrl, comparando os dois primeiros segmentos (/jornada/curso-x). */
function inCourse(url, courseUrl) {
  try { return new URL(courseUrl).pathname.split("/").filter(Boolean).length >= 2 && new URL(url).pathname.split("/").filter(Boolean).length >= 2 && sameCourse(url, courseUrl); }
  catch { return false; }
}

/**
 * Espera uma aula com a lista visível ou a página do curso (a que lista os módulos, sem player). Se a plataforma desviou
 * para o login, volta sozinho para o endereço pedido quando você terminar de entrar.
 */
async function waitForStart(page, opts, timeoutSeconds) {
  const deadline = now() + timeoutSeconds;
  const pathOf = (url) => { try { return new URL(url).pathname.replace(/\/$/, ""); } catch { return ""; } };
  const asked = pathOf(opts.url);
  let detour = "", settled = 0, returns = 0, index = 0;
  while (now() < deadline) {
    const url = page.url();
    if (!opts.seletorAulas && !moduleKey(url) && inCourse(url, opts.url)) {
      try {
        const listing = await evaluateList(page, opts);
        const modules = courseModules(await evaluateList(page, opts, "hrefs"), url);
        const sections = await evaluateList(page, opts, "sections");
        // A página de uma aula também pode parecer isso até o player aparecer: sem um nome de índice, espera mais.
        const patience = INDEX_PATH.test(pathOf(url)) ? 2 : 6;
        const isIndex = (modules.length || sections.length) && !(await hasPlayer(page, listing));
        index = isIndex ? index + 1 : 0;
        if (index >= patience) return { listing, index: true };
        if (index) { await sleep(1000); continue; }
      } catch { index = 0; /* navegação em andamento */ }
    }
    const listing = await waitForList(page, opts, Math.min(1, Math.max(0, deadline - now())));
    if ((listing.aulas || []).length) return { listing, index: false };
    const path = pathOf(page.url());
    if (!detour && path !== asked) detour = path;
    let typing = true;
    try {
      typing = await page.evaluate(() => [...document.querySelectorAll("input")].some((i) => i.offsetParent &&
        (/^(password|email|tel)$/.test(i.type) || /one-time-code|username/.test(i.autocomplete) || /^\d?$/.test(i.placeholder) && i.maxLength === 1)));
    } catch { /* navegando */ }
    const sameOrigin = (() => { try { return new URL(page.url()).origin === new URL(opts.url).origin; } catch { return false; } })();
    settled = opts.login && detour && path !== detour && sameOrigin && !typing && !inCourse(page.url(), opts.url) ? settled + 1 : 0;
    if (settled >= 3 && returns < 2) {
      returns++; settled = 0;
      log(`Login concluído; voltando para ${opts.url}`);
      try { await visit(page, opts.url); } catch { /* a plataforma redirecionou */ }
      detour = "";
    }
  }
  return { listing: {}, index: false };
}

/** Endereços dos módulos na página do curso, abrindo cada seção recolhida. */
async function indexModules(page, opts) {
  const courseUrl = page.url();
  const hrefs = [];
  for (const section of await evaluateList(page, opts, "sections")) {
    let inside = await evaluateList(page, opts, "sectionHrefs", { label: section.label });
    if (!inside.length && !section.expanded && (await evaluateList(page, opts, "expand", { label: section.label }))) {
      await sleep(1200);
      inside = await evaluateList(page, opts, "sectionHrefs", { label: section.label });
    }
    hrefs.push(...inside); // na ordem das seções: um "Continuar" no topo da página não muda a ordem do curso
  }
  hrefs.push(...(await evaluateList(page, opts, "hrefs")));
  return courseModules(hrefs, courseUrl);
}

/**
 * Página do curso com os módulos recolhidos ("NÍVEL 1 Fundamentos 28 aulas"): abre cada seção, junta os endereços dos
 * módulos e lê a lista de aulas de cada um. Sem links, clica na primeira aula e segue como se ela tivesse sido aberta.
 */
async function readIndex(page, opts, index) {
  const courseUrl = page.url();
  const modules = await indexModules(page, opts);
  if (modules.length) {
    log(`Página do curso: ${modules.length} módulo(s) encontrado(s).`);
    const pages = await readPages(page, opts, opts.soEstaPagina ? modules.slice(0, 1) : modules);
    if (pages.length) return pages;
    // Os endereços eram das próprias aulas, em páginas sem lista: vale a lista da página do curso.
    if ((index.aulas || []).some((a) => a.link)) return [{ url: courseUrl, modulo: "", listing: index }];
    return [];
  }
  // A lista pode mostrar uma seção por vez: volta para a primeira.
  const [top] = await evaluateList(page, opts, "sections");
  if (top && (await evaluateList(page, opts, "expand", { label: top.label }))) await sleep(1200);
  const shown = await evaluateList(page, opts);
  if (!(shown.aulas || []).length) return [];
  log("Página do curso sem links de módulos: abrindo a primeira aula.");
  await openLesson(page, opts, shown.aulas[0], 0);
  const listing = await waitForList(page, { ...opts, login: true }, 30);
  return (listing.aulas || []).length ? readCourse(page, opts, listing) : [];
}

/** Lê a lista de aulas de cada endereço de módulo, na ordem. */
async function readPages(page, opts, urls) {
  const pages = [];
  for (const url of urls) {
    // Endereço de uma aula já lida: em várias plataformas a aula fica onde outras põem o módulo (/curso/x/aula/123).
    if (isListedLesson(url, pages)) continue;
    await visit(page, url);
    const listing = await waitForList(page, { ...opts, login: false }, 30);
    if (!(listing.aulas || []).length) {
      log(`Sem lista de aulas em ${url} (ignorado).`);
      if (!pages.length && urls.indexOf(url) >= 1) break; // dois seguidos sem lista: não são módulos
      continue;
    }
    // A lista repetida mostra que os endereços são de aulas. Se já há uma aula para cada um, não falta nenhum módulo.
    if (!(await addPage(page, opts, pages)) && pages.reduce((n, p) => n + p.listing.aulas.length, 0) >= urls.length) break;
  }
  return pages;
}

const pathOnly = (url) => String(url || "").split(/[?#]/)[0].replace(/\/$/, "");

/** O endereço é de uma aula que já está nas listas lidas, e não de um módulo: nelas, cada aula tem o próprio endereço. */
function isListedLesson(url, pages) {
  const key = moduleKey(url)?.key;
  return pages.some(({ listing }) => {
    const links = [...new Set(listing.aulas.map((a) => a.link).filter(Boolean))];
    if (links.includes(url)) return true;
    const keys = links.map((l) => moduleKey(l)?.key).filter(Boolean);
    // Módulo de verdade junta várias aulas na mesma chave (/curso/x/sala/m1/aula/1 e /aula/2).
    return links.length >= 2 && !!key && keys.includes(key) && new Set(keys).size >= links.length * 0.8;
  });
}

/** Identidade de cada aula, para comparar listas: o endereço dela ou, sem ele, módulo, título e duração. */
function lessonIds(aulas) {
  const linked = aulas.length > 0 && aulas.every((a) => a.link);
  // O que vem depois de "?" só conta quando é o que diferencia as aulas (?id=1, ?id=2).
  const short = linked && new Set(aulas.map((a) => pathOnly(a.link))).size === new Set(aulas.map((a) => a.link)).size;
  return { linked, ids: aulas.map((a) => (linked ? (short ? pathOnly(a.link) : a.link) : [a.modulo, a.titulo, a.duracao].map(normalizeTitle).join("|"))) };
}

/** Quanto da menor lista está na outra, de 0 a 1. */
function overlap(a, b) {
  const [small, large] = [new Set(a), new Set(b)].sort((x, y) => x.size - y.size);
  return small.size ? [...small].filter((id) => large.has(id)).length / small.size : 0;
}

/** Página de uma aula, e não de um módulo: o endereço ou o título na tela é o de uma aula da lista. */
function isLessonPage(url, listing) {
  const parts = String(listing.title || "").split(/\s+[|–—]\s+/).filter((p) => p.trim());
  const name = normalizeTitle(listing.heading);
  return listing.aulas.some((a) => a.link && pathOnly(a.link) === pathOnly(url)) && isListedLesson(url, [{ listing }])
    || parts.length < 3 && !!name && listing.aulas.some((a) => normalizeTitle(a.titulo) === name);
}

/** Módulos diferentes das páginas lidas, na ordem. */
function moduleNames(pages) {
  return [...new Set(pages.flatMap((p) => p.listing.aulas.map((a) => (pages.length > 1 ? p.modulo || a.modulo : a.modulo)))
    .filter((m) => m && !GENERIC_MODULE.test(m.trim())))];
}

/** Junta a lista desta página. Devolve false se ela só repete aulas já lidas: os endereços são de aulas, não de módulos. */
async function addPage(page, opts, pages) {
  const full = await readPage(page, opts);
  const aulas = full.aulas || [];
  if (!aulas.length) return true;
  const mine = lessonIds(aulas);
  if (aulas.length > 1 || mine.linked) {
    for (const old of [...pages]) {
      const theirs = lessonIds(old.listing.aulas);
      if (overlap(theirs.ids, mine.ids) < 0.8) continue;
      if (aulas.length <= old.listing.aulas.length) return false;
      pages.splice(pages.indexOf(old), 1); // esta página mostra a mesma lista, mais completa
    }
  }
  // Na página de uma aula, o título é o da aula: o módulo de cada aula é o título de seção da lista.
  const nome = isLessonPage(page.url(), full) ? "" : pageModule(full);
  pages.push({ url: page.url(), modulo: nome, listing: full });
  const names = moduleNames(pages), total = pages.reduce((n, p) => n + p.listing.aulas.length, 0);
  log(`Página ${pages.length}: ${nome || "(sem nome)"} - ${aulas.length} aulas (${names.length} módulo(s) e ${total} aulas até agora)`);
  emit({ tipo: "modulo", nome: nome || names[names.length - 1] || "", aulas: aulas.length, pagina: nome ? pages.length : Math.max(names.length, 1),
    modulos: nome ? 1 : moduleNames([pages[pages.length - 1]]).length });
  return true;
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

/**
 * Clica por dentro da página. O clique do Playwright imita o mouse, e o navegador traz a janela dele para a frente a cada
 * clique, por cima do programa que você está usando. Devolve false se outra coisa cobre o elemento.
 */
function press(el) {
  el.scrollIntoView({ block: "center", behavior: "instant" });
  const box = el.getBoundingClientRect(), x = box.left + box.width / 2, y = box.top + box.height / 2;
  const top = el.getRootNode().elementFromPoint(x, y);
  if (!top || !(el.contains(top) || top.contains(el))) return false;
  const at = { bubbles: true, cancelable: true, composed: true, view: window, clientX: x, clientY: y };
  for (const type of ["pointerdown", "mousedown", "pointerup", "mouseup"]) top.dispatchEvent(new (type.startsWith("p") ? PointerEvent : MouseEvent)(type, at));
  top.dispatchEvent(new MouseEvent("click", at));
  // Os controles do próprio navegador ignoram cliques feitos pela página.
  if (el.tagName === "VIDEO") setTimeout(() => { if (el.paused) el.play().catch(() => {}); }, 300);
  return true;
}

/** Alguns players só pedem a playlist ao dar play: clica no botão de play dentro dos frames. */
async function tryPlay(page, onlyPlayers = false) {
  for (const frame of page.frames()) {
    if (onlyPlayers) {
      try { if (!(await frame.evaluate(() => !!document.querySelector("video")))) continue; } catch { continue; }
    }
    for (const selector of ["button[aria-label*='play' i]", ".plyr__control--overlaid", ".vjs-big-play-button", "video"]) {
      try {
        const loc = frame.locator(selector).first();
        if ((await loc.count()) && (await loc.isVisible()) && (await loc.evaluate(press, null, { timeout: 1500 }))) return;
      } catch { /* tenta o próximo */ }
    }
  }
}

/** Título (h1) na tela agora; não espera por ele em páginas que não têm. */
async function heading(page) {
  try { return await page.evaluate(() => (document.querySelector("h1")?.innerText || "").trim()); } catch { return ""; }
}

/** Lê a lista inteira da página: abre cada seção recolhível (sanfona que abre uma de cada vez) e junta as aulas. */
async function readPage(page, opts) {
  const sections = opts.seletorAulas ? [] : await evaluateList(page, opts, "sections");
  if (!sections.length) return evaluateList(page, opts);
  let base = null;
  const aulas = [], seen = new Set();
  for (const section of sections) {
    if ((await evaluateList(page, opts, "expand", { label: section.label })) === "aberta") await sleep(1200);
    const listing = await evaluateList(page, opts);
    base = base || listing;
    for (const a of listing.aulas || []) {
      // Seção da aula: a que tem o título de módulo lido junto da aula; senão a que acabou de abrir.
      // "Ritmo" também está em "Ritmo avançado": o nome igual vale antes do que só contém.
      const name = normalizeTitle(a.modulo);
      const owner = (name && (sections.find((s) => normalizeTitle(s.nome) === name) || sections.find((s) => normalizeTitle(s.label).includes(name)))) || section;
      const key = `${normalizeTitle(owner.label)}|${normalizeTitle(a.titulo)}`;
      if (seen.has(key)) continue;
      seen.add(key);
      aulas.push({ ...a, secao: owner.label });
    }
  }
  // Uma seção do meio já aberta apareceria antes das anteriores: vale a ordem das seções na página.
  const position = new Map(sections.map((s, i) => [s.label, i]));
  aulas.sort((a, b) => position.get(a.secao) - position.get(b.secao));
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

/**
 * Ordem dos módulos nos links de uma página. O menu do curso é o maior trecho sem repetição; um link solto para o módulo
 * aberto (caminho da página, "onde parei") antes dele não conta como começo do curso.
 */
function menuOrder(keys, current) {
  const runs = [];
  let run = [];
  for (const key of keys) {
    if (key === run[run.length - 1]) continue;
    if (run.includes(key)) { runs.push(run); run = run.slice(run.indexOf(key) + 1); }
    run = [...run, key];
  }
  runs.push(run);
  const most = Math.max(...runs.map((r) => r.length));
  const longest = runs.filter((r) => r.length === most);
  return longest.filter((r) => r[0] !== current).pop() || longest.pop();
}

/**
 * Endereços dos módulos do curso, na ordem da página que lista mais deles (a página de conteúdos do curso). Um módulo que
 * falta nela entra ao lado do vizinho que tem nas outras páginas.
 */
function orderModules(startKey, found) {
  const order = [...(found.slice().sort((a, b) => b.length - a.length)[0] || [])];
  for (const list of [...found, [startKey]]) {
    list.forEach((key, i) => {
      if (order.includes(key)) return;
      const before = list.slice(0, i).reverse().find((k) => order.includes(k)), after = list.slice(i + 1).find((k) => order.includes(k));
      order.splice(before ? order.indexOf(before) + 1 : after ? order.indexOf(after) : order.length, 0, key);
    });
  }
  return order;
}

/**
 * Lê as aulas de todas as páginas (níveis/módulos) do curso, sempre a partir da primeira, seja qual for a aula aberta.
 * Primeiro só descobre os módulos: pelos links com o mesmo molde da página inicial, seguindo "Próximo conteúdo - módulo"
 * (que pode passar por um atalho como /classroom/x ou pela página de conteúdos do curso), e, se a página aberta não lista
 * o curso, pela página do curso e pelo "Módulo anterior". Depois abre cada módulo na ordem.
 */
async function readCourse(page, opts, first) {
  const start = moduleKey(page.url());
  if (opts.soEstaPagina || !(first.aulas || []).length) { const pages = []; if ((first.aulas || []).length) await addPage(page, opts, pages); return pages; }

  // 1) Descoberta, para a frente: percorre a corrente de "próximo" juntando links de módulos com o mesmo molde.
  const firstUrl = page.url();
  const found = [];
  let chain = [firstUrl]; // páginas da corrente com lista, na ordem do curso
  const visited = new Set();
  const inTemplate = (url) => { const m = moduleKey(url); return m && start && m.template === start.template ? m.key : ""; };
  const collect = async () => {
    let hrefs = [];
    try { hrefs = await evaluateList(page, opts, "moduleHrefs"); } catch { /* navegando */ }
    found.push(menuOrder(hrefs.map(inTemplate).filter(Boolean), inTemplate(page.url())));
    return found[found.length - 1];
  };
  const follow = async (mode) => {
    visited.add(page.url().split("#")[0]);
    let to = "";
    try { to = await evaluateList(page, opts, mode); } catch { /* página trocando */ }
    if (!to || visited.has(to.split("#")[0])) return null;
    await visit(page, to);
    if (!start && !sameCourse(firstUrl, page.url())) return null; // saiu do curso sem molde
    await sleep(2500); // páginas de app (Next.js) terminam de montar os links depois do carregamento
    return waitForList(page, { ...opts, login: false }, 8);
  };
  // A página aberta já lista o curso: só faltaria olhar para trás se ela não se incluísse nele.
  let whole = (await collect()).length >= 2 && !!start && found[0].includes(start.key);
  let links = [], previous = "";
  try { links = await evaluateList(page, opts, "hrefs"); previous = await evaluateList(page, opts, "prev"); } catch { /* navegando */ }
  for (let hop = 0; hop < 8; hop++) {
    const listing = await follow("next");
    if (!listing) break;
    const lessons = (listing.aulas || []).length;
    if (!start && !lessons) break;
    if (lessons && (!start || inTemplate(page.url()))) chain.push(page.url());
    const keys = await collect();
    // Página sem aulas que lista vários módulos = página de conteúdos do curso: já dá a ordem completa.
    if (start && !lessons && keys.length >= 2) { whole = true; break; }
  }

  // 2) O que vem antes da aula aberta: a página do curso (na Rocketseat, /jornada/<curso>/conteudos) e o "Módulo anterior".
  if (start && !whole) {
    const at = new URL(firstUrl), [kind, course] = at.pathname.split("/").filter(Boolean);
    const index = links.find((l) => inCourse(l, firstUrl) && !moduleKey(l) && INDEX_PATH.test(new URL(l).pathname))
      || (kind === "jornada" ? `${at.origin}/${kind}/${course}/conteudos` : "");
    if (index) {
      try {
        await visit(page, index);
        const deadline = now() + 8;
        let modules = [];
        while (!modules.length && now() < deadline) {
          await sleep(1000);
          modules = (await indexModules(page, opts)).filter(inTemplate);
        }
        if (modules.includes(start.key)) { found.unshift(modules); whole = true; }
      } catch (error) { log(`A página do curso não abriu: ${String(error.message || error).split("\n")[0]}`); }
    }
  }
  // O menu mostra o módulo aberto sem link: a posição dele aparece no menu de outro módulo.
  if (start && !whole && found[0].length && !found.some((keys) => keys.includes(start.key))) {
    await visit(page, found[0][0]);
    await waitForList(page, { ...opts, login: false }, 30);
    await collect();
  }
  if (!whole && previous) {
    await visit(page, firstUrl);
    await waitForList(page, { ...opts, login: false }, 30);
    for (let hop = 0; hop < 50; hop++) {
      const listing = await follow("prev");
      if (!listing || !(listing.aulas || []).length || !sameCourse(firstUrl, page.url())) break;
      chain = [page.url(), ...chain];
      await collect();
    }
  }

  // 3) Leitura: cada módulo na ordem (ou a corrente, sem molde).
  if (start) found.push([...new Set(chain.map(inTemplate).filter(Boolean))]);
  const urls = start ? orderModules(start.key, found) : chain;
  return readPages(page, opts, urls.map((url, i) => (i === 0 && start && url === start.key ? firstUrl : url)));
}

/** Abre a aula e volta quando a página mudou, ou antes, se arrived() já viu a playlist dela. */
async function openLesson(page, opts, lesson, index, arrived = () => false) {
  const beforeUrl = page.url();
  const beforeH1 = await heading(page);
  if (lesson.link) { await page.goto(lesson.link, { waitUntil: "domcontentloaded" }); return; }
  if (lesson.secao && (await evaluateList(page, opts, "expand", { label: lesson.secao })) === "aberta") await sleep(800);
  if (!(await evaluateList(page, opts, "click", { title: lesson.titulo, index })))
    throw new Error("não encontrei a linha do vídeo na lista para clicar");
  const deadline = now() + 10;
  while (now() < deadline) {
    await sleep(100);
    if (arrived()) return;
    const h1 = await heading(page);
    if (page.url() !== beforeUrl || (h1 && h1 !== beforeH1)) return;
  }
}

/** O player da página pediu uma chave de DRM ao navegador. */
async function usesDrm(page) {
  for (const frame of page.frames()) {
    try { if (await frame.evaluate(() => [...document.querySelectorAll("video")].some((v) => !!v.mediaKeys))) return true; } catch { /* frame saiu */ }
  }
  return false;
}

/** Segundos do cabeçalho Retry-After, que vem em segundos ou como data; 0 sem ele. */
function retryAfter(value, at = Date.now()) {
  if (!value) return 0;
  const seconds = /^\s*\d+\s*$/.test(value) ? +value : (Date.parse(value) - at) / 1000;
  return seconds > 0 ? Math.ceil(seconds) : 0;
}

/**
 * Roda dentro do frame: a mensagem com que a página diz que o vídeo não carregou, ou "". Títulos, links e listas ficam de fora,
 * porque uma aula pode se chamar "Erro ao carregar o vídeo", e perguntas também: "Problema ao carregar o vídeo?" é um texto de ajuda.
 */
function errorMessage() {
  if ([...document.querySelectorAll("video")].some((v) => v.readyState >= 1)) return "";
  const what = "(v[ií]deos?|aula|player|m[ií]dia|conte[uú]do|reprodu[cç][aã]o)", media = "(videos?|media|player|lesson|content|playback)";
  const known = [
    new RegExp(`(n[aã]o (foi poss[ií]vel|conseguimos|deu para)|(falha|erro|problema) (ao|em|na tentativa de)) (carregar|reproduzir|abrir|exibir|obter|buscar)[^.!]{0,25}\\b${what}`, "i"),
    new RegExp(`\\b${what} n[aã]o (carregou|abriu|p[oôu]de ser (carregad|reproduzid|exibid)|foi carregad)`, "i"),
    /(erro|falha) (no|de|do|na) (v[ií]deo|player|reprodu[cç][aã]o)/i,
    new RegExp(`(could ?n[o'’]t|can ?not|can['’]t|unable to|failed to|error|problem) ?(be )?(load|play|fetch|open)(ed|ing)?[^.!?]{0,25}\\b${media}`, "i"),
    new RegExp(`\\b${media}[^.!?]{0,15}(could ?n[o'’]t|can ?not|can['’]t|failed to) (be )?(load|play)`, "i"),
    /(muitas|excesso de|limite de) (requisi[cç][oõ]es|tentativas|solicita[cç][oõ]es|acessos)|too many requests|rate limit/i,
    /sess[aã]o (expirou|expirada|encerrada)|session (has )?expired/i,
  ];
  const walker = document.createTreeWalker(document.body || document.documentElement, NodeFilter.SHOW_TEXT);
  while (walker.nextNode()) {
    const text = walker.currentNode.data.replace(/\s+/g, " ").trim(), el = walker.currentNode.parentElement;
    if (text.length < 8 || text.length > 200 || text.includes("?") || !el || !known.some((k) => k.test(text))) continue;
    if (el.closest("script,style,noscript,template,a,button,li,nav,aside,header,footer,h1,h2,h3")) continue;
    if (el.checkVisibility ? el.checkVisibility({ checkVisibilityCSS: true, checkOpacity: true }) : el.getClientRects().length) return text;
  }
  return "";
}

/** Mensagem de erro do player ou da página, em qualquer frame. */
async function pageError(page) {
  for (const frame of page.frames()) {
    try { const text = await frame.evaluate(errorMessage); if (text) return text; } catch { /* frame saiu */ }
  }
  return "";
}

/** A página está pedindo a senha: a sessão acabou no meio. */
async function asksPassword(page) {
  try {
    return await page.evaluate(() => [...document.querySelectorAll("input[type=password]")].some((i) => i.getClientRects().length > 0));
  } catch { return false; }
}

/**
 * Por que o site deixou de entregar o vídeo desta aula, ou null se nada indica um problema dele. certo: a própria página mostra isso;
 * sem certo, é só um pedido recusado, comum também em páginas que funcionam. forte: não adianta tentar a próxima aula.
 */
async function siteTrouble(page, capture, opts) {
  // Recusa que também apareceu em aulas que abriram não explica nada.
  const refused = capture.refused && (capture.refused.documento || !opts.ruido?.has(capture.refused.codigo)) ? capture.refused : null, codigo = refused?.codigo || 0, espera = refused?.espera || 0;
  if (await asksPassword(page)) return { motivo: "login", codigo, mensagem: "", espera: 0, certo: true, forte: true };
  const mensagem = await pageError(page);
  if (codigo === 429 || (codigo === 503 && espera)) return { motivo: "limite", codigo, mensagem, espera, certo: true, forte: true };
  if (codigo === 401 || /sess[aã]o|session/i.test(mensagem)) return { motivo: "login", codigo, mensagem, espera: 0, certo: !!mensagem || !!refused?.documento, forte: false };
  if (codigo) return { motivo: "recusa", codigo, mensagem, espera, certo: !!mensagem || refused.documento, forte: false };
  return mensagem ? { motivo: "pagina", codigo: 0, mensagem, espera: 0, certo: true, forte: false } : null;
}

const troubleText = ({ motivo, codigo, mensagem }) => (motivo === "login" ? "o site pediu login de novo" : motivo === "limite" ? "o site limitou os acessos seguidos"
  : motivo === "rede" ? "a página não respondeu" : motivo === "recusa" ? "o site recusou o vídeo" : "a página não carregou o vídeo") + (codigo ? ` (código ${codigo})` : "") + (mensagem ? `: "${mensagem}"` : "");

/** patience: segundos que a página pode ficar mostrando um erro antes de a espera pelo vídeo acabar. */
async function waitForMedia(page, capture, opts, taken, patience = 3) {
  const deadline = now() + opts.tempo;
  const start = now();
  let played = false, nudged = false, firstSeen = null, lockCheck = 4, texts = 0, errorCheck = 1, errorSince = null;
  while (now() < deadline) {
    await sleep(100);
    const found = capture.fresh(taken);
    // A página já disse que não vai mostrar o vídeo: esperar o tempo todo só atrasa a nova tentativa.
    if (!found.length && now() - start > errorCheck) {
      errorCheck += 0.5;
      const failing = capture.refused?.codigo === 429 || capture.refused?.documento || (await pageError(page));
      errorSince = failing ? errorSince ?? now() : null;
      if (failing && now() - errorSince >= patience) return false;
    }
    const fresh = found.filter(isPlaylist);
    if (fresh.length && firstSeen === null) firstSeen = now();
    if (!fresh.length && found.some((c) => now() - c.seen > (opts.diretos >= 3 ? SHORT_GRACE : PLAYLIST_GRACE)) && (await choose(page, found))) return true;
    if (firstSeen !== null) {
      // Espera um pouco depois da 1ª playlist para a mestre (se vier depois) entrar também.
      // Sem resposta ainda, a playlist não tem qualidades nem aviso de proteção para ler: espera mais, até 6 s.
      const waited = now() - firstSeen;
      if (waited > 6 || (waited > 2 && fresh.every((c) => c.response))) return true;
      for (const c of fresh) if (isMasterPlaylist(await readBody(c))) return true;
    }
    // Aula bloqueada, sem player nenhum: não adianta esperar o tempo todo.
    if (firstSeen === null && now() - start > lockCheck) {
      lockCheck += 4;
      try {
        const listing = await evaluateList(page, opts);
        if (listing.locked && !(await hasPlayer(page, listing))) return false;
        if (!found.length && (await usesDrm(page))) return false;
        // Texto só na segunda conferência seguida: o player pode demorar a aparecer.
        const kind = found.length ? "" : await withoutVideo(page, opts);
        texts = kind ? texts + 1 : 0;
        if (kind === "documento" || texts >= 2) return false;
      } catch { /* página trocando */ }
    }
    // Player que só pede o vídeo depois do play (sem reprodução automática): não espera a metade do tempo.
    if (firstSeen === null && !nudged && now() - start > 3) { nudged = true; if (!(await choose(page, found))) await tryPlay(page, true); }
    if (!played && now() > deadline - opts.tempo / 2) { played = true; if (!(await choose(page, found))) await tryPlay(page); }
  }
  return !!(await choose(page, capture.fresh(taken)));
}

/** "documento" ou "texto" quando a aula aberta não tem player nenhum; "" se tem ou se não dá para saber. */
async function withoutVideo(page, opts) {
  try { return (await hasPlayer(page, {})) ? "" : await evaluateList(page, opts, "document"); } catch { return ""; }
}

async function isLocked(page, opts) {
  try { return !!(await evaluateList(page, opts)).locked; } catch { return false; }
}

/**
 * Abre a página de um módulo e espera o player da aula que ela mostra sozinha pedir o vídeo. Sem isso, um pedido
 * atrasado dessa aula poderia ser confundido com o da próxima que a captura abrir.
 */
async function openPage(tab, opts, url) {
  const { page, capture } = tab;
  capture.reset();
  await visit(page, url);
  if (opts.expandirModulos && (await expandModules(page))) await sleep(1500);
  const listing = await waitForList(page, { ...opts, login: false }, 30);
  if (!(listing.aulas || []).length) throw new Error("a lista de vídeos não apareceu");
  const limit = now() + 5;
  while (now() < limit && !capture.candidates.length && (await hasPlayer(page, listing))) await sleep(100);
  tab.titles = listing.aulas.map((a) => normalizeTitle(a.titulo));
  tab.fresh = true;
}

/** Endereço, tipo e cabeçalhos que o Studio precisa para baixar esta mídia. */
async function mediaFields(page, chosen) {
  if (chosen.embed) {
    // A hospedagem confere só a página onde o player está; os cookies do curso não são dela.
    const referer = /^https?:/.test(chosen.parent) ? chosen.parent : page.url();
    // O YouTube o Studio reconhece pelo próprio endereço.
    return { url: chosen.url, ...(chosen.kind === "pagina" && { tipo: "pagina", cabecalhos: pickHeaders({ referer }) }) };
  }
  let headers = {};
  try { headers = await chosen.request.allHeaders(); } catch { headers = chosen.request.headers(); }
  const cookies = cookieHeader(await page.context().cookies([chosen.url]));
  return { url: chosen.url, tipo: chosen.kind, cabecalhos: pickHeaders(headers, cookies) };
}

/** tab.taken: playlists que esta aba já viu em outras aulas. */
async function captureLesson(tab, opts, lesson, index) {
  const { page, capture, taken } = tab;
  const onScreen = !lesson.link && normalizeTitle(await heading(page)) === normalizeTitle(lesson.titulo);
  const unique = (tab.titles || []).filter((t) => t === normalizeTitle(lesson.titulo)).length === 1;
  const before = page.url();
  let attempt = 0, shown = [], avoid = taken;
  if (onScreen && unique && tab.fresh && capture.candidates.length) tab.fresh = false; // a página já abriu nesta aula
  else if (onScreen && unique && !tab.fresh) attempt = 1; // já aberta há mais tempo: clicar nela não muda nada, só a recarga
  else {
    if (tab.fresh) shown = capture.candidates.map((c) => c.url);
    tab.fresh = false;
    capture.reset(shown);
    if (!lesson.link) capture.markFrames();
    await openLesson(page, opts, lesson, index, () => capture.fresh(taken).length > 0);
  }
  for (const first = attempt; attempt < 2; attempt++) {
    if (attempt) {
      const trouble = attempt > first ? await siteTrouble(page, capture, opts) : null;
      if (trouble?.forte) break; // recarregar seria insistir com quem acabou de recusar
      if ((await isLocked(page, opts)) || (await usesDrm(page)) || (await withoutVideo(page, opts)) === "documento") break;
      // A aula já estava aberta (ou o player não recarregou): recarrega a página uma vez.
      // Sem endereço próprio por aula, a recarga volta à aula que a página mostra sozinha: a playlist dela não serve.
      if (!lesson.link && !onScreen && page.url() === before) {
        if (opts.automatico) break; // ela mostraria a primeira aula de novo; quem tenta outra vez é a conferência (settle)
        avoid = [...taken, ...shown];
      }
      if (trouble?.certo) await sleep(2000);
      capture.reset();
      await page.reload({ waitUntil: "domcontentloaded" });
    }
    if (await waitForMedia(page, capture, opts, avoid, attempt ? 6 : 3)) break;
  }
  capture.stop();
  const result = { ...lesson };
  const h1 = await heading(page);
  if (opts.tituloDaPagina && h1) result.titulo = h1.slice(0, 250);
  const fresh = capture.fresh(avoid);
  const chosen = await choose(page, fresh);
  if (!chosen) {
    result.erro = (await isLocked(page, opts)) ? LOCKED : (await usesDrm(page)) ? PROTECTED : NOT_FOUND;
    if (result.erro !== NOT_FOUND || fresh.length) return result;
    // Uma página de erro também é "só texto": sem esta conferência, a aula seria ignorada como se não tivesse vídeo.
    const trouble = await siteTrouble(page, capture, opts);
    if (!trouble?.certo && (await withoutVideo(page, opts))) result.erro = NO_VIDEO;
    else if (trouble) { result.erro = troubleText(trouble); result.problema = trouble; }
    return result;
  }
  // Todas as mídias desta aula (mestre, qualidades, player) ficam reservadas para não irem para a próxima.
  taken.push(...fresh.map((c) => c.url), chosen.url);
  if (isPlaylist(chosen) && hasDrm(await readBody(chosen))) { result.erro = PROTECTED; return result; }
  if (capture.refused && capture.refused.codigo !== 429) (opts.ruido ||= new Set()).add(capture.refused.codigo);
  opts.diretos = chosen.kind === "video" ? (opts.diretos || 0) + 1 : 0;
  Object.assign(result, await mediaFields(page, chosen));
  if (opts.automatico && isPlaylist(chosen)) result.info = playlistInfo(await readBody(chosen), chosen.url);
  if (chosen.embed) return result;
  if (isPlaylist(chosen) && ((await usesDrm(page)) || /SAMPLE-AES/i.test((await readBody(chosen)) || ""))) result.aviso = "o player usa DRM; o download pode não funcionar";
  const expiry = tokenExpiry(chosen.url);
  if (expiry) result.expira = expiry.toISOString();
  return result;
}

/** Aulas diferentes que ficaram com a mesma playlist: em alguma delas o link é da aula errada. */
function repeatedMedia(results) {
  return results.flatMap((r, i) => (r && r.url && results.some((o, j) => j !== i && o && o.url && sameMediaPath(o.url, r.url)) ? [i] : []));
}

/**
 * Captura as aulas em várias abas ao mesmo tempo, cada uma pegando a próxima da fila. No fim, a aba principal refaz
 * sozinha as que falharam ou ficaram com o mesmo vídeo de outra. Na detecção, que você acompanha pela lista, essa conferência
 * é feita na hora, aula por aula: quando a última termina, nada recomeça. opts.parado encerra a fila.
 * Também na detecção, quando o site para de entregar os vídeos, a fila descansa (rest) e continua da mesma aula, com uma aba só.
 * O Studio não contorna a recusa: se ela continua depois das esperas, a fila para, com o motivo em opts.interrompido.
 * Devolve os resultados na ordem de lessons.
 */
async function captureAll(main, newTab, opts, pages, lessons, onResult = () => {}) {
  const results = new Array(lessons.length);
  const queue = lessons.map((_, i) => i);
  const before = opts.feitas || 0, total = before + lessons.length; // ao continuar, a contagem segue de onde parou
  let done = before, strikes = 0, single = !!opts.devagar, doubts = 0;
  let stall = null, suspects = [], patience = 2, rests = 0, calm = 0;

  const captureOne = async (tab, i) => {
    const lesson = lessons[i], started = now();
    let result;
    try {
      // Aula com endereço próprio abre direto, sem passar pela página do módulo.
      if (!lesson.link && lesson.pagina !== tab.current) {
        tab.current = -1;
        await openPage(tab, opts, pages[lesson.pagina].url);
        tab.current = lesson.pagina;
      }
      result = await captureLesson(tab, opts, lesson, lesson.linha);
      if (lesson.link) tab.current = -1;
    } catch (error) {
      result = { ...lesson, erro: failureReason(error).slice(0, 200) };
      if (opts.automatico && !tab.page.isClosed()) {
        const trouble = await siteTrouble(tab.page, tab.capture, opts).catch(() => null);
        if (trouble?.certo) { result.problema = trouble; result.erro = troubleText(trouble); }
        else if (/net::ERR_|NS_ERROR|Timeout/.test(String(error?.message))) result.problema = { motivo: "rede", codigo: 0, mensagem: "", espera: 0, certo: true, forte: false };
      }
    }
    result.segundos = now() - started;
    return result;
  };
  const report = (i, result, n) => {
    onResult(result);
    const status = result.url ? `OK ${(result.tipo || "youtube").toUpperCase()}` : result.erro === NO_VIDEO ? NO_VIDEO : `FALHOU: ${result.erro}`;
    log(`[${n}/${total}] ${String(result.ordem).padStart(3, "0")} ${lessons[i].titulo.slice(0, 70)} -> ${status}${result.aviso ? ` (${result.aviso})` : ""} (${result.segundos.toFixed(1)} s)`);
    emit({ tipo: "aula", atual: n, total, ordem: result.ordem, titulo: lessons[i].titulo, ok: !!result.url, erro: result.erro || "", aviso: result.aviso || "" });
  };

  /** Tenta de novo uma aula, sem aceitar o vídeo que já é de outra. */
  const again = async (tab, i) => {
    const mine = tab.taken;
    tab.taken = results.filter((r, j) => j !== i && r?.url).map((r) => r.url);
    tab.current = -1;
    try { return await captureOne(tab, i); } finally { tab.taken = [...mine, ...tab.taken]; }
  };
  /**
   * Confere na hora a aula sem link ou com o vídeo de outra, sem nunca reabrir as anteriores: para quem acompanha o navegador, voltar a elas
   * é recomeçar. Três seguidas sem novidade: o site é assim mesmo, não insiste.
   */
  const settle = async (tab, i) => {
    const first = results[i], twin = first.url ? results.findIndex((r, j) => j !== i && r?.url && sameMediaPath(r.url, first.url)) : -1;
    if (doubts >= 3 || (first.problema && (lessons[i].link || first.problema.forte)) || (first.url ? twin < 0 : FINAL.has(first.erro))) return;
    const second = await again(tab, i);
    if (second.url) { results[i] = second; doubts = 0; return; }
    if (twin >= 0) first.aviso ||= `mesmo vídeo de "${lessons[twin].titulo.slice(0, 70)}"`;
    if (second.problema) results[i] = second;
    doubts++;
  };

  const settled = (i) => report(i, results[i], ++done);
  /** As aulas que falharam por problema do site saem como falhas: outra abriu depois, então o problema era delas. */
  const giveUp = () => { for (const i of suspects.splice(0)) settled(i); };
  /** Espera e deixa a mesma aula tentar de novo; false quando o site continuou recusando ou a espera não resolve. */
  const rest = async (main) => {
    const { motivo, codigo, mensagem, espera } = stall, held = suspects.length;
    const requeue = () => {
      for (const i of suspects) results[i] = undefined;
      queue.unshift(...suspects.splice(0).sort((a, b) => a - b));
    };
    requeue();
    main.current = -1; main.fresh = false;
    single = opts.devagar = true;
    const seconds = Math.max(espera, opts.esperas[rests] ?? 0), about = { motivo, codigo, mensagem, faltam: queue.length };
    if (motivo === "login" || rests >= opts.esperas.length || espera > LONGEST_WAIT) { opts.interrompido = about; return false; }
    rests++; calm = 0;
    patience = held + 1; // além das que já falharam, uma aula nova: se ela abrir, o problema não é do site
    opts.tentarAgora = false;
    log(`${troubleText(stall)}. Nova tentativa em ${Math.ceil(seconds / 60)} min.`);
    emit({ tipo: "pausa", ...about, segundos: seconds });
    for (const until = now() + seconds; now() < until && !opts.tentarAgora && !opts.parado && !main.page.isClosed();) await sleep(200);
    requeue(); // as que outra aba ainda estava lendo quando a pausa começou
    stall = null;
    if (!opts.parado && !main.page.isClosed()) emit({ tipo: "retomada", faltam: queue.length });
    return true;
  };
  /** Guarda a falha causada pelo site e diz se é hora de esperar. Uma só pode ser da própria aula, a não ser que a página já explique. */
  const hold = (i, trouble) => {
    suspects.push(i); calm = 0;
    if (trouble.forte || suspects.length >= patience) stall = stall?.forte ? stall : trouble;
  };

  const work = async (tab) => {
    while ((queue.length || stall) && !opts.parado && !opts.interrompido && !main.page.isClosed() && (tab === main || (!single && !stall))) {
      if (stall) { if (await rest(main)) continue; return; }
      const i = queue.shift();
      let result = await captureOne(tab, i);
      if (opts.parado) return;
      // Aba extra que não conseguiu abrir a lista ou foi fechada: outra aba faz esta aula.
      if (tab !== main && !result.url && (tab.page.isClosed() || (!lessons[i].link && tab.current < 0))) { queue.unshift(i); return; }
      results[i] = result;
      if (opts.automatico) { await settle(tab, i); if (opts.parado) return; result = results[i]; }
      if (opts.automatico && result.problema) { hold(i, result.problema); await sleep(opts.pausa * 1000); continue; }
      if (result.url && !stall) { giveUp(); patience = 2; if (++calm >= 10) rests = 0; }
      strikes = result.url || FINAL.has(result.erro) ? 0 : strikes + 1;
      if (strikes >= STRIKES && !single && opts.abas > 1) { single = true; log("Várias aulas seguidas sem link: continuando com uma aba só."); }
      settled(i);
      if (opts.automatico && strikes === STRIKES) emit({ tipo: "semvideo", seguidos: STRIKES });
      await sleep(Math.max(opts.pausa, opts.devagar ? opts.pausaLenta : 0) * 1000);
    }
  };
  const extra = async () => {
    let page;
    try {
      page = await newTab();
      await work({ page, capture: new NetworkCapture(page), taken: [], fresh: false, current: -1, titles: [] });
    } catch (error) {
      log(`Uma aba extra não abriu: ${String(error.message || error).split("\n")[0]}`);
    } finally {
      if (page) await page.close().catch(() => {});
    }
  };
  const extras = Math.min(opts.abas, lessons.length) - 1;
  if (extras > 0) log(`Capturando em ${extras + 1} abas ao mesmo tempo.`);
  await Promise.all([work(main), ...Array.from({ length: Math.max(0, extras) }, extra)]);
  // Uma aba extra pode ter devolvido a aula dela depois que a principal já tinha terminado.
  await work(main);
  if (!opts.parado && !opts.interrompido) giveUp();
  if (opts.interrompido || (opts.automatico && opts.parado)) return results;

  if (main.page.isClosed()) {
    log("A aba da captura foi fechada; as aulas restantes ficaram sem link.");
    return lessons.map((lesson, i) => results[i] || { ...lesson, erro: "a aba da captura foi fechada" });
  }
  if (extras > 0 && !opts.automatico) {
    const repeated = repeatedMedia(results);
    const pending = results.flatMap((r, i) => (repeated.includes(i) || (!r.url && !FINAL.has(r.erro)) ? [i] : []));
    if (pending.length) log(`Conferindo ${pending.length} aula(s) de novo, uma por vez.`);
    let failures = 0;
    main.current = -1;
    for (const [n, i] of pending.entries()) {
      // Três seguidas sem link de novo: não são falhas passageiras (aulas em texto, por exemplo).
      if (failures >= 3 && !repeated.includes(i)) continue;
      if (main.page.isClosed()) break;
      main.taken = results.filter((r, j) => r.url && !pending.slice(n).includes(j)).map((r) => r.url);
      const result = await captureOne(main, i);
      failures = result.url ? 0 : failures + 1;
      // Só troca um link por uma falha se outra aula já ficou com esse vídeo.
      const unique = results[i].url && !results.some((r, j) => j !== i && r.url && sameMediaPath(r.url, results[i].url));
      if (!result.url && unique) continue;
      results[i] = result;
      report(i, result, lessons.length);
    }
  }
  return results;
}

/** Tempo sem lista, sem login em andamento e sem trocar de página até desistir de ler os nomes. */
const QUIET_SECONDS = 60;
function samePath(a, b) {
  const of = (u) => { try { const x = new URL(u); return x.host + x.pathname.replace(/\/$/, ""); } catch { return u; } };
  return of(a) === of(b);
}

/** Nome da trilha: o do cartão, com o da seção quando a página tem várias e ela não o repete. */
function trackName(card, section, several) {
  const a = normalizeTitle(card), b = normalizeTitle(section);
  if (!several || !b) return card || section;
  return !a || b.includes(a) ? section : a.includes(b) ? card : `${card} - ${section}`;
}

/** Aviso quando a página diz ter mais (ou menos) aulas do que as que mostrou. */
function shortfall(tracks) {
  const shown = tracks.reduce((n, t) => n + t.aulas.length, 0);
  const announced = tracks.reduce((n, t) => n + (t.anunciadas || t.aulas.length), 0);
  return shown === announced ? "" : `a página anuncia ${announced} vídeos, mas mostra ${shown}`;
}

/** Cartões cujo nome tem todas as palavras do filtro. */
function filterCards(cards, filter) {
  const words = normalizeTitle(filter).split(" ").filter(Boolean);
  return cards.filter((c) => { const name = ` ${normalizeTitle(c.nome)} `; return words.every((w) => name.includes(/^\d+$/.test(w) ? ` ${w} ` : w)); });
}

/** Módulos recolhíveis de uma página de curso de qualquer plataforma, abrindo um por um os que só mostram as aulas ao abrir. */
async function readOutline(page, opts) {
  let sections = await evaluateList(page, opts, "outline");
  if (!sections.some((s) => s.curso)) return []; // só perguntas frequentes, filtros ou menus: nada a abrir
  let empty = 0;
  for (const s of sections.filter((s) => s.curso && !s.aulas.length)) {
    if (empty >= 4) break;
    if (!s.aberta && !(await evaluateList(page, opts, "open", { id: s.id }))) continue;
    const limit = now() + (s.details ? 0.8 : 2.5); // <details> já costuma ter o conteúdo na página
    for (let same = -1; now() < limit;) {
      await sleep(250);
      const opened = await evaluateList(page, opts, "opened", { id: s.id });
      if (!opened) break;
      // Espera a lista parar de crescer: algumas chegam aos poucos do servidor.
      if (opened.aulas.length && opened.aulas.length === same) { s.aulas = opened.aulas; s.itens = opened.itens; break; }
      same = opened.aulas.length;
    }
    empty = s.aulas.length ? 0 : empty + 1;
  }
  sections = sections.filter((s) => s.curso);
  // Com tempo ou número de aulas em alguns módulos, o que tem outra aparência e nenhum dos dois é outra coisa da página.
  const strong = new Set(sections.filter((s) => s.anunciadas || s.aulas.some((a) => a.duracao)).map((s) => s.visual));
  if (strong.size) sections = sections.filter((s) => strong.has(s.visual));
  return sections;
}

/** Rola até o fim enquanto a lista de aulas continuar crescendo e devolve a maior. */
async function loadWholeList(page, opts) {
  let whole = [];
  for (let i = 0, idle = 0; i < 60 && idle < 3; i++) {
    const { aulas } = await evaluateList(page, opts, "flat");
    idle = aulas.length > whole.length ? 0 : idle + 1;
    if (!idle) whole = aulas;
    await evaluateList(page, opts, "scroll");
    await sleep(500);
  }
  return whole;
}

/** Aulas de uma lista comum agrupadas pelo módulo. Dois módulos com o mesmo nome continuam separados: a ordem da página não muda. */
function groupByModule(aulas) {
  const groups = [];
  for (const a of aulas) {
    if (!groups.length || groups.at(-1).modulo !== a.modulo) groups.push({ modulo: a.modulo, aulas: [] });
    groups.at(-1).aulas.push(a);
  }
  return groups.map((g) => ({ nome: GENERIC_MODULE.test(g.modulo) ? "" : g.modulo, aulas: g.aulas }));
}

/** Trilhas da página aberta: cada seção da visão geral, aberta se estiver recolhida, ou a lista de aulas comum. */
async function readTracks(page, opts, name, timeoutSeconds, cardsFirst = false) {
  const deadline = now() + timeoutSeconds;
  let sections = [], course = name;
  while (now() < deadline) {
    try {
      for (let i = 0; i < 4 && (await evaluateList(page, opts, "reveal")); i++) await sleep(700); // "Mostrar mais 12 seções"
      sections = await evaluateList(page, opts, "tracks");
      for (const s of sections.filter((s) => !s.aulas.length)) {
        if ((await evaluateList(page, opts, "expand", { label: s.rotulo })) !== "aberta") continue;
        await sleep(600);
        // Uma sanfona fecha a seção anterior: guarda o que cada uma mostrou ao abrir.
        const opened = (await evaluateList(page, opts, "tracks")).find((o) => o.rotulo === s.rotulo);
        if (opened) s.aulas = opened.aulas;
      }
      const complete = sections.every((s) => s.aulas.length || !s.anunciadas);
      sections = sections.filter((s) => s.aulas.length);
      const plain = await evaluateList(page, opts, "flat");
      course = name || plain.nome;
      const strict = sections.reduce((n, s) => n + s.aulas.length, 0);
      if (complete && strict && strict === sections.reduce((n, s) => n + (s.anunciadas || s.aulas.length), 0)) break;
      const list = await evaluateList(page, opts);
      const outline = await readOutline(page, opts);
      const total = outline.reduce((n, s) => n + s.aulas.length, 0);
      course = course || list.heading || courseFromTitle(list.title);
      // O que leu mais aulas vale: a página pode ter uma parte recolhível e a lista de verdade sempre à vista.
      const flatLessons = list.source === "lista" && list.aulas.length >= plain.aulas.length ? list.aulas : plain.aulas;
      const links = flatLessons === plain.aulas && plain.links;
      if (strict && strict >= Math.max(total, links ? 0 : flatLessons.length)) break;
      sections = [];
      // A lista solta também soma leituras e testes, então a comparação conta todos os itens dos módulos.
      const items = outline.reduce((n, s) => n + (s.aulas.length ? Math.max(s.aulas.length, s.itens || 0) : 0), 0);
      const sure = outline.some((s) => s.anunciadas || s.aulas.some((a) => a.duracao));
      if (total && items * (sure ? 2 : 1) >= (links ? 1 : flatLessons.length)) { sections = outline; name = course; break; }
      // Cartões de cursos também mostram um tempo ("45min"): na página inicial, quem manda são os cartões.
      const exact = (plain.certa && flatLessons === plain.aulas) || flatLessons.some((a) => a.duracao && !a.duracao.endsWith(":00"))
        || (!links && flatLessons.length > 2 * (await evaluateList(page, opts, "cards")).length);
      if (flatLessons.length >= 2 && (exact || !cardsFirst)) {
        // Listas longas (playlists) carregam o resto ao rolar.
        const whole = links || flatLessons.length < 20 ? [] : await loadWholeList(page, opts);
        sections = groupByModule(whole.length > flatLessons.length ? whole : flatLessons);
        name = course;
        break;
      }
    } catch (error) { if (page.isClosed()) throw error; /* página trocando */ }
    await sleep(500);
  }
  return sections.filter((s) => s.aulas.length || s.anunciadas).map((s) => ({ nome: trackName(name, s.nome, sections.length > 1), aulas: s.aulas, anunciadas: s.anunciadas || 0, curso: course, secao: s.nome }));
}

/**
 * Catálogo (--catalogo): só os nomes. Junta os cartões da página, que carrega mais ao rolar, e lê na visão geral de cada um
 * o título e a duração das aulas, inclusive das bloqueadas. Não abre aula nem captura vídeo.
 */
async function runCatalog(opts, page, newTab, timeoutSeconds) {
  const deadline = now() + timeoutSeconds;
  let cards = [], tracks = [], gate = false, tries = 0, url = page.url(), quiet = now();
  while (now() < deadline && !tracks.length) {
    await sleep(700);
    try {
      if (page.url() !== url) { url = page.url(); quiet = now(); tries = 0; }
      const typing = await evaluateList(page, opts, "gate"), asked = samePath(url, opts.url);
      if (typing === "verificação" || (typing && !asked)) {
        if (!gate) { log(`A plataforma pediu ${typing}: resolva na janela do navegador. A leitura continua sozinha.`); emit({ tipo: "espera", nome: typing }); }
        gate = true; quiet = now();
        continue;
      }
      if (gate && asked) gate = false;
      if (gate) { // entrou e a plataforma abriu outra página
        gate = false;
        log(`Login concluído; voltando para ${opts.url}`);
        await visit(page, opts.url);
        continue;
      }
      tracks = await readTracks(page, opts, "", 0.1, tries < 3);
      if (tracks.length) break;
      cards = await evaluateList(page, opts, "cards");
      // A lista de aulas pode aparecer depois dos cartões de outros cursos.
      if (++tries >= 3 && cards.length) break;
      if (now() - quiet > QUIET_SECONDS) break; // página pronta, sem login em andamento e sem nada para ler
    } catch (error) { if (page.isClosed()) throw error; }
  }
  if (tracks.length) {
    // Página de um curso só: o módulo não precisa repetir o nome do curso.
    if (tracks.length > 1) for (const t of tracks) t.nome = t.secao || t.nome;
    const erro = shortfall(tracks), nome = opts.curso || tracks[0].curso || tracks[0].nome;
    emit({ tipo: "trilhas", total: 1 });
    if (erro) { log(`${nome}: ${erro}`); emit({ tipo: "trilha", atual: 1, total: 1, nome, aulas: tracks.reduce((n, t) => n + t.aulas.length, 0), erro }); }
  }
  else if (cards.length) {
    log("Procurando as trilhas do catálogo...");
    const all = new Map(cards.map((c) => [c.link, c]));
    for (let idle = 0; idle < 4 && all.size < 2000;) {
      const before = all.size;
      await evaluateList(page, opts, "scroll");
      const limit = now() + 2;
      while (now() < limit && all.size === before) {
        await sleep(200);
        for (const c of await evaluateList(page, opts, "cards")) if (!all.has(c.link)) all.set(c.link, c);
      }
      idle = all.size === before ? idle + 1 : 0;
    }
    const chosen = filterCards([...all.values()], opts.filtro || "");
    log(`${all.size} trilhas no catálogo${opts.filtro ? `, ${chosen.length} com "${opts.filtro}"` : ""}.`);
    emit({ tipo: "trilhas", total: chosen.length, catalogo: all.size });
    const results = new Array(chosen.length), queue = chosen.map((_, i) => i);
    let done = 0;
    const work = async (tab) => {
      while (queue.length) {
        const i = queue.shift(), card = chosen[i];
        let erro = "";
        try { await tab.goto(card.link, { waitUntil: "domcontentloaded" }); results[i] = await readTracks(tab, opts, card.nome, 10); }
        catch (error) { if (page.isClosed()) throw error; erro = String(error.message || error).split("\n")[0].slice(0, 200); }
        const aulas = (results[i] || []).reduce((n, t) => n + t.aulas.length, 0);
        if (!aulas && !erro) erro = "sem lista de vídeos";
        else if (aulas) erro = shortfall(results[i]);
        log(`[${++done}/${chosen.length}] ${card.nome}: ${aulas ? `${aulas} aulas${erro ? ` (${erro})` : ""}` : erro}`);
        emit({ tipo: "trilha", atual: done, total: chosen.length, nome: card.nome, aulas, erro });
      }
    };
    const extra = async () => {
      let tab;
      try { tab = await newTab(); } catch { return; } // sem aba extra, a principal lê tudo
      try { await work(tab); } finally { await tab.close().catch(() => {}); }
    };
    await Promise.all([work(page), ...Array.from({ length: Math.min(opts.abas, chosen.length) - 1 }, extra)]);
    tracks = results.flat().filter(Boolean);
  }
  const lessons = [], names = new Map();
  for (const track of tracks) {
    const n = (names.get(track.nome) || 0) + 1;
    names.set(track.nome, n);
    for (const a of track.aulas) lessons.push({ ordem: lessons.length + 1, titulo: a.titulo, duracao: a.duracao, modulo: n > 1 ? `${track.nome} (${n})` : track.nome });
  }
  if (!lessons.length) {
    log(cards.length ? "Nenhuma trilha com lista de aulas. Confira o filtro." : "Não encontrei trilhas nem aulas nesta página.");
    return 3;
  }
  const manifest = buildManifest(opts.curso || (tracks.length === 1 && tracks[0].nome) || (tracks[0].curso && tracks.every((t) => t.curso === tracks[0].curso) && tracks[0].curso) || "Catálogo", lessons, undefined, true);
  if (opts.saida) fs.writeFileSync(path.resolve(opts.saida), JSON.stringify(manifest, null, 2), "utf8");
  log(`${lessons.length} aulas em ${tracks.length} trilha(s).`);
  return 0;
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

/** Pastas de dados do dia a dia a conferir: a da instalação normal e, no Linux, a da instalação pelo Flatpak. */
function userDataDirs(browser, platform = process.platform, env = process.env, home = os.homedir()) {
  const dirs = [userDataDir(browser, platform, env, home)];
  if (platform === "linux" && !env.CHROME_USER_DATA_DIR) dirs.push(path.join(home, ".var", "app", FLATPAKS[browser].id, "config", FLATPAKS[browser].data));
  return dirs;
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
async function openBrowsers(preferred, dirsOf = (name) => userDataDirs(name)) {
  const found = [];
  for (const name of preferred === "msedge" ? ["msedge", "chrome"] : ["chrome", "msedge"]) for (const dir of dirsOf(name)) {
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

/** O quanto uma aba aberta serve para a captura: 3 = a própria aula, 2 = o mesmo curso, 1 = a mesma plataforma, 0 = não serve. */
function tabRank(tabUrl, url) {
  try {
    const a = new URL(tabUrl), b = new URL(url);
    if (!/^https?:$/.test(a.protocol) || a.origin !== b.origin) return 0;
    if (a.pathname === b.pathname) return 3;
    const x = a.pathname.split("/").filter(Boolean), y = b.pathname.split("/").filter(Boolean);
    return x.length >= 2 && y.length >= 2 && x[0] === y[0] && x[1] === y[1] ? 2 : 1;
  } catch { return 0; }
}

/** Marcas do que cada captura está usando (abas e perfis): capturas simultâneas não podem dividir a mesma aba nem o mesmo perfil. */
const CLAIMS = path.join(path.dirname(DEFAULT_PROFILE), "em-uso");
const claimed = new Set();
process.on("exit", () => { for (const name of claimed) release(name); });

/** Processo da captura que marcou o arquivo; 0 quando ela já terminou (ou foi encerrada sem apagar a marca). */
function claimOwner(file) {
  let pid = 0;
  try { pid = Number(fs.readFileSync(file, "utf8")); } catch { return 0; }
  if (!Number.isInteger(pid) || pid <= 0) return 0;
  try { process.kill(pid, 0); return pid; } catch (error) { return error.code === "EPERM" ? pid : 0; }
}

/** Marca um nome para esta captura. Devolve false quando outra captura em andamento já o usa. */
function claim(name, dir = CLAIMS) {
  const file = path.join(dir, name);
  fs.mkdirSync(dir, { recursive: true });
  for (let attempt = 0; attempt < 2; attempt++) {
    // O arquivo já nasce com o número do processo: quem o lê nunca o encontra vazio.
    const draft = `${file}.${process.pid}.tmp`;
    try {
      fs.writeFileSync(draft, String(process.pid));
      try { fs.linkSync(draft, file); }
      catch (error) {
        if (error.code === "EEXIST") throw error;
        fs.writeFileSync(file, String(process.pid), { flag: "wx" }); // disco sem suporte a links (exFAT, algumas redes)
      }
      if (dir === CLAIMS) claimed.add(name);
      return true;
    } catch (error) {
      if (error.code !== "EEXIST") throw error;
      const owner = claimOwner(file);
      if (owner) { if (owner === process.pid && dir === CLAIMS) claimed.add(name); return owner === process.pid; }
      try { fs.unlinkSync(file); } catch { /* outra captura já apagou a sobra */ }
    } finally { try { fs.unlinkSync(draft); } catch { /* não chegou a ser criado */ } }
  }
  return false;
}

function release(name, dir = CLAIMS) {
  claimed.delete(name);
  const file = path.join(dir, name);
  if (claimOwner(file) === process.pid) try { fs.unlinkSync(file); } catch { /* já apagada */ }
}

/** Se outra captura está usando alguma aba do navegador do dia a dia agora. */
function othersCapturing(dir = CLAIMS) {
  let names = [];
  try { names = fs.readdirSync(dir); } catch { return false; }
  return names.some((name) => /^aba-\w+$/.test(name) && ![0, process.pid].includes(claimOwner(path.join(dir, name))));
}

/** Marca da aba, igual para todas as capturas ligadas ao mesmo navegador; null se ela não responder (aba suspensa). */
async function tabClaim(page) {
  const read = async () => {
    const session = await page.context().newCDPSession(page);
    try { return "aba-" + (await session.send("Target.getTargetInfo")).targetInfo.targetId; }
    finally { await session.detach().catch(() => {}); }
  };
  return Promise.race([read().catch(() => null), sleep(2000).then(() => null)]);
}

/**
 * Perfil próprio desta captura: o de sempre ou, se outra captura estiver com ele aberto, o seguinte (perfil-janela2,
 * perfil-janela3...), porque o navegador não abre o mesmo perfil duas vezes. Cada um guarda o próprio login.
 */
function freeProfile(base, dir = CLAIMS) {
  for (let n = 1; n <= 9; n++) {
    const folder = n === 1 ? base : `${base}-janela${n}`;
    if (claim("perfil-" + path.basename(folder), dir)) return { folder, number: n };
  }
  throw new Error("Há capturas demais ao mesmo tempo. Aguarde uma delas terminar.");
}

/**
 * A sua aba do curso que já está aberta (na dúvida, a que está à mostra), já marcada para esta captura; null quando não há
 * nenhuma livre. Com outra captura em andamento, só serve uma aba deste mesmo curso: a da plataforma pode ser a dela.
 */
async function findTab(browser, url, least = 1) {
  const refused = new Set();
  for (;;) {
    const page = await pickTab(browser, url, least, refused);
    if (!page) return null;
    const name = await tabClaim(page);
    // Sem resposta não dá para saber se outra captura a usa: com outra em andamento, fica de fora.
    if (name ? claim(name) : least === 1) return page;
    refused.add(page);
  }
}

async function pickTab(browser, url, least, refused) {
  let tabs = browser.contexts().flatMap((c) => c.pages()).filter((page) => !refused.has(page))
    .map((page) => ({ page, rank: tabRank(page.url(), url) })).filter((t) => t.rank >= least);
  const best = Math.max(0, ...tabs.map((t) => t.rank));
  if (!best) return null;
  tabs = tabs.filter((t) => t.rank === best);
  if (tabs.length > 1) {
    for (const { page } of tabs) {
      // Uma aba suspensa pelo navegador pode não responder.
      const visible = await Promise.race([page.evaluate(() => document.visibilityState === "visible").catch(() => false), sleep(1000)]);
      if (visible) return page;
    }
  }
  return tabs[tabs.length - 1].page;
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
    chosen.parallel = othersCapturing();
    chosen.page = await findTab(chosen.browser, opts.url, chosen.parallel ? 2 : 1);
    emit({ tipo: "navegador", nome: chosen.label, aberto: true, abaExistente: !!chosen.page, ...(chosen.parallel && !chosen.page ? { janelaNova: true } : {}), motivo: "" });
    log(`Usando o ${chosen.label} que já estava aberto${chosen.tab ? ", onde a plataforma do curso já está aberta" : ""}. `
      + (chosen.page ? "A captura roda na sua aba do curso, que volta para a página em que estava no fim."
        : chosen.parallel ? "Outra captura está em andamento: esta roda numa janela nova do navegador, em paralelo." : "A captura roda numa aba nova."));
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

async function ensureFirefox(playwright) {
  if (fs.existsSync(playwright.firefox.executablePath())) return;
  log("Preparando o Firefox do Playwright (perfil separado); este download não altera o Firefox instalado.");
  let cli;
  for (const name of ["playwright-core", "playwright"]) {
    try { cli = path.join(path.dirname(require.resolve(name + "/package.json")), "cli.js"); break; } catch {}
  }
  if (!cli) throw new Error("Não foi possível localizar o instalador Firefox do Playwright.");
  const child = require("node:child_process").spawn(process.execPath, [cli, "install", "firefox"], { stdio: ["ignore", "inherit", "inherit"] });
  closeCapture = async () => { child.kill(); };
  try {
    await new Promise((resolve, reject) => {
      child.once("error", reject);
      child.once("exit", (code) => code === 0 ? resolve() : reject(new Error("Falha ao instalar o Firefox do Playwright (código " + code + ").")));
    });
  } finally { closeCapture = null; }
  if (!fs.existsSync(playwright.firefox.executablePath())) throw new Error("Firefox do Playwright não encontrado depois da instalação.");
}

/**
 * Janela própria no navegador do Flatpak. Ele roda isolado: só enxerga a pasta do perfil, liberada apenas para esta execução,
 * e a conexão é pela porta local que ele grava no perfil, porque o canal direto do Playwright não atravessa o isolamento.
 */
async function launchFlatpak(playwright, id, profile, args, headless, command = "flatpak") {
  const portFile = path.join(profile, "DevToolsActivePort");
  fs.rmSync(portFile, { force: true });
  // --die-with-parent: se a captura for encerrada à força, a janela fecha junto.
  const child = require("node:child_process").spawn(command, ["run", "--die-with-parent", `--filesystem=${profile}`, id, `--user-data-dir=${profile}`,
    "--remote-debugging-port=0", "--no-first-run", "--no-default-browser-check", "--password-store=basic", "--disable-background-timer-throttling",
    "--disable-backgrounding-occluded-windows", "--disable-renderer-backgrounding", ...(headless ? ["--headless"] : []), ...args, "about:blank"],
  { stdio: ["ignore", "ignore", "pipe"] });
  let ended = false, detail = "";
  child.stderr.on("data", (data) => { detail = (detail + data).slice(-2000); });
  const exited = new Promise((resolve) => { for (const event of ["exit", "error"]) child.once(event, (value) => { ended = true; if (event === "error") detail += value.message; resolve(); }); });
  const stop = async () => { if (!ended) child.kill(); await Promise.race([exited, sleep(2000)]); };
  closeCapture = stop;
  try {
    let port = 0;
    for (const end = now() + 30; !port && !ended && now() < end; await sleep(100)) {
      try { port = activePort(fs.readFileSync(portFile, "utf8")); } catch { /* ainda abrindo */ }
    }
    if (!port) throw new Error(`Failed to launch ${id} (Flatpak)\n${detail}`);
    const browser = await playwright.chromium.connectOverCDP(`http://127.0.0.1:${port}`, { noDefaults: true });
    return { context: browser.contexts()[0], close: async () => {
      // Pede para o navegador fechar sozinho, para o login ficar gravado no perfil.
      const session = await browser.newBrowserCDPSession().catch(() => null);
      await session?.send("Browser.close").catch(() => {});
      await Promise.race([exited, sleep(3000)]);
      await stop();
    } };
  } catch (error) { await stop(); throw error; }
  finally { closeCapture = null; }
}

/** Aba nova no navegador do dia a dia: em segundo plano, sem tirar da frente a que você está usando, ou numa janela nova. */
async function openTarget(browser, context, place) {
  const session = await browser.newBrowserCDPSession();
  try {
    const marker = `about:blank#studio-${Date.now()}-${Math.random().toString(36).slice(2)}`;
    const opened = context.waitForEvent("page", { predicate: (p) => p.url() === marker, timeout: 10_000 });
    opened.catch(() => {});
    await session.send("Target.createTarget", { url: marker, ...place });
    return await opened;
  } finally { await session.detach().catch(() => {}); }
}

async function launch(playwright, opts) {
  const passThrough = (route) => route.continue();
  const block = (route) => route.abort();
  const extras = new Set();
  let shared = null;
  if (opts.cdp) {
    const browser = await playwright.chromium.connectOverCDP(opts.cdp, { noDefaults: true });
    shared = { browser, context: browser.contexts()[0] || (await browser.newContext()) };
  } else if (opts.navegadorAberto && supportsOpenBrowser(opts.navegador)) {
    shared = await connectOpenBrowser(playwright, opts);
  }
  if (shared) {
    // É o seu navegador do dia a dia: escuta e intercepta só a aba da captura. A sua aba volta para onde estava; a nova fecha.
    const { browser, page: yours } = shared;
    const page = yours || (shared.parallel ? await openTarget(browser, shared.context, { newWindow: true }) : await shared.context.newPage());
    const context = page.context();
    const before = page.url();
    const prepare = async (tab) => {
      const name = tab === yours ? null : await tabClaim(tab); // a sua aba já foi marcada ao ser escolhida
      if (name) claim(name);
      await tab.route(MEDIA_URL, passThrough);
      if (opts.detectar) return null; // é você quem assiste: vídeo e som continuam normais
      await tab.route(SEGMENT_URL, block);
      return tab.addInitScript(silenceMedia);
    };
    const silence = await prepare(page);
    if (yours) await page.bringToFront(); // numa aba escondida o navegador adia o vídeo
    const newTab = async () => {
      const tab = await openTarget(browser, context, { background: true });
      extras.add(tab);
      await prepare(tab);
      return tab;
    };
    return { page, source: page, extras, newTab, close: async () => {
      const closing = Promise.all([...extras].map((tab) => tab.close().catch(() => {})));
      try {
        if (yours && opts.detectar) {
          if (!page.isClosed()) await page.unroute(MEDIA_URL, passThrough); // a aba fica onde você parou
        } else if (yours && !page.isClosed()) {
          // Ao parar no meio, a captura ainda pode estar trocando de aula: daqui em diante só vale a volta.
          const goto = page.goto.bind(page);
          page.goto = page.reload = page.evaluate = async () => { throw new Error("captura encerrada"); };
          await silence.dispose();
          await page.unroute(MEDIA_URL, passThrough);
          await page.unroute(SEGMENT_URL, block);
          await goto(before, { waitUntil: "commit", timeout: 3500 }); // o Studio espera 5 s antes de encerrar o processo
        } else if (!page.isClosed()) await page.close();
      } catch { /* navegador já fechou, ou a página demorou */ }
      await closing;
      await browser.close(); // numa conexão CDP só desconecta; o navegador continua aberto
    } };
  }
  if (opts.perfilPadrao) {
    const { folder, number } = freeProfile(opts.perfil);
    opts.perfil = folder;
    if (number > 1) log(`Outra captura está usando o perfil de sempre: esta abre uma janela com um perfil separado (${number}). Se a plataforma pedir login,`
      + " entre uma vez nesta janela; ele fica salvo para as próximas capturas em paralelo.");
  }
  fs.mkdirSync(opts.perfil, { recursive: true });
  const options = { headless: opts.headless, viewport: null };
  let browserType = playwright.chromium, flatpak;
  if (opts.navegador === "firefox") {
    await ensureFirefox(playwright);
    browserType = playwright.firefox;
    options.firefoxUserPrefs = { "media.autoplay.default": 0, ...(opts.detectar ? {} : { "media.volume_scale": "0.0" }) };
  } else {
    options.args = ["--autoplay-policy=no-user-gesture-required", ...(opts.detectar ? [] : ["--mute-audio"])];
    if (supportsOpenBrowser(opts.navegador) && !opts.executavel) {
      options.channel = opts.navegador;
      if (!fs.existsSync(SYSTEM_BROWSERS[opts.navegador])) flatpak = flatpakBrowser(opts.navegador);
    } else {
      const executable = opts.executavel || browserExecutable(opts.navegador);
      if (executable) options.executablePath = executable;
      else if ((flatpak = flatpakBrowser(opts.navegador))) { /* aberto por launchFlatpak */ }
      else if (opts.navegador !== "chromium" || !fs.existsSync(browserType.executablePath()))
        throw new Error(BROWSER_NAMES[opts.navegador] + " não encontrado. Instale o navegador nativo ou informe --executavel com seu caminho.");
    }
  }
  let context, close = () => context.close();
  if (flatpak) {
    log(`Abrindo o ${BROWSER_NAMES[opts.navegador]} instalado pelo Flatpak.`);
    ({ context, close } = await launchFlatpak(playwright, flatpak, opts.perfil, options.args, opts.headless));
  } else try { context = await browserType.launchPersistentContext(opts.perfil, options); }
  catch (error) {
    if (opts.navegador === "firefox") throw new Error("Não foi possível abrir o Firefox do Playwright. Confira as bibliotecas do sistema e o download do navegador. " + error.message);
    throw error;
  }
  // Interceptação limitada às playlists; não desabilita os controles de acesso.
  await context.route(MEDIA_URL, passThrough);
  if (!opts.detectar) await context.route(SEGMENT_URL, block);
  const page = context.pages()[0] || (await context.newPage());
  const newTab = async () => { const tab = await context.newPage(); extras.add(tab); return tab; };
  return { page, source: context, extras, newTab, close };
}

/** Fecha a aba nova ou a janela própria da captura em andamento, ou devolve a sua aba para onde estava; usado ao parar pelo Studio. */
let closeCapture = null;
/** Grava as aulas já capturadas quando a captura é parada no meio; null fora da captura das aulas. */
let savePartial = null;

async function run(opts) {
  const playwright = loadPlaywright();
  if (!playwright) {
    log("Playwright não está instalado. Rode  npm install  nesta pasta (tools/course-scraper).");
    return 2;
  }
  const { page, source, extras, newTab, close } = await launch(playwright, opts);
  closeCapture = close;
  const finish = async () => { const release = closeCapture; if (!release) return; closeCapture = null; await release(); };
  try {
    const capture = new NetworkCapture(page, source, extras);
    if (opts.detectar) return await runDetect(opts, page, source, capture, finish);
    log(`Abrindo ${opts.url}`);
    await visit(page, opts.url);
    let listTimeout = opts.tempoLista ?? 30;
    if (opts.login) {
      listTimeout = opts.tempoLista ?? 900;
      emit({ tipo: "login", segundos: listTimeout });
      log("Se a plataforma pedir login, entre na janela do navegador. A captura começa sozinha na página do curso"
        + " ou numa aula com a lista visível (espera até 15 min).");
    }
    if (opts.catalogo) return await runCatalog(opts, page, newTab, listTimeout);
    if (opts.expandirModulos) {
      log(`Seções abertas: ${await expandModules(page)}`);
      await sleep(1500);
    }
    const { listing, index } = await waitForStart(page, opts, listTimeout);
    // Abre as seções recolhidas e passa por todos os módulos: pela página do curso ou seguindo "Próximo conteúdo - módulo".
    const pages = index ? await readIndex(page, opts, listing) : await readCourse(page, opts, listing);
    if (!pages.length) {
      log("Não encontrei a lista de aulas. Use o endereço da página do curso (a que mostra os módulos) ou de uma aula com a lista visível (use --login),"
        + " ou informe --seletor-aulas com o seletor CSS das aulas.");
      return 3;
    }
    const course = opts.curso || courseFromTitle((index ? pages[0].listing : listing).title) || "Curso";
    const lessons = [];
    pages.forEach((p, pageIndex) => p.listing.aulas.forEach((lesson, rowIndex) => lessons.push({ ...lesson, pagina: pageIndex, linha: rowIndex,
      // Curso em várias páginas (níveis): o módulo é a página; numa página só, o título de seção da lista.
      modulo: pages.length > 1 ? p.modulo || lesson.modulo : lesson.modulo })));
    const modulos = moduleNames(pages).length;
    log(`Curso: ${course} | ${lessons.length} aulas e ${modulos} módulo(s) encontrados em ${pages.length} página(s) (${pages[0].listing.source})`);
    lessons.forEach((lesson, i) => { lesson.ordem = i + 1; });
    const detalhe = moduleSummary(cleanModules(lessons));
    emit({ tipo: "lista", curso: course, aulas: lessons.length, paginas: pages.length, modulos, detalhe });
    if (opts.semModulos) cleanModules(lessons, false);
    const pad = (n) => String(n).padStart(3, "0");
    if (opts.somenteLista) {
      for (const l of lessons) log(`${pad(l.ordem)}  ${(l.modulo || l.nivel || "-").slice(0, 30).padEnd(30)}  ${(l.duracao || "").padStart(8)}  ${l.titulo}`);
      // Com --saida, grava a lista sem links: o Studio a usa para preencher os módulos de um curso já baixado.
      if (opts.saida) fs.writeFileSync(path.resolve(opts.saida), JSON.stringify(buildManifest(course, lessons, opts.formato, true), null, 2), "utf8");
      return 0;
    }

    const picked = parseRange(opts.aulas, lessons.length);
    emit({ tipo: "inicio", total: picked.length });
    // Números escritos em --aulas além do fim da lista (faixas abertas como "10-" não contam).
    const missing = [...String(opts.aulas || "").matchAll(/\d+/g)].map((m) => +m[0]).filter((n) => n > lessons.length);
    if (missing.length) log(`Aviso: a lista tem ${lessons.length} aulas; estas posições não existem: ${[...new Set(missing)].join(", ")}`);
    const main = { page, capture, taken: [], fresh: false, current: -1, titles: [] };
    // A leitura costuma terminar na última página; um módulo sem lista no fim (como um certificado) muda isso.
    if (page.url() === pages[pages.length - 1].url) {
      main.current = pages.length - 1;
      main.titles = pages[main.current].listing.aulas.map((a) => normalizeTitle(a.titulo));
    }
    const started = now();
    if (opts.automatico) {
      let tab = main, open = newTab;
      /** Lê as aulas pedidas. Para continuar depois de parar, o navegador já foi liberado: abre de novo. taken: vídeos já achados. */
      const read = async (list, taken, onResult) => {
        if (!closeCapture || tab.page.isClosed()) {
          await finish();
          const again = await launch(playwright, opts);
          closeCapture = again.close;
          tab = { page: again.page, capture: new NetworkCapture(again.page, again.source, again.extras), fresh: false, current: -1, titles: [] };
          open = again.newTab;
        }
        tab.taken = taken;
        return captureAll(tab, open, opts, pages, list, onResult);
      };
      return await runAutomatic(opts, course, picked.map((i) => lessons[i]), read, finish);
    }
    const out = opts.saida ? path.resolve(opts.saida) : path.join(process.cwd(), `${safeFileName(course)}.json`);
    const captured = new Map();
    savePartial = () => {
      const list = [...captured.values()].sort((a, b) => a.ordem - b.ordem);
      // Com várias abas, duas aulas com o mesmo vídeo só são conferidas no fim: sem essa conferência, uma delas teria o link errado.
      const unsure = opts.abas > 1 ? repeatedMedia(list) : [];
      const sure = list.map((r, i) => (unsure.includes(i) ? { ...r, url: undefined } : r));
      const manifest = buildManifest(course, sure, opts.formato), ok = manifest.aulas.length;
      if (!ok) return;
      fs.writeFileSync(out, JSON.stringify(manifest, null, 2), "utf8");
      const total = picked.length - sure.filter((r) => r.erro === NO_VIDEO).length;
      log(`\nCaptura parada: ${ok} de ${total} vídeos com link. JSON salvo em: ${out}`);
      emit({ tipo: "fim", arquivo: out, ok, total, parcial: true, semLink: sure.filter((r) => !r.url && r.erro !== NO_VIDEO).map((r) => r.ordem),
        expira: sure.filter((r) => r.url).map((r) => r.expira).filter(Boolean).sort()[0] || "" });
    };
    const results = await captureAll(main, newTab, opts, pages, picked.map((i) => lessons[i]), (result) => captured.set(result.ordem, result));
    savePartial = null;
    if (stopped) return 130;

    const manifest = buildManifest(course, results, opts.formato);
    const ok = manifest.aulas.length;
    if (!ok) {
      log(`\nNenhuma das ${picked.length} aulas teve link; nenhum JSON foi gravado.`);
      return 4;
    }
    fs.writeFileSync(out, JSON.stringify(manifest, null, 2), "utf8");
    log(`\nCaptura das aulas: ${Math.round(now() - started)} s, ${((now() - started) / picked.length).toFixed(1)} s por aula.`);
    // Texto e documento não são falhas: ficam fora do total e da lista de aulas sem link.
    const ignored = results.filter((r) => r.erro === NO_VIDEO), total = picked.length - ignored.length;
    log(`${ok} de ${total} aulas com link. JSON salvo em: ${out}`);
    if (ignored.length) log(`Sem vídeo (texto ou documento), ignoradas: ${ignored.map((r) => pad(r.ordem)).join(", ")}`);
    const failed = results.filter((r) => !r.url && !ignored.includes(r));
    if (failed.length) log(`Sem link: ${failed.map((r) => pad(r.ordem)).join(", ")}  (rode de novo com --aulas para tentar só essas)`);
    const expiries = results.map((r) => r.expira).filter(Boolean).sort();
    emit({ tipo: "fim", arquivo: out, ok, total, semLink: failed.map((r) => r.ordem), expira: expiries[0] || "" });
    if (expiries.length) log(`Os links expiram a partir de ${expiries[0]} (UTC). Importe no Studio e baixe antes disso.`);
    const withCookie = manifest.aulas.some((a) => a.cabecalhos && a.cabecalhos.Cookie);
    log(withCookie ? "O arquivo contém cookies da sua sessão e links com token: não compartilhe e apague depois de importar."
      : "Os links têm token de acesso: não compartilhe o arquivo e apague depois de importar.");
    return 0;
  } finally { await finish(); }
}

// ---------------------------------------------------------------- vídeos de uma página qualquer (--detectar)

/** Linhas digitadas (ou enviadas pelo Studio) na entrada padrão durante a detecção. */
const commands = [];
let typed = "";

/** O que uma playlist diz de si: qualidades, duração, ao vivo e DRM. */
function playlistInfo(body, rawUrl) {
  const info = { master: false, variantes: [], filhos: [], duracao: 0, aoVivo: false, drm: hasDrm(body) || /METHOD=SAMPLE-AES/i.test(body || "") };
  if (!body) return info;
  const resolve = (ref) => { try { return new URL(ref, rawUrl).href; } catch { return ""; } };
  if (body.includes("<MPD")) {
    info.aoVivo = /<MPD[^>]*\stype="dynamic"/.test(body);
    const time = /mediaPresentationDuration="P(?:(\d+)D)?T?(?:(\d+)H)?(?:(\d+)M)?(?:([\d.]+)S)?"/.exec(body);
    if (time) info.duracao = (+time[1] || 0) * 86400 + (+time[2] || 0) * 3600 + (+time[3] || 0) * 60 + (+time[4] || 0);
    info.alturas = [...new Set([...body.matchAll(/<(?:Representation|AdaptationSet)\b[^>]*?\sheight="(\d+)"/g)].map((m) => +m[1]))].sort((a, b) => b - a);
    return info;
  }
  if (!body.includes("#EXTM3U")) return info;
  const lines = body.split(/\r?\n/).map((l) => l.trim());
  info.master = body.includes("#EXT-X-STREAM-INF");
  if (!info.master) {
    info.duracao = lines.reduce((sum, l) => sum + (/^#EXTINF:/.test(l) ? parseFloat(l.slice(8)) || 0 : 0), 0);
    info.aoVivo = info.duracao > 0 && !body.includes("#EXT-X-ENDLIST") && !/#EXT-X-PLAYLIST-TYPE:\s*VOD/i.test(body);
    return info;
  }
  const audio = new Set(); // grupos com o áudio num arquivo à parte
  for (const l of lines.filter((l) => l.startsWith("#EXT-X-MEDIA:"))) {
    const uri = /[:,]URI="([^"]+)"/.exec(l), group = /GROUP-ID="([^"]*)"/.exec(l);
    if (uri) info.filhos.push(resolve(uri[1]));
    if (uri && group && /TYPE=AUDIO/.test(l)) audio.add(group[1]);
  }
  lines.forEach((l, i) => {
    if (!l.startsWith("#EXT-X-STREAM-INF:")) return;
    const uri = lines.slice(i + 1).find((n) => n && !n.startsWith("#"));
    if (!uri) return;
    const group = /[:,]AUDIO="([^"]*)"/.exec(l);
    const url = resolve(uri);
    info.filhos.push(url);
    info.variantes.push({ url, altura: +(/RESOLUTION=\d+x(\d+)/i.exec(l) || [])[1] || 0, banda: +(/[:,]BANDWIDTH=(\d+)/.exec(l) || [])[1] || 0,
      completa: !group || !audio.has(group[1]) });
  });
  info.alturas = [...new Set(info.variantes.map((v) => v.altura).filter(Boolean))].sort((a, b) => b - a);
  return info;
}

/** Playlist da maior qualidade até o limite; null quando só a principal serve (sem limite, ou com o áudio num arquivo à parte). */
function pickQuality(info, limit) {
  if (!limit || !info?.variantes.length) return null;
  const fits = info.variantes.filter((v) => v.altura && v.altura <= limit).sort((a, b) => b.altura - a.altura || b.banda - a.banda);
  return fits[0]?.completa ? fits[0] : null;
}

/** Pedido do Studio para parar de procurar e continuar esperando a escolha. */
const isStop = (line) => /^\s*parar\s*$/i.test(line || "");
const isResume = (line) => /^\s*continuar\s*$/i.test(line || "");

/** Um item por vídeo: some a qualidade que já está numa playlist principal e o player que mostrou a própria playlist. */
function visibleMedia(items) {
  const children = items.flatMap((i) => i.info?.filhos || []);
  const players = items.filter((i) => i.playlist && i.player).map((i) => i.player);
  return items.filter((i) => !(i.playlist && !i.info?.master && children.some((c) => sameMediaPath(c, i.url))) && !(i.embed && players.includes(i.url)));
}

/** "usar 1,3 720" → { ids: [1, 3], altura: 720 }; null para o que não é uma escolha. */
function parseChoice(line) {
  const match = /^\s*(?:usar\s+)?(\d+(?:\s*,\s*\d+)*)(?:\s+(\d{3,4})p?)?(?:\s+(\{.*\}))?\s*$/i.exec(line || "");
  if (!match) return null;
  const modulos = new Map(); // módulo por número da lista, como o Studio envia: usar 1,3 720 {"1":"Fundamentos"}
  try {
    for (const [id, name] of Object.entries(JSON.parse(match[3] || "{}"))) if (typeof name === "string") modulos.set(+id, name.replace(/\s+/g, " ").trim().slice(0, 200));
  } catch { return null; }
  return { ids: [...new Set(match[1].split(",").map(Number))], altura: +match[2] || 0, modulos };
}

const clock = (seconds) => {
  const s = Math.round(seconds), pad = (n) => String(n).padStart(2, "0");
  return `${pad(Math.floor(s / 3600))}:${pad(Math.floor(s / 60) % 60)}:${pad(s % 60)}`;
};

/** Grava no JSON os vídeos escolhidos, na qualidade pedida. */
function saveChosen(opts, course, chosen, { altura, modulos }) {
  const used = new Set();
  let best = 0;
  const aulas = chosen.map((item, i) => {
    let titulo = item.titulo;
    for (let n = 2; used.has(titulo); n++) titulo = `${item.titulo} (${n})`;
    used.add(titulo);
    const variant = pickQuality(item.info, altura);
    if (altura && !variant && item.info?.alturas?.some((a) => a > altura) && ++best) log(`${titulo}: este site não permite baixar só essa qualidade; vai a melhor.`);
    return { ordem: i + 1, titulo, url: variant?.url || item.url, tipo: item.tipo, cabecalhos: item.cabecalhos, duracao: item.duracao, modulo: modulos.get(item.id ?? item.ordem) ?? item.modulo };
  });
  course ||= aulas[0].titulo;
  const out = opts.saida ? path.resolve(opts.saida) : path.join(process.cwd(), `${safeFileName(course)}.json`);
  fs.writeFileSync(out, JSON.stringify(buildManifest(course, aulas, opts.formato), null, 2), "utf8");
  const expiry = aulas.map((a) => tokenExpiry(a.url)).filter(Boolean).sort((a, b) => a - b)[0];
  log(`${aulas.length} vídeo(s) em ${out}. O arquivo pode ter cookies e links com token: não compartilhe.`);
  emit({ tipo: "fim", arquivo: out, ok: aulas.length, total: aulas.length, semLink: [], melhorQualidade: best, expira: expiry ? expiry.toISOString() : "" });
}

/**
 * Percorre as aulas como a captura de cursos, mas mostra cada vídeo na lista e grava só os escolhidos, a qualquer momento.
 * "continuar" lê só as que faltam, depois de parar, de uma interrupção ou do fim; durante uma pausa, tenta na hora.
 */
async function runAutomatic(opts, course, lessons, read, finish) {
  const found = new Map(), closed = new Set(); // closed: aulas que não têm vídeo para baixar, mesmo tentando de novo
  const list = () => [...found.values()].sort((a, b) => a.ordem - b.ordem);
  const missing = () => lessons.filter((l) => !found.has(l.ordem) && !closed.has(l.ordem));
  const show = () => emit({ tipo: "midias", itens: list().map((r) => ({ id: r.ordem, titulo: r.titulo, formato: r.tipo && r.tipo !== "pagina" ? r.tipo : "player",
    site: new URL(r.url).hostname, alturas: r.info?.alturas || [], duracao: r.duracao || (r.info?.duracao && !r.info.aoVivo ? clock(r.info.duracao) : ""), aoVivo: !!r.info?.aoVivo, drm: false, bytes: 0, modulo: r.modulo || "" })) });
  let done = false, ignored = 0, over = false, told = false, reading = null;
  const start = (rest) => {
    over = told = false;
    opts.parado = false; opts.interrompido = null;
    opts.feitas = lessons.length - rest.length;
    reading = read(rest, list().map((r) => r.url), (result) => {
      if (done || opts.parado) return;
      if (result.url) found.set(result.ordem, result); else if (FINAL.has(result.erro)) closed.add(result.ordem);
      if (result.erro === NO_VIDEO) ignored++;
      show();
    }).catch((error) => {
      if (done || opts.parado) return;
      if (!found.size) throw error;
      opts.interrompido = { motivo: "navegador", codigo: 0, mensagem: failureReason(error, BROWSER_NAMES[opts.navegador]), faltam: missing().length }; // a lista não se perde
    });
    reading.then(() => { over = true; }, () => { over = true; });
  };
  start(lessons);
  for (;;) {
    if (over && !told && !opts.parado) {
      await reading;
      told = true;
      if (opts.interrompido) {
        // O navegador continua aberto: pode ser preciso entrar de novo no site.
        emit({ tipo: "interrompido", ...opts.interrompido, ok: found.size, faltam: missing().length });
      } else {
        await finish(); // o navegador já fez a parte dele: a escolha não precisa dele aberto
        if (!found.size) { log("Nenhuma aula teve link."); return 4; }
        emit({ tipo: "pronto", ok: found.size, total: lessons.length - ignored, faltam: missing().length });
      }
      if (!eventsOn) for (const r of list()) log(`  ${r.ordem}. ${r.titulo}`);
    }
    const line = commands.shift();
    if (line === undefined) { await sleep(200); continue; }
    if (isResume(line)) {
      if (!told && !opts.parado) { opts.tentarAgora = true; continue; }
      await reading.catch(() => {}); // a aula que estava aberta ao parar
      if (!missing().length) continue;
      emit({ tipo: "retomada", faltam: missing().length });
      start(missing());
      continue;
    }
    if (isStop(line)) {
      if (told || opts.parado) continue; // a leitura já tinha terminado
      opts.parado = true;
      if (!found.size) { log("A detecção parou antes do primeiro vídeo."); return 4; }
      emit({ tipo: "parado", ok: found.size, faltam: missing().length });
      await finish();
      continue;
    }
    const choice = parseChoice(line);
    const chosen = choice ? list().filter((r) => choice.ids.includes(r.ordem)) : [];
    if (!chosen.length) { if (line.trim()) log('Digite "usar 1,3" com os números da lista.'); if (choice && eventsOn) return 4; continue; }
    done = opts.parado = true;
    saveChosen(opts, course, chosen, choice);
    return 0;
  }
}

/** Módulo da aula aberta, quando a página mostra a lista de aulas dividida em módulos; senão, "". */
async function moduleOnPage(tab, opts, title) {
  try { return moduleOfLesson(cleanModules((await evaluateList(tab, opts)).aulas || []), tab.url(), title); } catch { return ""; }
}

/**
 * Lista de módulos do curso na detecção manual: quando uma página aberta mostra a lista de aulas, lê todos os módulos uma vez
 * e depois atribui cada vídeo por ela. Curso com um módulo por página: junta os das páginas por onde você passar.
 */
function courseReader(opts) {
  const pages = [], tabs = new Map(), shown = new Map(); // shown: endereço -> página lida com a lista que ele mostra
  let memo = new Map(), busy = false;
  const lessonsOf = (page) => {
    if (!memo.has(page)) {
      const course = pages.filter((p) => p === page || inCourse(p.url, page.url));
      memo.set(page, cleanModules(course.flatMap((p) => p.listing.aulas.map((l) => ({ ...l, modulo: course.length > 1 ? p.modulo || l.modulo : l.modulo })))));
    }
    return memo.get(page);
  };
  const tell = (page) => {
    const aulas = page ? lessonsOf(page) : [], detalhe = moduleSummary(aulas);
    emit({ tipo: "lista", curso: page ? courseFromTitle(page.listing.title) : "", aulas: aulas.length, paginas: pages.length, modulos: detalhe.length, detalhe });
  };
  const knownPage = (listing) => {
    const mine = lessonIds(listing.aulas || []).ids;
    return mine.length ? pages.find((p) => p.listing.aulas.length >= mine.length && overlap(lessonIds(p.listing.aulas).ids, mine) >= 0.8) : null;
  };
  const read = async (tab) => {
    const url = tab.url().split("#")[0];
    let state = tabs.get(tab);
    if (!state || state.url !== url) tabs.set(tab, state = { url, tries: 0, size: "", failures: 0, done: false });
    if (!/^https?:/.test(url)) return;
    if (state.done) {
      // A lista cresceu depois de lida (carregada aos poucos, ou um módulo que só você abre): lê de novo.
      const page = shown.get(url);
      if (!page || ++state.tries % 10 || state.rereads >= 5) return;
      const longer = await evaluateList(tab, opts);
      if ((longer.aulas || []).length <= page.listing.aulas.length || overlap(lessonIds(page.listing.aulas).ids, lessonIds(longer.aulas).ids) < 0.8) return;
      state.rereads = (state.rereads || 0) + 1;
      state.done = false; state.tries = 0; state.size = "";
    }
    if (++state.tries > 40 && state.tries % 10) return; // página sem lista de aulas: olha só de vez em quando
    const listing = await evaluateList(tab, opts), lessons = (listing.aulas || []).length;
    const known = knownPage(listing);
    if (known) { shown.set(url, known); state.done = true; return; }
    const sections = opts.seletorAulas ? [] : await evaluateList(tab, opts, "sections");
    if (lessons < 2 && sections.length < 2) return;
    const size = `${lessons}|${sections.length}`;
    if (size !== state.size) { state.size = size; return; } // a lista ainda está aparecendo
    emit({ tipo: "lendo" });
    try {
      const added = await addPage(tab, opts, pages);
      memo = new Map();
      const mine = lessonIds(listing.aulas || []).ids;
      const page = added ? pages[pages.length - 1] : pages.find((p) => overlap(lessonIds(p.listing.aulas).ids, mine) >= 0.8);
      for (const [address, old] of shown) if (!pages.includes(old)) shown.set(address, page); // trocada por uma lista mais completa
      if (tab.url().split("#")[0] !== url || !page) throw new Error("a página mudou durante a leitura");
      const open = sections.find((s) => s.expanded);
      if (open) await evaluateList(tab, opts, "expand", { label: open.label }); // deixa aberta a seção em que você estava
      shown.set(url, page);
      state.done = true;
      tell(page);
    } catch (error) {
      if (++state.failures >= 3) { state.done = true; tell(pages[pages.length - 1]); }
      throw error;
    }
  };
  return {
    /** Uma passada pelas abas, sem segurar a detecção. */
    step(open) {
      if (busy) return;
      busy = true;
      (async () => { for (const tab of open) if (!tab.isClosed()) try { await read(tab); } catch { /* navegando: tenta de novo na próxima */ } })()
        .finally(() => { busy = false; });
    },
    /** Módulo do vídeo pela lista lida, ou null se ela ainda não diz nada sobre esta página. */
    moduleOf(url, title) {
      const here = url.split("#")[0], page = shown.get(here);
      if (page) return moduleOfLesson(lessonsOf(page), here, title);
      const owner = pages.find((p) => p.listing.aulas.some((l) => l.link && l.link.split("#")[0] === here));
      return owner ? moduleOfLesson(lessonsOf(owner), here, "") : null;
    },
  };
}

/** Você navega e reproduz; o Studio lista os vídeos que a página pedir e grava só os escolhidos. */
async function runDetect(opts, page, source, capture, finish) {
  const items = [], tabs = new Set([page]), course = courseReader(opts);
  let shown = "", closed = false, nextDrm = 0;
  if (source === page) page.on("popup", (tab) => { tabs.add(tab); capture.listen(tab); }); // link que abre em outra aba
  else source.on("page", (tab) => tabs.add(tab));
  capture.reset();
  log(`Abrindo ${opts.url}`);
  const opening = page.goto(opts.url, { waitUntil: "domcontentloaded" }).then(() => null, (error) => {
    // Site lento ou outra página aberta no meio: a escuta continua. Endereço que não abre: para.
    if (/net::ERR_(?!ABORTED)|NS_ERROR_(?!ABORT)/.test(error.message)) return error;
    return null;
  });
  emit({ tipo: "detectando" });
  log("Reproduza o vídeo na janela do navegador. Cada vídeo encontrado entra na lista.");

  const addItem = async (c) => {
    let tab = page, frame = null;
    try { frame = c.request.frame(); tab = frame.page(); } catch { /* service worker ou frame que já saiu */ }
    const fields = await mediaFields(tab, c);
    const known = items.find((i) => sameMediaPath(i.url, fields.url));
    if (known) { Object.assign(known, fields, { candidate: c }); return; } // link renovado
    let title = "", name = "";
    try { title = (await heading(tab)) || courseFromTitle(await tab.title()); } catch { /* aba trocando de página */ }
    try { name = decodeURIComponent(new URL(fields.url).pathname.split("/").pop()).replace(/\.\w+$/, ""); } catch { /* sem nome */ }
    items.push({ ...fields, id: items.length + 1, titulo: (title || name || "Vídeo").replace(/\s+/g, " ").slice(0, 200), candidate: c, tab, frame, pagina: tab.url(), cabecalho: title, modulo: await moduleOnPage(tab, opts, title),
      embed: !!c.embed, playlist: isPlaylist(c), player: frame ? embedSource(frame.url())?.url : null, info: null, drm: false });
  };
  const scan = async () => {
    for (const c of capture.candidates.filter((c) => !c.listed)) {
      if (c.response && c.response.status() >= 400) { c.listed = true; continue; }
      if (!c.embed && !c.response && now() - c.seen < 5) continue; // ainda sem resposta
      c.listed = true;
      await addItem(c);
    }
    for (const item of items.filter((i) => i.playlist && !i.info)) {
      const body = await readBody(item.candidate);
      if (body) item.info = playlistInfo(body, item.url);
    }
    if (now() > nextDrm) {
      nextDrm = now() + 2;
      for (const item of items.filter((i) => i.playlist && !i.drm && i.frame && !i.frame.isDetached())) {
        try { item.drm = await item.frame.evaluate(() => [...document.querySelectorAll("video")].some((v) => !!v.mediaKeys)); } catch { /* frame saiu */ }
      }
    }
  };
  const moduleOf = (item) => course.moduleOf(item.pagina, item.cabecalho) ?? item.modulo;
  const list = () => visibleMedia(items).map((item) => {
    const child = item.info?.master && items.find((i) => i.info && !i.info.master && item.info.variantes.some((v) => sameMediaPath(v.url, i.url)));
    const info = child ? { ...item.info, duracao: child.info.duracao, aoVivo: child.info.aoVivo, drm: item.info.drm || child.info.drm } : item.info;
    const size = item.candidate.response?.headers() || {};
    return { id: item.id, titulo: item.titulo, formato: item.embed ? "player" : item.tipo, site: new URL(item.url).hostname, alturas: info?.alturas || [],
      duracao: info?.duracao && !info.aoVivo ? clock(info.duracao) : "", aoVivo: !!info?.aoVivo, drm: item.drm || !!info?.drm,
      bytes: item.tipo === "video" ? +(/\/(\d+)$/.exec(size["content-range"] || "") || [])[1] || +size["content-length"] || 0 : 0, modulo: moduleOf(item) };
  });
  const show = () => {
    const found = list(), text = JSON.stringify(found);
    if (text === shown) return;
    shown = text;
    emit({ tipo: "midias", itens: found });
    if (!eventsOn) for (const m of found) log(`  ${m.id}. ${m.titulo} | ${m.formato} ${m.alturas.map((a) => a + "p").join(", ")} ${m.aoVivo ? "ao vivo" : m.duracao} | ${m.site}${m.drm ? " | " + PROTECTED : ""}`);
  };

  let failed = null;
  opening.then((error) => { failed = error; });
  for (;;) {
    if (failed && !opts.parado) return reportFailure(failed, opts);
    if (!closed) {
      if ([...tabs].every((tab) => tab.isClosed())) {
        closed = true;
        if (!visibleMedia(items).length) { log("O navegador foi fechado antes de aparecer um vídeo."); return 5; }
        emit({ tipo: "fechado" });
        log("O navegador foi fechado. Você ainda pode escolher os vídeos da lista.");
      } else { course.step([...tabs]); await scan(); show(); }
    }
    const line = commands.shift();
    if (line === undefined) { await sleep(300); continue; }
    if (isStop(line)) {
      if (opts.parado) continue;
      opts.parado = closed = true;
      const ok = visibleMedia(items).length;
      if (!ok) { log("A detecção parou antes do primeiro vídeo."); return 5; }
      emit({ tipo: "parado", ok });
      await finish();
      continue;
    }
    const choice = parseChoice(line);
    if (!choice) { if (line.trim()) log('Digite "usar 1,3" com os números da lista.'); continue; }
    const allowed = new Set(list().filter((m) => !m.drm).map((m) => m.id));
    const chosen = choice.ids.filter((id) => allowed.has(id)).map((id) => items.find((i) => i.id === id));
    if (!chosen.length) { log("Nenhum desses números pode ser baixado."); if (eventsOn) return 4; continue; }
    const shownNow = list();
    saveChosen(opts, opts.curso, chosen.map((item) => ({ ...item, modulo: moduleOf(item), duracao: shownNow.find((m) => m.id === item.id).duracao })), choice);
    return 0;
  }
}

const HELP = `Uso: node course-scraper.js <url> [opções]

Captura a lista de aulas e os vídeos (HLS, DASH, arquivo direto ou player de hospedagem) de um curso e gera o JSON do Video Downloader Studio.

  <url>                    Página de uma aula do curso, com a lista de aulas visível
  --curso NOME             Nome do curso no JSON (padrão: tirado do título da página)
  --saida ARQUIVO          Arquivo JSON de saída (padrão: <curso>.json na pasta atual)
  --aulas 1-5,8,10-        Quais aulas capturar, pela posição na lista (padrão: todas)
  --login                  Espera (até 15 min) você fazer login e abrir uma aula com a lista visível
  --perfil PASTA           Perfil separado por navegador (Chrome: ${DEFAULT_PROFILE})
  --navegador NOME         chrome (padrão), msedge, firefox, opera, brave, vivaldi ou chromium
  --executavel CAMINHO     Caminho de um Chromium/Chrome específico
  --navegador-aberto       Usa o Chrome ou o Edge já aberto e logado, se a depuração remota estiver ativada nele
                           (chrome://inspect/#remote-debugging); senão, abre a janela com o perfil próprio
  --cdp URL                Conecta a um Chrome já aberto com --remote-debugging-port (ex.: http://127.0.0.1:9222)
  --headless               Sem janela (só depois que o login estiver salvo no perfil)
  --tempo S                Segundos de espera pelo vídeo de cada aula (padrão: 25)
  --tempo-lista S          Segundos de espera pela lista de aulas (padrão: 30; com --login, 900)
  --abas N                 Quantas aulas capturar ao mesmo tempo, cada uma numa aba (padrão: ${DEFAULT_TABS}, de 1 a ${MAX_TABS})
  --pausa S                Pausa entre aulas em cada aba, em segundos (padrão: 0.3)
  --seletor-aulas CSS      Seletor CSS das aulas, se a lista não for detectada sozinha
  --seletor-modulos CSS    Seletor CSS dos títulos de módulo
  --expandir-modulos       Abre módulos recolhidos antes de ler a lista
  --titulo-da-pagina       Usa o h1 da aula aberta como título, em vez do texto da lista
  --sem-modulos            Grava o módulo em "nivel" em vez de "modulo" (o Studio atual não precisa: a escolha das subpastas é dele)
  --so-esta-pagina         Não segue o link "Próximo conteúdo - módulo" (curso dividido em várias páginas)
  --formato F              Formato sugerido ao Studio: ${FORMATS.join(", ")}
  --somente-lista          Só mostra a lista de aulas detectada, sem capturar links (com --saida, grava a lista em JSON)
  --catalogo               Lê só os nomes: as trilhas de um catálogo (ou de uma trilha) e as aulas de cada uma, mesmo bloqueadas,
                           sem abrir aulas nem capturar vídeos (com --saida, grava a lista em JSON; o módulo é a trilha)
  --detectar               Lista os vídeos da página que você abrir e reproduzir, sem procurar aulas. Digite "usar 1,3" (ou
                           "usar 1,3 720", para limitar a altura) e Enter para gravar os escolhidos no JSON
  --automatico             Com --detectar, abre as aulas da página uma por uma e lista os vídeos, sem você dar play. A escolha
                           com "usar 1,3" vale a qualquer momento e encerra a leitura. "parar" encerra só a leitura: os
                           vídeos já listados continuam esperando a escolha (vale também sem --automatico). "continuar"
                           lê só as aulas que faltam ou, numa pausa, tenta na hora
  --esperas S,S,S          Com --automatico, quanto esperar quando o site para de entregar os vídeos (padrão: ${WAITS.join(",")})
  --filtro TEXTO           Com --catalogo, só as trilhas com essas palavras no nome (ex.: "NLW 15")
  --eventos                Também escreve o progresso em linhas JSON (${EVENT_PREFIX}{...}), para o Studio
  --parar-pela-entrada     Para e encerra a aba da captura quando a entrada padrão fechar (usado pelo Studio).
                           As aulas que já tinham link são gravadas no JSON
  -h, --help               Mostra esta ajuda`;

function parseCli(argv) {
  const { values, positionals } = parseArgs({
    args: argv, allowPositionals: true, strict: true,
    options: {
      curso: { type: "string" }, saida: { type: "string" }, aulas: { type: "string" }, login: { type: "boolean" },
      perfil: { type: "string" }, navegador: { type: "string" }, executavel: { type: "string" }, cdp: { type: "string" },
      headless: { type: "boolean" }, tempo: { type: "string" }, "tempo-lista": { type: "string" }, pausa: { type: "string" }, abas: { type: "string" }, esperas: { type: "string" },
      "seletor-aulas": { type: "string" }, "seletor-modulos": { type: "string" }, "expandir-modulos": { type: "boolean" },
      "titulo-da-pagina": { type: "boolean" }, "sem-modulos": { type: "boolean" }, formato: { type: "string" }, "somente-lista": { type: "boolean" },
      detectar: { type: "boolean" }, automatico: { type: "boolean" }, catalogo: { type: "boolean" }, filtro: { type: "string" },
      "navegador-aberto": { type: "boolean" }, "parar-pela-entrada": { type: "boolean" }, eventos: { type: "boolean" }, "so-esta-pagina": { type: "boolean" }, help: { type: "boolean", short: "h" },
    },
  });
  if (values.help) return { help: true };
  if (positionals.length !== 1) throw new Error("Informe a URL do vídeo (uma só).");
  const number = (name, fallback) => {
    if (values[name] === undefined) return fallback;
    const n = Number(values[name]);
    if (!Number.isFinite(n) || n < 0) throw new Error(`--${name} precisa ser um número.`);
    return n;
  };
  const abas = number("abas", DEFAULT_TABS);
  if (!Number.isInteger(abas) || abas < 1 || abas > MAX_TABS) throw new Error(`--abas: use um número inteiro de 1 a ${MAX_TABS}.`);
  if (values.automatico && !values.detectar) throw new Error("--automatico só vale com --detectar.");
  const esperas = values.esperas === undefined ? WAITS : values.esperas.split(",").map(Number);
  if (esperas.some((s) => !Number.isFinite(s) || s < 0)) throw new Error("--esperas precisa ser uma lista de segundos, como 120,300.");
  const navegador = values.navegador || "chrome";
  if (!BROWSERS.includes(navegador)) throw new Error(`--navegador: use ${BROWSERS.join(", ")}.`);
  if (navegador === "firefox" && (values.cdp || values.executavel)) throw new Error("O Firefox usa a versão do Playwright; não aceita CDP nem o executável do Firefox comum.");
  if (values.formato && !FORMATS.includes(values.formato)) throw new Error(`--formato: use ${FORMATS.join(", ")}.`);
  return {
    url: positionals[0], curso: values.curso, saida: values.saida, aulas: values.aulas, login: !!values.login,
    perfil: path.resolve(values.perfil || defaultProfile(navegador)), perfilPadrao: !values.perfil, navegador, executavel: values.executavel, cdp: values.cdp,
    headless: !!values.headless, tempo: number("tempo", 25), tempoLista: number("tempo-lista", undefined), pausa: number("pausa", 0.3), pausaLenta: Math.min(SLOW_PAUSE, ...esperas), abas, esperas,
    seletorAulas: values["seletor-aulas"], seletorModulos: values["seletor-modulos"], expandirModulos: !!values["expandir-modulos"],
    tituloDaPagina: !!values["titulo-da-pagina"], formato: values.formato, somenteLista: !!values["somente-lista"], semModulos: !!values["sem-modulos"],
    eventos: !!values.eventos, soEstaPagina: !!values["so-esta-pagina"], catalogo: !!values.catalogo, detectar: !!values.detectar && !values.automatico, automatico: !!values.automatico, filtro: values.filtro,
    navegadorAberto: !!values["navegador-aberto"] && supportsOpenBrowser(navegador), pararPelaEntrada: !!values["parar-pela-entrada"],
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
  const chooses = opts.detectar || opts.automatico;
  if (chooses) process.stdin.setEncoding("utf8").on("data", (text) => {
    const lines = (typed += text).split("\n");
    typed = lines.pop();
    commands.push(...lines);
  });
  if (!opts.pararPelaEntrada) {
    try { return await run(opts); } catch (error) { return reportFailure(error, opts); } finally { if (chooses) process.stdin.destroy(); }
  }
  const stop = async () => {
    // Antes de fechar o navegador: o Studio pode encerrar o processo se o fechamento demorar.
    try { if (savePartial) savePartial(); } catch (error) { log(`As aulas capturadas não foram gravadas: ${error.message}`); }
    stopped = true;
    try { if (closeCapture) await closeCapture(); } catch { /* navegador já fechou */ }
    process.exit(130);
  };
  process.stdin.once("end", stop);
  process.stdin.resume();
  try { return await run(opts); } catch (error) { return reportFailure(error, opts); } finally { process.stdin.off("end", stop); process.stdin.destroy(); }
}

module.exports = {
  NetworkCapture, mediaKind, directKind, embedSource, sameMediaPath, isMasterPlaylist, hasDrm, pickHeaders, cookieHeader, tokenExpiry, normalizeTitle,
  courseFromTitle, parseRange, buildManifest, cleanModules, isListedLesson, lessonIds, overlap, isLessonPage, moduleNames, moduleSummary, moduleOfLesson, safeFileName, parseCli, main, EVENT_PREFIX, pageModule, sameCourse, moduleKey, orderModules, menuOrder,
  trackName, filterCards, userDataDir, userDataDirs, flatpakBrowser, launchFlatpak, activePort, openBrowsers, sameSite, tabRank, claim, release, othersCapturing, freeProfile, courseModules, repeatedMedia, browserExecutable, defaultProfile, supportsOpenBrowser,
  playlistInfo, pickQuality, visibleMedia, parseChoice, retryAfter, failureReason, failureDetail, visit, evaluateList, readPage, readBody, waitForMedia, loadPlaywright,
};

if (require.main === module) {
  process.on("SIGINT", () => { log("\nInterrompido."); process.exit(130); });
  main().then((code) => { process.exitCode = code; }, (error) => { process.exitCode = reportFailure(error); });
}
