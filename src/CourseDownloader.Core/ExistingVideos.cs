using System.Text.RegularExpressions;

namespace CourseDownloader.Core;

public sealed record VideoMatch(string Path, bool Exact, string Title);

public static class ExistingVideos
{
    private static readonly StringComparer PathComparer = OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

    /// <summary>Arquivos já ligados a uma aula da tabela. Depois de mudar a ordem, o número no nome pode coincidir com o de outra aula.</summary>
    public static HashSet<string> Owned(IEnumerable<string?> paths) => paths.OfType<string>().ToHashSet(PathComparer);

    /// <summary>Impede que uma aula seja dada como baixada por causa de um arquivo de mesmo nome que é de outra.</summary>
    public static void EnsureNotOwned(string folder, Lesson lesson, IReadOnlySet<string> owned, string extension)
    {
        var target = Path.Combine(folder, CourseManifest.FileStem(lesson) + extension);
        if (owned.Contains(target) && IsUsable(target))
            throw new FormatException($"Vídeo {lesson.Ordem}: o arquivo \"{Path.GetFileName(target)}\" já é de outro vídeo da tabela. Mude o título de um dos dois para baixar.");
    }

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

    /// <param name="owned">Arquivos ligados a outras aulas, que não servem para esta.</param>
    public static VideoMatch? Find(string root, CourseManifest manifest, Lesson lesson, bool direct = false, string extension = ".mp4", IReadOnlySet<string>? owned = null)
    {
        var target = Locate(root, manifest, lesson, direct, extension);
        if (IsUsable(target) && owned?.Contains(target) != true) return new(target, true, lesson.Titulo);
        // Only inspect the selected module directory. Never match by ordinal across unrelated modules.
        var folder = manifest.Destination(root, lesson, direct);
        var candidates = Candidates(folder, lesson.Ordem, extension).Where(p => owned?.Contains(p) != true).ToList();
        if (candidates.Count != 1) return null;
        var candidate = candidates[0];
        var title = Regex.Replace(Path.GetFileNameWithoutExtension(candidate), @"^\d+\s*-\s*", "");
        return string.Equals(Path.GetFileName(candidate), CourseManifest.FileStem(lesson with { Titulo = title }) + extension, StringComparison.OrdinalIgnoreCase) ? new(candidate, false, title) : null;
    }

    /// <summary>Vídeos da lista que já foram baixados com outro número ou nome, para não baixar de novo. Devolve o arquivo de cada aula de
    /// <paramref name="missing"/>, na mesma ordem, ou null para a que falta baixar.
    /// Vale o link com que o Studio baixou o arquivo, em qualquer subpasta do curso; sem essa prova, só o mesmo título completo na pasta da
    /// aula. Número igual com outro título é outro vídeo: várias playlists na mesma pasta começam todas do 001.</summary>
    /// <param name="missing">Aulas sem arquivo com o nome esperado (<see cref="Find"/> exato).</param>
    /// <param name="savedLink">Link guardado de um arquivo baixado pelo Studio, ou null.</param>
    public static string?[] FindDownloaded(string root, CourseManifest manifest, IReadOnlyList<Lesson> missing, Func<string, string?> savedLink,
        bool direct = false, string extension = ".mp4", IReadOnlySet<string>? owned = null)
    {
        var found = new string?[missing.Count];
        if (missing.Count == 0) return found;
        var taken = new HashSet<string>(owned ?? new HashSet<string>(), PathComparer);
        var waiting = missing.Select(a => a.Ordem).ToHashSet();
        // O arquivo com o nome exato de outra aula da tabela é dela.
        foreach (var lesson in manifest.Aulas.Where(a => !waiting.Contains(a.Ordem))) taken.Add(Locate(root, manifest, lesson, direct, extension));
        var files = LocalLibrary.Files(manifest.CourseDirectory(root, direct), extension).Where(p => !taken.Contains(p))
            .Select(p => (Path: p, Link: LinkKey(savedLink(p)))).ToList();
        if (files.Count == 0) return found;

        var links = files.Where(f => f.Link != null).GroupBy(f => f.Link!, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First().Path, StringComparer.Ordinal);
        for (var i = 0; i < missing.Count; i++)
            if (LinkKey(missing[i].Url) is { } link && links.Remove(link, out var path)) { found[i] = path; taken.Add(path); }

        var repeated = manifest.Aulas.GroupBy(a => TitleKey(a.Titulo)).Where(g => g.Count() > 1).Select(g => g.Key).ToHashSet(StringComparer.Ordinal);
        var titles = files.Where(f => !taken.Contains(f.Path))
            .ToLookup(f => TitleKey(Regex.Replace(Path.GetFileNameWithoutExtension(f.Path), @"^\d+\s*-\s*", "")), StringComparer.Ordinal);
        for (var i = 0; i < missing.Count; i++)
        {
            var title = TitleKey(missing[i].Titulo);
            if (found[i] != null || !IsDistinctive(missing[i].Titulo) || repeated.Contains(title)) continue;
            var folder = manifest.Destination(root, missing[i], direct);
            var same = titles[title].Where(f => PathComparer.Equals(Path.GetDirectoryName(f.Path), Path.TrimEndingDirectorySeparator(folder))).ToList();
            // No YouTube o ID não muda: link guardado diferente é outro vídeo com o mesmo título. Nos outros sites o link costuma ser temporário.
            if (same.Count == 1 && !(same[0].Link is { } saved && MediaSources.IsYouTube(saved) && MediaSources.IsYouTube(missing[i].Url ?? ""))) found[i] = same[0].Path;
        }
        return found;
    }

    /// <summary>Aviso do fim da fila: quantos vídeos da lista não foram baixados de novo.</summary>
    public static string SkippedNotice(int count) => count switch
    {
        <= 0 => "",
        1 => "1 vídeo que você já tinha foi ignorado.",
        _ => $"{count} vídeos que você já tinha foram ignorados."
    };

    private static string? LinkKey(string? url) => string.IsNullOrWhiteSpace(url) ? null : ListImport.Key(new Lesson(1, "", url));
    private static string TitleKey(string title) => string.Concat(CourseManifest.SafeName(title).Normalize().Where(char.IsLetterOrDigit)).ToLowerInvariant();
    /// <summary>"Aula 003" ou "Introdução" se repetem entre cursos; sem o link, não provam que é o mesmo vídeo.</summary>
    private static bool IsDistinctive(string title) => Regex.Matches(title, @"\p{L}{2,}").Count >= 2 && TitleKey(title).Length >= 8;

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
