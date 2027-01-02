using System.Formats.Tar;
using System.IO.Compression;
using System.Security.Cryptography;
using CourseDownloader.Core;

internal static class CourseCaptureTests
{
    private static void SavesCourseJson(Action<bool, string> check)
    {
        var root = Directory.CreateTempSubdirectory("course-json-").FullName;
        try
        {
            var headers = new Dictionary<string, string> { ["Referer"] = "https://player.example/", ["Cookie"] = "sessao=segredo" };
            var course = new CourseManifest("Microsserviços: Node", null, [new(1, "Introdução", "https://x/a.m3u8?t=1&u=2", Modulo: "01 - Início") { Cabecalhos = headers }]);
            var path = CourseJson.Save(course, root, direct: false);
            check(path == Path.Combine(root, "Microsserviços_ Node", "Microsserviços_ Node.json"), "Course JSON goes to the course folder, next to the videos");
            var text = File.ReadAllText(path);
            var back = CourseManifest.Import(path);
            check(!text.Contains("segredo") && !text.Contains("player.example") && text.Contains("Introdução") &&
                  back.Curso == course.Curso && back.Aulas is [{ Titulo: "Introdução", Url: "https://x/a.m3u8?t=1&u=2", Modulo: "01 - Início" }],
                "Course JSON has no cookies or headers and imports back");
            var direct = Path.Combine(root, "nova", "pasta");
            check(CourseJson.Save(course, direct, direct: true) == Path.Combine(direct, "Microsserviços_ Node.json"), "Course JSON uses the chosen folder when it is already the course folder");
            check(CourseJson.Save(course with { Aulas = [.. course.Aulas, new(2, "B", "https://x/b.m3u8")] }, root, false) == path && CourseManifest.Import(path).Aulas.Count == 2,
                "A new capture updates the JSON of the same course");
            File.WriteAllText(path, "{\"meu\":\"arquivo\"}");
            check(CourseJson.SuggestedFile("IA para produto - Rocketseat") == "IA para produto - Rocketseat.json" && CourseJson.SuggestedFile("Node: do 0 ao 1?") == "Node_ do 0 ao 1_.json" && CourseJson.SuggestedFile(" ") == "curso.json",
                "Export suggests the course name");
            var second = CourseJson.Save(course, root, false);
            check(second.EndsWith(" (2).json", StringComparison.Ordinal) && File.ReadAllText(path) == "{\"meu\":\"arquivo\"}" && CourseJson.Save(course, root, false) == second,
                "Course JSON never replaces a file that is not from the same course");
            var whole = course with { Curso = "Parcial", Aulas = [.. course.Aulas, new(2, "B", "https://x/b.m3u8")] };
            var half = whole with { Aulas = [whole.Aulas[0]] };
            var saved = CourseJson.Save(whole, root, true);
            check(CourseJson.SaveAndDescribe(() => half, () => root, true, partial: true).Contains("foi mantido") && CourseManifest.Import(saved).Aulas.Count == 2 &&
                  CourseJson.SaveAndDescribe(() => half with { Curso = "Nova" }, () => root, true, partial: true).Contains("Nova.json"),
                "A stopped capture keeps the fuller JSON of the same course");
            check(Directory.GetFiles(root, "*.tmp", SearchOption.AllDirectories).Length == 0, "Course JSON leaves no temporary file");
            var blocked = Path.Combine(root, "arquivo"); File.WriteAllText(blocked, "");
            check(CourseJson.SaveAndDescribe(() => course, () => blocked, false).Contains("o JSON não foi salvo", StringComparison.Ordinal) &&
                  CourseJson.SaveAndDescribe(() => course, () => "relativo", true).Contains("caminho absoluto", StringComparison.Ordinal),
                "A failed course JSON is reported without undoing the import");
        }
        finally { Directory.Delete(root, true); }
    }

    private sealed class Now<T>(Action<T> action) : IProgress<T> { public void Report(T value) => action(value); }

    // Um capturador de mentira que só termina quando o Studio fecha a entrada dele, como o de verdade ao parar.
    private static void StoppedCaptureKeepsLessons(Action<bool, string> check)
    {
        var folder = Directory.CreateTempSubdirectory("stopped-capture-").FullName;
        var previous = Environment.GetEnvironmentVariable(CourseCapture.DirectoryOverride);
        try
        {
            Environment.SetEnvironmentVariable(CourseCapture.DirectoryOverride, folder);
            Directory.CreateDirectory(Path.Combine(folder, "node_modules"));
            foreach (var file in CourseCapture.Files) File.WriteAllText(Path.Combine(folder, file), "{}");
            File.WriteAllText(Path.Combine(folder, "course-scraper.js"), """
                const say = (e) => console.log("::studio::" + JSON.stringify(e)), args = process.argv;
                say({ tipo: "aula", atual: 1, total: 3, titulo: "A", ok: true });
                process.stdin.resume().once("end", () => {
                  if (args[2].endsWith("/com")) {
                    require("fs").writeFileSync(args[args.indexOf("--saida") + 1], JSON.stringify({ curso: "Node", aulas: [{ ordem: 1, titulo: "A", url: "https://x/a.m3u8" }] }));
                    say({ tipo: "fim", ok: 1, total: 3, parcial: true, semLink: [] });
                  }
                  process.exit(130);
                });
                """);
            CaptureResult? Stop(string url)
            {
                using var stop = new CancellationTokenSource();
                try
                {
                    return CourseCapture.RunAsync(new(url), new Version(1, 0), false, new Now<string>(_ => { }),
                        new Now<CaptureEvent>(e => { if (e.Kind == "aula") stop.Cancel(); }), stop.Token).GetAwaiter().GetResult();
                }
                catch (OperationCanceledException) { return null; }
            }
            var half = Stop("https://x/com");
            check(half is { Stopped: true, Captured: 1, Total: 3, Manifest.Aulas: [{ Titulo: "A" }] } && half.StoppedMessage.StartsWith("Parada com 1 de 3 vídeos", StringComparison.Ordinal) &&
                  half.Summary.StartsWith("Captura parada antes do fim: 1 de 3", StringComparison.Ordinal), "Stopping a capture returns the lessons already captured");
            check(Stop("https://x/sem") == null, "Stopping before the first link cancels the capture");
        }
        finally { Environment.SetEnvironmentVariable(CourseCapture.DirectoryOverride, previous); Directory.Delete(folder, true); }
    }

