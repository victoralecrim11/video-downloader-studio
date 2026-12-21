#!/usr/bin/env python3
"""Captura a lista de aulas de um curso e o link HLS/DASH de cada aula, com Playwright.

Alternativa à extensão Video Downloader Capture: abre um navegador com um perfil próprio (onde você
faz login uma vez) ou se conecta a um Chrome já aberto com --remote-debugging-port, lê a lista de aulas
da tela, abre aula por aula e registra pela rede (inclusive dentro do iframe do player) a playlist de
cada aula com Referer, Origin, User-Agent e Cookie. O resultado é o JSON que o Video Downloader Studio
importa (curso, aulas[] com ordem, titulo, url, modulo, tipo e cabecalhos).

Use somente em cursos que você tem direito de acessar. Conteúdo com DRM não é baixável e é sinalizado.
"""
from __future__ import annotations

import argparse
import json
import re
import sys
import time
import unicodedata
from dataclasses import dataclass, field
from datetime import datetime, timezone
from pathlib import Path
from typing import Any, Callable, Iterable
from urllib.parse import parse_qs, urlsplit

HERE = Path(__file__).resolve().parent
LESSON_LIST_JS = (HERE / "lesson_list.js").read_text(encoding="utf-8")
DEFAULT_PROFILE = Path.home() / ".video-downloader-scraper" / "perfil"
KEPT_HEADERS = ("Referer", "Origin", "User-Agent", "Cookie")
HLS_TYPES = {"application/vnd.apple.mpegurl", "application/x-mpegurl", "audio/mpegurl", "audio/x-mpegurl"}
DASH_TYPES = {"application/dash+xml"}
MEDIA_URL = re.compile(r"\.(m3u8|mpd)(?:$|[?#])", re.IGNORECASE)
DRM_MARKERS = ("SAMPLE-AES", "com.widevine", "com.apple.streamingkeydelivery", "skd://", "com.microsoft.playready",
               "urn:uuid:edef8ba9", "urn:uuid:9a04f079", "cenc:default_KID")
EXPIRY_KEYS = ("expires", "exp", "expiry", "Expires", "token_expires")


# ---------------------------------------------------------------- funções puras (testadas sem navegador)

def media_kind(url: str, content_type: str | None = None) -> str | None:
    """'hls' ou 'dash' pela extensão do caminho ou pelo Content-Type; None para o resto (segmentos etc.)."""
    try:
        parts = urlsplit(url)
    except ValueError:
        return None
    if parts.scheme not in ("http", "https") or parts.username or parts.password:
        return None
    path = parts.path.lower()
    if path.endswith(".m3u8"):
        return "hls"
    if path.endswith(".mpd"):
        return "dash"
    ctype = (content_type or "").split(";")[0].strip().lower()
    if re.search(r"\.(ts|m4s|mp4|m4a|aac|vtt|key|js|css|json|html?|jpe?g|png|gif|svg|webp)$", path):
        return None
    if ctype in HLS_TYPES:
        return "hls"
    if ctype in DASH_TYPES:
        return "dash"
    return None


def same_media_path(a: str, b: str) -> bool:
    """Mesma playlist com token renovado: só a query mudou."""
    x, y = urlsplit(a), urlsplit(b)
    return (x.scheme, x.netloc, x.path) == (y.scheme, y.netloc, y.path)


def is_master_playlist(body: str | None) -> bool:
    return bool(body) and ("#EXT-X-STREAM-INF" in body or "<MPD" in body)


def has_drm(body: str | None) -> bool:
    return bool(body) and any(m.lower() in body.lower() for m in DRM_MARKERS)


def pick_headers(raw: dict[str, str], cookie_fallback: str = "") -> dict[str, str]:
    """Só Referer, Origin, User-Agent e Cookie (o Studio descarta o resto), sem quebras de linha."""
    lower = {k.lower(): v for k, v in (raw or {}).items()}
    out: dict[str, str] = {}
    for name in KEPT_HEADERS:
        value = (lower.get(name.lower()) or "").strip()
        if name == "Cookie" and not value:
            value = cookie_fallback.strip()
        if value and not any(ord(c) < 0x20 or ord(c) == 0x7F for c in value):
            if name in ("Referer", "Origin") and not re.match(r"^https?://", value):
                continue
            out[name] = value[:16384 if name == "Cookie" else 4096]
    return out


def cookie_header(cookies: Iterable[dict[str, Any]]) -> str:
    return "; ".join(f"{c['name']}={c['value']}" for c in cookies if c.get("name"))


