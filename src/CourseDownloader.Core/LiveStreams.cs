using System.Diagnostics;
using System.Xml;

namespace CourseDownloader.Core;

/// <summary>
/// Controle de uma gravação ao vivo: a interface pede "parar e salvar" e o motor
/// grava o trecho que ainda está chegando, encerra o processo e finaliza o arquivo.
/// </summary>
public sealed class LiveRecordingControl : IDisposable
{
    private readonly CancellationTokenSource stop = new();
    public CancellationToken StopToken => stop.Token;
    public bool StopRequested => stop.IsCancellationRequested;
    /// <summary>Verdadeiro enquanto o motor estiver gravando uma transmissão ao vivo.</summary>
    public bool IsRecording { get; private set; }
    /// <summary>
    /// Chamado quando a gravação começa. A fila usa para liberar a vaga de download: uma live pode
    /// durar horas e não deve segurar os outros vídeos da playlist.
    /// </summary>
    public Action? RecordingStarted { get; set; }
    internal void Started() { IsRecording = true; RecordingStarted?.Invoke(); }
    internal void Finished() => IsRecording = false;
    public void RequestStop() { try { stop.Cancel(); } catch (ObjectDisposedException) { } }
    public void Dispose() => stop.Dispose();
}

public static class LiveStreams
{
    public const string RecordingPrefix = "● Ao vivo";
    public const string SavingStatus = "Salvando gravação...";
    public static bool IsRecordingStatus(string? status) => status?.StartsWith(RecordingPrefix, StringComparison.Ordinal) == true;
    public static string RecordingStatus(DownloadTelemetry sample) =>
        $"{RecordingPrefix} {(sample.Elapsed ?? TimeSpan.Zero):hh\\:mm\\:ss} · {(sample.RecordedBytes ?? 0) / 1048576d:0.0} MB";

    /// <summary>Tempo máximo gravando depois do clique em "Parar e salvar", à espera do último trecho.</summary>
    public static readonly TimeSpan StopGraceLimit = TimeSpan.FromSeconds(20);
    /// <summary>Tempo para o motor fechar o arquivo depois do Ctrl+C, antes de ser encerrado à força.</summary>
    public static readonly TimeSpan InterruptTimeout = TimeSpan.FromSeconds(15);

    /// <summary>
    /// Depois do pedido de parada, a gravação continua até o trecho em andamento chegar ao arquivo.
    /// HLS: o N_m3u8DL-RE só acrescenta segmentos inteiros, então basta o arquivo crescer uma vez.
    /// YouTube: o FFmpeg escreve continuamente; espera alguns segundos para o trecho do clique
    /// (a gravação fica alguns segundos atrás do que o player mostra) e então pede Ctrl+C.
    /// </summary>
    public static bool StopGraceOver(MediaKind kind, TimeSpan sinceStop, bool grewSinceStop) =>
        sinceStop >= StopGraceLimit ||
        grewSinceStop && sinceStop >= (kind == MediaKind.YouTube ? TimeSpan.FromSeconds(6) : TimeSpan.Zero);

    private static readonly HttpClient Http = new(new SocketsHttpHandler { AllowAutoRedirect = true, MaxAutomaticRedirections = 5 })
        { Timeout = TimeSpan.FromSeconds(15) };

