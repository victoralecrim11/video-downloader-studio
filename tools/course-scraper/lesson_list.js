// Injected by course-scraper.js into the course page. Self-contained: evaluated as `(fn)(request)`.
// request.mode = "read"  -> returns the lesson list shown on screen (rows with a duration, or lesson links).
// request.mode = "click" -> clicks the lesson row whose title matches request.title (lists without links).
// request.mode = "sections" / "expand" -> collapsible sections ("API Gateway 24 aulas") and opening one by label.
// request.mode = "sectionHrefs" -> same-site links inside the section with that label (course contents page).
// request.mode = "next" -> same-site link "Próximo conteúdo - módulo" (courses split into several pages).
// request.mode = "prev" / "moduleHrefs" -> link to the previous module / same-site links in page order, without the previous/next/continue shortcuts.
// request.mode = "document" -> "documento", "texto" or "" : what the open lesson shows when it has no video player.
// request.mode = "cards"  -> course/track cards of a catalog page ({ nome, link }).
// request.mode = "scroll" -> scrolls a catalog that loads more cards near the end.
// request.mode = "tracks" -> lessons of a track overview page, one list per section, including locked lessons.
// request.mode = "outline" / "open" / "opened" -> modules and lessons of a course page of any platform (Udemy, Alura, ...), opening one
// module by id and reading it again. "flat" -> the same for lists that are not collapsible.
// It reads only titles, durations, modules and same-site page links; never video URLs, tokens or cookies.
(request) => {
  const MAX = 3000;
  const DURATION = /^\d{1,2}:\d{2}(:\d{2})?$/;
  const INLINE_DURATION = /(?<![\d:])\d{1,2}:\d{2}(?::\d{2})?(?![\d:])/g;
  const clean = (t) => String(t || "").replace(/\s+/g, " ").trim().slice(0, 250);
  const norm = (t) => String(t || "").normalize("NFD").replace(/[\u0300-\u036f]/g, "").toLowerCase().replace(/[^a-z0-9]+/g, " ").trim();
  const headingSelector = request.moduleSelector || "h2,h3,h4,h5,h6,summary,[role=heading],button,strong";

  function sameSite(href) {
    try {
      const u = new URL(href, document.baseURI);
      return /^https?:$/.test(u.protocol) && u.origin === location.origin ? u.origin + u.pathname + u.search : "";
    } catch { return ""; }
  }

  // PDF, planilhas e outros arquivos para baixar não são aulas em vídeo.
  const isDocument = (href) => { try { return /\.(pdf|docx?|odt|rtf|txt|md|epub|pptx?|xlsx?|csv|zip|rar|7z)$/i.test(new URL(href, document.baseURI).pathname); } catch { return false; } };

  // Rows that are not links (buttons/divs) but show a duration, like "Aula X 00:20:31" (Rocketseat).
  function durationRows() {
    const groups = new Map();
    for (const el of document.body.querySelectorAll("*")) {
      if (el.children.length || !DURATION.test((el.textContent || "").trim())) continue;
      let row = el.parentElement;
      for (let d = 0; row && row !== document.body && d < 6; d++, row = row.parentElement) {
        const lines = (row.innerText || "").split("\n").map((t) => t.trim()).filter((t) => t && !DURATION.test(t));
        if (lines.some((t) => /[A-Za-zÀ-ÿ]{3}/.test(t))) break;
      }
      if (!row || row === document.body || !row.parentElement) continue;
      const file = row.closest("a[href]") || row.querySelector("a[href]");
      if (file && isDocument(file.getAttribute("href"))) continue;
      const list = groups.get(row.parentElement) || [];
      if (!list.includes(row)) list.push(row);
      groups.set(row.parentElement, list);
    }
    // Each module usually has its own list container: join the lists whose rows look the same
    // (same tag and class) and keep page order.
    const signature = (row) => row.tagName + "." + String(row.className || "") + ">" + row.parentElement.tagName + "." + String(row.parentElement.className || "");
    const bySignature = new Map();
    for (const list of groups.values()) {
      if (list.length < 1) continue;
      const key = signature(list[0]);
      bySignature.set(key, (bySignature.get(key) || []).concat(list));
    }
    const best = [...bySignature.values()].sort((a, b) => b.length - a.length)[0] || [];
    best.sort((a, b) => (a.compareDocumentPosition(b) & Node.DOCUMENT_POSITION_FOLLOWING ? -1 : 1));
    return best.length >= 2 ? best.slice(0, MAX) : [];
  }

  function rowTitle(row) {
    const lines = (row.innerText || "").replace(INLINE_DURATION, "\n").split("\n").map((t) => t.trim()).filter(Boolean);
    return clean(lines.sort((x, y) => y.length - x.length)[0]);
  }
  function rowDuration(row) {
    const m = (row.innerText || "").match(INLINE_DURATION);
    return m ? m[0] : "";
  }

  function moduleOf(anchor, rowSet) {
    let node = anchor.parentElement;
    for (let depth = 0; node && node !== document.body && depth < 10; depth++, node = node.parentElement) {
      const all = [];
      for (const h of node.querySelectorAll(headingSelector)) {
        if (h.contains(anchor) || anchor.contains(h)) continue;
        if ([...rowSet].some((r) => r.contains(h) || h.contains(r))) continue;
        const before = !!(h.compareDocumentPosition(anchor) & Node.DOCUMENT_POSITION_FOLLOWING);
        const first = String(h.innerText || h.textContent || "").split("\n").map((t) => t.trim())
          .find((t) => /[A-Za-zÀ-ÿ]{2}/.test(t) && !/^\d+\s+aulas?\b/i.test(t));
        const text = clean(String(first || "").replace(INLINE_DURATION, ""));
        if (text) all.push({ text: text.slice(0, 150), look: look(h), before });
      }
      const found = all.filter((f) => f.before);
      if (!found.length) continue;
      // Títulos soltos no mesmo bloco (h3, aulas, h3, aulas): vale o último antes da aula, entre os que se repetem na lista.
      const repeated = found.find((f) => all.filter((o) => o.look === f.look).length > 1);
      return (repeated ? found.filter((f) => f.look === repeated.look).pop() : found[0]).text;
    }
    return "";
  }

  function lessonLinks() {
    let anchors;
    try {
      anchors = request.lessonSelector
        ? [...document.querySelectorAll(request.lessonSelector)].map((n) => (n.matches("a[href]") ? n : n.querySelector("a[href]"))).filter(Boolean)
        : [...document.querySelectorAll("a[href]")];
    } catch { throw Error("Seletor CSS dos vídeos inválido."); }
    const unique = [];
    const seen = new Set();
    for (const a of anchors) {
      const href = sameSite(a.getAttribute("href"));
      if (!href || isDocument(href) || seen.has(href.split("?")[0])) continue;
      seen.add(href.split("?")[0]);
      unique.push({ a, href });
    }
    if (request.lessonSelector) return unique;
    // Lesson links usually share one path template (/curso/x/aula/*); keep the biggest group.
    const groups = new Map();
    for (const l of unique) {
      const parts = new URL(l.href).pathname.replace(/\/+$/, "").split("/");
      parts[parts.length - 1] = "*";
      // Links de primeiro nível (/entrar, /cadastro, /planos) nunca são uma lista de aulas.
      if (parts.length < 3) continue;
      // Etiquetas, categorias e buscas do catálogo também não.
      if (parts.some((p) => /^(tags?|categorias?|category|categories|catalogo|catalog|busca|search|blog|autor|author)$/i.test(p))) continue;
      const key = parts.join("/");
      if (!groups.has(key)) groups.set(key, []);
      groups.get(key).push(l);
    }
    const [key, best] = [...groups].sort((a, b) => b[1].length - a[1].length)[0] || ["", []];
    // Módulo no endereço da aula (/curso/x/modulo-1/aula-3): junta os outros módulos, com a mesma aparência e na ordem da página.
    const parts = key.split("/"), siblings = new Set([key]);
    if (parts.length >= 5 && best.length >= 2) {
      const looks = new Set(best.map((l) => look(l.a)));
      for (const [other, list] of groups) {
        const p = other.split("/");
        if (p.length === parts.length && p.slice(0, -2).join("/") === parts.slice(0, -2).join("/") && p.at(-2).replace(/\d+/g, "") === parts.at(-2).replace(/\d+/g, "")
          && list.every((l) => looks.has(look(l.a)))) siblings.add(other);
      }
    }
    const all = siblings.size > 1 ? unique.filter((l) => [...siblings].some((k) => groups.get(k).includes(l))) : best;
    return all.length >= 3 ? all.slice(0, MAX) : [];
  }

  function read() {
    let rows = request.lessonSelector ? [] : durationRows();
    const rowSet = new Set(rows);
    let aulas = rows.map((row) => {
      const a = row.closest("a[href]") || row.querySelector("a[href]");
      return { titulo: rowTitle(row), duracao: rowDuration(row), modulo: moduleOf(row, rowSet), link: a ? sameSite(a.getAttribute("href")) : "" };
    });
    let source = "lista";
    if (!aulas.length) {
      source = "links";
      aulas = lessonLinks().map((l) => ({ titulo: clean(l.a.innerText || l.a.textContent || l.a.getAttribute("title") || l.a.getAttribute("aria-label")).replace(INLINE_DURATION, "").trim(), duracao: rowDuration(l.a), modulo: moduleOf(l.a, rowSet), link: l.href }));
    }
    return {
      source,
      url: location.href,
      title: clean(document.title),
      heading: clean(document.querySelector("h1")?.innerText),
      // Só conta como player um <video> ou um iframe de serviço de vídeo (não banners de cookies etc.).
      player: !!document.querySelector("video") || [...document.querySelectorAll("iframe[src]")].some((f) =>
        /mediadelivery\.net|b-cdn\.net|vimeo\.com|youtube(-nocookie)?\.com|pandavideo|wistia|jwplayer|vdocipher|cloudflarestream|mux\.com|vturb|scaleup|spotlightr|kinescope|brightcove|kaltura|dailymotion|loom\.com|streamable|vidyard|sproutvideo|drive\.google\.com/i.test(f.getAttribute("src") || "")),
      locked: /desbloquear agora|assine para assistir|conte[uú]do bloqueado/i.test((document.querySelector("main") || document.body).innerText || ""),
      aulas: aulas.map((a, i) => ({ ...a, titulo: a.titulo || "Vídeo " + (i + 1) })),
    };
  }

  function click() {
    const want = norm(request.title);
    const rows = request.lessonSelector ? [] : durationRows();
    let target = rows.find((r) => norm(rowTitle(r)) === want);
    if (!target && want) {
      let best = null;
      for (const el of document.body.querySelectorAll("a,button,[role=button],[role=link],li")) {
        const text = norm(el.innerText);
        if (!text.includes(want.slice(0, 60))) continue;
        if (!best || el.innerText.length < best.innerText.length) best = el;
      }
      target = best;
    }
    if (!target && Number.isInteger(request.index) && rows[request.index]) target = rows[request.index];
    if (!target) return false;
    const clickable = target.closest("a,button,[role=button],[role=link]") || target.querySelector("a,button,[role=button],[role=link]") || target;
    clickable.scrollIntoView({ block: "center" });
    clickable.click();
    return true;
  }

  // Seções recolhíveis da lista ("2 API Gateway 24 aulas"), que às vezes abrem uma de cada vez (sanfona).
  const SECTION = /\b\d+\s+(aulas?|li[cç][oõ]es|lessons?|v[ií]deos?)(?![a-zà-ÿ])/i;
  // Sem o número de aulas, vale o nome numerado ("Módulo 3 - Agentes").
  const NUMBERED = /^\W*(m[oó]dulo|se[cç][aã]o|cap[ií]tulo|unidade|semana|n[ií]vel|module|section|chapter|unit|week)\s*\d+/i;
  function sectionToggles(counted = false) {
    const all = [...document.querySelectorAll("[aria-expanded]")].filter((el) => !el.closest("header,nav") && !el.querySelector("[aria-expanded]"));
    const strict = all.filter((el) => SECTION.test(el.innerText || ""));
    if (strict.length || counted) return strict;
    const numbered = all.filter((el) => NUMBERED.test(clean(el.innerText)));
    return numbered.length ? numbered : lessonToggles(all);
  }
  // Nem número nem quantidade ("Primeiros passos"): vale a posição. A seção aberta traz aulas, e as vizinhas são iguais a ela na página.
  function lessonToggles(all) {
    const depth = (el, top) => { let n = 0; for (; el && el !== top; el = el.parentElement) n++; return n; };
    const timed = durationRows(), rows = timed.length ? timed : lessonLinks().map((l) => l.a);
    for (const open of all.filter((el) => el.getAttribute("aria-expanded") === "true" && clean(el.innerText))) {
      let box = open;
      while (box.parentElement && box !== document.body && !all.some((t) => t !== open && t.tagName === open.tagName && box.parentElement.contains(t))) box = box.parentElement;
      const list = box.parentElement;
      if (!list || box === document.body || !rows.some((r) => box.contains(r) && !open.contains(r))) continue;
      const level = depth(open, list);
      const group = all.filter((t) => t.tagName === open.tagName && list.contains(t) && depth(t, list) === level && clean(t.innerText));
      if (group.length >= 2) return group;
    }
    return [];
  }
  function sections() {
    return sectionToggles().map((el) => ({ label: clean(el.innerText), expanded: el.getAttribute("aria-expanded") === "true" }));
  }
  function expand() {
    const want = norm(request.label);
    const el = sectionToggles().find((t) => norm(t.innerText) === want);
    if (!el) return false;
    if (el.getAttribute("aria-expanded") === "true") return "ja aberta";
    el.scrollIntoView({ block: "center" });
    el.click();
    return "aberta";
  }
  // Links da seção: o cabeçalho e o que abre junto dele, até onde começa a seção vizinha.
  function sectionHrefs() {
    const want = norm(request.label), toggles = sectionToggles();
    const el = toggles.find((t) => norm(t.innerText) === want);
    if (!el) return [];
    let box = el;
    while (box.parentElement && box.parentElement !== document.body && !toggles.some((t) => t !== el && box.parentElement.contains(t))) box = box.parentElement;
    // Uma seção só: o bloco dela não tem vizinha para limitar.
    if (toggles.length === 1) box = el.closest("main") || document.body;
    return [...box.querySelectorAll("a[href]")].map((a) => sameSite(a.getAttribute("href"))).filter(Boolean);
  }
  // Link "Próximo conteúdo - módulo" / "Próximo módulo" / "Next module" no fim da lista, ou o "Módulo anterior".
  const NEXT = /pr[oó]xim[oa]\s+(conte[uú]do|m[oó]dulo|n[ií]vel|se[cç][aã]o)|next\s+(module|section|chapter)/i;
  const PREVIOUS = /(conte[uú]do|m[oó]dulo|n[ií]vel|se[cç][aã]o)\s+anterior|previous\s+(module|section|chapter)/i;
  function jump(pattern) {
    for (const a of document.querySelectorAll("a[href]")) {
      if (!pattern.test(a.innerText || "")) continue;
      const href = sameSite(a.getAttribute("href"));
      if (href) return href;
    }
    return "";
  }
  // Os atalhos ("Continuar", "Próxima aula") ficam fora da ordem do curso.
  function moduleHrefs() {
    const shortcut = /^\W*(pr[oó]xim[oa]|anterior|continuar|retomar|voltar|next|previous|continue|resume|back)(?![a-zà-ÿ])/i;
    return [...document.querySelectorAll("a[href]")]
      .filter((a) => { const text = clean(a.innerText || a.getAttribute("aria-label") || a.title); return !shortcut.test(text) && !NEXT.test(text) && !PREVIOUS.test(text); })
      .map((a) => sameSite(a.getAttribute("href"))).filter(Boolean);
  }

  // Aula sem vídeo: um leitor de PDF ou documento na tela ("documento"), ou só texto e arquivos para baixar ("texto").
  // Havendo player, botão de play ou um quadro grande desconhecido, não dá para afirmar: "".
  function documentPage() {
    const aside = (el) => !!el.closest("aside,nav,header,footer,form");
    const large = (el) => { const r = el.getBoundingClientRect(); return r.width >= 300 && r.height >= 150; };
    const viewer = (el) => {
      const src = el.getAttribute("src") || el.getAttribute("data") || "";
      return /application\/pdf/i.test(el.type || "") || isDocument(src) || /docs\.google\.com\/(viewer|gview|document|presentation|spreadsheets)|view\.officeapps\.live\.com|\/pdfjs\/|viewer\.html\?file=/i.test(src);
    };
    if (document.readyState !== "complete" || document.querySelector("video") || read().player) return "";
    if ([...document.querySelectorAll("button[aria-label*='play' i],.plyr,.video-js,.jwplayer")].some((el) => !aside(el))) return "";
    const frames = [...document.querySelectorAll("iframe,embed,object")].filter(large);
    if (frames.some((el) => !viewer(el))) return "";
    if (frames.length || isDocument(location.href)) return "documento";
    const root = document.querySelector("main,[role=main],article") || document.body;
    if ([...root.querySelectorAll("a[href]")].some((a) => !aside(a) && isDocument(a.getAttribute("href")))) return "texto";
    const blocks = [...root.querySelectorAll("p,li,pre,blockquote,td")].filter((el) => !aside(el) && !el.closest("a,button") && !el.querySelector("a,button,p,li,pre,blockquote,td"));
    return blocks.reduce((n, el) => n + clean(el.innerText).length, 0) >= 200 ? "texto" : "";
  }

  // Cartões de um catálogo: links do conteúdo com um título, do endereço mais comum (/jornada/...). Menus não contam.
  // Sem começo em comum (/curso-online-react, /curso-online-java), valem os links com a mesma aparência.
  function cards() {
    const biggest = (list, key) => {
      const groups = new Map();
      for (const c of list) groups.set(key(c), (groups.get(key(c)) || []).concat(c));
      return [...groups.values()].sort((a, b) => b.length - a.length)[0] || [];
    };
    const collect = (nameOf) => {
      const seen = new Set(), list = [];
      for (const a of (document.querySelector("main") || document.body).querySelectorAll("a[href]")) {
        const href = sameSite(a.getAttribute("href"));
        if (!href || href === location.origin + location.pathname + location.search || a.closest("header,nav,aside,footer")) continue;
        const nome = nameOf(a);
        if (!nome || seen.has(href)) continue;
        seen.add(href);
        list.push({ nome, link: href, look: look(a) });
      }
      const byPath = biggest(list, (c) => new URL(c.link).pathname.split("/")[1]), byLook = biggest(list, (c) => c.look);
      return byPath.length >= 3 || byPath.length >= byLook.length ? byPath : byLook;
    };
    let found = collect((a) => { const h = a.querySelector("h1,h2,h3,h4,h5,h6,[role=heading]") || a.closest("h1,h2,h3,h4,h5,h6"); return h && clean(h.innerText || h.textContent); });
    if (!found.length) {
      found = collect((a) => (a.children.length ? titleOf(a) : "")); // título fora de um h2/h3
      if (found.length < 3) found = [];
    }
    return found.map(({ nome, link }) => ({ nome, link }));
  }
  // Sobe um pouco e volta ao fim: parado no fim, o carregamento de mais cartões não dispara de novo.
  async function scroll() {
    const links = (document.querySelector("main") || document.body).querySelectorAll("a[href]");
    const middle = links[Math.floor(links.length / 2)], last = links[links.length - 1];
    if (middle) middle.scrollIntoView({ block: "center" });
    await new Promise((r) => setTimeout(r, 150));
    if (last) last.scrollIntoView({ block: "end" });
    // Quem rola pode ser um elemento da página (na Rocketseat, o <main>), e o que carrega mais fica depois do último cartão.
    for (let box = last && last.parentElement; box; box = box.parentElement)
      if (box.scrollHeight > box.clientHeight && /auto|scroll/.test(getComputedStyle(box).overflowY)) box.scrollTop = box.scrollHeight;
    window.scrollTo(0, document.documentElement.scrollHeight);
  }
  // Aulas de cada seção da visão geral de uma trilha. O cadeado não importa: só o título e a duração são lidos.
  function tracks() {
    const lessons = (box) => {
      const found = [], rows = new Set();
      for (const el of box.querySelectorAll("*")) {
        if (el.children.length || !DURATION.test((el.textContent || "").trim())) continue;
        let row = el.parentElement;
        while (row && row !== box && !/[A-Za-zÀ-ÿ0-9]/.test((row.innerText || "").replace(INLINE_DURATION, ""))) row = row.parentElement;
        if (!row || row === box || rows.has(row)) continue;
        rows.add(row);
        found.push({ titulo: rowTitle(row), duracao: rowDuration(row) });
      }
      // Há aulas sem duração: nelas vale cada botão ou link com o título.
      const items = [...box.querySelectorAll("button, a[href]")].filter((el) => el.querySelector("[title]"))
        .map((el) => ({ titulo: clean(el.querySelector("[title]").getAttribute("title")), duracao: rowDuration(el) })).filter((l) => l.titulo);
      const timed = found.filter((l) => l.titulo);
      return items.length > timed.length ? items : timed;
    };
    const list = [];
    for (const toggle of sectionToggles(true)) {
      const box = document.getElementById(toggle.getAttribute("aria-controls") || "");
      const nome = clean(String(toggle.innerText || "").split("\n").map((t) => t.trim()).find((t) => /[A-Za-zÀ-ÿ]{2}/.test(t) && !/^\d+\s+\S+$/.test(t)));
      const aulas = box ? lessons(box) : [];
      const anunciadas = parseInt((String(toggle.innerText || "").match(SECTION) || ["0"])[0], 10);
      list.push({ nome, rotulo: clean(toggle.innerText), aulas, anunciadas });
    }
    return list;
  }

  // ---- Qualquer plataforma: módulos e aulas de uma página de curso, só para ler nomes ----

  const LOOSE_TIME = /^(?:(?:\d{1,3}:)?\d{1,3}:\d{2}|(?=\d)(?:\d{1,2}\s*(?:h|hrs?|horas?|hours?)\s*(?:e\s*)?)?(?:\d{1,3}\s*(?:m|mins?|minutos?|minutes?)\.?\s*(?:e\s*)?)?(?:\d{1,2}\s*(?:s|segs?|secs?|segundos?|seconds?)\.?)?)$/i;
  const HOURS = /^\d+\s*(?:h|hrs?|horas?|hours?)\.?$/i;
  const COUNT = /(?<![\d.,])(\d+)\s+(aulas?|li[cç][oõ]es|li[cç][aã]o|lessons?|lectures?|v[ií]deos?|clases?|lecciones|epis[oó]dios?|episodes?|cap[ií]tulos?|t[oó]picos?|atividades?|itens|items)(?![a-zà-ÿ])/i;
  const COURSE_WORDS = /m[oó]dulo|module|se[cç][aã]o|section|cap[ií]tulo|chapter|unidade|unit|semana|week|aulas?\b|lesson|conte[uú]do|content|curr[ií]cul|ementa|grade|syllabus|programa|temario|playlist|vai estudar|estructura|lecciones/i;
  // Rótulos ao lado do título: tipo de conteúdo, número da aula, selo e botão.
  const LABEL = /^(h|hrs?|horas?|hours?|mins?|minutos?|minutes?|segs?|segundos?|seconds?|v[ií]deos?|aula|lesson|lecture|leitura|reading|artigo|article|texto|text|quiz|exerc[ií]cios?|preview|pr[eé]via|visualizar|assistir|play|gr[aá]tis|gratuit[oa]|free|novo|new|bloquead[oa]|locked|conclu[ií]d[oa]|completed?|dura[cç][aã]o:?|duration:?|mostrar|ver|expandir|recolher|abrir|fechar|expand|collapse|show|hide|more|less|mais|menos|tudo|all)(\s+(mais|more|tudo|all|m[oó]dulo|aulas?))?$/i;
  const PAGE_CHROME = "header,nav,footer,[role=navigation],[role=menu],[role=menubar],[role=dialog]";

  /** "12min", "1h 5m" ou "7:05" em HH:MM:SS; vazio se não for uma duração. */
  function clock(text) {
    const t = String(text || "").replace(/^[\s(•·|-]+|[\s)•·|-]+$/g, "").replace(/^(?:v[ií]deo|aula|dura[cç][aã]o|duration)\s*[:•·-]*\s*/i, "").replace(/(\d:\d{2})\s*(?:h|min|m)\.?$/i, "$1");
    // Só horas cheias ("44 horas") é o tempo de um curso ou de um módulo, não de uma aula.
    if (!t || !LOOSE_TIME.test(t) || HOURS.test(t)) return "";
    let seconds;
    if (t.includes(":")) seconds = t.split(":").reduce((n, v) => n * 60 + Number(v), 0);
    else {
      const unit = (re) => Number((t.match(re) || [0, 0])[1]);
      seconds = unit(/(\d+)\s*h/i) * 3600 + unit(/(\d+)\s*m/i) * 60 + unit(/(\d+)\s*s/i);
    }
    return seconds > 0 ? [seconds / 3600, seconds / 60 % 60, seconds % 60].map((v) => String(Math.floor(v)).padStart(2, "0")).join(":") : "";
  }

  /** Textos de um elemento, um por linha, mesmo com o módulo fechado (sem layout, innerText junta tudo). */
  function lines(el) {
    const out = [];
    const walker = document.createTreeWalker(el, NodeFilter.SHOW_TEXT);
    for (let n = walker.nextNode(); n; n = walker.nextNode()) {
      if (n.parentElement.closest("script,style,template,noscript,svg")) continue;
      const text = clean(n.nodeValue);
      if (!text) continue;
      // O React parte "00:35 min" em vários textos seguidos do mesmo elemento.
      let before = n.previousSibling;
      while (before && (before.nodeType === Node.COMMENT_NODE || (before.nodeType === Node.TEXT_NODE && !before.nodeValue.trim()))) before = before.previousSibling;
      const last = out[out.length - 1];
      if (before && before.nodeType === Node.TEXT_NODE && last && last.el === n.parentElement) last.text = clean(last.text + " " + text);
      else out.push({ text, el: n.parentElement });
    }
    return out;
  }
  const isTitle = (t) => /[A-Za-zÀ-ÿ]{2}|^\w{1,4}[#+]*$/.test(t) && !/^\d+[.)]?$/.test(t) && !clock(t) && !HOURS.test(t) && !LABEL.test(t) && !/^(aula|lesson|lecture|m[oó]dulo)\s*\d+\s*[:.-]?$/i.test(t) && !/^[\d\s]*$/.test(t.replace(COUNT, ""));
  const INLINE = /^(B|I|EM|STRONG|CODE|MARK)$/;
  /** O título da linha, com o texto partido em vários elementos juntado de novo ("Usando <b>map</b>"). */
  function titleOf(el) {
    const cut = [el, ...el.querySelectorAll("[title]")].map((n) => clean(n.getAttribute("title"))).find((t) => t && isTitle(t));
    const all = lines(el), first = all.find((l) => isTitle(l.text));
    if (!first) return cut || clean((all.find((l) => /[A-Za-zÀ-ÿ]{2}/.test(l.text) && !clock(l.text)) || {}).text);
    let box = first.el;
    while (box !== el && INLINE.test(box.tagName) && lines(box.parentElement).every((l) => !clock(l.text) && !LABEL.test(l.text))) box = box.parentElement;
    const whole = clean(lines(box).filter((l) => (l.el === box || INLINE.test(l.el.tagName)) && !clock(l.text) && !LABEL.test(l.text)).map((l) => l.text).join(" ")) || first.text;
    // "Título 12:30" no mesmo texto.
    const title = whole.replace(/\s*[(•·|-]?\s*\d{1,2}:\d{2}(?::\d{2})?\)?$/, "").trim() || whole;
    return cut && norm(cut).startsWith(norm(title.replace(/(…|\.{3})$/, ""))) ? cut : title;
  }
  function timeOf(el) {
    for (const l of lines(el)) {
      const t = clock(l.text) || clock((l.text.match(/\s[(•·|-]?\s*(\d{1,2}:\d{2}(?::\d{2})?)\)?$/) || [])[1]);
      if (t) return t;
    }
    return "";
  }
  const skipped = (el) => !!el.closest(PAGE_CHROME);
  const inOrder = (a, b) => (a === b ? 0 : a.compareDocumentPosition(b) & Node.DOCUMENT_POSITION_FOLLOWING ? -1 : 1);
  const look = (el) => el.tagName + "." + String(el.getAttribute("class") || "").split(/\s+/).filter((c) => !/active|open|current|selected|first|last|\d/i.test(c)).sort().join(".");

  /** Linhas com duração dentro de box: o menor bloco que tem a duração e um título. */
  function timedRows(box, except) {
    const rows = [];
    for (const l of lines(box)) {
      if (!clock(l.text) || (except && except.some((e) => e.contains(l.el))) || skipped(l.el)) continue;
      let row = l.el;
      while (row && row !== box && !lines(row).some((x) => isTitle(x.text))) row = row.parentElement;
      if (row && row !== box && !rows.includes(row)) rows.push(row);
    }
    // Um bloco que contém outro é o cabeçalho do módulo com o tempo total, não uma aula.
    return rows.filter((r) => !rows.some((o) => o !== r && r.contains(o)));
  }

  /** Aulas dentro do painel de um módulo. Sem duração, vale cada item da lista. */
  function lessonsIn(box, except, everything = false) {
    // Módulo separado por tipo ("20 vídeos", "1 leitura", "2 testes"): só os vídeos têm arquivo para casar.
    const kinds = [...box.querySelectorAll("h3,h4,h5,h6")].filter((h) => /^\d+\s+\S/.test(clean(h.textContent)));
    const videos = kinds.find((h) => /^\d+\s+v[ií]deos?\b/i.test(clean(h.textContent)));
    if (videos && kinds.length > 1 && !everything) {
      let part = videos;
      while (part.parentElement !== box && !kinds.some((h) => h !== videos && part.parentElement.contains(h))) part = part.parentElement;
      if (part === videos) part = videos.nextElementSibling || videos;
      if (part.querySelector("li,a,button")) return lessonsIn(part, except);
    }
    const outside = (el) => !except.some((e) => e.contains(el) || el.contains(e)) && !skipped(el);
    const timed = timedRows(box, except);
    let items = [...box.querySelectorAll("li,[role=listitem],tr")].filter((el) => outside(el) && !el.querySelector("li,[role=listitem],tr"));
    // Tópicos dentro da descrição de uma aula não são aulas.
    if (timed.length && !timed.every((r) => items.some((i) => i.contains(r) || r.contains(i)))) items = [];
    if (!items.length) items = [...box.querySelectorAll("a[href],button")].filter((el) => outside(el) && !el.parentElement.closest("a[href],button"));
    if (!items.length && !timed.length) {
      const groups = new Map();
      for (const el of box.querySelectorAll("div,span,article")) {
        if (!outside(el) || !lines(el).length) continue;
        const key = look(el);
        groups.set(key, (groups.get(key) || []).concat(el));
      }
      items = [...groups.values()].filter((g) => g.length > 1 && !g.some((a) => g.some((b) => a !== b && a.contains(b)))).sort((a, b) => b.length - a.length)[0] || [];
    }
    const chosen = items.length > timed.length && (!timed.length || timed.every((r) => items.some((i) => i.contains(r) || r.contains(i)))) ? items : timed;
    return chosen.map((el) => ({ titulo: titleOf(el), duracao: timeOf(el) })).filter((l) => l.titulo && isTitle(l.titulo));
  }

  /** O botão com o título (h3) que só existe para ele. */
  const titleBar = (el) => { const h = el.closest("h1,h2,h3,h4,h5,h6,[role=heading]"); return h && h !== el ? h : el; };
  const saved = () => (globalThis.__studioOutline ||= []);
  function togglesOf() {
    let all = [...document.querySelectorAll("summary,[aria-expanded]")].filter((el) => !skipped(el) && !el.closest("form,select") &&
      !/^(menu|listbox|dialog|true)$/.test(el.getAttribute("aria-haspopup") || "") && !/^(INPUT|SELECT)$/.test(el.tagName) && el.getAttribute("role") !== "combobox" &&
      !(el.matches("a[href]") && !/^(#|javascript:)/i.test(el.getAttribute("href"))) && !el.querySelector("[aria-expanded],summary"));
    // Um botão dentro da aula (descrição) não é um módulo; um único bloco em volta de todos os módulos também não.
    const panel = (el) => {
      if (el.tagName === "SUMMARY") return el.parentElement;
      const next = titleBar(el).nextElementSibling;
      return document.getElementById((el.getAttribute("aria-controls") || "").split(" ")[0] || "\0") || (next && next.getAttribute("role") === "region" ? next : null);
    };
    for (let depth = 0; depth < 4; depth++) {
      const outer = all.filter((el) => !all.some((o) => o !== el && panel(o) && panel(o).contains(el)));
      if (outer.length === all.length) break;
      const wrapper = outer.find((o) => panel(o) && all.filter((el) => el !== o && panel(o).contains(el)).length > 1 && !timedRows(panel(o), all).length && outer.length === 1);
      all = wrapper ? all.filter((el) => el !== wrapper) : outer;
      if (!wrapper) break;
    }
    return all.sort(inOrder).slice(0, 500).map((el) => ({ el, panel: panel(el) }));
  }
  function sectionOf(toggle, toggles, id) {
    const others = toggles.filter((t) => t.el !== toggle.el).map((t) => t.el);
    let box = toggle.panel && document.contains(toggle.panel) ? toggle.panel : null, head = toggle.el;
    while (head.parentElement && head.parentElement !== document.body && !others.some((o) => head.parentElement.contains(o)) && !(box && head.parentElement.contains(box)) && !/^(MAIN|ARTICLE|SECTION)$/.test(head.parentElement.tagName)) head = head.parentElement;
    // Título e painel soltos lado a lado, sem um bloco em volta dos dois.
    const bar = titleBar(toggle.el), next = bar.nextElementSibling;
    if (!box && head === bar && next && !others.some((o) => next.contains(o))) box = next;
    if (!box) box = head;
    let nome = titleOf(toggle.el);
    // "Mostrar informações sobre o conteúdo": o nome está no título de fora, de preferência no que também abre e fecha.
    if (/^(mostrar|ver|exibir|ocultar|esconder|show|view|see|hide)\s.*(informa|detalhe|detail|conte[uú]do|content|m[oó]dulo|module|mais|more)/i.test(nome)) {
      const above = [...document.querySelectorAll("h1,h2,h3,h4,h5,h6,[role=heading]")].filter((h) => inOrder(h, toggle.el) < 0 && isTitle(titleOf(h)));
      const outer = above.filter((h) => h.closest("[aria-expanded],summary") || h.querySelector("[aria-expanded]")).pop() || above.pop();
      if (outer) nome = titleOf(outer);
    }
    if (!nome || !isTitle(nome)) nome = titleOf([...head.querySelectorAll("h1,h2,h3,h4,h5,h6,[role=heading]")][0] || head);
    const text = lines(head.contains(box) ? toggle.el : head).map((l) => l.text).join(" ") || "";
    const aulas = lessonsIn(box, [toggle.el, ...others]);
    return {
      id, nome, aulas, itens: Math.max(aulas.length, lessonsIn(box, [toggle.el, ...others], true).length), // com leituras e testes
      anunciadas: Number((text.match(COUNT) || [0, 0])[1]),
      details: toggle.el.tagName === "SUMMARY",
      aberta: toggle.el.tagName === "SUMMARY" ? !!toggle.el.parentElement.open : toggle.el.getAttribute("aria-expanded") === "true",
    };
  }
  function outline() {
    const toggles = togglesOf(), list = toggles.map((t, i) => sectionOf(t, toggles, i));
    // Perguntas frequentes e filtros também são recolhíveis: precisa haver um sinal de curso.
    const before = [...document.querySelectorAll("h1,h2,h3,h4,[role=heading]")].filter((h) => toggles.length && inOrder(h, toggles[0].el) < 0 && !toggles.some((t) => h.contains(t.el) || t.el.contains(h))).pop();
    globalThis.__studioOutline = toggles;
    // Vários módulos iguais e nenhuma pergunta também servem: nem todo site escreve "módulo" ou quantas aulas são.
    const visual = toggles.map((t) => look(t.el));
    const alike = (i) => { const same = list.filter((_, j) => visual[j] === visual[i]); return same.length > 1 && !same.some((s) => /\?$/.test(s.nome)); };
    return list.map((s, i) => ({ ...s, visual: visual[i], curso: !/\?$/.test(s.nome) && (alike(i) || s.anunciadas > 0 || COURSE_WORDS.test(s.nome) || (!!before && COURSE_WORDS.test(before.innerText || "") )) }));
  }
  function openSection() {
    const toggle = saved()[request.id];
    if (!toggle || !document.contains(toggle.el)) return false;
    toggle.el.scrollIntoView({ block: "center" });
    toggle.el.click();
    return true;
  }
  function openedSection() {
    const toggle = saved()[request.id];
    if (!toggle || !document.contains(toggle.el)) return null;
    const id = (toggle.el.getAttribute("aria-controls") || "").split(" ")[0]; // alguns sites só criam o painel ao abrir
    if (id && document.getElementById(id)) toggle.panel = document.getElementById(id);
    return sectionOf(toggle, saved(), request.id);
  }

  /** "Mostrar mais 12 seções", "Expandir tudo": botões (nunca links) que revelam o resto da lista. */
  function reveal() {
    const buttons = [...document.querySelectorAll("button,[role=button],summary")].filter((el) => {
      const t = clean(el.innerText);
      return t && t.length <= 45 && el.offsetParent && !el.closest("a[href]") && !el.hasAttribute("aria-expanded") && !skipped(el) && !globalThis.__studioRevealed?.has(el) &&
        /^(mostrar|ver|exibir|expandir|abrir|carregar|show|view|see|expand|load|(mais|more)\s+\d+|\+?\s*\d+\s+(mais|more|se[cç][oõ]es|sections))\b/i.test(t) &&
        /\b(mais|more|tud[oa]s?|tod[oa]s|all|restantes)\b/i.test(t) && /se[cç][oõ]es|sections|m[oó]dulos|modules|aulas|lessons|lectures|conte[uú]do|curr[ií]cul|tudo|all\b/i.test(t);
    });
    if (!buttons.length) return false;
    (globalThis.__studioRevealed ||= new WeakSet()).add(buttons[0]);
    buttons[0].click();
    return true;
  }

  /** Listas (ul/ol) com um título logo antes, sem tempo nem link: cada lista é um módulo. Só vale com um sinal de curso. */
  function titledLists() {
    const groups = new Map();
    for (const list of document.querySelectorAll("ul,ol")) {
      if (skipped(list) || list.querySelector("ul,ol,input,select") || list.parentElement.closest("ul,ol")) continue;
      let box = list;
      for (let i = 0; i < 4 && !box.previousElementSibling && box.parentElement && box.parentElement !== document.body; i++) box = box.parentElement;
      const header = box.previousElementSibling, itens = [...list.children].filter((li) => lines(li).length);
      const nome = header && titleOf(header);
      if (!nome || nome.length > 150 || /\?$/.test(nome) || !itens.length) continue;
      const key = look(list) + "<" + look(header), group = groups.get(key) || [];
      group.push({ nome, itens, botao: header.matches("button,[role=button],label") || !!header.querySelector("button,[role=button]") });
      groups.set(key, group);
    }
    const good = [...groups.values()].filter((g) => {
      const itens = g.flatMap((l) => l.itens);
      const numbered = itens.filter((li) => /^\W*(aula|lesson|clase|epis[oó]dio)\s*\d+/i.test(clean(li.textContent))).length;
      return itens.length >= 3 && (g.some((l) => COURSE_WORDS.test(l.nome)) || numbered * 2 >= itens.length || (g.length > 1 && g.every((l) => l.botao)));
    });
    const best = good.sort((a, b) => b.reduce((n, l) => n + l.itens.length, 0) - a.reduce((n, l) => n + l.itens.length, 0))[0] || [];
    return best.flatMap((l) => l.itens.map((el) => ({ el, modulo: best.length > 1 ? l.nome : "" })));
  }

  /** Listas que não são recolhíveis: linhas com duração ou links de aulas, com o módulo pelo título acima delas. */
  function flat() {
    const root = document.querySelector("main,[role=main]") || document.body;
    const groups = new Map();
    for (const row of timedRows(root === document.body || !timedRows(root).length ? document.body : root)) {
      const key = look(row);
      groups.set(key, (groups.get(key) || []).concat(row));
    }
    let rows = [...groups.values()].sort((a, b) => b.length - a.length)[0] || [], links = false, modules = null;
    if (rows.length < 2) {
      links = true;
      rows = lessonLinks().map((l) => l.a).filter((a) => !skipped(a));
      const lists = titledLists();
      if (lists.length && lists.length >= rows.length) { rows = lists.map((l) => l.el); modules = new Map(lists.map((l) => [l.el, l.modulo])); }
    }
    const set = new Set(rows);
    // O módulo é o último título antes da aula, mesmo com todos os módulos soltos no mesmo bloco.
    const headings = [...document.querySelectorAll("h2,h3,h4,h5,h6,[role=heading],summary")].filter((h) => !skipped(h) && !/^\d+\s+\S+\s*(•|$)/.test(clean(h.textContent)) && !rows.some((r) => r.contains(h) || h.contains(r)) && titleOf(h));
    const above = (el) => { const h = headings.filter((x) => inOrder(x, el) < 0).pop(); return h ? titleOf(h).slice(0, 150) : moduleOf(el, set); };
    const aulas = rows.map((el) => ({ titulo: titleOf(el), duracao: timeOf(el), modulo: modules ? modules.get(el) : above(el) })).filter((l) => l.titulo && isTitle(l.titulo));
    // "Curso X - YouTube": o nome do site sai do título da página.
    const [, page, site] = clean(document.title).match(/^(.*\S)\s+[-|–—•·]\s+([^-|–—•·]+)$/) || [];
    const title = page && norm(location.hostname).replace(/ /g, "").includes(norm(site).replace(/ /g, "")) ? page : clean(document.title);
    return { links: links && !modules, certa: !!modules, aulas, nome: clean(document.querySelector("h1")?.textContent) || title };
  }

  switch (request.mode) {
    case "outline": return outline();
    case "open": return openSection();
    case "opened": return openedSection();
    case "reveal": return reveal();
    case "flat": return flat();
    // A plataforma pede login ou uma verificação ("Um momento..."): quem resolve é a pessoa, na janela.
    case "gate": return /^(just a moment|um momento|un momento|attention required)/i.test(document.title) ? "verificação" : [...document.querySelectorAll("input")].some((i) => i.offsetParent && (i.type === "password" || /username|one-time-code/.test(i.autocomplete))) ? "login" : "";
    case "cards": return cards();
    case "scroll": return scroll();
    case "tracks": return tracks();
    case "click": return click();
    case "sections": return sections();
    case "expand": return expand();
    case "sectionHrefs": return sectionHrefs();
    case "next": return jump(NEXT);
    case "prev": return jump(PREVIOUS);
    case "moduleHrefs": return moduleHrefs();
    case "document": return documentPage();
    case "hrefs": return [...document.querySelectorAll("a[href]")].map((a) => sameSite(a.getAttribute("href"))).filter(Boolean);
    default: return read();
  }
}