def token_expiry(url: str) -> datetime | None:
    """Data de expiração do token quando o link traz expires=<epoch> (Bunny, CloudFront, Akamai etc.)."""
    query = parse_qs(urlsplit(url).query)
    for key in EXPIRY_KEYS:
        for value in query.get(key, []):
            if value.isdigit() and 1_000_000_000 <= int(value) <= 99_999_999_999:
                return datetime.fromtimestamp(int(value), tz=timezone.utc)
    return None


def normalize_title(text: str) -> str:
    text = unicodedata.normalize("NFD", str(text or ""))
    text = "".join(c for c in text if unicodedata.category(c) != "Mn").lower()
    return re.sub(r"[^a-z0-9]+", " ", text).strip()


def course_from_title(title: str) -> str:
    """'Aula 1 | Curso X | Rocketseat' -> 'Curso X' quando há 3+ partes; senão a primeira parte."""
    parts = [p.strip() for p in re.split(r"\s+[|–—-]\s+", title or "") if p.strip()]
    if len(parts) >= 3:
        return parts[-2]
    return parts[0] if parts else ""


def parse_range(spec: str | None, total: int) -> list[int]:
    """'1-5,8,10-' -> índices 0-based. Vazio = todas."""
    if not spec:
        return list(range(total))
    picked: list[int] = []
    for chunk in spec.split(","):
        chunk = chunk.strip()
        if not chunk:
            continue
        m = re.fullmatch(r"(\d+)?\s*-\s*(\d+)?|(\d+)", chunk)
        if not m:
            raise ValueError(f"Intervalo inválido: {chunk!r}. Use, por exemplo, 1-5,8,10-")
        if m.group(3):
            start = end = int(m.group(3))
        else:
            start, end = int(m.group(1) or 1), int(m.group(2) or total)
        for n in range(max(start, 1), min(end, total) + 1):
            if n - 1 not in picked:
                picked.append(n - 1)
    return picked


def build_manifest(course: str, lessons: list[dict[str, Any]], fmt: str | None = None) -> dict[str, Any]:
    """JSON no formato do Studio. Aulas sem link ficam de fora (o Studio exige URL); a ordem original é mantida."""
    aulas = []
    for lesson in lessons:
        if not lesson.get("url"):
            continue
        item: dict[str, Any] = {"ordem": lesson["ordem"], "titulo": lesson["titulo"], "url": lesson["url"]}
        for key in ("duracao", "modulo", "tipo"):
            if lesson.get(key):
                item[key] = lesson[key]
        if lesson.get("cabecalhos"):
            item["cabecalhos"] = lesson["cabecalhos"]
        aulas.append(item)
    manifest: dict[str, Any] = {"curso": course or "Curso", "aulas": aulas}
    if fmt:
        manifest["formato"] = fmt
    return manifest


def safe_file_name(value: str) -> str:
    name = re.sub(r'[\x00-\x1f<>:"/\\|?*]', "_", value or "").strip().rstrip(".")
    return (name or "curso")[:100]


# ---------------------------------------------------------------- captura pela rede

@dataclass
class Candidate:
    url: str
    kind: str
    request: Any
    response: Any = None
    body: str | None = None
    seen_at: float = field(default_factory=time.monotonic)


class NetworkCapture:
    """Ouve as requisições do contexto inteiro (página e iframes de outras origens, como o player Bunny)."""

    def __init__(self, context: Any):
        self.context = context
        self.candidates: list[Candidate] = []
        self.active = False
        context.on("request", self._on_request)
        context.on("response", self._on_response)

    def reset(self) -> None:
        self.candidates = []
        self.active = True

    def stop(self) -> None:
        self.active = False

    def _on_request(self, request: Any) -> None:
        if not self.active:
            return
        kind = media_kind(request.url)
        if kind and not any(c.url == request.url for c in self.candidates):
            self.candidates.append(Candidate(request.url, kind, request))

    def _on_response(self, response: Any) -> None:
        if not self.active:
            return
        url = response.url
        hit = next((c for c in self.candidates if c.url == url), None)
        if hit:
            hit.response = response
            return
        # Playlist sem extensão: decide pelo Content-Type.
        kind = media_kind(url, response.headers.get("content-type"))
        if kind:
            self.candidates.append(Candidate(url, kind, response.request, response))

    def fresh(self, taken: list[str]) -> list[Candidate]:
        return [c for c in self.candidates if not any(same_media_path(c.url, t) for t in taken)]


