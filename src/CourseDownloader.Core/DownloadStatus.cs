namespace CourseDownloader.Core;

/// <summary>Situações de sucesso devolvidas por <see cref="DownloadEngine.DownloadAsync"/>.</summary>
public static class DownloadStatus
{
    public const string Completed = "Concluído";

    /// <summary>
    /// Gravação ao vivo salva, mas encerrada pelo servidor (403, 404, conexão) antes do fim da live
    /// ou do "Parar e salvar". Continua sendo um sucesso: o trecho gravado está no arquivo final.
    /// </summary>
    public static string LiveInterrupted(string reason) => $"{Completed} (a gravação parou antes: {reason})";

    /// <summary>Verdadeiro para "Concluído" e para as variantes com observação entre parênteses.</summary>
    public static bool IsCompleted(string? status) =>
        status == Completed || status?.StartsWith(Completed + " (", StringComparison.Ordinal) == true;
}
