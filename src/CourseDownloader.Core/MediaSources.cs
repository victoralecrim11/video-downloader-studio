using System.Text.RegularExpressions;
using System.Text.Json;
using System.Diagnostics;

namespace CourseDownloader.Core;

/// <summary>Unknown: a extensão não diz o tipo; o motor é escolhido no download lendo o início da resposta.</summary>
public enum MediaKind { Hls, Dash, Direct, YouTube, Unknown }

public static class MediaSources
{
    private static readonly HashSet<string> DirectExtensions = new(StringComparer.OrdinalIgnoreCase)
        { ".mp4", ".webm", ".mkv", ".mov", ".avi", ".m4v", ".ts", ".mpeg", ".mpg" };
    private static readonly HashSet<string> PageExtensions = new(StringComparer.OrdinalIgnoreCase)
        { ".html", ".htm", ".xhtml" };
    /// <summary>Dicas de tipo aceitas no manifesto (campo "tipo", vindo do Content-Type visto pela extensão).</summary>
    public static string? NormalizeHint(string? tipo)
        => (tipo ?? "").Trim().ToLowerInvariant() is "hls" or "dash" or "video" or "audio" ? tipo!.Trim().ToLowerInvariant() : null;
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
        if (!uri.IsDefaultPort || uri.Host is not ("youtube.com" or "www.youtube.com" or "m.youtube.com" or "youtu.be"))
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
    /// Páginas HTML continuam recusadas.
    /// </summary>
    public static MediaKind Classify(string url, string? tipo = null)
    {
        var uri=HttpUri(url);
        if(uri.Host is "youtube.com" or "www.youtube.com" or "m.youtube.com" or "youtu.be")
        { _=YouTubeUrl(url,false); return MediaKind.YouTube; }
        var ext=Path.GetExtension(uri.AbsolutePath);
        if(ext.Equals(".m3u8",StringComparison.OrdinalIgnoreCase))return MediaKind.Hls;
        if(ext.Equals(".mpd",StringComparison.OrdinalIgnoreCase))return MediaKind.Dash;
        if(DirectExtensions.Contains(ext)||OutputFormats.IsAudioSourceExtension(ext))return MediaKind.Direct;
        if(PageExtensions.Contains(ext))
            throw new FormatException("Use HLS (.m3u8), DASH (.mpd), arquivo de vídeo ou áudio HTTP(S) ou URL de um vídeo do YouTube.");
        return NormalizeHint(tipo) switch {"hls"=>MediaKind.Hls,"dash"=>MediaKind.Dash,"video" or "audio"=>MediaKind.Direct,_=>MediaKind.Unknown};
    }

    // Only public metadata, no cookies, credentials, config files or playlist downloads.
    public static async Task<CourseManifest> InspectYouTubeAsync(string executable,string url,bool playlist,CancellationToken token)
    {
        var canonical=YouTubeUrl(url,playlist);
        var info=new ProcessStartInfo(executable){UseShellExecute=false,CreateNoWindow=true,
            RedirectStandardOutput=true,RedirectStandardError=true};
        foreach(var arg in new[]{"--ignore-config","--no-plugin-dirs","--skip-download","--dump-single-json",
            "--no-cache-dir","--socket-timeout","20","--retries","1","--flat-playlist",
            playlist?"--yes-playlist":"--no-playlist","--playlist-end","501","--",canonical})
            info.ArgumentList.Add(arg);
        using var p=Process.Start(info)??throw new IOException("Não foi possível iniciar yt-dlp.");
        var stdout=p.StandardOutput.ReadToEndAsync();var stderr=p.StandardError.ReadToEndAsync();
        using var registration=token.Register(()=>{try{if(!p.HasExited)p.Kill(true);}catch(InvalidOperationException){}catch(System.ComponentModel.Win32Exception){}});
        await p.WaitForExitAsync().ConfigureAwait(false);
        var json=await stdout.ConfigureAwait(false);await stderr.ConfigureAwait(false);
        token.ThrowIfCancellationRequested();
        if(p.ExitCode!=0)throw new IOException("Não foi possível consultar o vídeo ou playlist pública. Confira a URL, permissões e a versão de yt-dlp.");
        return ParseYouTubeMetadata(json,playlist);
    }

    public static CourseManifest ParseYouTubeMetadata(string json,bool playlist)
    {
        using var doc=JsonDocument.Parse(json);
        var root=doc.RootElement;
        static string? Field(JsonElement e,string name)=>e.ValueKind==JsonValueKind.Object&&e.TryGetProperty(name,out var v)&&v.ValueKind==JsonValueKind.String?v.GetString():null;
        var items=playlist?root.GetProperty("entries").EnumerateArray().ToArray():new[]{root};
        if(items.Length>500)throw new FormatException("A consulta suporta até 500 vídeos por playlist.");
        var seen=new HashSet<string>(StringComparer.Ordinal);
        var lessons=new List<Lesson>();
        foreach(var e in items)
        {
            var id=Field(e,"id");var title=Field(e,"title");
            if(!VideoId(id)||string.IsNullOrWhiteSpace(title)||!seen.Add(id!))continue;
            if(Field(e,"availability") is "private" or "premium_only" or "subscriber_only" or "needs_auth")continue;
            // Lives em andamento entram só na consulta de um vídeo (gravação em tempo real); em playlists e agendadas, não.
            var liveStatus=Field(e,"live_status");
            if(liveStatus=="is_upcoming"||(playlist&&liveStatus=="is_live"))continue;
            if(title is "[Private video]" or "[Deleted video]")continue;
            lessons.Add(new(lessons.Count+1,title,"https://www.youtube.com/watch?v="+id));
        }
        if(lessons.Count==0)throw new FormatException("Nenhum vídeo disponível na consulta.");
        return CourseManifest.Validate(new(Field(root,"title")??"YouTube",null,lessons));
    }
}
