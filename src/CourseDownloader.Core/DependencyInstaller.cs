using System.Diagnostics;
using System.Formats.Tar;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;

namespace CourseDownloader.Core;

public static class DependencyInstaller
{
    public const string Tooltip = "Instala os motores externos ausentes (N_m3u8DL-RE, FFmpeg/FFprobe e yt-dlp). Pode exigir direitos administrativos ou senha do sistema.";
    public static string DirectoryPath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "CourseDownloaderStudio", "engines");
    public const string ReinstallTooltip = "Baixa novamente os motores gerenciados pelo Studio e verifica os demais. Pode exigir direitos administrativos ou senha do sistema.";
    public static string[] Missing(Func<string,bool> available) =>
        new[] {"N_m3u8DL-RE","ffmpeg","ffprobe","yt-dlp"}.Select(n=>n+(OperatingSystem.IsWindows()?".exe":"")).Where(n=>!available(n)).ToArray();
    public static async Task InstallAsync(Func<string,bool> available, IProgress<string> progress, CancellationToken token, bool reinstall=false)
    {
        if (RuntimeInformation.OSArchitecture != Architecture.X64 || !(OperatingSystem.IsWindows() || OperatingSystem.IsLinux()))
            throw new PlatformNotSupportedException("Instalação assistida disponível para Windows e Linux x64.");
        var win = OperatingSystem.IsWindows();
        string Exe(string name) => name + (win ? ".exe" : "");
        using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(15) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("VideoDownloaderStudio/1.0");
        Directory.CreateDirectory(DirectoryPath);
        if (reinstall || !available(Exe("N_m3u8DL-RE")))
            await Fetch("nilaoda/N_m3u8DL-RE", n => n.Contains(win ? "_win-x64_" : "_linux-x64_", StringComparison.Ordinal) && n.EndsWith(win ? ".zip" : ".tar.gz"), [Exe("N_m3u8DL-RE")], http, progress, token);
        if ((reinstall && win) || !available(Exe("ffmpeg")) || !available(Exe("ffprobe")))
        {
            if (win)
                await Fetch("BtbN/FFmpeg-Builds", n => n == "ffmpeg-master-latest-win64-gpl.zip", ["ffmpeg.exe","ffprobe.exe"], http, progress, token);
            else
                await InstallLinuxFFmpeg(progress, token);
        }
        if (reinstall || !available(Exe("yt-dlp")))
            await Fetch("yt-dlp/yt-dlp", n => n == (win ? "yt-dlp.exe" : "yt-dlp_linux"), [Exe("yt-dlp")], http, progress, token);
        var missing = Missing(available);
        if (missing.Length != 0) throw new IOException("Motores ainda indisponíveis: " + string.Join(", ", missing) + ". Confira os caminhos configurados.");
        progress.Report("Dependências encontradas. A instalação está concluída.");
    }

    internal static bool IsTrustedAsset(string repo, string url, string digest, string assetName)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme != "https" ||
            !uri.Host.Equals("github.com", StringComparison.OrdinalIgnoreCase) || !uri.IsDefaultPort ||
            uri.UserInfo.Length != 0 || uri.Query.Length != 0 || uri.Fragment.Length != 0) return false;
        var parts = uri.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length != 6 || parts[2] != "releases" || parts[3] != "download" ||
            Uri.UnescapeDataString(parts[5]) != assetName) return false;
        var ownerRepo = parts[0] + "/" + parts[1];
        var trusted = ownerRepo.Equals(repo, StringComparison.OrdinalIgnoreCase) ||
            (repo.Equals("BtbN/FFmpeg-Builds", StringComparison.OrdinalIgnoreCase) &&
             ownerRepo.Equals("FFmpeg-Builds/FFmpeg-Builds", StringComparison.OrdinalIgnoreCase));
        return trusted && digest.Length == 71 && digest.StartsWith("sha256:", StringComparison.Ordinal) &&
            digest[7..].All(Uri.IsHexDigit);
    }

    private static async Task Fetch(string repo, Func<string,bool> match, string[] names, HttpClient http, IProgress<string> progress, CancellationToken token)
    {
        progress.Report("Consultando " + repo + "...");
        using var json = JsonDocument.Parse(await http.GetStringAsync("https://api.github.com/repos/" + repo + "/releases/latest", token));
        var asset = json.RootElement.GetProperty("assets").EnumerateArray().Single(a => match(a.GetProperty("name").GetString()!));
        var url = asset.GetProperty("browser_download_url").GetString()!;
        var digest = asset.TryGetProperty("digest", out var hash) ? hash.GetString() ?? "" : "";
        var assetName = asset.GetProperty("name").GetString()!;
        if (!IsTrustedAsset(repo, url, digest, assetName))
            throw new IOException("Origem não autorizada ou SHA-256 ausente/inválido: " + repo + ". Nenhum arquivo foi instalado a partir desta origem.");
        var temp = Directory.CreateTempSubdirectory("studio-engines-").FullName;
        try
        {
            var archive = Path.Combine(temp, "asset");
            progress.Report("Baixando " + repo + "...");
            using (var response = await http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, token))
            {
                response.EnsureSuccessStatusCode();
                await using var input = await response.Content.ReadAsStreamAsync(token);
                await using var output = File.Create(archive);
                await input.CopyToAsync(output, token);
            }
            await using (var input = File.OpenRead(archive))
            {
                var actual = Convert.ToHexString(await SHA256.HashDataAsync(input, token));
                if (!actual.Equals(digest[7..], StringComparison.OrdinalIgnoreCase)) throw new IOException("SHA-256 inválido: " + repo);
            }
            var found = new HashSet<string>(StringComparer.Ordinal);
            async Task Save(string name, Stream input)
            {
                if (!names.Contains(name, StringComparer.Ordinal)) return;
                if (!found.Add(name)) throw new IOException("Arquivo duplicado: " + name);
                await using var output = File.Create(Path.Combine(temp, name));
                await input.CopyToAsync(output, token);
            }
            if (assetName.EndsWith(".zip", StringComparison.Ordinal))
            {
                using var zip = ZipFile.OpenRead(archive);
                foreach (var entry in zip.Entries)
                {
                    if (!names.Contains(entry.Name, StringComparer.Ordinal)) continue;
                    await using var input = entry.Open();
                    await Save(entry.Name, input);
                }
            }
            else if (assetName.EndsWith(".tar.gz", StringComparison.Ordinal))
            {
                await using var input = File.OpenRead(archive);
                await using var gz = new GZipStream(input, CompressionMode.Decompress);
                using var tar = new TarReader(gz);
                while (await tar.GetNextEntryAsync(cancellationToken: token) is { } entry)
                    if (entry.EntryType is TarEntryType.RegularFile or TarEntryType.V7RegularFile && entry.DataStream is { } data)
                        await Save(Path.GetFileName(entry.Name), data);
            }
            else
            {
                await using var input = File.OpenRead(archive);
                await Save(names.Single(), input);
            }
            if (found.Count != names.Length) throw new IOException("Arquivos esperados ausentes: " + repo);
            foreach (var name in names)
            {
                var source = Path.Combine(temp, name);
                if (new FileInfo(source).Length == 0) throw new IOException("Motor vazio: " + name);
                var staged = Path.Combine(DirectoryPath, "." + Guid.NewGuid().ToString("N"));
                try
                {
                    File.Copy(source, staged);
                    if (OperatingSystem.IsLinux()) File.SetUnixFileMode(staged, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
                    File.Move(staged, Path.Combine(DirectoryPath, name), overwrite: true);
                }
                finally { if (File.Exists(staged)) File.Delete(staged); }
            }
        }
        finally { Directory.Delete(temp, true); }
    }

    private static async Task InstallLinuxFFmpeg(IProgress<string> progress, CancellationToken token)
    {
        string[] args = File.Exists("/usr/bin/pacman") ? ["/usr/bin/pacman", "-S", "--needed", "--noconfirm", "ffmpeg"] :
            File.Exists("/usr/bin/apt-get") ? ["/usr/bin/apt-get", "install", "-y", "ffmpeg"] :
            File.Exists("/usr/bin/dnf") ? ["/usr/bin/dnf", "install", "-y", "ffmpeg"] : [];
        if (args.Length == 0 || !File.Exists("/usr/bin/pkexec"))
            throw new IOException("Instale FFmpeg/FFprobe pelo gerenciador de pacotes da distribuição e tente novamente.");
        progress.Report("Instalando FFmpeg pelo gerenciador do sistema. Autorize a solicitação administrativa.");
        var info = new ProcessStartInfo("/usr/bin/pkexec") { UseShellExecute = false };
        foreach (var arg in args) info.ArgumentList.Add(arg);
        using var process = Process.Start(info) ?? throw new IOException("Não foi possível iniciar o gerenciador.");
        await process.WaitForExitAsync(token);
        if (process.ExitCode != 0) throw new IOException("Instalação do FFmpeg não concluída (código " + process.ExitCode + ").");
    }
}
