// Injected by course-scraper.js into the course page. Self-contained: evaluated as `(fn)(request)`.
// request.mode = "read"  -> returns the lesson list shown on screen (rows with a duration, or lesson links).
// request.mode = "click" -> clicks the lesson row whose title matches request.title (lists without links).
// request.mode = "sections" / "expand" -> collapsible sections ("API Gateway 24 aulas") and opening one by label.
// request.mode = "sectionHrefs" -> same-site links inside the section with that label (course contents page).
// request.mode = "next" -> same-site link "Próximo conteúdo - módulo" (courses split into several pages).
// request.mode = "cards"  -> course/track cards of a catalog page ({ nome, link }).
// request.mode = "scroll" -> scrolls a catalog that loads more cards near the end.
// request.mode = "tracks" -> lessons of a track overview page, one list per section, including locked lessons.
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
      for (const h of node.querySelectorAll(headingSelector)) {
        if (h.contains(anchor) || anchor.contains(h)) continue;
        if ([...rowSet].some((r) => r.contains(h) || h.contains(r))) continue;
        if (!(h.compareDocumentPosition(anchor) & Node.DOCUMENT_POSITION_FOLLOWING)) continue;
        const first = String(h.innerText || h.textContent || "").split("\n").map((t) => t.trim())
          .find((t) => /[A-Za-zÀ-ÿ]{2}/.test(t) && !/^\d+\s+aulas?\b/i.test(t));
        const text = clean(String(first || "").replace(INLINE_DURATION, ""));
        if (text) return text.slice(0, 150);
      }
    }
    return "";
  }

  function lessonLinks() {
    let anchors;
    try {
      anchors = request.lessonSelector
        ? [...document.querySelectorAll(request.lessonSelector)].map((n) => (n.matches("a[href]") ? n : n.querySelector("a[href]"))).filter(Boolean)
        : [...document.querySelectorAll("a[href]")];
    } catch { throw Error("Seletor CSS das aulas inválido."); }
    const unique = [];
    const seen = new Set();
    for (const a of anchors) {
      const href = sameSite(a.getAttribute("href"));
      if (!href || seen.has(href.split("?")[0])) continue;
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
    const best = [...groups.values()].sort((a, b) => b.length - a.length)[0] || [];
    return best.length >= 3 ? best.slice(0, MAX) : [];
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
        /mediadelivery\.net|b-cdn\.net|vimeo\.com|youtube(-nocookie)?\.com|pandavideo|wistia|jwplayer|vdocipher|cloudflarestream|mux\.com|vturb|scaleup|spotlightr|kinescope|brightcove|kaltura/i.test(f.getAttribute("src") || "")),
      locked: /desbloquear agora|assine para assistir|conte[uú]do bloqueado/i.test((document.querySelector("main") || document.body).innerText || ""),
      aulas: aulas.map((a, i) => ({ ...a, titulo: a.titulo || "Aula " + (i + 1) })),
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
  function sectionToggles() {
    return [...document.querySelectorAll("[aria-expanded]")].filter((el) => SECTION.test(el.innerText || "") &&
      !el.closest("header,nav") && !el.querySelector("[aria-expanded]"));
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
  // Link "Próximo conteúdo - módulo" / "Próximo módulo" / "Next module" no fim da lista.
  function next() {
    for (const a of document.querySelectorAll("a[href]")) {
      if (!/pr[oó]xim[oa]\s+(conte[uú]do|m[oó]dulo|n[ií]vel|se[cç][aã]o)|next\s+(module|section|chapter)/i.test(a.innerText || "")) continue;
      const href = sameSite(a.getAttribute("href"));
      if (href) return href;
    }
    return "";
  }

  // Cartões de um catálogo: links do conteúdo com um título, do endereço mais comum (/jornada/...). Menus não contam.
  function cards() {
    const groups = new Map(), seen = new Set();
    for (const a of (document.querySelector("main") || document.body).querySelectorAll("a[href]")) {
      const href = sameSite(a.getAttribute("href"));
      if (!href || href === location.origin + location.pathname + location.search || a.closest("header,nav,aside,footer")) continue;
      const heading = a.querySelector("h1,h2,h3,h4,h5,h6,[role=heading]") || a.closest("h1,h2,h3,h4,h5,h6");
      const nome = heading && clean(heading.innerText || heading.textContent);
      if (!nome || seen.has(href)) continue;
      seen.add(href);
      const key = new URL(href).pathname.split("/")[1];
      groups.set(key, (groups.get(key) || []).concat({ nome, link: href }));
    }
    return [...groups.values()].sort((a, b) => b.length - a.length)[0] || [];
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
    for (const toggle of sectionToggles()) {
      const box = document.getElementById(toggle.getAttribute("aria-controls") || "");
      const nome = clean(String(toggle.innerText || "").split("\n").map((t) => t.trim()).find((t) => /[A-Za-zÀ-ÿ]{2}/.test(t) && !/^\d+\s+\S+$/.test(t)));
      const aulas = box ? lessons(box) : [];
      const anunciadas = parseInt((String(toggle.innerText || "").match(SECTION) || ["0"])[0], 10);
      list.push({ nome, rotulo: clean(toggle.innerText), aulas, anunciadas });
    }
    return list;
  }

  switch (request.mode) {
    case "cards": return cards();
    case "scroll": return scroll();
    case "tracks": return tracks();
    case "click": return click();
    case "sections": return sections();
    case "expand": return expand();
    case "sectionHrefs": return sectionHrefs();
    case "next": return next();
    case "hrefs": return [...document.querySelectorAll("a[href]")].map((a) => sameSite(a.getAttribute("href"))).filter(Boolean);
    default: return read();
  }
}