    /// <summary>
    /// Playlist de mídia HLS ao vivo: tem segmentos, não tem #EXT-X-ENDLIST e não é VOD.
    /// Retorna null para playlist master (precisa consultar uma variante).
    /// </summary>
    public static bool? IsLiveMediaPlaylist(string text)
    {
        if (!text.TrimStart('﻿', ' ', '\r', '\n', '\t').StartsWith("#EXTM3U", StringComparison.Ordinal)) return false;
        var lines = text.Split('\n').Select(l => l.Trim()).ToArray();
        if (lines.Any(l => l.StartsWith("#EXT-X-STREAM-INF", StringComparison.OrdinalIgnoreCase))) return null;
        if (lines.Any(l => l.StartsWith("#EXT-X-ENDLIST", StringComparison.OrdinalIgnoreCase))) return false;
        if (lines.Any(l => l.Equals("#EXT-X-PLAYLIST-TYPE:VOD", StringComparison.OrdinalIgnoreCase))) return false;
        return lines.Any(l => l.StartsWith("#EXTINF", StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// Manifesto DASH ao vivo: o elemento raiz MPD tem type="dynamic". Um MPD estático (VOD) ou
    /// qualquer outro conteúdo não é ao vivo. DTD e entidades externas nunca são processadas.
    /// </summary>
    public static bool IsLiveDashManifest(string text)
    {
        try
        {
            using var reader = XmlReader.Create(new StringReader(text), new XmlReaderSettings
                { DtdProcessing = DtdProcessing.Ignore, XmlResolver = null, IgnoreComments = true, IgnoreProcessingInstructions = true });
            return reader.MoveToContent() == XmlNodeType.Element && reader.LocalName == "MPD" &&
                   string.Equals(reader.GetAttribute("type")?.Trim(), "dynamic", StringComparison.OrdinalIgnoreCase);
        }
        catch (XmlException) { return false; }
    }

    /// <summary>Primeira variante (URI após #EXT-X-STREAM-INF) resolvida contra a URL da master.</summary>
    public static Uri? FirstVariant(string master, Uri baseUri)
    {
        var lines = master.Split('\n').Select(l => l.Trim()).ToArray();
        for (var i = 0; i < lines.Length; i++)
        {
            if (!lines[i].StartsWith("#EXT-X-STREAM-INF", StringComparison.OrdinalIgnoreCase)) continue;
            var next = lines.Skip(i + 1).FirstOrDefault(l => l.Length > 0 && !l.StartsWith('#'));
            if (next != null && Uri.TryCreate(baseUri, next, out var uri) && uri.Scheme is "http" or "https") return uri;
        }
        return null;
    }

    /// <summary>
    /// Consulta a fonte e informa se é uma transmissão ao vivo. Falhas de rede retornam false
    /// para manter o caminho de download normal (o motor reporta o erro real).
    /// </summary>
    public static async Task<bool> IsLiveAsync(MediaKind kind, string url, string? ytDlp, CancellationToken token,
        IReadOnlyDictionary<string, string>? headers = null)
    {
        try
        {
            return kind switch
            {
                MediaKind.Hls => await IsLiveHlsAsync(new Uri(url), headers, token).ConfigureAwait(false),
                MediaKind.Dash => await FetchTextAsync(new Uri(url), headers, token).ConfigureAwait(false) is { } mpd && IsLiveDashManifest(mpd),
                MediaKind.YouTube when !string.IsNullOrWhiteSpace(ytDlp) && File.Exists(ytDlp) =>
                    await YouTubeLiveStatusAsync(ytDlp, url, token, headers).ConfigureAwait(false) == "is_live",
                MediaKind.Page when !string.IsNullOrWhiteSpace(ytDlp) && File.Exists(ytDlp) =>
                    await YtDlpLiveStatusAsync(ytDlp, MediaSources.PageUrl(url), token, headers).ConfigureAwait(false) == "is_live",
                _ => false
            };
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or TaskCanceledException or FormatException or InvalidOperationException
                                   && !token.IsCancellationRequested)
        { return false; }
    }

    private static async Task<bool> IsLiveHlsAsync(Uri uri, IReadOnlyDictionary<string, string>? headers, CancellationToken token)
    {
        for (var depth = 0; depth < 2; depth++)
        {
            if (await FetchTextAsync(uri, headers, token).ConfigureAwait(false) is not { } text) return false;
            switch (IsLiveMediaPlaylist(text))
            {
                case bool live: return live;
                case null:
                    uri = FirstVariant(text, uri) ?? throw new FormatException("Playlist master sem variantes.");
                    break;
            }
        }
        return false;
    }

    /// <summary>Baixa um manifesto (m3u8 ou MPD); null quando é grande demais para ser um manifesto.</summary>
    private static async Task<string?> FetchTextAsync(Uri uri, IReadOnlyDictionary<string, string>? headers, CancellationToken token)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, uri);
        // Os mesmos cabeçalhos capturados que o motor recebe (Referer, Cookie...).
        foreach (var (name, value) in RequestHeaders.Normalize(headers) ?? new Dictionary<string, string>())
            request.Headers.TryAddWithoutValidation(name, value);
        using var response = await Http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        if (response.Content.Headers.ContentLength > 4_000_000) return null;
        var text = await response.Content.ReadAsStringAsync(token).ConfigureAwait(false);
        return text.Length > 4_000_000 ? null : text;
    }

    // Só metadados públicos: sem cookies, sem configuração do usuário.
    public static Task<string?> YouTubeLiveStatusAsync(string ytDlp, string url, CancellationToken token,
        IReadOnlyDictionary<string, string>? headers = null)
        => YtDlpLiveStatusAsync(ytDlp, MediaSources.YouTubeUrl(url, false), token, headers);

    /// <summary>live_status do yt-dlp (is_live, was_live, not_live...) para uma URL já validada.</summary>
    public static async Task<string?> YtDlpLiveStatusAsync(string ytDlp, string url, CancellationToken token,
        IReadOnlyDictionary<string, string>? headers = null)
    {
        var info = new ProcessStartInfo(ytDlp) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var a in (string[])["--ignore-config", "--no-plugin-dirs", "--no-cache-dir", "--no-playlist", "--skip-download",
                     "--socket-timeout", "20", .. RequestHeaders.YtDlpArguments(headers), "--print", "live_status", "--", url])
            info.ArgumentList.Add(a);
        using var p = Process.Start(info) ?? throw new IOException("Não foi possível iniciar yt-dlp.");
        var stdout = p.StandardOutput.ReadToEndAsync(); var stderr = p.StandardError.ReadToEndAsync();
        using var reg = token.Register(() => { try { if (!p.HasExited) p.Kill(true); } catch (InvalidOperationException) { } catch (System.ComponentModel.Win32Exception) { } });
        await p.WaitForExitAsync().ConfigureAwait(false);
        var output = await stdout.ConfigureAwait(false); await stderr.ConfigureAwait(false);
        token.ThrowIfCancellationRequested();
        return p.ExitCode == 0 ? output.Trim().Split('\n').LastOrDefault()?.Trim() : null;
    }

