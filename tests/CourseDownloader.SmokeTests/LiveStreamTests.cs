using CourseDownloader.Core;

internal static class LiveStreamTests
{
    public static async Task RunAsync(Action<bool, string> check)
    {
        const string live = "#EXTM3U\n#EXT-X-TARGETDURATION:4\n#EXT-X-MEDIA-SEQUENCE:120\n#EXTINF:4.0,\nseg120.ts\n#EXTINF:4.0,\nseg121.ts\n";
        const string vod = live + "#EXT-X-ENDLIST\n";
        const string typedVod = "#EXTM3U\n#EXT-X-PLAYLIST-TYPE:VOD\n#EXTINF:4.0,\nseg0.ts\n";
        const string master = "#EXTM3U\n#EXT-X-STREAM-INF:BANDWIDTH=800000\nlow/index.m3u8\n#EXT-X-STREAM-INF:BANDWIDTH=2000000\nhigh/index.m3u8\n";
        check(LiveStreams.IsLiveMediaPlaylist(live) == true, "HLS sem ENDLIST é ao vivo");
        check(LiveStreams.IsLiveMediaPlaylist(vod) == false, "HLS com ENDLIST é VOD");
        check(LiveStreams.IsLiveMediaPlaylist(typedVod) == false, "HLS PLAYLIST-TYPE:VOD não é ao vivo");
        check(LiveStreams.IsLiveMediaPlaylist("<html>") == false, "Conteúdo que não é m3u8 não é ao vivo");
        check(LiveStreams.IsLiveMediaPlaylist(master) == null, "Master pede consulta da variante");
        check(LiveStreams.FirstVariant(master, new Uri("https://cdn.example.com/live/master.m3u8"))?.ToString() == "https://cdn.example.com/live/low/index.m3u8", "Variante resolvida pela URL da master");
        var sample = DownloadTelemetry.Recording(5 * 1048576, 1024, TimeSpan.FromSeconds(65));
        check(sample.Live && LiveStreams.IsRecordingStatus(LiveStreams.RecordingStatus(sample)) && LiveStreams.RecordingStatus(sample).Contains("00:01:05") && (LiveStreams.RecordingStatus(sample).Contains("5.0 MB") || LiveStreams.RecordingStatus(sample).Contains("5,0 MB")), "Estado de gravação mostra tempo e tamanho");
        var single = MediaSources.ParseYouTubeMetadata("""{"id":"abcdefghijk","title":"Live agora","live_status":"is_live"}""", false);
        check(single.Aulas.Count == 1, "Live do YouTube aceita na consulta de vídeo único");
        var playlistLive = MediaSources.ParseYouTubeMetadata("""{"title":"P","entries":[{"id":"abcdefghijk","title":"Aula gravada"},{"id":"lmnopqrstuv","title":"Live","live_status":"is_live"},{"id":"wxyzABCDEFG","title":"Breve","live_status":"is_upcoming"}]}""", true);
        check(playlistLive.Aulas.Count == 2 && playlistLive.Aulas[1].Titulo == "Live" && playlistLive.Aulas[1].Ordem == 2, "Live em playlist entra na fila; agendada não");
        try { MediaSources.ParseYouTubeMetadata("""{"id":"abcdefghijk","title":"Em breve","live_status":"is_upcoming"}""", false); check(false, "Live agendada ignorada"); }
        catch (FormatException) { check(true, "Live agendada ignorada"); }
        using var gate = new DownloadJobGate();
        check(!gate.Live.StopRequested, "Gravação começa sem pedido de parada");
        gate.Live.RequestStop();
        check(gate.Live.StopRequested && gate.Live.StopToken.IsCancellationRequested, "Parar e salvar sinaliza o motor");
        check(!LiveStreams.StopGraceOver(MediaKind.Hls, TimeSpan.FromSeconds(3), false), "HLS espera o segmento em andamento depois de parar");
        check(LiveStreams.StopGraceOver(MediaKind.Hls, TimeSpan.FromSeconds(1), true), "HLS para assim que o segmento chega");
        check(!LiveStreams.StopGraceOver(MediaKind.YouTube, TimeSpan.FromSeconds(2), true), "YouTube grava alguns segundos depois do clique");
        check(LiveStreams.StopGraceOver(MediaKind.YouTube, TimeSpan.FromSeconds(6), true), "YouTube pede Ctrl+C depois da espera");
        check(LiveStreams.StopGraceOver(MediaKind.Hls, LiveStreams.StopGraceLimit, false), "Espera depois de parar tem limite");
        using (var slots = new SemaphoreSlim(1, 1))
        {
            var slot = await QueueSlot.AcquireAsync(slots, CancellationToken.None);
            var released = false;
            gate.Live.RecordingStarted = slot.Release;
            gate.Live.RecordingStarted();
            released = slots.CurrentCount == 1;
            slot.Release();
            check(released && slots.CurrentCount == 1 && !slot.Held, "Live em gravação devolve a vaga da fila uma única vez");
            var unlimited = await QueueSlot.AcquireAsync(null, CancellationToken.None);
            unlimited.Release();
            check(!unlimited.Held, "Fila sem limite não tem vaga para devolver");
        }
        check(LiveStreams.FinalizeArguments(OutputFormat.Mp4).Contains("copy"), "MP4 ao vivo é remux sem recodificar");
        var join = LiveStreams.JoinTracksArguments(["a.live.ts", "a.live.pt.m4a"], "a.joined.mkv");
        check(join.Count(x => x == "-i") == 2 && join.Contains("1:a:0?") && join.Contains("0:v:0?") && join[^1] == "a.joined.mkv", "Faixas separadas são juntadas sem recodificar");
        check(!LiveStreams.HlsRecordArguments("https://x/l.m3u8", "w", "a", "ffmpeg").Contains("--live-pipe-mux"), "HLS ao vivo sem pipe mux");
        var dir = Directory.CreateTempSubdirectory("live-files-").FullName;
        try
        {
            File.WriteAllBytes(Path.Combine(dir, "a.live.pt.m4a"), new byte[50]);
            File.WriteAllBytes(Path.Combine(dir, "a.live.ts"), new byte[10]);
            File.WriteAllBytes(Path.Combine(dir, "a.live.pt.vtt"), new byte[10]);
            var files = LiveStreams.RecordedFiles(dir, "a");
            check(files.Count == 2 && files[0].Name == "a.live.ts" && LiveStreams.RecordedLength(dir, "a") == 60, "Faixas gravadas: vídeo primeiro, legenda ignorada");
        }
        finally { Directory.Delete(dir, true); }
        var captured = new Dictionary<string, string> { ["Referer"] = "https://site.example/aula" };
        var hlsArgs = LiveStreams.HlsRecordArguments("https://x/l.m3u8", "w", "a", "ffmpeg", captured);
        var ytArgs = LiveStreams.YouTubeRecordArguments("https://www.youtube.com/watch?v=abcdefghijk", "o.ts", "ffmpeg", captured);
        check(hlsArgs.Contains("Referer: https://site.example/aula") && ytArgs.Contains("Referer:https://site.example/aula"), "Gravação ao vivo repassa cabeçalhos capturados");
        await RecordingStopTestAsync(check);
    }

