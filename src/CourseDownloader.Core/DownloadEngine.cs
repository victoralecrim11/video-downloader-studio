using System.Diagnostics;

namespace CourseDownloader.Core;

public sealed class DownloadEngine(string executable, string ffmpeg, string? ytDlp = null)
{
    public async Task<string> DownloadAsync(Lesson lesson, string directory, CancellationToken token,
        IProgress<DownloadTelemetry>? progress = null, string? maxSpeed = null, OutputFormat format = OutputFormat.Mp4)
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
            throw new FormatException("Esta aula é somente áudio. Escolha MP3, M4A ou Opus como formato do download.");
        var motor=kind switch {MediaKind.Hls=>executable,MediaKind.YouTube=>ytDlp,_=>ffmpeg};
        if (string.IsNullOrWhiteSpace(motor)||!File.Exists(motor)||!File.Exists(ffmpeg))
            throw new FileNotFoundException("Motor de download ou FFmpeg não encontrado.");
        Directory.CreateDirectory(directory);
        var stem = CourseManifest.FileStem(lesson);
        var extension = OutputFormats.Extension(format);
        var target = Path.Combine(directory, stem + extension);
        if (ExistingVideos.IsUsable(target)) return "Já existe (ignorado)";
        if (File.Exists(target)) throw new IOException("O arquivo de destino está vazio. Remova-o manualmente antes de tentar novamente.");
        var work = DownloadWorkspace.Create(directory, lesson);
        // Direct sources are encoded straight to the final format. HLS and YouTube keep the
        // proven MP4 download and are converted afterwards only when another format is chosen.
        var direct = kind is MediaKind.Direct or MediaKind.Dash;
        var youtubeAudio = kind == MediaKind.YouTube && OutputFormats.IsAudio(format);
        var output = Path.Combine(work, stem + (direct ? extension : youtubeAudio ? ".source.m4a" : ".mp4"));
        var final = Path.Combine(work, stem + extension);
        // Never accept a partially muxed file from an earlier interrupted attempt.
        foreach (var stale in new[] { output, final }) if (File.Exists(stale)) File.Delete(stale);
        var info = new ProcessStartInfo(motor)
        {
            UseShellExecute = false, CreateNoWindow = true,
            WorkingDirectory = work,
            RedirectStandardOutput = true, RedirectStandardError = true
        };
        string[] arguments=kind switch
        {
            MediaKind.Hls=>[lesson.Url,.. RequestHeaders.HlsArguments(headers),"--save-dir",work,"--tmp-dir",Path.Combine(work,"tmp"),
                "--save-name",stem,"--auto-select","--ffmpeg-binary-path",ffmpeg,
                "--mux-after-done","format=mp4","--no-ansi-color","--force-ansi-console","--thread-count","4"],
            MediaKind.YouTube=>["--ignore-config","--no-plugin-dirs","--no-playlist","--no-cache-dir",
                "--no-overwrites","--ffmpeg-location",ffmpeg,"--newline",.. RequestHeaders.YtDlpArguments(headers),
                .. youtubeAudio ? new[]{"-f","ba[ext=m4a]/ba[acodec^=mp4a]"} :
                    ["-f","bv[ext=mp4][vcodec^=avc1]+ba[ext=m4a]/b[ext=mp4][vcodec^=avc1]","--merge-output-format","mp4"],
                "-o",output.Replace("%","%%"),"--",MediaSources.YouTubeUrl(lesson.Url,false)],
            _=>["-nostdin","-hide_banner","-loglevel","error","-protocol_whitelist","http,https,tcp,tls,crypto",
                "-rw_timeout","30000000",.. RequestHeaders.FfmpegArguments(headers),"-i",lesson.Url,
                .. OutputFormats.EncodeArguments(format,sourceExtension),"-n",output]
        };
        foreach(var argument in arguments)info.ArgumentList.Add(argument);
        if (!string.IsNullOrWhiteSpace(maxSpeed) && kind==MediaKind.Hls)
        { info.ArgumentList.Add("--max-speed"); info.ArgumentList.Add(maxSpeed); }
        else if(!string.IsNullOrWhiteSpace(maxSpeed)&&kind!=MediaKind.Hls)
            throw new FormatException("O limite de velocidade desta fila é suportado apenas para HLS.");
        using var process = Process.Start(info) ?? throw new InvalidOperationException("Não foi possível iniciar o motor.");
        async Task ReadAsync(StreamReader reader)
        {
            // Spectre may redraw progress with CR rather than LF; ReadLineAsync handles both.
            while (await reader.ReadLineAsync().ConfigureAwait(false) is { } line)
                if (DownloadTelemetry.Parse(line) is { } sample) progress?.Report(sample);
        }
        var stdout = ReadAsync(process.StandardOutput);
        var stderr = ReadAsync(process.StandardError);
        using var registration = token.Register(() => { try { if (!process.HasExited) process.Kill(entireProcessTree: true); } catch (InvalidOperationException) { } catch (System.ComponentModel.Win32Exception) { } });
        await process.WaitForExitAsync().ConfigureAwait(false);
        await Task.WhenAll(stdout, stderr).ConfigureAwait(false);
        token.ThrowIfCancellationRequested();
        if (process.ExitCode != 0 || !File.Exists(output) || new FileInfo(output).Length == 0)
            throw new IOException($"Motor retornou código {process.ExitCode} ou não produziu o arquivo. Confira a validade e a permissão do link.");
        if (output != final)
        {
            await ConvertAsync(ffmpeg, output, final, format, token).ConfigureAwait(false);
            File.Delete(output);
        }
        File.Move(final, target, overwrite: false);
        DownloadWorkspace.Complete(directory, lesson);
        return "Concluído";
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