using System.Net;
using System.Text;
using System.Text.Json;
using CourseDownloader.Core;

internal static class HeaderProbeTests
{
    private sealed class Stub(Func<HttpRequestMessage, HttpResponseMessage> answer) : HttpMessageHandler
    {
        public readonly List<HttpRequestMessage> Seen = [];
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        { Seen.Add(request); return Task.FromResult(answer(request)); }
    }
    private static HttpResponseMessage Body(string text, string? type = null)
    {
        var content = new ByteArrayContent(Encoding.UTF8.GetBytes(text));
        if (type != null) content.Headers.ContentType = new(type);
        return new(HttpStatusCode.OK) { Content = content };
    }

    public static async Task RunAsync(Action<bool, string> check)
    {
        void Invalid(Action a, string label) { try { a(); check(false, label); } catch (FormatException) { check(true, label); } }

        // Classification: extension first, then the manifest hint, otherwise detected at download time.
        check(MediaSources.Classify("https://cdn.test/play?id=1") == MediaKind.Unknown, "URL sem extensão fica para detecção no download");
        check(MediaSources.Classify("https://cdn.test/play?id=1", "HLS") == MediaKind.Hls && MediaSources.Classify("https://cdn.test/x", "dash") == MediaKind.Dash
            && MediaSources.Classify("https://cdn.test/x", "audio") == MediaKind.Direct, "Dica de tipo da extensão usada sem extensão de arquivo");
        check(MediaSources.Classify("https://cdn.test/a.mp4", "hls") == MediaKind.Direct, "Extensão conhecida prevalece sobre a dica");
        check(MediaSources.Classify("https://cdn.test/a.m3u8", "bogus") == MediaKind.Hls && MediaSources.NormalizeHint("bogus") == null, "Dica desconhecida ignorada");
        check(CourseManifest.FromText("https://cdn.test/hls/playlist?token=abc", "C").Aulas.Count == 1, "TXT aceita playlist sem .m3u8");

        // Content sniffing wins over a misleading Content-Type.
        MediaProbeResult? Sniff(string text, string? type = null) => MediaProbe.Sniff(Encoding.UTF8.GetBytes(text), type);
        check(Sniff("﻿\n#EXTM3U\n#EXT-X-VERSION:3", "text/plain")?.Kind == MediaKind.Hls, "#EXTM3U detecta HLS mesmo como text/plain");
        check(Sniff("<?xml version=\"1.0\"?>\n<MPD xmlns=\"urn:mpeg:dash:schema:mpd:2011\">", "application/octet-stream")?.Kind == MediaKind.Dash, "XML com <MPD detecta DASH");
        check(Sniff("<html><body>login</body></html>", "text/html") == null, "Página HTML não vira mídia");
        check(Sniff("????", "application/vnd.apple.mpegurl")?.Kind == MediaKind.Hls && Sniff("????", "application/dash+xml")?.Kind == MediaKind.Dash
            && Sniff("????", "video/webm") is { Kind: MediaKind.Direct, Audio: false } && Sniff("????", "audio/mpeg; charset=x") is { Audio: true, Extension: ".mp3" },
            "Content-Type decide quando o conteúdo não é conclusivo");
        var mp4 = new byte[16]; "ftypisom"u8.CopyTo(mp4.AsSpan(4));
        var m4a = new byte[16]; "ftypM4A "u8.CopyTo(m4a.AsSpan(4));
        check(MediaProbe.Sniff(mp4, "application/octet-stream") is { Kind: MediaKind.Direct, Audio: false, Extension: ".mp4" }
            && MediaProbe.Sniff(m4a, null) is { Audio: true, Extension: ".m4a" } && MediaProbe.Sniff("ID3\u0004"u8, null) is { Audio: true }
            && MediaProbe.Sniff(new byte[] { 0x1A, 0x45, 0xDF, 0xA3, 0 }, null) is { Extension: ".mkv" }, "Assinaturas MP4, M4A, MP3 e WebM/MKV");

        // Headers: allowlist, canonical names, injection rejected.
        var normalized = RequestHeaders.Normalize(new Dictionary<string, string> { ["referer"] = "https://curso.test/aula", ["user-agent"] = "UA/1", ["cookie"] = "a=1; b=2", ["X-Secret"] = "x", ["Origin"] = " " });
        check(normalized is { Count: 3 } && normalized["Referer"] == "https://curso.test/aula" && normalized["User-Agent"] == "UA/1" && normalized["Cookie"] == "a=1; b=2",
            "Cabeçalhos permitidos normalizados; outros e vazios descartados");
        Invalid(() => RequestHeaders.Normalize(new Dictionary<string, string> { ["Cookie"] = "a=1\r\nX-Evil: 1" }), "Quebra de linha em cabeçalho recusada");
        Invalid(() => RequestHeaders.Normalize(new Dictionary<string, string> { ["Referer"] = "file:///etc/passwd" }), "Referer precisa ser HTTP(S)");
        Invalid(() => RequestHeaders.Normalize(new Dictionary<string, string> { ["Cookie"] = "a", ["cookie"] = "b" }), "Cabeçalho repetido recusado");
        check(RequestHeaders.HlsArguments(normalized).SequenceEqual(new[] { "-H", "Cookie: a=1; b=2", "-H", "Referer: https://curso.test/aula", "-H", "User-Agent: UA/1" }),
            "N_m3u8DL-RE recebe -H por cabeçalho");
        check(RequestHeaders.YtDlpArguments(normalized).SequenceEqual(new[] { "--add-header", "Cookie:a=1; b=2", "--add-header", "Referer:https://curso.test/aula", "--add-header", "User-Agent:UA/1" }),
            "yt-dlp recebe --add-header por cabeçalho");
        check(RequestHeaders.FfmpegArguments(normalized).SequenceEqual(new[] { "-headers", "Cookie: a=1; b=2\r\nReferer: https://curso.test/aula\r\nUser-Agent: UA/1\r\n" })
            && RequestHeaders.FfmpegArguments(null).Length == 0, "FFmpeg recebe -headers com CRLF");

        // Manifest from the extension: type hint and headers survive validation and the native inbox JSON, but not file export.
        var fromExtension = JsonSerializer.Deserialize<CourseManifest>(
            "{\"curso\":\"C\",\"aulas\":[{\"ordem\":1,\"titulo\":\"A\",\"url\":\"https://cdn.test/hls?id=9\",\"tipo\":\"HLS\",\"cabecalhos\":{\"referer\":\"https://curso.test/aula\",\"cookie\":\"s=1\"}}]}",
            new JsonSerializerOptions { PropertyNameCaseInsensitive = true })!;
        var valid = CourseManifest.Validate(fromExtension);
        check(valid.Aulas[0].Tipo == "hls" && valid.Aulas[0].Cabecalhos!["Cookie"] == "s=1", "Manifesto da extensão preserva tipo e cabeçalhos");
        var roundTrip = CourseManifest.Validate(JsonSerializer.Deserialize<CourseManifest>(JsonSerializer.SerializeToUtf8Bytes(valid), new JsonSerializerOptions { PropertyNameCaseInsensitive = true })!);
        check(roundTrip.Aulas[0].Cabecalhos!["Referer"] == "https://curso.test/aula", "Cabeçalhos sobrevivem à caixa de entrada");
        var exported = JsonSerializer.Serialize(valid.WithoutCapturedHeaders());
        check(!exported.Contains("s=1") && exported.Contains("hls?id=9"), "Exportação em arquivo não grava cookies");
        check((valid.Aulas[0] with { Titulo = "Novo" }).Cabecalhos != null, "Editar a aula mantém os cabeçalhos");
        Invalid(() => CourseManifest.Validate(fromExtension with { Aulas = [fromExtension.Aulas[0] with { Cabecalhos = new Dictionary<string, string> { ["Cookie"] = "x\ny" } }] }), "Manifesto com cabeçalho injetado recusado");

        // Network probe: sends captured headers, follows redirects, drops the cookie when the host changes.
        var stub = new Stub(r => r.RequestUri!.Host == "a.test"
            ? new HttpResponseMessage(HttpStatusCode.Found) { Headers = { Location = new Uri("https://b.test/real") } }
            : Body("#EXTM3U\n#EXT-X-TARGETDURATION:6", "text/plain"));
        var found = await MediaProbe.DetectAsync("https://a.test/play", new Dictionary<string, string> { ["Cookie"] = "s=1", ["Referer"] = "https://curso.test/" }, CancellationToken.None, stub);
        check(found.Kind == MediaKind.Hls, "Detecção por rede identifica HLS servido como text/plain");
        check(stub.Seen[0].Headers.GetValues("Cookie").Single() == "s=1" && stub.Seen[0].Headers.Range?.ToString() == "bytes=0-4095"
            && !stub.Seen[1].Headers.Contains("Cookie") && stub.Seen[1].Headers.Referrer == new Uri("https://curso.test/"),
            "Probe envia cabeçalhos, lê só o início e não leva o cookie para outro host");
        check((await MediaProbe.DetectAsync("https://a.test/x", null, CancellationToken.None, new Stub(_ => Body("<html></html>", "text/html")))).Kind == MediaKind.Page,
            "Probe entrega página HTML ao yt-dlp");
        try { await MediaProbe.DetectAsync("https://a.test/x", null, CancellationToken.None, new Stub(_ => Body("{}", "application/json"))); check(false, "Probe recusa JSON"); }
        catch (FormatException ex) { check(ex.Message.Contains("application/json"), "Probe recusa tipo desconhecido com mensagem clara"); }
        try { await MediaProbe.DetectAsync("https://a.test/x", null, CancellationToken.None, new Stub(_ => new HttpResponseMessage(HttpStatusCode.Forbidden))); check(false, "Probe 403"); }
        catch (IOException ex) { check(ex.Message.Contains("403"), "Probe informa recusa do servidor"); }
    }
}
