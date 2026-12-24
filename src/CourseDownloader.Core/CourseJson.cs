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
        var name = CourseManifest.SafeName(manifest.Curso);
        var path = Path.Combine(folder, name + ".json");
        for (var n = 2; Path.Exists(path) && !IsSameCourse(path, manifest.Curso); n++) path = Path.Combine(folder, $"{name} ({n}).json");
        var temp = Path.Combine(folder, $".{Guid.NewGuid():N}.tmp");
        try
        {
            File.WriteAllText(temp, JsonSerializer.Serialize(manifest.WithoutCapturedHeaders(), Options));
            File.Move(temp, path, overwrite: true);
        }
        finally { File.Delete(temp); }
        return path;
    }

    /// <summary>Grava o JSON e devolve a frase para o resumo da captura. Uma falha aqui não desfaz a importação.</summary>
    public static string SaveAndDescribe(Func<CourseManifest> manifest, Func<string> root, bool direct)
    {
        try { return $" JSON salvo em {Save(manifest(), root(), direct)}."; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or FormatException or ArgumentException or NotSupportedException)
        { return $" As aulas estão na tabela, mas o JSON não foi salvo: {ex.Message} Use Exportar JSON."; }
    }

    /// <summary>Recupera, do JSON do curso que está na pasta, o módulo visto na captura das aulas cujo arquivo tem o mesmo nome.</summary>
    internal static List<LocalVideo> RestoreLevels(string folder, List<LocalVideo> videos)
    {
        if (videos.Count == 0 || videos.Any(v => !string.IsNullOrWhiteSpace(v.Lesson.Modulo))) return videos;
        foreach (var path in Directory.EnumerateFiles(folder, "*.json", SearchOption.TopDirectoryOnly).Where(p => new FileInfo(p).Length < 20_000_000))
        {
            try
            {
                var course = JsonSerializer.Deserialize<CourseManifest>(File.ReadAllText(path), new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
                var levels = (course?.Aulas ?? []).Where(a => a is { Titulo: not null } && !string.IsNullOrWhiteSpace(a.Nivel))
                    .GroupBy(CourseManifest.FileStem, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First().Nivel, StringComparer.OrdinalIgnoreCase);
                if (!videos.Any(v => levels.ContainsKey(Path.GetFileNameWithoutExtension(v.Path)))) continue;
                return videos.Select(v => levels.TryGetValue(Path.GetFileNameWithoutExtension(v.Path), out var level) ? v with { Lesson = v.Lesson with { Nivel = level } } : v).ToList();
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
