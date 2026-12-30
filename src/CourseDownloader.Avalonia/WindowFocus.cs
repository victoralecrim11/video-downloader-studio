using System.Runtime.CompilerServices;
using Avalonia;
using Avalonia.Controls;

namespace CourseDownloader.AvaloniaDesktop;

/// <summary>Traz uma janela do Studio para a frente depois que outro programa (o navegador da captura) estava em uso.</summary>
internal static class WindowFocus
{
    private static readonly ConditionalWeakTable<Window,StrongBox<WindowState>> Previous=new();

    /// <summary>Guarda o último estado não minimizado, para devolver a janela maximizada se ela estava assim.</summary>
    internal static void Track(Window window)
    {
        if(Previous.TryGetValue(window,out _))return;
        var state=new StrongBox<WindowState>(window.WindowState==WindowState.Minimized?WindowState.Normal:window.WindowState);
        Previous.Add(window,state);
        window.PropertyChanged+=(_,e)=>{if(e.Property==Window.WindowStateProperty&&window.WindowState!=WindowState.Minimized)state.Value=window.WindowState;};
    }

    internal static void BringToFront(Window window)
    {
        if(window.Owner is Window owner)Restore(owner);
        Restore(window);
        var topmost=window.Topmost;
        window.Topmost=true;window.Topmost=topmost; // sobe na pilha mesmo se o gerenciador de janelas recusar o foco
        window.Activate();
    }

    /// <summary>Reduz uma janela auxiliar que não cabe na área útil da tela da janela de origem.</summary>
    internal static void FitToScreen(Window window,Window owner)
    {
        const double frame=40; // barra de título, que não entra em Height
        if((owner.Screens.ScreenFromWindow(owner)??owner.Screens.Primary) is not {} screen||screen.Scaling<=0)return;
        Fit(window,screen.WorkingArea.Width/screen.Scaling,screen.WorkingArea.Height/screen.Scaling-frame);
    }
    internal static void Fit(Window window,double availableWidth,double availableHeight)
    {
        var (width,minWidth)=CourseDownloader.Core.WindowFit.Fit(window.Width,window.MinWidth,availableWidth);
        var (height,minHeight)=CourseDownloader.Core.WindowFit.Fit(window.Height,window.MinHeight,availableHeight);
        window.MinWidth=minWidth;window.MinHeight=minHeight;window.Width=width;window.Height=height;
    }

    private static void Restore(Window window)
    {
        if(window.WindowState==WindowState.Minimized)
            window.WindowState=Previous.TryGetValue(window,out var state)?state.Value:WindowState.Normal;
    }
}
