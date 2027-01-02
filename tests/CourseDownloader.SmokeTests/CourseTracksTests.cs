using CourseDownloader.Core;

/// <summary>Montar a lista de vídeos já baixados a partir dos nomes mostrados no catálogo do site.</summary>
internal static class CourseTracksTests
{
    public static void Run(Action<bool, string> check)
    {
        var args = CourseCapture.Arguments("s.js", new("https://x/catalogo", Catalog: true, UseOpenBrowser: false, Filter: "-NLW 15"), "o.json");
        check(args.Contains("--catalogo") && args.Contains("--filtro=-NLW 15") && !args.Contains("--somente-lista") && !args.Contains("--navegador-aberto"), "Catalog reading asks the scraper only for names");
        check(CourseCapture.ParseEvent("::studio::{\"tipo\":\"trilha\",\"atual\":2,\"total\":3,\"nome\":\"React\",\"aulas\":3}") is { Ok: true, Current: 2, Total: 3, Title: "React" }, "Catalog progress is parsed");
        var folder = Directory.CreateTempSubdirectory("studio-tracks-").FullName;
        try
        {
            TrackFile File(string name, double seconds)
            {
                var path = Path.Combine(folder, name); System.IO.File.WriteAllText(path, "video");
                return new(path, System.Text.RegularExpressions.Regex.Replace(Path.GetFileNameWithoutExtension(name), @"^\d+ - ", ""), seconds);
            }
            TrackFile[] files = [
                File("001 - Criando as funcionalidades com o JavaScript.mp4", 3733.4), File("002 - Criando o projeto com Spring Boot.mp4", 3000),
                File("005 - Estilizando a aplicação com CSS.mp4", 3803), File("006 - Os 3 pilares do React.mp4", 2400),
                File("009 - Finalizando e subindo o código_.mp4", 2672), File("010 - Aula 1.mp4", 600), File("011 - Consumo de API.mp4", 100), File("012 - Consumo de API (2).mp4", 200)];
            var list = CourseManifest.Validate(new("Catálogo", null, [
                new(1, "Criando as funcionalidades…", "", "01:02:13", "NLW #15 Unite - HTML+CSS+JS"), new(2, "Estilizando a aplicacao com CSS", "", "01:03:23", "NLW #15 Unite - HTML+CSS+JS"),
                new(3, "Finalizando e subindo o código?", "", "00:44:32", "NLW #15 Unite - HTML+CSS+JS"),
                new(4, "Os 3 pilares do React", "", "00:40:01", "NLW #15 Unite - React"), new(5, "Aula 1", "", "00:10:00", "NLW #15 Unite - React"), new(6, "Aula que não tenho", "", "00:05:00", "NLW #15 Unite - React"),
                new(7, "Criando o projeto com Spring Boot", "", "00:20:00", "NLW #15 Unite - Java"), new(8, "Aula 1", "", "00:50:00", "NLW #15 Unite - Java"),
                new(9, "Outra coisa", "", null, "NLW #1")]), allowMissingUrls: true);
            var catalog = TrackCatalog.From("https://exemplo/catalogo", list);
            check(catalog.Trilhas.Select(t => t.Aulas.Count).SequenceEqual([3, 3, 2, 1]), "Catalog groups lessons by track without needing links");
            var saved = Path.Combine(folder, "cache", "catalogo.json"); catalog.Save(saved);
            check(TrackCatalog.Load(saved)?.Trilhas.Count == 4 && TrackCatalog.Load(Path.Combine(folder, "nada.json")) == null, "Last catalog reading is kept for the next list");

            var tracks = new CourseTracks(catalog, files, folder);
            var (html, react, java) = (tracks.Tracks[0], tracks.Tracks[1], tracks.Tracks[2]);
            check(html.Lessons.All(l => l.Match == TrackMatch.Found) && html.Lessons[0].Selected!.File == files[0], "Cut, accented and punctuated titles match the local files");
            check(react.Lessons.Select(l => l.Match).SequenceEqual([TrackMatch.Found, TrackMatch.Found, TrackMatch.Missing]), "Duration gives a repeated title to the right track");
            check(java.Lessons.All(l => l.Match == TrackMatch.Doubt && l.Selected == null), "Same title with another duration is left for the user to decide");
            check(tracks.Visible("", false).Count == 3 && tracks.Visible("", true).Count == 4 && tracks.Visible("nlw react", false).Single() == react && tracks.Visible("spring", false).Single() == java, "Tracks are filtered by files and search");

            var minutes = new CourseTracks(new TrackCatalog("https://exemplo/curso", DateTimeOffset.Now, [new("Módulo 1", [new("1. Consumo de API", "00:01:00"), new("Aula 2 - Os 3 pilares do React", "00:40:00"), new("Criando o projeto com Spring Boot", "00:45:00")])]), files, folder);
            check(minutes.Tracks[0].Lessons.Select(l => l.Match).SequenceEqual([TrackMatch.Found, TrackMatch.Found, TrackMatch.Doubt]), "Sites that number lessons and show only minutes still match by title and rounded duration");
            check(CourseCapture.ParseEvent("::studio::{\"tipo\":\"espera\",\"nome\":\"verificação\"}")!.Text.Contains("pediu verificação"), "A login or human check is explained while reading");

            var course = TrackCatalog.From("https://exemplo/curso", CourseManifest.Validate(new("Web completo", null, [
                new(1, "Consumo de API", "", "00:01:40", "Extra"), new(2, "Os 3 pilares do React", "", "00:40:00", "React"), new(3, "Não baixada", "", null, "Vazio")]), allowMissingUrls: true));
            course.Save(saved);
            var modules = new CourseTracks(TrackCatalog.Load(saved)!, files, folder); var shown = modules.Visible("", false);
            modules.Tracks[1].Marcada = true;
            check(modules.SuggestedName == "Web completo - React" && !CourseTracks.AllMarked(shown), "Modules of one course keep the course name");
            modules.ToggleAll(shown);
            check(modules.SuggestedName == "Web completo" && CourseTracks.AllMarked(shown) && modules.Tracks.Select(t => t.Posicao).SequenceEqual([2, 1, 0]), "All modules with videos are marked at once in the site order");
            modules.ToggleAll(shown); check(modules.Lessons.Count == 0, "Marking all again clears the sequence");

            check(tracks.Blocker != null, "Nothing to build without a track");
            react.Marcada = true; html.Marcada = true; tracks.Move(html, -1);
            check(html.Posicao == 1 && react.Posicao == 2 && tracks.SuggestedName == "NLW #15 Unite - HTML+CSS+JS + React", "Tracks can be put in any sequence");
            var built = tracks.Build(null);
            check(built.Aulas.Select(a => a.Ordem).SequenceEqual([1, 2, 3, 4, 5]) && built.Aulas[0] is { Titulo: "Criando as funcionalidades com o JavaScript", Modulo: "NLW #15 Unite - HTML+CSS+JS", Url: "" } &&
                  built.Aulas[3].Titulo == "Os 3 pilares do React" && built.Aulas[4].ArquivoLocal == files[5].Path && built.PastaLocal == folder, "List follows the chosen sequence and skips lessons without a file");

            java.Marcada = true;
            check(tracks.Blocker!.StartsWith("2 vídeos em dúvida") && Throws(() => tracks.Build(null)), "Doubtful lessons block the list until decided");
            var situations = TrackSituation.List(); string Counts() { tracks.Count(situations); return string.Join(", ", situations.Select(s => s.Text)); }
            check(Counts() == "Todos os vídeos (8), Em dúvida (2), Sem arquivo (1), Com arquivo (5)" && java.Resumo == "0 de 2, 2 dúvidas", "Lessons are counted by file situation");
            tracks.Filter(situations[1]); check(tracks.Shown.SequenceEqual(java.Lessons) && tracks.Lessons.Count == 8, "Only the doubtful lessons are shown, without changing the list");
            java.Lessons[0].Selected = java.Lessons[0].Options.First(o => o.File == files[1]);
            java.Lessons[1].Selected = java.Lessons[1].Options.First(o => o.File == files[5]);
            check(tracks.Blocker!.Contains("mesmo arquivo"), "One file cannot be two lessons");
            check(tracks.Shown.Count == 2 && situations[1].Match == TrackMatch.Doubt && Counts().Contains("Em dúvida (0), Sem arquivo (1), Com arquivo (7)"), "A decided lesson stays in sight until the filter changes");
            tracks.Filter(situations[1]); check(tracks.Shown.Count == 0, "Decided lessons leave the filter when it is applied again");
            tracks.Filter(situations[2]); check(tracks.Shown.Single().Titulo == "Aula que não tenho", "Lessons without a file are shown alone");
            java.Lessons[1].Selected = java.Lessons[1].Options[0];
            check(tracks.Blocker == null && tracks.Build("NLW completo") is { Curso: "NLW completo", Aulas.Count: 6 }, "Whole sequence becomes one list");
            var plan = VideoCompiler.Plan(tracks.Build("NLW completo"), folder, true, CompilationMode.WholeCourse, tracks.Build("NLW completo").Aulas.Select(a => new CompilationInput(a, a.ArquivoLocal!)).ToList());
            check(plan.Single().Inputs.Select(i => i.Path).SequenceEqual([files[0].Path, files[2].Path, files[4].Path, files[3].Path, files[5].Path, files[1].Path]), "Single MP4 joins HTML, React and Java in that order");

            // O JSON se basta: reabre com os vídeos, mesmo sem nenhum link.
            var json = CourseJson.Save(tracks.Build("NLW completo"), folder, direct: true);
            var back = CourseManifest.Import(json);
            check(back.PastaLocal == folder && back.Aulas.Select(a => a.ArquivoLocal).SequenceEqual(tracks.Build(null).Aulas.Select(a => a.ArquivoLocal)) && !File_(json).Contains(folder), "JSON without links imports back with the local videos");
            System.IO.File.WriteAllText(json, File_(json).Replace("\"001 - Criando as funcionalidades com o JavaScript.mp4\"", "\"../fora.mp4\"")); System.IO.File.WriteAllText(Path.Combine(folder, "..", "fora.mp4"), "x");
            check(CourseManifest.Import(json).Aulas[0].ArquivoLocal == null, "JSON cannot point outside its own folder");
            System.IO.File.Delete(Path.Combine(folder, "..", "fora.mp4"));
            var local = new CourseManifest("C", null, [new(1, "A", "")]);
            check(LocalFiles.ForExport(local, folder, _ => files[0].Path).Aulas[0].Arquivo == Path.GetFileName(files[0].Path) && Throws(() => LocalFiles.ForExport(local, Path.Combine(folder, "cache"), _ => files[0].Path)),
                "Exported local list keeps the video of each lesson");
        }
        finally { Directory.Delete(folder, true); }
    }
    private static string File_(string path) => System.IO.File.ReadAllText(path);
    private static bool Throws(Action action) { try { action(); return false; } catch (FormatException) { return true; } }
}
