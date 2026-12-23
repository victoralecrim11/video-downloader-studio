using System.Globalization;
using System.Text.RegularExpressions;

namespace CourseDownloader.Core;

/// <summary>
/// Progresso do FFmpeg nos links diretos e DASH, a partir de <c>-progress pipe:1</c> e do cabeçalho da origem.
/// O FFmpeg não informa bytes recebidos: a velocidade é a taxa de bits da origem vezes o ritmo de leitura.
/// Sem taxa de bits (comum em DASH) a velocidade fica desconhecida; sem duração, também a porcentagem.
/// </summary>
public sealed class FfmpegProgress(Func<TimeSpan> clock)
{
    // "level+" marca cada linha com [info], [error]..., para os metadados da origem não passarem por falha.
    public static readonly string[] Arguments = ["-loglevel", "level+info", "-nostats", "-progress", "pipe:1"];

    private static readonly Regex Header = new(@"^\[info\]\s*Duration: (?<duration>\d+:\d{2}:\d{2}(?:\.\d+)?|N/A).*?bitrate: (?:(?<rate>\d+) kb/s|N/A)",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);
    private static readonly Regex Informational = new(@"^(?:\[[^\]]* @ [^\]]*\] )*\[(?:info|verbose|debug)\]", RegexOptions.Compiled | RegexOptions.CultureInvariant);
    private readonly object sync = new();
    private TimeSpan? duration;
    private double? sourceBytesPerSecond;

    /// <summary>Linha do stderr. Devolve false quando é um aviso ou erro que ajuda a explicar uma falha.</summary>
    public bool Observe(string line)
    {
        var match = Header.Match(line);
        if (match.Success) lock (sync)
        {
            if (duration == null && TimeSpan.TryParse(match.Groups["duration"].Value, CultureInfo.InvariantCulture, out var total) && total > TimeSpan.Zero) duration = total;
            if (sourceBytesPerSecond == null && match.Groups["rate"].Success) sourceBytesPerSecond = double.Parse(match.Groups["rate"].Value, CultureInfo.InvariantCulture) * 1000 / 8;
        }
        return Informational.IsMatch(line);
    }

    /// <summary>Linha "chave=valor" do stdout; só out_time_us gera amostra.</summary>
    public DownloadTelemetry? Parse(string line)
    {
        if (!line.StartsWith("out_time_us=", StringComparison.Ordinal) ||
            !long.TryParse(line.AsSpan(12), CultureInfo.InvariantCulture, out var microseconds) || microseconds <= 0) return null;
        var position = TimeSpan.FromMicroseconds(microseconds);
        var elapsed = clock().TotalSeconds;
        double? pace = elapsed > 0 ? position.TotalSeconds / elapsed : null;
        lock (sync)
        {
            double? percent = duration is { } total ? Math.Min(100, position / total * 100) : null;
            TimeSpan? eta = duration is { } end && pace is { } p ? TimeSpan.FromSeconds(Math.Max(0, (end - position).TotalSeconds / p)) : null;
            return percent == null && sourceBytesPerSecond == null ? null : new(percent, sourceBytesPerSecond * pace, eta);
        }
    }
}
