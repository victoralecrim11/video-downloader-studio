using System.Collections.Concurrent;
using System.Globalization;

namespace CourseDownloader.Core;

/// <summary>
/// Converte aulas para H.264 num quadro escolhido. Usa o chip de vídeo Intel (Quick Sync) quando ele funciona de fato no
/// computador; se ele falhar em alguma aula, ela é refeita pelo processador e as seguintes não insistem no que falhou.
/// </summary>
internal sealed class VideoConverter
{
    private enum Method { Processor, Encoder, FullChip }

    /// <summary>Diferença de proporção em que a imagem é esticada, sem dar para notar, em vez de ganhar barras (1952x1080 em 1920x1080).</summary>
    private const double StretchTolerance = 0.02;

    private static readonly ConcurrentDictionary<string, bool> Chips = new();
    private static readonly string[] X264 = ["-c:v", "libx264", "-preset", "veryfast", "-crf", "20", "-pix_fmt", "yuv420p"];
    private static readonly string[] QuickSync = ["-c:v", "h264_qsv", "-preset", "veryfast", "-global_quality", "21", "-profile:v", "high"];

    private readonly string ffmpeg;
    private volatile Method best;

    private VideoConverter(string ffmpeg, Method best) => (this.ffmpeg, this.best) = (ffmpeg, best);

    /// <summary>O chip rende mais com duas aulas de uma vez; no processador, uma só já ocupa todos os núcleos.</summary>
    public int Parallel => best == Method.Processor ? 1 : 2;

    public static async Task<VideoConverter> CreateAsync(string ffmpeg, CancellationToken token)
    {
        if (!Chips.TryGetValue(ffmpeg, out var works)) Chips[ffmpeg] = works = await WorksAsync(ffmpeg, token).ConfigureAwait(false);
        return new(ffmpeg, works ? Method.FullChip : Method.Processor);
    }

    // O FFmpeg lista o codificador mesmo sem chip ou driver; só codificar alguns quadros mostra se ele serve.
    private static async Task<bool> WorksAsync(string ffmpeg, CancellationToken token)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(token);
        limit.CancelAfter(TimeSpan.FromSeconds(15));
        try
        {
            return await VideoCompiler.Run(ffmpeg, ["-v", "error", "-nostdin", "-f", "lavfi", "-i", "color=black:s=1280x720:r=30:d=0.2",
                "-vf", "format=nv12", .. QuickSync, "-f", "null", "-"], limit.Token, false).ConfigureAwait(false) == 0;
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested) { return false; }
    }

    /// <param name="sound">Mapeamento do áudio, ou <c>-an</c>.</param>
    /// <param name="rate">Filtro de taxa de quadros, ou vazio para manter a da aula.</param>
    public async Task ConvertAsync(string source, string output, int width, int height, string rate, string[] sound, string[] muxing,
        Action<string>? progress, CancellationToken token)
    {
        var method = best;
        if (method == Method.FullChip && !await FitsChipAsync(source, width, height, token).ConfigureAwait(false)) method = Method.Encoder;
        for (; ; method--)
        {
            string[] input = method == Method.FullChip ? ["-hwaccel", "qsv", "-hwaccel_output_format", "qsv", "-c:v", "h264_qsv"] : [];
            var filter = (method == Method.FullChip ? $"vpp_qsv=w={width}:h={height},setsar=1" : Fit(width, height)) + rate + (method == Method.Encoder ? ",format=nv12" : "");
            try
            {
                await VideoCompiler.Run(ffmpeg, ["-v", "error", "-nostdin", "-n", .. input, "-i", source, "-map", "0:v:0", .. sound, "-vf", filter,
                    .. method == Method.Processor ? X264 : QuickSync, .. muxing, output], token, true, progress).ConfigureAwait(false);
                if (method == Method.Processor || await CompleteAsync(source, output, token).ConfigureAwait(false)) return;
            }
            catch (IOException) when (method != Method.Processor && !token.IsCancellationRequested) { }
            File.Delete(output);
            if (best >= method) best = method - 1;
        }
    }

    // Um driver com defeito pode parar no meio e ainda assim terminar com código 0.
    private async Task<bool> CompleteAsync(string source, string output, CancellationToken token)
    {
        if (!ExistingVideos.IsUsable(output)) return false;
        if (Mp4Tracks.Read(source) is not { } original) return true;
        var seconds = Mp4Tracks.Read(output)?.VideoSeconds ?? (await UploadPreflight.ProbeAsync(ffmpeg, output, token).ConfigureAwait(false)).TotalSeconds;
        return Math.Abs(seconds - original.VideoSeconds) <= 0.5;
    }

    // Decodificar e redimensionar no chip só vale para H.264 comum e quase da mesma proporção, porque lá não há como pôr barras.
    private async Task<bool> FitsChipAsync(string source, int width, int height, CancellationToken token) =>
        await StreamInfo.ProbeAsync(ffmpeg, source, [], token).ConfigureAwait(false) is { PlainH264: true, Rotated: false, Height: > 0 } info
        && info.Frame.EndsWith("|tv", StringComparison.Ordinal) && Math.Abs(info.DisplayAspect * height / width - 1) <= StretchTolerance;

    private static string Fit(int width, int height) => string.Create(CultureInfo.InvariantCulture,
        $"scale={width}:{height}:force_original_aspect_ratio=decrease:force_divisible_by=2,pad={width}:{height}:(ow-iw)/2:(oh-ih)/2,setsar=1");
}