    /// <summary>
    /// Argumentos do N_m3u8DL-RE para gravar ao vivo. Servem para HLS e DASH (MPD dinâmico):
    /// o motor detecta o tipo pelo manifesto e grava cada faixa em tempo real.
    /// </summary>
    internal static string[] HlsRecordArguments(string url, string work, string stem, string ffmpeg,
        IReadOnlyDictionary<string, string>? headers = null) =>
    [
        url, .. RequestHeaders.HlsArguments(headers), "--save-dir", work, "--tmp-dir", Path.Combine(work, "tmp"), "--save-name", stem + ".live",
        "--auto-select", "--ffmpeg-binary-path", ffmpeg,
        // Começa perto da borda ao vivo (padrão do motor: 16 segmentos já publicados).
        "--live-take-count", "3",
        // Junta cada faixa em tempo real no seu arquivo (utilizável mesmo se o processo for encerrado).
        // Sem --live-pipe-mux: com faixas separadas, o pipe só cria o TS quando todas chegam, e no teste
        // real o arquivo às vezes não apareceu em 60 s. O mux das faixas é feito na finalização.
        "--live-real-time-merge", "--live-keep-segments", "false",
        "--no-ansi-color", "--thread-count", "4"
    ];

    internal static string[] YouTubeRecordArguments(string url, string output, string ffmpeg,
        IReadOnlyDictionary<string, string>? headers = null) =>
        YtDlpRecordArguments(MediaSources.YouTubeUrl(url, false), output, ffmpeg, headers);

