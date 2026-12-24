using System.Buffers.Binary;
using System.Diagnostics;
using System.Globalization;
using System.Text.RegularExpressions;

namespace CourseDownloader.Core;

/// <summary>
/// O que o FFmpeg informa sobre a primeira faixa de vídeo e a primeira de áudio de uma origem. Serve para decidir
/// quando os fluxos podem ser copiados sem recodificar. Usa só o FFmpeg, porque o FFprobe pode não estar instalado.
/// </summary>
internal sealed record StreamInfo(string Video, string? Audio, bool Rotated)
{
    private static readonly Regex Stream = new(@"^\s*Stream #0:\d+.*?: (?<kind>Video|Audio): (?<text>.+)$", RegexOptions.Compiled | RegexOptions.CultureInvariant);
    private static readonly Regex Dimensions = new(@", (?<width>\d{2,5})x(?<height>\d{2,5})\b", RegexOptions.Compiled | RegexOptions.CultureInvariant);
    private static readonly Regex PixelAspect = new(@"\bSAR (\d+:\d+)", RegexOptions.Compiled | RegexOptions.CultureInvariant);
    private static readonly Regex AudioLayout = new(@"^(?<codec>\w+(?: \([^)/]+\))?).*?, (?<rate>\d+) Hz, (?<layout>[^,]+)", RegexOptions.Compiled | RegexOptions.CultureInvariant);

    /// <summary>H.264 de 8 bits 4:2:0, o vídeo que qualquer player de MP4 reproduz.</summary>
    public bool PlainH264 => Video.StartsWith("h264", StringComparison.Ordinal) && Regex.IsMatch(Video, @", yuvj?420p[(,]");
    public bool Aac => Audio?.StartsWith("aac", StringComparison.Ordinal) == true;
    public int Width => Dimension("width");
    public int Height => Dimension("height");

    /// <summary>Codec, taxa e canais do áudio, sem a taxa de bits, que varia de aula para aula.</summary>
    public string? AudioFormat => Audio != null && AudioLayout.Match(Audio) is { Success: true } m
        ? $"{m.Groups["codec"].Value}|{m.Groups["rate"].Value}|{m.Groups["layout"].Value.Trim()}" : null;

    /// <summary>Tamanho, proporção do pixel e faixa de cores: o que precisa ser igual em todo o vídeo de um MP4.</summary>
    public string Frame => $"{Width}x{Height}|{(PixelAspect.Match(Video) is { Success: true } m ? m.Groups[1].Value : "1:1")}|{(Video.Contains(", yuvj", StringComparison.Ordinal) ? "full" : "tv")}";

    /// <summary>Proporção da imagem exibida, já com o formato do pixel.</summary>
    public double DisplayAspect
    {
        get
        {
            var pixel = PixelAspect.Match(Video) is { Success: true } m ? m.Groups[1].Value.Split(':').Select(v => double.Parse(v, CultureInfo.InvariantCulture)).ToArray() : [1, 1];
            return (double)Width / Height * (pixel is [> 0, > 0] ? pixel[0] / pixel[1] : 1);
        }
    }

    private int Dimension(string name) => Dimensions.Match(Video) is { Success: true } m ? int.Parse(m.Groups[name].Value, CultureInfo.InvariantCulture) : 0;

    public static StreamInfo? Parse(string log)
    {
        string? video = null, audio = null;
        var rotated = false;
        foreach (var line in log.Split('\n'))
        {
            if (line.StartsWith("Output #0", StringComparison.Ordinal) || line.StartsWith("Stream mapping:", StringComparison.Ordinal)) break;
            if (line.Contains("displaymatrix", StringComparison.OrdinalIgnoreCase)) rotated = true;
            if (Stream.Match(line.TrimEnd('\r')) is not { Success: true } match) continue;
            if (match.Groups["kind"].Value == "Video") video ??= match.Groups["text"].Value;
            else audio ??= match.Groups["text"].Value;
        }
        return video == null ? null : new(video, audio, rotated);
    }

    /// <summary>Null quando a origem não abre ou não tem vídeo: quem chama segue pelo caminho que recodifica.</summary>
    public static async Task<StreamInfo?> ProbeAsync(string ffmpeg, string input, IEnumerable<string> inputArguments, CancellationToken token)
    {
        var (_, _, log) = await RunAsync(ffmpeg, ["-hide_banner", "-nostdin", .. inputArguments, "-i", input], token).ConfigureAwait(false);
        return Parse(log);
    }

    /// <summary>
    /// Faixas e duração de um arquivo local e os parâmetros H.264 (SPS e PPS) do primeiro quadro. Um vídeo só pode
    /// ser emendado sem recodificar quando começa por um quadro IDR com esses parâmetros.
    /// </summary>
    public static async Task<(StreamInfo Info, string? Parameters, double Seconds)?> ProbeFileAsync(string ffmpeg, string path, CancellationToken token)
    {
        var (exitCode, data, log) = await RunAsync(ffmpeg, ["-hide_banner", "-nostdin", "-i", path, "-map", "0:v:0", "-c:v", "copy",
            "-frames:v", "1", "-bsf:v", "h264_mp4toannexb", "-f", "h264", "pipe:1"], token).ConfigureAwait(false);
        return Parse(log) is { } info ? (info, exitCode == 0 ? ParameterSets(data) : null, UploadPreflight.ParseDuration(log)?.TotalSeconds ?? 0) : null;
    }

