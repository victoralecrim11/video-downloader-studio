using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace CourseDownloader.Desktop;

/// <summary>
/// Traz uma janela do Studio para a frente depois que outro programa (o navegador da captura) estava em uso.
/// Só Activate() não basta: o Windows recusa o foco a um programa que não recebeu o último clique e apenas pisca a barra de tarefas.
/// </summary>
internal static class WindowFocus
{
    private const int Restore = 9;

    /// <summary>Abre no centro da janela de origem e depois solta a dona: com dona, minimizar o Studio levava a captura junto.</summary>
    internal static void ShowBeside(Window window, Window studio)
    {
        window.Owner = studio;
        window.Show();
        window.Owner = null;
        window.Activate();
    }

    internal static void BringToFront(Window window)
    {
        StudioTray.EnsureVisible(window); // em segundo plano: o Studio volta inteiro
        // Uma janela com dona fica escondida enquanto a dona está minimizada.
        if (window.Owner is { } owner) RestoreMinimized(owner);
        RestoreMinimized(window);
        var topmost = window.Topmost;
        window.Topmost = true; // sobe na pilha mesmo sem permissão de foco
        window.Topmost = topmost;
        window.Activate();
        var handle = new WindowInteropHelper(window).Handle;
        var foreground = GetForegroundWindow();
        if (handle == IntPtr.Zero || foreground == handle || foreground == IntPtr.Zero) return;
        var other = GetWindowThreadProcessId(foreground, IntPtr.Zero);
        var current = GetCurrentThreadId();
        if (other == 0 || other == current || !AttachThreadInput(current, other, true)) return;
        try { SetForegroundWindow(handle); }
        finally { AttachThreadInput(current, other, false); }
        window.Activate();
    }

    /// <summary>Reduz uma janela auxiliar que não cabe na área útil da tela, inclusive o tamanho mínimo dela.</summary>
    internal static void Fit(Window window, double availableWidth, double availableHeight)
    {
        var (width, minWidth) = CourseDownloader.Core.WindowFit.Fit(window.Width, window.MinWidth, availableWidth);
        var (height, minHeight) = CourseDownloader.Core.WindowFit.Fit(window.Height, window.MinHeight, availableHeight);
        window.MinWidth = minWidth; window.MinHeight = minHeight; window.Width = width; window.Height = height;
    }

    private static void RestoreMinimized(Window window)
    {
        // SW_RESTORE devolve o estado anterior (maximizada ou normal); WindowState.Normal perderia o maximizado.
        if (window.WindowState == WindowState.Minimized) ShowWindow(new WindowInteropHelper(window).Handle, Restore);
    }

    /// <summary>Se <paramref name="window"/> está acima de <paramref name="other"/> na pilha de janelas (usado na regressão).</summary>
    internal static bool IsAbove(Window window, IntPtr other)
    {
        for (var next = GetWindow(new WindowInteropHelper(window).Handle, 2); next != IntPtr.Zero; next = GetWindow(next, 2))
            if (next == other) return true;
        return false;
    }

    /// <summary>Na tela de verdade: janela com dona minimizada continua com IsVisible, mas o Windows a esconde (usado na regressão).</summary>
    internal static bool IsShown(Window window) => new WindowInteropHelper(window).Handle is var handle && IsWindowVisible(handle) && !IsIconic(handle);

    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr window);
    [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr window);
    [DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr window, int command);
    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr window);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr window, IntPtr process);
    [DllImport("user32.dll")] private static extern bool AttachThreadInput(uint from, uint to, bool attach);
    [DllImport("user32.dll")] private static extern IntPtr GetWindow(IntPtr window, uint command);
    [DllImport("kernel32.dll")] private static extern uint GetCurrentThreadId();
}