    /// <summary>Gravação ao vivo pelo yt-dlp (YouTube ou página de outro site, como Twitch) num TS.</summary>
    internal static string[] YtDlpRecordArguments(string url, string output, string ffmpeg,
        IReadOnlyDictionary<string, string>? headers = null) =>
    [
        "--ignore-config", "--no-plugin-dirs", "--no-playlist", "--no-cache-dir", "--ffmpeg-location", ffmpeg,
        .. RequestHeaders.YtDlpArguments(headers),
        "--newline", "--no-part", "--hls-use-mpegts", "-f", "b/bv*+ba",
        "-o", output.Replace("%", "%%"), "--", url
    ];

    /// <summary>Argumentos FFmpeg para finalizar a gravação (TS) no formato escolhido.</summary>
    internal static string[] FinalizeArguments(OutputFormat format) => format switch
    {
        // Remux sem recodificar: rápido mesmo para gravações longas.
        OutputFormat.Mp4 => ["-map", "0:v:0?", "-map", "0:a:0?", "-c", "copy", "-bsf:a", "aac_adtstoasc", "-movflags", "+faststart"],
        _ => OutputFormats.EncodeArguments(format, ".ts")
    };

    private static readonly HashSet<string> RecordedExtensions = new(StringComparer.OrdinalIgnoreCase)
        { ".ts", ".mp4", ".mkv", ".m4a", ".aac", ".part", ".webm" };

    /// <summary>
    /// Tamanho atual de um arquivo que o motor ainda está gravando. No Windows, o tamanho vindo da
    /// enumeração do diretório fica defasado enquanto o arquivo está aberto; o handle lê o valor real.
    /// </summary>
    public static long CurrentLength(FileInfo? file)
    {
        if (file == null) return 0;
        try
        {
            using var stream = new FileStream(file.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            return stream.Length;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { file.Refresh(); return file.Exists ? file.Length : 0; }
    }

    private static readonly HashSet<string> AudioExtensions = new(StringComparer.OrdinalIgnoreCase) { ".m4a", ".aac" };

    /// <summary>
    /// Faixas gravadas na pasta de trabalho (fora de tmp), vídeo primeiro e depois por tamanho.
    /// O motor grava uma faixa por arquivo (ex.: aula.live.ts e aula.live.pt.m4a).
    /// </summary>
    public static IReadOnlyList<FileInfo> RecordedFiles(string work, string stem)
    {
        if (!Directory.Exists(work)) return [];
        return new DirectoryInfo(work).EnumerateFiles(stem + ".live*", SearchOption.TopDirectoryOnly)
            .Where(f => RecordedExtensions.Contains(f.Extension) && CurrentLength(f) > 0)
            .OrderBy(f => AudioExtensions.Contains(f.Extension)).ThenByDescending(CurrentLength).ToList();
    }

    public static long RecordedLength(string work, string stem) => RecordedFiles(work, stem).Sum(CurrentLength);

    /// <summary>Junta as faixas gravadas num MKV sem recodificar (vídeo da primeira, áudio de todas).</summary>
    internal static string[] JoinTracksArguments(IReadOnlyList<string> inputs, string output)
    {
        var args = new List<string> { "-nostdin", "-hide_banner", "-loglevel", "error" };
        foreach (var input in inputs) args.AddRange(["-fflags", "+genpts+discardcorrupt", "-i", input]);
        args.AddRange(["-map", "0:v:0?", "-map", "0:a:0?"]);
        for (var i = 1; i < inputs.Count; i++) args.AddRange(["-map", $"{i}:a:0?"]);
        args.AddRange(["-c", "copy", "-n", output]);
        return args.ToArray();
    }
}
