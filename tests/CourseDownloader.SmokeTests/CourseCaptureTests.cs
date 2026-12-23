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
            var second = CourseJson.Save(course, root, false);
            check(second.EndsWith(" (2).json", StringComparison.Ordinal) && File.ReadAllText(path) == "{\"meu\":\"arquivo\"}" && CourseJson.Save(course, root, false) == second,
                "Course JSON never replaces a file that is not from the same course");
            check(Directory.GetFiles(root, "*.tmp", SearchOption.AllDirectories).Length == 0, "Course JSON leaves no temporary file");
            var blocked = Path.Combine(root, "arquivo"); File.WriteAllText(blocked, "");
            check(CourseJson.SaveAndDescribe(() => course, () => blocked, false).Contains("o JSON não foi salvo", StringComparison.Ordinal) &&
                  CourseJson.SaveAndDescribe(() => course, () => "relativo", true).Contains("caminho absoluto", StringComparison.Ordinal),
                "A failed course JSON is reported without undoing the import");
        }
        finally { Directory.Delete(root, true); }
    }

    public static void Run(Action<bool, string> check)
    {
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
        var args = CourseCapture.Arguments("s.js", new("https://x/aula/1 ", "firefox"), "out.json");
        check(args.SequenceEqual(["s.js", "https://x/aula/1", "--login", "--eventos", "--parar-pela-entrada", "--saida", "out.json", "--navegador", "chrome", "--navegador-aberto", "--sem-modulos"]),
            "Capture runs with login, events, the open browser first, Chrome and no module folders by default");
        check(CourseCapture.Arguments("s.js", new("https://x", "msedge", Modules: true, UseOpenBrowser: false), "o").SequenceEqual(["s.js", "https://x", "--login", "--eventos", "--parar-pela-entrada", "--saida", "o", "--navegador", "msedge"]),
            "Capture keeps modules and skips the open browser only when asked");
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
        var lesson = CourseCapture.ParseEvent("::studio::{\"tipo\":\"aula\",\"atual\":2,\"total\":8,\"ordem\":2,\"titulo\":\"Aula B\",\"ok\":false,\"erro\":\"aula bloqueada (sem acesso)\"}");
        check(lesson is { Kind: "aula", Current: 2, Total: 8, Title: "Aula B", Ok: false } && lesson.Text.Contains("sem link (aula bloqueada", StringComparison.Ordinal), "Capture lesson event parsed");
        var end = CourseCapture.ParseEvent("::studio::{\"tipo\":\"fim\",\"ok\":7,\"total\":8,\"semLink\":[3],\"expira\":\"2026-12-22T01:00:00.000Z\"}");
        check(end is { Kind: "fim", Current: 7, Total: 8 } && end.Missing.SequenceEqual([3]) && end.Expires == new DateTimeOffset(2026, 12, 22, 1, 0, 0, TimeSpan.Zero), "Capture end event parsed");
        check(CourseCapture.ParseEvent("::studio::{\"tipo\":\"modulo\",\"nome\":\"Fundamentos\",\"aulas\":28,\"pagina\":1}")?.Text == "Módulo 1: Fundamentos (28 aulas).", "Capture module event parsed");
        check(CourseCapture.ParseEvent("Abrindo https://x") == null && CourseCapture.ParseEvent("::studio::{quebrado") == null && CourseCapture.ParseEvent("::studio::{\"tipo\":\"x\"}") == null,
            "Plain log lines and broken events are not events");
        check(CourseCapture.ParseNodeVersion("v22.23.5\n") == new Version(22, 23, 5) && CourseCapture.ParseNodeVersion("v24.0.0-nightly") == new Version(24, 0, 0) &&
              CourseCapture.ParseNodeVersion("abc") == null, "Node version parsed");
        check(CourseCapture.SourceRefs(new Version(1, 1, 40, 0)).SequenceEqual(["v1.1.40", "main"]) &&
              CourseCapture.RawUrl("v1.1.40", "package.json") == "https://raw.githubusercontent.com/victoralecrim11/video-downloader-studio/v1.1.40/tools/course-scraper/package.json",
            "Scraper comes from this version's tag, then main");
        var result = new CaptureResult(new("IA para Produto", null, [new(1, "A", "https://x/a.m3u8")]), 7, 8, [3], null);
        check(result.Summary == "7 de 8 aulas capturadas de IA para Produto. Sem link: 003.", "Capture summary lists lessons without link");

        SavesCourseJson(check);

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
