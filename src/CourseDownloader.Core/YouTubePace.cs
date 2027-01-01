using System.Globalization;

namespace CourseDownloader.Core;

/// <summary>
/// Ritmo dos downloads do YouTube, somando todas as janelas do Studio. Muitos pedidos seguidos fazem o YouTube
/// recusar a rede inteira por um tempo ("Sign in to confirm you're not a bot"), e insistir só prolonga a recusa.
/// Por isso os vídeos começam com um intervalo entre eles e, quando o YouTube recusa, a fila toda espera e volta
/// com um vídeo de cada vez, até um deles baixar.
/// </summary>
public sealed class YouTubePace(TimeSpan spacing, IReadOnlyList<TimeSpan> waits)
{
    private readonly IReadOnlyList<TimeSpan> waits = waits;
    /// <summary>A documentação do yt-dlp recomenda de 5 a 10 segundos entre os vídeos.</summary>
    public static YouTubePace Shared { get; } = new(TimeSpan.FromSeconds(6), [TimeSpan.FromMinutes(15), TimeSpan.FromMinutes(30), TimeSpan.FromMinutes(60)]);

    private const string PausePrefix = "Pausado até ";
    public static bool IsPauseStatus(string? status) => status?.StartsWith(PausePrefix, StringComparison.Ordinal) == true;
    /// <summary>Situação durante a espera. A primeira frase é a que cabe na tabela; o resto fica no aviso sob o cursor.</summary>
    public static string PauseStatus(DateTime until) =>
        $"{PausePrefix}{until.ToString("HH:mm", CultureInfo.InvariantCulture)}. O YouTube recusou novos downloads por causa de muitos pedidos seguidos. Deixe o Studio aberto: a fila continua sozinha nesse horário.";

    private readonly object sync = new();
    private DateTime next = DateTime.MinValue, until = DateTime.MinValue;
    private int refusals, round;
    private bool probing, exhausted;

    /// <summary>O usuário iniciou uma fila: um vídeo testa o YouTube na hora, mesmo que uma pausa anterior não tenha acabado.</summary>
    public void Restart()
    {
        lock (sync)
        {
            until = DateTime.MinValue;
            if (exhausted) (exhausted, refusals) = (false, 1);
        }
    }

    /// <summary>
    /// Espera a vez deste vídeo. <paramref name="paused"/> recebe o horário de volta quando a fila está em pausa.
    /// Lança a falha explicada quando o YouTube continuou recusando depois de todas as esperas.
    /// </summary>
    public async Task<Turn> EnterAsync(Action<DateTime>? paused, CancellationToken token)
    {
        DateTime? shown = null;
        while (true)
        {
            token.ThrowIfCancellationRequested();
            TimeSpan delay;
            DateTime? notice = null;
            lock (sync)
            {
                if (exhausted) throw DownloadFailures.YouTubeLimit();
                var now = DateTime.UtcNow;
                if (until > now) { delay = until - now; notice = until; }
                else if (probing) delay = TimeSpan.FromSeconds(1);
                else if (next > now) delay = next - now;
                else
                {
                    next = now + spacing;
                    probing = refusals > 0;
                    return new Turn(this, round, probing);
                }
            }
            if (notice is { } time && shown != time) { shown = time; paused?.Invoke(time.ToLocalTime()); }
            // Espera em partes, para outra fila poder encerrar a pausa antes.
            await Task.Delay(delay < TimeSpan.FromSeconds(1) ? delay : TimeSpan.FromSeconds(1), token).ConfigureAwait(false);
        }
    }

    public sealed class Turn(YouTubePace pace, int round, bool probe) : IDisposable
    {
        /// <summary>O YouTube recusou. Vídeos que já estavam baixando juntos contam como uma recusa só.</summary>
        public void Refused()
        {
            lock (pace.sync)
            {
                if (round != pace.round) return;
                pace.round++;
                if (pace.refusals >= pace.waits.Count) pace.exhausted = true;
                else pace.until = DateTime.UtcNow + pace.waits[pace.refusals];
                pace.refusals++;
            }
        }
        /// <summary>O vídeo baixou: a fila volta ao ritmo normal.</summary>
        public void Accepted() { lock (pace.sync) if (round == pace.round) pace.refusals = 0; }
        public void Dispose() { lock (pace.sync) { if (probe) pace.probing = false; probe = false; } }
    }
}
