using System.Net.Http;
using System.Text.RegularExpressions;

namespace CourseDownloader.Core;

/// <summary>
/// Falha de download já explicada em linguagem simples. Continua sendo <see cref="IOException"/>
/// para as telas mostrarem a mensagem na coluna Situação. A primeira frase é o motivo curto que
/// aparece na tabela (<see cref="FailureReport.Short"/>); o resto fica no aviso sob o cursor. <see cref="Permanent"/> indica que
/// tentar de novo com o mesmo link não adianta (403, 404, vídeo privado).
/// </summary>
public sealed class DownloadFailedException(string message, int? status, bool permanent, Exception? inner = null)
    : IOException(message, inner)
{
    public int? Status { get; } = status;
    public bool Permanent { get; } = permanent;
}

/// <summary>
/// Lê a saída do N_m3u8DL-RE, do yt-dlp e do FFmpeg e reconhece o motivo da falha
/// (HTTP 401/403/404/410/429/5xx, YouTube privado ou com login, falha de conexão).
/// </summary>
public sealed class DownloadFailures
{
    private enum Cause { None, Http, YouTubeLogin, YouTubeLimit, YouTubeUnavailable, Connection, UnsupportedPage, Drm }

    // FFmpeg: "Server returned 403 Forbidden (access denied)", "HTTP error 410 Gone", "Server returned 5XX Server Error reply".
    // yt-dlp: "HTTP Error 403: Forbidden". N_m3u8DL-RE (.NET): "Response status code does not indicate success: 403 (Forbidden)."
    private static readonly Regex HttpStatus = new(
        @"(?:HTTP\s+Error|Server\s+returned|does\s+not\s+indicate\s+success:?|Status\s*Code\s*[:=]?)\s*(\d{3}|[45]XX)\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);
    private static readonly string[] YouTubeLogin =
        ["confirm your age", "age-restricted", "members-only", "Join this channel", "requires authentication", "login required"];
    // A recusa vale para a rede, não para o vídeo: "Sign in to confirm you’re not a bot" e "rate-limited by YouTube for up to an hour".
    private static readonly string[] YouTubeLimited = ["not a bot", "rate-limited by YouTube", "requiring a captcha challenge"];
    private static readonly string[] YouTubeUnavailable = ["Private video", "Video unavailable", "This video is unavailable", "has been removed"];
    private static readonly string[] Connection =
        ["Connection refused", "Connection timed out", "timed out", "No such host is known", "Name or service not known",
         "Temporary failure in name resolution", "Network is unreachable", "Connection reset", "nodename nor servname"];

    private readonly Queue<string> tail = new();
    private Cause cause;
    private int? status;
    private string? statusText;

    /// <summary>Registra uma linha do motor. Seguro para chamar de duas threads (stdout e stderr).</summary>
    public void Observe(string? line)
    {
        if (string.IsNullOrWhiteSpace(line)) return;
        var text = line.Trim();
        lock (tail)
        {
            tail.Enqueue(text.Length > 200 ? text[..200] : text);
            while (tail.Count > 6) tail.Dequeue();
            // Login/indisponível do YouTube explica melhor que o HTTP que vem junto; não é sobrescrito.
            if (cause is Cause.YouTubeLogin or Cause.YouTubeLimit or Cause.YouTubeUnavailable or Cause.Drm) return;
            // yt-dlp: "ERROR: Unsupported URL: ..." e "This video is DRM protected" (páginas de outros sites).
            if (text.Contains("DRM protected", StringComparison.OrdinalIgnoreCase)) { cause = Cause.Drm; return; }
            if (text.Contains("Unsupported URL", StringComparison.OrdinalIgnoreCase)) { cause = Cause.UnsupportedPage; return; }
            if (Contains(text, YouTubeLimited)) { cause = Cause.YouTubeLimit; return; }
            if (Contains(text, YouTubeLogin)) { cause = Cause.YouTubeLogin; return; }
            if (Contains(text, YouTubeUnavailable)) { cause = Cause.YouTubeUnavailable; return; }
            var match = HttpStatus.Match(text);
            if (match.Success)
            {
                var code = match.Groups[1].Value.ToUpperInvariant();
                var parsed = int.TryParse(code, out var n) ? n : code[0] == '4' ? 400 : 500;
                if (parsed < 400) return;
                // Um 403/404 é mais informativo que um 5xx/429 isolado vindo depois numa nova tentativa.
                if (cause == Cause.Http && IsAccess(status) && !IsAccess(parsed)) return;
                (cause, status, statusText) = (Cause.Http, parsed, code.EndsWith("XX") ? code : parsed.ToString());
                return;
            }
            if (cause == Cause.None && Contains(text, Connection)) cause = Cause.Connection;
        }
    }

    /// <summary>Últimas linhas do motor, para quando nenhum motivo foi reconhecido.</summary>
    public string Tail { get { lock (tail) return string.Join(" | ", tail); } }

    /// <summary>A explicação reconhecida, ou null se a saída não trouxe um motivo conhecido.</summary>
    public DownloadFailedException? Explain(bool sentHeaders)
    {
        lock (tail) return cause switch
        {
            Cause.Http => ForStatus(status!.Value, statusText!, sentHeaders),
            Cause.YouTubeLogin => new("O YouTube exige login para este vídeo. Ele é restrito por idade ou só para membros e não pode ser baixado sem sessão.", null, true),
            Cause.YouTubeLimit => YouTubeLimit(),
            Cause.YouTubeUnavailable => new("Vídeo do YouTube privado ou indisponível. O dono pode ter mudado o acesso ou removido o vídeo.", null, true),
            Cause.UnsupportedPage => new("A página não tem vídeo reconhecido. O yt-dlp não encontrou vídeo no link. Se for um vídeo de curso, use Capturar vídeos pelo navegador, na Biblioteca.", null, true),
            Cause.Drm => new("Vídeo protegido por DRM. Ele não pode ser baixado.", null, true),
            Cause.Connection => new("Não foi possível conectar ao servidor. Confira a internet, VPN ou proxy e tente de novo.", null, false),
            _ => null
        };
    }

    /// <summary>O YouTube recusou a rede por excesso de pedidos (verificação anti-robô ou HTTP 429), e não este vídeo.</summary>
    public bool IsYouTubeLimit { get { lock (tail) return cause == Cause.YouTubeLimit || cause == Cause.Http && status == 429; } }

    public static DownloadFailedException YouTubeLimit() =>
        new("O YouTube limitou os downloads desta rede. Foram muitos pedidos seguidos, e ele pediu para confirmar que não é um robô; o vídeo em si não exige login. Aguarde algumas horas e clique em Baixar: só os que faltam serão baixados.", null, true);

    /// <summary>
    /// Motivo curto de uma gravação ao vivo que o motor encerrou sozinho (o N_m3u8DL-RE tenta 5 vezes
    /// atualizar a playlist e sai com código 0). Null quando a saída não traz um motivo conhecido,
    /// por exemplo quando a live simplesmente terminou.
    /// </summary>
    public string? LiveInterruption()
    {
        lock (tail) return cause switch
        {
            Cause.Http => status switch
            {
                401 or 403 => $"acesso negado pelo servidor, HTTP {statusText}; o link provavelmente expirou. O trecho gravado foi salvo",
                404 or 410 => $"a playlist deixou de existir, HTTP {statusText}; a live pode ter acabado. O trecho gravado foi salvo",
                429 => "o servidor limitou as requisições, HTTP 429. O trecho gravado foi salvo",
                _ => $"o servidor respondeu com erro, HTTP {statusText}. O trecho gravado foi salvo"
            },
            Cause.Connection => "a conexão com o servidor caiu. O trecho gravado foi salvo",
            _ => null
        };
    }

    /// <summary>Mensagem para um código HTTP de erro, usada também pela detecção de tipo do link.</summary>
    public static DownloadFailedException ForStatus(int code, bool sentHeaders) => ForStatus(code, code.ToString(), sentHeaders);

    private static DownloadFailedException ForStatus(int code, string shown, bool sentHeaders)
    {
        const string recapture = "Se for um vídeo de curso, use Capturar vídeos pelo navegador, na Biblioteca, para pegar um link novo.";
        return code switch
        {
            401 or 403 => new(sentHeaders
                    ? $"Acesso negado pelo servidor (HTTP {shown}). O link provavelmente expirou, porque foi recusado mesmo com os cabeçalhos capturados. {recapture}"
                    : $"Acesso negado pelo servidor (HTTP {shown}). O link provavelmente expirou ou exige Referer/cookies da página. {recapture}",
                code, true),
            404 or 410 => new($"Link expirado ou removido (HTTP {shown}). O servidor não encontrou o vídeo. {recapture}", code, true),
            429 => new("Muitos pedidos ao servidor (HTTP 429). Aguarde alguns minutos ou reduza os downloads simultâneos.", code, false),
            >= 500 => new($"Servidor do vídeo com erro (HTTP {shown}). Tente novamente mais tarde.", code, false),
            _ => new($"O servidor recusou o pedido (HTTP {shown}). Confira a validade do link. {recapture}", code, true)
        };
    }

    /// <summary>Todas as falhas que a tabela sabe explicar. Os testes das duas telas conferem que o motivo de cada uma cabe na coluna.</summary>
    public static IEnumerable<string> KnownStatuses()
    {
        foreach (var code in new[] { 400, 401, 403, 404, 410, 429, 500, 503 }) yield return FailureReport.Status(ForStatus(code, false));
        foreach (var line in new[] { YouTubeLogin[0], YouTubeLimited[0], YouTubeUnavailable[0], Connection[0], "Unsupported URL", "DRM protected" })
        {
            var failures = new DownloadFailures();
            failures.Observe(line);
            yield return FailureReport.Status(failures.Explain(false)!);
        }
        foreach (var error in new Exception[] { new HttpRequestException(), new UnauthorizedAccessException(), new System.ComponentModel.Win32Exception(), new InvalidOperationException() })
            yield return FailureReport.Status(error);
    }

    private static bool IsAccess(int? code) => code is 401 or 403 or 404 or 410;

    private static bool Contains(string text, string[] needles)
    {
        foreach (var needle in needles) if (text.Contains(needle, StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }
}
