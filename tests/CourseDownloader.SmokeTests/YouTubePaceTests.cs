using CourseDownloader.Core;

// Excesso de pedidos ao YouTube: ritmo entre os vídeos, pausa da fila e retomada sem marcar tudo como falha.
internal static class YouTubePaceTests
{
    public static async Task RunAsync(Action<bool, string> check)
    {
        DownloadFailures Observe(string line) { var f = new DownloadFailures(); f.Observe(line); return f; }
        // Mensagens do yt-dlp 2026.12.12; o YouTube usa o apóstrofo curvo.
        var robot = Observe("ERROR: [youtube] abc: Sign in to confirm you’re not a bot. Use --cookies-from-browser or --cookies for the authentication.");
        var limited = Observe("ERROR: [youtube] abc: Video unavailable. This content isn't available, try again later. The current session has been rate-limited by YouTube for up to an hour.");
        var age = Observe("ERROR: [youtube] abc: Sign in to confirm your age. This video may be inappropriate for some users.");
        check(robot.IsYouTubeLimit && limited.IsYouTubeLimit && Observe("HTTP Error 429: Too Many Requests").IsYouTubeLimit
            && robot.Explain(false)!.Message.Contains("não exige login"), "Verificação anti-robô não é mostrada como login do vídeo");
        check(!age.IsYouTubeLimit && age.Explain(false)!.Message.StartsWith("O YouTube exige login"), "Restrição de idade continua pedindo login");

        var status = YouTubePace.PauseStatus(new DateTime(2027, 1, 1, 18, 45, 0));
        check(YouTubePace.IsPauseStatus(status) && FailureReport.Short(status) == "Pausado até 18:45" && !FailureReport.IsFailure(status), "Pausa do YouTube mostra o horário de volta");

        var none = CancellationToken.None;
        var wait = TimeSpan.FromMilliseconds(400);
        var pace = new YouTubePace(wait, [wait, wait]);
        var clock = System.Diagnostics.Stopwatch.StartNew();
        using (await pace.EnterAsync(null, none)) { }
        check(clock.Elapsed < wait, "Primeiro vídeo do YouTube começa na hora");
        using (await pace.EnterAsync(null, none)) { }
        check(clock.Elapsed > wait * 0.9, "Vídeos do YouTube começam com intervalo");

        // Dois vídeos recusados juntos são uma recusa só; depois, um vídeo por vez até um baixar.
        var together = new YouTubePace(TimeSpan.Zero, [wait, wait]);
        var a = await together.EnterAsync(null, none); var b = await together.EnterAsync(null, none);
        a.Refused(); b.Refused(); a.Dispose(); b.Dispose();
        DateTime? back = null;
        clock.Restart();
        var probe = await together.EnterAsync(t => back = t, none);
        check(back != null && clock.Elapsed > wait * 0.8, "Fila do YouTube espera depois da recusa");
        var second = together.EnterAsync(null, none);
        await Task.Delay(100);
        check(!second.IsCompleted, "Só um vídeo testa o YouTube depois da pausa");
        probe.Accepted(); probe.Dispose();
        (await second.WaitAsync(TimeSpan.FromSeconds(10))).Dispose();

        // Recusa em todas as esperas: a fila para de insistir; um novo clique em Baixar tenta outra vez.
        var closed = new YouTubePace(TimeSpan.Zero, [TimeSpan.Zero]);
        for (var i = 0; i < 2; i++) using (var turn = await closed.EnterAsync(null, none)) turn.Refused();
        try { await closed.EnterAsync(null, none); check(false, "Fila do YouTube desiste"); }
        catch (DownloadFailedException ex) { check(ex.Permanent && ex.Message.Contains("limitou"), "Fila do YouTube para de insistir depois das esperas"); }
        closed.Restart();
        using (await closed.EnterAsync(null, none)) { }
        using var cancel = new CancellationTokenSource(100);
        var long_ = new YouTubePace(TimeSpan.Zero, [TimeSpan.FromHours(1)]);
        using (var turn = await long_.EnterAsync(null, none)) turn.Refused();
        try { await long_.EnterAsync(null, cancel.Token); check(false, "Cancelar durante a pausa"); }
        catch (OperationCanceledException) { check(true, "Cancelar funciona durante a pausa do YouTube"); }

        await QueueAsync(check);
    }

    // yt-dlp falso que recusa as primeiras chamadas: todos os vídeos baixam depois da pausa, com um pedido por vídeo.
    private static async Task QueueAsync(Action<bool, string> check)
    {
        if (OperatingSystem.IsWindows() || Environment.GetEnvironmentVariable("COURSE_STUDIO_TEST_FFMPEG") is not { Length: > 0 } ffmpeg) return;
        var dir = Directory.CreateTempSubdirectory("youtube-pace-").FullName;
        try
        {
            var fake = Path.Combine(dir, "yt-dlp");
            File.WriteAllText(fake, $$"""
                #!/bin/sh
                echo "$*" >> '{{dir}}/calls'
                if [ "$(wc -l < '{{dir}}/calls')" -le 2 ]; then echo "ERROR: [youtube] abc: Sign in to confirm you’re not a bot." >&2; exit 1; fi
                out=""; prev=""
                for a in "$@"; do [ "$prev" = "-o" ] && out="$a"; prev="$a"; done
                echo video > "$out"
                """.Replace("\r", ""));
            File.SetUnixFileMode(fake, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            var engine = new DownloadEngine("", ffmpeg, fake, new YouTubePace(TimeSpan.FromMilliseconds(20), [TimeSpan.FromMilliseconds(300), TimeSpan.FromMilliseconds(300)]));
            var paused = 0;
            var results = new System.Collections.Concurrent.ConcurrentBag<string>();
            await DownloadQueue.RunAsync(Enumerable.Range(1, 6), 2, async (i, slots, token) =>
            {
                var slot = await QueueSlot.AcquireAsync(slots, token);
                try
                {
                    using var gate = new DownloadJobGate();
                    results.Add(await engine.DownloadAsync(new Lesson(i, "Vídeo " + i, $"https://www.youtube.com/watch?v=abcdefghij{i}"), Path.Combine(dir, "out"), token,
                        new Inline(p => { if (p.Pause != null) Interlocked.Increment(ref paused); }), live: gate.Live));
                }
                finally { slot.Release(); }
            }, CancellationToken.None);
            var calls = File.ReadAllLines(Path.Combine(dir, "calls"));
            check(results.Count == 6 && results.All(DownloadStatus.IsCompleted) && paused > 0, "Recusa do YouTube pausa a fila e todos os vídeos baixam depois");
            check(calls.Length == 8 && calls.All(c => !c.Contains("live_status") && c.Contains("--sleep-requests")), "Cada vídeo do YouTube é consultado uma vez só");
        }
        finally { Directory.Delete(dir, true); }
    }

    private sealed class Inline(Action<DownloadTelemetry> report) : IProgress<DownloadTelemetry> { public void Report(DownloadTelemetry value) => report(value); }
}
