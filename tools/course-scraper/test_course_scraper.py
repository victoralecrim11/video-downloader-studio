"""Testes do course_scraper.py.

python -m unittest tools/course-scraper/test_course_scraper.py   (a partir da raiz do repositório)

Os testes de ponta a ponta sobem dois servidores locais (curso + player em outra origem, que só serve a
playlist com o Referer do player, como a Bunny) e só rodam se o Playwright e um Chromium estiverem
disponíveis (COURSE_SCRAPER_CHROMIUM aponta um executável específico).
"""
from __future__ import annotations

import http.server
import json
import os
import shutil
import sys
import tempfile
import threading
import unittest
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent))
import course_scraper as cs  # noqa: E402


class PureFunctions(unittest.TestCase):
    def test_media_kind(self):
        self.assertEqual(cs.media_kind("https://vz-1.b-cdn.net/abc/playlist.m3u8?token=x"), "hls")
        self.assertEqual(cs.media_kind("https://cdn.x/a/manifest.mpd"), "dash")
        self.assertEqual(cs.media_kind("https://cdn.x/play?id=1", "application/vnd.apple.mpegurl; charset=utf-8"), "hls")
        self.assertIsNone(cs.media_kind("https://cdn.x/seg1.ts", "application/vnd.apple.mpegurl"))
        self.assertIsNone(cs.media_kind("https://cdn.x/video.mp4"))
        self.assertIsNone(cs.media_kind("https://user:pw@cdn.x/a.m3u8"))
        self.assertIsNone(cs.media_kind("blob:https://x/abc"))

    def test_same_media_path(self):
        self.assertTrue(cs.same_media_path("https://a/x/p.m3u8?token=1", "https://a/x/p.m3u8?token=2"))
        self.assertFalse(cs.same_media_path("https://a/x/p.m3u8", "https://a/y/p.m3u8"))

    def test_master_and_drm(self):
        self.assertTrue(cs.is_master_playlist("#EXTM3U\n#EXT-X-STREAM-INF:BANDWIDTH=1\nv.m3u8"))
        self.assertFalse(cs.is_master_playlist("#EXTM3U\n#EXTINF:4,\nseg.ts"))
        self.assertTrue(cs.has_drm('#EXT-X-KEY:METHOD=SAMPLE-AES,URI="skd://x",KEYFORMAT="com.apple.streamingkeydelivery"'))
        self.assertFalse(cs.has_drm('#EXT-X-KEY:METHOD=AES-128,URI="key.bin"'))

    def test_pick_headers(self):
        raw = {"referer": "https://iframe.mediadelivery.net/embed/1/2", "origin": "https://iframe.mediadelivery.net",
               "user-agent": "UA", "authorization": "Bearer x", "accept": "*/*"}
        self.assertEqual(cs.pick_headers(raw, "a=1"), {"Referer": "https://iframe.mediadelivery.net/embed/1/2",
                                                       "Origin": "https://iframe.mediadelivery.net", "User-Agent": "UA", "Cookie": "a=1"})
        self.assertEqual(cs.pick_headers({"referer": "nada", "cookie": "a=1\nb"}), {})

    def test_token_expiry(self):
        self.assertEqual(cs.token_expiry("https://a/p.m3u8?token=x&expires=1798000000").year, 2026)
        self.assertIsNone(cs.token_expiry("https://a/p.m3u8?expires=abc"))

    def test_course_from_title(self):
        self.assertEqual(cs.course_from_title("Aula 1 | Formação Node | Rocketseat"), "Formação Node")
        self.assertEqual(cs.course_from_title("Meu curso"), "Meu curso")

    def test_parse_range(self):
        self.assertEqual(cs.parse_range(None, 3), [0, 1, 2])
        self.assertEqual(cs.parse_range("1-2,5,7-", 8), [0, 1, 4, 6, 7])
        self.assertEqual(cs.parse_range("-2", 5), [0, 1])
        with self.assertRaises(ValueError):
            cs.parse_range("a-b", 5)

    def test_build_manifest_skips_missing_urls_and_keeps_order(self):
        m = cs.build_manifest("C", [
            {"ordem": 1, "titulo": "A", "url": "https://x/1.m3u8", "tipo": "hls", "modulo": "M1", "cabecalhos": {"Referer": "https://p/"}},
            {"ordem": 2, "titulo": "B", "erro": "x"},
            {"ordem": 3, "titulo": "C", "url": "https://x/3.m3u8", "tipo": "hls", "expira": "2026"},
        ], "mkv")
        self.assertEqual([a["ordem"] for a in m["aulas"]], [1, 3])
        self.assertEqual(m["formato"], "mkv")
        self.assertNotIn("expira", m["aulas"][1])
        self.assertEqual(m["aulas"][0]["cabecalhos"], {"Referer": "https://p/"})


# ---------------------------------------------------------------- ponta a ponta com servidores locais

COURSE_HTML = """<!doctype html><html><head><title>Aula | Curso de Teste | Escola</title></head><body>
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
</script></body></html>"""

EMBED_HTML = """<!doctype html><html><body><video></video><script>
fetch("/v/N/playlist.m3u8?token=t&expires=1798000000").then(r => r.text()).then(() => fetch("/v/N/720p/video.m3u8?token=t"));
</script></body></html>"""