def read_body(candidate: Candidate) -> str | None:
    if candidate.body is not None:
        return candidate.body
    try:
        if candidate.response is not None and candidate.response.status == 200:
            candidate.body = candidate.response.text()[:2_000_000]
    except Exception:  # corpo indisponível (resposta do cache, iframe fechado, etc.)
        candidate.body = None
    return candidate.body


def choose(candidates: list[Candidate]) -> Candidate | None:
    """Prefere a playlist mestre (todas as qualidades); senão a primeira vista."""
    if not candidates:
        return None
    for c in candidates:
        if is_master_playlist(read_body(c)):
            return c
    for c in candidates:
        path = urlsplit(c.url).path.lower()
        if path.endswith(("/playlist.m3u8", "/master.m3u8", "/manifest.mpd", "/index.m3u8")):
            return c
    return candidates[0]


# ---------------------------------------------------------------- navegador

def log(message: str) -> None:
    print(message, flush=True)


def evaluate_list(page: Any, args: argparse.Namespace, mode: str = "read", **extra: Any) -> Any:
    request = {"mode": mode, "lessonSelector": args.seletor_aulas or "", "moduleSelector": args.seletor_modulos or "", **extra}
    return page.evaluate(LESSON_LIST_JS, request)


def wait_for_list(page: Any, args: argparse.Namespace, timeout: float) -> dict[str, Any]:
    deadline = time.monotonic() + timeout
    last: dict[str, Any] = {}
    while time.monotonic() < deadline:
        try:
            last = evaluate_list(page, args)
            if len(last.get("aulas", [])) >= 2:
                time.sleep(1.0)  # a lista costuma terminar de renderizar logo depois
                return evaluate_list(page, args)
        except Exception as exc:  # navegação em andamento
            if "Seletor CSS" in str(exc):
                raise
        page.wait_for_timeout(1000)
    return last


def expand_modules(page: Any) -> int:
    """Abre seções recolhidas (aria-expanded=false) para que todas as aulas apareçam na tela."""
    return page.evaluate(
        """() => { let n = 0; for (const el of document.querySelectorAll('[aria-expanded="false"]')) {
               if (el.closest('header,nav[aria-label*="menu" i]')) continue; el.click(); n++; } return n; }"""
    )


def try_play(page: Any) -> None:
    """Alguns players só pedem a playlist ao dar play: clica no botão de play dentro dos frames."""
    for frame in page.frames:
        for selector in ("button[aria-label*='play' i]", ".plyr__control--overlaid", ".vjs-big-play-button", "video"):
            try:
                loc = frame.locator(selector).first
                if loc.count() and loc.is_visible():
                    loc.click(timeout=1500)
                    return
            except Exception:
                continue


def open_lesson(page: Any, args: argparse.Namespace, lesson: dict[str, Any], index: int) -> None:
    before_url, before_h1 = page.url, ""
    try:
        before_h1 = page.locator("h1").first.inner_text(timeout=1000)
    except Exception:
        pass
    if lesson.get("link"):
        page.goto(lesson["link"], wait_until="domcontentloaded")
        return
    if not evaluate_list(page, args, "click", title=lesson["titulo"], index=index):
        raise RuntimeError("não encontrei a linha da aula na lista para clicar")
    deadline = time.monotonic() + 10
    while time.monotonic() < deadline:
        page.wait_for_timeout(300)
        try:
            h1 = page.locator("h1").first.inner_text(timeout=500)
        except Exception:
            h1 = ""
        if page.url != before_url or (h1 and h1 != before_h1):
            return


def wait_for_playlist(page: Any, capture: NetworkCapture, args: argparse.Namespace, taken: list[str]) -> bool:
    deadline = time.monotonic() + args.tempo
    played = False
    first_seen: float | None = None
    while time.monotonic() < deadline:
        page.wait_for_timeout(250)
        fresh = capture.fresh(taken)
        if fresh and first_seen is None:
            first_seen = time.monotonic()
        # Espera um pouco depois da 1ª playlist para a mestre (se vier depois) entrar também.
        if first_seen is not None and (time.monotonic() - first_seen > 2.0 or any(is_master_playlist(read_body(c)) for c in fresh)):
            return True
        if not played and time.monotonic() > deadline - args.tempo / 2:
            try_play(page)
            played = True
    return bool(capture.fresh(taken))


