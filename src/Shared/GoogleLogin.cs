using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Google.Apis.Auth.OAuth2;
using Google.Apis.Auth.OAuth2.Responses;
using Google.Apis.Http;
using Google.Apis.Services;
using Google.Apis.Upload;
using Google.Apis.YouTube.v3;
using Google.Apis.YouTube.v3.Data;
using CourseDownloader.Core;

namespace CourseDownloader.Shared;

// Keep the SDK's loopback receiver, state verification and PKCE unchanged.
internal static class GoogleLogin
{
    internal static readonly string[] Browsers=["Navegador padrão","Google Chrome","Microsoft Edge","Firefox"];
    internal static string Prompt(bool renew)=>renew?"select_account consent":"select_account";
    internal static TimeSpan Timeout=>TimeSpan.FromMinutes(15);
    internal static bool IsGoogleAuthorizationUrl(string url)=>
        Uri.TryCreate(url,UriKind.Absolute,out var uri)&&uri.Scheme==Uri.UriSchemeHttps&&
        uri.Host=="accounts.google.com"&&uri.IsDefaultPort&&string.IsNullOrEmpty(uri.UserInfo);
    internal static string? FindBrowser(int index)
    {
        if(index==0)return null;
        string[] candidates;
        if(OperatingSystem.IsWindows())
        {
            var relative=index switch {1=>@"Google\Chrome\Application\chrome.exe",2=>@"Microsoft\Edge\Application\msedge.exe",3=>@"Mozilla Firefox\firefox.exe",_=>throw new BrowserLaunchException()};
            candidates=new[]{Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData)}
                .Where(p=>Path.IsPathFullyQualified(p)).Select(p=>Path.Combine(p,relative)).ToArray();
        }
        else candidates=index switch {
            1=>["/usr/bin/google-chrome-stable","/usr/bin/google-chrome","/opt/google/chrome/google-chrome"],
            2=>["/usr/bin/microsoft-edge-stable","/usr/bin/microsoft-edge"],
            3=>["/usr/bin/firefox","/usr/bin/firefox-esr"],
            _=>throw new BrowserLaunchException()};
        if(!OperatingSystem.IsWindows())
        {
            // Navegador instalado pelo Flatpak, para o sistema todo ou só para o usuário.
            var app=index switch {1=>"com.google.Chrome",2=>"com.microsoft.Edge",_=>"org.mozilla.firefox"};
            candidates=[..candidates,"/var/lib/flatpak/exports/bin/"+app,
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),".local/share/flatpak/exports/bin",app)];
        }
        return candidates.FirstOrDefault(File.Exists)??throw new BrowserLaunchException();
    }
    private sealed class FixedFactory(HttpMessageHandler network) : HttpClientFactory
    {
        protected override HttpMessageHandler CreateHandler(CreateHttpClientArgs args)=>network;
    }
    // null mantém a rede padrão do SDK.
    internal static IHttpClientFactory? Network(HttpMessageHandler? network)=>network==null?null:new FixedFactory(network);
    internal static string Explain(Exception ex)=>ex switch
    {
        BrowserLaunchException=>"Não foi possível abrir o navegador escolhido. Selecione o navegador padrão ou um navegador instalado.",
        TokenResponseException t when t.Error?.Error=="access_denied"=>"Autorização recusada no Google. Confira a conta e conclua a verificação de identidade no navegador.",
        TokenResponseException t when t.Error?.Error=="invalid_grant"=>"Autorização expirada ou revogada. Use Renovar permissões e confirme a identidade no Google.",
        TokenResponseException t when t.Error?.Error is "invalid_client" or "unauthorized_client"=>"Cliente OAuth inválido ou não autorizado. Confira o cliente Desktop e os usuários de teste no Google Cloud.",
        TokenResponseException=>"O Google não concluiu a autorização. Confira a conta, permissões e mensagens no navegador.",
        System.Net.Http.HttpRequestException=>"Não foi possível comunicar com o Google. Confira a conexão e tente novamente.",
        _=>"Não foi possível conectar ou salvar a sessão. Confira o navegador, a conta, o cliente OAuth e o armazenamento protegido."
    };
    internal static void VerifyPolicy()
    {
        if(Prompt(false)!="select_account"||Prompt(true)!="select_account consent"||Timeout.TotalMinutes!=15||
            FindBrowser(0)!=null||!IsGoogleAuthorizationUrl("https://accounts.google.com/o/oauth2/v2/auth")||
            IsGoogleAuthorizationUrl("https://accounts.google.com.example.org/o/oauth2/v2/auth")||
            IsGoogleAuthorizationUrl("http://accounts.google.com/o/oauth2/v2/auth"))
            throw new InvalidOperationException("Google login policy regression.");
    }
}
// Servidor do autoteste: o token de acesso é o próprio ID do canal e a renovação é sempre recusada.
internal sealed class SyntheticYouTube : HttpMessageHandler
{
    internal string LongUploads="longUploadsUnspecified";
    // Playlists criadas pelo teste; as próximas HiddenReads consultas ainda não as encontram, como no YouTube.
    internal readonly List<(string Id,string Channel,string Title,string Privacy)> Created=[];
    internal readonly List<(string Playlist,string Video)> Items=[];
    internal int HiddenReads;
    // Falha ao criar playlist: "offline" perde a conexão; outro valor é o motivo da recusa.
    internal string? CreateFailure;
    private int inserted;
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken token)
    {
        var path=request.RequestUri!.AbsolutePath;var channel=request.Headers.Authorization?.Parameter;
        if(path.EndsWith("/playlistItems")||path.EndsWith("/playlists")&&(request.Method==HttpMethod.Post||request.RequestUri.Query.Contains("id=")))
            return Playlists(request,path.EndsWith("/playlistItems"),channel??"",token);
        var (code,json)=path.EndsWith("/token")?(400,"""{"error":"invalid_grant"}"""):
            path.EndsWith("/channels")?(200,"{\"items\":["+string.Join(",",Channels(request.RequestUri,channel).Select(id=>$$$"""{"id":"{{{id}}}","snippet":{"title":"Title {{{id}}}","customUrl":"@handle-{{{id}}}"},"status":{"longUploadsStatus":"{{{LongUploads}}}"}}"""))+"]}"):
            path.EndsWith("/playlists")?(200,"{\"items\":["+string.Join(",",new[]{"private","unlisted","public"}.Select(p=>$$$"""{"id":"{{{channel}}}-{{{p}}}","snippet":{"title":"{{{p}}}","channelId":"{{{channel}}}"},"status":{"privacyStatus":"{{{p}}}"}}"""))+"]}"):
            (404,"{}");
        return Task.FromResult(new HttpResponseMessage((System.Net.HttpStatusCode)code){RequestMessage=request,Content=new StringContent(json,System.Text.Encoding.UTF8,"application/json")});
    }
    private async Task<HttpResponseMessage> Playlists(HttpRequestMessage request,bool items,string channel,CancellationToken token)
    {
        HttpResponseMessage Reply(int code,object body)=>new((System.Net.HttpStatusCode)code){RequestMessage=request,Content=new StringContent(System.Text.Json.JsonSerializer.Serialize(body),System.Text.Encoding.UTF8,"application/json")};
        object Playlist((string Id,string Channel,string Title,string Privacy) p)=>new{id=p.Id,snippet=new{title=p.Title,channelId=p.Channel},status=new{privacyStatus=p.Privacy}};
        var post=request.Method==HttpMethod.Post;
        System.Text.Json.JsonElement snippet=default,status=default;
        if(post)
        {
            // O SDK do Google compacta o corpo do pedido.
            await using var raw=await request.Content!.ReadAsStreamAsync(token);
            await using var body=request.Content.Headers.ContentEncoding.Contains("gzip")?new System.IO.Compression.GZipStream(raw,System.IO.Compression.CompressionMode.Decompress):raw;
            using var json=await System.Text.Json.JsonDocument.ParseAsync(body,cancellationToken:token);
            snippet=json.RootElement.GetProperty("snippet").Clone();
            if(json.RootElement.TryGetProperty("status",out var found))status=found.Clone();
        }
        if(post&&!items)
        {
            if(CreateFailure=="offline")throw new HttpRequestException("offline");
            if(CreateFailure!=null)return Reply(403,new{error=new{code=403,message="refused",errors=new[]{new{reason=CreateFailure,message="refused"}}}});
            var made=($"new-{++inserted}",channel,snippet.GetProperty("title").GetString()!,status.GetProperty("privacyStatus").GetString()!);
            Created.Add(made);return Reply(200,Playlist(made));
        }
        string? Query(string name)=>request.RequestUri!.Query.TrimStart('?').Split('&').Where(p=>p.StartsWith(name+"=")).Select(p=>Uri.UnescapeDataString(p[(name.Length+1)..])).FirstOrDefault();
        var id=post?snippet.GetProperty("playlistId").GetString():Query(items?"playlistId":"id");
        var visible=Created.Where(p=>p.Id==id).ToList();
        if(visible.Count>0&&HiddenReads>0){HiddenReads--;visible.Clear();}
        if(!items)return Reply(200,new{items=visible.Select(Playlist)});
        if(visible.Count==0)return Reply(404,new{error=new{code=404,message="missing",errors=new[]{new{reason="playlistNotFound",message="missing"}}}});
        if(post)Items.Add((id!,snippet.GetProperty("resourceId").GetProperty("videoId").GetString()!));
        return Reply(200,post?new{id="item"}:new{items=Items.Where(i=>i.Playlist==id&&i.Video==Query("videoId")).Select(i=>new{id="item",snippet=new{playlistId=i.Playlist,resourceId=new{videoId=i.Video}}})});
    }
    // Com mine=true responde o canal do token; com id, os canais pedidos.
    private static IEnumerable<string> Channels(Uri uri,string? own)
    {
        var ids=uri.Query.TrimStart('?').Split('&').Where(p=>p.StartsWith("id=")).SelectMany(p=>Uri.UnescapeDataString(p[3..]).Split(',')).ToList();
        return ids.Count>0?ids:[own??""];
    }
}
internal sealed class BrowserLaunchException : Exception { }
internal sealed class StudioCodeReceiver(string? executable) : LocalServerCodeReceiver
{
    protected override bool OpenBrowser(string url)
    {
        if(!GoogleLogin.IsGoogleAuthorizationUrl(url))throw new BrowserLaunchException();
        try
        {
            if(executable==null)
            {
                if(!base.OpenBrowser(url))throw new BrowserLaunchException();
                return true;
            }
            var info=new ProcessStartInfo(executable){UseShellExecute=false};
            info.ArgumentList.Add(url);
            using var process=Process.Start(info);
            return process!=null?true:throw new BrowserLaunchException();
        }
        catch{throw new BrowserLaunchException();}
    }
}

