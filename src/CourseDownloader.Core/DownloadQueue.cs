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