def capture_lesson(page: Any, capture: NetworkCapture, args: argparse.Namespace, lesson: dict[str, Any],
                   index: int, taken: list[str]) -> dict[str, Any]:
    capture.reset()
    open_lesson(page, args, lesson, index)
    for attempt in range(2):
        if attempt:
            try:
                if evaluate_list(page, args).get("locked"):
                    break
            except Exception:
                pass
            # A aula já estava aberta (ou o player não recarregou): recarrega a página uma vez.
            page.reload(wait_until="domcontentloaded")
        if wait_for_playlist(page, capture, args, taken):
            break
    capture.stop()
    result = dict(lesson)
    try:
        heading = page.locator("h1").first.inner_text(timeout=1000).strip()
    except Exception:
        heading = ""
    if args.titulo_da_pagina and heading:
        result["titulo"] = heading[:250]
    chosen = choose(capture.fresh(taken))
    if not chosen:
        locked = False
        try:
            locked = evaluate_list(page, args).get("locked", False)
        except Exception:
            pass
        result["erro"] = "aula bloqueada (sem acesso)" if locked else "nenhuma playlist HLS/DASH apareceu na rede"
        return result
    headers = {}
    try:
        headers = chosen.request.all_headers()
    except Exception:
        headers = chosen.request.headers
    cookies = cookie_header(capture.context.cookies([chosen.url]))
    result.update(url=chosen.url, tipo=chosen.kind, cabecalhos=pick_headers(headers, cookies))
    if has_drm(read_body(chosen)):
        result["aviso"] = "a playlist indica DRM; o download provavelmente não vai funcionar"
    expiry = token_expiry(chosen.url)
    if expiry:
        result["expira"] = expiry.isoformat()
    # Todas as playlists desta aula (mestre e qualidades) ficam reservadas para não irem para a próxima.
    taken.extend(c.url for c in capture.fresh(taken))
    return result


def launch(playwright: Any, args: argparse.Namespace) -> tuple[Any, Any, Callable[[], None]]:
    if args.cdp:
        browser = playwright.chromium.connect_over_cdp(args.cdp)
        context = browser.contexts[0] if browser.contexts else browser.new_context()
        page = context.new_page()
        return context, page, lambda: page.close()
    profile = Path(args.perfil).expanduser()
    profile.mkdir(parents=True, exist_ok=True)
    options: dict[str, Any] = {
        "headless": args.headless,
        "viewport": None,
        "args": ["--autoplay-policy=no-user-gesture-required", "--mute-audio"],
    }
    if args.navegador != "chromium":
        options["channel"] = args.navegador
    if args.executavel:
        options["executable_path"] = args.executavel
    context = playwright.chromium.launch_persistent_context(str(profile), **options)
    # Com interceptação ativa o Chromium não usa o cache HTTP: as playlists voltam 200, nunca 304.
    context.route(MEDIA_URL, lambda route: route.continue_())
    page = context.pages[0] if context.pages else context.new_page()
    return context, page, context.close


def run(args: argparse.Namespace) -> int:
    try:
        from playwright.sync_api import sync_playwright
    except ImportError:
        log("Playwright não está instalado. Rode: pip install -r requirements.txt  e depois  playwright install chromium")
        return 2

    with sync_playwright() as p:
        context, page, close = launch(p, args)
        try:
            capture = NetworkCapture(context)
            if args.cdp:
                context.route(MEDIA_URL, lambda route: route.continue_())
            log(f"Abrindo {args.url}")
            page.goto(args.url, wait_until="domcontentloaded")
            list_timeout = args.tempo_lista
            if args.login:
                list_timeout = max(list_timeout, 900)
                log("Faça login e abra uma aula do curso, com a lista de aulas visível, na janela do navegador."
                    " A captura começa sozinha quando a lista aparecer (espera até 15 min).")
            if args.expandir_modulos:
                log(f"Seções abertas: {expand_modules(page)}")
                page.wait_for_timeout(1500)
            listing = wait_for_list(page, args, list_timeout)
            lessons = listing.get("aulas", [])
            if not lessons:
                log("Não encontrei a lista de aulas na tela. Abra uma aula com a lista lateral visível (use --login),"
                    " ou informe --seletor-aulas com o seletor CSS das aulas.")
                return 3
            course = args.curso or course_from_title(listing.get("title", "")) or "Curso"
            log(f"Curso: {course} | {len(lessons)} aulas encontradas ({listing.get('source')})")
            for i, lesson in enumerate(lessons, 1):
                lesson["ordem"] = i
            if args.somente_lista:
                for lesson in lessons:
                    log(f"{lesson['ordem']:03d}  {lesson.get('modulo') or '-':30.30}  {lesson.get('duracao') or '':>8}  {lesson['titulo']}")
                return 0

            picked = parse_range(args.aulas, len(lessons))
            results: list[dict[str, Any]] = []
            taken: list[str] = []
            for n, idx in enumerate(picked, 1):
                lesson = lessons[idx]
                try:
                    result = capture_lesson(page, capture, args, lesson, idx, taken)
                except Exception as exc:
                    result = {**lesson, "erro": str(exc).splitlines()[0][:200]}
                results.append(result)
                status = f"OK {result['tipo'].upper()}" if result.get("url") else f"FALHOU: {result.get('erro')}"
                extra = f" ({result['aviso']})" if result.get("aviso") else ""
                log(f"[{n}/{len(picked)}] {lesson['ordem']:03d} {lesson['titulo'][:70]} -> {status}{extra}")
                page.wait_for_timeout(int(args.pausa * 1000))

            manifest = build_manifest(course, results, args.formato)
            out = Path(args.saida) if args.saida else Path.cwd() / f"{safe_file_name(course)}.json"
            out.write_text(json.dumps(manifest, ensure_ascii=False, indent=2), encoding="utf-8")
            ok = len(manifest["aulas"])
            log(f"\n{ok} de {len(picked)} aulas com link. JSON salvo em: {out}")
            failed = [r for r in results if not r.get("url")]
            if failed:
                log("Sem link: " + ", ".join(f"{r['ordem']:03d}" for r in failed) + "  (rode de novo com --aulas para tentar só essas)")
            expiries = sorted(r["expira"] for r in results if r.get("expira"))
            if expiries:
                log(f"Os links expiram a partir de {expiries[0]} (UTC). Importe no Studio e baixe antes disso.")
            log("O arquivo contém cookies da sua sessão: não compartilhe e apague depois de importar.")
            return 0 if ok else 4
        finally:
            close()


