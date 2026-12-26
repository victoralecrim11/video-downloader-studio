using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;

namespace CourseDownloader.Core;

// A verified package is copied to a private staging directory. The external installer
// waits for the application to exit; no running binaries or user libraries are modified.
public sealed class PreparedUpdate : IDisposable
{
    private readonly ProcessStartInfo command;
    private readonly string directory;
    public bool Started { get; private set; }
    internal PreparedUpdate(ProcessStartInfo command, string directory)
    { this.command=command; this.directory=directory; }
    public void Launch()
    {
        if(Started)throw new InvalidOperationException("Instalação já iniciada.");
        using var process=Process.Start(command)??throw new IOException("Não foi possível abrir o instalador.");
        Started=true;
    }
    public void Dispose()
    {
        if(!Started)try{Directory.Delete(directory,true);}catch(IOException){}catch(UnauthorizedAccessException){}
    }
}

public static class UpdateInstaller
{
    public static bool Supported(string asset) => SupportedCanonical(ReleaseUpdater.CanonicalAsset(asset));
    private static bool SupportedCanonical(string asset) =>
        OperatingSystem.IsWindows() && asset=="video-downloader-studio-win-x64-single.exe"
        || OperatingSystem.IsLinux() && (asset=="video-downloader-studio-linux-x64.pkg.tar.zst"
            || asset=="video-downloader-studio-linux-amd64.deb" || asset=="video-downloader-studio-linux-x64.AppImage" || asset=="video-downloader-studio-linux-x64-single");

