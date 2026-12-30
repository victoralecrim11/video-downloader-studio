using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Google.Apis.Auth.OAuth2;
using Google.Apis.Auth.OAuth2.Responses;
using Google.Apis.Util.Store;
using CourseDownloader.Core;

namespace CourseDownloader.Desktop;

internal sealed class ProtectedStudioStore(string directory)
{
    internal static string DefaultDirectory => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "CourseDownloaderStudio", "youtube");
    internal T? Read<T>(string name) where T : class
    {
        var path = Path.Combine(directory,name);
        if (!File.Exists(path)) return null;
        return JsonSerializer.Deserialize<T>(ProtectedData.Unprotect(File.ReadAllBytes(path),null,DataProtectionScope.CurrentUser))
            ?? throw new InvalidDataException("Estado local inválido.");
    }
    internal void Save<T>(string name,T value)
    {
        Directory.CreateDirectory(directory);
        var path=Path.Combine(directory,name);
        var temp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
        try
        {
            var bytes=ProtectedData.Protect(JsonSerializer.SerializeToUtf8Bytes(value),null,DataProtectionScope.CurrentUser);
            using(var file=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None))
            {file.Write(bytes);file.Flush(true);}
            File.Move(temp,path,true);
        }
        finally { if(File.Exists(temp))File.Delete(temp); }
    }
    internal void Delete(string name){var path=Path.Combine(directory,name);if(File.Exists(path))File.Delete(path);}
    // Cada janela do Studio tem a própria fila por canal; a principal (1) mantém o nome de sempre.
    internal static string QueueName(string channel,int window=1)=>"queue-"+Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(channel)))+(window==1?"":"-janela"+window)+".bin";
}
internal sealed record SavedOAuth(string ClientId,string ClientSecret,string ChannelId,string TokenJson,string Title="",string Handle="");
internal sealed record OAuthAccounts(string? Active,List<SavedOAuth> Accounts);
internal sealed class ProtectedOAuthStore(ProtectedStudioStore disk,ClientSecrets secrets) : IDataStore
{
    internal const string User="current-session";
    private const string FileName="oauth.bin";
    // Um só para todas as janelas: elas leem e gravam o mesmo cofre de contas.
    private static readonly object gate=new();
    private string? json;
    private string? channel;
    private string title="";
    private string handle="";
    private static OAuthAccounts Vault(ProtectedStudioStore disk)
    {
        lock(gate)
        {
            var vault=disk.Read<OAuthAccounts>(FileName);
            if(vault?.Accounts!=null)return vault;
            var legacy=disk.Read<SavedOAuth>(FileName);
            return legacy==null?new(null,[]):new(legacy.ChannelId,[legacy]);
        }
    }
    internal static IReadOnlyList<SavedOAuth> Accounts(ProtectedStudioStore disk)=>Vault(disk).Accounts;
    internal static SavedOAuth? Load(ProtectedStudioStore disk)
    {
        var vault=Vault(disk);return vault.Accounts.SingleOrDefault(a=>a.ChannelId==vault.Active);
    }
    private const string ClientFile="oauth-client.bin";
    internal static DesktopOAuthConfig? ReadClient(ProtectedStudioStore disk)
    {
        var configured=disk.Read<DesktopOAuthConfig>(ClientFile);
        if(configured!=null)return configured;
        var saved=Load(disk)??Accounts(disk).FirstOrDefault();
        if(saved==null)return null;
        var migrated=new DesktopOAuthConfig(saved.ClientId,saved.ClientSecret);
        SaveClient(disk,migrated);return migrated;
    }
    internal static void SaveClient(ProtectedStudioStore disk,DesktopOAuthConfig config)=>disk.Save(ClientFile,config);
    internal static void ForgetClient(ProtectedStudioStore disk)=>disk.Delete(ClientFile);
    /// <summary>Remove a conta indicada (por padrão, a ativa). Outra janela pode ter ativado outro canal: ele continua salvo e ativo.</summary>
    internal static void Forget(ProtectedStudioStore disk,string? channelId=null)
    {
        lock(gate)
        {
            var vault=Vault(disk);var target=string.IsNullOrEmpty(channelId)?vault.Active:channelId;
            if(disk.Read<DesktopOAuthConfig>(ClientFile)==null&&vault.Accounts.FirstOrDefault(a=>a.ChannelId==target) is { } account)
                SaveClient(disk,new(account.ClientId,account.ClientSecret));
            var remaining=vault.Accounts.Where(a=>a.ChannelId!=target).ToList();
            if(remaining.Count==0)disk.Delete(FileName);
            else disk.Save(FileName,new OAuthAccounts(vault.Active==target?null:vault.Active,remaining));
        }
    }
    internal void Activate(string channelId,TokenResponse token,string channelTitle="",string channelHandle="")
    {
        lock(gate)
        {
            // Google may omit refresh_token on a previously granted authorization.
            // Reuse only a verified channel's own token issued to the same OAuth client.
            if(string.IsNullOrEmpty(token.RefreshToken))
            {
                var prior=Vault(disk).Accounts.SingleOrDefault(a=>a.ChannelId==channelId&&
                    a.ClientId==secrets.ClientId&&a.ClientSecret==secrets.ClientSecret);
                if(prior!=null)
                {
                    try{token.RefreshToken=Newtonsoft.Json.JsonConvert.DeserializeObject<TokenResponse>(prior.TokenJson)?.RefreshToken;}
                    catch(Newtonsoft.Json.JsonException){/* A malformed prior token must not be copied. */}
                }
            }
            json=Newtonsoft.Json.JsonConvert.SerializeObject(token);
            channel=channelId;title=channelTitle;handle=channelHandle;
            Persist(true);
        }
    }
    // Guarda o @ das outras contas salvas, sem mexer nas credenciais delas.
    internal void Describe(IReadOnlyDictionary<string,(string Title,string Handle)> names)
    {
        lock(gate)
        {
            var vault=Vault(disk);
            disk.Save(FileName,vault with{Accounts=vault.Accounts.Select(a=>names.TryGetValue(a.ChannelId,out var name)?a with{Title=name.Title,Handle=name.Handle}:a).ToList()});
        }
    }
    internal void Deactivate(){lock(gate){channel=null;json=null;}}
    private void Persist(bool activate=false)
    {
        if(channel==null||json==null)return;
        var vault=Vault(disk);
        if(!activate&&vault.Active!=channel)return;
        var accounts=vault.Accounts.Where(a=>a.ChannelId!=channel).ToList();
        accounts.Add(new SavedOAuth(secrets.ClientId,secrets.ClientSecret,channel,json,title,handle));
        disk.Save(FileName,new OAuthAccounts(channel,accounts));
    }
    public Task StoreAsync<T>(string key,T value)
    {
        lock(gate)
        {
            if(key!=User||value is not TokenResponse)throw new InvalidOperationException("Tipo de credencial inesperado.");
            json=Newtonsoft.Json.JsonConvert.SerializeObject(value);Persist();
        }
        return Task.CompletedTask;
    }
    public Task<T> GetAsync<T>(string key)
    {
        lock(gate)return Task.FromResult(key==User&&json!=null?Newtonsoft.Json.JsonConvert.DeserializeObject<T>(json)!:default!);
    }
    public Task DeleteAsync<T>(string key)
    {
        lock(gate){if(key==User){if(channel!=null&&Load(disk)?.ChannelId==channel)Forget(disk);json=null;}}
        return Task.CompletedTask;
    }
    public Task ClearAsync()=>DeleteAsync<TokenResponse>(User);
}
internal sealed record SavedUpload(int Order,string Title,string Module,string Path,bool Selected,string? VideoId,string? ChannelId,
    string? PlaylistId,bool PlaylistPending,string PlaylistIssue,UploadState State,string Detail,long Length,long LastWriteUtc,
    string? PlaylistKey,string? PlaylistTitle,string? PlaylistPrivacy,bool Manual=false);
internal sealed record SavedQueue(List<SavedUpload> Rows,Dictionary<string,string> Playlists,DateTimeOffset? BlockedUntil,
    int Privacy,int Mode,string Name,int Audience,bool LongVideos,string? ExistingPlaylistId=null,bool AutoOrder=true,List<SavedUpload>? Cleared=null,string? LibraryRoot=null);
