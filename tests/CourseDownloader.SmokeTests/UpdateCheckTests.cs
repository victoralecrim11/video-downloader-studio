using System.Net;
using System.Net.Http;
using CourseDownloader.Core;

/// <summary>Consulta de atualização pelo endereço público de download, sem a API do GitHub.</summary>
static class UpdateCheckTests
{
    private sealed class Stub(Func<string, HttpResponseMessage> answer) : HttpMessageHandler
    {
        public readonly List<string> Seen = [];
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            var url = request.RequestUri!.AbsoluteUri;
            Seen.Add(url);
            return Task.FromResult(answer(url));
        }
    }

    private const string Asset = "video-downloader-studio-linux-x64.pkg.tar.zst";
    private const string Folder = ReleaseUpdater.ReleasesPage + "/download/v2.0.0/";
    private static readonly string Hash = new('a', 64);
    private static readonly string OtherHash = new('b', 64);

    private static HttpResponseMessage Redirect(string location)
    {
        var response = new HttpResponseMessage(HttpStatusCode.Found);
        response.Headers.Location = new Uri(location);
        return response;
    }

    private static async Task<(ReleaseCheckResult? Result, List<string> Seen)> Run(string location, string sums, Version? current = null, bool packageMissing = false)
    {
        var stub = new Stub(url =>
            url == ReleaseUpdater.LatestSums ? Redirect(location) :
            url == Folder + "SHA256SUMS.txt" ? new(HttpStatusCode.OK) { Content = new StringContent(sums) } :
            url.StartsWith(Folder, StringComparison.Ordinal) && !packageMissing ? new(HttpStatusCode.OK) { Content = new ByteArrayContent(new byte[42]) } :
            new(HttpStatusCode.NotFound));
        using var client = new HttpClient(stub);
        return (await ReleaseUpdater.CheckDirectAsync(current ?? new Version(1, 1, 0, 0), Asset, CancellationToken.None, client, client), stub.Seen);
    }

    private static void Watch(Action<bool, string> check)
    {
        var start = new DateTimeOffset(2026, 12, 29, 12, 52, 0, TimeSpan.Zero);
        var installed = new Version(1, 1, 78, 0);
        ReleaseCheckResult Found(int build) => new(ReleaseCheckState.Available, new(new Version(1, 1, build), Asset, new Uri(Folder + Asset), Hash, 42));
        var watch = new UpdateWatch();
        check(!watch.Due(start) && watch.Notice(installed) == null, "Update watch waits for the startup check");
        watch.Record(new(ReleaseCheckState.NoCompatibleUpdate), start);
        check(!watch.Due(start.AddMinutes(14)) && watch.Due(start.AddMinutes(15)), "Update check repeats while the Studio stays open");
        check(!watch.Due(start.AddMinutes(4), true) && watch.Due(start.AddMinutes(5), true), "Returning to the window checks sooner");
        check(watch.Due(start.AddHours(-3)), "Clock moved back does not stop update checks");
        watch.Record(new(ReleaseCheckState.NetworkError), start);
        check(!watch.Due(start.AddMinutes(1)) && watch.Due(start.AddMinutes(2)), "Failed update check is retried soon");
        watch.Record(Found(79), start);
        check(watch.HasUpdate && watch.Notice(installed) == "Nova versão 1.1.79 disponível. Você está na 1.1.78.", "Version published while open is announced");
        watch.Record(new(ReleaseCheckState.TimedOut), start);
        check(watch.Notice(installed) != null, "Transient failure keeps the update notice");
        watch.Dismiss();
        watch.Record(Found(79), start);
        check(watch.HasUpdate && watch.Notice(installed) == null, "Dismissed version stays hidden");
        watch.Record(Found(80), start);
        check(watch.Notice(installed) != null, "Newer version shows the notice again");
    }

    public static async Task RunAsync(Action<bool, string> check)
    {
        Watch(check);
        const string latest = Folder + "SHA256SUMS.txt";
        var sums = $"{OtherHash}  video-downloader-studio-linux-amd64.deb\n{Hash}  {Asset}\n";

        var found = await Run(latest, sums);
        check(found.Result is { State: ReleaseCheckState.Available, Update: { Size: 42 } u } && u.Version == new Version(2, 0, 0) &&
            u.Sha256 == Hash && u.AssetName == Asset && u.DownloadUrl.AbsoluteUri == Folder + Asset, "Update found through the public download address");
        check(found.Seen.Count == 3 && found.Seen.All(x => !x.Contains("api.github.com")), "Update check does not use the GitHub API quota");

        var same = await Run(latest, sums, new Version(2, 0, 0, 0));
        check(same.Result?.State == ReleaseCheckState.NoCompatibleUpdate && same.Seen.Count == 1, "Current version answered with a single request");
        check((await Run(latest, sums, new Version(2, 1, 0))).Result?.State == ReleaseCheckState.NoCompatibleUpdate, "Public address never downgrades");
        check((await Run(latest, $"{Hash}  video-downloader-studio-linux-amd64.deb\n")).Result?.State == ReleaseCheckState.NoCompatibleUpdate, "Release without this format is not offered");

        check((await Run(latest.Replace("victoralecrim11", "untrusted"), sums)).Result == null, "Redirect to another repository ignored");
        check((await Run(latest.Replace("v2.0.0", "v2.0.0-beta"), sums)).Result == null, "Unexpected tag ignored");
        check((await Run(latest, sums, packageMissing: true)).Result == null, "Missing package falls back to the API");
        using (var limited = new HttpClient(new Stub(_ => new(HttpStatusCode.TooManyRequests))))
            check(await ReleaseUpdater.CheckDirectAsync(new Version(1, 1, 0), Asset, CancellationToken.None, limited, limited) == null, "Refused download falls back to the API");

        var legacy = "CourseDownloaderStudio-linux-x64.pkg.tar.zst";
        check(ReleaseUpdater.FindChecksum($"{OtherHash}  {legacy}\r\n{Hash} *{Asset}\r\n", Asset) == (Asset, Hash), "Current asset name preferred in checksums");
        check(ReleaseUpdater.FindChecksum($"{OtherHash}  {legacy}\n", Asset) == (legacy, OtherHash), "Legacy asset name accepted in checksums");
        check(ReleaseUpdater.FindChecksum($"{Hash[..60]}zzzz  {Asset}\nnot a checksum\n", Asset) == null, "Malformed checksum ignored");

        // Optional: real check against the published release (network).
        if (Environment.GetEnvironmentVariable("COURSE_STUDIO_TEST_LIVE_UPDATE") == "1")
        {
            foreach (var name in new[] { "win-x64-single.exe", "win-x64-multi.zip", "linux-x64-single", "linux-x64.tar.gz", "linux-x64.pkg.tar.zst", "linux-amd64.deb" })
            {
                var live = await ReleaseUpdater.CheckAsync(new Version(1, 1, 0), "video-downloader-studio-" + name, CancellationToken.None);
                Console.WriteLine($"LIVE {name}: {live.State} {live.Update}");
                check(live.State == ReleaseCheckState.Available, "Live update check: " + name);
            }
        }
    }
}
