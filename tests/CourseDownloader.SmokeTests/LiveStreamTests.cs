using CourseDownloader.Core;

internal static class LiveStreamTests
{
    public static Task RunAsync(Action<bool, string> check)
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
        try { MediaSources.ParseYouTubeMetadata("""{"title":"P","entries":[{"id":"abcdefghijk","title":"Live","live_status":"is_live"}]}""", true); check(false, "Live em playlist ignorada"); }
        catch (FormatException) { check(true, "Live em playlist ignorada"); }
        try { MediaSources.ParseYouTubeMetadata("""{"id":"abcdefghijk","title":"Em breve","live_status":"is_upcoming"}""", false); check(false, "Live agendada ignorada"); }
        catch (FormatException) { check(true, "Live agendada ignorada"); }
        using var gate = new DownloadJobGate();
        check(!gate.Live.StopRequested, "Gravação começa sem pedido de parada");
        gate.Live.RequestStop();
        check(gate.Live.StopRequested && gate.Live.StopToken.IsCancellationRequested, "Parar e salvar sinaliza o motor");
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
        return Task.CompletedTask;
    }
}
