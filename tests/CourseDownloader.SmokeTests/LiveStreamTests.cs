using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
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

        const string dynamicMpd = "<?xml version=\"1.0\"?>\n<MPD xmlns=\"urn:mpeg:dash:schema:mpd:2011\" type=\"dynamic\" minimumUpdatePeriod=\"PT2S\"><Period/></MPD>";
        const string staticMpd = "<MPD xmlns=\"urn:mpeg:dash:schema:mpd:2011\" type=\"static\" mediaPresentationDuration=\"PT10S\"><Period/></MPD>";
        check(LiveStreams.IsLiveDashManifest(dynamicMpd), "MPD dinâmico é live DASH");
        check(!LiveStreams.IsLiveDashManifest(staticMpd) && !LiveStreams.IsLiveDashManifest("<MPD xmlns=\"urn:mpeg:dash:schema:mpd:2011\"/>"), "MPD estático ou sem type é VOD");
        check(!LiveStreams.IsLiveDashManifest("#EXTM3U") && !LiveStreams.IsLiveDashManifest("<html type=\"dynamic\"></html>") && !LiveStreams.IsLiveDashManifest("<MPD"), "Conteúdo que não é MPD não é live DASH");
        check(!LiveStreams.IsLiveDashManifest("<!DOCTYPE MPD [<!ENTITY x SYSTEM \"file:///etc/passwd\">]><MPD type=\"&x;\"/>"), "MPD com entidade externa não é resolvido");

        await LiveDashEngineAsync(check, dynamicMpd, staticMpd);
    }

    // Live DASH de ponta a ponta no motor: detecção pela rede, escolha do N_m3u8DL-RE e finalização das faixas.
    private static async Task LiveDashEngineAsync(Action<bool, string> check, string dynamicMpd, string staticMpd)
    {
        if (Environment.GetEnvironmentVariable("COURSE_STUDIO_TEST_FFMPEG") is not { Length: > 0 } ffmpeg) return;
        var root = Directory.CreateTempSubdirectory("live-dash-").FullName;
        var probe = new TcpListener(IPAddress.Loopback, 0); probe.Start();
        var port = ((IPEndPoint)probe.LocalEndpoint).Port; probe.Stop();
        using var http = new HttpListener();
        http.Prefixes.Add($"http://127.0.0.1:{port}/");
        http.Start();
        string? seenReferer = null;
        var server = Task.Run(async () =>
        {
            while (true)
            {
                HttpListenerContext ctx;
                try { ctx = await http.GetContextAsync(); } catch (Exception) { break; }
                seenReferer ??= ctx.Request.Headers["Referer"];
                var body = System.Text.Encoding.UTF8.GetBytes(ctx.Request.Url!.AbsolutePath.Contains("vod") ? staticMpd : dynamicMpd);
                ctx.Response.ContentType = "application/dash+xml";
                try { await ctx.Response.OutputStream.WriteAsync(body); ctx.Response.Close(); } catch (Exception) { }
            }
        });
        try
        {
            var headers = new Dictionary<string, string> { ["Referer"] = "https://site.example/live" };
            var lesson = new Lesson(1, "Live DASH", $"http://127.0.0.1:{port}/live/manifest.mpd") { Cabecalhos = headers };
            check(await LiveStreams.IsLiveAsync(MediaKind.Dash, lesson.Url, null, CancellationToken.None, headers) &&
                  !await LiveStreams.IsLiveAsync(MediaKind.Dash, $"http://127.0.0.1:{port}/vod/manifest.mpd", null, CancellationToken.None, headers)
                  && seenReferer == "https://site.example/live", "Live DASH detectada pela rede com os cabeçalhos capturados");

            using (var control = new LiveRecordingControl())
            {
                try { await new DownloadEngine("", ffmpeg).DownloadAsync(lesson, Path.Combine(root, "sem-motor"), CancellationToken.None, live: control); check(false, "Live DASH sem N_m3u8DL-RE explica o motor"); }
                catch (FileNotFoundException ex) { check(ex.Message.Contains("DASH") && ex.Message.Contains("N_m3u8DL-RE"), "Live DASH sem N_m3u8DL-RE explica o motor"); }
            }
            if (OperatingSystem.IsWindows()) return;

            // Motor falso: confere que recebeu o MPD e grava as faixas como o N_m3u8DL-RE faria (vídeo .mp4 e áudio .m4a).
            var video = Path.Combine(root, "video.mp4"); var audio = Path.Combine(root, "audio.m4a");
            check(await Ffmpeg(ffmpeg, "-v", "error", "-f", "lavfi", "-i", "color=c=navy:s=160x120:r=24:d=2", "-c:v", "libx264", "-pix_fmt", "yuv420p", video) == 0
                  && await Ffmpeg(ffmpeg, "-v", "error", "-f", "lavfi", "-i", "sine=frequency=440:sample_rate=48000:duration=2", "-c:a", "aac", audio) == 0, "Fixtures de faixas DASH");
            var fake = Path.Combine(root, "N_m3u8DL-RE");
            var argsLog = Path.Combine(root, "args.txt");
            File.WriteAllText(fake, string.Join("\n",
                "#!/bin/sh",
                $"printf '%s\\n' \"$@\" > '{argsLog}'",
                "while [ $# -gt 0 ]; do",
                "  case \"$1\" in --save-dir) dir=\"$2\"; shift;; --save-name) name=\"$2\"; shift;; esac; shift",
                "done",
                $"cp '{video}' \"$dir/$name.mp4\"; cp '{audio}' \"$dir/$name.pt.m4a\"", ""));
            File.SetUnixFileMode(fake, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            var folder = Path.Combine(root, "gravado");
            using var live = new LiveRecordingControl();
            var result = await new DownloadEngine(fake, ffmpeg).DownloadAsync(lesson, folder, CancellationToken.None, live: live);
            var saved = Path.Combine(folder, CourseManifest.FileStem(lesson) + ".mp4");
            var args = File.Exists(argsLog) ? File.ReadAllLines(argsLog) : [];
            check(result == "Concluído" && ExistingVideos.IsUsable(saved) && args.FirstOrDefault() == lesson.Url && args.Contains("--live-real-time-merge")
                  && args.Contains("Referer: https://site.example/live"), "Live DASH gravada pelo N_m3u8DL-RE com cabeçalhos");
            check(await Ffmpeg(ffmpeg, "-v", "error", "-nostdin", "-i", saved, "-map", "0:v:0", "-map", "0:a:0", "-t", "0", "-f", "null", "-") == 0,
                "Live DASH finalizada com vídeo e áudio juntos");
        }
        finally
        {
            http.Stop(); await server;
            Directory.Delete(root, true);
        }
    }

    private static async Task<int> Ffmpeg(string ffmpeg, params string[] args)
    {
        var info = new ProcessStartInfo(ffmpeg) { UseShellExecute = false, RedirectStandardError = true, RedirectStandardOutput = true, CreateNoWindow = true };
        foreach (var a in args) info.ArgumentList.Add(a);
        using var p = Process.Start(info)!;
        var e = p.StandardError.ReadToEndAsync(); var o = p.StandardOutput.ReadToEndAsync();
        await p.WaitForExitAsync(); await e; await o; return p.ExitCode;
    }
}