    // Also used by tests: never install a package whose bytes have changed since download.
    public static async Task VerifyFileAsync(StudioUpdate update,string path,CancellationToken token)
    {
        if(update.Size<=0||update.Size>1024L*1024*1024||update.Sha256.Length!=64||!update.Sha256.All(Uri.IsHexDigit))
            throw new IOException("Metadados de atualização inválidos.");
        await using var stream=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read,81920,true);
        if(stream.Length!=update.Size)throw new IOException("Tamanho do pacote divergente.");
        var digest=await SHA256.HashDataAsync(stream,token);
        if(!CryptographicOperations.FixedTimeEquals(digest,Convert.FromHexString(update.Sha256)))
            throw new IOException("SHA-256 do pacote divergente.");
    }

    public static async Task<PreparedUpdate> PrepareAsync(StudioUpdate update,string path,CancellationToken token)
    {
        if(!Supported(update.AssetName)||!ReleaseUpdater.SameFormat(ReleaseUpdater.CurrentAsset(),update.AssetName))
            throw new IOException("Este formato requer instalação manual.");
        if(!string.Equals(Path.GetFileName(path),update.AssetName,StringComparison.Ordinal))
            throw new IOException("Nome do pacote não corresponde à atualização.");
        await VerifyFileAsync(update,path,token);
        var folder=Directory.CreateTempSubdirectory("studio-install-");
        try
        {
            if(OperatingSystem.IsLinux())File.SetUnixFileMode(folder.FullName,UnixFileMode.UserRead|UnixFileMode.UserWrite|UnixFileMode.UserExecute);
            var staged=Path.Combine(folder.FullName,update.AssetName);
            await using(var input=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read,81920,true))
            await using(var output=new FileStream(staged,FileMode.CreateNew,FileAccess.Write,FileShare.None,81920,true))
            {
                var buffer=new byte[81920];long total=0;int n;
                while((n=await input.ReadAsync(buffer,token))>0)
                {
                    total+=n;if(total>update.Size)throw new IOException("Pacote maior que o esperado.");
                    await output.WriteAsync(buffer.AsMemory(0,n),token);
                }
                await output.FlushAsync(token);
            }
            if(OperatingSystem.IsLinux())File.SetUnixFileMode(staged,UnixFileMode.UserRead|UnixFileMode.UserWrite);
            await VerifyFileAsync(update,staged,token);
            token.ThrowIfCancellationRequested();
            var psi=OperatingSystem.IsWindows()
                ? WindowsCommand(folder.FullName,staged,update)
                : LinuxCommand(folder.FullName,staged,update);
            return new PreparedUpdate(psi,folder.FullName);
        }
        catch{try{folder.Delete(true);}catch{}throw;}
    }

    private static ProcessStartInfo WindowsCommand(string folder,string file,StudioUpdate update)
    {
        var target=Environment.ProcessPath??throw new IOException("Executável não identificado.");
        if(!new[]{"CourseDownloaderStudio.exe","CourseDownloaderStudio-win-x64-single.exe","video-downloader-studio-win-x64-single.exe"}.Contains(Path.GetFileName(target),StringComparer.OrdinalIgnoreCase)||
            !File.Exists(target)||File.GetAttributes(target).HasFlag(FileAttributes.ReparsePoint))
            throw new IOException("Executável não reconhecido; instale manualmente.");
        var exe=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System),"WindowsPowerShell","v1.0","powershell.exe");
        if(!File.Exists(exe))throw new IOException("Windows PowerShell indisponível.");
        var psi=new ProcessStartInfo(exe){UseShellExecute=false,WorkingDirectory=folder};
        psi.ArgumentList.Add("-NoProfile");psi.ArgumentList.Add("-EncodedCommand");
        psi.ArgumentList.Add(Convert.ToBase64String(Encoding.Unicode.GetBytes(WindowsScript)));
        psi.Environment["STUDIO_INSTALL_FOLDER"]=folder;
        psi.Environment["STUDIO_INSTALL_FILE"]=file;
        psi.Environment["STUDIO_INSTALL_TARGET"]=target;
        psi.Environment["STUDIO_INSTALL_HASH"]=update.Sha256;
        psi.Environment["STUDIO_INSTALL_SIZE"]=update.Size.ToString(System.Globalization.CultureInfo.InvariantCulture);
        psi.Environment["STUDIO_INSTALL_PID"]=Environment.ProcessId.ToString(System.Globalization.CultureInfo.InvariantCulture);
        psi.Environment["STUDIO_INSTALL_RESTART"]="1";
        return psi;
    }

    private static ProcessStartInfo LinuxCommand(string folder,string file,StudioUpdate update)
    {
        var kind=update.AssetName.EndsWith(".deb",StringComparison.Ordinal)?"deb":
            update.AssetName.EndsWith(".pkg.tar.zst",StringComparison.Ordinal)?"arch":
            ReleaseUpdater.CanonicalAsset(update.AssetName)=="video-downloader-studio-linux-x64-single"?"single":"appimage";
        var target=kind=="appimage"?Environment.GetEnvironmentVariable("APPIMAGE")??"":
            kind=="single"?Environment.ProcessPath??"":"";
        if((kind=="appimage"||kind=="single")&&(!Path.IsPathFullyQualified(target)||!File.Exists(target)||
            File.GetAttributes(target).HasFlag(FileAttributes.ReparsePoint)))
            throw new IOException("Executável não reconhecido; instale manualmente.");
        if(kind=="single"&&(!new[]{"CourseDownloaderStudio.Avalonia","CourseDownloaderStudio-linux-x64-single","video-downloader-studio-linux-x64-single"}.Contains(Path.GetFileName(target),StringComparer.Ordinal)||
            target.StartsWith("/opt/",StringComparison.Ordinal)))
            throw new IOException("Executável portátil não reconhecido; instale manualmente.");
        var tool=kind=="arch"?"/usr/bin/pacman":"/usr/bin/apt";
        if(!File.Exists("/bin/bash")||!File.Exists("/usr/bin/sha256sum")||
            ((kind=="arch"||kind=="deb")&&(!File.Exists(tool)||!File.Exists("/usr/bin/sudo"))))
            throw new IOException("Gerenciador de pacotes ou ferramentas indisponíveis.");
        var terminal=LinuxTerminals.FirstOrDefault(File.Exists)??throw new IOException("Terminal gráfico indisponível; instale manualmente.");
        var psi=new ProcessStartInfo(terminal){UseShellExecute=false,WorkingDirectory=folder};
        psi.ArgumentList.Add(TerminalExecFlag(terminal));
        foreach(var arg in new[]{"/bin/bash","-c",LinuxScript,"studio-install",folder,file,update.Sha256,
            update.Size.ToString(System.Globalization.CultureInfo.InvariantCulture),
            Environment.ProcessId.ToString(System.Globalization.CultureInfo.InvariantCulture),kind,target,"restart"})
            psi.ArgumentList.Add(arg);
        return psi;
    }

    // Konsole (KDE/Kubuntu), GNOME Terminal, Ptyxis (padrão do Fedora 41+ e Ubuntu 25.10+), GNOME Console, Xfce, MATE (Linux Mint MATE) e xterm.
    // x-terminal-emulator é o terminal padrão do Debian/Ubuntu/Mint: cobre os que não estão na lista e fica por último.
    internal static readonly string[] LinuxTerminals=["/usr/bin/konsole","/usr/bin/gnome-terminal","/usr/bin/ptyxis","/usr/bin/kgx","/usr/bin/xfce4-terminal","/usr/bin/mate-terminal","/usr/bin/xterm","/usr/bin/x-terminal-emulator"];
    internal static string TerminalExecFlag(string terminal)=>Path.GetFileName(terminal) switch
    {
        "gnome-terminal" or "ptyxis" or "kgx" => "--",
        "xfce4-terminal" or "mate-terminal" => "-x",
        _ => "-e"
    };

    internal const string LinuxScript="""
set -euo pipefail
folder="$1"; file="$2"; digest="$3"; size="$4"; pid="$5"; kind="$6"; target="$7"; restart="${8:-}"
cd "$HOME"
temp=""
finish() {
  code=$?
  trap - EXIT
  if [[ -n "$temp" ]]; then rm -f -- "$temp"; fi
  rm -f -- "$file"
  rmdir -- "$folder" 2>/dev/null || true
  if (( code == 0 )); then echo "Atualização instalada."; else echo "Atualização não concluída (código $code). Confira a saída acima."; fi
  if (( code != 0 )) || [[ "$restart" != restart ]]; then read -r -p "Pressione Enter para fechar..." _ || true; fi
  exit "$code"
}
trap finish EXIT
for ((i=0;i<600;i++)); do
  if ! kill -0 "$pid" 2>/dev/null; then break; fi
  sleep 0.1
done
if kill -0 "$pid" 2>/dev/null; then echo "Studio ainda está aberto."; exit 1; fi
[[ "$(stat -c %s -- "$file")" == "$size" ]]
actual="$(sha256sum -- "$file")"; actual="${actual%% *}"
[[ "${actual,,}" == "${digest,,}" ]] || { echo "SHA-256 divergente."; exit 1; }
case "$kind" in
  arch) /usr/bin/sudo -- /usr/bin/pacman -U -- "$file" ;;
  deb) /usr/bin/sudo -- /usr/bin/apt install "$file" ;;
  appimage|single)
    [[ -f "$target" && ! -L "$target" ]]
    temp="$(mktemp -- "$target.update.XXXXXX")"
    cp -- "$file" "$temp"
    actual="$(sha256sum -- "$temp")"; actual="${actual%% *}"
    [[ "${actual,,}" == "${digest,,}" ]]
    chmod --reference="$target" "$temp"
    chmod u+x "$temp"
    backup="$(mktemp -- "$target.backup.XXXXXX")"
    cp -p -- "$target" "$backup"
    if ! mv -T -- "$temp" "$target"; then echo "Substituição falhou; original preservado."; exit 1; fi
    temp=""
    echo "Cópia da versão anterior: $backup"
    ;;
  *) exit 1 ;;
esac
if [[ "$restart" == restart ]]; then
  case "$kind" in
    arch|deb) launcher=/usr/bin/video-downloader-studio; [[ -x "$launcher" ]] || launcher=/usr/bin/course-downloader-studio ;;
    *) launcher="$target" ;;
  esac
  if [[ -x "$launcher" ]]; then
    nohup "$launcher" </dev/null >/dev/null 2>&1 &
  else
    echo "Atualização instalada. Abra o Studio pelo menu."
  fi
fi
""";

    internal const string WindowsScript="""
$ErrorActionPreference = 'Stop'
function Get-StudioSha256([string]$path) {
    $sha = [Security.Cryptography.SHA256]::Create()
    $stream = [IO.File]::OpenRead($path)
    try { return [BitConverter]::ToString($sha.ComputeHash($stream)).Replace('-','') }
    finally { $stream.Dispose(); $sha.Dispose() }
}
$folder = $env:STUDIO_INSTALL_FOLDER
$file = $env:STUDIO_INSTALL_FILE
$target = $env:STUDIO_INSTALL_TARGET
$stage = $null
$code = 1
try {
    $process = Get-Process -Id ([int]$env:STUDIO_INSTALL_PID) -ErrorAction SilentlyContinue
    if ($null -ne $process -and -not $process.WaitForExit(60000)) { throw 'Studio ainda está aberto.' }
    if ((Get-Item -LiteralPath $file).Length -ne [long]$env:STUDIO_INSTALL_SIZE) { throw 'Tamanho divergente.' }
    if ((Get-StudioSha256 $file) -ne $env:STUDIO_INSTALL_HASH) { throw 'SHA-256 divergente.' }
    if (-not (Test-Path -LiteralPath $target -PathType Leaf)) { throw 'Executável original não encontrado.' }
    $stage = $target + '.update.' + [Guid]::NewGuid().ToString('N')
    [IO.File]::Copy($file,$stage,$false)
    if ((Get-StudioSha256 $stage) -ne $env:STUDIO_INSTALL_HASH) { throw 'SHA-256 divergente.' }
    $backup = $target + '.backup.' + [Guid]::NewGuid().ToString('N')
    [IO.File]::Replace($stage,$target,$backup)
    Write-Host ('Atualização instalada. Cópia anterior: ' + $backup)
    $code = 0
    if ($env:STUDIO_INSTALL_RESTART -eq '1') {
        try { Start-Process -FilePath $target -WorkingDirectory ([IO.Path]::GetDirectoryName($target)) }
        catch { Write-Host 'Atualização instalada. Reabra o Studio manualmente.' }
    }
} catch {
    Write-Host ('Atualização não concluída: ' + $_.Exception.Message)
} finally {
    if ($null -ne $stage -and (Test-Path -LiteralPath $stage)) { Remove-Item -LiteralPath $stage -Force -ErrorAction SilentlyContinue }
    Remove-Item -LiteralPath $file -Force -ErrorAction SilentlyContinue
    Set-Location -LiteralPath ([Environment]::GetFolderPath('UserProfile'))
    Remove-Item -LiteralPath $folder -Force -ErrorAction SilentlyContinue
    if ($code -ne 0 -or $env:STUDIO_INSTALL_RESTART -ne '1') { Read-Host 'Pressione Enter para fechar' | Out-Null }
}
exit $code
""";
}
