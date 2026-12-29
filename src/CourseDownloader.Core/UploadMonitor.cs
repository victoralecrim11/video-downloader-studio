using System.Diagnostics;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;

namespace CourseDownloader.Core;

/// <summary>Velocidade recente do envio, por vídeo e no total. A média desde o início esconde uma rede que mudou.</summary>
public sealed class UploadPace
{
    /// <summary>Período considerado, em segundos.</summary>
    public const double Window = 15;
    private readonly List<(double Time, object Key, long Bytes)> samples = [];
    private readonly Dictionary<object, (double Start, long Position)> items = [];
    private double? start;

    /// <summary>Registra até que byte do arquivo o envio chegou. A posição volta atrás quando um trecho é repetido.</summary>
    public void Report(object key, double now, long position)
    {
        start ??= now;
        if (!items.TryGetValue(key, out var item)) item = (now, 0);
        if (position > item.Position) samples.Add((now, key, position - item.Position));
        items[key] = (item.Start, position);
    }
    public double Rate(object key, double now) => items.TryGetValue(key, out var item) ? Rate(now, item.Start, key) : 0;
    public double Total(double now) => start is double first ? Rate(now, first, null) : 0;
    /// <summary>Recomeça a medição, por exemplo em outra rede, sem perder a posição de cada vídeo.</summary>
    public void Reset(double now)
    {
        samples.Clear();
        if (start != null) start = now;
        foreach (var key in items.Keys.ToList()) items[key] = (now, items[key].Position);
    }
    private double Rate(double now, double first, object? key)
    {
        samples.RemoveAll(s => s.Time <= now - Window);
        double seconds = Math.Min(Window, now - first);
        return seconds < 1 ? 0 : samples.Where(s => key == null || s.Key.Equals(key)).Sum(s => s.Bytes) / seconds;
    }
}

/// <summary>
/// Decide quando vale enviar mais um vídeo ao mesmo tempo. Em redes que limitam cada conexão, mais conexões somam velocidade;
/// com a internet já no limite, o total não sobe e a quantidade para de crescer.
/// </summary>
public sealed class UploadRamp(int active)
{
    public const int Max = 6;
    /// <summary>Segundos entre as decisões; maior que o período da medição, para comparar só o efeito da última mudança.</summary>
    public const double Settle = 20;
    /// <summary>Ganho mínimo no total para continuar aumentando.</summary>
    public const double Gain = 1.15;
    private double? since, before;
    private bool done;

    public bool ShouldAdd(double now, double total)
    {
        if (done || active >= Max || total <= 0) return false;
        since ??= now;
        if (now - since < Settle) return false;
        if (before is double previous && total < previous * Gain) { done = true; return false; }
        before = total; since = now; active++;
        return true;
    }
    public void Stop() => done = true;
    public void Reset() { since = null; before = null; done = false; }
}

/// <summary>
/// Percebe quando o computador passa a usar outra rede. Uma conexão já aberta continua na rede antiga,
/// então conectar o cabo no meio do envio não aceleraria nada sem reabrir a conexão.
/// </summary>
public sealed class UploadRoute
{
    private CancellationTokenSource source = new();
    private IPAddress? known, candidate;

    /// <summary>Cancelado quando a rede em uso na hora da leitura deixa de ser a atual.</summary>
    public CancellationToken Current => source.Token;

    /// <summary>Informa o endereço local em uso. Só considera a troca depois de duas leituras iguais, para ignorar oscilações.</summary>
    public bool Check(IPAddress? address)
    {
        if (address == null || address.Equals(known)) { candidate = null; return false; }
        if (known == null) { known = address; return false; }
        if (!address.Equals(candidate)) { candidate = address; return false; }
        known = address; candidate = null;
        var old = source;
        source = new();
        _ = old.CancelAsync();
        return true;
    }

    /// <summary>Endereço local que o sistema usa para sair para a internet. Escolher a rota não envia nenhum dado.</summary>
    public static IPAddress? LocalAddress()
    {
        try
        {
            using var socket = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
            socket.Connect(new IPAddress([8, 8, 8, 8]), 443);
            return (socket.LocalEndPoint as IPEndPoint)?.Address;
        }
        catch (SocketException) { return null; }
    }

    public static bool IsWireless(IPAddress? address)
    {
        if (address == null) return false;
        try
        {
            var network = NetworkInterface.GetAllNetworkInterfaces()
                .FirstOrDefault(n => n.GetIPProperties().UnicastAddresses.Any(a => a.Address.Equals(address)));
            // No Linux o .NET informa Ethernet também para o Wi-Fi.
            return network != null && (network.NetworkInterfaceType == NetworkInterfaceType.Wireless80211 ||
                OperatingSystem.IsLinux() && Directory.Exists($"/sys/class/net/{network.Name}/wireless"));
        }
        catch (NetworkInformationException) { return false; }
    }
}

/// <summary>Acompanha uma fila de envio: velocidade recente, quantidade de vídeos ao mesmo tempo e troca de rede.</summary>
public sealed class UploadMonitor
{
    /// <summary>Abaixo disto, em bytes por segundo, o Wi-Fi é apontado como provável causa da demora.</summary>
    public const double SlowWireless = 3 * 1048576;
    private readonly Stopwatch clock = Stopwatch.StartNew();
    private readonly UploadPace pace = new();
    private readonly UploadRamp ramp = new(UploadTransfer.Parallel);
    private readonly UploadRoute route = new();
    private bool wireless;

    public CancellationToken Route => route.Current;
    public void Report(object key, long position) => pace.Report(key, clock.Elapsed.TotalSeconds, position);
    public double Rate(object key) => pace.Rate(key, clock.Elapsed.TotalSeconds);
    /// <summary>Complemento da linha de situação; vazio enquanto não há medida.</summary>
    public string Summary => Describe(pace.Total(clock.Elapsed.TotalSeconds), wireless, clock.Elapsed.TotalSeconds > UploadRamp.Settle);

    public static string Describe(double total, bool wireless, bool settled) => total <= 0 ? "" :
        $" · {total / 1048576:0.00} MB/s no total" +
        (wireless && settled && total < SlowWireless ? " · Wi-Fi lento: se puder, conecte o cabo de rede; o envio continua de onde está" : "");

    /// <summary>
    /// Roda até <paramref name="stop"/>. <paramref name="add"/> começa mais um vídeo e devolve false quando a fila acabou;
    /// <paramref name="refresh"/> atualiza a tela a cada medida.
    /// </summary>
    public async Task WatchAsync(Func<bool> add, Action refresh, CancellationToken stop)
    {
        var address = UploadRoute.LocalAddress();
        route.Check(address);
        try
        {
            wireless = await Task.Run(() => UploadRoute.IsWireless(address), stop);
            while (true)
            {
                await Task.Delay(TimeSpan.FromSeconds(2), stop);
                address = UploadRoute.LocalAddress();
                if (route.Check(address))
                {
                    pace.Reset(clock.Elapsed.TotalSeconds); ramp.Reset();
                    wireless = await Task.Run(() => UploadRoute.IsWireless(address), stop);
                }
                double now = clock.Elapsed.TotalSeconds;
                if (ramp.ShouldAdd(now, pace.Total(now)) && !add()) ramp.Stop();
                refresh();
            }
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested) { }
    }
}
