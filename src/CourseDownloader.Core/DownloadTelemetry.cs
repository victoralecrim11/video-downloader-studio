using System.Globalization;
using System.Text.RegularExpressions;

namespace CourseDownloader.Core;

public sealed record DownloadTelemetry(double? Percent, double? BytesPerSecond, TimeSpan? Eta,
    bool Live = false, long? RecordedBytes = null, TimeSpan? Elapsed = null, string? Pause = null)
{
    /// <summary>A aula espera o YouTube voltar a aceitar downloads; o texto é a Situação.</summary>
    public static DownloadTelemetry Paused(string status) => new(0, null, null, Pause: status);
    /// <summary>A espera acabou e o download vai começar.</summary>
    public static DownloadTelemetry Starting { get; } = new(0, null, null);

    /// <summary>Amostra de gravação ao vivo: sem porcentagem nem tempo restante.</summary>
    public static DownloadTelemetry Recording(long bytes, double? bytesPerSecond, TimeSpan elapsed) =>
        new(null, bytesPerSecond, null, true, bytes, elapsed);

    private static readonly Regex Ansi = new(@"\x1b\[[0-?]*[ -/]*[@-~]", RegexOptions.Compiled);
    private static readonly Regex PercentPattern = new(@"(?<!\d)(\d{1,3}(?:\.\d+)?)%", RegexOptions.Compiled | RegexOptions.RightToLeft);
    private static readonly Regex SpeedPattern = new(@"(\d+(?:\.\d+)?)\s*(B|KB|MB|GB|KiB|MiB|GiB)/s", RegexOptions.Compiled | RegexOptions.IgnoreCase);
    private static readonly Regex EtaPattern = new(@"(?<!\d)(\d{1,3}:\d{2}:\d{2})(?!\d)", RegexOptions.Compiled | RegexOptions.RightToLeft);
    // yt-dlp escreve "ETA 00:08" e só inclui as horas quando passam de uma.
    private static readonly Regex ShortEtaPattern = new(@"ETA\s+(\d{1,2}):(\d{2})(?![\d:])", RegexOptions.Compiled);
    public static DownloadTelemetry? Parse(string line)
    {
        line = Ansi.Replace(line, "");
        var percent = PercentPattern.Match(line);
        var speed = SpeedPattern.Match(line);
        double? p = percent.Success && double.TryParse(percent.Groups[1].Value, CultureInfo.InvariantCulture, out var n) && n <= 100 ? n : null;
        double? b = null;
        if (speed.Success && double.TryParse(speed.Groups[1].Value, CultureInfo.InvariantCulture, out var s))
            b = s * (speed.Groups[2].Value.ToUpperInvariant() switch {
                "KB" or "KIB" => 1024d, "MB" or "MIB" => 1048576d, "GB" or "GIB" => 1073741824d, _ => 1d });
        TimeSpan? eta = null;
        if (p.HasValue || b.HasValue)
        {
            var match = EtaPattern.Match(line);
            if (match.Success && TimeSpan.TryParse(match.Value, CultureInfo.InvariantCulture, out var time)) eta = time;
            else if (ShortEtaPattern.Match(line) is { Success: true } clock)
                eta = new TimeSpan(0, int.Parse(clock.Groups[1].Value, CultureInfo.InvariantCulture), int.Parse(clock.Groups[2].Value, CultureInfo.InvariantCulture));
        }
        return p.HasValue || b.HasValue ? new(p, b, eta) : null;
    }
}