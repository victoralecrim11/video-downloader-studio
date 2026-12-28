using System.Text.Json;
using CourseDownloader.Core;

/// <summary>Mudar a ordem das aulas: quem se move, quais números mudam e o vínculo com arquivos já baixados e unidos.</summary>
internal static class LessonOrderTests
{
    public static void Run(Action<bool, string> check)
    {
        var letters = "ABCDEF".ToList();
        static HashSet<char> Pick(string s) => [.. s];
        string Shift(string s, bool up) => string.Concat(LessonOrder.Shift(letters, Pick(s), up));
        string Drop(string s, int gap) => string.Concat(LessonOrder.Drop(letters, Pick(s), gap));
        check(Shift("C", true) == "ACBDEF" && Shift("C", false) == "ABDCEF" && Shift("BC", true) == "BCADEF" && Shift("BC", false) == "ADBCEF", "Subir e descer uma ou várias aulas");
        check(Shift("A", true) == "ABCDEF" && Shift("ABD", true) == "ABDCEF" && Shift("EF", false) == "ABCDEF", "No limite da tabela a seleção não troca de ordem entre si");
        check(Drop("F", 0) == "FABCDE" && Drop("A", 6) == "BCDEFA" && Drop("AE", 3) == "BCAEDF" && Drop("C", 2) == "ABCDEF" && Drop("C", 3) == "ABCDEF", "Arrastar junta as aulas selecionadas no ponto escolhido");
        string To(string s, int number, params int[] orders) => string.Concat(LessonOrder.MoveTo(letters, Pick(s), c => orders.Length == 0 ? c - 'A' + 1 : orders[c - 'A'], number));
        check(To("F", 2) == "AFBCDE" && To("AB", 3) == "CDABEF" && To("A", 99) == "BCDEFA" && To("C", 1) == "CABDEF" && To("A", 20, 10, 11, 20, 21, 30, 31) == "BCADEF", "Mover para um número");
        check(LessonOrder.Numbers([7, 5, 9], n => n).SequenceEqual([5, 7, 9]) && LessonOrder.Numbers([2, 2, 0], n => n).SequenceEqual([1, 2, 3]), "Números existentes são reaproveitados; repetidos são refeitos");

        var root = Directory.CreateTempSubdirectory("studio-ordem-").FullName;
        try
        {
            // "Introdução" existe em dois módulos: depois da troca, o arquivo da primeira tem o nome que a segunda usaria.
            var before = new CourseManifest("Curso", null, [new(1, "Introdução", "https://x/1.m3u8"), new(2, "Introdução", "https://x/2.m3u8"), new(3, "Fim", "https://x/3.m3u8")]);
            var folder = before.CourseDirectory(root);
            Directory.CreateDirectory(folder);
            var first = Path.Combine(folder, "001 - Introdução.mp4");
            File.WriteAllText(first, "vídeo");
            var swapped = before.Aulas[1] with { Ordem = 1 };
            var owned = ExistingVideos.Owned([first, null]);
            check(ExistingVideos.Find(root, before, swapped) is { Exact: true } && ExistingVideos.Find(root, before, swapped, owned: owned) == null
                && ExistingVideos.Find(root, before, before.Aulas[2] with { Ordem = 1 }, owned: owned) == null, "Arquivo de uma aula não é oferecido a outra que recebeu o número dele");
            try { ExistingVideos.EnsureNotOwned(folder, swapped, owned, ".mp4"); check(false, "Conflito de nome não detectado"); }
            catch (FormatException ex) { check(ex.Message.Contains("Mude o título"), "Conflito de nome é avisado antes de baixar"); }
            ExistingVideos.EnsureNotOwned(folder, before.Aulas[2], owned, ".mp4");

            var staging = UnitedDownloads.Folder(before, root, false);
            Directory.CreateDirectory(staging);
            var old = Path.Combine(staging, "003 - Fim.mp4");
            File.WriteAllText(old, "fim");
            var reordered = before with { Aulas = [before.Aulas[2] with { Ordem = 1 }, before.Aulas[0] with { Ordem = 2 }, before.Aulas[1] with { Ordem = 3 }] };
            check(UnitedDownloads.Release(reordered, root, false, new Dictionary<int, string> { [1] = old, [2] = first }) is [var move] && move.From == old
                && move.To == Path.Combine(folder, "001 - Fim.mp4") && File.Exists(move.To), "Aula temporária reordenada vai para a pasta do curso com o número novo");

            var modules = new CourseManifest("Módulos", null, [new(1, "A", "", Modulo: "Um"), new(2, "B", "", Modulo: "Dois")]) { SemSubpastas = true };
            var done = Path.Combine(modules.CourseDirectory(root), ".compilados", "002 - Dois.mp4");
            Directory.CreateDirectory(Path.GetDirectoryName(done)!);
            File.WriteAllText(done, "unido");
            var inverted = modules with { Aulas = [new(1, "B", "", Modulo: "Dois"), new(2, "A", "", Modulo: "Um")] };
            check(UnitedDownloads.Find(inverted, root, false, CompilationMode.PerModule) is { Count: 1 } united && united[1] == done
                && UnitedDownloads.Pending(inverted, root, false, CompilationMode.PerModule, a => a.Titulo) is [{ Inputs: [{ Path: "A" }] }]
                && UnitedDownloads.Find(inverted, root, false, CompilationMode.PerModule, wholeList: false).Count == 0, "Módulo já unido continua valendo quando muda de posição");

            var local = Path.Combine(root, "local");
            Directory.CreateDirectory(local);
            File.WriteAllText(Path.Combine(local, "001 - Rotas.mp4"), "x"); File.WriteAllText(Path.Combine(local, "002 - Setup.mp4"), "x");
            var json = new CourseManifest("local", null, [new(1, "Setup", "https://x/1.m3u8", Modulo: "Base"), new(2, "Rotas", "https://x/2.m3u8", Modulo: "API")]);
            File.WriteAllText(Path.Combine(local, "local.json"), JsonSerializer.Serialize(json));
            check(LocalLibrary.Read(local, true).Select(v => v.Lesson.Modulo).SequenceEqual(["API", "Base"]), "Módulos do JSON voltam mesmo com as aulas em outra ordem");
        }
        finally { Directory.Delete(root, true); }
    }
}