def parse_args(argv: list[str] | None = None) -> argparse.Namespace:
    ap = argparse.ArgumentParser(description="Captura a lista de aulas e os links HLS/DASH de um curso e gera o JSON do Video Downloader Studio.")
    ap.add_argument("url", help="Página de uma aula do curso, com a lista de aulas visível")
    ap.add_argument("--curso", help="Nome do curso no JSON (padrão: tirado do título da página)")
    ap.add_argument("--saida", help="Arquivo JSON de saída (padrão: <curso>.json na pasta atual)")
    ap.add_argument("--aulas", help="Quais aulas capturar, pela posição na lista: 1-5,8,10-  (padrão: todas)")
    ap.add_argument("--login", action="store_true", help="Espera (até 15 min) você fazer login e abrir uma aula com a lista visível")
    ap.add_argument("--perfil", default=str(DEFAULT_PROFILE), help=f"Pasta do perfil do navegador (padrão: {DEFAULT_PROFILE})")
    ap.add_argument("--navegador", default="chrome", choices=["chrome", "msedge", "chromium"], help="Navegador instalado a usar (padrão: chrome)")
    ap.add_argument("--executavel", help="Caminho de um Chromium/Chrome específico")
    ap.add_argument("--cdp", help="Conecta a um Chrome já aberto com --remote-debugging-port (ex.: http://127.0.0.1:9222)")
    ap.add_argument("--headless", action="store_true", help="Sem janela (só depois que o login estiver salvo no perfil)")
    ap.add_argument("--tempo", type=float, default=25, help="Segundos de espera pela playlist de cada aula (padrão: 25)")
    ap.add_argument("--tempo-lista", type=float, default=30, help="Segundos de espera pela lista de aulas (padrão: 30)")
    ap.add_argument("--pausa", type=float, default=1.0, help="Pausa entre aulas, em segundos (padrão: 1)")
    ap.add_argument("--seletor-aulas", help="Seletor CSS das aulas, se a lista não for detectada sozinha")
    ap.add_argument("--seletor-modulos", help="Seletor CSS dos títulos de módulo")
    ap.add_argument("--expandir-modulos", action="store_true", help="Abre módulos recolhidos antes de ler a lista")
    ap.add_argument("--titulo-da-pagina", action="store_true", help="Usa o h1 da aula aberta como título, em vez do texto da lista")
    ap.add_argument("--formato", choices=["mp4", "mkv", "webm", "mp3", "m4a", "opus"], help="Formato sugerido ao Studio")
    ap.add_argument("--somente-lista", action="store_true", help="Só mostra a lista de aulas detectada, sem capturar links")
    return ap.parse_args(argv)


def main(argv: list[str] | None = None) -> int:
    if hasattr(sys.stdout, "reconfigure"):
        sys.stdout.reconfigure(encoding="utf-8", errors="replace")
    try:
        return run(parse_args(argv))
    except KeyboardInterrupt:
        log("\nInterrompido.")
        return 130


if __name__ == "__main__":
    sys.exit(main())
