"""Erros que já chegaram ao usuário e a verificação que impede a volta de cada um, no Windows e no Linux.

Este teste não refaz as verificações: ele garante que elas continuam existindo e sendo executadas nos dois sistemas.
Corrigiu um erro novo? Crie a verificação e acrescente uma linha aqui, com o trecho que a identifica.
"""
import re
import unittest
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
CORE = "tests/CourseDownloader.SmokeTests"  # roda igual no Course Studio CI (Windows) e no Linux preview
WPF = "src/CourseDownloader.Desktop"
LINUX = "src/CourseDownloader.Avalonia"
SCRAPER = "tools/course-scraper/course-scraper.test.js"

# (erro, verificação dos dois sistemas no Core)
SHARED = [
    ("Lista recusada por ter link repetido", "Links repetidos removidos no TXT"),
    ("Janela que não podia ser reduzida", "Small windows scroll instead of cutting controls"),
    ("Aula contada como módulo na captura", "Capture counts modules, not lessons"),
    ("Módulo com número em dobro (02 - 02 - x)", "Capture numbers only the modules that lack a number"),
    ("Pasta Conteúdo criada sem ter sido pedida", "Module becomes a subfolder only when chosen"),
    ("Módulo sumia do JSON ao unir", "Lists from v1.1.61 keep their module"),
    ("Busca de versão parava no limite da API do GitHub", "Update check does not use the GitHub API quota"),
    ("Aviso de versão só aparecia ao abrir", "Update check repeats while the Studio stays open"),
    ("Atualizador do Linux não abria o Ptyxis", "Linux updater opens Konsole, GNOME Terminal, Ptyxis"),
    ("Atualizador do Linux não abria terminal no Mint", "Linux updater opens MATE Terminal"),
    ("Node do NVM não era encontrado", "Desktop finds default NVM tree"),
    ("Velocidade e porcentagem em branco", "N_m3u8DL-RE 0.6.0 sem quebras de linha: progresso em blocos de"),
    ("União recodificava as aulas", "Faixas separadas são juntadas sem recodificar"),
    ("Curso já unido era baixado de novo", "Módulo já unido não pede as aulas de novo"),
    ("JSON não casava aulas com duração em minutos", "show only minutes still match by title"),
    ("Subpastas fora de ordem", "Root folder loads every subfolder as a module, in order"),
    ("Exportar JSON sem o nome do curso", "Export suggests the course name"),
    ("Uma captura apagava o arquivo da outra", "A finished capture removes only its own file"),
    ("OAuth incompleto deixava o Google sem conectar", "Malformed bundled OAuth config is ignored"),
    ("Pacote publicado com OAuth incompleto", "Package with a malformed OAuth config is refused"),
    ("Vídeo acima de 15 minutos recusado", "Unverified channel blocks only long videos"),
    ("Playlist nova recusada antes de aparecer", "New playlist is retried until it appears"),
    ("Parar a live perdia o final", "HLS espera o segmento em andamento depois de parar"),
    ("Live interrompida aparecia como completa", "Live interrompida por 403 explicada"),
    ("Playlist parava em 500 vídeos", "YouTube playlist with 523 videos is accepted"),
    ("Motivo da falha longo demais para a tabela", "Todo motivo conhecido é curto e tem explicação completa"),
    ("Erro 403 e 404 sem explicação", "404 e 410 viram link expirado ou removido"),
    ("Fila esperava o lote inteiro", "Free slot starts next job without waiting for batch"),
    ("Tabela perdida ao fechar", "Reopened table keeps pending lessons, links, modules, headers and local files"),
    ("Trocar a ordem ligava a aula ao arquivo de outra", "Arquivo de uma aula não é oferecido a outra"),
    ("Acentos sumiam no Linux com IBus", "IBus não engole as teclas de acento"),
    ("Janela maior que a tela", "nem a altura mínima passa da tela"),
    ("Atalho de aba fechava o Studio", "Missing tabs are ignored"),
    ("a falha da captura mostrava o rastro interno em vez do motivo", "Capture failure shows the reason, never the internal trace"),
    ("Limite de pedidos do YouTube aparecia como login do vídeo", "Verificação anti-robô não é mostrada como login do vídeo"),
    ("Parar a captura perdia as aulas já capturadas", "Stopping a capture returns the lessons already captured"),
    ("Parar a detecção esvaziava a lista", "Stopping a detection keeps the videos ready to be added"),
    ("Detecção parada só recomeçava do zero", "A stopped detection continues from where it was"),
    ("Site que parava de entregar os vídeos não era explicado", "A paused detection says why and until when"),
    ("Abrir o Studio de novo não mostrava o que já estava aberto", "Opening the program again shows the running Studio"),
    ("Fila inteira falhava quando o YouTube recusava os pedidos", "Fila do YouTube espera depois da recusa"),
]

