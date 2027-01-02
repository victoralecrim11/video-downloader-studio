using System.Diagnostics;
using System.Globalization;

namespace CourseDownloader.Core;

public sealed class DownloadEngine(string executable, string ffmpeg, string? ytDlp = null, YouTubePace? youTubePace = null)
{
    private readonly YouTubePace pace = youTubePace ?? YouTubePace.Shared;

    public async Task<string> DownloadAsync(Lesson lesson, string directory, CancellationToken token,
        IProgress<DownloadTelemetry>? progress = null, string? maxSpeed = null, OutputFormat format = OutputFormat.Mp4,
        LiveRecordingControl? live = null, int connections = DownloadConnections.Safe)
    {
        token.ThrowIfCancellationRequested();
        var tipo=MediaSources.NormalizeHint(lesson.Tipo);
        var kind=MediaSources.Classify(lesson.Url,tipo);
        var headers=RequestHeaders.Normalize(lesson.Cabecalhos);
        var sourceExtension=Path.GetExtension(new Uri(lesson.Url).AbsolutePath);
        var audioSource=OutputFormats.IsAudioSource(lesson.Url)||(kind==MediaKind.Direct&&sourceExtension.Length==0&&tipo=="audio");
        if(kind==MediaKind.Unknown)
        {
            // No usable extension or hint: read the start of the response (with the captured headers).
            var probe=await MediaProbe.DetectAsync(lesson.Url,headers,token).ConfigureAwait(false);
            (kind,audioSource,sourceExtension)=(probe.Kind,probe.Audio,probe.Extension);
        }
        if(audioSource&&!OutputFormats.IsAudio(format))
            throw new FormatException("Este item é somente áudio. Escolha MP3, M4A ou Opus como formato do download.");
        var motor=kind switch {MediaKind.Hls=>executable,MediaKind.YouTube or MediaKind.Page=>ytDlp,_=>ffmpeg};
        if (kind==MediaKind.Page&&(string.IsNullOrWhiteSpace(motor)||!File.Exists(motor)))
            throw new FileNotFoundException("yt-dlp não encontrado. Ele é necessário para baixar vídeos de páginas de sites.");
        if (string.IsNullOrWhiteSpace(motor)||!File.Exists(motor)||!File.Exists(ffmpeg))
            throw new FileNotFoundException("Motor de download ou FFmpeg não encontrado.");
        Directory.CreateDirectory(directory);
        var stem = CourseManifest.FileStem(lesson);
        var extension = OutputFormats.Extension(format);
        var target = Path.Combine(directory, stem + extension);
        if (ExistingVideos.IsUsable(target)) return "Já existe (ignorado)";
        if (File.Exists(target)) throw new IOException("O arquivo de destino está vazio. Remova-o manualmente antes de tentar novamente.");
        var work = DownloadWorkspace.Create(directory, lesson);
        // YouTube: o próprio download pula as lives (--match-filters), sem gastar uma consulta a mais em cada vídeo.
        if (live != null && kind is MediaKind.Hls or MediaKind.Dash or MediaKind.Page &&
            await LiveStreams.IsLiveAsync(kind, lesson.Url, ytDlp, token, headers).ConfigureAwait(false))
        {
            // DASH VOD usa FFmpeg; a live DASH (MPD dinâmico) é gravada pelo N_m3u8DL-RE, como a HLS.
            if (kind == MediaKind.Dash && (string.IsNullOrWhiteSpace(executable) || !File.Exists(executable)))
                throw new FileNotFoundException("Este vídeo é uma transmissão ao vivo em DASH (.mpd). Para gravá-la, instale o N_m3u8DL-RE e configure o caminho em Configurações.");
            return await RecordLiveAsync(kind, kind == MediaKind.Dash ? executable : motor, lesson, directory, work, stem, target, format, live, token, progress, headers).ConfigureAwait(false);
        }
        // Direct sources are encoded straight to the final format. HLS and YouTube keep the
        // proven MP4 download and are converted afterwards only when another format is chosen.
        var direct = kind is MediaKind.Direct or MediaKind.Dash;
        var youtubeAudio = kind == MediaKind.YouTube && OutputFormats.IsAudio(format);
        var pageAudio = kind == MediaKind.Page && OutputFormats.IsAudio(format);
        var output = Path.Combine(work, stem + (direct ? extension : youtubeAudio ? ".source.m4a" : ".mp4"));
        var final = Path.Combine(work, stem + extension);
        // Never accept a partially muxed file from an earlier interrupted attempt.
        foreach (var stale in new[] { output, final }) if (File.Exists(stale)) File.Delete(stale);
        if (kind == MediaKind.Page)
            foreach (var stale in Directory.EnumerateFiles(work, stem + ".source.*")) File.Delete(stale);
        // MP4 direto ou DASH já em H.264/AAC é copiado como está; recodificar só quando o codec exige.
        var encode = !direct ? [] : format == OutputFormat.Mp4
            ? OutputFormats.Mp4Arguments(await StreamInfo.ProbeAsync(ffmpeg, lesson.Url,
                ["-protocol_whitelist","http,https,tcp,tls,crypto","-rw_timeout","30000000",.. RequestHeaders.FfmpegArguments(headers)], token).ConfigureAwait(false))
            : OutputFormats.EncodeArguments(format, sourceExtension);
        string[] Arguments(int parallel)=>kind switch
        {
            MediaKind.Hls=>[lesson.Url,.. RequestHeaders.HlsArguments(headers),"--save-dir",work,"--tmp-dir",Path.Combine(work,"tmp"),
                "--save-name",stem,"--auto-select","--ffmpeg-binary-path",ffmpeg,
                "--mux-after-done","format=mp4","--no-ansi-color","--force-ansi-console",
                // Sem --concurrent-download: no 0.5.1 ele às vezes perde a faixa de áudio ou de vídeo e sai com código 0.
                "--thread-count",parallel.ToString(CultureInfo.InvariantCulture)],
            MediaKind.YouTube=>["--ignore-config","--no-plugin-dirs","--no-playlist","--no-cache-dir",
                "--no-overwrites","--ffmpeg-location",ffmpeg,"--newline",.. DownloadConnections.YtDlpArguments,.. RequestHeaders.YtDlpArguments(headers),
                "--sleep-requests","0.75",.. live!=null?new[]{"--match-filters","!is_live"}:[],
                .. youtubeAudio ? new[]{"-f","ba[ext=m4a]/ba[acodec^=mp4a]"} :
                    ["-f","bv[ext=mp4][vcodec^=avc1]+ba[ext=m4a]/b[ext=mp4][vcodec^=avc1]","--merge-output-format","mp4"],
                "-o",output.Replace("%","%%"),"--",MediaSources.YouTubeUrl(lesson.Url,false)],
            MediaKind.Page=>PageArguments(lesson.Url,work,stem,ffmpeg,pageAudio,headers),
            _=>["-nostdin","-hide_banner",.. FfmpegProgress.Arguments,"-protocol_whitelist","http,https,tcp,tls,crypto",
                "-rw_timeout","30000000",.. RequestHeaders.FfmpegArguments(headers),"-i",lesson.Url,
                .. encode,"-n",output]
        };
        if(!string.IsNullOrWhiteSpace(maxSpeed)&&kind!=MediaKind.Hls)
            throw new FormatException("O limite de velocidade desta fila é suportado apenas para HLS.");
        async Task<(int ExitCode, DownloadFailures Failures, bool Received)> RunAsync(int parallel)
        {
            var info = new ProcessStartInfo(motor)
            {
                UseShellExecute = false, CreateNoWindow = true,
                WorkingDirectory = work,
                RedirectStandardOutput = true, RedirectStandardError = true
            };
            foreach(var argument in Arguments(parallel))info.ArgumentList.Add(argument);
            if (kind == MediaKind.Hls) EngineTerminal(info);
            if (!string.IsNullOrWhiteSpace(maxSpeed)) { info.ArgumentList.Add("--max-speed"); info.ArgumentList.Add(maxSpeed); }
            using var process = Process.Start(info) ?? throw new InvalidOperationException("Não foi possível iniciar o motor.");
            // Guarda o motivo reconhecido (403, 404, YouTube privado...) para explicar uma falha.
            var failures = new DownloadFailures();
            var elapsed = Stopwatch.StartNew();
            var encoding = new FfmpegProgress(() => elapsed.Elapsed);
            var received = false;
            void Report(DownloadTelemetry sample) { if (sample.Percent > 0) received = true; progress?.Report(sample); }
            void Text(string line)
            {
                // HLS: as barras já foram separadas pelo EngineOutput; o resto é log do motor.
                if (kind != MediaKind.Hls && DownloadTelemetry.Parse(line) is { } sample) Report(sample);
                else failures.Observe(line);
            }
            var stdout = new EngineOutput(Report, direct ? line => { if (encoding.Parse(line) is { } sample) Report(sample); } : Text).ReadAsync(process.StandardOutput);
            var stderr = new EngineOutput(Report, direct ? line => { if (!encoding.Observe(line)) failures.Observe(line); } : Text).ReadAsync(process.StandardError);
            using var registration = token.Register(() => { try { if (!process.HasExited) process.Kill(entireProcessTree: true); } catch (InvalidOperationException) { } catch (System.ComponentModel.Win32Exception) { } });
            await process.WaitForExitAsync().ConfigureAwait(false);
            await Task.WhenAll(stdout, stderr).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            return (process.ExitCode, failures, received);
        }
        int exitCode; DownloadFailures failures; bool received;
        while (true)
        {
            var waited = false;
            using var turn = kind != MediaKind.YouTube ? null : await pace.EnterAsync(until =>
            {
                waited = true;
                progress?.Report(DownloadTelemetry.Paused(YouTubePace.PauseStatus(until)));
            }, token).ConfigureAwait(false);
            if (waited) progress?.Report(DownloadTelemetry.Starting);
            (exitCode, failures, received) = await RunAsync(connections).ConfigureAwait(false);
            if (turn == null) break;
            if (Produced(exitCode, output)) { turn.Accepted(); break; }
            if (live != null && exitCode == 0 && await LiveStreams.IsLiveAsync(kind, lesson.Url, ytDlp, token, headers).ConfigureAwait(false))
            {
                // A gravação pode durar horas: os outros vídeos não esperam por ela.
                turn.Accepted(); turn.Dispose();
                return await RecordLiveAsync(kind, motor, lesson, directory, work, stem, target, format, live, token, progress, headers).ConfigureAwait(false);
            }
            if (!failures.IsYouTubeLimit) break;
            // A recusa é da rede, não do vídeo: ele volta para a espera e a fila inteira aguarda junto.
            turn.Refused();
        }
        // Servidor que recusou tantas conexões no meio do download: continua de onde parou com o número antigo.
        if (kind == MediaKind.Hls && connections > DownloadConnections.Safe && received && !Produced(exitCode, output)
            && failures.Explain(headers != null)?.Status is not (404 or 410))
        {
            if (File.Exists(output)) File.Delete(output);
            (exitCode, failures, _) = await RunAsync(DownloadConnections.Safe).ConfigureAwait(false);
        }
        // Áudio de página: o yt-dlp escolhe o contêiner (m4a, webm, mp3...); a conversão parte dele.
        if (pageAudio && exitCode == 0)
            output = PageAudioSource(work, stem) ?? output;
        if (!Produced(exitCode, output))
            throw failures.Explain(headers != null) ?? new IOException(
                $"O motor não gerou o vídeo (código {exitCode}). Confira a validade e a permissão do link. {failures.Tail}".Trim());
        if (output != final)
        {
            await ConvertAsync(ffmpeg, output, final, format, token).ConfigureAwait(false);
            File.Delete(output);
        }
        File.Move(final, target, overwrite: false);
        DownloadWorkspace.Complete(directory, lesson);
        return DownloadStatus.Completed;
    }

