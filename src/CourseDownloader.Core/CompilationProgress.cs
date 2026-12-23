using System.Diagnostics;
using System.Globalization;

namespace CourseDownloader.Core;

/// <summary>
/// Andamento de uma união. <paramref name="Percent"/> e <paramref name="Eta"/> são da etapa atual (converter ou gravar);
/// a velocidade é o ritmo de conversão (segundos de vídeo por segundo) ou, ao gravar, bytes por segundo.
/// </summary>
public sealed record CompilationProgress(string Message, double? Percent = null, double? Pace = null, double? BytesPerSecond = null, TimeSpan? Eta = null)
{
    /// <summary>Contadores do rodapé, no mesmo formato dos downloads.</summary>
    public string Metrics
    {
        get
        {
            var speed = Pace is { } pace ? $"{pace:0.0}x" : BytesPerSecond is { } bytes ? $"{bytes / 1048576:0.#} MB/s" : "—";
            var eta = Eta is { } left ? $"{(int)left.TotalHours:00}:{left.Minutes:00}:{left.Seconds:00}" : "—";
            return $"Progresso: {(Percent is { } percent ? $"{percent:0}%" : "—")} | Velocidade: {speed} | Restante: {eta}";
        }
    }
}

/// <summary>Transforma a saída de <c>-progress</c> do FFmpeg no andamento da etapa inteira, pesando cada aula pelo custo.</summary>
internal sealed class CompilationTracker(IProgress<CompilationProgress>? progress, IEnumerable<double> costs, Func<TimeSpan>? clock = null)
{
    /// <summary>Refazer só o áudio custa uma fração pequena de converter o vídeo.</summary>
    internal const double AudioCost = 0.03;

    private readonly double[] costs = [.. costs];
    private readonly Func<TimeSpan> now = clock ?? Elapsed();
    private double done, seconds;
    private int current;
    private string message = "";
    private TimeSpan started, reported;

    private static Func<TimeSpan> Elapsed() { var watch = Stopwatch.StartNew(); return () => watch.Elapsed; }

    public void Start(int index, string text, double duration)
    {
        (current, message, seconds, started) = (index, text, duration, now());
        Report(0, null, null);
    }

    public void Finish(int index) => done += costs[index];

    /// <summary>Linha "chave=valor" de uma conversão.</summary>
    public void Observe(string line)
    {
        if (Value(line, "out_time_us=") is not { } microseconds || seconds <= 0) return;
        var position = microseconds / 1e6;
        Report(Math.Min(1, position / seconds), Rate(position), null);
    }

    /// <summary>Linha "chave=valor" da gravação final, cujo custo é o total de bytes.</summary>
    public void ObserveBytes(string line)
    {
        if (Value(line, "total_size=") is { } bytes && costs[current] > 0) Report(Math.Min(1, bytes / costs[current]), null, Rate(bytes));
    }

    /// <summary>Bytes gravados pelo próprio Studio; no máximo quatro amostras por segundo.</summary>
    public void Bytes(long written, long total)
    {
        if (total <= 0 || written < total && now() - reported < TimeSpan.FromMilliseconds(250)) return;
        reported = now();
        Report((double)written / total, null, Rate(written));
    }

    private double? Rate(double amount) => (now() - started).TotalSeconds is > 0 and var elapsed ? amount / elapsed : null;

    private static double? Value(string line, string key) => line.StartsWith(key, StringComparison.Ordinal)
        && long.TryParse(line.AsSpan(key.Length), CultureInfo.InvariantCulture, out var value) && value > 0 ? value : null;

    private void Report(double fraction, double? pace, double? bytes)
    {
        var total = costs.Sum();
        var share = total > 0 ? Math.Min(1, (done + costs[current] * fraction) / total) : 0;
        TimeSpan? eta = share > 0 ? now() * ((1 - share) / share) : null;
        progress?.Report(new(message, share * 100, pace, bytes, eta));
    }
}