# (erro, verificação na tela do Windows, verificação na tela do Linux)
SCREENS = [
    ("Links repetidos ao importar", "repeated link kept", "Importação com link repetido falhou."),
    ("Formato da lista ignorado", "format of the list ignored", "Imported download format regression."),
    ("Limite de downloads e Ilimitado", "read as {DownloadLimit()}", "Unlimited concurrency regression."),
    ("Tabela longa sem rolagem", "last of 80 lessons not reachable", "Library vertical scroll regression."),
    ("Tabela perdida ao reabrir", "Library table lost after reopening.", "library table restored after reopening"),
    ("Tabela limpa voltava sozinha", "Clear table regression.", "Clear table restored rows or deleted MP4."),
    ("Studio atrás do navegador ou minimizado após capturar", "Studio not restored after a capture", "Studio not restored after a capture"),
    ("Janela de captura cortada ou desalinhada", "Capture control clipped", "control clipped at"),
    ("Janela de captura maior que a tela", "Capture control outside a low screen", "Dialog larger than a low screen"),
    ("Janela de trilhas desalinhada", "Tracks controls misaligned", "misaligned controls"),
    ("Lista da detecção perdida ao parar", "videos lost when the detection ends", "videos lost when the detection ends"),
    ("Clique duplo em Parar fechava a detecção", "double click on stop discarded the videos", "double click on stop discarded the videos"),
    ("Detecção terminada parecia em andamento e recomeçava", "detection can restart by accident", "detection can restart by accident"),
    ("Detecção interrompida pelo site sem aviso", "interrupted detection not explained", "interrupted detection not explained"),
    ("Detecção interrompida não continuava de onde parou", "interrupted detection did not continue from where it was", "interrupted detection did not continue from where it was"),
    ("Progresso sem acompanhar o download", "Progress binding did not update.", "Progress column does not follow the download."),
    ("Barra geral sem porcentagem", "Overall progress without its figures", "Overall progress without its figures"),
    ("Texto fora do centro na tabela", "is not centered", "Text not centered in the table"),
    ("Tabela branca com a janela bloqueada", "Table without the theme colors", "Table without the theme colors while busy"),
    ("Aviso de versão nova", "Newer version did not show the notice.", "update notice for a version published while open"),
    ("Atalhos de aba", "TabShortcuts(", "browser-style tab shortcuts"),
    ("Curso em subpastas", "folder not offered", "Subfolder course not offered."),
    ("Curso unido baixado de novo", "united course downloaded again.", "resumes and is not downloaded again"),
    ("Curso anterior e caixa marcada ao trocar de pasta", "previous course stayed", "previous course stayed"),
    ("Pasta renomeada sem explicação", "missing folder not explained", "missing folder not explained"),
    ("Tabela perdida ao renomear a pasta", "table lost when the folder was renamed", "table lost when the folder was renamed"),
    ("Nome do curso anterior ao limpar a tabela", "cleared table kept the course name", "cleared table kept the course name"),
    ("Playlist consultada só podia substituir a lista", "playlist replaced the table", "playlist replaced the table"),
    ("Nome do curso sem acentos", "Course name lost accents", "Course name lost accents"),
    ("Nome do curso anterior em lista nova", "previous course name used for a new list", "previous course name used for a new list"),
    ("Fila do YouTube com vídeos da pasta anterior", "old videos stayed", "old videos stayed"),
    ("Janelas do Studio disputando a mesma pasta", "Same folder accepted twice.", "Same folder accepted twice."),
    ("Uma captura por janela", "Extra window does not have its own capture.", "Extra window does not have its own capture."),
    ("Trocar de canal não trocava", "Refreshing playlists did not switch to the selected channel", "Refreshing playlists did not switch to the selected channel"),
    ("Filtro de visibilidade listava tudo", "Playlist list must follow the chosen visibility.", "Playlist list must follow the chosen visibility."),
    ("Playlist recém-criada recusada", "A playlist just created must be accepted once", "A playlist just created must be accepted once"),
    ("Playlist excluída continuava em uso", "A deleted playlist must be replaced by a new one.", "A deleted playlist must be replaced by a new one."),
    ("Botões do YouTube sem resposta", "Silent YouTube button", "Silent YouTube button"),
    ("Nome da playlist sem título no campo", "New playlist field must be identified.", "New playlist field must be identified."),
    ("Vídeos acima de 15 minutos", "Long video option must follow YouTube", "Long video option must follow YouTube"),
    ("Fila escondida em janela baixa", "Upload queue clipped", "compact window regression"),
    ("Conta trocada por outra ao salvar", "Cross-channel refresh token reuse.", "Cross-channel refresh token reuse."),
    ("Falhas sem motivo no total", "Failure notice missing in the download totals.", "Failure notice missing in the download totals."),
    ("Módulos do curso sem aviso na detecção", "missing modules warning", "missing modules warning"),
    ("Motivo da falha cortado na tabela", "Failure reason cut in the table", "Failure reason cut in the table"),
    ("Pausa do YouTube sem horário na tabela", "YouTube pause cut in the table", "YouTube pause cut in the table"),
    ("Falhas voltavam para Aguardando ao verificar a pasta", "failure reason lost after checking the folder", "failure reason lost after checking the folder"),
    ("Aviso de possíveis correspondências por ter só o mesmo número", "only the missing video should be downloaded", "only the missing video should be downloaded"),
    ("Parar a captura não deixava adicionar o que já tinha link", "captured lessons not added to the table", "captured lessons not added to the table"),
    ("Botões vizinhos em degrau", "buttons out of line", "buttons out of line"),
    ("Edição em lote sem exemplo nem contagem de títulos", "Batch titles without an example", "Batch titles without an example"),
    ("Minimizar o Studio minimizava a captura junto", "capture minimized with the Studio", "capture minimized with the Studio"),
    ("Fechar a janela interrompia o trabalho em andamento", "closing the window interrupted the work", "closing the window interrupted the work"),
    ("Baixar sem autorização não avisava no Linux", "Confirme as autorizações antes de iniciar.", "download without authorization not explained"),
]

