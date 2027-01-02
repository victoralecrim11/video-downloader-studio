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
            throw new FormatException("Informe vídeos com ordens únicas.");
        var folder = Path.Combine(manifest.CourseDirectory(root, direct), ".compilados");
        var ordered = inputs.OrderBy(i => i.Lesson.Ordem).ToList();
        if (mode == CompilationMode.WholeCourse)
            return [new(Path.Combine(folder, CourseManifest.SafeName(manifest.Curso) + " - Curso completo.mp4"), ordered)];
        if (NeedsModules(manifest, mode)) throw new FormatException(ModulesMissing);
        var groups = ordered.GroupBy(i => manifest.CompilationModule(i.Lesson) ?? "Sem módulo");
        var jobs = groups.Select((g, n) => new CompilationJob(Path.Combine(folder,
            $"{n + 1:D3} - {CourseManifest.SafeName(Unnumbered(g.Key))}.mp4"), g.ToList())).ToList();
        return jobs;
    }

    /// <summary>"01 - Fundamentos" vira "Fundamentos": o MP4 já tem o próprio número.</summary>
    private static string Unnumbered(string module) => System.Text.RegularExpressions.Regex.Replace(module, @"^\d{1,2}\s*[-.)_]\s*(?=\S)", "");

    public const string FetchModulesLabel = "Buscar no site do curso";
    public const string FetchModulesTip = "Lê a lista do curso no navegador e preenche o módulo de cada vídeo, sem baixar nem capturar nada de novo.";
    public const string ModulesPrompt = "A lista não diz a que módulo cada vídeo pertence. Clique em Buscar no site do curso para o Studio preencher sozinho. Ou selecione os vídeos de um módulo (clique no primeiro e Shift+clique no último), clique em Atribuir à seleção e repita para os outros. Serve só para gerar os MP4 por módulo: nenhum arquivo muda de pasta.";
    public const string ModulesMissing = "Nenhum vídeo da lista tem módulo. Informe os módulos para gerar um MP4 por módulo, ou escolha MP4 único do curso.";

    /// <summary>Sem nenhum módulo na lista, "por módulo" juntaria o curso inteiro num MP4: é preciso perguntar antes.</summary>
    public static bool NeedsModules(CourseManifest manifest, CompilationMode mode) =>
        mode == CompilationMode.PerModule && manifest.Aulas.All(a => manifest.CompilationModule(a) == null);

    /// <summary>O que a união vai gerar, para a confirmação: "1 MP4 do curso inteiro" ou "3 MP4, um por módulo: A (28 aulas), ...".</summary>
    public static string Describe(CourseManifest manifest, CompilationMode mode)
    {
        if (mode != CompilationMode.PerModule) return "1 MP4 do curso inteiro";
        var groups = manifest.Aulas.OrderBy(a => a.Ordem).GroupBy(a => manifest.CompilationModule(a) ?? "Sem módulo")
            .Select(g => $"{Unnumbered(g.Key)} ({g.Count()} {(g.Count() == 1 ? "vídeo" : "vídeos")})").ToList();
        return $"{groups.Count} MP4, um por módulo: " + string.Join(", ", groups.Take(12)) + (groups.Count > 12 ? $" e mais {groups.Count - 12}" : "");
    }

    public static async Task CompileAsync(string ffmpeg, CompilationJob job, int height,
        CancellationToken token, IProgress<CompilationProgress>? progress = null)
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
            var plan = await CopyPlanAsync(ffmpeg, job, height, token, progress);
            if (plan == null || !await TryCopyAsync(ffmpeg, job, work, partial, plan, token, progress))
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

    /// <summary>
    /// Confere um MP4 unido antes de as aulas serem apagadas: a duração bate com a soma das aulas e o fim do vídeo abre.
    /// </summary>
    public static async Task<bool> VerifyAsync(string ffmpeg, CompilationJob job, CancellationToken token)
    {
        try
        {
            if (!ExistingVideos.IsUsable(job.Output)) return false;
            double video = 0, longest = 0;
            foreach (var input in job.Inputs)
            {
                var tracks = Mp4Tracks.Read(input.Path);
                var seconds = await SecondsAsync(ffmpeg, input.Path, token);
                // A união normalizada segue a duração do vídeo; a copiada, a da faixa mais longa.
                video += tracks?.VideoSeconds ?? seconds;
                longest += seconds;
            }
            var actual = await SecondsAsync(ffmpeg, job.Output, token);
            var tolerance = 1 + 0.1 * job.Inputs.Count;
            if (actual < video - tolerance || actual > longest + tolerance) return false;
            return await Run(ffmpeg, ["-v","error","-nostdin","-xerror","-sseof","-3","-i",job.Output,"-map","0:v:0","-map","0:a:0",
                "-abort_on","empty_output","-f","null","-"], token, false) == 0;
        }
        catch (IOException) when (!token.IsCancellationRequested) { return false; }
    }

    /// <summary>
    /// União que copia o vídeo das aulas com o mesmo quadro e converte só as outras para esse quadro.
    /// <paramref name="Convert"/> e <paramref name="Seconds"/> seguem a ordem das aulas; com <paramref name="SameAudio"/>
    /// falso, o áudio de todas é refeito para ter o mesmo formato e a duração do vídeo.
    /// </summary>
    internal sealed record CopyPlan(int Width, int Height, IReadOnlyList<bool> Convert, bool SameAudio, uint VideoScale, IReadOnlyList<double> Seconds);

    // Diferença aceita entre o fim do áudio e o do vídeo de uma aula para emendar sem refazer o áudio.
    private const double AudioTolerance = 0.25;

    /// <summary>
    /// Aulas do mesmo curso costumam ter quase todas o mesmo quadro. Essas são copiadas, sem perda de qualidade; o concat do
    /// FFmpeg grava os parâmetros H.264 de cada uma junto dos quadros, então eles podem variar. Null quando não compensa:
    /// nenhuma aula serve de base, ou mais da metade da duração teria de ser convertida.
    /// </summary>
    internal static async Task<CopyPlan?> CopyPlanAsync(string ffmpeg, CompilationJob job, int height, CancellationToken token,
        IProgress<CompilationProgress>? progress = null)
    {
        var lessons = new List<(StreamInfo Info, bool Copyable, double Seconds, Mp4Tracks? Tracks)>();
        var analysed = 0;
        var probes = await ForEachLessonAsync(job, async path =>
        {
            var found = await StreamInfo.ProbeFileAsync(ffmpeg, path, token);
            progress?.Report(new($"Analisando vídeos: {Interlocked.Increment(ref analysed)}/{job.Inputs.Count}..."));
            return (Path: path, Found: found);
        }, token);
        foreach (var (path, found) in probes)
        {
            if (found is not { Info: { Height: > 0 } info } probe || probe.Seconds <= 0) return null;
            var copyable = probe.Parameters != null && info is { PlainH264: true, Rotated: false } && info.Height <= height && info.Width <= height * 16 / 9;
            lessons.Add((info, copyable, probe.Seconds, Mp4Tracks.Read(path)));
        }
        // O maior quadro serve de base, para nenhuma aula perder resolução além da escolhida.
        var needed = Math.Min(height, lessons.Max(l => l.Info.Height));
        var target = lessons.Where(l => l.Copyable && l.Info.Height >= needed).GroupBy(l => l.Info.Frame)
            .OrderByDescending(g => g.First().Info.Width * g.First().Info.Height).ThenByDescending(g => g.Sum(l => l.Seconds)).FirstOrDefault();
        if (target == null) return null;
        // A conversão gera pixels quadrados; base anamórfica só serve quando nada precisa ser convertido.
        var convert = lessons.Select(l => !l.Copyable || l.Info.Frame != target.Key).ToList();
        if (convert.Contains(true) && !target.Key.EndsWith("|1:1|tv", StringComparison.Ordinal)) return null;
        if (lessons.Where((_, i) => convert[i]).Sum(l => l.Seconds) > lessons.Sum(l => l.Seconds) / 2) return null;

        // O concat do FFmpeg usa a escala de tempo do primeiro arquivo para todos; a das convertidas é escolhida aqui.
        var scale = lessons.Where((_, i) => !convert[i]).First().Tracks?.VideoScale ?? 0;
        var audio = lessons[0].Info.AudioFormat;
        var audioScale = lessons[0].Tracks?.AudioScale;
        var sameAudio = scale > 0 && audio != null && lessons.Select((l, i) => l.Info.Aac && l.Info.AudioFormat == audio
            && l.Tracks is { } t && t.AudioScale == audioScale && (convert[i] || t.VideoScale == scale)
            && Math.Abs(t.VideoSeconds - t.AudioSeconds) <= AudioTolerance).All(same => same);
        var first = target.First().Info;
        return new(first.Width, first.Height, convert, sameAudio, sameAudio ? scale : 90000, lessons.Select(l => l.Seconds).ToList());
    }

    /// <summary>Consultas rápidas ao FFmpeg, uma por aula, várias ao mesmo tempo; o resultado segue a ordem das aulas.</summary>
    private static async Task<T[]> ForEachLessonAsync<T>(CompilationJob job, Func<string, Task<T>> read, CancellationToken token)
    {
        var results = new T[job.Inputs.Count];
        await Parallel.ForEachAsync(Enumerable.Range(0, results.Length), new ParallelOptions { MaxDegreeOfParallelism = Math.Clamp(Environment.ProcessorCount, 2, 8), CancellationToken = token },
            async (i, _) => results[i] = await read(Path.GetFullPath(job.Inputs[i].Path)).ConfigureAwait(false));
        return results;
    }

    private static async Task<double> SecondsAsync(string ffmpeg, string file, CancellationToken token) =>
        Mp4Tracks.Read(file) is { } tracks ? Math.Max(tracks.VideoSeconds, tracks.AudioSeconds) : (await UploadPreflight.ProbeAsync(ffmpeg, file, token)).TotalSeconds;

    private static async Task<bool> TryCopyAsync(string ffmpeg, CompilationJob job, string work, string partial, CopyPlan plan,
        CancellationToken token, IProgress<CompilationProgress>? progress)
    {
        try
        {
            var files = job.Inputs.Select(i => Path.GetFullPath(i.Path)).ToArray();
            var converting = plan.Convert.Count(c => c);
            var tracker = new CompilationTracker(progress, plan.Seconds.Select((s, i) => plan.Convert[i] ? s : plan.SameAudio ? 0 : s * CompilationTracker.AudioCost));
            var converter = converting > 0 ? await VideoConverter.CreateAsync(ffmpeg, token) : null;
            var converted = 0;
            await EachAsync(Enumerable.Range(0, files.Length).Where(i => plan.Convert[i] || !plan.SameAudio), converter?.Parallel ?? 1, async (i, stop) =>
            {
                var title = job.Inputs[i].Lesson.Titulo;
                tracker.Start(i, plan.Convert[i] ? $"Convertendo vídeo {Interlocked.Increment(ref converted)}/{converting} de formato diferente — {title}"
                    : $"Ajustando o áudio do vídeo {i + 1}/{files.Length} — {title}", plan.Seconds[i]);
                var video = Path.Combine(work, $"{i:D6}-video.mp4");
                string[] sound = plan.SameAudio ? ["-map", "0:a:0", "-c:a", "copy"] : ["-an"];
                string[] scale = ["-video_track_timescale", plan.VideoScale.ToString(System.Globalization.CultureInfo.InvariantCulture)];
                if (plan.Convert[i]) await converter!.ConvertAsync(files[i], video, plan.Width, plan.Height, "", sound, scale, line => tracker.Observe(i, line), stop);
                else await Run(ffmpeg, ["-v","error","-nostdin","-n","-i",files[i],"-map","0:v:0",.. sound,"-c:v","copy",.. scale,video], stop, true);
                files[i] = plan.SameAudio ? video : await AddAudioAsync(ffmpeg, files[i], video, Path.Combine(work, $"{i:D6}.mp4"), frameGrid: false, stop,
                    // A conversão já informou o andamento da aula inteira; nas copiadas, refazer o áudio é a etapa que demora.
                    plan.Convert[i] ? null : line => tracker.Observe(i, line));
                tracker.Finish(i);
            }, token);
            double expected = 0;
            foreach (var file in files) expected += await SecondsAsync(ffmpeg, file, token);
            await JoinAsync(ffmpeg, files, work, partial, token, progress);
            var actual = (await UploadPreflight.ProbeAsync(ffmpeg, partial, token)).TotalSeconds;
            if (Math.Abs(actual - expected) <= 1 + 0.1 * files.Length) return true;
        }
        catch (IOException) when (!token.IsCancellationRequested) { }
        // Qualquer surpresa na cópia: recomeça do zero pelo caminho que recodifica tudo.
        foreach (var leftover in Directory.EnumerateFiles(work)) File.Delete(leftover);
        return false;
    }

    /// <summary>Etapas demoradas, na ordem das aulas; a primeira falha interrompe as outras.</summary>
    private static Task EachAsync(IEnumerable<int> lessons, int parallel, Func<int, CancellationToken, Task> run, CancellationToken token) =>
        Parallel.ForEachAsync(lessons, new ParallelOptions { MaxDegreeOfParallelism = parallel, CancellationToken = token }, async (i, stop) => await run(i, stop).ConfigureAwait(false));

    private static async Task EncodeAsync(string ffmpeg, CompilationJob job, int height, string work, string partial,
        CancellationToken token, IProgress<CompilationProgress>? progress)
    {
        var width = height * 16 / 9;
        var files = new string[job.Inputs.Count];
        var seconds = await ForEachLessonAsync(job, async path => (await UploadPreflight.ProbeAsync(ffmpeg, path, token)).TotalSeconds, token);
        var tracker = new CompilationTracker(progress, seconds);
        var converter = await VideoConverter.CreateAsync(ffmpeg, token);
        // Normalize each input to a consistent video/audio layout, including silent inputs.
        await EachAsync(Enumerable.Range(0, files.Length), converter.Parallel, async (i, stop) =>
        {
            tracker.Start(i, $"Preparando vídeo {i + 1}/{files.Length} — {job.Inputs[i].Lesson.Titulo}", seconds[i]);
            var source = Path.GetFullPath(job.Inputs[i].Path);
            // Encode video first, without an audio stream. Its actual normalized
            // duration is the authority, even if the original audio is shorter/longer.
            var video=Path.Combine(work,$"{i:D6}-video.mp4");
            await converter.ConvertAsync(source, video, width, height, ",fps=30", ["-an"], ["-video_track_timescale", "90000"], line => tracker.Observe(i, line), stop);
            files[i] = await AddAudioAsync(ffmpeg, source, video, Path.Combine(work,$"{i:D6}.mp4"), frameGrid: true, stop);
            tracker.Finish(i);
        }, token);
        await JoinAsync(ffmpeg, files, work, partial, token, progress);
    }

    /// <summary>Junta ao vídeo pronto o áudio da origem (ou silêncio), com a duração exata do vídeo, e apaga o temporário.</summary>
    private static async Task<string> AddAudioAsync(string ffmpeg, string source, string video, string dest, bool frameGrid, CancellationToken token,
        Action<string>? progress = null)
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
        await Run(ffmpeg,args,token,true,progress);
        File.Delete(video);
        return dest;
    }

    private static async Task JoinAsync(string ffmpeg, IReadOnlyList<string> files, string work, string partial, CancellationToken token,
        IProgress<CompilationProgress>? progress)
    {
        var tracker = new CompilationTracker(progress, [files.Sum(f => new FileInfo(f).Length)]);
        tracker.Start(0, files.Count == 1 ? "Gravando o compilado..." : $"Unindo {files.Count} vídeos...", 0);
        if (await Mp4Joiner.TryJoinAsync(files, partial, token, tracker.Bytes)) return;
        // Formato que o Studio não emenda sozinho (sem áudio, fragmentado...): o FFmpeg junta quadro a quadro.
        var list = Path.Combine(work,"concat.txt");
        await File.WriteAllLinesAsync(list, files.Select(f => $"file '{f.Replace("'", @"'\''")}'"), new UTF8Encoding(false), token);
        // safe 0: a lista é do Studio e aponta para caminhos absolutos dos originais.
        await Run(ffmpeg, ["-v","error","-nostdin","-n","-f","concat","-safe","0","-i",list,
            "-map","0:v:0","-map","0:a:0","-c","copy","-movflags","+faststart",partial], token, true, line => tracker.ObserveBytes(0, line));
    }

    internal static async Task<int> Run(string executable, IEnumerable<string> args, CancellationToken token, bool fail, Action<string>? progress = null)
    {
        token.ThrowIfCancellationRequested();
        var start = new ProcessStartInfo(executable) { UseShellExecute=false,CreateNoWindow=true,RedirectStandardError=true,RedirectStandardOutput=true };
        if (progress != null) foreach (var arg in new[] { "-nostats", "-progress", "pipe:1" }) start.ArgumentList.Add(arg);
        foreach (var arg in args) start.ArgumentList.Add(arg);
        using var process = Process.Start(start) ?? throw new IOException("Não foi possível iniciar FFmpeg.");
        var error = process.StandardError.ReadToEndAsync();
        var output = ReadLinesAsync(process.StandardOutput, progress);
        using var registration = token.Register(() => { try { if (!process.HasExited) process.Kill(true); } catch (InvalidOperationException) {} catch (System.ComponentModel.Win32Exception) {} });
        await process.WaitForExitAsync();
        var diagnostic = await error; await output;
        token.ThrowIfCancellationRequested();
        if (fail && process.ExitCode != 0) throw new IOException($"FFmpeg falhou (código {process.ExitCode}). {diagnostic[..Math.Min(diagnostic.Length,500)]}");
        return process.ExitCode;
    }

    private static async Task ReadLinesAsync(StreamReader reader, Action<string>? line)
    {
        while (await reader.ReadLineAsync() is { } text) line?.Invoke(text);
    }
}
