using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text.Json;
using CourseDownloader.Core;

internal static class OutputFormatTests
{
    public static async Task RunAsync(Action<bool, string> check)
    {
        check(OutputFormats.Parse(null) == OutputFormat.Mp4 && OutputFormats.Parse("") == OutputFormat.Mp4 && OutputFormats.Parse(" .MP3 ") == OutputFormat.Mp3, "Formato ausente é MP4; id normalizado");
        check(OutputFormats.All.Select(OutputFormats.Id).SequenceEqual(new[] { "mp4", "mkv", "webm", "mp3", "m4a", "opus" }), "Formatos de vídeo e áudio disponíveis");
        try { OutputFormats.Parse("exe"); check(false, "Formato desconhecido recusado"); } catch (FormatException) { check(true, "Formato desconhecido recusado"); }
        check(MediaSources.Classify("https://example.com/podcast.mp3?t=1") == MediaKind.Direct && OutputFormats.IsAudioSource("https://example.com/a.m4a"), "Fonte direta de áudio aceita");
        check(!OutputFormats.IsAudioSource("https://example.com/a.mp4") && OutputFormats.IsAudioFile("/tmp/001 - Aula.opus"), "Distinção entre fonte de vídeo e de áudio");

        var manifest = CourseManifest.Validate(new("Curso", null, [new(1, "Aula", "https://example.com/a.mp3")]) { Formato = "MP3" });
        check(manifest.Formato == "mp3", "Manifesto normaliza o formato");
        check(CourseManifest.Validate(new("Curso", null, [new(1, "Aula", "https://example.com/a.mp4")]) { Formato = "mp4" }).Formato == null, "MP4 continua implícito no manifesto");
        var json = JsonSerializer.Serialize(manifest);
        var back = JsonSerializer.Deserialize<CourseManifest>(json, new JsonSerializerOptions { PropertyNameCaseInsensitive = true })!;
        check(back.Formato == "mp3" && !json.Contains("OutputFormat"), "Formato preservado no JSON sem campos extras");
        var fromExtension = JsonSerializer.Deserialize<CourseManifest>("{\"curso\":\"C\",\"formato\":\"opus\",\"aulas\":[{\"ordem\":1,\"titulo\":\"A\",\"url\":\"https://example.com/a.m3u8\",\"tipo\":\"hls\"}]}", new JsonSerializerOptions { PropertyNameCaseInsensitive = true })!;
        check(CourseManifest.Validate(fromExtension).Formato == "opus", "Lista da extensão com formato e tipo aceita");
        try { CourseManifest.Validate(fromExtension with { Formato = "avi" }); check(false, "Formato inválido no manifesto recusado"); }
        catch (FormatException) { check(true, "Formato inválido no manifesto recusado"); }
        try { OutputFormats.EnsureCompatible(OutputFormat.Mp3, CompilationMode.PerModule, []); check(false, "Áudio não compila em vídeo"); }
        catch (FormatException) { check(true, "Áudio não compila em vídeo"); }
        try { OutputFormats.EnsureCompatible(OutputFormat.Mp4, CompilationMode.Separate, ["https://example.com/a.mp3"]); check(false, "Fonte de áudio exige formato de áudio"); }
        catch (FormatException) { check(true, "Fonte de áudio exige formato de áudio"); }
        OutputFormats.EnsureCompatible(OutputFormat.Mkv, CompilationMode.WholeCourse, ["https://example.com/a.m3u8"]);
        check(true, "Formato de vídeo alternativo aceita compilação");

        var root = Directory.CreateTempSubdirectory("studio-formats-").FullName;
        try
        {
            var lesson = new Lesson(1, "Aula", "https://example.com/a.m3u8");
            var course = new CourseManifest("Curso", null, [lesson]);
            File.WriteAllText(Path.Combine(root, "001 - Aula.mkv"), "x");
            check(ExistingVideos.Find(root, course, lesson, true) == null && ExistingVideos.Find(root, course, lesson, true, ".mkv") is { Exact: true }, "Detecção de existente respeita o formato");
            var renamed = LessonFileRenamer.Organize(root, course, [lesson with { Titulo = "Nova" }], new Dictionary<int, string> { [1] = Path.Combine(root, "001 - Aula.mkv") }, true, true);
            check(renamed == 1 && File.Exists(Path.Combine(root, "001 - Nova.mkv")), "Renomear preserva a extensão do arquivo");
            var audio = Path.Combine(root, "002 - Audio.mp3"); File.WriteAllText(audio, "x");
            try { await VideoCompiler.CompileAsync("unused", new(Path.Combine(root, "out.mp4"), [new(new(2, "Audio", ""), audio)]), 720, CancellationToken.None); check(false, "Compilação de áudio bloqueada"); }
            catch (IOException) { check(true, "Compilação de áudio bloqueada"); }

            if (Environment.GetEnvironmentVariable("COURSE_STUDIO_TEST_FFMPEG") is not { Length: > 0 } ffmpeg) return;
            async Task<int> Run(params string[] args)
            {
                var info = new ProcessStartInfo(ffmpeg) { UseShellExecute = false, RedirectStandardError = true, RedirectStandardOutput = true, CreateNoWindow = true };
                foreach (var a in args) info.ArgumentList.Add(a);
                using var p = Process.Start(info)!;
                var e = p.StandardError.ReadToEndAsync(); var o = p.StandardOutput.ReadToEndAsync();
                await p.WaitForExitAsync(); await e; await o; return p.ExitCode;
            }
            Task<int> Has(string file, string stream) => Run("-v", "error", "-nostdin", "-i", file, "-map", "0:" + stream + ":0", "-t", "0", "-f", "null", "-");
            var source = Path.Combine(root, "fonte.mp4");
            check(await Run("-v", "error", "-f", "lavfi", "-i", "color=c=teal:s=160x120:r=24:d=1", "-f", "lavfi", "-i", "sine=frequency=500:sample_rate=48000:duration=1",
                "-c:v", "libx264", "-pix_fmt", "yuv420p", "-c:a", "aac", "-shortest", source) == 0, "Fixture MP4 sintético");
            var mp3Source = Path.Combine(root, "fonte.mp3");
            check(await Run("-v", "error", "-f", "lavfi", "-i", "sine=frequency=700:sample_rate=44100:duration=1", "-c:a", "libmp3lame", mp3Source) == 0, "Fixture MP3 sintético");

            // Real HTTP on loopback, exactly as a direct source captured by the extension.
            var probe = new TcpListener(IPAddress.Loopback, 0); probe.Start();
            var port = ((IPEndPoint)probe.LocalEndpoint).Port; probe.Stop();
            using var http = new HttpListener();
            http.Prefixes.Add($"http://127.0.0.1:{port}/");
            http.Start();
            using var stop = new CancellationTokenSource();
            var server = Task.Run(async () =>
            {
                while (!stop.IsCancellationRequested)
                {
                    HttpListenerContext ctx;
                    try { ctx = await http.GetContextAsync(); } catch (Exception) { break; }
                    var route = ctx.Request.Url!.AbsolutePath;
                    // Extensionless link that only answers with the headers captured by the browser.
                    // Links expirados: o FFmpeg recebe 403/404 direto, sem passar pela detecção de tipo.
                    if (route is "/expirado.mp4" or "/sumiu.mp4")
                    { ctx.Response.StatusCode = route == "/sumiu.mp4" ? 404 : 403; ctx.Response.Close(); continue; }
                    var guarded = route == "/protegido";
                    if (guarded && (ctx.Request.Headers["Referer"] != "https://curso.test/aula" || ctx.Request.Headers["Cookie"] != "sessao=1"
                        || ctx.Request.UserAgent != "Navegador/1.0"))
                    { ctx.Response.StatusCode = 403; ctx.Response.Close(); continue; }
                    var file = route.EndsWith(".mp3") ? mp3Source : source;
                    var bytes = await File.ReadAllBytesAsync(file);
                    ctx.Response.ContentType = guarded ? "application/octet-stream" : file == source ? "video/mp4" : "audio/mpeg";
                    ctx.Response.ContentLength64 = bytes.Length;
                    try { await ctx.Response.OutputStream.WriteAsync(bytes); ctx.Response.Close(); } catch (Exception) { }
                }
            });
            try
            {
                var engine = new DownloadEngine("", ffmpeg);
                foreach (var format in OutputFormats.All)
                {
                    var folder = Path.Combine(root, "saida-" + OutputFormats.Id(format));
                    var item = new Lesson(1, "Aula " + OutputFormats.Id(format), $"http://127.0.0.1:{port}/aula.mp4");
                    var result = await engine.DownloadAsync(item, folder, CancellationToken.None, null, null, format);
                    var file = Path.Combine(folder, CourseManifest.FileStem(item) + OutputFormats.Extension(format));
                    var video = await Has(file, "v") == 0; var sound = await Has(file, "a") == 0;
                    check(result == "Concluído" && ExistingVideos.IsUsable(file) && sound && video != OutputFormats.IsAudio(format)
                        && !Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories).Any(f => f != file),
                        $"Download direto real gera {OutputFormats.Id(format).ToUpperInvariant()} {(OutputFormats.IsAudio(format) ? "só com áudio" : "com vídeo e áudio")}, sem temporários");
                }
                var podcast = new Lesson(2, "Podcast", $"http://127.0.0.1:{port}/podcast.mp3");
                var audioFolder = Path.Combine(root, "audio");
                check(await engine.DownloadAsync(podcast, audioFolder, CancellationToken.None, null, null, OutputFormat.M4a) == "Concluído"
                    && await Has(Path.Combine(audioFolder, "002 - Podcast.m4a"), "a") == 0, "Fonte de áudio vira M4A");
                try { await engine.DownloadAsync(podcast, audioFolder, CancellationToken.None, null, null, OutputFormat.Mp4); check(false, "Fonte de áudio não vira MP4"); }
                catch (FormatException) { check(true, "Fonte de áudio não vira MP4"); }

                var guardedLesson = new Lesson(3, "Protegida", $"http://127.0.0.1:{port}/protegido")
                {
                    Cabecalhos = new Dictionary<string, string> { ["referer"] = "https://curso.test/aula", ["Cookie"] = "sessao=1", ["User-Agent"] = "Navegador/1.0" }
                };
                var guardedFolder = Path.Combine(root, "protegido");
                try { await engine.DownloadAsync(guardedLesson with { Cabecalhos = null }, guardedFolder, CancellationToken.None); check(false, "Link protegido sem cabeçalhos falha"); }
                catch (IOException) { check(true, "Link protegido sem cabeçalhos falha antes de chamar o motor"); }
                check(MediaSources.Classify(guardedLesson.Url) == MediaKind.Unknown
                    && await engine.DownloadAsync(guardedLesson, guardedFolder, CancellationToken.None) == "Concluído"
                    && await Has(Path.Combine(guardedFolder, "003 - Protegida.mp4"), "v") == 0,
                    "Link sem extensão detectado pelo conteúdo e baixado pelo FFmpeg com Referer, Cookie e User-Agent");

                async Task Expired(Lesson lesson, int status, string expected, string label)
                {
                    try { await engine.DownloadAsync(lesson, Path.Combine(root, "expirado"), CancellationToken.None); check(false, label); }
                    catch (DownloadFailedException ex) { check(ex.Status == status && ex.Permanent && ex.Message.Contains(expected), label + ": " + ex.Message); }
                }
                await Expired(new Lesson(4, "Expirada", $"http://127.0.0.1:{port}/expirado.mp4"), 403, "Referer/cookies",
                    "FFmpeg com 403 vira mensagem clara de link expirado");
                await Expired(new Lesson(5, "Expirada com cabeçalhos", $"http://127.0.0.1:{port}/expirado.mp4") { Cabecalhos = guardedLesson.Cabecalhos }, 403,
                    "mesmo com os cabeçalhos", "FFmpeg com 403 e cabeçalhos capturados sugere recapturar");
                await Expired(new Lesson(6, "Sumiu", $"http://127.0.0.1:{port}/sumiu.mp4"), 404, "não encontrou", "FFmpeg com 404 vira mensagem clara");
                await Expired(guardedLesson with { Cabecalhos = new Dictionary<string, string> { ["Cookie"] = "sessao=velha" } }, 403, "mesmo com os cabeçalhos",
                    "Detecção de tipo com 403 usa a mesma mensagem");

                // HLS and YouTube are converted after the MP4 download; exercise that step directly.
                foreach (var format in new[] { OutputFormat.Mkv, OutputFormat.Opus })
                {
                    var target = Path.Combine(root, "convertido" + OutputFormats.Extension(format));
                    await DownloadEngine.ConvertAsync(ffmpeg, source, target, format, CancellationToken.None);
                    check(await Has(target, "a") == 0 && (await Has(target, "v") == 0) != OutputFormats.IsAudio(format), $"Conversão pós-download para {OutputFormats.Id(format).ToUpperInvariant()}");
                    try { await DownloadEngine.ConvertAsync(ffmpeg, source, target, format, CancellationToken.None); check(false, "Conversão não sobrescreve"); }
                    catch (IOException) { check(true, "Conversão não sobrescreve " + OutputFormats.Id(format).ToUpperInvariant()); }
                }
            }
            finally { stop.Cancel(); http.Stop(); try { await server; } catch (Exception) { } }
        }
        finally { Directory.Delete(root, true); }
    }
}