CAPTURE = [
    "arquivo direto, players incorporados e DRM", "sem trocar vídeos entre aulas nem baixar segmentos",
    "duas capturas ao mesmo tempo", "arquivo de porta que sobrou não conta", "curso em níveis com seções em sanfona e próximo módulo",
    "partindo do meio ou do fim, a lista começa pela primeira aula do curso", "PDF, documentos e aulas de texto ficam de fora, sem virar falha",
    "detecção manual lê os módulos do curso antes de atribuir as aulas", "aulas de cada módulo e atribuição sem chute",
    "aula não vira módulo, seja qual for o endereço das aulas na plataforma",
    "módulos: o cabeçalho de cada grupo de aulas é reconhecido em qualquer formato de página",
    "falha da captura: motivo em português, sem o rastro interno", "visit: página lenta não derruba a captura",
    "parar no meio grava as aulas já capturadas, sem a que pode estar com o vídeo de outra",
    "playlist que demora a responder ou some do navegador ainda mostra as qualidades",
    "a detecção automática não recomeça no fim, dá play sem o mouse e, parada, mantém o que achou",
    "quando a página para de carregar os vídeos, a detecção espera e continua da mesma aula",
    "a detecção que o site interrompe guarda a lista e continua de onde parou",
    "a detecção automática nunca reabre as aulas anteriores e conta o módulo de boas-vindas",
    "Flatpak: acha o navegador instalado e a pasta de dados dele", "Flatpak: abre a janela própria, guarda o login e fecha o navegador",
]


def text(*places):
    files = []
    for place in places:
        path = ROOT / place
        files += [path] if path.is_file() else sorted(p for p in path.glob("*") if p.suffix in (".cs", ".xaml"))
    return "\n".join(f.read_text(encoding="utf-8") for f in files)


