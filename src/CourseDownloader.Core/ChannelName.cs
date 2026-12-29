namespace CourseDownloader.Core;

/// <summary>
/// Nome de um canal do YouTube na tela. Contas da mesma pessoa costumam ter o mesmo título;
/// o identificador (@conta) é o que as diferencia. Sem ele, aparece o ID do canal.
/// </summary>
public static class ChannelName
{
    public static string Label(string? title, string? handle, string id)
    {
        title = title?.Trim() ?? "";
        handle = handle?.Trim() ?? "";
        if (title == id) title = "";
        if (handle.Length > 0) return title.Length > 0 ? $"{handle} — {title}" : handle;
        return title.Length > 0 ? $"{title} ({id})" : id;
    }

    public static string Connected(string label) => "Conectado como: " + label;
}
