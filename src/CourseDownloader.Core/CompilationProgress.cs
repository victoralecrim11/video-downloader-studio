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

    private sealed class Step(string message, double duration, TimeSpan started)
    {
        public string Message => message;
        public double Duration => duration;
        public TimeSpan Started => started;
        public double Fraction { get; set; }
        public double? Rate { get; set; }
    }

    private readonly double[] costs = [.. costs];
    private readonly Func<TimeSpan> now = clock ?? Elapsed();
    // Etapas em curso: a placa de vídeo converte duas aulas de uma vez, e cada FFmpeg informa a sua em outra thread.
    private readonly SortedDictionary<int, Step> active = [];
    private readonly Lock gate = new();
    private double done;
    private TimeSpan reported;
    // Ritmo da última amostra: vale até a aula seguinte ter a sua, para a velocidade não sumir na troca.
    private double? lastRate;

    private static Func<TimeSpan> Elapsed() { var watch = Stopwatch.StartNew(); return () => watch.Elapsed; }

    public void Start(int index, string text, double duration)
    {
        lock (gate) { active[index] = new(text, duration, now()); Report(false); }
    }

    public void Finish(int index)
    {
        lock (gate) { active.Remove(index); done += costs[index]; }
    }

    /// <summary>Linha "chave=valor" de uma conversão.</summary>
    public void Observe(int index, string line)
    {
        if (Value(line, "out_time_us=") is not { } microseconds) return;
        lock (gate)
        {
            if (active.TryGetValue(index, out var step) && step.Duration > 0) Move(step, microseconds / 1e6, step.Duration, false);
        }
    }

    /// <summary>Linha "chave=valor" da gravação final, cujo custo é o total de bytes.</summary>
    public void ObserveBytes(int index, string line)
    {
        if (Value(line, "total_size=") is not { } bytes) return;
        lock (gate) { if (active.TryGetValue(index, out var step) && costs[index] > 0) Move(step, bytes, costs[index], true); }
    }

    /// <summary>Bytes gravados pelo próprio Studio; no máximo quatro amostras por segundo.</summary>
    public void Bytes(long written, long total)
    {
        if (total <= 0 || written < total && now() - reported < TimeSpan.FromMilliseconds(250)) return;
        lock (gate) { reported = now(); Move(active.Values.First(), written, total, true); }
    }

    private void Move(Step step, double amount, double total, bool bytes)
    {
        step.Fraction = Math.Min(1, amount / total);
        step.Rate = (now() - step.Started).TotalSeconds is > 0 and var elapsed ? amount / elapsed : null;
        Report(bytes);
    }

    private static double? Value(string line, string key) => line.StartsWith(key, StringComparison.Ordinal)
        && long.TryParse(line.AsSpan(key.Length), CultureInfo.InvariantCulture, out var value) && value > 0 ? value : null;

    private void Report(bool bytes)
    {
        var total = costs.Sum();
        var share = total > 0 ? Math.Min(1, (done + active.Sum(s => costs[s.Key] * s.Value.Fraction)) / total) : 0;
        TimeSpan? eta = share > 0 ? now() * ((1 - share) / share) : null;
        double? rate = active.Values.Any(s => s.Rate != null) ? active.Values.Sum(s => s.Rate ?? 0) : lastRate;
        lastRate = rate;
        progress?.Report(new(active.Values.Last().Message, share * 100, bytes ? null : rate, bytes ? rate : null, eta));
    }
}