class KnownRegressions(unittest.TestCase):
    def check(self, source, marker, error, system):
        with self.subTest(erro=error, sistema=system):
            self.assertIn(marker, source, f"A verificação de \"{error}\" sumiu ({system})")

    def test_shared_rules(self):
        source = text(CORE)
        for error, marker in SHARED:
            self.check(source, marker, error, "Windows e Linux")

    def test_both_screens(self):
        windows, linux = text(WPF), text(LINUX)
        for error, on_windows, on_linux in SCREENS:
            self.check(windows, on_windows, error, "Windows")
            self.check(linux, on_linux, error, "Linux")

    def test_every_smoke_test_file_runs(self):
        program = (ROOT / CORE / "Program.cs").read_text(encoding="utf-8")
        for path in (ROOT / CORE).glob("*Tests.cs"):
            self.assertRegex(program, rf"\b{path.stem}\.Run", f"{path.name} não é executado")

    def test_every_screen_check_is_called(self):
        for folder in (WPF, LINUX):
            source = text(folder)
            for name in set(re.findall(r"(?:void|bool|Task) (Verify\w+)\(", source)):
                self.assertGreater(len(re.findall(rf"\b{name}\b", source)), 1, f"{folder}: {name} existe, mas ninguém chama")

    def test_checks_run_on_both_systems(self):
        workflows = ROOT / ".github/workflows"
        windows = (workflows / "course-studio-ci.yml").read_text(encoding="utf-8")
        linux = (workflows / "course-studio-linux.yml").read_text(encoding="utf-8") + (ROOT / "scripts/publish-linux.sh").read_text(encoding="utf-8")
        capture = (workflows / "course-capture.yml").read_text(encoding="utf-8")
        for system, source, screen in (("Windows", windows, "--verify-import"), ("Linux", linux, "--verify-ui")):
            for command in ("--project tests/CourseDownloader.SmokeTests", screen, "unittest discover -s tests/release"):
                self.assertIn(command, source, f"{system} deixou de rodar {command}")
        for system in ("windows-latest", "ubuntu-latest", "npm test"):
            self.assertIn(system, capture)

    def test_packages_are_checked(self):
        for script in ("publish-linux.sh", "publish-portable.ps1", "publish-single-file.ps1"):
            self.assertIn("--verify-package", (ROOT / "scripts" / script).read_text(encoding="utf-8"), script)
        for entry in (f"{WPF}/App.xaml.cs", f"{LINUX}/Program.cs"):
            self.assertIn("DesktopOAuthConfig.VerifyBundle(", text(entry), entry)

    def test_every_window_can_be_resized(self):
        for system, folder, fixed in (("Windows", WPF, "NoResize"), ("Linux", LINUX, "CanResize=false")):
            source = text(folder)
            self.assertNotIn(fixed, source, f"Janela de tamanho fixo ({system})")
            self.assertGreaterEqual(source.count("WindowResize.Enable("), 6, system)

    def test_star_columns_keep_a_readable_width(self):
        # O nome da aula sumia na janela de detecção quando as colunas vizinhas ficavam largas.
        for file in (ROOT / WPF).glob("*.xaml"):
            for column in re.findall(r'<DataGrid\w*Column [^>]*?Width="[\d.]*\*"[^>]*>', file.read_text(encoding="utf-8-sig")):
                self.assertRegex(column, r'MinWidth="\d{2,}"', f"Coluna sem largura mínima em {file.name}")
        for folder in (WPF, LINUX):
            self.assertIn("column without a readable minimum", text(folder))

    def test_linux_detection_table(self):
        # Linhas antigas ficavam por cima das novas, sem os controles: o DataGrid do Avalonia se perde quando a lista muda no meio com você mexendo nela.
        source = text(LINUX)
        self.assertIn("rows on top of each other", source)
        self.assertIn("row without its controls", source)
        self.assertNotIn("grid.ItemsSource=list.Videos", source)

    def test_capture(self):
        source = text(SCRAPER)
        for marker in CAPTURE:
            self.check(source, marker, marker, "captura")

    def test_capture_does_not_bring_the_browser_forward(self):
        # Cada clique de mouse do Playwright traz a janela do navegador para a frente do programa em uso.
        source = text("tools/course-scraper/course-scraper.js")
        self.assertNotRegex(source, r"\.click\(\{|\.mouse\.|\.tap\(")
        self.assertEqual(source.count("bringToFront()"), 1)

    def test_google_login_finds_flatpak_browsers(self):
        # Com o Chrome só no Flatpak, o login do YouTube dizia que o navegador escolhido não existia.
        source = text("src/Shared/GoogleLogin.cs")
        for place in ("/var/lib/flatpak/exports/bin/", ".local/share/flatpak/exports/bin"):
            self.assertIn(place, source)

    def test_release_does_not_trust_the_status_filter(self):
        # O filtro da API do GitHub deixou de listar builds aprovados, e a versão não foi publicada.
        source = (ROOT / ".github/workflows/prepare-release.yml").read_text(encoding="utf-8")
        self.assertNotIn("status=success", source)
        self.assertIn('select(.status == "completed" and .conclusion == "success")', source)

    def test_engine_flag_that_loses_a_track(self):
        # No N_m3u8DL-RE 0.5.1 a opção perdia a faixa de áudio ou de vídeo e o motor saía com código 0.
        self.assertNotIn('"--concurrent-download', text("src/CourseDownloader.Core"))


if __name__ == "__main__":
    unittest.main()
