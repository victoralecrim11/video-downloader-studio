using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;
using System.Runtime.InteropServices;

namespace CourseDownloader.Core;

public sealed record StudioUpdate(Version Version,string AssetName,Uri DownloadUrl,string Sha256,long Size);
public enum ReleaseCheckState { NoPublishedRelease, NoCompatibleUpdate, Available, RateLimited, AccessDenied, ServiceUnavailable, NetworkError, TimedOut, InvalidResponse }
public sealed record ReleaseCheckResult(ReleaseCheckState State,StudioUpdate? Update=null,DateTimeOffset? RetryAt=null)
{
    public string Message(Version installed)=>State switch
    {
        ReleaseCheckState.NoPublishedRelease=>$"Versão {installed.ToString(3)}. Nenhuma release oficial disponível no GitHub.",
        ReleaseCheckState.NoCompatibleUpdate=>$"Versão {installed.ToString(3)}. Nenhuma versão estável mais recente com pacote compatível.",
        ReleaseCheckState.Available when Update!=null=>$"Nova versão {Update.Version} disponível ({Update.Size/1048576d:0.#} MiB). Você está na {installed.ToString(3)}.",
        ReleaseCheckState.RateLimited=>RetryAt is { } retry?$"Limite de consultas do GitHub atingido. Tente novamente após {retry.ToLocalTime():dd/MM HH:mm}.":"Limite de consultas do GitHub atingido. Tente novamente mais tarde.",
        ReleaseCheckState.AccessDenied=>"A API do GitHub recusou o acesso. Confira permissões ou restrições da rede.",
        ReleaseCheckState.ServiceUnavailable=>"O serviço de atualizações do GitHub está temporariamente indisponível.",
        ReleaseCheckState.NetworkError=>"Não foi possível conectar à API do GitHub. Confira a conexão.",
        ReleaseCheckState.TimedOut=>"O GitHub não respondeu no prazo. Tente novamente mais tarde.",
        _=>"A resposta de atualização não pôde ser validada. Nenhum pacote será baixado."
    };
}
public enum LinuxPackageManager { Pacman, Apt, Dnf, Rpm }
public static class ReleaseUpdater
{
    public const string Repository="victoralecrim11/video-downloader-studio";
    public const string ReleasesPage="https://github.com/"+Repository+"/releases";
    public const string LegacyRepository="victoralecrim11/course-downloader-studio";
    public const string LegacyReleasesPage="https://github.com/"+LegacyRepository+"/releases";
    // The GitHub repository ID survives a rename and cannot be reassigned to a new repository.
    internal const string ReleaseApi="https://api.github.com/repositories/1489882924/releases/latest";
    // Public download address of the checksum file every release publishes. It redirects to the
    // tag of the latest stable release and is not subject to the REST API quota (60/h per IP).
    internal const string SumsName="SHA256SUMS.txt";
    internal const string LatestSums=ReleasesPage+"/latest/download/"+SumsName;
    private static readonly TimeSpan DirectTimeout=TimeSpan.FromSeconds(12);
    private static bool TrustedDownloadUrl(string? url,string tag,string assetName)=>
        url==ReleasesPage+"/download/"+tag+"/"+assetName||url==LegacyReleasesPage+"/download/"+tag+"/"+assetName;
    private static readonly string[] AssetSuffixes=["win-x64-single.exe","win-x64-multi.zip","linux-x64-single","linux-x64.pkg.tar.zst","linux-amd64.deb","linux-x64.tar.gz","linux-x64.AppImage"];
    public static string CanonicalAsset(string asset)
    {
        const string legacy="CourseDownloaderStudio-";
        return asset.StartsWith(legacy,StringComparison.Ordinal)&&AssetSuffixes.Contains(asset[legacy.Length..],StringComparer.Ordinal)
            ?"video-downloader-studio-"+asset[legacy.Length..]:asset;
    }
    public static bool SameFormat(string? left,string right)=>left!=null&&CanonicalAsset(left)==CanonicalAsset(right);
    private const long MaxBytes=1024L*1024*1024;
    public static string? CurrentAsset()
    {
        if(RuntimeInformation.ProcessArchitecture!=Architecture.X64)return null;
        if(OperatingSystem.IsWindows())return File.Exists(Path.Combine(AppContext.BaseDirectory,"CourseDownloaderStudio.dll"))?
            "video-downloader-studio-win-x64-multi.zip":"video-downloader-studio-win-x64-single.exe";
        if(!OperatingSystem.IsLinux())return null;
        if(!string.IsNullOrEmpty(Environment.GetEnvironmentVariable("APPIMAGE")))return "video-downloader-studio-linux-x64.AppImage";
        if(AppContext.BaseDirectory.StartsWith("/opt/course-downloader-studio/",StringComparison.Ordinal))
        {
            if(File.Exists("/etc/arch-release"))return "video-downloader-studio-linux-x64.pkg.tar.zst";
            if(File.Exists("/etc/debian_version"))return "video-downloader-studio-linux-amd64.deb";
            return null;
        }
        return string.IsNullOrEmpty(System.Reflection.Assembly.GetEntryAssembly()?.Location) ? "video-downloader-studio-linux-x64-single" : "video-downloader-studio-linux-x64.tar.gz";
    }
    /// <summary>Formato instalado pelo gerenciador de pacotes em /opt (null no portátil, Windows ou AppImage).</summary>
    public static LinuxPackageManager? InstalledPackageManager()
    {
        if(!OperatingSystem.IsLinux()||!string.IsNullOrEmpty(Environment.GetEnvironmentVariable("APPIMAGE"))||
            !AppContext.BaseDirectory.StartsWith("/opt/course-downloader-studio/",StringComparison.Ordinal))return null;
        return DetectPackageManager(File.Exists);
    }
    internal static LinuxPackageManager? DetectPackageManager(Func<string,bool> exists)=>
        exists("/etc/arch-release")?LinuxPackageManager.Pacman:
        exists("/etc/debian_version")?LinuxPackageManager.Apt:
        exists("/usr/bin/dnf")||exists("/usr/bin/dnf5")||exists("/etc/fedora-release")?LinuxPackageManager.Dnf:
        exists("/usr/bin/rpm")?LinuxPackageManager.Rpm:null;
    /// <summary>Comando de terminal que atualiza a instalação nativa pelo repositório assinado.</summary>
    public static string TerminalUpdateCommand(LinuxPackageManager manager)=>manager switch
    {
        LinuxPackageManager.Pacman=>"sudo pacman -Syu",
        LinuxPackageManager.Apt=>"sudo apt update && sudo apt full-upgrade",
        LinuxPackageManager.Dnf=>"sudo dnf upgrade --refresh video-downloader-studio",
        _=>"use o gerenciador de pacotes RPM da sua distribuição (o repositório assinado oficial cobre Fedora)"
    };
    private static HttpClient Client(bool followRedirects=true)
    {
        var client=new HttpClient(new HttpClientHandler{AllowAutoRedirect=followRedirects}){Timeout=TimeSpan.FromMinutes(10)};
        client.DefaultRequestHeaders.UserAgent.ParseAdd("CourseDownloaderStudio/1.1");
        return client;
    }
    public static StudioUpdate? ParseRelease(string json,Version current,string assetName)
    {
        using var doc=JsonDocument.Parse(json);var root=doc.RootElement;
        if(root.GetProperty("draft").GetBoolean()||root.GetProperty("prerelease").GetBoolean())return null;
        var tag=root.GetProperty("tag_name").GetString()??"";
        if(!tag.StartsWith("v",StringComparison.Ordinal)||!Version.TryParse(tag[1..],out var version)
            ||version.Build<0||version.Revision>=0||tag!="v"+version||version<=current)return null;
        // Prefer canonical assets; legacy names remain valid for older releases.
        var candidates=root.GetProperty("assets").EnumerateArray().Where(a=>a.GetProperty("name").GetString() is string n&&SameFormat(n,assetName))
            .OrderByDescending(a=>a.GetProperty("name").GetString()==CanonicalAsset(assetName));
        foreach(var asset in candidates)
        {
            var actualName=asset.GetProperty("name").GetString()!;
            if(asset.GetProperty("state").GetString()!="uploaded")throw new IOException("Pacote não publicado completamente.");
            var expected=asset.GetProperty("browser_download_url").GetString();
            if(!TrustedDownloadUrl(expected,tag,actualName))
                throw new IOException("Endereço de atualização inesperado.");
            var digest=asset.GetProperty("digest").GetString()??"";
            if(!digest.StartsWith("sha256:",StringComparison.Ordinal)||digest.Length!=71||!digest[7..].All(Uri.IsHexDigit))
                throw new IOException("Atualização sem SHA-256 verificável.");
            var size=asset.GetProperty("size").GetInt64();
            if(size<=0||size>MaxBytes)throw new IOException("Tamanho de atualização inválido.");
            return new(version,actualName,new Uri(expected!),digest[7..],size);
        }
        return null;
    }
    // Do not retry a quota failure on startup or on repeated button clicks.
    private static long retryAfterUnix;
    public static async Task<ReleaseCheckResult> CheckAsync(Version current,string assetName,CancellationToken token)
    {
        using var client=Client();
        using(var redirects=Client(followRedirects:false))
            if(await CheckDirectAsync(current,assetName,token,redirects,client) is { } direct)return direct;
        // The REST API is only a fallback (first release, repository rename, incomplete release).
        if(token.IsCancellationRequested)return new(ReleaseCheckState.TimedOut);
        var now=DateTimeOffset.UtcNow;
        var until=Interlocked.Read(ref retryAfterUnix);
        if(until>now.ToUnixTimeSeconds())return new(ReleaseCheckState.RateLimited,RetryAt:DateTimeOffset.FromUnixTimeSeconds(until));
        var result=await CheckAsync(current,assetName,token,client);
        if(result.State==ReleaseCheckState.RateLimited&&result.RetryAt is { } retry)
            Interlocked.Exchange(ref retryAfterUnix,retry.ToUnixTimeSeconds());
        return result;
    }
    /// <summary>Versão da release a partir do redirecionamento oficial (null se o endereço não for o esperado).</summary>
    internal static Version? VersionFromRedirect(Uri? location)
    {
        const string prefix=ReleasesPage+"/download/v",suffix="/"+SumsName;
        if(location is not { IsAbsoluteUri:true })return null;
        var url=location.AbsoluteUri;
        if(!url.StartsWith(prefix,StringComparison.Ordinal)||!url.EndsWith(suffix,StringComparison.Ordinal)||url.Length<=prefix.Length+suffix.Length)return null;
        var text=url[prefix.Length..^suffix.Length];
        return Version.TryParse(text,out var version)&&version.Build>=0&&version.Revision<0&&text==version.ToString()?version:null;
    }
    /// <summary>Asset do mesmo formato e seu SHA-256 na lista publicada pela release; prefere o nome atual.</summary>
    internal static (string Name,string Sha256)? FindChecksum(string sums,string assetName)
    {
        (string Name,string Sha256)? legacy=null;
        foreach(var raw in sums.Split('\n'))
        {
            var line=raw.TrimEnd('\r');
            if(line.Length<67||line[64]!=' '||line[65] is not (' ' or '*')||!line[..64].All(Uri.IsHexDigit))continue;
            var name=line[66..];
            if(!SameFormat(name,assetName))continue;
            if(name==CanonicalAsset(assetName))return (name,line[..64]);
            legacy??=(name,line[..64]);
        }
        return legacy;
    }
    // Returns null whenever this path cannot give a definite answer, so the caller can use the API.
    internal static async Task<ReleaseCheckResult?> CheckDirectAsync(Version current,string assetName,CancellationToken token,HttpClient redirects,HttpClient client)
    {
        using var limit=CancellationTokenSource.CreateLinkedTokenSource(token);
        limit.CancelAfter(DirectTimeout);
        try
        {
            Version? version;
            using(var latest=await redirects.GetAsync(LatestSums,HttpCompletionOption.ResponseHeadersRead,limit.Token))
                version=(int)latest.StatusCode is >=300 and <400?VersionFromRedirect(latest.Headers.Location):null;
            if(version==null)return null;
            if(version<=new Version(current.Major,current.Minor,Math.Max(0,current.Build)))return new(ReleaseCheckState.NoCompatibleUpdate);
            // Pinned to the tag found above: a release published meanwhile cannot mix version and hashes.
            var folder=ReleasesPage+"/download/v"+version+"/";
            if(FindChecksum(await client.GetStringAsync(folder+SumsName,limit.Token),assetName) is not { } asset)
                return new(ReleaseCheckState.NoCompatibleUpdate);
            var url=new Uri(folder+asset.Name);
            using var package=await client.GetAsync(url,HttpCompletionOption.ResponseHeadersRead,limit.Token);
            if(!package.IsSuccessStatusCode||package.Content.Headers.ContentLength is not long size)return null;
            var update=new StudioUpdate(version,asset.Name,url,asset.Sha256.ToLowerInvariant(),size);
            Validate(update);
            return new(ReleaseCheckState.Available,update);
        }
        catch(Exception ex) when(ex is OperationCanceledException or HttpRequestException or IOException or InvalidOperationException){return null;}
    }
    internal static async Task<ReleaseCheckResult> CheckAsync(Version current,string assetName,CancellationToken token,HttpClient client)
    {
        try
        {
            using var response=await client.GetAsync(ReleaseApi,token);
            if(response.StatusCode==HttpStatusCode.NotFound)return new(ReleaseCheckState.NoPublishedRelease);
            if(response.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.TooManyRequests)
            {
                bool exhausted=response.Headers.TryGetValues("X-RateLimit-Remaining",out var remaining)&&remaining.Contains("0");
                var retry=response.Headers.RetryAfter;
                if(response.StatusCode==HttpStatusCode.TooManyRequests||exhausted||retry!=null)
                {
                    var now=DateTimeOffset.UtcNow;
                    var until=retry?.Date??(retry?.Delta is { } delta?now+delta:now.AddMinutes(1));
                    if(exhausted&&response.Headers.TryGetValues("X-RateLimit-Reset",out var resets)&&
                        long.TryParse(resets.FirstOrDefault(),out var epoch)&&epoch>0&&epoch<=253402300799)
                    {
                        var reset=DateTimeOffset.FromUnixTimeSeconds(epoch);
                        if(reset>until)until=reset;
                    }
                    if(until<=now)until=now.AddMinutes(1);
                    return new(ReleaseCheckState.RateLimited,RetryAt:until);
                }
                return new(ReleaseCheckState.AccessDenied);
            }
            if(response.StatusCode==HttpStatusCode.Unauthorized)return new(ReleaseCheckState.AccessDenied);
            if(!response.IsSuccessStatusCode)return new(ReleaseCheckState.ServiceUnavailable);
            var update=ParseRelease(await response.Content.ReadAsStringAsync(token),
                new Version(current.Major,current.Minor,Math.Max(0,current.Build)),assetName);
            return update==null?new(ReleaseCheckState.NoCompatibleUpdate):new(ReleaseCheckState.Available,update);
        }
        catch(OperationCanceledException){return new(ReleaseCheckState.TimedOut);}
        catch(HttpRequestException){return new(ReleaseCheckState.NetworkError);}
        catch(Exception ex) when(ex is JsonException or IOException or InvalidOperationException or KeyNotFoundException or FormatException or OverflowException)
        {return new(ReleaseCheckState.InvalidResponse);}
    }
    public static async Task<string> DownloadAsync(StudioUpdate update,string directory,IProgress<double>? progress,CancellationToken token)
    {
        using var client=Client();
        return await DownloadAsync(update,directory,progress,token,client);
    }
    internal static void Validate(StudioUpdate update)
    {
        if(string.IsNullOrWhiteSpace(update.AssetName)||Path.GetFileName(update.AssetName)!=update.AssetName||
           update.AssetName.IndexOfAny(['/', '\\', ':'])>=0||update.AssetName is "." or ".."||
           update.Version.Build<0||update.Version.Revision>=0||update.Size<=0||update.Size>MaxBytes||
           update.Sha256.Length!=64||!update.Sha256.All(Uri.IsHexDigit)||
           !TrustedDownloadUrl(update.DownloadUrl.AbsoluteUri,"v"+update.Version,update.AssetName))
            throw new IOException("Pacote inválido.");
    }
    // Managed downloads use a dedicated per-user location, never the install directory.
    public static string AutomaticDownloadRoot()
    {
        var basePath=OperatingSystem.IsLinux()
            ? Environment.GetEnvironmentVariable("XDG_CACHE_HOME")
            : Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if(string.IsNullOrWhiteSpace(basePath)||!Path.IsPathFullyQualified(basePath))
            basePath=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),OperatingSystem.IsLinux()?".cache":"AppData/Local");
        var root=Path.Combine(basePath,"course-downloader-studio","updates");
        Directory.CreateDirectory(root);
        if(File.GetAttributes(root).HasFlag(FileAttributes.ReparsePoint))
            throw new IOException("A pasta de atualizações não pode ser um link.");
        return root;
    }
    // Only remove known, obsolete installer files in the dedicated automatic cache.
    // Do not delete user-selected archives, portable installs, backups or shared dependencies.
    public static void PruneOldCachedPackages(string root,Version installed)
    {
        if(!Path.IsPathFullyQualified(root)||!Directory.Exists(root)||File.GetAttributes(root).HasFlag(FileAttributes.ReparsePoint))return;
        var current=new Version(installed.Major,installed.Minor,Math.Max(0,installed.Build));
        const string prefix="CourseDownloaderStudio-v";
        string[] names=AssetSuffixes.Where(x=>x is not ("win-x64-multi.zip" or "linux-x64.tar.gz"))
            .SelectMany(x=>new[]{"video-downloader-studio-"+x,"CourseDownloaderStudio-"+x}).ToArray();
        foreach(var folder in Directory.EnumerateDirectories(root,prefix+"*"))
        {
            var name=Path.GetFileName(folder);
            if(!Version.TryParse(name[prefix.Length..],out var version)||version.Build<0||version.Revision>=0||
                name!=prefix+version||version>=current||File.GetAttributes(folder).HasFlag(FileAttributes.ReparsePoint))continue;
            foreach(var asset in names)
            {
                var file=Path.Combine(folder,asset);
                if(File.Exists(file)&&!File.GetAttributes(file).HasFlag(FileAttributes.ReparsePoint))File.Delete(file);
            }
            if(!Directory.EnumerateFileSystemEntries(folder).Any())Directory.Delete(folder);
        }
    }
    public static void PruneAutomaticCache(Version installed)
    {
        try{PruneOldCachedPackages(AutomaticDownloadRoot(),installed);}
        catch(IOException){}catch(UnauthorizedAccessException){}
    }
    public static async Task<(string Path,bool Reused)> StageAsync(StudioUpdate update,string root,IProgress<double>? progress,CancellationToken token,HttpClient? client=null)
    {
        Validate(update);
        token.ThrowIfCancellationRequested();
        if(!Path.IsPathFullyQualified(root)||!Directory.Exists(root)||File.GetAttributes(root).HasFlag(FileAttributes.ReparsePoint))
            throw new IOException("Escolha uma pasta absoluta existente, sem links.");
        var folder=Path.Combine(root,"CourseDownloaderStudio-v"+update.Version);
        Directory.CreateDirectory(folder);
        if(File.GetAttributes(folder).HasFlag(FileAttributes.ReparsePoint))throw new IOException("A pasta da atualização não pode ser um link.");
        var path=Path.Combine(folder,update.AssetName);
        if(File.Exists(path))
        {
            if(File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint))throw new IOException("Pacote existente não pode ser um link.");
            await UpdateInstaller.VerifyFileAsync(update,path,token);
            progress?.Report(100);
            return (path,true);
        }
        return (client==null?await DownloadAsync(update,folder,progress,token):await DownloadAsync(update,folder,progress,token,client),false);
    }
    // The caller supplies a folder chosen by the user; no automatic execution or overwrite.
    public static async Task<string> DownloadAsync(StudioUpdate update,string directory,IProgress<double>? progress,CancellationToken token,HttpClient client)
    {
        Validate(update);
        var target=Path.Combine(directory,update.AssetName);
        if(File.Exists(target))throw new IOException("O arquivo já existe. Escolha outra pasta ou remova a cópia antiga.");
        var temp=Path.Combine(directory,".studio-update-"+Guid.NewGuid().ToString("N")+".part");
        try
        {
            using var response=await client.GetAsync(update.DownloadUrl,HttpCompletionOption.ResponseHeadersRead,token);
            response.EnsureSuccessStatusCode();
            if(response.Content.Headers.ContentLength is long length&&length!=update.Size)throw new IOException("Tamanho divergente.");
            await using(var input=await response.Content.ReadAsStreamAsync(token))
            await using(var output=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None,81920,true))
            using(var hash=IncrementalHash.CreateHash(HashAlgorithmName.SHA256))
            {
                var buffer=new byte[81920];long received=0;int count;
                while((count=await input.ReadAsync(buffer,token))>0)
                {
                    received+=count;if(received>update.Size)throw new IOException("Pacote maior que o declarado.");
                    hash.AppendData(buffer,0,count);await output.WriteAsync(buffer.AsMemory(0,count),token);
                    progress?.Report(100d*received/update.Size);
                }
                if(received!=update.Size||!string.Equals(Convert.ToHexString(hash.GetHashAndReset()),update.Sha256,StringComparison.OrdinalIgnoreCase))
                    throw new IOException("Integridade da atualização não confirmada (SHA-256/tamanho).");
                await output.FlushAsync(token);
            }
            token.ThrowIfCancellationRequested();File.Move(temp,target,false);return target;
        }
        finally{if(File.Exists(temp))File.Delete(temp);}
    }
}
