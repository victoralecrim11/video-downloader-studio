using System.Net;
using System.Net.Http.Headers;
using System.Text;

namespace CourseDownloader.Core;

/// <summary>Resultado da detecção: motor a usar, se a fonte é só áudio e a extensão equivalente.</summary>
public sealed record MediaProbeResult(MediaKind Kind, bool Audio, string Extension);

/// <summary>
/// Descobre o tipo de um link sem extensão reconhecida lendo o início da resposta:
/// primeiro pelo conteúdo (#EXTM3U, XML com &lt;MPD, assinaturas MP4/WebM/MP3/Ogg/WAV/FLAC/TS)
/// e, se o conteúdo não for conclusivo, pelo Content-Type. O conteúdo vence porque muitos servidores
/// entregam playlists como text/plain ou application/octet-stream.
/// </summary>
public static class MediaProbe
{
    private const int SniffBytes = 4096, MaxRedirects = 5;
    private static readonly HttpClient Shared = Create(null);

    private static HttpClient Create(HttpMessageHandler? handler) =>
        new(handler ?? new SocketsHttpHandler { AllowAutoRedirect = false, UseCookies = false,
            AutomaticDecompression = DecompressionMethods.All, ConnectTimeout = TimeSpan.FromSeconds(15) })
        { Timeout = TimeSpan.FromSeconds(30) };

