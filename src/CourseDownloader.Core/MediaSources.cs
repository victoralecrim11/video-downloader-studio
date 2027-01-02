using System.Text.RegularExpressions;
using System.Text.Json;
using System.Diagnostics;

namespace CourseDownloader.Core;

/// <summary>
/// Unknown: a extensão não diz o tipo; o motor é escolhido no download lendo o início da resposta.
/// Page: página de outro site (Vimeo, Twitch, Dailymotion...) resolvida pelo yt-dlp.
/// </summary>
public enum MediaKind { Hls, Dash, Direct, YouTube, Unknown, Page }

public static class MediaSources
{
    private static readonly HashSet<string> DirectExtensions = new(StringComparer.OrdinalIgnoreCase)
        { ".mp4", ".webm", ".mkv", ".mov", ".avi", ".m4v", ".ts", ".mpeg", ".mpg" };
    private static readonly HashSet<string> PageExtensions = new(StringComparer.OrdinalIgnoreCase)
        { ".html", ".htm", ".xhtml" };
    /// <summary>Dicas de tipo aceitas no manifesto (campo "tipo", vindo do Content-Type visto pela extensão).</summary>
    public static string? NormalizeHint(string? tipo)
        => (tipo ?? "").Trim().ToLowerInvariant() is "hls" or "dash" or "video" or "audio" or "pagina" ? tipo!.Trim().ToLowerInvariant() : null;
    /// <summary>Dica gravada nas aulas que vieram da consulta de uma página: o download vai direto ao yt-dlp.</summary>
    public const string PageHint = "pagina";
    /// <summary>
    /// Máximo de vídeos lidos de uma playlist ou canal. Acima disso a consulta traz os primeiros
    /// e marca o resultado com <see cref="CourseManifest.ConsultaLimitada"/>, em vez de recusar a lista inteira.
    /// </summary>
    public const int MaxPlaylistVideos = 5000;
    public static string PlaylistPrivacyLabel(string privacy)=>privacy switch {"private"=>"Particular","unlisted"=>"Não listada","public"=>"Pública",_=>privacy};
    public static bool IsYouTube(string url)
        => Uri.TryCreate(url, UriKind.Absolute, out var uri) && IsYouTubeHost(uri.Host);
    private static bool IsYouTubeHost(string host) => host is "youtube.com" or "www.youtube.com" or "m.youtube.com" or "youtu.be";
    /// <summary>Valida a URL de uma página (HTTP(S) completa, sem credenciais) e a devolve sem espaços.</summary>
    public static string PageUrl(string url) => HttpUri((url ?? "").Trim()).AbsoluteUri;
    private static bool VideoId(string? id) => id != null && Regex.IsMatch(id, @"\A[A-Za-z0-9_-]{11}\z");
    private static bool PlaylistId(string? id) => id != null && Regex.IsMatch(id, @"\A[A-Za-z0-9_-]{2,150}\z");
    private static Uri HttpUri(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https") ||
            !string.IsNullOrEmpty(uri.UserInfo) || url.Any(char.IsWhiteSpace))
            throw new FormatException("Informe uma URL HTTP(S) completa, sem credenciais ou texto extra.");
        return uri;
    }
    private static string? Query(Uri uri, string key)
        => uri.Query.TrimStart('?').Split('&').Select(x=>x.Split('=',2))
            .FirstOrDefault(x=>x.Length==2&&x[0]==key)?[1];
    public static string YouTubeUrl(string url, bool playlist)
    {
        var uri=HttpUri(url);
        if (!uri.IsDefaultPort || !IsYouTubeHost(uri.Host))
            throw new FormatException("Informe uma URL válida do YouTube.");
        if (playlist)
        {
            var id=Query(uri,"list");
            if(!PlaylistId(id))throw new FormatException("A URL não contém uma playlist válida.");
            return "https://www.youtube.com/playlist?list="+id;
        }
        var parts=uri.AbsolutePath.Split('/',StringSplitOptions.RemoveEmptyEntries);
        var video=uri.Host=="youtu.be"&&parts.Length==1?parts[0]:
            uri.AbsolutePath=="/watch"?Query(uri,"v"):
            parts.Length==2&&parts[0] is ("shorts" or "live")?parts[1]:null;
        if(!VideoId(video))throw new FormatException("Informe a URL de um único vídeo do YouTube.");
        return "https://www.youtube.com/watch?v="+video;
    }
    /// <summary>
    /// Classifica pela extensão da URL; sem extensão conhecida usa a dica do manifesto (Content-Type visto
    /// pelo navegador) e, sem dica, devolve Unknown para o download detectar pelo conteúdo.
    /// Páginas (.html ou dica "pagina") vão para o yt-dlp; uma URL sem extensão que responde HTML também.
    /// </summary>
    public static MediaKind Classify(string url, string? tipo = null)
    {
        var uri=HttpUri(url);
        if(IsYouTubeHost(uri.Host))
        { _=YouTubeUrl(url,false); return MediaKind.YouTube; }
        var ext=Path.GetExtension(uri.AbsolutePath);
        if(ext.Equals(".m3u8",StringComparison.OrdinalIgnoreCase))return MediaKind.Hls;
        if(ext.Equals(".mpd",StringComparison.OrdinalIgnoreCase))return MediaKind.Dash;
        if(DirectExtensions.Contains(ext)||OutputFormats.IsAudioSourceExtension(ext))return MediaKind.Direct;
        if(PageExtensions.Contains(ext))return MediaKind.Page;
        return NormalizeHint(tipo) switch {"hls"=>MediaKind.Hls,"dash"=>MediaKind.Dash,"video" or "audio"=>MediaKind.Direct,PageHint=>MediaKind.Page,_=>MediaKind.Unknown};
    }

    /// <summary>Consulta um link do YouTube ou de outro site suportado pelo yt-dlp (só metadados).</summary>
    public static Task<CourseManifest> InspectAsync(string executable,string url,bool playlist,CancellationToken token)
        => IsYouTube(url.Trim()) ? InspectYouTubeAsync(executable,url.Trim(),playlist,token) : InspectPageAsync(executable,url,playlist,token);

    // Only public metadata, no cookies, credentials, config files or playlist downloads.
    public static async Task<CourseManifest> InspectYouTubeAsync(string executable,string url,bool playlist,CancellationToken token)
    {
        var canonical=YouTubeUrl(url,playlist);
        var (json,_)=await DumpJsonAsync(executable,canonical,playlist,token).ConfigureAwait(false);
        if(json==null)throw new IOException("Não foi possível consultar o vídeo ou playlist pública. Confira a URL, permissões e a versão de yt-dlp.");
        return ParseYouTubeMetadata(json,playlist);
    }

    /// <summary>
    /// Páginas de outros sites (Vimeo, Twitch, Dailymotion, páginas com player embutido...): o yt-dlp
    /// identifica o vídeo, ou os vídeos de uma playlist/canal, sem baixar nada.
    /// </summary>
    public static async Task<CourseManifest> InspectPageAsync(string executable,string url,bool playlist,CancellationToken token)
    {
        var page=PageUrl(url);
        var (json,error)=await DumpJsonAsync(executable,page,playlist,token).ConfigureAwait(false);
        if(json==null)throw new IOException(error.Contains("Unsupported URL",StringComparison.OrdinalIgnoreCase)
            ? "O yt-dlp não encontrou vídeo nesta página. Se for um vídeo de curso, use Capturar vídeos pelo navegador, na Biblioteca."
            : error.Contains("DRM",StringComparison.OrdinalIgnoreCase)
                ? "O vídeo desta página é protegido por DRM e não pode ser baixado."
                : "Não foi possível consultar a página. Confira a URL e se o vídeo é público. "+LastLine(error));
        return ParsePageMetadata(json,page,playlist);
    }

    private static string LastLine(string text)
    {
        var line=text.Split('\n',StringSplitOptions.RemoveEmptyEntries|StringSplitOptions.TrimEntries).LastOrDefault()??"";
        return line.Length>200?line[..200]:line;
    }

    private static async Task<(string? Json,string Error)> DumpJsonAsync(string executable,string url,bool playlist,CancellationToken token)
    {
        if(string.IsNullOrWhiteSpace(executable)||!File.Exists(executable))
            throw new FileNotFoundException("yt-dlp não encontrado. Ele é necessário para consultar YouTube e páginas de outros sites.");
        var info=new ProcessStartInfo(executable){UseShellExecute=false,CreateNoWindow=true,
            RedirectStandardOutput=true,RedirectStandardError=true};
        foreach(var arg in new[]{"--ignore-config","--no-plugin-dirs","--skip-download","--dump-single-json",
            "--no-cache-dir","--socket-timeout","20","--retries","1","--flat-playlist",
            playlist?"--yes-playlist":"--no-playlist","--playlist-end",(MaxPlaylistVideos+1).ToString(System.Globalization.CultureInfo.InvariantCulture),"--",url})
            info.ArgumentList.Add(arg);
        using var p=Process.Start(info)??throw new IOException("Não foi possível iniciar yt-dlp.");
        var stdout=p.StandardOutput.ReadToEndAsync();var stderr=p.StandardError.ReadToEndAsync();
        using var registration=token.Register(()=>{try{if(!p.HasExited)p.Kill(true);}catch(InvalidOperationException){}catch(System.ComponentModel.Win32Exception){}});
        await p.WaitForExitAsync().ConfigureAwait(false);
        var json=await stdout.ConfigureAwait(false);var error=await stderr.ConfigureAwait(false);
        token.ThrowIfCancellationRequested();
        return (p.ExitCode==0&&json.TrimStart().StartsWith('{')?json:null,error);
    }

    /// <summary>
    /// Lê o JSON do yt-dlp de uma página. Um vídeo vira uma aula com a própria URL da página; uma playlist
    /// vira uma aula por entrada com URL HTTP(S). Agendadas, privadas e lives dentro de playlists ficam de fora.
    /// </summary>
    public static CourseManifest ParsePageMetadata(string json,string pageUrl,bool playlist)
    {
        using var doc=JsonDocument.Parse(json);
        var root=doc.RootElement;
        static string? Field(JsonElement e,string name)=>e.ValueKind==JsonValueKind.Object&&e.TryGetProperty(name,out var v)&&v.ValueKind==JsonValueKind.String?v.GetString():null;
        static bool Http(string? u)=>Uri.TryCreate(u,UriKind.Absolute,out var x)&&x.Scheme is "http" or "https"&&string.IsNullOrEmpty(x.UserInfo);
        var isList=Field(root,"_type") is "playlist" or "multi_video"&&root.TryGetProperty("entries",out var entries)&&entries.ValueKind==JsonValueKind.Array;
        if(isList&&!playlist)
            throw new FormatException("Este link é uma playlist ou canal. Escolha \"Playlist\" para listar os vídeos.");
        var items=isList?root.GetProperty("entries").EnumerateArray().ToArray():new[]{root};
        var limited=items.Length>MaxPlaylistVideos;
        if(limited)items=items[..MaxPlaylistVideos];
        var seen=new HashSet<string>(StringComparer.Ordinal);
        var lessons=new List<Lesson>();
        foreach(var e in items)
        {
            if(Field(e,"availability") is "private" or "premium_only" or "subscriber_only" or "needs_auth")continue;
            var liveStatus=Field(e,"live_status");
            if(liveStatus=="is_upcoming"||(isList&&liveStatus=="is_live"))continue;
            // Um vídeo único continua sendo baixado pela página informada (o yt-dlp a resolve de novo no download).
            var link=isList?new[]{Field(e,"webpage_url"),Field(e,"url"),Field(e,"original_url")}.FirstOrDefault(Http):pageUrl;
            if(link==null||!seen.Add(link))continue;
            var title=Field(e,"title");
            if(string.IsNullOrWhiteSpace(title))title=$"Vídeo {lessons.Count+1:D3}";
            // Uma entrada do YouTube dentro de outra página vai pelo caminho próprio do YouTube.
            var tipo=IsYouTube(link)?null:PageHint;
            if(tipo==null){try{link=YouTubeUrl(link,false);}catch(FormatException){continue;}}
            lessons.Add(new(lessons.Count+1,title.Trim(),link){Tipo=tipo});
        }
        if(lessons.Count==0)throw new FormatException("Nenhum vídeo disponível na consulta.");
        var name=Field(root,"title");
        if(string.IsNullOrWhiteSpace(name))name=Field(root,"extractor_key")??new Uri(pageUrl).Host;
        return CourseManifest.Validate(new(name.Trim(),null,lessons){ConsultaLimitada=limited});
    }

    /// <summary>Texto de status após a consulta, avisando quando a lista foi cortada no limite.</summary>
    public static string InspectSummary(CourseManifest manifest)
        => manifest.ConsultaLimitada
            ? $"{manifest.Aulas.Count} vídeo(s) encontrado(s) nos primeiros {MaxPlaylistVideos} da playlist (o restante não foi listado). Selecione os desejados."
            : $"{manifest.Aulas.Count} vídeo(s) encontrado(s). Selecione os desejados.";

    public static CourseManifest ParseYouTubeMetadata(string json,bool playlist)
    {
        using var doc=JsonDocument.Parse(json);
        var root=doc.RootElement;
        static string? Field(JsonElement e,string name)=>e.ValueKind==JsonValueKind.Object&&e.TryGetProperty(name,out var v)&&v.ValueKind==JsonValueKind.String?v.GetString():null;
        var items=playlist?root.GetProperty("entries").EnumerateArray().ToArray():new[]{root};
        var limited=items.Length>MaxPlaylistVideos;
        if(limited)items=items[..MaxPlaylistVideos];
        var seen=new HashSet<string>(StringComparer.Ordinal);
        var lessons=new List<Lesson>();
        foreach(var e in items)
        {
            var id=Field(e,"id");var title=Field(e,"title");
            if(!VideoId(id)||string.IsNullOrWhiteSpace(title)||!seen.Add(id!))continue;
            if(Field(e,"availability") is "private" or "premium_only" or "subscriber_only" or "needs_auth")continue;
            // Lives em andamento entram (são gravadas em tempo real, também dentro de playlists); agendadas, não.
            if(Field(e,"live_status")=="is_upcoming")continue;
            if(title is "[Private video]" or "[Deleted video]")continue;
            lessons.Add(new(lessons.Count+1,title,"https://www.youtube.com/watch?v="+id));
        }
        if(lessons.Count==0)throw new FormatException("Nenhum vídeo disponível na consulta.");
        return CourseManifest.Validate(new(Field(root,"title")??"YouTube",null,lessons){ConsultaLimitada=limited});
    }
}
