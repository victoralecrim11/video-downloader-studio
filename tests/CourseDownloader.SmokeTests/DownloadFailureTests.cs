using CourseDownloader.Core;

internal static class DownloadFailureTests
{
    public static void Run(Action<bool, string> check)
    {
        DownloadFailedException? Explain(bool headers, params string[] lines)
        {
            var failures = new DownloadFailures();
            foreach (var line in lines) failures.Observe(line);
            return failures.Explain(headers);
        }

        // Linhas reais de cada motor.
        var ffmpeg = Explain(false, "[https @ 0x55d] HTTP error 403 Forbidden", "https://cdn.test/a.mp4: Server returned 403 Forbidden (access denied)");
        check(ffmpeg is { Status: 403, Permanent: true } && ffmpeg.Message.Contains("expirou") && ffmpeg.Message.Contains("extensão"), "FFmpeg 403 explicado");
        var hls = Explain(true, "12:00:01.123 WARN : Response status code does not indicate success: 403 (Forbidden).", "12:00:02.000 ERROR: Response status code does not indicate success: 403 (Forbidden).");
        check(hls is { Status: 403, Permanent: true } && hls.Message.Contains("mesmo com os cabeçalhos"), "N_m3u8DL-RE 403 com cabeçalhos explicado");
        var ytdlp = Explain(false, "ERROR: unable to download video data: HTTP Error 403: Forbidden");
        check(ytdlp is { Status: 403 } && ytdlp.Message.Contains("Referer/cookies"), "yt-dlp 403 explicado");
        check(Explain(false, "ERROR: unable to download video data: HTTP Error 404: Not Found") is { Status: 404, Permanent: true }
            && Explain(false, "Server returned 404 Not Found") is { Status: 404 } && Explain(false, "HTTP error 410 Gone") is { Status: 410, Permanent: true },
            "404 e 410 viram link expirado ou removido");
        check(Explain(false, "Server returned 401 Unauthorized (authorization failed)") is { Status: 401, Permanent: true }, "401 explicado como acesso negado");
        check(Explain(false, "HTTP Error 429: Too Many Requests") is { Status: 429, Permanent: false } && Explain(false, "Server returned 5XX Server Error reply") is { Permanent: false } fivexx
            && fivexx.Message.Contains("5XX"), "429 e 5xx continuam com novas tentativas");
        check(Explain(false, "HTTP Error 403: Forbidden", "HTTP Error 503: Service Unavailable") is { Status: 403 }, "403 não é trocado por um 5xx depois");
        check(Explain(false, "ERROR: [youtube] abc: Sign in to confirm you're not a bot.", "HTTP Error 403: Forbidden") is { Permanent: true } yt
            && yt.Message.Contains("login"), "YouTube com login explicado antes do HTTP");
        check(Explain(false, "ERROR: [youtube] abc: Private video. Sign in if you've been granted access") is { Permanent: true } priv
            && priv.Message.Contains("privado") || Explain(false, "ERROR: [youtube] abc: Video unavailable") is { } un && un.Message.Contains("privado"), "YouTube privado ou indisponível explicado");
        check(Explain(false, "Connection to cdn.test failed: Connection refused") is { Permanent: false } net && net.Message.Contains("conectar"), "Falha de conexão explicada");
        check(Explain(false, "Opening 'x' for reading", "Invalid data found when processing input") == null, "Saída sem motivo conhecido não inventa explicação");
        check(Explain(false, "  0.00% 1.2MB/s status code 200") == null, "Status 2xx ignorado");
        check(DownloadFailures.ForStatus(403, false).Message.Length < 300, "Mensagem cabe na coluna Situação");
    }
}
