using System.Diagnostics;
using System.Runtime.InteropServices;

namespace CourseDownloader.Core;

/// <summary>
/// Pede a um processo de linha de comando que termine como se o usuário tivesse apertado Ctrl+C,
/// para o motor fechar o arquivo gravado (yt-dlp manda "q" ao FFmpeg, que grava o buffer pendente).
/// Quando não é possível, quem chama encerra o processo à força.
/// </summary>
public static class ProcessInterrupt
{
    private const int SigInt = 2;
    private const uint CtrlCEvent = 0;
    // AttachConsole vale para o processo inteiro: um pedido por vez.
    private static readonly SemaphoreSlim ConsoleLock = new(1, 1);

    [DllImport("libc", EntryPoint = "kill", SetLastError = true)]
    private static extern int UnixKill(int pid, int signal);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool AttachConsole(uint processId);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool FreeConsole();
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool SetConsoleCtrlHandler(IntPtr handler, bool add);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GenerateConsoleCtrlEvent(uint ctrlEvent, uint processGroupId);

    /// <summary>
    /// Envia o pedido de interrupção e espera o processo sair até <paramref name="timeout"/>.
    /// Retorna true se ele saiu sozinho; false se continua rodando (ou não foi possível pedir).
    /// </summary>
    public static async Task<bool> RequestAsync(Process process, TimeSpan timeout)
    {
        try
        {
            if (process.HasExited) return true;
            if (OperatingSystem.IsWindows()) return await RequestWindowsAsync(process, timeout).ConfigureAwait(false);
            if (UnixKill(process.Id, SigInt) != 0) return false;
            return await WaitAsync(process, timeout).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is InvalidOperationException or DllNotFoundException or EntryPointNotFoundException or System.ComponentModel.Win32Exception)
        { return false; }
    }

    private static async Task<bool> RequestWindowsAsync(Process process, TimeSpan timeout)
    {
        await ConsoleLock.WaitAsync().ConfigureAwait(false);
        try
        {
            // O motor roda com CreateNoWindow: tem um console próprio, sem janela. Este app (sem console)
            // se anexa a ele, ignora o Ctrl+C para si mesmo e envia o evento a todos os processos desse console.
            if (!AttachConsole((uint)process.Id)) return false;
            SetConsoleCtrlHandler(IntPtr.Zero, true);
            bool sent;
            try { sent = GenerateConsoleCtrlEvent(CtrlCEvent, 0); }
            finally { FreeConsole(); }
            var exited = sent && await WaitAsync(process, timeout).ConfigureAwait(false);
            // O evento chega de forma assíncrona; só volta a aceitar Ctrl+C depois que ele foi entregue.
            if (!exited) await Task.Delay(500).ConfigureAwait(false);
            SetConsoleCtrlHandler(IntPtr.Zero, false);
            return exited;
        }
        finally { ConsoleLock.Release(); }
    }

    private static async Task<bool> WaitAsync(Process process, TimeSpan timeout)
    {
        try { await process.WaitForExitAsync().WaitAsync(timeout).ConfigureAwait(false); return true; }
        catch (TimeoutException) { return false; }
    }
}
