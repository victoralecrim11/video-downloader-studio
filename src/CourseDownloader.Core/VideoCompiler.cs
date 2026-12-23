using System.Diagnostics;
using System.Text;

namespace CourseDownloader.Core;

public enum CompilationMode { Separate, PerModule, WholeCourse }

public sealed record CompilationInput(Lesson Lesson, string Path);
public sealed record CompilationJob(string Output, IReadOnlyList<CompilationInput> Inputs);

public static class VideoCompiler
{
    public static List<CompilationJob> Plan(CourseManifest manifest, string root, bool direct,
        CompilationMode mode, IReadOnlyList<CompilationInput> inputs)
    {
        if (mode == CompilationMode.Separate) return [];
        if (inputs.Count == 0 || inputs.Select(i => i.Lesson.Ordem).Distinct().Count() != inputs.Count)
            throw new FormatException("Informe aulas com ordens únicas.");
        var folder = Path.Combine(manifest.CourseDirectory(root, direct), ".compilados");
        var ordered = inputs.OrderBy(i => i.Lesson.Ordem).ToList();
        if (mode == CompilationMode.WholeCourse)
            return [new(Path.Combine(folder, CourseManifest.SafeName(manifest.Curso) + " - Curso completo.mp4"), ordered)];
        var groups = ordered.GroupBy(i => string.IsNullOrWhiteSpace(i.Lesson.Modulo) ?
            (string.IsNullOrWhiteSpace(manifest.Modulo) ? "Sem módulo" : manifest.Modulo) : i.Lesson.Modulo);
        var jobs = groups.Select((g, n) => new CompilationJob(Path.Combine(folder,
            $"{n + 1:D3} - {CourseManifest.SafeName(g.Key!)}.mp4"), g.ToList())).ToList();
        return jobs;
    }

