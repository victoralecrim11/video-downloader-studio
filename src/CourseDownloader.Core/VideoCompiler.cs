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
            var width = height * 16 / 9;
            // Normalize each input to a consistent video/audio layout, including silent inputs.
            for (int i = 0; i < job.Inputs.Count; i++)
            {
                token.ThrowIfCancellationRequested();
                progress?.Report($"Preparando aula {i + 1}/{job.Inputs.Count} — {job.Inputs[i].Lesson.Titulo}");
                var source = Path.GetFullPath(job.Inputs[i].Path);
                var dest = Path.Combine(work, $"{i:D6}.mp4");
                // Encode video first, without an audio stream. Its actual normalized
                // duration is the authority, even if the original audio is shorter/longer.
                var video=Path.Combine(work,$"{i:D6}-video.mp4");
                await Run(ffmpeg, ["-v","error","-nostdin","-n","-i",source,"-map","0:v:0","-an",
                    "-vf",$"scale={width}:{height}:force_original_aspect_ratio=decrease:force_divisible_by=2,pad={width}:{height}:(ow-iw)/2:(oh-ih)/2,setsar=1,fps=30",
                    "-c:v","libx264","-preset","veryfast","-crf","20","-pix_fmt","yuv420p",video],token,true);
                var duration=await UploadPreflight.ProbeAsync(ffmpeg,video,token);
                // The video is 30 fps; round the metadata duration to its frame grid.
                var seconds=(Math.Round(duration.TotalSeconds*30)/30).ToString("0.######",System.Globalization.CultureInfo.InvariantCulture);
                var audioProbe = await Run(ffmpeg, ["-v","error","-nostdin","-i",source,"-map","0:a:0","-t","0","-f","null","-"], token, false);
                var args = new List<string> { "-v","error","-nostdin","-n","-i",video };
                if (audioProbe == 0) args.AddRange(["-i",source]);
                else args.AddRange(["-f","lavfi","-i","anullsrc=r=48000:cl=stereo"]);
                // Explicitly bound padding/trim; do not rely on -shortest to stop an
                // infinite audio stream (different FFmpeg versions may overrun).
                args.AddRange(["-map","0:v:0","-map","1:a:0","-c:v","copy",
                    "-af",$"apad,atrim=duration={seconds}","-c:a","aac","-ar","48000","-ac","2","-b:a","160k",
                    "-movflags","+faststart",dest]);
                await Run(ffmpeg,args,token,true);
                File.Delete(video);
            }
            progress?.Report("Unindo aulas na ordem definida...");
            var list = Path.Combine(work,"concat.txt");
            await File.WriteAllLinesAsync(list, Enumerable.Range(0,job.Inputs.Count).Select(i => $"file '{i:D6}.mp4'"), new UTF8Encoding(false), token);
            var partial = Path.Combine(work,"resultado.mp4");
            await Run(ffmpeg, ["-v","error","-nostdin","-n","-f","concat","-safe","1","-i",list,
                "-map","0:v:0","-map","0:a:0","-c","copy","-movflags","+faststart",partial], token, true);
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
