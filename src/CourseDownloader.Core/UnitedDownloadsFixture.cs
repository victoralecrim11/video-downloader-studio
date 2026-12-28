using System.Net;
using System.Net.Sockets;
using System.Text;

namespace CourseDownloader.Core;

/// <summary>Curso sintético servido neste computador, para as verificações de interface (--verify-import e --verify-ui) baixarem e unirem de verdade.</summary>
public sealed class UnitedDownloadsFixture : IDisposable
{
    private readonly TcpListener server = new(IPAddress.Loopback, 0);
    private readonly byte[] video;
    private int requests;

    public string Root { get; } = Directory.CreateTempSubdirectory("studio-united-").FullName;
    public CourseManifest Manifest { get; }
    /// <summary>Enquanto falso, a aula 3 responde 404.</summary>
    public bool LastAvailable { get; set; }
    public int Requests => requests;
    public string Course => Path.Combine(Root, "Curso");
    public string Lesson(int order) => Path.Combine(Course, $"{order:D3} - Aula {order}.mp4");
    public string Temporary(int order) => Path.Combine(Course, UnitedDownloads.FolderName, Path.GetFileName(Lesson(order)));
    public string United(string name) => Path.Combine(Course, ".compilados", name + ".mp4");

    private UnitedDownloadsFixture(byte[] video)
    {
        this.video = video;
        server.Start();
        var port = ((IPEndPoint)server.LocalEndpoint).Port;
        Manifest = new("Curso", null, Enumerable.Range(1, 3).Select(i => new Lesson(i, $"Aula {i}", $"http://127.0.0.1:{port}/{i}.mp4", Modulo: i < 3 ? "Um" : "Dois")).ToList());
        _ = ServeAsync();
    }

    /// <summary>A aula 1 já está na pasta, como um vídeo do próprio usuário.</summary>
    public static async Task<UnitedDownloadsFixture> CreateAsync(string ffmpeg)
    {
        var folder = Directory.CreateTempSubdirectory("studio-united-source-").FullName;
        try
        {
            var path = Path.Combine(folder, "aula.mp4");
            await VideoCompiler.Run(ffmpeg, ["-v","error","-nostdin","-f","lavfi","-i","testsrc=s=320x180:r=30:d=4","-f","lavfi","-i","sine=duration=4",
                "-c:v","libx264","-preset","ultrafast","-pix_fmt","yuv420p","-c:a","aac","-movflags","+faststart",path], CancellationToken.None, true).ConfigureAwait(false);
            var fixture = new UnitedDownloadsFixture(await File.ReadAllBytesAsync(path).ConfigureAwait(false));
            Directory.CreateDirectory(fixture.Course);
            File.Copy(path, fixture.Lesson(1));
            return fixture;
        }
        finally { Directory.Delete(folder, true); }
    }

    private async Task ServeAsync()
    {
        try { while (true) _ = AnswerAsync(await server.AcceptTcpClientAsync().ConfigureAwait(false)); }
        catch (Exception ex) when (ex is SocketException or ObjectDisposedException) { }
    }

    private async Task AnswerAsync(TcpClient client)
    {
        using (client)
            try
            {
                Interlocked.Increment(ref requests);
                var stream = client.GetStream();
                using var reader = new StreamReader(stream, Encoding.ASCII, leaveOpen: true);
                var request = await reader.ReadLineAsync().ConfigureAwait(false) ?? "";
                while (await reader.ReadLineAsync().ConfigureAwait(false) is { Length: > 0 }) { }
                var body = request.Contains("/3.mp4", StringComparison.Ordinal) && !LastAvailable ? [] : video;
                await stream.WriteAsync(Encoding.ASCII.GetBytes($"HTTP/1.1 {(body.Length > 0 ? "200 OK" : "404 Not Found")}\r\nContent-Type: video/mp4\r\nContent-Length: {body.Length}\r\nConnection: close\r\n\r\n")).ConfigureAwait(false);
                await stream.WriteAsync(body).ConfigureAwait(false);
            }
            catch (IOException) { }
    }

    public void Dispose()
    {
        server.Stop();
        try { Directory.Delete(Root, true); } catch (IOException) { }
    }
}
