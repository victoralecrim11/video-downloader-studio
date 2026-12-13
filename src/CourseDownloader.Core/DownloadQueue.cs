namespace CourseDownloader.Core;

// A null limit means no application-level concurrency cap.
public static class DownloadQueue
{
    public static async Task RunAsync<T>(IEnumerable<T> items, int? limit,
        Func<T, SemaphoreSlim?, CancellationToken, Task> work, CancellationToken token)
    {
        if (limit is <= 0) throw new ArgumentOutOfRangeException(nameof(limit));
        using var slots = limit.HasValue ? new SemaphoreSlim(limit.Value, limit.Value) : null;
        await Task.WhenAll(items.Select(item => work(item, slots, token)));
    }
}

/// <summary>
/// Vaga ocupada na fila. Pode ser devolvida antes do fim (uma live em gravação libera a vaga
/// para os outros vídeos); devolver de novo não faz nada.
/// </summary>
public sealed class QueueSlot
{
    private readonly SemaphoreSlim? slots;
    private int held;
    private QueueSlot(SemaphoreSlim? slots) { this.slots = slots; held = slots == null ? 0 : 1; }
    public static async Task<QueueSlot> AcquireAsync(SemaphoreSlim? slots, CancellationToken token)
    {
        if (slots != null) await slots.WaitAsync(token).ConfigureAwait(false);
        return new QueueSlot(slots);
    }
    public bool Held => Volatile.Read(ref held) == 1;
    public void Release() { if (Interlocked.Exchange(ref held, 0) == 1) slots!.Release(); }
}

public sealed class DownloadJobGate : IDisposable
{
    private TaskCompletionSource<bool>? paused;
    private CancellationTokenSource? attempt;
    public bool IsPaused => paused != null;
    /// <summary>Controle de "parar e salvar" quando a aula é uma transmissão ao vivo.</summary>
    public LiveRecordingControl Live { get; } = new();
    public CancellationToken Begin(CancellationToken global)
    {
        attempt = CancellationTokenSource.CreateLinkedTokenSource(global);
        if (IsPaused) attempt.Cancel();
        return attempt.Token;
    }
    public void End() { attempt?.Dispose(); attempt = null; }
    public void Pause()
    {
        if (IsPaused) return;
        paused = new(TaskCreationOptions.RunContinuationsAsynchronously);
        attempt?.Cancel();
    }
    public void Resume()
    {
        var previous = paused;
        paused = null;
        previous?.TrySetResult(true);
    }
    public async Task WaitAsync(CancellationToken token)
    {
        while (paused is { } signal) await signal.Task.WaitAsync(token);
    }
    public void Dispose() { End(); Resume(); Live.Dispose(); }
}