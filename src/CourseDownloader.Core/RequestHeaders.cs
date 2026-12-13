namespace CourseDownloader.Core;

/// <summary>
/// Cabeçalhos HTTP capturados no navegador (Referer, Origin, User-Agent e Cookie) e repassados aos motores.
/// Só estes quatro nomes são aceitos; qualquer outro é descartado. Valores com quebra de linha ou
/// caracteres de controle são recusados para impedir injeção de cabeçalhos nos argumentos dos motores.
/// </summary>
public static class RequestHeaders
{
    public const string Referer = "Referer", Origin = "Origin", UserAgent = "User-Agent", Cookie = "Cookie";
    private static readonly string[] Allowed = [Referer, Origin, UserAgent, Cookie];
    private const int MaxValue = 4096, MaxCookie = 16384;

    /// <summary>Normaliza nomes, descarta desconhecidos e vazios. Retorna null quando não sobra nada.</summary>
    public static IReadOnlyDictionary<string, string>? Normalize(IReadOnlyDictionary<string, string>? headers)
    {
        if (headers is not { Count: > 0 }) return null;
        var result = new SortedDictionary<string, string>(StringComparer.Ordinal);
        foreach (var (rawName, rawValue) in headers)
        {
            var name = Allowed.FirstOrDefault(a => string.Equals(a, rawName?.Trim(), StringComparison.OrdinalIgnoreCase));
            var value = (rawValue ?? "").Trim();
            if (name == null || value.Length == 0) continue;
            if (value.Length > (name == Cookie ? MaxCookie : MaxValue) || value.Any(c => c < 0x20 || c == 0x7F))
                throw new FormatException($"Cabeçalho {name} inválido: muito longo ou com quebra de linha.");
            if (name is Referer or Origin && (!Uri.TryCreate(value, UriKind.Absolute, out var uri) ||
                uri.Scheme is not ("http" or "https") || !string.IsNullOrEmpty(uri.UserInfo)))
                throw new FormatException($"Cabeçalho {name} precisa ser uma URL HTTP(S) sem credenciais.");
            if (!result.TryAdd(name, value)) throw new FormatException($"Cabeçalho {name} repetido.");
        }
        return result.Count == 0 ? null : result;
    }

    /// <summary>N_m3u8DL-RE: -H "Nome: valor" (vale para a playlist e para os segmentos).</summary>
    public static string[] HlsArguments(IReadOnlyDictionary<string, string>? headers)
        => Normalize(headers)?.SelectMany(h => new[] { "-H", $"{h.Key}: {h.Value}" }).ToArray() ?? [];

    /// <summary>yt-dlp: --add-header "Nome:valor". O yt-dlp restringe o Cookie ao domínio da URL.</summary>
    public static string[] YtDlpArguments(IReadOnlyDictionary<string, string>? headers)
        => Normalize(headers)?.SelectMany(h => new[] { "--add-header", $"{h.Key}:{h.Value}" }).ToArray() ?? [];

    /// <summary>FFmpeg: -headers com linhas terminadas em CRLF, antes de -i. Repassado também aos segmentos DASH.</summary>
    public static string[] FfmpegArguments(IReadOnlyDictionary<string, string>? headers)
        => Normalize(headers) is { } h ? ["-headers", string.Concat(h.Select(x => $"{x.Key}: {x.Value}\r\n"))] : [];
}
