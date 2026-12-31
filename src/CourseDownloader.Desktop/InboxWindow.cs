using System.Windows;
using CourseDownloader.Core;

namespace CourseDownloader.Desktop;

/// <summary>Prévia das listas enviadas pela extensão; aberta pelo botão que aparece na Biblioteca quando chega uma.</summary>
internal sealed class InboxWindow : Window
{
    internal IntegrationPanel Panel { get; } = new();
    internal InboxWindow(Func<Window, CourseManifest, bool> import)
    {
        Title = ReceivedLists.WindowTitle;
        Width = 860; Height = 560; MinWidth = 560; MinHeight = 400;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        SetResourceReference(BackgroundProperty, "StudioBackground");
        SetResourceReference(ForegroundProperty, "StudioText");
        Panel.Import = manifest => import(this, manifest);
        Panel.Imported += Close;
        Content = Panel;
        WindowResize.Enable(this);
    }
}
