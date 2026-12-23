using CourseDownloader.Core;

internal static class EngineOutputTests
{
    private const string Bar = " ━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━ ";

    public static async Task RunAsync(Action<bool, string> check)
    {
        (List<DownloadTelemetry> Samples, List<string> Texts) Read(string output, int chunk)
        {
            List<DownloadTelemetry> samples = [];
            List<string> texts = [];
            var reader = new EngineOutput(samples.Add, texts.Add);
            for (var i = 0; i < output.Length; i += chunk) reader.Push(output.AsSpan(i, Math.Min(chunk, output.Length - i)));
            reader.Complete();
            return (samples, texts);
        }

        // Saída real do N_m3u8DL-RE 0.6.0 redirecionado: nenhuma quebra de linha e colunas emendadas.
        var glued = "15:03:37.188 INFO : Start downloading...Vid KbpsVid Kbps" + Bar + " 0/15 0.00% -0.00Bps --:--:--Vid Kbps" + Bar +
            " 1/15 6.67% -1.24MBps00:00:3615:03:52.080 INFO : [0x100]: Video, h264, 71 kb/sVid Kbps" + Bar +
            " 9/15 60.00% 33.93MB/56.55MB5.19MBps(2)00:00:06Vid Kbps" + Bar + "15/15 100.00%44.82MB - 00:00:0015:04:01.434 WARN : a.ts";
        foreach (var chunk in new[] { 1, 7, 4096 })
        {
            var (samples, texts) = Read(glued, chunk);
            check(samples.Count == 4 && samples[1] is { Percent: 6.67, BytesPerSecond: 1.24 * 1048576 } && samples[1].Eta == TimeSpan.FromSeconds(36)
                && samples[2] is { Percent: 60, BytesPerSecond: 5.19 * 1048576 } && samples[2].Eta == TimeSpan.FromSeconds(6)
                && samples[3] is { Percent: 100, BytesPerSecond: null }, $"N_m3u8DL-RE 0.6.0 sem quebras de linha: progresso em blocos de {chunk}");
            check(texts.Any(t => t.StartsWith("15:03:52.080 INFO : [0x100]")) && texts[^1] == "15:04:01.434 WARN : a.ts", $"Logs emendados separados em blocos de {chunk}");
        }

        // A amostra precisa sair durante o download, não só no fim do fluxo.
        List<DownloadTelemetry> live = [];
        new EngineOutput(live.Add, _ => { }).Push("Vid Kbps" + Bar + " 1/15 6.67% -1.24MBps00:00:36");
        check(live.Count == 1, "Amostra entregue antes do fim do fluxo");

        var lines = Read("Vid 1280x720 | 5000 Kbps" + Bar + "1/15 6.67% 8.17MB/122.60MB 512.00KBps 00:00:50\r\nVid 1280x720 | 5000 Kbps" + Bar + "2/15 13,33% 1,00MB/2,00MB 2,00MBps --:--:--\n", 5).Samples;
        check(lines is [{ BytesPerSecond: 524288 }, { Percent: 13.33, BytesPerSecond: 2097152, Eta: null }], "N_m3u8DL-RE 0.5.1 com linhas e vírgula decimal");

        var tracks = Read("Vid 1280x720 | 5000 Kbps" + Bar + "5/10 50.00% 1.00MB/2.00MB 2.00MBps 00:00:09Aud 128 Kbps | pt" + Bar + "1/10 10.00% 1.00MB/2.00MB 1.00MBps 00:00:20", 4096).Samples;
        check(tracks[^1] is { Percent: 30, BytesPerSecond: 3 * 1048576 } both && both.Eta == TimeSpan.FromSeconds(20), "Vídeo e áudio separados somam a velocidade");

        var failures = new DownloadFailures();
        var broken = new EngineOutput(_ => { }, failures.Observe);
        broken.Push("Vid Kbps" + Bar + "0/15 0.00% -0.00Bps --:--:--15:03:52.080 WARN : Response status code does not indicate success: 403 (Forbidden).Vid Kbps" + Bar + "0/15 0.00% -0.00Bps --:--:--");
        check(failures.Explain(false) is { Status: 403 }, "403 emendado na barra continua explicado");

        var ffmpeg = new FfmpegProgress(() => TimeSpan.FromSeconds(5));
        check(ffmpeg.Parse("out_time_us=1000000") == null, "FFmpeg sem cabeçalho não inventa progresso");
        check(ffmpeg.Observe("[info]     title           : Private video") && ffmpeg.Observe("[info]   Duration: 00:00:40.00, start: 0.000000, bitrate: 8000 kb/s")
            && !ffmpeg.Observe("[https @ 0x55] [error] HTTP error 403 Forbidden"), "FFmpeg: metadados não viram falha, erros sim");
        check(ffmpeg.Parse("out_time_us=10000000") is { Percent: 25, BytesPerSecond: 2000000 } direct && direct.Eta == TimeSpan.FromSeconds(15)
            && ffmpeg.Parse("out_time_us=N/A") == null && ffmpeg.Parse("speed=2x") == null, "FFmpeg: porcentagem, velocidade e restante");

        await RealAsync(check);
    }

    // Opcional: COURSE_STUDIO_TEST_HLS_ENGINES (caminhos separados por |), COURSE_STUDIO_TEST_FFMPEG e COURSE_STUDIO_TEST_MEDIA_URLS.
    private static async Task RealAsync(Action<bool, string> check)
    {
        if (Environment.GetEnvironmentVariable("COURSE_STUDIO_TEST_HLS_ENGINES") is not { Length: > 0 } engines ||
            Environment.GetEnvironmentVariable("COURSE_STUDIO_TEST_FFMPEG") is not { Length: > 0 } ffmpeg ||
            Environment.GetEnvironmentVariable("COURSE_STUDIO_TEST_MEDIA_URLS") is not { Length: > 0 } urls) return;
        foreach (var engine in engines.Split('|'))
        foreach (var url in urls.Split('|'))
        {
            var folder = Directory.CreateTempSubdirectory("studio-speed-").FullName;
            try
            {
                var samples = new Samples();
                var status = await new DownloadEngine(engine, ffmpeg).DownloadAsync(new Lesson(1, "Velocidade", url), folder, default, samples);
                var measured = samples.Items.Count(s => s is { Percent: > 0 and < 100, BytesPerSecond: > 0, Eta: not null });
                Console.WriteLine($"  {engine} {url}: {samples.Items.Count} amostras, {measured} completas, última {samples.Items.LastOrDefault()}");
                check(DownloadStatus.IsCompleted(status) && measured > 2, $"Download real mostra velocidade: {url}");
            }
            finally { Directory.Delete(folder, recursive: true); }
        }
    }

    private sealed class Samples : IProgress<DownloadTelemetry>
    {
        public List<DownloadTelemetry> Items { get; } = [];
        public void Report(DownloadTelemetry value) { lock (Items) Items.Add(value); }
    }
}