    // Parar a detecção não encerra o capturador: ele guarda os links e espera a escolha.
    private static void StoppedDetectionKeepsVideos(Action<bool, string> check)
    {
        var folder = Directory.CreateTempSubdirectory("stopped-detection-").FullName;
        var previous = Environment.GetEnvironmentVariable(CourseCapture.DirectoryOverride);
        try
        {
            Environment.SetEnvironmentVariable(CourseCapture.DirectoryOverride, folder);
            Directory.CreateDirectory(Path.Combine(folder, "node_modules"));
            foreach (var file in CourseCapture.Files) File.WriteAllText(Path.Combine(folder, file), "{}");
            File.WriteAllText(Path.Combine(folder, "course-scraper.js"), """
                const say = (e) => console.log("::studio::" + JSON.stringify(e)), args = process.argv, got = [];
                say({ tipo: "midias", itens: [{ id: 1, titulo: "A", formato: "hls" }] });
                require("readline").createInterface({ input: process.stdin }).on("line", (line) => {
                  got.push(line);
                  if (line === "parar") return say({ tipo: "parado", ok: 1, faltam: 2 });
                  if (line === "continuar") return;
                  require("fs").writeFileSync(args[args.indexOf("--saida") + 1], JSON.stringify({ curso: got.join("|"), aulas: [{ ordem: 1, titulo: "A", url: "https://x/a.m3u8" }] }));
                  process.exit(0);
                }).on("close", () => process.exit(130));
                """);
            CaptureResult Detect(DetectionRun run, Action<CaptureEvent> follow) => CourseCapture.RunAsync(new("https://x/a", Detect: true), new Version(1, 0), true, new Now<string>(_ => { }),
                new Now<CaptureEvent>(e => { run.Follow(e); follow(e); }), run.Token, run.Commands).GetAwaiter().GetResult();
            var stopped = new DetectionRun();
            var kept = Detect(stopped, e => { if (e.Kind == "midias") stopped.RequestStop(1, DateTime.UtcNow); else if (e.Kind == "parado") stopped.Send("usar 1"); });
            check(kept is { Stopped: false, Manifest: { Curso: "parar|usar 1", Aulas: [{ Titulo: "A" }] } } && stopped.Waiting, "Stopping a detection keeps the videos ready to be added");
            var direct = new DetectionRun();
            check(Detect(direct, e => { if (e.Kind == "midias") direct.Send("usar 1"); }).Manifest.Curso == "usar 1", "Adding without stopping sends only the choice");
            var resumed = new DetectionRun(); var stops = 0;
            var continued = Detect(resumed, e => { if (e.Kind == "midias") resumed.RequestStop(1, DateTime.UtcNow); else if (e.Kind == "parado") { if (stops++ == 0) { resumed.Resume(); resumed.RequestStop(1, DateTime.UtcNow); } else resumed.Send("usar 1"); } });
            check(continued.Manifest.Curso == "parar|continuar|parar|usar 1", "A stopped detection continues from where it was: " + continued.Manifest.Curso);
            var now = DateTime.UtcNow;
            var pause = CourseCapture.ParseEvent("::studio::{\"tipo\":\"pausa\",\"motivo\":\"limite\",\"codigo\":429,\"mensagem\":\"Tente recarregar.\",\"faltam\":319,\"segundos\":120}")!;
            var paused = new DetectionRun(); paused.Follow(pause, now);
            check(paused is { Paused: true, Waiting: false, CanResume: true, ResumeLabel: MediaDetection.RetryNowLabel } && paused.Notice == "Detecção em pausa. O site limitou os acessos seguidos (código 429): \"Tente recarregar\". Faltam 319 vídeos do curso. O Studio tenta de novo às " + now.ToLocalTime().AddSeconds(120).ToString("HH:mm") + " e continua de onde parou.", "A paused detection says why and until when: " + paused.Notice);
            paused.Follow(CourseCapture.ParseEvent("::studio::{\"tipo\":\"retomada\",\"faltam\":319}")!, now);
            check(paused is { Paused: false, CanResume: false, Notice: "" }, "The pause notice goes away when the detection continues");
            paused.Follow(CourseCapture.ParseEvent("::studio::{\"tipo\":\"interrompido\",\"motivo\":\"login\",\"ok\":107,\"faltam\":319}")!, now);
            check(paused is { Waiting: true, CanResume: true, ResumeLabel: MediaDetection.ResumeLabel } && paused.Notice.Contains("pediu login de novo") && paused.Resume() && paused is { Waiting: false, Notice: "" }, "An interrupted detection can continue after the login");
            var finished = new DetectionRun(); finished.Follow(new("pronto", 2, 2), now);
            check(!finished.CanResume && finished.Notice == "" && !finished.Resume(), "A complete detection has nothing to continue");
            DetectionRun empty = new(), stuck = new();
            empty.RequestStop(0, now); stuck.RequestStop(2, now); stuck.RequestStop(2, now.AddSeconds(1));
            check(empty.Token.IsCancellationRequested && !stuck.Token.IsCancellationRequested && stuck.StopRequested, "A double click on Stop does not throw the list away");
            stuck.RequestStop(2, now.AddSeconds(6));
            var done = new DetectionRun(); done.Follow(new("parado", 2), now); done.Follow(new("midias"), now.AddSeconds(1));
            check(!done.CanDiscard(now.AddSeconds(1)) && done.CanDiscard(now.AddSeconds(3)), "The second click of a double click on Stop does not close the window");
            check(stuck.Token.IsCancellationRequested, "A detection that does not answer can still be closed");
            check(MediaDetection.Text(CourseCapture.ParseEvent("::studio::{\"tipo\":\"parado\",\"ok\":3}")!, true, 2).StartsWith("Detecção parada com 2 vídeos na lista.", StringComparison.Ordinal), "Stopped detection message counts the list");
        }
        finally { Environment.SetEnvironmentVariable(CourseCapture.DirectoryOverride, previous); Directory.Delete(folder, true); }
    }

