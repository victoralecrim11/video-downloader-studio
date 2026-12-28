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
