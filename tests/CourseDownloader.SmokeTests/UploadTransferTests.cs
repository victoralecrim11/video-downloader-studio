using System.Net;
using System.Net.Http.Headers;
using CourseDownloader.Core;

static class UploadTransferTests
{
    public static async Task RunAsync(Action<bool, string> check)
    {
        check(UploadTransfer.ChunkSize % (256 * 1024) == 0, "bloco de envio múltiplo de 256 KB");
        check(UploadTransfer.RetryPause(0) == TimeSpan.FromSeconds(5) && UploadTransfer.RetryPause(4) == null, "retomada do envio tem limite de tentativas");
        check(UploadTransfer.IsNetworkFailure(new HttpRequestException()) && !UploadTransfer.IsNetworkFailure(new InvalidOperationException()), "só falha de rede é retomada");

        await Order(check);
        await Stop(check);
        await Failure(check);
        await Meter(check);
        await More(check);
        await Route(check);
        Pace(check);
        Ramp(check);
    }

    private static async Task More(Action<bool, string> check)
    {
        var gates = Enumerable.Range(0, 5).Select(_ => new TaskCompletionSource<bool>()).ToArray();
        var started = new List<int>();
        var finished = new List<int>();
        bool stopped = false;
        Func<bool> add = () => false;
        var run = UploadTransfer.RunAsync([0, 1, 2, 3, 4], 3, i => { started.Add(i); return gates[i].Task; },
            i => { finished.Add(i); return Task.CompletedTask; }, () => stopped, a => add = a);
        check(add() && started.SequenceEqual([0, 1, 2, 3]), "mais um vídeo entra na ordem da fila");
        stopped = true;
        check(!add() && started.Count == 4, "limite do YouTube impede aumentar os envios");
        stopped = false;
        check(add() && !add(), "sem vídeos na fila, não há o que acrescentar");
        gates[4].SetResult(true); gates[3].SetResult(true);
        await Task.Delay(50);
        check(!run.IsCompleted, "a fila espera todos os envios");
        foreach (var gate in gates[..3]) gate.SetResult(true);
        await run;
        check(finished.SequenceEqual([0, 1, 2, 3, 4]) && !add(), "envios acrescentados seguem a ordem das playlists");
    }

    private static async Task Route(Action<bool, string> check)
    {
        IPAddress wifi = new([10, 0, 0, 1]), cable = new([10, 0, 0, 2]);
        var route = new UploadRoute();
        check(!route.Check(wifi) && !route.Check(null) && !route.Check(cable) && !route.Check(wifi) && !route.Check(cable), "oscilação da rede não reinicia o envio");
        var old = route.Current;
        using var client = new HttpClient(new UploadMeterHandler(new Sink(Timeout.Infinite), _ => { }, TimeSpan.FromSeconds(30), () => route.Current));
        using var request = Chunk(0);
        var send = client.SendAsync(request);
        check(route.Check(cable) && !route.Current.IsCancellationRequested, "troca confirmada de rede reabre a conexão");
        try { await send.WaitAsync(TimeSpan.FromSeconds(10)); check(false, "envio pela rede antiga é interrompido"); }
        catch (IOException ex) { check(old.IsCancellationRequested && ex is UploadRouteChangedException && UploadTransfer.IsNetworkFailure(ex), "envio pela rede antiga é interrompido e pode ser retomado"); }
    }

    private static void Pace(Action<bool, string> check)
    {
        const double MB = 1048576;
        var pace = new UploadPace();
        check(pace.Total(0) == 0 && pace.Rate("a", 0) == 0, "sem medida não há velocidade");
        pace.Report("a", 0, 0); pace.Report("b", 0, 0);
        for (int t = 1; t <= 60; t++) { pace.Report("a", t, (long)(t * MB)); pace.Report("b", t, (long)(2 * t * MB)); }
        check(Math.Abs(pace.Rate("a", 60) - MB) < 1 && Math.Abs(pace.Total(60) - 3 * MB) < 1, "velocidade por vídeo e total");
        for (int t = 61; t <= 80; t++) pace.Report("a", t, (long)(60 * MB + (t - 60) * 10 * MB));
        check(Math.Abs(pace.Rate("a", 80) - 10 * MB) < 1 && pace.Rate("b", 80) == 0, "velocidade recente ignora o trecho antigo e mostra envio parado");
        pace.Report("a", 80, 0);
        check(pace.Rate("a", 80) > 0 && Math.Abs(pace.Rate("a", 80) - 10 * MB) < 1, "voltar a posição não conta como envio");
        pace.Reset(80);
        check(pace.Total(82) == 0, "outra rede recomeça a medição");
        check(UploadMonitor.Describe(0.84 * MB, true, true).Contains("Wi-Fi lento") && !UploadMonitor.Describe(0.84 * MB, false, true).Contains("Wi-Fi")
            && !UploadMonitor.Describe(12 * MB, true, true).Contains("Wi-Fi") && UploadMonitor.Describe(0, true, true) == "", "aviso só no Wi-Fi lento");
    }

    private static void Ramp(Action<bool, string> check)
    {
        // Cada conexão limitada: o total cresce junto. Internet no limite: não cresce.
        int Run(Func<int, double> total)
        {
            int active = UploadTransfer.Parallel;
            var ramp = new UploadRamp(active);
            for (int t = 0; t < 600; t += 2) if (ramp.ShouldAdd(t, total(active))) active++;
            return active;
        }
        check(Run(n => n * 300_000) == UploadRamp.Max, "conexões limitadas usam até seis vídeos");
        check(Run(_ => 12_000_000) == UploadTransfer.Parallel + 1, "internet no limite para de aumentar");
        check(Run(_ => 0) == UploadTransfer.Parallel, "sem medida não aumenta");
        check(UploadRamp.Settle > UploadPace.Window, "decisão compara só o efeito da última mudança");
    }