    private static bool Produced(int exitCode, string output) => exitCode == 0 && ExistingVideos.IsUsable(output);

    /// <summary>
    /// yt-dlp numa página de outro site. Vídeo: melhor qualidade, preferindo MP4/M4A, sempre entregue como
    /// &lt;stem&gt;.mp4 (merge ou remux sem recodificar). Áudio: melhor faixa de áudio em &lt;stem&gt;.source.&lt;ext&gt;.
    /// </summary>
    internal static string[] PageArguments(string url, string work, string stem, string ffmpeg, bool audio,
        IReadOnlyDictionary<string, string>? headers) =>
    [
        "--ignore-config", "--no-plugin-dirs", "--no-playlist", "--no-cache-dir", "--no-overwrites",
        "--ffmpeg-location", ffmpeg, "--newline", .. DownloadConnections.YtDlpArguments, .. RequestHeaders.YtDlpArguments(headers),
        .. audio
            ? new[] { "-f", "ba[ext=m4a]/ba/b", "-o", Path.Combine(work, stem).Replace("%", "%%") + ".source.%(ext)s" }
            : ["-f", "bv*+ba/b", "-S", "ext:mp4:m4a", "--merge-output-format", "mp4", "--remux-video", "mp4",
                "-o", Path.Combine(work, stem).Replace("%", "%%") + ".%(ext)s"],
        "--", MediaSources.PageUrl(url)
    ];

