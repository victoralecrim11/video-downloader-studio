using System.ComponentModel;
using System.Net.Http;
using System.Text;

namespace CourseDownloader.Core;

/// <summary>Uma linha que falhou, com o motivo já explicado em linguagem simples.</summary>
public sealed record FailedItem(int Order, string Title, string Reason);

/// <summary>
/// Aviso mostrado ao passar o cursor nos totais: quais vídeos falharam e por quê, agrupados pelo motivo.
/// </summary>
public static class FailureReport
{
    public const int MaxTitles = 10;
    private const string Failed = "Falhou";
    private const string Unknown = "Motivo não informado.";

    /// <summary>
    /// Texto da coluna Situação. A mensagem original de um erro inesperado não é mostrada, porque pode conter o link do vídeo.
    /// </summary>
    public static string Status(Exception error)
    {
        var reason = error switch
        {
            IOException or FormatException => error.Message.ReplaceLineEndings(" ").Trim(),
            HttpRequestException => "Não foi possível conectar ao servidor. Confira a internet, VPN ou proxy e tente de novo.",
            UnauthorizedAccessException => "Sem permissão para gravar na pasta. Confira a permissão da pasta de destino ou escolha outra.",
            Win32Exception => "O motor de download não abriu. Confira os caminhos em Configurações.",
            _ => $"Erro inesperado. Tente novamente; se voltar a acontecer, informe o tipo do erro: {error.GetType().Name}."
        };
        return reason.Length == 0 ? Failed : $"{Failed}: " + (reason.Length > 300 ? reason[..300] + "…" : reason);
    }

    public static bool IsFailure(string status) => status.StartsWith(Failed, StringComparison.Ordinal);

    /// <summary>Larguras da coluna Situação: a normal e a que mostra por inteiro o motivo de uma falha.</summary>
    public const double ColumnWidth = 190, FailureColumnWidth = 410;

    /// <summary>
    /// O que a coluna Situação mostra: numa falha ou pausa do YouTube, só a primeira frase, que é o motivo. O texto completo, com o que fazer, fica no aviso sob o cursor.
    /// </summary>
    public static string Short(string status)
    {
        if (!IsFailure(status) && !YouTubePace.IsPauseStatus(status)) return status;
        var end = status.IndexOf(". ", StringComparison.Ordinal);
        return (end < 0 ? status : status[..end]).TrimEnd('.');
    }

    /// <summary>Aviso dos downloads, a partir da Situação de cada aula. Null quando nenhuma falhou.</summary>
    public static string? Downloads(IEnumerable<(int Order, string Title, string Status)> rows) =>
        Text("1 vídeo falhou ao baixar", "vídeos falharam ao baixar", rows.Where(r => IsFailure(r.Status))
            .Select(r => new FailedItem(r.Order, r.Title, r.Status[Failed.Length..].TrimStart(':', ' '))));

    public static string? Uploads(IEnumerable<FailedItem> rows) =>
        Text("1 vídeo falhou ao enviar", "vídeos falharam ao enviar", rows);

    public static string? Unconfirmed(IEnumerable<FailedItem> rows) =>
        Text("1 envio não confirmado ou cancelado", "envios não confirmados ou cancelados", rows);

    public static string? Limited(IEnumerable<FailedItem> rows) =>
        Text("1 vídeo aguardando limite", "vídeos aguardando limite", rows);

    public static string? Playlists(IEnumerable<FailedItem> rows) =>
        Text("1 vídeo fora da playlist", "vídeos fora da playlist", rows);

    private static string? Text(string one, string many, IEnumerable<FailedItem> rows)
    {
        var items = rows.ToList();
        if (items.Count == 0) return null;
        var text = new StringBuilder(items.Count == 1 ? one : $"{items.Count} {many}").Append(':');
        var shown = 0;
        // O motivo mais comum vem primeiro: normalmente é ele que resolve a maioria.
        foreach (var group in items.GroupBy(i => string.IsNullOrWhiteSpace(i.Reason) ? Unknown : i.Reason.Trim()).OrderByDescending(g => g.Count()))
        {
            if (shown == MaxTitles) break;
            text.Append("\n\n").Append(group.Key);
            foreach (var item in group.OrderBy(i => i.Order).Take(MaxTitles - shown))
            {
                text.Append("\n• ").Append(item.Order).Append(" - ").Append(item.Title.Length > 80 ? item.Title[..80] + "…" : item.Title);
                shown++;
            }
        }
        if (items.Count > shown) text.Append($"\n\n… e mais {items.Count - shown}. Veja a coluna Situação da tabela.");
        return text.ToString();
    }
}
