namespace CourseDownloader.Core;

public enum ListImportChoice { Cancel, Add, Replace }

/// <summary>Regras, iguais no Windows e no Linux, para uma lista que chega com a biblioteca já ocupada: somar ao fim ou trocar.
/// Nos dois casos o link repetido é descartado e nenhum arquivo é apagado.</summary>
public static class ListImport
{
    public const string Title = "Importar vídeos", AddLabel = "Adicionar à lista", ReplaceLabel = "Substituir lista", CancelLabel = "Cancelar";

    /// <summary>O que identifica o vídeo: o link (no YouTube, sempre pelo ID) ou, sem link, o arquivo. Null quando não há nenhum dos dois.</summary>
    public static string? Key(Lesson lesson)
    {
        var url = (lesson.Url ?? "").Trim();
        if (url.Length == 0) return lesson.ArquivoLocal ?? lesson.Arquivo;
        try { return MediaSources.IsYouTube(url) ? MediaSources.YouTubeUrl(url, false) : url; }
        catch (FormatException) { return url; }
    }

    /// <summary>Vídeos da lista que ainda não estão na tabela, numerados a partir do último dela.</summary>
    public static List<Lesson> NewLessons(IReadOnlyList<Lesson> table, IReadOnlyList<Lesson> found)
    {
        var known = table.Select(Key).OfType<string>().ToHashSet(StringComparer.Ordinal);
        var next = table.Count == 0 ? 1 : table.Max(a => a.Ordem) + 1;
        return found.Where(a => Key(a) is not { } key || known.Add(key)).Select((a, i) => a with { Ordem = next + i }).ToList();
    }

    /// <summary>A lista para somar à tabela: cada aula leva o módulo padrão da lista de origem, porque o da tabela é de outra.</summary>
    public static List<Lesson> ToAdd(IReadOnlyList<Lesson> table, CourseManifest list) => NewLessons(table, list.Aulas)
        .Select(a => string.IsNullOrWhiteSpace(a.WithModule().Modulo) && !string.IsNullOrWhiteSpace(list.Modulo) ? a with { Modulo = list.Modulo.Trim(), Nivel = null } : a).ToList();

    /// <summary>A lista para ocupar a tabela, sem os links que se repetem dentro dela.</summary>
    public static CourseManifest WithoutRepeated(CourseManifest list)
    {
        var known = new HashSet<string>(StringComparer.Ordinal);
        var lessons = list.Aulas.Where(a => Key(a) is not { } key || known.Add(key)).ToList();
        return lessons.Count == list.Aulas.Count ? list
            : list with { Aulas = lessons, UrlsRepetidasRemovidas = list.UrlsRepetidasRemovidas + list.Aulas.Count - lessons.Count };
    }

    public static string Prompt(int rows, int total, int added)
    {
        var repeated = total - added;
        return $"A biblioteca já tem {Videos(rows)}. Você pode adicionar {(total == 1 ? "o vídeo escolhido" : $"os {total} escolhidos")} ao fim da lista ou substituir a lista atual." +
            (repeated == 0 ? "" : added == 0 ? (total == 1 ? "\n\nEsse vídeo já está na lista; não há nada novo para adicionar." : "\n\nTodos já estão na lista; não há nada novo para adicionar.")
                : $"\n\n{(repeated == 1 ? "1 link repetido será descartado" : $"{repeated} links repetidos serão descartados")} ao adicionar.") +
            "\n\nNenhum arquivo baixado será apagado.";
    }
    private static string Videos(int count) => count == 1 ? "1 vídeo" : $"{count} vídeos";
}
