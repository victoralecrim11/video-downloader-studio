using System.Text.Encodings.Web;
using System.Text.Json;

namespace CourseDownloader.Core;

/// <summary>JSON do curso gravado sozinho na pasta do curso depois da captura. Como no Exportar JSON, sai sem cookies nem cabeçalhos.</summary>
public static class CourseJson
{
    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    /// <summary>Grava "Nome do curso.json" na pasta do curso (a mesma dos vídeos) e devolve o caminho.
    /// Uma nova captura atualiza o arquivo do mesmo curso; qualquer outro arquivo com esse nome fica como está e o novo ganha " (2)".</summary>
    public static string Save(CourseManifest manifest, string root, bool direct)
    {
        var folder = manifest.CourseDirectory(ExistingVideos.NormalizeRoot(root), direct);
        Directory.CreateDirectory(folder);
        var path = PathFor(folder, manifest.Curso);
        var temp = Path.Combine(folder, $".{Guid.NewGuid():N}.tmp");
        try
        {
            File.WriteAllText(temp, JsonSerializer.Serialize(manifest.WithoutCapturedHeaders(), Options));
            File.Move(temp, path, overwrite: true);
        }
        finally { File.Delete(temp); }
        return path;
    }

    /// <summary>Nome sugerido em Exportar JSON: o do curso, sem os caracteres que o sistema não aceita.</summary>
    public static string SuggestedFile(string? course) => (string.IsNullOrWhiteSpace(course) ? "curso" : CourseManifest.SafeName(course)) + ".json";

    private static string PathFor(string folder, string course)
    {
        var name = CourseManifest.SafeName(course);
        var path = Path.Combine(folder, name + ".json");
        for (var n = 2; Path.Exists(path) && !IsSameCourse(path, course); n++) path = Path.Combine(folder, $"{name} ({n}).json");
        return path;
    }

    /// <summary>Grava o JSON e devolve a frase para o resumo da captura. Uma falha aqui não desfaz a importação.</summary>
    /// <param name="partial">Captura parada no meio: não troca um JSON do mesmo curso que tenha mais aulas.</param>
    public static string SaveAndDescribe(Func<CourseManifest> manifest, Func<string> root, bool direct, bool partial = false)
    {
        try
        {
            if (partial && SavedLessons(manifest(), root(), direct) > manifest().Aulas.Count) return " O JSON deste curso que já está na pasta tem mais vídeos e foi mantido.";
            return $" JSON salvo em {Save(manifest(), root(), direct)}.";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or FormatException or ArgumentException or NotSupportedException)
        { return $" Os vídeos estão na tabela, mas o JSON não foi salvo: {ex.Message} Use Exportar JSON."; }
    }

    private static int SavedLessons(CourseManifest manifest, string root, bool direct)
    {
        var path = PathFor(manifest.CourseDirectory(ExistingVideos.NormalizeRoot(root), direct), manifest.Curso);
        if (!File.Exists(path)) return 0;
        using var json = JsonDocument.Parse(File.ReadAllText(path)); // PathFor só devolve um arquivo existente se ele for deste curso
        return json.RootElement.GetProperty("aulas") is { ValueKind: JsonValueKind.Array } lessons ? lessons.GetArrayLength() : 0;
    }

    /// <summary>Leva os módulos da tabela para o JSON do curso que já está na pasta, sem tocar nos links. Devolve o caminho, ou null se não há JSON desse curso.</summary>
    public static string? UpdateModules(string course, IReadOnlyList<Lesson> lessons, string root, bool direct)
    {
        var folder = new CourseManifest(course, null, []).CourseDirectory(ExistingVideos.NormalizeRoot(root), direct);
        var path = PathFor(folder, course);
        if (!File.Exists(path)) return null;
        var saved = JsonSerializer.Deserialize<CourseManifest>(File.ReadAllText(path), new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
        if (saved?.Aulas is not { Count: > 0 } || saved.Aulas.Any(a => a is not { Titulo: not null })) return null;
        var (updated, matched) = CourseManifest.FillModules(saved.Aulas, lessons);
        return matched > 0 ? Save(saved with { Aulas = updated }, root, direct) : null;
    }

    /// <summary>Atualiza os módulos do JSON da pasta e devolve a frase para o resumo. Uma falha aqui não desfaz a tabela.</summary>
    public static string UpdateAndDescribe(string course, IReadOnlyList<Lesson> lessons, Func<string> root, bool direct)
    {
        try { return UpdateModules(course, lessons, root(), direct) is { } path ? $" Módulos gravados também em {path}." : ""; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or FormatException or ArgumentException or NotSupportedException)
        { return $" Os módulos estão na tabela, mas o JSON da pasta não foi atualizado: {ex.Message}"; }
    }

    /// <summary>Recupera, do JSON do curso que está na pasta, o módulo das aulas cujo arquivo tem o mesmo nome.</summary>
    internal static List<LocalVideo> RestoreModules(string folder, List<LocalVideo> videos)
    {
        if (videos.Count == 0 || videos.Any(v => !string.IsNullOrWhiteSpace(v.Lesson.Modulo))) return videos;
        foreach (var path in Directory.EnumerateFiles(folder, "*.json", SearchOption.TopDirectoryOnly).Where(p => new FileInfo(p).Length < 20_000_000))
        {
            try
            {
                var course = JsonSerializer.Deserialize<CourseManifest>(File.ReadAllText(path), new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
                var modules = (course?.Aulas ?? []).Where(a => a is { Titulo: not null }).Select(a => a.WithModule()).Where(a => !string.IsNullOrWhiteSpace(a.Modulo))
                    .GroupBy(CourseManifest.FileStem, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First().Modulo!.Trim(), StringComparer.OrdinalIgnoreCase);
                if (!videos.Any(v => modules.ContainsKey(Path.GetFileNameWithoutExtension(v.Path))))
                {
                    // Aulas baixadas depois de mudar a ordem têm outro número no nome: casa pelo título.
                    var (filled, matched) = CourseManifest.FillModules(videos.Select(v => v.Lesson).ToList(), (course?.Aulas ?? []).Where(a => a is { Titulo: not null }).ToList());
                    if (matched * 2 <= videos.Count) continue;
                    return videos.Select((v, i) => v with { Lesson = filled[i] }).ToList();
                }
                return videos.Select(v => modules.TryGetValue(Path.GetFileNameWithoutExtension(v.Path), out var module) ? v with { Lesson = v.Lesson with { Modulo = module } } : v).ToList();
            }
            catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException) { }
        }
        return videos;
    }

    private static bool IsSameCourse(string path, string course)
    {
        try
        {
            using var json = JsonDocument.Parse(File.ReadAllText(path));
            return json.RootElement.ValueKind == JsonValueKind.Object && json.RootElement.TryGetProperty("aulas", out _) &&
                json.RootElement.TryGetProperty("curso", out var name) && name.ValueKind == JsonValueKind.String && name.GetString() == course;
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException) { return false; }
    }
}
