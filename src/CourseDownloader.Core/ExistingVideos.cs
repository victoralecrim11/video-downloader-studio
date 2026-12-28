using System.Text.RegularExpressions;

namespace CourseDownloader.Core;

public sealed record VideoMatch(string Path, bool Exact, string Title);

public static class ExistingVideos
{
    public static bool IsUsable(string path) => File.Exists(path) && new FileInfo(path).Length > 0;

    /// <summary>Arquivo da aula: na organização escolhida (soltas ou em subpastas por módulo) ou, se já foi baixado na outra, onde ele está.
    /// Mudar a opção nunca faz baixar de novo nem move arquivos. Sem arquivo, devolve o caminho em que ele será baixado.</summary>
    public static string Locate(string root, CourseManifest manifest, Lesson lesson, bool direct = false, string extension = ".mp4")
    {
        var name = CourseManifest.FileStem(lesson) + extension;
        var expected = Path.Combine(manifest.Destination(root, lesson, direct), name);
        if (IsUsable(expected)) return expected;
        var other = Path.Combine((manifest with { SemSubpastas = !manifest.SemSubpastas }).Destination(root, lesson, direct), name);
        if (IsUsable(other)) return other;
        // Baixada para uma união que ainda não terminou.
        var temporary = Path.Combine(UnitedDownloads.Folder(manifest, root, direct), name);
        return IsUsable(temporary) ? temporary : expected;
    }

    public static VideoMatch? Find(string root, CourseManifest manifest, Lesson lesson, bool direct = false, string extension = ".mp4")
    {
        var target = Locate(root, manifest, lesson, direct, extension);
        if (IsUsable(target)) return new(target, true, lesson.Titulo);
        // Only inspect the selected module directory. Never match by ordinal across unrelated modules.
        var folder = manifest.Destination(root, lesson, direct);
        var candidates = Candidates(folder, lesson.Ordem, extension);
        if (candidates.Count != 1) return null;
        var candidate = candidates[0];
        var title = Regex.Replace(Path.GetFileNameWithoutExtension(candidate), @"^\d+\s*-\s*", "");
        return string.Equals(Path.GetFileName(candidate), CourseManifest.FileStem(lesson with { Titulo = title }) + extension, StringComparison.OrdinalIgnoreCase) ? new(candidate, false, title) : null;
    }

    public static List<string> Candidates(string folder, int order, string extension = ".mp4")
    {
        if (!Directory.Exists(folder)) return [];
        return Directory.EnumerateFiles(folder, "*" + extension, SearchOption.TopDirectoryOnly)
            .Where(p => IsUsable(p) && Regex.Match(Path.GetFileNameWithoutExtension(p), @"^(\d+)\s*-\s*") is { Success: true } m
                && int.TryParse(m.Groups[1].Value, out var n) && n == order).ToList();
    }

    public static int Count(string directory)
    {
        if (!Directory.Exists(directory)) return 0;
        return Directory.EnumerateFiles(directory, "*.mp4", SearchOption.TopDirectoryOnly).Count(IsUsable);
    }

    public static string NormalizeRoot(string path)
    {
        var value = path.Trim().Trim('"');
        if (string.IsNullOrWhiteSpace(value) || !Path.IsPathFullyQualified(value))
            throw new FormatException("Informe um caminho absoluto para a pasta de destino.");
        return Path.GetFullPath(value);
    }
}