    // Grava uma "live" falsa (yt-dlp substituído por um script que roda FFmpeg em tempo real),
    // clica em Parar e salvar e confere que o arquivo final inclui o trecho depois do clique.
    private static async Task RecordingStopTestAsync(Action<bool, string> check)
    {
        if (OperatingSystem.IsWindows() || Environment.GetEnvironmentVariable("COURSE_STUDIO_TEST_FFMPEG") is not { Length: > 0 } ffmpeg) return;
        var dir = Directory.CreateTempSubdirectory("live-stop-").FullName;
        try
        {
            var fake = Path.Combine(dir, "yt-dlp");
            File.WriteAllText(fake, $$"""
                #!/bin/sh
                for a in "$@"; do [ "$a" = "--print" ] && { echo is_live; exit 0; }; done
                out=""; prev=""
                for a in "$@"; do [ "$prev" = "-o" ] && out="$a"; prev="$a"; done
                exec '{{ffmpeg}}' -nostdin -hide_banner -loglevel error -re -f lavfi -i testsrc=size=160x120:rate=25 -f lavfi -i sine=frequency=440:sample_rate=44100 -c:v libx264 -preset ultrafast -c:a aac -f mpegts "$out"
                """.Replace("\r", ""));
            File.SetUnixFileMode(fake, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            var engine = new DownloadEngine("", ffmpeg, fake);
            using var gate = new DownloadJobGate();
            var lesson = new Lesson(1, "Live teste", "https://www.youtube.com/watch?v=abcdefghijk");
            var output = Path.Combine(dir, "out");
            var clicked = TimeSpan.Zero;
            var clock = System.Diagnostics.Stopwatch.StartNew();
            var recording = engine.DownloadAsync(lesson, output, CancellationToken.None, null, null, OutputFormat.Mp4, gate.Live);
            while (!gate.Live.IsRecording && clock.Elapsed < TimeSpan.FromSeconds(20)) await Task.Delay(100);
            await Task.Delay(TimeSpan.FromSeconds(4));
            gate.Live.RequestStop();
            clicked = clock.Elapsed;
            var result = await recording.WaitAsync(TimeSpan.FromSeconds(60));
            var file = Directory.EnumerateFiles(output, "*.mp4").Single();
            var info = new System.Diagnostics.ProcessStartInfo(ffmpeg) { RedirectStandardError = true, UseShellExecute = false };
            foreach (var a in new[] { "-hide_banner", "-i", file, "-map", "0:v:0", "-map", "0:a:0", "-f", "null", "-" }) info.ArgumentList.Add(a);
            using var probe = System.Diagnostics.Process.Start(info)!;
            var text = await probe.StandardError.ReadToEndAsync(); await probe.WaitForExitAsync();
            var duration = UploadPreflight.ParseDuration(text);
            Console.WriteLine($"Live falsa: clique em {clicked.TotalSeconds:0.0}s, arquivo com {duration?.TotalSeconds:0.0}s");
            // 4 s antes do clique + a espera de 6 s depois dele, menos o tempo de partida do FFmpeg.
            check(result == "Concluído" && probe.ExitCode == 0 && duration?.TotalSeconds >= 8.5, "Parar e salvar mantém o trecho depois do clique");
            check(!gate.Live.IsRecording, "Gravação marcada como encerrada");
        }
        finally { Directory.Delete(dir, true); }
    }
}
