using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Threading;
using CourseDownloader.Core;

namespace CourseDownloader.Desktop;

/// <summary>Studio em segundo plano: guarda as janelas escondidas e mostra o ícone perto do relógio.</summary>
internal sealed class StudioTray : IDisposable
{
    private readonly Func<BackgroundWork> work;
    private readonly Action quit;
    private readonly List<Window> hidden = [];
    private readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromSeconds(1) };
    private readonly NotifyIcon icon;
    private bool finished;
    /// <summary>Mostra o ícone e diz se o sistema aceitou; o teste troca por uma resposta fixa.</summary>
    internal Func<bool> ShowIcon;
    internal Action<string> Notify;
    internal static StudioTray? Current { get; private set; }
    internal bool Active => hidden.Count > 0;

    internal StudioTray(Func<BackgroundWork> work, Action quit)
    {
        this.work = work; this.quit = quit; Current = this;
        icon = new NotifyIcon(Front, OpenMenu);
        ShowIcon = icon.Show; Notify = icon.Notify;
        timer.Tick += (_, _) => Follow();
    }

    /// <summary>Esconde as janelas; sem ícone no sistema, só as minimiza. A última da lista é a que volta para a frente.</summary>
    internal void Send(IEnumerable<Window> windows)
    {
        var (running, open) = (work(), windows.Where(w => w.IsVisible).ToList());
        if (!ShowIcon())
        {
            foreach (var window in open) window.WindowState = WindowState.Minimized;
            return;
        }
        finished = false;
        foreach (var window in open) { hidden.Add(window); window.Hide(); }
        Follow(); timer.Start();
        Notify(BackgroundMode.Started(running));
    }

    /// <summary>Devolve todas as janelas escondidas e tira o ícone.</summary>
    internal void Reopen()
    {
        timer.Stop();
        var back = hidden.ToList(); hidden.Clear();
        foreach (var window in back)
        {
            window.Show();
            if (window.WindowState == WindowState.Minimized) SystemCommands.RestoreWindow(window); // volta maximizada se estava assim
        }
        icon.Hide();
    }
    internal bool IsHidden(Window window) => hidden.Contains(window);
    /// <summary>Fechada enquanto estava escondida: não pode voltar.</summary>
    internal static void Forget(Window window) => Current?.hidden.Remove(window);
    internal static void EnsureVisible(Window window) { if (Current?.IsHidden(window) == true) Current.Reopen(); }

    private void Follow()
    {
        var running = work();
        icon.SetTip(BackgroundMode.Tip(running));
        if (running != BackgroundWork.None) { finished = false; return; }
        if (finished) return;
        finished = true; Notify(BackgroundMode.Finished);
    }
    private void Front()
    {
        if (hidden.Count == 0) return;
        var last = hidden[^1]; Reopen(); WindowFocus.BringToFront(last);
    }
    private void OpenMenu()
    {
        var open = new MenuItem { Header = BackgroundMode.OpenLabel, FontWeight = FontWeights.SemiBold }; open.Click += (_, _) => Front();
        var exit = new MenuItem { Header = BackgroundMode.QuitLabel }; exit.Click += (_, _) => quit();
        new ContextMenu { Placement = System.Windows.Controls.Primitives.PlacementMode.MousePoint, Items = { open, exit }, IsOpen = true }.Focus();
    }
    public void Dispose() { timer.Stop(); hidden.Clear(); icon.Dispose(); if (Current == this) Current = null; }
}

/// <summary>Ícone na área de notificação do Windows, direto pela API: o NotifyIcon do Windows Forms mudaria as dependências do pacote.</summary>
internal sealed class NotifyIcon : IDisposable
{
    private const int Callback = 0x8001, LeftUp = 0x202, RightUp = 0x205, BalloonClick = 0x405;
    private const int Add = 0, Modify = 1, Delete = 2, HasMessage = 1, HasIcon = 2, HasTip = 4, HasInfo = 0x10;
    private static readonly int TaskbarCreated = RegisterWindowMessage("TaskbarCreated");
    private readonly Action open, menu;
    private HwndSource? source;
    private IntPtr image;
    private bool shown;
    private string tip = BackgroundMode.AppName;

    internal NotifyIcon(Action open, Action menu) { this.open = open; this.menu = menu; }

    internal bool Show()
    {
        if (shown) return true;
        if (source == null)
        {
            source = new HwndSource(new HwndSourceParameters("StudioTray") { Width = 0, Height = 0, WindowStyle = 0 });
            source.AddHook(Receive);
            var small = new IntPtr[1];
            if (Environment.ProcessPath is { } path && ExtractIconEx(path, 0, null, small, 1) > 0) image = small[0];
        }
        return shown = Send(Add, HasMessage | HasIcon | HasTip);
    }
    internal void SetTip(string text) { if (text == tip) return; tip = text; if (shown) Send(Modify, HasTip); }
    internal void Notify(string text) { if (shown) Send(Modify, HasInfo, text); }
    internal void Hide() { if (shown) Send(Delete, 0); shown = false; }
    public void Dispose()
    {
        Hide(); source?.Dispose(); source = null;
        if (image != IntPtr.Zero) DestroyIcon(image); image = IntPtr.Zero;
    }

    private bool Send(int action, int flags, string info = "")
    {
        var data = new Data
        {
            Size = Marshal.SizeOf<Data>(), Window = source!.Handle, Id = 1, Flags = flags, Message = Callback, Icon = image,
            Tip = tip, Info = info, Title = BackgroundMode.AppName, InfoFlags = 1
        };
        return Shell_NotifyIcon(action, ref data);
    }
    private IntPtr Receive(IntPtr window, int message, IntPtr word, IntPtr detail, ref bool handled)
    {
        // O Explorer reiniciou e perdeu os ícones: sem repor, o Studio ficaria sem como voltar.
        if (message == TaskbarCreated && shown) Send(Add, HasMessage | HasIcon | HasTip);
        if (message != Callback) return IntPtr.Zero;
        handled = true;
        switch ((int)detail)
        {
            case LeftUp or BalloonClick: open(); break;
            case RightUp: SetForegroundWindow(window); menu(); break; // sem o foco, o menu não fecha ao clicar fora
        }
        return IntPtr.Zero;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct Data
    {
        public int Size; public IntPtr Window; public int Id, Flags, Message; public IntPtr Icon;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Tip;
        public int State, StateMask;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string Info;
        public int Version;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string Title;
        public int InfoFlags; public Guid Item; public IntPtr BalloonIcon;
    }
    [DllImport("shell32.dll", CharSet = CharSet.Unicode, EntryPoint = "Shell_NotifyIconW")]
    [return: MarshalAs(UnmanagedType.Bool)] private static extern bool Shell_NotifyIcon(int action, ref Data data);
    [DllImport("shell32.dll", CharSet = CharSet.Unicode, EntryPoint = "ExtractIconExW")]
    private static extern int ExtractIconEx(string file, int index, IntPtr[]? large, IntPtr[]? small, int count);
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool DestroyIcon(IntPtr icon);
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool SetForegroundWindow(IntPtr window);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int RegisterWindowMessage(string name);
}