    /// <summary>SPS e PPS que antecedem um quadro IDR, em hexadecimal; null se o fluxo não começa por eles.</summary>
    internal static string? ParameterSets(ReadOnlySpan<byte> annexB)
    {
        List<string> sets = [];
        bool sps = false, pps = false;
        ReadOnlySpan<byte> start = [0, 0, 1];
        var next = annexB.IndexOf(start);
        while (next >= 0)
        {
            var unit = annexB[(next + 3)..];
            next = unit.IndexOf(start);
            var body = next >= 0 ? unit[..next] : unit;
            annexB = unit;
            if (body.IsEmpty) continue;
            switch (body[0] & 0x1F)
            {
                case 7: sps = true; sets.Add(Convert.ToHexString(body.TrimEnd((byte)0))); break;
                case 8: pps = true; sets.Add(Convert.ToHexString(body.TrimEnd((byte)0))); break;
                case 5: return sps && pps ? string.Join(' ', sets.Distinct()) : null;
                case 1: return null;
            }
        }
        return null;
    }

    private static async Task<(int ExitCode, byte[] Output, string Log)> RunAsync(string ffmpeg, string[] arguments, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var start = new ProcessStartInfo(ffmpeg) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true, RedirectStandardOutput = true };
        foreach (var argument in arguments) start.ArgumentList.Add(argument);
        using var process = Process.Start(start) ?? throw new IOException("Não foi possível iniciar FFmpeg.");
        using var registration = token.Register(() => { try { if (!process.HasExited) process.Kill(true); } catch (InvalidOperationException) { } catch (System.ComponentModel.Win32Exception) { } });
        using var output = new MemoryStream();
        var log = process.StandardError.ReadToEndAsync();
        await process.StandardOutput.BaseStream.CopyToAsync(output).ConfigureAwait(false);
        await process.WaitForExitAsync().ConfigureAwait(false);
        var text = await log.ConfigureAwait(false);
        token.ThrowIfCancellationRequested();
        return (process.ExitCode, output.ToArray(), text);
    }
}

/// <summary>Escala de tempo e duração da primeira faixa de vídeo e da primeira de áudio de um MP4.</summary>
internal sealed record Mp4Tracks(uint VideoScale, double VideoSeconds, uint AudioScale, double AudioSeconds)
{
    private const int MaxHeader = 256 * 1024 * 1024;

    /// <summary>Null se o arquivo não for um MP4 com vídeo e áudio que este leitor simples entenda.</summary>
    public static Mp4Tracks? Read(string path)
    {
        try
        {
            using var file = File.OpenRead(path);
            var header = new byte[16];
            while (file.Position + 8 <= file.Length)
            {
                var at = file.Position;
                file.ReadExactly(header, 0, 8);
                long size = BinaryPrimitives.ReadUInt32BigEndian(header);
                var head = 8;
                if (size == 1) { file.ReadExactly(header, 8, 8); size = BinaryPrimitives.ReadInt64BigEndian(header.AsSpan(8)); head = 16; }
                else if (size == 0) size = file.Length - at;
                if (size < head || size > file.Length - at) return null;
                if (header.AsSpan(4, 4).SequenceEqual("moov"u8))
                {
                    if (size - head > MaxHeader) return null;
                    var moov = new byte[size - head];
                    file.ReadExactly(moov);
                    return Parse(moov);
                }
                file.Position = at + size;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException) { }
        return null;
    }

    private static Mp4Tracks? Parse(ReadOnlySpan<byte> moov)
    {
        (uint Scale, double Seconds)? video = null, audio = null;
        while (Next(ref moov, out var type, out var track))
        {
            if (!type.SequenceEqual("trak"u8)) continue;
            var media = Child(track, "mdia"u8);
            var times = Child(media, "mdhd"u8);
            var handler = Child(media, "hdlr"u8);
            if (times.Length < 24 || handler.Length < 12) continue;
            var wide = times[0] == 1;
            if (wide && times.Length < 32) continue;
            var scale = BinaryPrimitives.ReadUInt32BigEndian(times[(wide ? 20 : 12)..]);
            var duration = wide ? BinaryPrimitives.ReadUInt64BigEndian(times[24..]) : BinaryPrimitives.ReadUInt32BigEndian(times[16..]);
            if (scale == 0) continue;
            var kind = handler.Slice(8, 4);
            if (kind.SequenceEqual("vide"u8)) video ??= (scale, (double)duration / scale);
            else if (kind.SequenceEqual("soun"u8)) audio ??= (scale, (double)duration / scale);
        }
        return video is { } v && audio is { } a ? new(v.Scale, v.Seconds, a.Scale, a.Seconds) : null;
    }

    private static ReadOnlySpan<byte> Child(ReadOnlySpan<byte> boxes, scoped ReadOnlySpan<byte> wanted)
    {
        while (Next(ref boxes, out var type, out var body)) if (type.SequenceEqual(wanted)) return body;
        return default;
    }

    private static bool Next(scoped ref ReadOnlySpan<byte> boxes, out ReadOnlySpan<byte> type, out ReadOnlySpan<byte> body)
    {
        type = body = default;
        if (boxes.Length < 8) return false;
        var size = BinaryPrimitives.ReadUInt32BigEndian(boxes);
        if (size < 8 || size > boxes.Length) return false;
        type = boxes.Slice(4, 4);
        body = boxes[8..(int)size];
        boxes = boxes[(int)size..];
        return true;
    }
}
