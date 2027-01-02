using System.IO;
using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using CourseDownloader.Core;

namespace CourseDownloader.AvaloniaDesktop;

internal static class NativeInbox
{
    private static readonly string Folder = Path.Combine(LinuxSecrets.StateDirectory,"inbox");
    private static readonly JsonSerializerOptions Options = new() { PropertyNameCaseInsensitive = true };
    private const int MaxBytes = 1024 * 1024;
    public const string FirefoxId = "video-downloader-capture@victoralecrim11.github.io";
    public static bool IsInvocation(string[] args) => args.Any(a => Regex.IsMatch(a, @"^chrome-extension://[a-p]{32}/?$")) ||
        (args.Length == 2 && args[1] == FirefoxId && Path.IsPathFullyQualified(args[0]) && Path.GetFileName(args[0]) == "com.coursestudio.capture.json");
    public static void Run(Stream input, Stream output, string? testFolder = null)
    {
        bool ok = false;
        string? error = null;
        try
        {
            var header = new byte[4];
            input.ReadExactly(header);
            int length = BinaryPrimitives.ReadInt32LittleEndian(header);
            if (length <= 0 || length > MaxBytes) throw new InvalidDataException();
            byte[] bytes = new byte[length];
            input.ReadExactly(bytes);
            using var document = JsonDocument.Parse(bytes);
            var type = document.RootElement.GetProperty("type").GetString();
            if (type == "ping") { LinuxSecrets.Protect([]); WriteResponse(output, true, null); return; }
            if (type != "import") throw new InvalidDataException();
            var manifest = document.RootElement.GetProperty("manifest").Deserialize<CourseManifest>(Options) ?? throw new InvalidDataException();
            if (manifest.Aulas is not { Count: > 0 and <= 500 }) throw new InvalidDataException();
            manifest = CourseManifest.Validate(manifest);
            var folder = testFolder ?? Folder;
            LinuxSecrets.PrivateDirectory(folder);
            if (Directory.EnumerateFiles(folder, "*.bin").Take(100).Count() >= 100) throw new IOException();
            var path = Path.Combine(folder, DateTime.UtcNow.ToString("yyyyMMddHHmmss") + "-" + Guid.NewGuid().ToString("N") + ".bin");
            var encrypted = LinuxSecrets.Protect(JsonSerializer.SerializeToUtf8Bytes(manifest));
            using(var f=new FileStream(path+".tmp",new FileStreamOptions{Mode=FileMode.CreateNew,Access=FileAccess.Write,Share=FileShare.None,UnixCreateMode=UnixFileMode.UserRead|UnixFileMode.UserWrite})){f.Write(encrypted);f.Flush(true);}
            File.Move(path + ".tmp", path);
            ok = true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or CryptographicException or JsonException or FormatException or InvalidOperationException or KeyNotFoundException or ArgumentException or System.ComponentModel.Win32Exception or PlatformNotSupportedException) { error = "Mensagem inválida, caixa cheia ou acesso indisponível."; }
        WriteResponse(output, ok, error);
    }
    private static void WriteResponse(Stream output, bool ok, string? error)
    {
        var response = JsonSerializer.SerializeToUtf8Bytes(new { ok, protocol = 1, error });
        var size = new byte[4];
        BinaryPrimitives.WriteInt32LittleEndian(size, response.Length);
        output.Write(size); output.Write(response); output.Flush();
    }
    /// <summary>Quantas mensagens esperam, sem abrir nem descriptografar nenhuma.</summary>
    public static int Count(string? testFolder = null)
    {
        try { return Directory.Exists(testFolder ?? Folder) ? Directory.EnumerateFiles(testFolder ?? Folder, "*.bin").Take(100).Count() : 0; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return 0; }
    }
    public static List<InboxItem> Read(string? testFolder = null)
    {
        var result = new List<InboxItem>();
        var folder = testFolder ?? Folder;
        if (!Directory.Exists(folder)) return result;
        foreach (var path in Directory.EnumerateFiles(folder, "*.bin").OrderDescending().Take(100))
        {
            try
            {
                var data = LinuxSecrets.Unprotect(File.ReadAllBytes(path));
                var manifest = JsonSerializer.Deserialize<CourseManifest>(data, Options);
                if (manifest != null) result.Add(new(path, CourseManifest.Validate(manifest)));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or CryptographicException or JsonException or FormatException or System.ComponentModel.Win32Exception or PlatformNotSupportedException) { }
        }
        return result;
    }
    public static void Remove(InboxItem item) => File.Delete(item.Path);
}
internal sealed record InboxItem(string Path, CourseManifest Manifest)
{
    public override string ToString()=>Label;
    public string Label => $"{Manifest.Curso} · {Manifest.Aulas.Count} vídeos · {OutputFormats.Id(OutputFormats.Parse(Manifest.Formato)).ToUpperInvariant()}";
}
