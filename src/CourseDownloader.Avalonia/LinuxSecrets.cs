using System.Diagnostics;
using System.Security.Cryptography;

namespace CourseDownloader.AvaloniaDesktop;

/// <summary>A chave que abre os arquivos salvos não está mais no chaveiro. Só recomeçar resolve; os arquivos não têm como ser abertos.</summary>
internal sealed class LostVaultKeyException(string message):CryptographicException(message);

// Secret Service holds only the AES key. Ciphertexts live in a private per-user directory.
// No fallback to plaintext, machine ID, or environment-variable keys.
internal static class LinuxSecrets
{
    internal static string StateDirectory { get; private set; } = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "CourseDownloaderStudio", "avalonia-linux");
    private static string purpose="avalonia-key-v1";
    private static readonly object Gate = new();
    private static byte[]? key;
    internal static void PrivateDirectory(string directory)
    {
        if(!OperatingSystem.IsLinux())throw new PlatformNotSupportedException("Armazenamento seguro desta prévia disponível em Linux.");
        Directory.CreateDirectory(directory,UnixFileMode.UserRead|UnixFileMode.UserWrite|UnixFileMode.UserExecute);
        if((File.GetAttributes(directory)&FileAttributes.ReparsePoint)!=0)throw new IOException("Diretório de estado não pode ser um link.");
        File.SetUnixFileMode(directory,UnixFileMode.UserRead|UnixFileMode.UserWrite|UnixFileMode.UserExecute);
    }
    private static (int Code,string Output,string Error) SecretTool(string command,string? input=null)
    {
        var info=new ProcessStartInfo("/usr/bin/secret-tool"){UseShellExecute=false,RedirectStandardInput=true,RedirectStandardOutput=true,RedirectStandardError=true,CreateNoWindow=true};
        info.ArgumentList.Add(command);
        if(command=="store")info.ArgumentList.Add("--label=Course Downloader Studio");
        foreach(var arg in new[]{"application","course-downloader-studio","purpose",purpose})info.ArgumentList.Add(arg);
        using var p=Process.Start(info)??throw new IOException("Secret Service indisponível.");
        var output=p.StandardOutput.ReadToEndAsync();var error=p.StandardError.ReadToEndAsync();
        if(input!=null)p.StandardInput.Write(input);p.StandardInput.Close();
        if(!p.WaitForExit(30000)){p.Kill(true);throw new IOException("Desbloqueie o cofre Secret Service e tente novamente.");}
        Task.WaitAll(output,error);
        return (p.ExitCode,output.Result.Trim(),error.Result.Trim());
    }
    private static FileStream LockKey()=>new(Path.Combine(StateDirectory,"key.lock"),new FileStreamOptions{Mode=FileMode.OpenOrCreate,Access=FileAccess.ReadWrite,Share=FileShare.None,UnixCreateMode=UnixFileMode.UserRead|UnixFileMode.UserWrite});
    // secret-tool sai com 1 tanto sem a chave quanto sem o serviço ou com o desbloqueio recusado. Só o primeiro caso é perda.
    private static void RequireMissing((int Code,string Output,string Error) lookup)
    {
        if(lookup.Code!=1||lookup.Error!="")throw new IOException("O chaveiro do sistema (Secret Service) não respondeu. Abra a sessão gráfica com o GNOME Keyring ou o KWallet ativo e tente de novo.");
        var search=SecretTool("search");
        if(search.Code!=0)throw new IOException("Não foi possível consultar o chaveiro do sistema. Tente de novo.");
        if(search.Output!="")throw new IOException("O chaveiro do sistema está bloqueado. Desbloqueie-o com a senha e tente de novo.");
        if(search.Error!="")throw new IOException("O chaveiro do sistema não confirmou se a chave existe. Desbloqueie-o e tente de novo.");
    }
    /// <summary>Os arquivos salvos não abrem com a chave do chaveiro: ela sumiu ou é outra.</summary>
    internal static bool IsLost(Exception ex)=>ex is LostVaultKeyException or AuthenticationTagMismatchException;
    /// <summary>Explica uma falha do cofre em uma frase; nulo quando a causa é outra.</summary>
    internal static string? Explain(Exception ex)=>ex switch
    {
        LostVaultKeyException=>ex.Message,
        AuthenticationTagMismatchException=>"A chave do chaveiro deste computador não abre as contas e filas salvas: elas foram gravadas com outra chave.",
        System.ComponentModel.Win32Exception=>"Falta o programa secret-tool, que guarda a chave no chaveiro do sistema. Instale-o (Debian, LMDE, Mint e Ubuntu: sudo apt install libsecret-tools) e tente de novo.",
        _=>null
    };
    /// <summary>Tira do caminho só os arquivos que a chave atual não abre, sem apagar nada, e devolve a pasta onde ficaram.</summary>
    internal static string SetAsideUnreadable()
    {
        lock(Gate)
        {
            PrivateDirectory(StateDirectory);
            byte[]? current=null;
            try{current=Key();}catch(LostVaultKeyException){}
            using var mutex=LockKey();
            var target=StateDirectory+"-anterior-"+DateTime.Now.ToString("yyyyMMdd-HHmmss")+"-"+Guid.NewGuid().ToString("N")[..6];
            PrivateDirectory(target);
            foreach(var file in Directory.EnumerateFiles(StateDirectory,"*.bin",SearchOption.AllDirectories).ToList())
            {
                if(current!=null)
                {
                    try{Unprotect(File.ReadAllBytes(file));continue;}
                    catch(CryptographicException){}
                }
                var moved=Path.Combine(target,Path.GetRelativePath(StateDirectory,file));
                PrivateDirectory(Path.GetDirectoryName(moved)!);
                File.Move(file,moved);
            }
            // O marcador sai por último: se a mudança parar no meio, nenhuma chave nova é criada sobre arquivos antigos.
            var marker=Path.Combine(StateDirectory,"key-established");
            if(current==null&&File.Exists(marker))File.Move(marker,Path.Combine(target,"key-established"));
            return target;
        }
    }
    /// <summary>Teste com um chaveiro real, em pasta e chave próprias: nunca toca nos dados do usuário.</summary>
    internal static void VerifyVault()
    {
        var previous=(StateDirectory,purpose);
        var parent=Path.Combine(Path.GetTempPath(),"studio-vault-"+Guid.NewGuid().ToString("N"));
        StateDirectory=Path.Combine(parent,"state");purpose="verify-"+Guid.NewGuid().ToString("N");key=null;
        void Check(bool ok,string message){if(!ok)throw new InvalidOperationException(message);}
        try
        {
            Directory.CreateDirectory(parent);
            var disk=new ProtectedStudioStore(ProtectedStudioStore.DefaultDirectory);
            var file=Path.Combine(ProtectedStudioStore.DefaultDirectory,"oauth-client.bin");
            void Save(string id)=>ProtectedOAuthStore.SaveClient(disk,new(id,"synthetic-secret"));
            string? Client(){key=null;return ProtectedOAuthStore.ReadClient(disk)?.ClientId;}
            Exception Failure(Action action){try{action();}catch(Exception ex){return ex;}throw new InvalidOperationException("Expected a vault failure.");}
            Save("first");Check(Client()=="first","Key did not persist.");
            var old=File.ReadAllBytes(file);
            // Chave perdida: a leitura e a gravação avisam, e recomeçar guarda o arquivo antigo intacto.
            SecretTool("clear");key=null;
            Check(IsLost(Failure(()=>Client()))&&IsLost(Failure(()=>{key=null;Save("blocked");})),"Lost key not recognized.");
            Check(File.ReadAllBytes(file).SequenceEqual(old),"Unreadable file was overwritten.");
            var aside=SetAsideUnreadable();
            Check(File.ReadAllBytes(Path.Combine(aside,"youtube","oauth-client.bin")).SequenceEqual(old),"Old file not kept.");
            Check(Client()==null,"Reset still finds a client.");
            Save("second");Check(Client()=="second","New configuration not saved after the reset.");
            // Arquivo gravado com outra chave: só ele sai; o que a chave atual abre continua no lugar.
            File.WriteAllBytes(Path.Combine(ProtectedStudioStore.DefaultDirectory,"oauth.bin"),old);
            Check(IsLost(Failure(()=>ProtectedOAuthStore.Accounts(disk))),"Foreign file not recognized.");
            aside=SetAsideUnreadable();
            Check(File.Exists(Path.Combine(aside,"youtube","oauth.bin"))&&Client()=="second"&&ProtectedOAuthStore.Accounts(disk).Count==0,"Only unreadable files must move.");
            Console.WriteLine("PASS: lost vault key is explained and recovered without deleting saved files");
        }
        finally
        {
            try{SecretTool("clear");}catch(Exception ex) when(ex is IOException or System.ComponentModel.Win32Exception){}
            (StateDirectory,purpose)=previous;key=null;
            if(Directory.Exists(parent))Directory.Delete(parent,true);
        }
    }
    private static byte[] Key()
    {
        lock(Gate)
        {
            if(key!=null)return key;
            // The automated UI test never opens real session files.
            if(Program.VerifyUi)return key=RandomNumberGenerator.GetBytes(32);
            PrivateDirectory(StateDirectory);
            var marker=Path.Combine(StateDirectory,"key-established");
            using var mutex=LockKey();
            var lookup=SecretTool("lookup");
            if(lookup.Code==0&&!string.IsNullOrWhiteSpace(lookup.Output))
            {
                var loaded=Convert.FromBase64String(lookup.Output);
                if(loaded.Length!=32)throw new CryptographicException("Chave inválida.");
                File.WriteAllText(marker,"1");return key=loaded;
            }
            RequireMissing(lookup);
            if(File.Exists(marker)||Directory.EnumerateFiles(StateDirectory,"*.bin",SearchOption.AllDirectories).Any())
                throw new LostVaultKeyException("A chave que abre as contas e filas salvas não está mais no chaveiro deste computador.");
            var generated=RandomNumberGenerator.GetBytes(32);
            if(SecretTool("store",Convert.ToBase64String(generated)).Code!=0)throw new IOException("Não foi possível guardar a chave no cofre.");
            var verified=SecretTool("lookup");
            if(verified.Code!=0||verified.Output!=Convert.ToBase64String(generated))throw new CryptographicException("Chave não confirmada.");
            File.WriteAllText(marker,"1");return key=generated;
        }
    }
    internal static byte[] Protect(byte[] plain)
    {
        var nonce=RandomNumberGenerator.GetBytes(12);var tag=new byte[16];var cipher=new byte[plain.Length];
        using var aes=new AesGcm(Key(),16);
        aes.Encrypt(nonce,plain,cipher,tag,"CourseStudio-v1"u8);
        return [1,..nonce,..tag,..cipher];
    }
    internal static byte[] Unprotect(byte[] data)
    {
        if(data.Length<29||data[0]!=1)throw new CryptographicException("Formato protegido inválido.");
        var plain=new byte[data.Length-29];
        using var aes=new AesGcm(Key(),16);
        aes.Decrypt(data.AsSpan(1,12),data.AsSpan(29),data.AsSpan(13,16),plain,"CourseStudio-v1"u8);
        return plain;
    }
}