    public static async Task CompileAsync(string ffmpeg, CompilationJob job, int height,
        CancellationToken token, IProgress<string>? progress = null)
    {
        if (height is not (720 or 1080)) throw new ArgumentOutOfRangeException(nameof(height));
        if (job.Inputs.Count == 0 || job.Inputs.Any(x => !ExistingVideos.IsUsable(x.Path)))
            throw new IOException("Há vídeos ausentes ou vazios. A compilação não foi iniciada.");
        if (job.Inputs.Any(x => OutputFormats.IsAudioFile(x.Path)))
            throw new IOException("Arquivos somente de áudio não podem ser unidos em um vídeo. A compilação não foi iniciada.");
        var output = Path.GetFullPath(job.Output);
        if (File.Exists(output) || Directory.Exists(output)) throw new IOException("O compilado já existe. Mova ou renomeie o arquivo para gerar outro.");
        var folder = Path.GetDirectoryName(output)!;
        Directory.CreateDirectory(folder);
        var work = Path.Combine(folder, ".work-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(work);
        try
        {
            var partial = Path.Combine(work,"resultado.mp4");
            progress?.Report("Analisando as aulas...");
            var copy = await CopyPlanAsync(ffmpeg, job, height, token);
            if (copy == CopyPlan.None || !await TryCopyAsync(ffmpeg, job, work, partial, copy, token, progress))
                await EncodeAsync(ffmpeg, job, height, work, partial, token, progress);
            token.ThrowIfCancellationRequested();
            if (!ExistingVideos.IsUsable(partial)) throw new IOException("FFmpeg não gerou o compilado.");
            File.Move(partial,output,overwrite:false);
        }
        finally
        {
            try { Directory.Delete(work,true); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }

    internal enum CopyPlan
    {
        /// <summary>Codec, resolução ou parâmetros diferentes: recodificar.</summary>
        None,
        /// <summary>Vídeo idêntico entre as aulas; só o áudio é refeito para ter o mesmo formato e a duração do vídeo.</summary>
        Video,
        /// <summary>Vídeo e áudio iguais em todas as aulas: basta emendar os arquivos.</summary>
        All
    }

    // Diferença aceita entre o fim do áudio e o do vídeo de uma aula para emendar sem refazer o áudio.
    private const double AudioTolerance = 0.25;

    /// <summary>
    /// Aulas do mesmo curso costumam sair do mesmo codificador. Quando os parâmetros H.264 são idênticos e a resolução
    /// não passa da escolhida, o vídeo é copiado: muito mais rápido e sem perda de qualidade.
    /// </summary>
    internal static async Task<CopyPlan> CopyPlanAsync(string ffmpeg, CompilationJob job, int height, CancellationToken token)
    {
        string? parameters = null, audio = null;
        Mp4Tracks? first = null;
        var sameAudio = true;
        foreach (var path in job.Inputs.Select(i => Path.GetFullPath(i.Path)))
        {
            if (await StreamInfo.ProbeFileAsync(ffmpeg, path, token) is not { Parameters: { } own, Info: { PlainH264: true, Rotated: false } info }
                || info.Height == 0 || info.Height > height || info.Width > height * 16 / 9 || own != (parameters ??= own)) return CopyPlan.None;
            var tracks = Mp4Tracks.Read(path);
            first ??= tracks;
            // O concat do FFmpeg usa a escala de tempo do primeiro arquivo para todos.
            sameAudio &= info.Aac && info.AudioFormat is { } format && format == (audio ??= format)
                && tracks != null && tracks.VideoScale == first!.VideoScale && tracks.AudioScale == first.AudioScale
                && Math.Abs(tracks.VideoSeconds - tracks.AudioSeconds) <= AudioTolerance;
        }
        return sameAudio ? CopyPlan.All : CopyPlan.Video;
    }

    private static async Task<bool> TryCopyAsync(string ffmpeg, CompilationJob job, string work, string partial, CopyPlan plan,
        CancellationToken token, IProgress<string>? progress)
    {
        try
        {
            var files = job.Inputs.Select(i => Path.GetFullPath(i.Path)).ToList();
            if (plan == CopyPlan.Video)
                for (int i = 0; i < files.Count; i++)
                {
                    token.ThrowIfCancellationRequested();
                    progress?.Report($"Ajustando o áudio da aula {i + 1}/{files.Count} — {job.Inputs[i].Lesson.Titulo}");
                    var video = Path.Combine(work, $"{i:D6}-video.mp4");
                    await Run(ffmpeg, ["-v","error","-nostdin","-n","-i",files[i],"-map","0:v:0","-an","-c:v","copy","-video_track_timescale","90000",video], token, true);
                    files[i] = await AddAudioAsync(ffmpeg, files[i], video, Path.Combine(work, $"{i:D6}.mp4"), frameGrid: false, token);
                }
            progress?.Report($"Unindo {files.Count} aulas sem recodificar...");
            double expected = 0;
            foreach (var file in files) expected += (await UploadPreflight.ProbeAsync(ffmpeg, file, token)).TotalSeconds;
            await JoinAsync(ffmpeg, files, work, partial, token);
            var actual = (await UploadPreflight.ProbeAsync(ffmpeg, partial, token)).TotalSeconds;
            if (Math.Abs(actual - expected) <= 1 + 0.1 * files.Count) return true;
        }
        catch (IOException) when (!token.IsCancellationRequested) { }
        // Qualquer surpresa na cópia: recomeça do zero pelo caminho que recodifica tudo.
        foreach (var leftover in Directory.EnumerateFiles(work)) File.Delete(leftover);
        return false;
    }

    private static async Task EncodeAsync(string ffmpeg, CompilationJob job, int height, string work, string partial,
        CancellationToken token, IProgress<string>? progress)
    {
        var width = height * 16 / 9;
        var files = new List<string>();
        // Normalize each input to a consistent video/audio layout, including silent inputs.
        for (int i = 0; i < job.Inputs.Count; i++)
        {
            token.ThrowIfCancellationRequested();
            progress?.Report($"Preparando aula {i + 1}/{job.Inputs.Count} — {job.Inputs[i].Lesson.Titulo}");
            var source = Path.GetFullPath(job.Inputs[i].Path);
            // Encode video first, without an audio stream. Its actual normalized
            // duration is the authority, even if the original audio is shorter/longer.
            var video=Path.Combine(work,$"{i:D6}-video.mp4");
            await Run(ffmpeg, ["-v","error","-nostdin","-n","-i",source,"-map","0:v:0","-an",
                "-vf",$"scale={width}:{height}:force_original_aspect_ratio=decrease:force_divisible_by=2,pad={width}:{height}:(ow-iw)/2:(oh-ih)/2,setsar=1,fps=30",
                "-c:v","libx264","-preset","veryfast","-crf","20","-pix_fmt","yuv420p",video],token,true);
            files.Add(await AddAudioAsync(ffmpeg, source, video, Path.Combine(work,$"{i:D6}.mp4"), frameGrid: true, token));
        }
        progress?.Report("Unindo aulas na ordem definida...");
        await JoinAsync(ffmpeg, files, work, partial, token);
    }

    /// <summary>Junta ao vídeo pronto o áudio da origem (ou silêncio), com a duração exata do vídeo, e apaga o temporário.</summary>
    private static async Task<string> AddAudioAsync(string ffmpeg, string source, string video, string dest, bool frameGrid, CancellationToken token)
    {
        var duration=(await UploadPreflight.ProbeAsync(ffmpeg,video,token)).TotalSeconds;
        // The encoded video is 30 fps; round the metadata duration to its frame grid.
        var seconds=(frameGrid?Math.Round(duration*30)/30:duration).ToString("0.######",System.Globalization.CultureInfo.InvariantCulture);
        var audioProbe = await Run(ffmpeg, ["-v","error","-nostdin","-i",source,"-map","0:a:0","-t","0","-f","null","-"], token, false);
        var args = new List<string> { "-v","error","-nostdin","-n","-i",video };
        if (audioProbe == 0) args.AddRange(["-i",source]);
        else args.AddRange(["-f","lavfi","-i","anullsrc=r=48000:cl=stereo"]);
        // Explicitly bound padding/trim; do not rely on -shortest to stop an
        // infinite audio stream (different FFmpeg versions may overrun).
        args.AddRange(["-map","0:v:0","-map","1:a:0","-c:v","copy",
            "-af",$"apad,atrim=duration={seconds}","-c:a","aac","-ar","48000","-ac","2","-b:a","160k",dest]);
        await Run(ffmpeg,args,token,true);
        File.Delete(video);
        return dest;
    }

    private static async Task JoinAsync(string ffmpeg, IReadOnlyList<string> files, string work, string partial, CancellationToken token)
    {
        var list = Path.Combine(work,"concat.txt");
        await File.WriteAllLinesAsync(list, files.Select(f => $"file '{f.Replace("'", @"'\''")}'"), new UTF8Encoding(false), token);
        // safe 0: a lista é do Studio e aponta para caminhos absolutos dos originais.
        await Run(ffmpeg, ["-v","error","-nostdin","-n","-f","concat","-safe","0","-i",list,
            "-map","0:v:0","-map","0:a:0","-c","copy","-movflags","+faststart",partial], token, true);
    }

    private static async Task<int> Run(string executable, IEnumerable<string> args, CancellationToken token, bool fail)
    {
        token.ThrowIfCancellationRequested();
        var start = new ProcessStartInfo(executable) { UseShellExecute=false,CreateNoWindow=true,RedirectStandardError=true,RedirectStandardOutput=true };
        foreach (var arg in args) start.ArgumentList.Add(arg);
        using var process = Process.Start(start) ?? throw new IOException("Não foi possível iniciar FFmpeg.");
        var error = process.StandardError.ReadToEndAsync();
        var output = process.StandardOutput.ReadToEndAsync();
        using var registration = token.Register(() => { try { if (!process.HasExited) process.Kill(true); } catch (InvalidOperationException) {} catch (System.ComponentModel.Win32Exception) {} });
        await process.WaitForExitAsync();
        var diagnostic = await error; await output;
        token.ThrowIfCancellationRequested();
        if (fail && process.ExitCode != 0) throw new IOException($"FFmpeg falhou (código {process.ExitCode}). {diagnostic[..Math.Min(diagnostic.Length,500)]}");
        return process.ExitCode;
    }
}