    internal static string? PageAudioSource(string work, string stem) =>
        Directory.EnumerateFiles(work, stem + ".source.*")
            .Where(f => Path.GetExtension(f) is not (".part" or ".ytdl" or ".temp") && new FileInfo(f).Length > 0)
            .OrderByDescending(f => new FileInfo(f).Length).FirstOrDefault();

    // Sem terminal (Studio aberto pelo menu do Linux), o N_m3u8DL-RE 0.5.1 lê altura -1 e encerra com
    // código 134 ao desenhar a barra. O terminfo do xterm informa 24 linhas e evita a falha.
    private static void EngineTerminal(ProcessStartInfo info)
    {
        if (!OperatingSystem.IsWindows()) info.Environment["TERM"] = "xterm";
    }

    // Grava uma transmissão ao vivo até o fim da live, uma falha de rede ou o pedido de "parar e salvar".
    // O que foi gravado é sempre finalizado; cancelar a fila (token) não salva.
    private async Task<string> RecordLiveAsync(MediaKind kind, string motor, Lesson lesson, string directory, string work,
        string stem, string target, OutputFormat format, LiveRecordingControl live, CancellationToken token,
        IProgress<DownloadTelemetry>? progress, IReadOnlyDictionary<string, string>? headers)
    {
        foreach (var stale in Directory.EnumerateFiles(work, stem + ".live*")) File.Delete(stale);
        // Segmentos de uma tentativa anterior não servem para a gravação nova e só ocupam espaço.
        var tmp = Path.Combine(work, "tmp");
        if (Directory.Exists(tmp)) Directory.Delete(tmp, recursive: true);
        var final = Path.Combine(work, stem + OutputFormats.Extension(format));
        if (File.Exists(final)) File.Delete(final);
        var info = new ProcessStartInfo(motor)
        {
            UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = work,
            RedirectStandardOutput = true, RedirectStandardError = true
        };
        var arguments = kind switch
        {
            MediaKind.Hls or MediaKind.Dash => LiveStreams.HlsRecordArguments(lesson.Url, work, stem, ffmpeg, headers),
            MediaKind.Page => LiveStreams.YtDlpRecordArguments(MediaSources.PageUrl(lesson.Url), Path.Combine(work, stem + ".live.ts"), ffmpeg, headers),
            _ => LiveStreams.YouTubeRecordArguments(lesson.Url, Path.Combine(work, stem + ".live.ts"), ffmpeg, headers)
        };
        foreach (var argument in arguments) info.ArgumentList.Add(argument);
        if (kind is MediaKind.Hls or MediaKind.Dash) EngineTerminal(info);
        using var process = Process.Start(info) ?? throw new InvalidOperationException("Não foi possível iniciar o motor.");
        live.Started();
        string? interrupted = null;
        try
        {
            // Guarda as últimas linhas do motor para explicar uma falha (403, 404, formato).
            var failures = new DownloadFailures();
            Task Drain(StreamReader reader) => new EngineOutput(_ => { }, failures.Observe).ReadAsync(reader);
            var stdout = Drain(process.StandardOutput);
            var stderr = Drain(process.StandardError);
            void Kill() { try { if (!process.HasExited) process.Kill(entireProcessTree: true); } catch (InvalidOperationException) { } catch (System.ComponentModel.Win32Exception) { } }
            using var cancel = token.Register(Kill);
            var started = Stopwatch.StartNew();
            long last = 0;
            // "Parar e salvar" não encerra na hora: grava até o trecho em andamento chegar ao arquivo
            // e pede Ctrl+C ao motor (que fecha o arquivo); só encerra à força se ele não sair.
            TimeSpan? stopAt = null;
            long sizeAtStop = 0;
            var stopSignal = Task.Delay(Timeout.Infinite, live.StopToken).ContinueWith(_ => { }, TaskScheduler.Default);
            var exited = process.WaitForExitAsync();
            while (!exited.IsCompleted)
            {
                await Task.WhenAny(exited, Task.Delay(TimeSpan.FromSeconds(stopAt == null ? 2 : 1)),
                    stopAt == null ? stopSignal : exited).ConfigureAwait(false);
                var size = LiveStreams.RecordedLength(work, stem);
                var now = started.Elapsed;
                // Média desde o início: segmentos chegam em rajadas, então a taxa por intervalo oscila até zero.
                double? speed = size > 0 && now.TotalSeconds >= 1 ? size / now.TotalSeconds : null;
                if (size > last) last = size;
                progress?.Report(DownloadTelemetry.Recording(last, speed, now));
                if (!live.StopRequested || exited.IsCompleted) continue;
                if (stopAt == null) { stopAt = now; sizeAtStop = size; continue; }
                if (!LiveStreams.StopGraceOver(kind, now - stopAt.Value, size > sizeAtStop)) continue;
                if (!await ProcessInterrupt.RequestAsync(process, LiveStreams.InterruptTimeout).ConfigureAwait(false)) Kill();
                break;
            }
            await exited.ConfigureAwait(false);
            await Task.WhenAll(stdout, stderr).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            var recorded = LiveStreams.RecordedFiles(work, stem);
            if (recorded.Count == 0)
            {
                if (!live.StopRequested && failures.Explain(headers != null) is { } reason)
                    throw new DownloadFailedException(reason.Message + " A gravação ao vivo não começou.", reason.Status, reason.Permanent);
                throw new IOException($"A gravação ao vivo terminou sem dados ({(live.StopRequested ? "parada manual" : "código " + process.ExitCode)}). {failures.Tail}".Trim());
            }
            var source = recorded[0].FullName;
            if (recorded.Count > 1)
            {
                source = Path.Combine(work, stem + ".joined.mkv");
                if (File.Exists(source)) File.Delete(source);
                await RunFfmpegAsync(LiveStreams.JoinTracksArguments(recorded.Select(f => f.FullName).ToList(), source), source,
                    "FFmpeg não juntou as faixas da gravação ao vivo", token).ConfigureAwait(false);
            }
            await FinalizeLiveAsync(source, final, format, token).ConfigureAwait(false);
            if (Directory.Exists(tmp)) try { Directory.Delete(tmp, recursive: true); } catch (IOException) { }
            // O N_m3u8DL-RE sai com código 0 quando a playlist passa a dar 403/404: o trecho é salvo,
            // mas a situação precisa dizer que a live não foi gravada até o fim.
            if (!live.StopRequested && failures.LiveInterruption() is { } cause) interrupted = cause;
        }
        finally { live.Finished(); }
        File.Move(final, target, overwrite: false);
        DownloadWorkspace.Complete(directory, lesson);
        return interrupted == null ? DownloadStatus.Completed : DownloadStatus.LiveInterrupted(interrupted);
    }

