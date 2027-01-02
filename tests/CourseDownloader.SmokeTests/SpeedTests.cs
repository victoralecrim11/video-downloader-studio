using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using CourseDownloader.Core;

/// <summary>Conexões por aula, cópia sem recodificar no download direto e na união das aulas.</summary>
internal static class SpeedTests
{
    public static async Task RunAsync(Action<bool, string> check)
    {
        check(DownloadConnections.PerDownload(1, 10) == 16 && DownloadConnections.PerDownload(2, 10) == 16 && DownloadConnections.PerDownload(4, 10) == 8
            && DownloadConnections.PerDownload(16, 100) == 4 && DownloadConnections.PerDownload(null, 100) == 4, "Conexões por aula diminuem conforme a fila cresce");
        check(DownloadConnections.PerDownload(null, 1) == 16 && DownloadConnections.PerDownload(8, 2) == 16 && DownloadConnections.PerDownload(2, 0) == 16,
            "Fila curta usa o máximo por aula mesmo com limite alto");

        const string log = """
            Input #0, mov,mp4,m4a,3gp,3g2,mj2, from 'a.mp4':
              Stream #0:0[0x1](und): Video: h264 (High) (avc1 / 0x31637661), yuv420p(tv, bt709, progressive), 1920x1080 [SAR 1:1 DAR 16:9], 2711 kb/s, 30 fps, 90k tbn (default)
              Stream #0:1[0x2](por): Audio: aac (LC) (mp4a / 0x6134706D), 48000 Hz, stereo, fltp, 128 kb/s (default)
            Output #0, h264, to 'pipe:1':
              Stream #0:0(und): Video: hevc, yuv420p, 640x360
            """;
        check(StreamInfo.Parse(log) is { PlainH264: true, Aac: true, Rotated: false, Width: 1920, Height: 1080, AudioFormat: "aac (LC)|48000|stereo" }, "Faixas da origem lidas do FFmpeg");
        check(StreamInfo.Parse(log.Replace("yuv420p(tv", "yuv420p10le(tv")) is { PlainH264: false } && StreamInfo.Parse(log.Replace("Video: h264", "Video: hevc")) is { PlainH264: false }
            && StreamInfo.Parse("a.mp4: No such file or directory") == null, "Vídeo de 10 bits, HEVC ou ilegível não é copiado");
        check(OutputFormats.Mp4Arguments(null).Contains("libx264") && OutputFormats.Mp4Arguments(StreamInfo.Parse(log.Replace("Audio: aac", "Audio: opus"))) is var opus
            && opus.Contains("copy") && opus.Contains("aac") && !opus.Contains("libx264"), "MP4 direto recodifica só a faixa incompatível");
        check(StreamInfo.ParameterSets([0, 0, 0, 1, 0x67, 1, 2, 0, 0, 1, 0x68, 3, 0, 0, 1, 0x65, 9]) == "670102 6803" && StreamInfo.ParameterSets([0, 0, 1, 0x41, 9]) == null
            && StreamInfo.ParameterSets([]) == null, "Parâmetros H.264 do primeiro quadro");

        if (Environment.GetEnvironmentVariable("COURSE_STUDIO_TEST_FFMPEG") is not { Length: > 0 } ffmpeg) return;
        var root = Directory.CreateTempSubdirectory("studio-rápido d'água-").FullName;
        try
        {
            await CompileAsync(ffmpeg, root, check);
            await DownloadAsync(ffmpeg, root, check);
        }
        finally { Directory.Delete(root, true); }
    }

