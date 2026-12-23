namespace CourseDownloader.Core;

/// <summary>
/// Quantas partes de um mesmo vídeo são baixadas ao mesmo tempo. Servidores de vídeo costumam limitar a
/// velocidade de cada conexão, então mais conexões por aula aproveitam melhor a internet.
/// </summary>
public static class DownloadConnections
{
    /// <summary>Valor usado até a v1.1.55 e ao continuar um download que o servidor recusou com mais conexões.</summary>
    public const int Safe = 4;
    private const int PerLesson = 16;
    private const int Total = 32;

    /// <summary>Conexões por aula: 16 com até duas aulas em paralelo e menos conforme a fila cresce, para não sobrecarregar o servidor.</summary>
    /// <param name="limit">Limite de downloads simultâneos; null é ilimitado.</param>
    /// <param name="lessons">Aulas na fila: uma aula sozinha usa o máximo mesmo com limite alto.</param>
    public static int PerDownload(int? limit, int lessons)
        => Math.Clamp(Total / Math.Max(1, Math.Min(limit ?? int.MaxValue, lessons)), Safe, PerLesson);

    /// <summary>Partes simultâneas do yt-dlp (o padrão dele é uma por vez). Só afeta vídeos divididos em partes.</summary>
    internal static readonly string[] YtDlpArguments = ["--concurrent-fragments", "4"];
}
