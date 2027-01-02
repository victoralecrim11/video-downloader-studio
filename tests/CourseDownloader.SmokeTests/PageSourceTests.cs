using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using CourseDownloader.Core;

// Páginas de outros sites (Vimeo, Twitch, player embutido...) resolvidas pelo yt-dlp.
internal static class PageSourceTests
{
    public static async Task RunAsync(Action<bool, string> check)
    {
        check(MediaSources.Classify("https://cdn.test/aula.html") == MediaKind.Page, "Página .html vai para o yt-dlp");
        check(MediaSources.Classify("https://vimeo.com/76979871", MediaSources.PageHint) == MediaKind.Page
            && MediaSources.NormalizeHint("Pagina") == MediaSources.PageHint, "Dica \"pagina\" leva ao yt-dlp");
        check(MediaSources.Classify("https://vimeo.com/76979871") == MediaKind.Unknown, "Página sem extensão é detectada no download");
        check(MediaSources.Classify("https://cdn.test/a.mp4", MediaSources.PageHint) == MediaKind.Direct, "Extensão de mídia prevalece sobre a dica de página");
        check(MediaSources.IsYouTube("https://youtu.be/dQw4w9WgXcQ") && !MediaSources.IsYouTube("https://vimeo.com/1"), "YouTube separado das outras páginas");
        check(CourseManifest.FromText("https://www.dailymotion.com/video/x8abc12\nhttps://site.test/aula.html", "C").Aulas.Count == 2,
            "TXT aceita links de páginas");
        try { MediaSources.PageUrl("https://user:senha@site.test/v"); check(false, "Página com credenciais"); }
        catch (FormatException) { check(true, "Página com credenciais recusada"); }

        // Um vídeo: a aula usa a própria URL da página.
        var single = MediaSources.ParsePageMetadata("""{"id":"76979871","title":" The New Vimeo Player ","webpage_url":"https://vimeo.com/76979871","extractor_key":"Vimeo"}""",
            "https://vimeo.com/76979871", false);
        check(single is { Curso: "The New Vimeo Player", Aulas: [{ Titulo: "The New Vimeo Player", Url: "https://vimeo.com/76979871", Tipo: "pagina" }] },
            "Consulta de página vira uma aula com dica de página");
        var list = """
            {"_type":"playlist","title":"Canal","entries":[
              {"_type":"url","title":"Aula 1","url":"https://vimeo.com/1"},
              {"_type":"url","title":"","webpage_url":"https://vimeo.com/2"},
              {"_type":"url","title":"Repetida","url":"https://vimeo.com/1"},
              {"_type":"url","title":"Agendada","url":"https://vimeo.com/3","live_status":"is_upcoming"},
              {"_type":"url","title":"Ao vivo","url":"https://vimeo.com/4","live_status":"is_live"},
              {"_type":"url","title":"Privada","url":"https://vimeo.com/5","availability":"private"},
              {"_type":"url","title":"Sem link","url":"76979871"},
              {"_type":"url","title":"No YouTube","url":"https://www.youtube.com/watch?v=dQw4w9WgXcQ&t=3"}]}
            """;
        var playlist = MediaSources.ParsePageMetadata(list, "https://vimeo.com/canal", true);
        check(playlist.Curso == "Canal" && playlist.Aulas.Select(a => a.Url).SequenceEqual(new[]
            { "https://vimeo.com/1", "https://vimeo.com/2", "https://www.youtube.com/watch?v=dQw4w9WgXcQ" })
            && playlist.Aulas[1].Titulo == "Vídeo 002" && playlist.Aulas[2].Tipo == null && playlist.Aulas[0].Tipo == "pagina",
            "Playlist de página: entradas válidas, sem repetidas, agendadas, lives e privadas; YouTube pelo caminho próprio");
        try { MediaSources.ParsePageMetadata(list, "https://vimeo.com/canal", false); check(false, "Playlist em modo vídeo único"); }
        catch (FormatException ex) { check(ex.Message.Contains("Playlist"), "Playlist consultada como vídeo único pede o modo Playlist"); }

        // Argumentos do yt-dlp: sem configuração do usuário, saída fixa em MP4 e % do título escapado.
        var video = DownloadEngine.PageArguments("https://vimeo.com/1", "/w", "001 - 100%", "/ff", false, new Dictionary<string, string> { ["Referer"] = "https://site.test/" });
        check(video.Take(2).SequenceEqual(new[] { "--ignore-config", "--no-plugin-dirs" }) && video.Contains("--remux-video")
            && video.Contains("Referer:https://site.test/") && video[^1] == "https://vimeo.com/1" && video[^2] == "--"
            && video.Contains(Path.Combine("/w", "001 - 100%%") + ".%(ext)s"), "yt-dlp de página: MP4, cabeçalhos e nome escapado");
        var audio = DownloadEngine.PageArguments("https://vimeo.com/1", "/w", "001", "/ff", true, null);
        check(audio.Contains("ba[ext=m4a]/ba/b") && audio.Contains(Path.Combine("/w", "001") + ".source.%(ext)s") && !audio.Contains("--remux-video"),
            "yt-dlp de página em áudio guarda a faixa original para converter");
        check(LiveStreams.YtDlpRecordArguments("https://www.twitch.tv/canal", "/w/x.live.ts", "/ff")[^1] == "https://www.twitch.tv/canal",
            "Gravação ao vivo de página usa a URL da página");

        var failures = new DownloadFailures();
        failures.Observe("ERROR: Unsupported URL: https://curso.test/login");
        check(failures.Explain(false) is { Permanent: true } f && f.Message.Contains("Capturar vídeos"), "Página sem vídeo explicada");
        failures = new DownloadFailures();
        failures.Observe("ERROR: [Generic] This video is DRM protected");
        failures.Observe("ERROR: HTTP Error 403: Forbidden");
        check(failures.Explain(false)?.Message.Contains("DRM") == true, "DRM explicado");

        if (Environment.GetEnvironmentVariable("COURSE_STUDIO_TEST_YTDLP") is { Length: > 0 } ytDlp
            && Environment.GetEnvironmentVariable("COURSE_STUDIO_TEST_FFMPEG") is { Length: > 0 } ffmpeg)
            await RealYtDlpAsync(check, ytDlp, ffmpeg);
    }