    private static async Task CompileAsync(string ffmpeg, string root, Action<bool, string> check)
    {
        async Task<CompilationInput> Lesson(int order, string size, double seconds, double? audio, string colour = "", int fps = 30)
        {
            var path = Path.Combine(root, $"{order:D3} - Aula.mp4");
            string[] sound = audio is { } length ? ["-f", "lavfi", "-i", $"sine=frequency={order * 200}:sample_rate=48000:duration={Text(length)}"] : [];
            await RunAsync(ffmpeg, ["-v", "error", "-y", "-f", "lavfi", "-i", $"testsrc=s={size}:r={fps}:d={Text(seconds)}", .. sound, "-c:v", "libx264", "-preset", "veryfast",
                "-pix_fmt", "yuv420p", .. colour.Length > 0 ? new[] { "-colorspace", colour } : [], "-c:a", "aac", "-video_track_timescale", "90000", path]);
            return new(new Lesson(order, "Aula", ""), path);
        }
        async Task<(double Seconds, string[] Frames)> Compile(string name, int height, IProgress<CompilationProgress>? progress, params CompilationInput[] inputs)
        {
            var output = Path.Combine(root, name + ".mp4");
            await VideoCompiler.CompileAsync(ffmpeg, new(output, inputs), height, CancellationToken.None, progress);
            check(!Directory.EnumerateDirectories(root, ".work-*").Any(), $"União {name}: temporários removidos");
            return ((await UploadPreflight.ProbeAsync(ffmpeg, output, CancellationToken.None)).TotalSeconds, await Frames(ffmpeg, output));
        }
        Task<VideoCompiler.CopyPlan?> Plan(int height, params CompilationInput[] inputs) => VideoCompiler.CopyPlanAsync(ffmpeg, new("", inputs), height, CancellationToken.None);

        var (a, b) = (await Lesson(1, "320x180", 2, 2), await Lesson(2, "320x180", 3, 3));
        var originals = (await Frames(ffmpeg, a.Path)).Concat(await Frames(ffmpeg, b.Path)).ToArray();
        check(await Plan(720, a, b) is { SameAudio: true } same && !same.Convert.Contains(true), "Aulas com o mesmo formato são emendadas sem recodificar");
        var joined = await Compile("iguais", 720, null, a, b);
        check(joined.Frames.SequenceEqual(originals) && Math.Abs(joined.Seconds - 5) < 0.2, "União sem recodificar mantém todos os quadros idênticos, em ordem");

        var (silent, late) = (await Lesson(3, "320x180", 2, null), await Lesson(4, "320x180", 2, 0.5));
        check(await Plan(720, a, silent) is { SameAudio: false } && await Plan(720, a, late) is { SameAudio: false }, "Aula sem áudio ou com áudio curto refaz só o áudio");
        var sound = new List<CompilationProgress>();
        var mixed = await Compile("audio", 720, new Samples(sound), a, silent, late, b);
        check(mixed.Frames.Length == originals.Length + 120 && mixed.Frames.Take(60).SequenceEqual(originals.Take(60)) && Math.Abs(mixed.Seconds - 9) < 0.3,
            "União refazendo o áudio copia o vídeo e mantém a duração");
        var adjusting = sound.Where(s => s.Message.StartsWith("Ajustando o áudio")).SkipWhile(s => s.Pace == null).ToList();
        check(adjusting.Any(s => s.Message.Contains("vídeo 4/4")) && adjusting.All(s => s.Pace > 0 && !s.Metrics.Contains("Velocidade: —")), "União refazendo o áudio informa a velocidade em todas as aulas");

        var (larger, matrix) = (await Lesson(5, "1920x1080", 1, 1), await Lesson(6, "320x180", 1, 1, "bt709"));
        check(await Plan(720, larger) == null && await Plan(1080, larger) != null, "Vídeo maior que a qualidade escolhida é recodificado");
        check(await Plan(1080, a, larger) == null, "Sem maioria do mesmo tamanho, tudo é normalizado");
        var encoded = await Compile("diferentes", 1080, null, a, larger);
        check(encoded.Frames.Length == 90 && Math.Abs(encoded.Seconds - 3) < 0.2, "União de vídeos diferentes continua normalizando");

        // Curso real: quase todas iguais, algumas com outra taxa de quadros ou outros parâmetros e poucas com outro tamanho.
        var (fast, wide, small) = (await Lesson(7, "320x180", 1, 1, fps: 60), await Lesson(8, "640x360", 1, 1, fps: 60), await Lesson(9, "160x90", 1, 1));
        check(await Plan(720, a, matrix, fast) is { SameAudio: true } varied && !varied.Convert.Contains(true), "Parâmetros H.264 diferentes no mesmo tamanho são copiados");
        CompilationInput[] course = [a, fast, small, matrix, b];
        check(await Plan(720, course) is { SameAudio: true, Width: 320, Height: 180 } partial && partial.Convert.SequenceEqual([false, false, true, false, false]), "Só a aula de outro tamanho é convertida");
        var samples = new List<CompilationProgress>();
        var hybrid = await Compile("curso", 720, new Samples(samples), course);
        string[][] pieces = [await Frames(ffmpeg, a.Path), await Frames(ffmpeg, fast.Path), await Frames(ffmpeg, matrix.Path), await Frames(ffmpeg, b.Path)];
        check(hybrid.Frames.Length == 60 + 60 + 30 + 30 + 90 && hybrid.Frames[..120].SequenceEqual(pieces[0].Concat(pieces[1])) && hybrid.Frames[150..].SequenceEqual(pieces[2].Concat(pieces[3]))
            && Math.Abs(hybrid.Seconds - 8) < 0.3, "União mista mantém idênticos os quadros das aulas copiadas, em ordem");
        check(samples.Any(s => s.Message.StartsWith("Convertendo vídeo 1/1") && s is { Pace: > 0, Eta: not null }) && samples.Any(s => s.BytesPerSecond > 0) && samples.All(s => s.Percent is null or >= 0 and <= 100),
            "União informa velocidade e tempo restante");
        var silentMix = await Compile("curso-mudo", 720, null, a, silent, small, b);
        check(silentMix.Frames.Length == 60 + 60 + 30 + 90 && silentMix.Frames[..60].SequenceEqual(pieces[0]) && Math.Abs(silentMix.Seconds - 8) < 0.3, "União mista também refaz o áudio que falta");
        check(await Plan(720, a, b, small, wide) == null, "Aula maior que a maioria não perde resolução");

        if (!OperatingSystem.IsWindows()) await ChipAsync(ffmpeg, root, check, [a, small, b, fast, matrix], [a, larger]);

        // Junção sem FFmpeg: compara com a decodificação de cada origem, com B-frames, GOP aberto e parâmetros diferentes.
        var plain = Path.Combine(root, "sem-b.mp4"); var open = Path.Combine(root, "aberto.mp4");
        await RunAsync(ffmpeg, ["-v", "error", "-f", "lavfi", "-i", "testsrc2=s=320x180:r=60:d=1.51", "-f", "lavfi", "-i", "sine=frequency=700:sample_rate=48000:duration=1.51",
            "-c:v", "libx264", "-preset", "ultrafast", "-bf", "0", "-pix_fmt", "yuv420p", "-c:a", "aac", "-video_track_timescale", "90000", plain]);
        await RunAsync(ffmpeg, ["-v", "error", "-f", "lavfi", "-i", "testsrc2=s=320x180:r=30:d=2", "-f", "lavfi", "-i", "sine=frequency=900:sample_rate=48000:duration=2",
            "-c:v", "libx264", "-preset", "slow", "-x264-params", "aud=1:open-gop=1:keyint=15", "-pix_fmt", "yuv420p", "-c:a", "aac", "-video_track_timescale", "90000", open]);
        foreach (var order in new[] { new[] { a.Path, plain, open, fast.Path, a.Path }, [open, a.Path, open], [plain, open] })
        {
            var direct = Path.Combine(root, "direto.mp4"); File.Delete(direct);
            long reached = 0, size = 0;
            var ok = await Mp4Joiner.TryJoinAsync(order, direct, CancellationToken.None, (done, all) => (reached, size) = (done, all));
            var expected = new List<string>(); double length = 0;
            foreach (var path in order) { expected.AddRange(await Frames(ffmpeg, path)); length += Mp4Tracks.Read(path)!.VideoSeconds; }
            check(ok && size > 0 && reached == size && (await Frames(ffmpeg, direct)).SequenceEqual(expected), $"Cópia direta de {order.Length} aulas mantém todos os quadros");
            check(Mp4Tracks.Read(direct) is { } tracks && tracks.VideoSeconds - length is >= -0.01 and < 0.3 && Math.Abs(tracks.VideoSeconds - tracks.AudioSeconds) < 0.1, "Cópia direta mantém vídeo e áudio com a mesma duração");
        }
        var refused = Path.Combine(root, "recusado.mp4");
        check(!await Mp4Joiner.TryJoinAsync([a.Path, silent.Path], refused, CancellationToken.None) && !await Mp4Joiner.TryJoinAsync([a.Path, larger.Path], refused, CancellationToken.None)
            && !File.Exists(refused), "Aula sem áudio ou de outro tamanho fica para o FFmpeg");
        using (var stopped = new CancellationTokenSource())
        {
            var canceled = false;
            try { await Mp4Joiner.TryJoinAsync([a.Path, b.Path], refused, stopped.Token, (_, _) => stopped.Cancel()); } catch (OperationCanceledException) { canceled = true; }
            check(canceled && !File.Exists(refused), "Cancelar a cópia direta remove o arquivo parcial");
        }

        var time = TimeSpan.Zero;
        var tracker = new CompilationTracker(new Samples(samples), [60, 180], () => time);
        tracker.Start(0, "x", 60); time = TimeSpan.FromSeconds(10); tracker.Observe(0, "out_time_us=30000000");
        check(samples[^1] is { Percent: 12.5, Pace: 3 } first && first.Eta == TimeSpan.FromSeconds(70), "Restante considera todas as conversões");
        tracker.Finish(0); time = TimeSpan.FromSeconds(20); tracker.Start(1, "y", 180); tracker.Observe(1, "out_time_us=N/A");
        check(samples[^1] is { Percent: 25, Pace: 3 } second && second.Eta == TimeSpan.FromSeconds(60) && second.Metrics == "Progresso: 25% | Velocidade: 3.0x | Restante: 00:01:00", "Rodapé da união mantém a velocidade na troca de aula");
    }