    public static async Task<MediaProbeResult> DetectAsync(string url, IReadOnlyDictionary<string, string>? headers,
        CancellationToken token, HttpMessageHandler? handler = null)
    {
        var client = handler == null ? Shared : Create(handler);
        try
        {
            var current = new Uri(url);
            var sent = RequestHeaders.Normalize(headers);
            for (int hop = 0; ; hop++)
            {
                using var request = new HttpRequestMessage(HttpMethod.Get, current);
                request.Headers.Range = new RangeHeaderValue(0, SniffBytes - 1);
                foreach (var (name, value) in sent ?? new Dictionary<string, string>())
                    request.Headers.TryAddWithoutValidation(name, value);
                using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false);
                if ((int)response.StatusCode is >= 300 and < 400 && response.Headers.Location is { } location)
                {
                    if (hop >= MaxRedirects) throw new IOException("O link redirecionou vezes demais.");
                    var next = new Uri(current, location);
                    if (next.Scheme is not ("http" or "https")) throw new IOException("O link redirecionou para um protocolo não suportado.");
                    // Do not hand the browser cookie to a different host than the one it was captured for.
                    if (!string.Equals(next.Host, current.Host, StringComparison.OrdinalIgnoreCase) && sent != null)
                        sent = sent.Where(h => h.Key != RequestHeaders.Cookie).ToDictionary(h => h.Key, h => h.Value);
                    current = next; continue;
                }
                if (!response.IsSuccessStatusCode)
                    throw new IOException($"O servidor respondeu {(int)response.StatusCode} ao identificar o tipo do link. Confira a validade, a permissão e os cabeçalhos capturados.");
                var buffer = new byte[SniffBytes]; int read = 0;
                await using (var stream = await response.Content.ReadAsStreamAsync(token).ConfigureAwait(false))
                    while (read < buffer.Length && await stream.ReadAsync(buffer.AsMemory(read), token).ConfigureAwait(false) is > 0 and var n)
                        read += n;
                var type = response.Content.Headers.ContentType?.MediaType;
                return Sniff(buffer.AsSpan(0, read), type)
                    ?? throw new FormatException(type is "text/html" or "application/xhtml+xml"
                        ? "O link aponta para uma página, não para o vídeo. Capture a playlist ou o arquivo de mídia."
                        : $"Não foi possível identificar o tipo do link (Content-Type: {type ?? "ausente"}). Use HLS, DASH, vídeo ou áudio.");
            }
        }
        catch (HttpRequestException ex) { throw new IOException("Não foi possível acessar o link para identificar o tipo: " + ex.Message, ex); }
        catch (TaskCanceledException ex) when (!token.IsCancellationRequested) { throw new IOException("Tempo esgotado ao identificar o tipo do link.", ex); }
        finally { if (handler != null) client.Dispose(); }
    }

    /// <summary>Classifica pelo conteúdo e, sem conclusão, pelo Content-Type. Null quando nenhum dos dois serve.</summary>
    public static MediaProbeResult? Sniff(ReadOnlySpan<byte> data, string? contentType)
        => SniffContent(data) ?? FromContentType(contentType);

    public static MediaProbeResult? SniffContent(ReadOnlySpan<byte> data)
    {
        var text = data;
        if (text.StartsWith("﻿"u8)) text = text[3..];
        while (text.Length > 0 && text[0] is (byte)' ' or (byte)'\t' or (byte)'\r' or (byte)'\n') text = text[1..];
        if (text.StartsWith("#EXTM3U"u8)) return new(MediaKind.Hls, false, ".m3u8");
        if (text.StartsWith("<"u8))
        {
            var head = Encoding.UTF8.GetString(text);
            if (head.Contains("<MPD", StringComparison.Ordinal) || head.Contains(":MPD", StringComparison.Ordinal))
                return new(MediaKind.Dash, false, ".mpd");
            return null;
        }
        if (data.Length >= 12 && data.Slice(4, 4).SequenceEqual("ftyp"u8))
        {
            var brand = Encoding.ASCII.GetString(data.Slice(8, 4));
            return brand is "M4A " or "M4B " or "mp4a" ? new(MediaKind.Direct, true, ".m4a") : new(MediaKind.Direct, false, ".mp4");
        }
        if (data.StartsWith(new byte[] { 0x1A, 0x45, 0xDF, 0xA3 })) return new(MediaKind.Direct, false, ".mkv");
        if (data.StartsWith("ID3"u8) || (data.Length >= 2 && data[0] == 0xFF && (data[1] & 0xE0) == 0xE0 && (data[1] & 0x06) != 0))
            return new(MediaKind.Direct, true, ".mp3");
        if (data.StartsWith("OggS"u8)) return new(MediaKind.Direct, true, ".ogg");
        if (data.StartsWith("fLaC"u8)) return new(MediaKind.Direct, true, ".flac");
        if (data.Length >= 12 && data.StartsWith("RIFF"u8) && data.Slice(8, 4).SequenceEqual("WAVE"u8)) return new(MediaKind.Direct, true, ".wav");
        if (data.Length > 188 && data[0] == 0x47 && data[188] == 0x47) return new(MediaKind.Direct, false, ".ts");
        return null;
    }

    public static MediaProbeResult? FromContentType(string? contentType)
    {
        var type = (contentType ?? "").Split(';')[0].Trim().ToLowerInvariant();
        return type switch
        {
            "application/vnd.apple.mpegurl" or "application/x-mpegurl" or "audio/mpegurl" or "audio/x-mpegurl" => new(MediaKind.Hls, false, ".m3u8"),
            "application/dash+xml" => new(MediaKind.Dash, false, ".mpd"),
            "audio/mpeg" or "audio/mp3" => new(MediaKind.Direct, true, ".mp3"),
            "audio/mp4" or "audio/x-m4a" or "audio/aac" => new(MediaKind.Direct, true, ".m4a"),
            "audio/ogg" or "audio/opus" => new(MediaKind.Direct, true, ".ogg"),
            "audio/webm" => new(MediaKind.Direct, true, ".weba"),
            "audio/wav" or "audio/x-wav" or "audio/wave" => new(MediaKind.Direct, true, ".wav"),
            "audio/flac" or "audio/x-flac" => new(MediaKind.Direct, true, ".flac"),
            "video/mp4" or "video/x-m4v" => new(MediaKind.Direct, false, ".mp4"),
            "video/webm" => new(MediaKind.Direct, false, ".webm"),
            "video/x-matroska" => new(MediaKind.Direct, false, ".mkv"),
            "video/quicktime" => new(MediaKind.Direct, false, ".mov"),
            "video/mp2t" => new(MediaKind.Direct, false, ".ts"),
            _ when type.StartsWith("video/", StringComparison.Ordinal) => new(MediaKind.Direct, false, ".mp4"),
            _ => null
        };
    }
}
