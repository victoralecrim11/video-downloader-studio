using CourseDownloader.Core;

internal static class QueueTests
{
    private static void CheckDestinationClaims(Action<bool, string> check)
    {
        var root = Directory.CreateTempSubdirectory("studio-claims-").FullName;
        static bool Refused(Action action) { try { action(); return false; } catch (FormatException) { return true; } }
        try
        {
            var a = new CourseManifest("Curso A", null, [new Lesson(1, "Um", "https://example.com/1.mp4", Modulo: "M1"), new Lesson(2, "Dois", "https://example.com/2.mp4", Modulo: "M2")]);
            var first = DestinationClaims.Claim(a, root, false);
            using (DestinationClaims.Claim(a with { Curso = "Curso B" }, root, false)) check(true, "Two windows use different course folders");
            check(Refused(() => DestinationClaims.Claim(a, root, false)), "Same course folder is refused while in use");
            check(Refused(() => DestinationClaims.Claim([Path.Combine(root, "Curso A", "M2") + Path.DirectorySeparatorChar])), "Module folder of an active course is refused");
            var m1 = Path.Combine(root, "Curso A", "M1");
            Directory.CreateDirectory(m1);
            var file = Path.Combine(m1, "001 - Um.mp4");
            File.WriteAllText(file, "synthetic");
            var renamed = a.Aulas.Select(l => l with { Titulo = l.Titulo + " novo" }).ToList();
            check(Refused(() => LessonFileRenamer.Rename(root, a, renamed)) && File.Exists(file), "Rename waits for the window using the folder");
            first.Dispose(); first.Dispose();
            check(LessonFileRenamer.Rename(root, a, renamed) == 1, "Rename works after the folder is released");
            using (DestinationClaims.Claim(a, root, false)) check(true, "Folder can be reserved again");
        }
        finally { Directory.Delete(root, true); }
        check(ExtraWindows.NextNumber([]) == 2 && ExtraWindows.NextNumber([2, 4]) == 3, "Extra window numbers fill gaps");
        var course = Path.Combine(root, "Curso");
        check(ExtraWindows.InitialRoot(course, true) == root && ExtraWindows.InitialRoot(course, false) == course && ExtraWindows.InitialRoot("", true) == "", "New window starts in the parent folder");
        check(ExtraWindows.Title(2, course + Path.DirectorySeparatorChar) == "Janela 2 • Curso — Video Downloader Studio" && ExtraWindows.Title(3, null) == "Janela 3 — Video Downloader Studio", "Window title names the folder");
    }
    public static async Task RunAsync(Action<bool, string> check)
    {
        CheckDestinationClaims(check);
        var started = Enumerable.Range(0, 4).Select(_ => new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously)).ToArray();
        var finish = Enumerable.Range(0, 4).Select(_ => new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously)).ToArray();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        async Task Work(int i, SemaphoreSlim? slots, CancellationToken ct)
        {
            if (slots != null) await slots.WaitAsync(ct);
            try { started[i].TrySetResult(true); await finish[i].Task.WaitAsync(ct); }
            finally { slots?.Release(); }
        }

        var queue = DownloadQueue.RunAsync(Enumerable.Range(0, 4), 2, Work, timeout.Token);
        await Task.WhenAll(started[0].Task, started[1].Task).WaitAsync(timeout.Token);
        check(!started[2].Task.IsCompleted && !started[3].Task.IsCompleted, "Queue respects limit");
        finish[0].SetResult(true);
        await started[2].Task.WaitAsync(timeout.Token);
        check(!finish[1].Task.IsCompleted, "Free slot starts next job without waiting for batch");
        foreach (var signal in finish) signal.TrySetResult(true);
        await queue;

        int count = 0;
        var allStarted = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var unlimited = DownloadQueue.RunAsync(Enumerable.Range(0, 20), null, async (_, slots, ct) =>
        {
            if (slots != null) throw new Exception("Unexpected concurrency cap");
            if (Interlocked.Increment(ref count) == 20) allStarted.TrySetResult(true);
            await release.Task.WaitAsync(ct);
        }, timeout.Token);
        await allStarted.Task.WaitAsync(timeout.Token);
        check(count == 20, "Unlimited starts all twenty jobs");
        release.SetResult(true);
        await unlimited;

        using var gate = new DownloadJobGate();
        var attempt = gate.Begin(timeout.Token);
        gate.Pause();
        check(attempt.IsCancellationRequested && gate.IsPaused, "Pause cancels running attempt");
        gate.End();
        var waiting = gate.WaitAsync(timeout.Token);
        check(!waiting.IsCompleted, "Paused job waits");
        gate.Resume();
        await waiting;
        check(!gate.Begin(timeout.Token).IsCancellationRequested, "Resume creates new attempt");
        gate.End();
        gate.Pause();
        using var canceled = new CancellationTokenSource();
        var wait = gate.WaitAsync(canceled.Token);
        canceled.Cancel();
        try { await wait; check(false, "Global cancellation"); }
        catch (OperationCanceledException) { check(true, "Global cancellation releases paused wait"); }
        var data = DownloadTelemetry.Parse("Vid 12/24 50.5% 2.00MB/s 00:00:08");
        check(data?.Percent == 50.5 && data.BytesPerSecond == 2097152 && data.Eta == TimeSpan.FromSeconds(8), "Telemetry: progress, speed and ETA");
        check(DownloadTelemetry.Parse("INFO: no sample") is null, "Missing telemetry stays unknown");
        check(DownloadTelemetry.Parse("[download]  12.3% of   10.00MiB at    1.50MiB/s ETA 01:08") is { Percent: 12.3, BytesPerSecond: 1572864 } page
            && page.Eta == TimeSpan.FromSeconds(68), "yt-dlp: velocidade e restante em minutos");
        check(DownloadTelemetry.Parse("\u001b[32m100%\u001b[0m")?.Percent == 100, "ANSI progress parsing");
    }
}