// Envio de um vídeo com blocos grandes, progresso contínuo e retomada quando a rede cai.
// Fica neste arquivo porque ele já é compartilhado pelos dois projetos.
internal static class YouTubeUploader
{
    internal sealed record Outcome(IUploadProgress Progress,string? VideoId);
    private sealed class MeteredFactory(Action<long> sent,HttpMessageHandler? network,Func<CancellationToken>? route) : HttpClientFactory
    {
        protected override HttpMessageHandler CreateHandler(CreateHttpClientArgs args)=>
            new UploadMeterHandler(network??base.CreateHandler(args),sent,UploadTransfer.Idle,route);
    }
    // Cada vídeo usa o próprio serviço, e portanto a própria conexão e o próprio progresso.
    internal static async Task<Outcome> SendAsync(IConfigurableHttpClientInitializer? credential,Video video,Stream file,
        Action<long> sent,Action<string> notice,CancellationToken token,HttpMessageHandler? network=null,int chunkSize=UploadTransfer.ChunkSize,Func<int,TimeSpan?>? pause=null,Func<CancellationToken>? route=null)
    {
        var settings=new BaseClientService.Initializer{HttpClientInitializer=credential,ApplicationName="Video Downloader Studio",HttpClientFactory=new MeteredFactory(sent,network,route)};
        using var service=new YouTubeService(settings);
        service.HttpClient.Timeout=Timeout.InfiniteTimeSpan;
        var request=service.Videos.Insert(video,"snippet,status",file,"video/mp4");
        request.ChunkSize=chunkSize;
        var result=await request.UploadAsync(token);
        int failures=0;long confirmed=result.BytesSent;
        // A retomada consulta a mesma sessão de envio: se o vídeo já chegou inteiro, o YouTube devolve o ID e nada é repetido.
        while(result.Status==UploadStatus.Failed&&UploadTransfer.IsNetworkFailure(result.Exception)&&(pause??UploadTransfer.RetryPause)(failures) is TimeSpan wait)
        {
            notice(result.Exception is UploadRouteChangedException?"A rede do computador mudou. Continuando pela nova rede de onde parou.":$"A conexão caiu. Retomando em {wait.TotalSeconds:0} s de onde parou.");
            await Task.Delay(wait,token);
            notice("Retomando o envio de onde parou.");
            result=await request.ResumeAsync(token);
            failures=result.BytesSent>confirmed?0:failures+1;
            confirmed=Math.Max(confirmed,result.BytesSent);
        }
        return new(result,request.ResponseBody?.Id);
    }
    // SDK real do Google contra um servidor simulado em memória: a rede cai no meio de um bloco e depois de receber o último.
    internal static void VerifyTransfer()
    {
        var data=new byte[5*256*1024+123];new Random(7).NextBytes(data);
        var server=new SyntheticUploadServer(data.Length);
        int notices=0;
        var sent=Task.Run(()=>SendAsync(null,new Video{Snippet=new VideoSnippet{Title="Synthetic"}},new MemoryStream(data),
            _=>{},_=>notices++,CancellationToken.None,server,512*1024,failures=>failures<3?TimeSpan.Zero:null)).GetAwaiter().GetResult();
        if(sent.Progress.Status!=UploadStatus.Completed||sent.VideoId!="synthetic-id")throw new InvalidOperationException("Upload resume regression.");
        if(!server.Received.AsSpan().SequenceEqual(data)||server.Sessions!=1||server.Drops!=2||notices==0)throw new InvalidOperationException("Upload content regression.");
        // A rede do computador muda no meio de um bloco: o envio continua na mesma sessão, sem repetir o que já chegou.
        var route=new UploadRoute();route.Check(new([10,0,0,1]));
        var switching=new SyntheticUploadServer(data.Length){SwitchRoute=()=>{route.Check(new([10,0,0,2]));route.Check(new([10,0,0,2]));}};
        var continued=Task.Run(()=>SendAsync(null,new Video{Snippet=new VideoSnippet{Title="Synthetic"}},new MemoryStream(data),
            _=>{},_=>{},CancellationToken.None,switching,512*1024,failures=>failures<3?TimeSpan.Zero:null,()=>route.Current)).GetAwaiter().GetResult();
        if(continued.Progress.Status!=UploadStatus.Completed||!switching.Received.AsSpan().SequenceEqual(data)||switching.Sessions!=1||switching.Drops!=0)
            throw new InvalidOperationException("Upload route change regression.");
        var refused=Task.Run(()=>SendAsync(null,new Video(),new MemoryStream(data),_=>{},_=>notices=-1,CancellationToken.None,
            new SyntheticUploadServer(data.Length){Refuse=true},512*1024,_=>TimeSpan.Zero)).GetAwaiter().GetResult();
        if(refused.Progress.Status!=UploadStatus.Failed||notices<0||(refused.Progress.Exception as Google.GoogleApiException)?.Error?.Errors?.FirstOrDefault()?.Reason!="uploadLimitExceeded")
            throw new InvalidOperationException("Upload limit must not be retried.");
    }
    private sealed class SyntheticUploadServer(int length) : HttpMessageHandler
    {
        internal byte[] Received { get; }=new byte[length];
        internal int Sessions { get; private set; }
        internal int Drops { get; private set; }
        internal bool Refuse { get; init; }
        internal Action? SwitchRoute { get; init; }
        private bool switched;
        private int stored;
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken token)
        {
            if(request.Method==HttpMethod.Post)
            {
                if(Refuse)return new(System.Net.HttpStatusCode.Forbidden){RequestMessage=request,Content=new StringContent("""{"error":{"code":403,"message":"limit","errors":[{"reason":"uploadLimitExceeded","message":"limit"}]}}""",System.Text.Encoding.UTF8,"application/json")};
                Sessions++;
                var session=new HttpResponseMessage(System.Net.HttpStatusCode.OK){RequestMessage=request,Content=new StringContent("")};
                session.Headers.Location=new Uri("https://www.googleapis.com/upload/youtube/v3/videos?upload_id=synthetic");
                return session;
            }
            if(request.Content?.Headers.ContentRange?.From is long from)
            {
                using var chunk=new MemoryStream();await request.Content.CopyToAsync(chunk,token);
                var bytes=chunk.ToArray();
                if(from!=stored)throw new InvalidOperationException("Unexpected upload offset.");
                if(SwitchRoute!=null)
                {
                    int half=switched||from==0?bytes.Length:256*1024;
                    bytes.AsSpan(0,half).CopyTo(Received.AsSpan(stored));stored+=half;
                    // A conexão antiga nunca responde: só a troca de rede encerra o pedido.
                    if(half<bytes.Length){switched=true;SwitchRoute();await Task.Delay(Timeout.Infinite,token);}
                }
                else
                {
                // Queda no meio do segundo bloco: só a primeira metade chegou.
                bool partial=Drops==0&&from>0;
                int accepted=partial?256*1024:bytes.Length;
                bytes.AsSpan(0,accepted).CopyTo(Received.AsSpan(stored));stored+=accepted;
                // O vídeo chegou inteiro, mas a resposta com o ID se perdeu.
                if(partial||stored==length&&Drops==1){Drops++;offline=true;}
                }
            }
            if(offline)
            {
                // O SDK repete a consulta por conta própria; a rede só volta depois que ele desiste.
                if(++attempts<4)throw new HttpRequestException("Synthetic network drop.");
                offline=false;attempts=0;
            }
            if(stored==length)return new(System.Net.HttpStatusCode.OK){RequestMessage=request,Content=new StringContent("""{"id":"synthetic-id"}""",System.Text.Encoding.UTF8,"application/json")};
            var more=new HttpResponseMessage((System.Net.HttpStatusCode)308){RequestMessage=request,Content=new StringContent("")};
            if(stored>0)more.Headers.TryAddWithoutValidation("Range",$"bytes=0-{stored-1}");
            return more;
        }
        private bool offline;
        private int attempts;
    }
}
