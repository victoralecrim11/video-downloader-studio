using System.Diagnostics;
using System.Net;

namespace CourseDownloader.Core;

/// <summary>Limites do envio ao YouTube: blocos grandes e mais de um vídeo por vez.</summary>
public static class UploadTransfer
{
    /// <summary>Vídeos enviados ao mesmo tempo no início; <see cref="UploadRamp"/> aumenta quando isso acelera o total.</summary>
    public const int Parallel = 3;
    /// <summary>
    /// O SDK do Google espera uma resposta do servidor a cada bloco, e o padrão é 10 MB.
    /// O bloco inteiro fica na memória, então 64 MB por vídeo limita o uso a cerca de 384 MB com seis vídeos.
    /// O valor precisa ser múltiplo de 256 KB.
    /// </summary>
    public const int ChunkSize = 64 * 1024 * 1024;
    /// <summary>Tempo sem enviar nada até considerar a conexão parada.</summary>
    public static readonly TimeSpan Idle = TimeSpan.FromSeconds(100);
    private static readonly int[] PauseSeconds = [5, 15, 30, 60];

    /// <summary>Espera antes de retomar depois de N falhas seguidas sem avanço; nulo quando é hora de desistir.</summary>
    public static TimeSpan? RetryPause(int failures) =>
        failures < PauseSeconds.Length ? TimeSpan.FromSeconds(PauseSeconds[failures]) : null;

    /// <summary>Só falhas de rede: o servidor recusar o vídeo não é motivo para repetir.</summary>
    public static bool IsNetworkFailure(Exception? error) => error is IOException or HttpRequestException;

    /// <summary>
    /// Executa <paramref name="transfer"/> em até <paramref name="parallel"/> itens por vez, começando na ordem da lista,
    /// e <paramref name="finish"/> um por vez, sempre na ordem da lista, para os itens em que a transferência devolveu true.
    /// Depois que <paramref name="stopped"/> fica verdadeiro, ou de um erro, nenhum item novo começa, mas os que já
    /// começaram terminam: ao retornar, não há transferência em andamento.
    /// <paramref name="started"/> recebe uma função que começa mais um item ao mesmo tempo e devolve false se não houver outro.
    /// </summary>
    public static async Task RunAsync<T>(IReadOnlyList<T> items, int parallel, Func<T, Task<bool>> transfer,
        Func<T, Task> finish, Func<bool> stopped, Action<Func<bool>>? started = null)
    {
        var results = items.Select(_ => new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously)).ToArray();
        int next = -1;
        bool failed = false;
        async Task Worker()
        {
            while (true)
            {
                int index = Interlocked.Increment(ref next);
                if (index >= items.Count) return;
                if (Volatile.Read(ref failed) || stopped()) { results[index].SetResult(false); continue; }
                try { results[index].SetResult(await transfer(items[index])); }
                catch (Exception ex) { Volatile.Write(ref failed, true); results[index].SetException(ex); }
            }
        }
        var workers = Enumerable.Range(0, Math.Clamp(parallel, 1, Math.Max(1, items.Count))).Select(_ => Worker()).ToList();
        bool closed = false;
        bool Add()
        {
            lock (workers)
            {
                if (closed || Volatile.Read(ref failed) || stopped() || Volatile.Read(ref next) >= items.Count - 1) return false;
                workers.Add(Worker());
                return true;
            }
        }
        try
        {
            started?.Invoke(Add);
            for (int i = 0; i < items.Count; i++)
                if (await results[i].Task) await finish(items[i]);
        }
        finally
        {
            Volatile.Write(ref failed, true);
            Task all;
            lock (workers) { closed = true; all = Task.WhenAll(workers); }
            await all;
            foreach (var result in results) _ = result.Task.Exception;
        }
    }
}

/// <summary>O computador passou a usar outra rede; o envio continua por ela, de onde parou.</summary>
public sealed class UploadRouteChangedException(Exception inner) : IOException("A rede mudou durante o envio.", inner);

/// <summary>
/// Informa os bytes do arquivo conforme saem para a rede e interrompe a requisição que fica parada.
/// Substitui o tempo limite total do HttpClient, que cortaria um bloco grande em uma internet lenta.
/// <paramref name="route"/> também interrompe a requisição quando o computador passa a usar outra rede.
/// </summary>
public sealed class UploadMeterHandler(HttpMessageHandler inner, Action<long> sent, TimeSpan idle, Func<CancellationToken>? route = null) : DelegatingHandler(inner)
{
    private static readonly TimeSpan Interval = TimeSpan.FromMilliseconds(500);

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
    {
        var network = route?.Invoke() ?? CancellationToken.None;
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(token, network);
        limit.CancelAfter(idle);
        var original = request.Content;
        if (original?.Headers.ContentRange?.From is long start) request.Content = new MeteredContent(original, start, this, limit);
        try { return await base.SendAsync(request, limit.Token).ConfigureAwait(false); }
        catch (Exception ex) when (limit.IsCancellationRequested && !token.IsCancellationRequested)
        {
            if (network.IsCancellationRequested) throw new UploadRouteChangedException(ex);
            throw new IOException("A conexão ficou parada durante o envio.", ex);
        }
        // O SDK pode reenviar o mesmo pedido, por exemplo depois de renovar o acesso.
        finally { request.Content = original; }
    }

    private sealed class MeteredContent : HttpContent
    {
        private readonly HttpContent content;
        private readonly long start;
        private readonly UploadMeterHandler owner;
        private readonly CancellationTokenSource limit;
        public MeteredContent(HttpContent content, long start, UploadMeterHandler owner, CancellationTokenSource limit)
        {
            this.content = content; this.start = start; this.owner = owner; this.limit = limit;
            foreach (var header in content.Headers) Headers.TryAddWithoutValidation(header.Key, header.Value);
        }
        protected override bool TryComputeLength(out long length)
        {
            length = content.Headers.ContentLength ?? 0;
            return content.Headers.ContentLength != null;
        }
        protected override Task SerializeToStreamAsync(Stream stream, TransportContext? context) =>
            SerializeToStreamAsync(stream, context, CancellationToken.None);
        protected override Task SerializeToStreamAsync(Stream stream, TransportContext? context, CancellationToken token) =>
            content.CopyToAsync(new MeteredStream(stream, start, owner, limit), context, token);
    }

    private sealed class MeteredStream(Stream target, long position, UploadMeterHandler owner, CancellationTokenSource limit) : Stream
    {
        private long position = position;
        private readonly Stopwatch clock = Stopwatch.StartNew();
        private void Count(int bytes)
        {
            position += bytes;
            limit.CancelAfter(owner.Idle);
            if (clock.Elapsed < Interval) return;
            clock.Restart();
            owner.Sent(position);
        }
        public override async ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken token = default)
        {
            await target.WriteAsync(buffer, token).ConfigureAwait(false);
            Count(buffer.Length);
        }
        public override Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken token) =>
            WriteAsync(buffer.AsMemory(offset, count), token).AsTask();
        public override void Write(byte[] buffer, int offset, int count) { target.Write(buffer, offset, count); Count(count); }
        public override void Flush() => target.Flush();
        public override Task FlushAsync(CancellationToken token) => target.FlushAsync(token);
        public override bool CanRead => false;
        public override bool CanSeek => false;
        public override bool CanWrite => true;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
    }

    private TimeSpan Idle => idle;
    private void Sent(long position) => sent(position);
}