    // Chip de vídeo simulado: um FFmpeg de fachada troca o Quick Sync por x264, ou falha, e anota o que foi pedido.
    [System.Runtime.Versioning.UnsupportedOSPlatform("windows")]
    private static async Task ChipAsync(string ffmpeg, string root, Action<bool, string> check, CompilationInput[] mixed, CompilationInput[] different)
    {
        async Task<string[]> Run(string name, string failure, int frames, CompilationInput[] inputs, int height)
        {
            var (fake, log, output) = (Path.Combine(root, name), Path.Combine(root, name + ".log"), Path.Combine(root, name + ".mp4"));
            await File.WriteAllTextAsync(fake, $$"""
                #!/bin/bash
                kind=x264; [[ "$*" == *"h264_qsv -preset"* ]] && kind=chip; [[ "$*" == *vpp_qsv* ]] && kind=completo; [[ "$*" == *"color=black"* ]] && kind=teste
                [[ "$*" == *libx264* || $kind != x264 ]] && echo $kind >> "{{log}}"
                {{failure}}
                args=(); skip=0; opened=0
                for a in "$@"; do
                  if (( skip )); then skip=0; continue; fi
                  case "$a" in
                    -hwaccel|-hwaccel_output_format|-global_quality) skip=1; continue;;
                    -i) opened=1;;
                    h264_qsv) if (( opened )); then a=libx264; else a=h264; fi;;
                    vpp_qsv=*) a="scale=${a#vpp_qsv=}";;
                  esac
                  args+=("$a")
                done
                exec "{{ffmpeg}}" "${args[@]}"
                """.Replace("\r", ""));
            File.SetUnixFileMode(fake, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            await VideoCompiler.CompileAsync(fake, new(output, inputs), height, CancellationToken.None);
            check((await Frames(ffmpeg, output)).Length == frames, $"Chip de vídeo ({name}): nenhum quadro perdido");
            return await File.ReadAllLinesAsync(log);
        }
        var full = await Run("completo", "", 270, mixed, 720);
        check(full.SequenceEqual(["teste", "completo"]), "Aula de outro tamanho é convertida inteira no chip de vídeo");
        var broken = await Run("quebrado", "[[ $kind == completo || $kind == chip ]] && exit 1", 270, mixed, 720);
        check(broken.SequenceEqual(["teste", "completo", "chip", "x264"]), "Falha do chip passa a aula para o processador");
        var absent = await Run("ausente", "[[ $kind != x264 ]] && exit 1", 270, mixed, 720);
        check(absent.SequenceEqual(["teste", "x264"]), "Sem chip de vídeo, a conversão usa o processador");
        // A última opção é a saída: aqui o chip grava um quadro só e termina com código 0.
        var cut = await Run("cortado", "[[ $kind == completo ]] && set -- \"${@:1:$#-1}\" -frames:v 1 \"${@: -1}\"", 90, different, 1080);
        check(cut.Contains("completo") && cut.Count(k => k == "chip") == 2, "Vídeo que o chip deixou incompleto é refeito");
    }

    private sealed class Samples(List<CompilationProgress> list) : IProgress<CompilationProgress>
    {
        public void Report(CompilationProgress value) { lock (list) list.Add(value); }
    }

    private static async Task DownloadAsync(string ffmpeg, string root, Action<bool, string> check)
    {
        var site = Directory.CreateDirectory(Path.Combine(root, "site")).FullName;
        var source = Path.Combine(site, "aula.mp4");
        await RunAsync(ffmpeg, ["-v", "error", "-f", "lavfi", "-i", "testsrc=s=320x180:r=30:d=20", "-f", "lavfi", "-i", "sine=frequency=500:sample_rate=48000:duration=20",
            "-c:v", "libx264", "-preset", "veryfast", "-g", "15", "-pix_fmt", "yuv420p", "-c:a", "aac", "-movflags", "+faststart", source]);
        string[] hls = ["-hls_time", "0.5", "-hls_playlist_type", "vod"];
        await RunAsync(ffmpeg, ["-v", "error", "-i", source, "-c", "copy", .. hls, "-hls_segment_filename", Path.Combine(site, "s%03d.ts"), Path.Combine(site, "aula.m3u8")]);
        // Vídeo e áudio em playlists separadas, como em muitos cursos.
        await RunAsync(ffmpeg, ["-v", "error", "-i", source, "-map", "0:v", "-c", "copy", .. hls, "-hls_segment_filename", Path.Combine(site, "v%03d.ts"), Path.Combine(site, "video.m3u8")]);
        await RunAsync(ffmpeg, ["-v", "error", "-i", source, "-map", "0:a", "-c", "copy", .. hls, "-hls_segment_filename", Path.Combine(site, "a%03d.ts"), Path.Combine(site, "audio.m3u8")]);
        await File.WriteAllTextAsync(Path.Combine(site, "separado.m3u8"), "#EXTM3U\n#EXT-X-MEDIA:TYPE=AUDIO,GROUP-ID=\"a\",NAME=\"pt\",LANGUAGE=\"pt\",DEFAULT=YES,URI=\"audio.m3u8\"\n" +
            "#EXT-X-STREAM-INF:BANDWIDTH=900000,RESOLUTION=320x180,CODECS=\"avc1.64000d,mp4a.40.2\",AUDIO=\"a\"\nvideo.m3u8\n");

        var probe = new TcpListener(IPAddress.Loopback, 0); probe.Start();
        var port = ((IPEndPoint)probe.LocalEndpoint).Port; probe.Stop();
        using var http = new HttpListener();
        http.Prefixes.Add($"http://127.0.0.1:{port}/");
        http.Start();
        int active = 0, peak = 0, refused = 0, maximum = int.MaxValue;
        async Task Answer(HttpListenerContext context)
        {
            var path = Path.Combine(site, context.Request.Url!.AbsolutePath.TrimStart('/'));
            var segment = path.EndsWith(".ts", StringComparison.Ordinal);
            try
            {
                var now = segment ? Interlocked.Increment(ref active) : 0;
                InterlockedMax(ref peak, now);
                if (segment) await Task.Delay(60);
                if (now > maximum) { Interlocked.Increment(ref refused); context.Response.StatusCode = 429; }
                else
                {
                    var bytes = await File.ReadAllBytesAsync(path);
                    context.Response.ContentLength64 = bytes.Length;
                    await context.Response.OutputStream.WriteAsync(bytes);
                }
            }
            catch (Exception) { }
            finally { if (segment) Interlocked.Decrement(ref active); try { context.Response.Close(); } catch (Exception) { } }
        }
        var server = Task.Run(async () =>
        {
            while (true)
            {
                try { _ = Answer(await http.GetContextAsync()); } catch (Exception) { return; }
            }
        });
        try
        {
            var original = await Frames(ffmpeg, source);
            var direct = new Lesson(1, "Direta", $"http://127.0.0.1:{port}/aula.mp4");
            var folder = Path.Combine(root, "direto");
            check(await new DownloadEngine("", ffmpeg).DownloadAsync(direct, folder, CancellationToken.None) == DownloadStatus.Completed
                && (await Frames(ffmpeg, Path.Combine(folder, "001 - Direta.mp4"))).SequenceEqual(original), "MP4 direto em H.264 é copiado sem recodificar");

            // Opcional: precisa do N_m3u8DL-RE (COURSE_STUDIO_TEST_HLS_ENGINES, caminhos separados por |).
            foreach (var engine in (Environment.GetEnvironmentVariable("COURSE_STUDIO_TEST_HLS_ENGINES") ?? "").Split('|', StringSplitOptions.RemoveEmptyEntries))
            {
                async Task Hls(string playlist, int limit, string label, Func<bool> expected)
                {
                    (peak, refused, maximum) = (0, 0, limit);
                    var target = Directory.CreateTempSubdirectory("studio-hls-").FullName;
                    try
                    {
                        var status = await new DownloadEngine(engine, ffmpeg).DownloadAsync(new Lesson(1, "HLS", $"http://127.0.0.1:{port}/{playlist}"), target,
                            CancellationToken.None, connections: 16);
                        var file = Path.Combine(target, "001 - HLS.mp4");
                        var frames = await Frames(ffmpeg, file);
                        var info = await StreamInfo.ProbeAsync(ffmpeg, file, [], CancellationToken.None);
                        Console.WriteLine($"  {Path.GetFileName(engine)} {playlist}: pico de {peak} conexões, {refused} recusadas, {status}, {frames.Length}/{original.Length} quadros, áudio {info?.Audio}");
                        check(status == DownloadStatus.Completed && frames.SequenceEqual(original) && info?.Aac == true && expected(), label);
                    }
                    finally { Directory.Delete(target, true); }
                }
                await Hls("aula.m3u8", int.MaxValue, "HLS com 16 conexões chega completo", () => peak > 8);
                await Hls("separado.m3u8", int.MaxValue, "HLS com áudio separado chega completo", () => peak > 8);
                await Hls("aula.m3u8", 4, "Servidor que recusa mais de 4 conexões ainda entrega a aula completa", () => refused > 0);
            }
        }
        finally { http.Stop(); await server; }
    }

    private static void InterlockedMax(ref int target, int value)
    {
        int seen;
        while (value > (seen = Volatile.Read(ref target)) && Interlocked.CompareExchange(ref target, value, seen) != seen) { }
    }

    private static string Text(double value) => value.ToString(System.Globalization.CultureInfo.InvariantCulture);

    // Um hash por quadro decodificado: mostra se a imagem mudou, faltou ou saiu de ordem.
    private static async Task<string[]> Frames(string ffmpeg, string path) =>
        (await RunAsync(ffmpeg, ["-v", "error", "-i", path, "-map", "0:v:0", "-fps_mode", "passthrough", "-f", "framemd5", "-"]))
            .Split('\n').Where(l => l.Length > 0 && l[0] != '#').Select(l => l[(l.LastIndexOf(',') + 1)..].Trim()).ToArray();

    private static async Task<string> RunAsync(string ffmpeg, string[] arguments)
    {
        var info = new ProcessStartInfo(ffmpeg) { UseShellExecute = false, RedirectStandardError = true, RedirectStandardOutput = true, CreateNoWindow = true };
        foreach (var argument in arguments) info.ArgumentList.Add(argument);
        using var process = Process.Start(info)!;
        var error = process.StandardError.ReadToEndAsync(); var output = process.StandardOutput.ReadToEndAsync();
        await process.WaitForExitAsync();
        if (process.ExitCode != 0) throw new IOException(await error);
        return await output;
    }
}