    private static async Task Order(Action<bool, string> check)
    {
        var gates = Enumerable.Range(0, 5).Select(_ => new TaskCompletionSource<bool>()).ToArray();
        var started = new List<int>();
        var finished = new List<int>();
        int active = 0, peak = 0;
        var run = UploadTransfer.RunAsync([0, 1, 2, 3, 4], 3, async i =>
        {
            lock (started) { started.Add(i); peak = Math.Max(peak, ++active); }
            var result = await gates[i].Task;
            lock (started) active--;
            return result;
        }, i => { finished.Add(i); return Task.CompletedTask; }, () => false);
        check(started.SequenceEqual([0, 1, 2]), "três envios começam juntos, na ordem da fila");
        // Os últimos terminam antes; o item 3 não foi enviado.
        gates[2].SetResult(true); gates[1].SetResult(true); gates[4].SetResult(true); gates[3].SetResult(false);
        await Task.Delay(50);
        check(finished.Count == 0, "associação espera o primeiro da fila");
        gates[0].SetResult(true);
        await run;
        check(finished.SequenceEqual([0, 1, 2, 4]) && peak == 3, "associação segue a ordem da fila e pula o que não foi enviado");
    }

    private static async Task Stop(Action<bool, string> check)
    {
        bool stopped = false;
        var gate = new TaskCompletionSource<bool>();
        var started = new List<int>();
        var finished = new List<int>();
        var run = UploadTransfer.RunAsync([0, 1, 2, 3], 2, i =>
        {
            started.Add(i);
            if (i != 0) return gate.Task;
            stopped = true;
            return Task.FromResult(false);
        }, i => { finished.Add(i); return Task.CompletedTask; }, () => stopped);
        gate.SetResult(true);
        await run;
        check(!started.Contains(2) && !started.Contains(3), "limite impede novos envios");
        check(started.Count == 1 ? finished.Count == 0 : finished.SequenceEqual([1]), "envio em andamento termina e é associado");
    }

    private static async Task Failure(Action<bool, string> check)
    {
        var gate = new TaskCompletionSource<bool>();
        bool secondDone = false;
        var run = UploadTransfer.RunAsync([0, 1, 2], 2, async i =>
        {
            if (i == 0) { await Task.Yield(); throw new OperationCanceledException(); }
            if (i == 2) throw new InvalidOperationException("não deveria começar");
            await gate.Task; secondDone = true; return true;
        }, _ => Task.CompletedTask, () => false);
        await Task.Delay(50);
        check(!run.IsCompleted, "erro espera os envios em andamento terminarem");
        gate.SetResult(true);
        try { await run; check(false, "erro do envio é repassado"); }
        catch (OperationCanceledException) { check(secondDone, "erro do envio é repassado depois que tudo parou"); }
    }

    private static async Task Meter(Action<bool, string> check)
    {
        var reports = new List<long>();
        using (var client = new HttpClient(new UploadMeterHandler(new Sink(0), reports.Add, TimeSpan.FromSeconds(10))))
        {
            using var request = Chunk(1000);
            using var response = await client.SendAsync(request);
            check(reports.Count > 0 && reports.SequenceEqual(reports.Order()) && reports[0] > 1000 && reports[^1] <= 1000 + Parts * PartSize, "progresso do envio conta a partir do início do bloco");
            check(request.Content is PartsContent, "conteúdo original é devolvido para o SDK repetir o pedido");
        }
        // O bloco leva mais que o limite, mas nunca fica parado; depois o servidor para de ler.
        using (var client = new HttpClient(new UploadMeterHandler(new Sink(0), _ => { }, TimeSpan.FromMilliseconds(600))))
        using (var request = Chunk(0))
        using (var response = await client.SendAsync(request))
            check(response.IsSuccessStatusCode, "bloco lento não é cortado enquanto avança");
        using (var client = new HttpClient(new UploadMeterHandler(new Sink(Timeout.Infinite), _ => { }, TimeSpan.FromMilliseconds(300))))
        using (var request = Chunk(0))
        {
            try { await client.SendAsync(request); check(false, "conexão parada é interrompida"); }
            catch (IOException) { check(true, "conexão parada é interrompida como falha de rede"); }
        }
    }

    private const int Parts = 10, PartSize = 4096;
    private static HttpRequestMessage Chunk(long start)
    {
        var content = new PartsContent();
        content.Headers.ContentRange = new ContentRangeHeaderValue(start, start + Parts * PartSize - 1, 1_000_000);
        return new HttpRequestMessage(HttpMethod.Put, "http://synthetic.invalid/") { Content = content };
    }
    private sealed class PartsContent : HttpContent
    {
        protected override async Task SerializeToStreamAsync(Stream stream, TransportContext? context)
        {
            for (int i = 0; i < Parts; i++) await stream.WriteAsync(new byte[PartSize]);
        }
        protected override bool TryComputeLength(out long length) { length = Parts * PartSize; return true; }
    }

    private sealed class Sink(int stall) : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            await request.Content!.CopyToAsync(new SlowStream(), token);
            if (stall != 0) await Task.Delay(stall, token);
            return new HttpResponseMessage(HttpStatusCode.OK);
        }
    }
    private sealed class SlowStream : MemoryStream
    {
        public override async ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken token = default) => await Task.Delay(100, token);
    }
}