    // Página local com <video>: consulta, download em MP4 e em MP3 pelo yt-dlp real.
    private static async Task RealYtDlpAsync(Action<bool, string> check, string ytDlp, string ffmpeg)
    {
        var temp = Path.Combine(Path.GetTempPath(), "page-test-" + Guid.NewGuid());
        Directory.CreateDirectory(temp);
        var clip = Path.Combine(temp, "clip.mp4");
        using (var p = Process.Start(new ProcessStartInfo(ffmpeg, ["-v", "error", "-f", "lavfi", "-i", "color=c=red:s=160x120:r=24:d=2", "-f", "lavfi", "-i",
                   "sine=frequency=440:sample_rate=44100:duration=2", "-c:v", "libx264", "-c:a", "aac", "-shortest", clip]))!)
            await p.WaitForExitAsync();
        var listener = new TcpListener(IPAddress.Loopback, 0); listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port; listener.Stop();
        using var http = new HttpListener(); http.Prefixes.Add($"http://127.0.0.1:{port}/"); http.Start();
        using var stop = new CancellationTokenSource();
        var server = Task.Run(async () =>
        {
            while (!stop.IsCancellationRequested)
            {
                HttpListenerContext ctx;
                try { ctx = await http.GetContextAsync(); } catch (Exception) { return; }
                var path = ctx.Request.Url!.AbsolutePath;
                var body = path.StartsWith("/clip") ? await File.ReadAllBytesAsync(clip)
                    : path == "/vazio.html" ? "<html><body>Entre para continuar</body></html>"u8.ToArray()
                    : System.Text.Encoding.UTF8.GetBytes("<!DOCTYPE html><html><head><title>Aula de teste</title></head><body><video controls><source src=\"/clip.mp4\" type=\"video/mp4\"></video></body></html>");
                ctx.Response.ContentType = path.StartsWith("/clip") ? "video/mp4" : "text/html; charset=utf-8";
                ctx.Response.ContentLength64 = body.Length;
                try { await ctx.Response.OutputStream.WriteAsync(body); ctx.Response.Close(); } catch (Exception) { }
            }
        });
        try
        {
            var page = $"http://127.0.0.1:{port}/aula/1";
            var manifest = await MediaSources.InspectAsync(ytDlp, page, false, CancellationToken.None);
            check(manifest.Aulas is [{ Tipo: "pagina" } lesson] && lesson.Url == page, "yt-dlp real consulta página com <video>");
            // Sem dica: o link sem extensão é detectado como página pelo conteúdo e baixado pelo yt-dlp.
            var engine = new DownloadEngine("", ffmpeg, ytDlp);
            var outDir = Path.Combine(temp, "out");
            var result = await engine.DownloadAsync(new Lesson(1, "Aula 100%", page), outDir, CancellationToken.None);
            var mp4 = Path.Combine(outDir, "001 - Aula 100%.mp4");
            check(result == "Concluído" && File.Exists(mp4) && new FileInfo(mp4).Length > 1000, "yt-dlp real baixa página em MP4");
            var mp3 = await engine.DownloadAsync(new Lesson(2, "Áudio", page) { Tipo = MediaSources.PageHint }, outDir, CancellationToken.None, format: OutputFormat.Mp3);
            check(mp3 == "Concluído" && File.Exists(Path.Combine(outDir, "002 - Áudio.mp3")), "yt-dlp real baixa página em MP3");
            try
            {
                await engine.DownloadAsync(new Lesson(3, "Sem vídeo", $"http://127.0.0.1:{port}/vazio.html"), outDir, CancellationToken.None);
                check(false, "Página sem vídeo");
            }
            catch (DownloadFailedException ex) { check(ex.Permanent && ex.Message.Contains("não encontrou vídeo"), "Página sem vídeo falha com mensagem clara"); }
        }
        finally { stop.Cancel(); http.Stop(); try { await server; } catch (Exception) { } Directory.Delete(temp, true); }
    }
}