def make_server(handler_factory):
    server = http.server.ThreadingHTTPServer(("127.0.0.1", 0), handler_factory)
    threading.Thread(target=server.serve_forever, daemon=True).start()
    return server


def find_chromium() -> str | None:
    env = os.environ.get("COURSE_SCRAPER_CHROMIUM")
    if env:
        return env
    for candidate in ("/opt/pw-browsers/chromium-1243/chrome-linux64/chrome",):
        if os.path.exists(candidate):
            return candidate
    return None


class EndToEnd(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        try:
            import playwright.sync_api  # noqa: F401
        except ImportError:
            raise unittest.SkipTest("Playwright não instalado")
        cls.chromium = find_chromium()
        cls.player_hits = []
        test = cls

        class Player(http.server.BaseHTTPRequestHandler):
            def log_message(self, *a):
                pass

            def do_GET(self):
                parts = self.path.split("?")[0].split("/")
                if self.path.startswith("/embed/"):
                    body, ctype = EMBED_HTML.replace("N", parts[2]).encode(), "text/html"
                elif self.path.startswith("/v/"):
                    # Como a Bunny: sem o Referer do próprio player, 403.
                    if not (self.headers.get("Referer") or "").startswith(test.player_origin + "/embed/"):
                        self.send_response(403); self.end_headers(); return
                    test.player_hits.append(self.path)
                    body = (b"#EXTM3U\n#EXT-X-STREAM-INF:BANDWIDTH=1000\n720p/video.m3u8\n" if self.path.split("?")[0].endswith("playlist.m3u8")
                            else b"#EXTM3U\n#EXTINF:4,\nseg0.ts\n#EXT-X-ENDLIST\n")
                    ctype = "application/vnd.apple.mpegurl"
                else:
                    self.send_response(404); self.end_headers(); return
                self.send_response(200)
                self.send_header("Content-Type", ctype)
                self.send_header("Cache-Control", "max-age=3600")
                self.end_headers()
                self.wfile.write(body)

        class Course(http.server.BaseHTTPRequestHandler):
            def log_message(self, *a):
                pass

            def do_GET(self):
                body = COURSE_HTML.replace("PLAYER", test.player_origin).encode()
                self.send_response(200)
                self.send_header("Content-Type", "text/html; charset=utf-8")
                self.send_header("Set-Cookie", "sessao=abc; Path=/")
                self.end_headers()
                self.wfile.write(body)

        cls.player = make_server(Player)
        # Outra origem: localhost x 127.0.0.1.
        cls.player_origin = f"http://localhost:{cls.player.server_address[1]}"
        cls.course = make_server(Course)
        cls.course_url = f"http://127.0.0.1:{cls.course.server_address[1]}/curso/aula/1"
        cls.tmp = tempfile.mkdtemp()

    @classmethod
    def tearDownClass(cls):
        for s in (cls.player, cls.course):
            s.shutdown()
        shutil.rmtree(cls.tmp, ignore_errors=True)

    def base_args(self, *extra):
        args = [self.course_url, "--navegador", "chromium", "--headless", "--perfil", os.path.join(self.tmp, "perfil"),
                "--tempo", "8", "--pausa", "0.2"]
        if self.chromium:
            args += ["--executavel", self.chromium]
        return args + list(extra)

    def test_captures_each_lesson_with_player_headers(self):
        out = os.path.join(self.tmp, "curso.json")
        code = cs.main(self.base_args("--saida", out))
        self.assertEqual(code, 0)
        manifest = json.loads(Path(out).read_text(encoding="utf-8"))
        self.assertEqual(manifest["curso"], "Curso de Teste")
        aulas = manifest["aulas"]
        self.assertEqual([a["ordem"] for a in aulas], [1, 2, 4])  # a 3 está bloqueada
        self.assertEqual([a["titulo"] for a in aulas], ["Boas-vindas", "Instalando o ambiente", "Primeiro projeto"])
        self.assertEqual([a["modulo"] for a in aulas], ["Módulo 1 - Fundamentos", "Módulo 1 - Fundamentos", "Módulo 2 - Prática"])
        self.assertEqual(aulas[2]["duracao"], "01:02:03")
        for n, a in zip([1, 2, 4], aulas):
            self.assertTrue(a["url"].startswith(f"{self.player_origin}/v/{n}/playlist.m3u8"), a["url"])  # mestre, não a 720p
            self.assertEqual(a["tipo"], "hls")
            self.assertEqual(a["cabecalhos"]["Referer"], f"{self.player_origin}/embed/{n}")
            self.assertIn("User-Agent", a["cabecalhos"])

    def test_range_and_list_only(self):
        out = os.path.join(self.tmp, "parcial.json")
        self.assertEqual(cs.main(self.base_args("--aulas", "4", "--saida", out, "--curso", "X")), 0)
        manifest = json.loads(Path(out).read_text(encoding="utf-8"))
        self.assertEqual([(a["ordem"], a["titulo"]) for a in manifest["aulas"]], [(4, "Primeiro projeto")])
        self.assertEqual(cs.main(self.base_args("--somente-lista")), 0)


if __name__ == "__main__":
    unittest.main()
