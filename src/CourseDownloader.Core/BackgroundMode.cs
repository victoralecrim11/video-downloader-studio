using System.IO.Pipes;

namespace CourseDownloader.Core;

/// <summary>Trabalhos que continuam quando a janela do Studio é fechada.</summary>
[Flags]
public enum BackgroundWork { None = 0, Capture = 1, Detection = 2, Download = 4, Upload = 8 }

/// <summary>Regras do segundo plano, iguais no Windows e no Linux: fechar com trabalho em andamento esconde as janelas e deixa um ícone perto do relógio.</summary>
public static class BackgroundMode
{
    public const string AppName = "Video Downloader Studio";
    public const string OpenLabel = "Abrir o Studio";
    public const string QuitLabel = "Encerrar o Studio";
    public const string QuitTitle = "Encerrar o Studio";
    public const string QuitConfirm = "Encerrar agora";
    public const string Quitting = "Parando o trabalho em andamento para encerrar...";
    public const string QuitBlocked = "O trabalho em andamento ainda não parou. Tente encerrar de novo em alguns segundos.";
    public const string Finished = "O trabalho em segundo plano terminou. Abra o Studio para ver o resultado.";

    public static string Describe(BackgroundWork work)
    {
        var parts = new List<string>();
        if (work.HasFlag(BackgroundWork.Capture)) parts.Add("capturando vídeos");
        if (work.HasFlag(BackgroundWork.Detection)) parts.Add("detectando vídeos");
        if (work.HasFlag(BackgroundWork.Download)) parts.Add("baixando vídeos");
        if (work.HasFlag(BackgroundWork.Upload)) parts.Add("enviando ao YouTube");
        return parts.Count switch { 0 => "", 1 => parts[0], _ => string.Join(", ", parts[..^1]) + " e " + parts[^1] };
    }
    public static string Tip(BackgroundWork work) => work == BackgroundWork.None ? AppName + ": trabalho terminado" : AppName + ": " + Describe(work);
    public static string Started(BackgroundWork work) => $"O Studio continua {Describe(work)}. Para voltar, clique no ícone perto do relógio ou abra o Studio de novo.";
    /// <summary>Sem ícone para reabrir, esconder deixaria o Studio sem janela nenhuma.</summary>
    public static string Minimized(BackgroundWork work) => $"O Studio continua {Describe(work)}. Este sistema não mostra ícones perto do relógio, por isso as janelas foram só minimizadas.";
    public static string QuitQuestion(BackgroundWork work) =>
        $"O Studio está {Describe(work)}. Encerrar agora interrompe o trabalho, e os vídeos capturados que ainda não foram para a tabela se perdem.";
}

/// <summary>Abrir o Studio de novo mostra o que já está aberto, mesmo em segundo plano, em vez de iniciar outro.</summary>
public sealed class SingleInstance : IDisposable
{
    private readonly CancellationTokenSource stop = new();

    /// <summary>Um canal por usuário; no Windows, também por sessão, como o mutex do Studio.</summary>
    public static string ChannelName
    {
        get
        {
            var user = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(Environment.UserName)))[..12];
            return "CourseDownloaderStudio.Open." + user + (OperatingSystem.IsWindows() ? "." + System.Diagnostics.Process.GetCurrentProcess().SessionId : "");
        }
    }

    /// <summary>Pede ao Studio já aberto que apareça. False quando não há nenhum.</summary>
    public static bool AskToOpen(string channel, TimeSpan patience)
    {
        try
        {
            using var client = new NamedPipeClientStream(".", channel, PipeDirection.Out, PipeOptions.CurrentUserOnly);
            client.Connect((int)patience.TotalMilliseconds);
            client.WriteByte(1);
            return true;
        }
        catch (Exception ex) when (ex is TimeoutException or IOException or UnauthorizedAccessException) { return false; }
    }

    /// <summary>Atende os pedidos até o fim do programa; <paramref name="open"/> roda fora da thread da tela.</summary>
    public static SingleInstance Listen(string channel, Action open)
    {
        var instance = new SingleInstance();
        _ = Task.Run(() => instance.Serve(channel, open));
        return instance;
    }

    private async Task Serve(string channel, Action open)
    {
        var request = new byte[1];
        while (!stop.IsCancellationRequested)
        {
            try
            {
                await using var server = new NamedPipeServerStream(channel, PipeDirection.In, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                while (true)
                {
                    // O mesmo canal atende todos os pedidos: recriá-lo perderia o que chegasse no intervalo.
                    await server.WaitForConnectionAsync(stop.Token);
                    try { if (await server.ReadAsync(request, stop.Token) > 0) open(); }
                    finally { server.Disconnect(); }
                }
            }
            catch (OperationCanceledException) { return; }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Canal ocupado ou recusado: tenta de novo sem prender o programa.
                try { await Task.Delay(TimeSpan.FromSeconds(1), stop.Token); } catch (OperationCanceledException) { return; }
            }
        }
    }

    public void Dispose() => stop.Cancel();
}
