namespace CourseDownloader.Core;

/// <summary>Formato do arquivo final de cada aula. MP4 continua sendo o padrão da biblioteca.</summary>
public enum OutputFormat { Mp4, Mkv, WebM, Mp3, M4a, Opus }

public static class OutputFormats
{
    public static readonly IReadOnlyList<OutputFormat> All =
        [OutputFormat.Mp4, OutputFormat.Mkv, OutputFormat.WebM, OutputFormat.Mp3, OutputFormat.M4a, OutputFormat.Opus];

    private static readonly HashSet<string> AudioSourceExtensions = new(StringComparer.OrdinalIgnoreCase)
        { ".mp3", ".m4a", ".aac", ".ogg", ".oga", ".opus", ".wav", ".flac", ".weba" };

    /// <summary>Identificador estável usado em JSON, na extensão e nas preferências.</summary>
    public static string Id(OutputFormat format) => format switch
    {
        OutputFormat.Mp4 => "mp4", OutputFormat.Mkv => "mkv", OutputFormat.WebM => "webm",
        OutputFormat.Mp3 => "mp3", OutputFormat.M4a => "m4a", OutputFormat.Opus => "opus",
        _ => throw new ArgumentOutOfRangeException(nameof(format))
    };

    public static string Extension(OutputFormat format) => "." + Id(format);

    public static bool IsAudio(OutputFormat format) => format is OutputFormat.Mp3 or OutputFormat.M4a or OutputFormat.Opus;

    public static string Label(OutputFormat format) => format switch
    {
        OutputFormat.Mp4 => "MP4 (vídeo, padrão)",
        OutputFormat.Mkv => "MKV (vídeo)",
        OutputFormat.WebM => "WebM (vídeo VP9/Opus)",
        OutputFormat.Mp3 => "MP3 (somente áudio)",
        OutputFormat.M4a => "M4A (somente áudio AAC)",
        OutputFormat.Opus => "Opus (somente áudio)",
        _ => throw new ArgumentOutOfRangeException(nameof(format))
    };

    public static IReadOnlyList<string> Labels { get; } = All.Select(Label).ToArray();

    /// <summary>Vazio ou ausente significa MP4. Valores desconhecidos são recusados.</summary>
    public static OutputFormat Parse(string? value)
    {
        var text = (value ?? "").Trim().TrimStart('.').ToLowerInvariant();
        if (text.Length == 0) return OutputFormat.Mp4;
        foreach (var format in All) if (Id(format) == text) return format;
        throw new FormatException("Formato de download inválido. Use mp4, mkv, webm, mp3, m4a ou opus.");
    }

    /// <summary>Normaliza o campo opcional do manifesto: null para MP4, id em minúsculas para os demais.</summary>
    public static string? Normalize(string? value)
    {
        var format = Parse(value);
        return format == OutputFormat.Mp4 ? null : Id(format);
    }

    public static bool IsAudioSource(string url)
        => Uri.TryCreate(url, UriKind.Absolute, out var uri) && AudioSourceExtensions.Contains(Path.GetExtension(uri.AbsolutePath));

    internal static bool IsAudioSourceExtension(string extension) => AudioSourceExtensions.Contains(extension);

    public static bool IsAudioFile(string path) => IsAudioSourceExtension(Path.GetExtension(path));

    /// <summary>Regras de combinação verificadas antes de iniciar a fila.</summary>
    public static void EnsureCompatible(OutputFormat format, CompilationMode mode, IEnumerable<string> urls)
    {
        if (IsAudio(format) && mode != CompilationMode.Separate)
            throw new FormatException("Formatos de áudio geram um arquivo por vídeo. Escolha \"MP4 por vídeo\" para baixar só o áudio.");
        if (!IsAudio(format) && urls.Any(u => !string.IsNullOrWhiteSpace(u) && IsAudioSource(u)))
            throw new FormatException("A lista contém fontes somente de áudio. Escolha MP3, M4A ou Opus como formato do download.");
    }

    /// <summary>Argumentos de codificação do FFmpeg para gerar o formato final a partir de uma entrada.</summary>
    internal static string[] EncodeArguments(OutputFormat format, string inputExtension) => format switch
    {
        OutputFormat.Mp4 => ["-map","0:v:0","-map","0:a:0?","-c:v","libx264","-preset","fast","-pix_fmt","yuv420p","-c:a","aac","-movflags","+faststart"],
        // MKV aceita praticamente qualquer codec: remux sem perda e sem recodificar.
        OutputFormat.Mkv => ["-map","0:v:0","-map","0:a:0?","-c","copy"],
        OutputFormat.WebM => ["-map","0:v:0","-map","0:a:0?","-c:v","libvpx-vp9","-crf","32","-b:v","0","-row-mt","1",
            "-deadline","good","-cpu-used","4","-pix_fmt","yuv420p","-c:a","libopus","-b:a","128k"],
        OutputFormat.Mp3 => ["-map","0:a:0","-vn",.. SameAudio(inputExtension,".mp3") ? new[]{"-c:a","copy"} : ["-c:a","libmp3lame","-q:a","2"]],
        OutputFormat.M4a => ["-map","0:a:0","-vn",.. SameAudio(inputExtension,".m4a") ? new[]{"-c:a","copy"} : ["-c:a","aac","-b:a","192k"],"-movflags","+faststart"],
        OutputFormat.Opus => ["-map","0:a:0","-vn",.. SameAudio(inputExtension,".opus") ? new[]{"-c:a","copy"} : ["-c:a","libopus","-b:a","128k"]],
        _ => throw new ArgumentOutOfRangeException(nameof(format))
    };

    /// <summary>MP4 sem recodificar o que já é compatível: H.264 e AAC são copiados, o resto é convertido.</summary>
    internal static string[] Mp4Arguments(StreamInfo? source) => source is not { PlainH264: true }
        ? EncodeArguments(OutputFormat.Mp4, "")
        : ["-map","0:v:0","-map","0:a:0?","-c:v","copy","-c:a",source.Aac?"copy":"aac","-movflags","+faststart"];

    private static bool SameAudio(string inputExtension, string target) => string.Equals(inputExtension, target, StringComparison.OrdinalIgnoreCase);
}
