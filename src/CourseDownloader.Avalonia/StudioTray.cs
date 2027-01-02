using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;
using CourseDownloader.Core;
using Tmds.DBus.Protocol;

namespace CourseDownloader.AvaloniaDesktop;

/// <summary>Studio em segundo plano: guarda as janelas escondidas e mostra o ícone perto do relógio.</summary>
internal sealed class StudioTray : IDisposable
{
    private readonly Func<BackgroundWork> work;
    private readonly Action quit;
    private readonly List<(Window Window,WindowState State,PixelPoint Position)> hidden=[];
    private readonly DispatcherTimer timer=new(){Interval=TimeSpan.FromSeconds(1)};
    private TrayIcon? icon;
    private bool finished;
    /// <summary>Resposta do sistema sobre o ícone; o teste troca por uma resposta fixa.</summary>
    internal Func<Task<bool>> Available=SystemShowsIcons;
    internal Action<string> Notify=text=>_=NotifyAsync(text);
    internal static StudioTray? Current{get;private set;}
    internal bool Active=>hidden.Count>0;

    internal StudioTray(Func<BackgroundWork> work,Action quit)
    {
        this.work=work;this.quit=quit;Current=this;
        timer.Tick+=(_,_)=>Follow();
    }

    /// <summary>Esconde as janelas; sem ícone no sistema, só as minimiza. A última da lista é a que volta para a frente.</summary>
    internal async Task Send(IReadOnlyList<Window> windows)
    {
        var available=await Available();
        var running=work();
        if(running==BackgroundWork.None)return; // terminou enquanto o sistema respondia: a janela fica
        var open=windows.Where(w=>w.IsVisible).ToList();
        if(!available)
        {
            foreach(var window in open)window.WindowState=WindowState.Minimized;
            Notify(BackgroundMode.Minimized(running));return;
        }
        ShowIcon();finished=false;
        foreach(var window in open)
        {
            hidden.Add((window,window.WindowState,window.Position));
            window.WindowStartupLocation=WindowStartupLocation.Manual; // ao voltar, fica onde estava
            window.Hide();
        }
        Follow();timer.Start();
        Notify(BackgroundMode.Started(running));
    }

    /// <summary>Devolve todas as janelas escondidas e tira o ícone.</summary>
    internal void Reopen()
    {
        timer.Stop();
        var back=hidden.ToList();hidden.Clear();
        foreach(var (window,state,position) in back)
        {
            window.Show();
            if(state==WindowState.Normal)window.Position=position;
            window.WindowState=state==WindowState.Minimized?WindowState.Normal:state;
        }
        icon?.Dispose();icon=null;
    }
    /// <summary>Fechada enquanto estava escondida: não pode voltar.</summary>
    internal static void Forget(Window window)=>Current?.hidden.RemoveAll(h=>h.Window==window);
    internal bool IsHidden(Window window)=>hidden.Any(h=>h.Window==window);
    /// <summary>Um aviso não pode abrir sobre uma janela escondida: o Studio volta antes.</summary>
    internal static void EnsureVisible(Window window){if(Current?.IsHidden(window)==true)Current.Reopen();}

    private void Follow()
    {
        var running=work();
        if(icon!=null)icon.ToolTipText=BackgroundMode.Tip(running);
        if(running!=BackgroundWork.None){finished=false;return;}
        if(finished)return;
        finished=true;Notify(BackgroundMode.Finished);
    }
    private void ShowIcon()
    {
        if(icon!=null)return;
        var open=new NativeMenuItem(BackgroundMode.OpenLabel);open.Click+=(_,_)=>Front();
        var exit=new NativeMenuItem(BackgroundMode.QuitLabel);exit.Click+=(_,_)=>quit();
        using var image=typeof(StudioTray).Assembly.GetManifestResourceStream("CourseStudio.Icon.png")!;
        icon=new TrayIcon{Icon=new WindowIcon(image),ToolTipText=BackgroundMode.AppName,Menu=new NativeMenu{Items={open,exit}}};
        icon.Clicked+=(_,_)=>Front();
        icon.IsVisible=true;
    }
    private void Front()
    {
        if(hidden.Count==0)return;
        var last=hidden[^1].Window;Reopen();WindowFocus.BringToFront(last);
    }
    public void Dispose(){timer.Stop();hidden.Clear();icon?.Dispose();icon=null;if(Current==this)Current=null;}

    private static async Task<bool> SystemShowsIcons()
    {
        if(!OperatingSystem.IsLinux())return true;
        try
        {
            if(Address.Session is not {} address)return false;
            using var bus=new Connection(address);
            await bus.ConnectAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(2));
            MessageBuffer Ask()
            {
                using var writer=bus.GetMessageWriter();
                writer.WriteMethodCallHeader("org.kde.StatusNotifierWatcher","/StatusNotifierWatcher","org.freedesktop.DBus.Properties","Get","ss");
                writer.WriteString("org.kde.StatusNotifierWatcher");writer.WriteString("IsStatusNotifierHostRegistered");
                return writer.CreateMessage();
            }
            return await bus.CallMethodAsync(Ask(),static (message,_)=>message.GetBodyReader().ReadVariantValue().GetBool()).WaitAsync(TimeSpan.FromSeconds(2));
        }
        catch(Exception ex) when(ex is DBusException or ConnectException or DisconnectedException or TimeoutException or IOException or InvalidOperationException or ProtocolException){return false;}
    }
    private static async Task NotifyAsync(string text)
    {
        if(!OperatingSystem.IsLinux())return;
        try
        {
            if(Address.Session is not {} address)return;
            using var bus=new Connection(address);
            await bus.ConnectAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(2));
            MessageBuffer Message()
            {
                using var writer=bus.GetMessageWriter();
                writer.WriteMethodCallHeader("org.freedesktop.Notifications","/org/freedesktop/Notifications","org.freedesktop.Notifications","Notify","susssasa{sv}i");
                writer.WriteString(BackgroundMode.AppName);writer.WriteUInt32(0);writer.WriteString("course-downloader-studio");
                writer.WriteString(BackgroundMode.AppName);writer.WriteString(text);
                writer.WriteArray(Array.Empty<string>());
                writer.WriteDictionaryEnd(writer.WriteDictionaryStart());
                writer.WriteInt32(-1);
                return writer.CreateMessage();
            }
            await bus.CallMethodAsync(Message()).WaitAsync(TimeSpan.FromSeconds(5));
        }
        catch(Exception ex) when(ex is DBusException or ConnectException or DisconnectedException or TimeoutException or IOException or InvalidOperationException or ProtocolException){} // sem serviço de avisos, o ícone basta
    }
}
