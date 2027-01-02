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
        StudioTray.EnsureVisible(window); // em segundo plano: o Studio volta inteiro
        if(window.Owner is Window owner)Restore(owner);
        Restore(window);
        var topmost=window.Topmost;
        window.Topmost=true;window.Topmost=topmost; // sobe na pilha mesmo se o gerenciador de janelas recusar o foco
        window.Activate();
    }

    /// <summary>Abre a janela no centro da de origem, mas sem dona: com dona, minimizar o Studio levava a captura junto.</summary>
    internal static void ShowBeside(Window window,Window studio)
    {
        window.WindowStartupLocation=WindowStartupLocation.Manual;
        var scale=studio.RenderScaling;var (width,height)=((int)(window.Width*scale),(int)(window.Height*scale));
        var (x,y)=(studio.Position.X+((int)(studio.Bounds.Width*scale)-width)/2,studio.Position.Y+((int)(studio.Bounds.Height*scale)-height)/2);
        if((studio.Screens.ScreenFromWindow(studio)??studio.Screens.Primary)?.WorkingArea is {} area)
            (x,y)=(Math.Max(area.X,Math.Min(x,area.Right-width)),Math.Max(area.Y,Math.Min(y,area.Bottom-height)));
        window.Position=new PixelPoint(x,y);
        window.Show();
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
