using System.Globalization;
using System.Text.RegularExpressions;

namespace CourseDownloader.Core;

public sealed record DownloadTelemetry(double? Percent, double? BytesPerSecond, TimeSpan? Eta,
    bool Live = false, long? RecordedBytes = null, TimeSpan? Elapsed = null)
{
    /// <summary>Amostra de gravação ao vivo: sem porcentagem nem tempo restante.</summary>
    public static DownloadTelemetry Recording(long bytes, double? bytesPerSecond, TimeSpan elapsed) =>
        new(null, bytesPerSecond, null, true, bytes, elapsed);

    private static readonly Regex Ansi = new(@"\x1b\[[0-?]*[ -/]*[@-~]", RegexOptions.Compiled);
    private static readonly Regex PercentPattern = new(@"(?<!\d)(\d{1,3}(?:\.\d+)?)%", RegexOptions.Compiled | RegexOptions.RightToLeft);
    private static readonly Regex SpeedPattern = new(@"(\d+(?:\.\d+)?)\s*(B|KB|MB|GB|KiB|MiB|GiB)/s", RegexOptions.Compiled | RegexOptions.IgnoreCase);
    private static readonly Regex EtaPattern = new(@"(?<!\d)(\d{1,3}:\d{2}:\d{2})(?!\d)", RegexOptions.Compiled | RegexOptions.RightToLeft);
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
        }
        return p.HasValue || b.HasValue ? new(p, b, eta) : null;
    }
}