    // Reproduces a desktop PATH without NVM and multiple installed versions.
    private static void FindsNodeOutsideDesktopPath(Action<bool, string> check)
    {
        if (OperatingSystem.IsWindows()) return;
        var root = Directory.CreateTempSubdirectory("node-discovery-").FullName;
        try
        {
            var home = Path.Combine(root, "home");
            var nvm = Path.Combine(home, ".nvm");
            var custom = Path.Combine(root, "custom nvm");
            var xdg = Path.Combine(root, "xdg");
            string Node(string directory, string version, string output, int status = 0)
            {
                var file = Path.Combine(directory, "versions", "node", version, "bin", "node");
                Directory.CreateDirectory(Path.GetDirectoryName(file)!);
                File.WriteAllText(file, "#!/bin/sh\nprintf '%s\\n' '" + output + "'\nexit " + status + "\n");
                File.SetUnixFileMode(file, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
                return file;
            }
            var old = Node(nvm, "v9.0.0", "v9.0.0");
            var broken = Node(nvm, "v30.0.0", "v30.0.0", 1);
            var current = Node(nvm, "v26.15.1", "v26.15.1");
            var other = Node(custom, "v22.1.0", "v22.1.0");
            var xdgNode = Node(Path.Combine(xdg, "nvm"), "v24.2.0", "v24.2.0");
            var found = CourseCapture.NvmNodeCandidates(home, null, null, null).ToArray();
            check(found.SequenceEqual([broken, current, old]), "Desktop finds default NVM tree in numeric version order without shell initialization");
            check(CourseCapture.NvmNodeCandidates(home, Path.GetDirectoryName(other), custom, xdg).First() == other &&
                CourseCapture.NvmNodeCandidates(home, null, custom, xdg).Contains(xdgNode), "Desktop honors NVM_BIN, custom NVM_DIR and XDG_CONFIG_HOME");
            check(CourseCapture.FindSupportedNodeAsync([old, broken, current], CancellationToken.None).GetAwaiter().GetResult() == current,
                "An outdated PATH Node or failed binary does not hide a usable NVM Node");
            try
            {
                CourseCapture.FindSupportedNodeAsync([old], CancellationToken.None).GetAwaiter().GetResult();
                check(false, "Old Node alone is rejected");
            }
            catch (NodeMissingException) { check(true, "Old Node alone is rejected"); }
        }
        finally { Directory.Delete(root, true); }
    }

    private static void DetectsVideos(Action<bool, string> check)
    {
        var args = CourseCapture.Arguments("s.js", new("https://www.site.com/v ", "firefox", Detect: true), "o.json");
        check(args.TakeLast(2).SequenceEqual(["--detectar", "--curso=Vídeos de site.com"]) && !args.Contains("--somente-lista") && !args.Contains("--catalogo"), "Detection arguments");
        var automatic = CourseCapture.Arguments("s.js", new("https://www.site.com/v", "firefox", Detect: true, Automatic: true), "o.json");
        check(automatic.TakeLast(2).SequenceEqual(["--detectar", "--automatico"]) && !automatic.Any(a => a.StartsWith("--curso")), "Automatic detection arguments keep the course name from the page");
        var ready = CourseCapture.ParseEvent("::studio::{\"tipo\":\"pronto\",\"ok\":9,\"total\":10}")!;
        check(MediaDetection.Text(ready, true, 7) == "Leitura terminada: 9 de 10 páginas com vídeo. Confira a lista e clique em Adicionar à tabela.", "Automatic detection tells when the reading ends");
        check(MediaDetection.Problem("abc") == MediaDetection.InvalidUrl && MediaDetection.Problem("https://youtu.be/x") == MediaDetection.YouTubeUrl && MediaDetection.Problem(" https://site.com/v ") == null, "Detection address");
        check(MediaDetection.Choice([1, 3], 720) == "usar 1,3 720" && MediaDetection.Choice([2], 0) == "usar 2" && MediaDetection.Heights.Length == MediaDetection.HeightLabels.Length, "Detection choice line");
        var e = CourseCapture.ParseEvent(CourseCapture.EventPrefix + """{"tipo":"midias","itens":[{"id":1,"titulo":"Aula","formato":"hls","site":"cdn.site","alturas":[720,1080],"duracao":"00:01:05","aoVivo":false,"drm":false,"bytes":0},{"id":2,"titulo":"B","formato":"video","site":"s","bytes":1572864},{"id":3,"titulo":"C","formato":"dash","site":"s","drm":true},{"titulo":"sem id"},7]}""")!;
        check(e.Items.Select(i => i.Detalhes).SequenceEqual(["até 1080p · 00:01:05 · HLS · cdn.site", "1,5 MB · arquivo de vídeo · s", "Protegido por DRM, não pode ser baixado · DASH · s"]), "Detected videos are read and described");
        var list = new DetectionList(); var changes = 0; list.Changed += () => changes++;
        list.Merge(e.Items);
        foreach (var video in list.Videos) video.Marcado = true;
        check(list.Marked.SequenceEqual([1, 2]) && changes == 3, "DRM videos cannot be marked");
        // A página continua: o item 1 vira protegido, o 2 some (era uma qualidade do 4) e o 4 aparece.
        list.Merge([e.Items[0] with { Drm = true }, e.Items[2], new(4, "D", "hls", "s", [], "", true, false, 0)]);
        check(list.Videos.Select(v => v.Id).SequenceEqual([1, 3, 4]) && list.Marked.Count == 0, "The list follows the page and keeps only valid marks");
        list.Clear(); list.Merge(e.Items); list.ToggleAll();
        check(list.AllMarked && list.Marked.SequenceEqual([1, 2]), "Mark all skips DRM videos");
        list.ToggleAll(); check(!list.AllMarked && list.Marked.Count == 0, "Unmark all");
        list.Videos[0].Marcado = true;
        check(list.Remove(list.Marked) == 1 && list.Remove([3]) == 1 && list.Videos.Select(v => v.Id).SequenceEqual([2]), "Marked and DRM videos leave the list");
        list.Merge(e.Items); check(list.Videos.Select(v => v.Id).SequenceEqual([2]), "Removed videos do not come back when the page finds another one");
        list.Clear(); list.Merge(e.Items); check(list.Videos.Count == 3 && !list.AllMarked, "A new detection starts clean");
        list.Clear(); list.Merge(e.Items, mark: true); list.Videos[0].Marcado = false; list.Merge(e.Items, mark: true);
        check(list.Marked.SequenceEqual([2]), "Automatic detection marks new videos and keeps what was unmarked");
        var typed = new DetectionList(); var one = e.Items[1] with { Modulo = "Base" };
        typed.Merge([one], mark: true); typed.Merge([one with { Modulo = "Início" }]);
        check(typed.Videos[0].Modulo == "Início" && typed.EditedModules.Count == 0, "The module comes from the page");
        check(typed.SetModule(" Introdução ") == 1, "Module for the marked videos"); typed.Merge([one]);
        check(typed.Videos[0].Modulo == "Introdução" && MediaDetection.Choice(typed, 0) == "usar 2 {\"2\":\"Introdu\\u00E7\\u00E3o\"}", "A typed module stays and goes in the choice line: " + MediaDetection.Choice(typed, 0));
        Lesson In(int n, string? m) => new(n, "t" + n, "https://s/" + n, Modulo: m);
        string Names(List<Lesson> l) => string.Join("|", l.Select(a => a.Modulo));
        check(Names(MediaDetection.NewLessons([], [In(1, "A"), In(2, null), In(3, "B")], true)) == "01 - A||02 - B", "Modules numbered on an empty table");
        check(Names(MediaDetection.NewLessons([In(1, "01 - A"), In(2, "02 - B")], [In(3, "b"), In(4, "C"), In(5, "03 - D")], true)) == "02 - B|03 - C|03 - D", "Module numbers continue from the table");
        check(Names(MediaDetection.NewLessons([In(1, "A")], [In(3, "C")], true)) == "C" && Names(MediaDetection.NewLessons([], [In(3, "C")])) == "C", "Modules stay without numbers");
        // O número é a posição do módulo no curso, mesmo que só algumas aulas sejam adicionadas.
        string[] order = ["A", "B", "C", "D"];
        check(Names(MediaDetection.NewLessons([], [In(1, "C"), In(2, "Extra"), In(3, "D")], true, order)) == "03 - C|05 - Extra|04 - D", "Detected modules are numbered by their place in the course");
        check(Names(MediaDetection.NewLessons([In(1, "03 - C")], [In(3, "a"), In(4, "C")], true, order)) == "01 - a|03 - C", "The table and the course keep one numbering");
        check(Names(MediaDetection.NewLessons([In(1, "01 - Outro curso")], [In(3, "D")], true, order)) == "02 - D" && Names(MediaDetection.NewLessons([In(1, "C")], [In(3, "D")], true, order)) == "D", "Another course in the table keeps its numbering");
        check(Names(MediaDetection.NewLessons([], [In(1, "Módulo 2 - X")], true, ["Módulo 1 - Y", "Módulo 2 - X"])) == "Módulo 2 - X", "Modules numbered by the site keep their names");
        var course = new DetectionList();
        check(course.ModulesNote == "" && course.CourseModules.Count == 0, "No modules note before the page is read");
        course.Merge(e.Items); check(course.ModulesNote == MediaDetection.NoModules && course.ModulesTip == null, "A page without modules shows a warning");
        course.Follow(CourseCapture.ParseEvent("::studio::{\"tipo\":\"lendo\"}")!); check(course.ModulesNote == MediaDetection.ReadingModules, "Reading the modules is announced");
        var read = CourseCapture.ParseEvent("::studio::{\"tipo\":\"lista\",\"curso\":\"n8n\",\"aulas\":6,\"modulos\":2,\"detalhe\":[{\"nome\":\"Início\",\"aulas\":1},{\"nome\":\"Agentes\",\"aulas\":4},{\"aulas\":2},3]}")!;
        course.Follow(read);
        check(course.ModulesNote == "Módulos do curso (2, com 5 vídeos): Início (1 vídeo) · Agentes (4 vídeos) · 1 sem módulo" && course.ModulesTip == "1. Início (1 vídeo)\n2. Agentes (4 vídeos)" && course.CourseModules.SequenceEqual(["Início", "Agentes"]), "Course modules are listed with their lessons");
        check(MediaDetection.Text(read, false, 2) == "2 vídeos encontrados." && MediaDetection.Text(read, true, 2) == read.Text, "Reading the modules keeps the video count in manual mode");
        course.Follow(CourseCapture.ParseEvent("::studio::{\"tipo\":\"lista\",\"aulas\":9,\"detalhe\":[]}")!); check(course.ModulesNote == MediaDetection.NoModules, "A course without modules shows a warning");
        course.Clear(); check(course.ModulesNote == "" && course.CourseModules.Count == 0, "A new detection forgets the modules");
        var added = MediaDetection.NewLessons([new(4, "Antiga", "https://s/a")], [new(1, "A", "https://s/a"), new(2, "B", "https://s/b"), new(3, "C", "https://s/c")]);
        check(added.Select(a => (a.Ordem, a.Titulo)).SequenceEqual([(5, "B"), (6, "C")]), "Detected videos go to the end of the table without repeated links");
        Lesson[] table = [new(1, "Local", ""), new(3, "A", "https://youtu.be/abcdefghij1")];
        CourseManifest playlist = new("Playlist", "Rock", [new(1, "A", "https://www.youtube.com/watch?v=abcdefghij1&list=x"), new(2, "B", "https://www.youtube.com/watch?v=abcdefghij2"),
            new(5, "B de novo", "https://www.youtube.com/watch?v=abcdefghij2"), new(6, "Sem link", ""), new(7, "C", "https://s/c", Modulo: "Pop")]);
        check(ListImport.ToAdd(table, playlist).Select(a => (a.Ordem, a.Titulo, a.Modulo)).SequenceEqual([(4, "B", "Rock"), (5, "Sem link", "Rock"), (6, "C", "Pop")]), "Added list keeps the table and drops repeated links");
        check(ListImport.WithoutRepeated(playlist) is { UrlsRepetidasRemovidas: 1, Aulas.Count: 4 }, "Replacing list drops its own repeated links");
        check(ListImport.Prompt(20, 11, 8).Contains("3 links repetidos serão descartados ao adicionar") && ListImport.Prompt(1, 1, 0).Contains("já está na lista") && !ListImport.Prompt(5, 2, 2).Contains("repetido"), "Import prompt counts repeated links");
        check(MediaDetection.Summary(2, 1, null, 1) == "2 vídeos adicionados à tabela. 1 já estava nela. 1 vai na melhor qualidade, porque o site não permite baixar só a escolhida.", "Detection summary");
    }

    public static void Run(Action<bool, string> check)
    {
        DetectsVideos(check);
        StoppedDetectionKeepsVideos(check);
        check(CourseCapture.IsValidUrl("https://app.rocketseat.com.br/curso/aula/x", out _) && !CourseCapture.IsValidUrl("file:///etc/passwd", out _) &&
              !CourseCapture.IsValidUrl("https://user:pw@x.com/a", out _) && !CourseCapture.IsValidUrl("   ", out _), "Capture accepts only http(s) lesson URLs");
        var numbered = CourseManifest.NumberModules([new(1, "a", "u1", Modulo: "Fundamentos"), new(2, "b", "u2", Modulo: "Fundamentos"),
            new(3, "c", "u3", Modulo: "Comunicação"), new(4, "d", "u4"), new(5, "e", "u5", Modulo: "Testes")]);
        check(numbered.Select(a => a.Modulo).SequenceEqual(["01 - Fundamentos", "01 - Fundamentos", "02 - Comunicação", null, "03 - Testes"]),
            "Capture numbers module folders in course order and keeps lessons without module");
        check(CourseManifest.NumberModules([new(1, "a", "u", Modulo: "Módulo 1"), new(2, "b", "u2", Modulo: "02 - x")]).Select(a => a.Modulo)
            .SequenceEqual(["Módulo 1", "02 - x"]), "Capture does not renumber modules that already carry a number");
        check(CourseManifest.NumberModules([new(1, "a", "u", Modulo: "Intro"), new(2, "b", "u2", Modulo: "02 - x")]).Select(a => a.Modulo)
            .SequenceEqual(["01 - Intro", "02 - x"]), "Capture numbers only the modules that lack a number (no \"02 - 02 - x\")");
        var weights = LibraryColumns.Weights([new(1, "Teste E2E final da aplicação", "u", Modulo: "03 - Users Service, Product Service, observabilidade e testes")]);
        check(weights.Module > weights.Title && LibraryColumns.Weights([]) == (LibraryColumns.DefaultTitle, LibraryColumns.DefaultModule)
              && LibraryColumns.Weights([new(1, "Uma aula", "u")]).Module < 2,
            "Library table gives the long module column room instead of leaving a gap after short titles");
        var args = CourseCapture.Arguments("s.js", new("https://x/aula/1 ", "invalid"), "out.json");
        check(args.SequenceEqual(["s.js", "https://x/aula/1", "--login", "--eventos", "--parar-pela-entrada", "--saida", "out.json", "--navegador", "chrome", "--navegador-aberto"]),
            "Capture runs with login, events, the open browser first, Chrome and always keeps the modules");
        check(CourseCapture.Arguments("s.js", new("https://x", "msedge", UseOpenBrowser: false, ListOnly: true), "o").SequenceEqual(["s.js", "https://x", "--login", "--eventos", "--parar-pela-entrada", "--saida", "o", "--navegador", "msedge", "--somente-lista"]),
            "Capture reads only the module list and skips the open browser only when asked");
        foreach (var browser in CourseCapture.Browsers)
        {
            var actual = CourseCapture.Arguments("s.js", new("https://x", browser), "out");
            check(actual.Contains(browser) && actual.Contains("--navegador-aberto") == CourseCapture.SupportsOpenBrowser(browser), "Capture browser arguments: " + browser);
        }
        check(CourseCapture.BrowserLabels.Length == CourseCapture.Browsers.Length && CourseCapture.OpenBrowserSetupUrl("firefox") == "", "Browser choices and Firefox own profile");
        var firefoxArgs = CourseCapture.Arguments("s.js", new("https://x", "firefox", UseOpenBrowser: true), "out");
        check(firefoxArgs.SequenceEqual(["s.js", "https://x", "--login", "--eventos", "--parar-pela-entrada", "--saida", "out", "--navegador", "firefox"]),
            "Firefox capture always uses the built-in Playwright scraper with login, never the current browser session");
        var firefoxHint = CourseCapture.BrowserHint("firefox");
        check(firefoxHint.Contains("Playwright", StringComparison.Ordinal) && firefoxHint.Contains("perfil", StringComparison.OrdinalIgnoreCase) &&
              !firefoxHint.Contains("extensão", StringComparison.OrdinalIgnoreCase) && !firefoxHint.Contains("Abrir no Firefox atual", StringComparison.OrdinalIgnoreCase),
            "Firefox dialog explains the persistent separate profile without the legacy extension shortcut");
        var open = CourseCapture.ParseEvent("::studio::{\"tipo\":\"navegador\",\"nome\":\"Microsoft Edge\",\"aberto\":true,\"motivo\":\"\"}");
        var own = CourseCapture.ParseEvent("::studio::{\"tipo\":\"navegador\",\"nome\":\"Google Chrome\",\"aberto\":false,\"motivo\":\"sem resposta\"}");
        var reused = CourseCapture.ParseEvent("::studio::{\"tipo\":\"navegador\",\"nome\":\"Google Chrome\",\"aberto\":true,\"abaExistente\":true,\"motivo\":\"\"}");
        check(reused is { Ok: true, ExistingTab: true } && reused.Text.Contains("na sua aba do curso", StringComparison.Ordinal) && open is { ExistingTab: false } && open.Text.Contains("aba nova", StringComparison.Ordinal),
            "Capture tells whether it uses the course tab that was already open");
        check(open is { Ok: true } && open.Text.StartsWith("Usando o Microsoft Edge", StringComparison.Ordinal) && own is { Ok: false } && own.Text.Contains("sem resposta. Abrindo", StringComparison.Ordinal) &&
              CourseCapture.ParseEvent("::studio::{\"tipo\":\"permissao\",\"nome\":\"Google Chrome\"}")?.Text.Contains("Google Chrome", StringComparison.Ordinal) == true,
            "Capture tells which browser is used and why it fell back");
        check(CourseCapture.OpenBrowserSetupUrl("chrome") == "chrome://inspect/#remote-debugging" && CourseCapture.OpenBrowserSetupUrl("msedge") == "edge://inspect/#remote-debugging",
            "Capture shows the setup page of the chosen browser");
        var lesson = CourseCapture.ParseEvent("::studio::{\"tipo\":\"aula\",\"atual\":2,\"total\":8,\"ordem\":2,\"titulo\":\"Aula B\",\"ok\":false,\"erro\":\"vídeo bloqueado (sem acesso)\"}");
        check(lesson is { Kind: "aula", Current: 2, Total: 8, Title: "Aula B", Ok: false } && lesson.Text.Contains("sem link (vídeo bloqueado", StringComparison.Ordinal), "Capture lesson event parsed");
        var broken = CourseCapture.ParseEvent("::studio::{\"tipo\":\"erro\",\"motivo\":\"A página demorou demais para responder.\",\"detalhe\":\"page.goto: Timeout\\n    at async main (x.js:1:1)\"}")!;
        string[] trace = ["Abrindo https://x", "    at async run (/x/course-scraper.js:1:2)", "    at async main (/x/course-scraper.js:2168:16)"];
        check(CourseCapture.FailureMessage(1, broken, trace) == "A captura falhou. A página demorou demais para responder." &&
              CourseCapture.FailureMessage(1, null, trace) == "A captura falhou (código 1). Tente de novo." && CourseCapture.FailureMessage(2, null, []) == "A captura falhou (código 2). Tente de novo." &&
              CourseCapture.FailureMessage(2, null, ["Playwright não está instalado."]) == "A captura falhou (código 2). Playwright não está instalado.",
            "Capture failure shows the reason, never the internal trace");
        var failureFile = Path.Combine(Path.GetTempPath(), "falha-" + Guid.NewGuid().ToString("N") + ".txt");
        CourseCapture.SaveFailure(failureFile, new Version(1, 2, 3), 1, broken with { Detail = "at https://x.com/a?token=segredo\n    at async main" }, trace);
        var saved = File.ReadAllText(failureFile); File.Delete(failureFile);
        check(saved.Contains("at async main", StringComparison.Ordinal) && saved.Contains("https://x.com", StringComparison.Ordinal) && !saved.Contains("segredo", StringComparison.Ordinal),
            "Capture failure keeps the trace in a file without tokens");
        var end = CourseCapture.ParseEvent("::studio::{\"tipo\":\"fim\",\"ok\":7,\"total\":8,\"semLink\":[3],\"expira\":\"2026-12-22T01:00:00.000Z\"}");
        check(end is { Kind: "fim", Current: 7, Total: 8 } && end.Missing.SequenceEqual([3]) && end.Expires == new DateTimeOffset(2026, 12, 22, 1, 0, 0, TimeSpan.Zero), "Capture end event parsed");
        check(CourseCapture.ParseEvent("::studio::{\"tipo\":\"modulo\",\"nome\":\"Fundamentos\",\"aulas\":28,\"pagina\":1}")?.Text == "Módulo 1: Fundamentos (28 vídeos).", "Capture module event parsed");
        check(CourseCapture.ParseEvent("::studio::{\"tipo\":\"modulo\",\"nome\":\"Agentes\",\"aulas\":426,\"pagina\":24,\"modulos\":24}")?.Text == "24 módulos encontrados, com 426 vídeos." &&
            CourseCapture.ParseEvent("::studio::{\"tipo\":\"lista\",\"curso\":\"n8n\",\"aulas\":426,\"paginas\":1,\"modulos\":24}")?.Text == "426 vídeos em 24 módulos encontrados em n8n." &&
            CourseCapture.ParseEvent("::studio::{\"tipo\":\"lista\",\"curso\":\"n8n\",\"aulas\":9}")?.Text == "9 vídeos encontrados em n8n.", "Capture counts modules, not lessons");
        check(WindowFit.Overflow(800,600,760,420)==(false,false)&&WindowFit.Overflow(400,600,760,420)==(true,false)&&WindowFit.Overflow(800,300,760,420)==(false,true)&&
            WindowFit.Overflow(400,430,760,420)==(true,true)&&WindowFit.Overflow(765,300,760,420)==(true,true)&&WindowFit.Overflow(760,420,760,420)==(false,false), "Small windows scroll instead of cutting controls");
        check(CourseCapture.ParseEvent("Abrindo https://x") == null && CourseCapture.ParseEvent("::studio::{quebrado") == null && CourseCapture.ParseEvent("::studio::{\"tipo\":\"x\"}") == null,
            "Plain log lines and broken events are not events");
        check(CourseCapture.ParseNodeVersion("v22.23.5\n") == new Version(22, 23, 5) && CourseCapture.ParseNodeVersion("v24.0.0-nightly") == new Version(24, 0, 0) &&
              CourseCapture.ParseNodeVersion("abc") == null, "Node version parsed");
        check(CourseCapture.SourceRefs(new Version(1, 1, 40, 0)).SequenceEqual(["v1.1.40", "main"]) &&
              CourseCapture.RawUrl("v1.1.40", "package.json") == "https://raw.githubusercontent.com/victoralecrim11/video-downloader-studio/v1.1.40/tools/course-scraper/package.json",
            "Scraper comes from this version's tag, then main");
        var result = new CaptureResult(new("IA para Produto", null, [new(1, "A", "https://x/a.m3u8")]), 7, 8, [3], null);
        check(result.Summary == "7 de 8 vídeos capturados de IA para Produto. O site não mostrou divisão em módulos. Sem link: 003.", "Capture summary lists lessons without link");

        FindsNodeOutsideDesktopPath(check);
        SavesCourseJson(check);
        StoppedCaptureKeepsLessons(check);
        KeepsModulesApartFromFolders(check);

        // package-lock real do scraper: só registry.npmjs.org com SHA-512.
        var root = AppContext.BaseDirectory;
        while (root != null && !File.Exists(Path.Combine(root, "tools", "course-scraper", "package-lock.json"))) root = Path.GetDirectoryName(root);
        if (root != null)
        {
            var locked = CourseCapture.LockedPackages(File.ReadAllText(Path.Combine(root, "tools", "course-scraper", "package-lock.json")));
            check(locked.Count == 1 && locked[0].Name == "playwright-core" && locked[0].Tarball.Host == "registry.npmjs.org" && locked[0].Sha512.Length == 64,
                "Scraper lock has only playwright-core from the npm registry");
        }
        var bad = "{\"packages\":{\"node_modules/x\":{\"version\":\"1\",\"resolved\":\"https://evil.example/x.tgz\",\"integrity\":\"sha512-AA==\"}}}";
        try { CourseCapture.LockedPackages(bad); check(false, "Package outside npm registry rejected"); }
        catch (FormatException) { check(true, "Package outside npm registry rejected"); }

        var temp = Directory.CreateTempSubdirectory("capture-test-").FullName;
        try
        {
            var target = Path.Combine(temp, "node_modules", "pkg");
            CourseCapture.ExtractPackage(Tgz(("package/package.json", "{}"), ("package/lib/a.js", "1")), target);
            check(File.ReadAllText(Path.Combine(target, "lib", "a.js")) == "1" && File.Exists(Path.Combine(target, "package.json")), "npm tarball extracted without the package/ prefix");
            try { CourseCapture.ExtractPackage(Tgz(("package/../../fora.js", "x")), target); check(false, "Tarball path traversal rejected"); }
            catch (IOException) { check(!File.Exists(Path.Combine(temp, "fora.js")), "Tarball path traversal rejected"); }
        }
        finally { Directory.Delete(temp, true); }
    }

    /// <summary>O módulo vai sempre na lista; a subpasta é escolha da hora de baixar; e um curso já baixado recebe os módulos do site.</summary>
    private static void KeepsModulesApartFromFolders(Action<bool, string> check)
    {
        var root = Directory.CreateTempSubdirectory("module-folders-").FullName;
        try
        {
            var course = new CourseManifest("Curso", null, [new(1, "O que são?", "https://x/1.m3u8", Modulo: "01 - Base"), new(2, "Fim", "https://x/2.m3u8", Modulo: "02 - Fila"), new(3, "Fim", "https://x/3.m3u8", Modulo: "02 - Fila")]);
            var loose = course with { SemSubpastas = true };
            check(loose.Destination(root, course.Aulas[0], true).TrimEnd(Path.DirectorySeparatorChar) == root && course.Destination(root, course.Aulas[0], true) == Path.Combine(root, "01 - Base")
                && (loose with { Modulo = "Padrão" }).Destination(root, null, true).TrimEnd(Path.DirectorySeparatorChar) == root, "Module becomes a subfolder only when chosen");
            string Video(CourseManifest m, int i) { var folder = m.Destination(root, m.Aulas[i], true); Directory.CreateDirectory(folder); var path = Path.Combine(folder, CourseManifest.FileStem(m.Aulas[i]) + ".mp4"); File.WriteAllText(path, "x"); return path; }
            var first = Video(loose, 0); var second = Video(course, 1);
            check(new[] { course, loose }.All(m => ExistingVideos.Find(root, m, m.Aulas[0], true) is { Exact: true } a && a.Path == first && ExistingVideos.Find(root, m, m.Aulas[1], true) is { Exact: true } b && b.Path == second
                && ExistingVideos.Find(root, m, m.Aulas[2], true) == null), "Lessons already downloaded are found whatever the folder option");
            var jobs = VideoCompiler.Plan(loose, root, true, CompilationMode.PerModule, loose.Aulas.Select(a => new CompilationInput(a, first)).ToList());
            check(jobs.Select(j => Path.GetRelativePath(root, j.Output)).SequenceEqual([Path.Combine(".compilados", "001 - Base.mp4"), Path.Combine(".compilados", "002 - Fila.mp4")]), "One loose MP4 per module inside .compilados, named after the module");
            check(LessonFileRenamer.Organize(root, course, course.Aulas, new Dictionary<int, string>(), true, false) == 1 && File.Exists(Path.Combine(root, "01 - Base", "001 - O que são_.mp4")), "Loose videos move to the module folders on request");
            Directory.Delete(root, true); Directory.CreateDirectory(root);

            // Curso baixado antes, com JSON sem módulos: a lista lida do site preenche a tabela e o JSON.
            var old = course with { Aulas = course.Aulas.Select(a => a with { Modulo = null }).ToList() };
            CourseJson.Save(old, root, true);
            foreach (var i in new[] { 0, 1, 2 }) Video(old, i);
            var table = LocalLibrary.Read(root, true).Select(v => v.Lesson).ToList();
            check(table.Count == 3 && table.All(a => a.Modulo == null), "Course downloaded without modules");
            var site = course.Aulas.Select(a => a with { Url = "" }).ToList();
            var (filled, matched) = CourseManifest.FillModules(table, site);
            check(matched == 3 && filled.Select(a => a.Modulo).SequenceEqual(["01 - Base", "02 - Fila", "02 - Fila"]) && filled.Select(a => a.Titulo).SequenceEqual(table.Select(a => a.Titulo)), "Modules from the site fill the downloaded lessons");
            check(CourseJson.UpdateModules("Curso", filled, root, true) is { } json && CourseManifest.Import(json).Aulas is [{ Modulo: "01 - Base", Url: "https://x/1.m3u8", Titulo: "O que são?" }, { Modulo: "02 - Fila" }, _], "Course JSON gets the modules and keeps the links");
            check(LocalLibrary.Read(root, true).Select(v => v.Lesson.Modulo).SequenceEqual(["01 - Base", "02 - Fila", "02 - Fila"]), "Folder reloaded with the modules");
            check(CourseManifest.FillModules([new(1, "Outro curso", "")], site).Matched == 0, "Another course fills nothing");
            check(CourseManifest.FillModules([table[0], table[1] with { Titulo = "Editado" }, table[2]], site).Lessons[1].Modulo == "02 - Fila", "Edited title follows the order when the rest of the course matches");
            check(CourseManifest.Validate(old with { Aulas = [old.Aulas[0] with { Nivel = "Base" }] }).Aulas[0] is { Modulo: "Base", Nivel: null }, "Lists from v1.1.61 keep their module");

            var before = new SavedTable("Curso", null, null, null, [new(course.Aulas[0])]);
            var saved = new LibraryDestination(root, true, null);
            check(LibraryPreferences.UseModuleFolders(saved, before) && !LibraryPreferences.UseModuleFolders(saved with { ModuleFolders = false }, before) && !LibraryPreferences.UseModuleFolders(saved, null)
                && !LibraryPreferences.UseModuleFolders(saved, before with { Rows = [new(old.Aulas[0] with { Nivel = "Base" })] }), "Folder option keeps what the previous version did");
        }
        finally { Directory.Delete(root, true); }
    }

    private static byte[] Tgz(params (string Name, string Content)[] files)
    {
        using var output = new MemoryStream();
        using (var gzip = new GZipStream(output, CompressionLevel.Fastest, leaveOpen: true))
        using (var tar = new TarWriter(gzip))
            foreach (var (name, content) in files)
                tar.WriteEntry(new PaxTarEntry(TarEntryType.RegularFile, name) { DataStream = new MemoryStream(System.Text.Encoding.UTF8.GetBytes(content)) });
        return output.ToArray();
    }
}