    private Task FinalizeLiveAsync(string input, string output, OutputFormat format, CancellationToken token) =>
        RunFfmpegAsync(new[] { "-nostdin", "-hide_banner", "-loglevel", "error", "-fflags", "+genpts+discardcorrupt", "-i", input }
            .Concat(LiveStreams.FinalizeArguments(format)).Append("-n").Append(output).ToArray(), output,
            $"FFmpeg não finalizou a gravação ao vivo. A gravação bruta foi mantida em {input}", token);

    private async Task RunFfmpegAsync(string[] arguments, string output, string failure, CancellationToken token)
    {
        var info = new ProcessStartInfo(ffmpeg) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var argument in arguments) info.ArgumentList.Add(argument);
        using var process = Process.Start(info) ?? throw new IOException("Não foi possível iniciar FFmpeg.");
        var stderr = process.StandardError.ReadToEndAsync(); var stdout = process.StandardOutput.ReadToEndAsync();
        using var registration = token.Register(() => { try { if (!process.HasExited) process.Kill(true); } catch (InvalidOperationException) { } catch (System.ComponentModel.Win32Exception) { } });
        await process.WaitForExitAsync().ConfigureAwait(false);
        var error = await stderr.ConfigureAwait(false); await stdout.ConfigureAwait(false);
        token.ThrowIfCancellationRequested();
        if (process.ExitCode != 0 || !File.Exists(output) || new FileInfo(output).Length == 0)
        {
            try { if (File.Exists(output)) File.Delete(output); } catch (IOException) { }
            throw new IOException($"{failure} (código {process.ExitCode}). {error[..Math.Min(error.Length, 300)]}");
        }
    }

    /// <summary>Converte um arquivo local já baixado para o formato final, sem sobrescrever nada.</summary>
    public static async Task ConvertAsync(string ffmpeg, string input, string output, OutputFormat format, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        // Never touch an existing file: refuse before FFmpeg runs, so cleanup below only removes our own output.
        if (File.Exists(output) || Directory.Exists(output)) throw new IOException("O arquivo convertido já existe. Nada foi sobrescrito.");
        var info = new ProcessStartInfo(ffmpeg) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var argument in new[] { "-nostdin", "-hide_banner", "-loglevel", "error", "-i", input }
            .Concat(OutputFormats.EncodeArguments(format, Path.GetExtension(input))).Append("-n").Append(output))
            info.ArgumentList.Add(argument);
        using var process = Process.Start(info) ?? throw new IOException("Não foi possível iniciar FFmpeg.");
        var stderr = process.StandardError.ReadToEndAsync(); var stdout = process.StandardOutput.ReadToEndAsync();
        using var registration = token.Register(() => { try { if (!process.HasExited) process.Kill(true); } catch (InvalidOperationException) { } catch (System.ComponentModel.Win32Exception) { } });
        await process.WaitForExitAsync().ConfigureAwait(false);
        var error = await stderr.ConfigureAwait(false); await stdout.ConfigureAwait(false);
        token.ThrowIfCancellationRequested();
        if (process.ExitCode != 0 || !File.Exists(output) || new FileInfo(output).Length == 0)
        {
            try { if (File.Exists(output)) File.Delete(output); } catch (IOException) { }
            throw new IOException($"FFmpeg não converteu para {OutputFormats.Id(format).ToUpperInvariant()} (código {process.ExitCode}). {error[..Math.Min(error.Length, 300)]}");
        }
    }
}