using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using CourseDownloader.Core;

namespace CourseDownloader.Desktop;

/// <summary>Deixa o usuário aumentar e diminuir qualquer janela: menor que o conteúdo pede, ela ganha barras de rolagem em vez de cortar botões.</summary>
internal static class WindowResize
{
    private sealed record State(Size Design, FrameworkElement Body, ScrollViewer Host);
    private static readonly ConditionalWeakTable<Window, State> Windows = new();
    // Moldura e barra de título do Windows, que contam em Width e Height; com uma folga para outras escalas de tela.
    private const double FrameWidth = 20, FrameHeight = 44;

    /// <summary>Chame depois de definir o conteúdo. MinWidth e MinHeight da janela passam a ser o tamanho em que nada rola.</summary>
    /// <param name="bodyHeight">Altura mínima do conteúdo, quando ele já tem campos que rolam por conta própria.</param>
    internal static void Enable(Window window, double bodyHeight = 0)
    {
        var design = new Size(window.MinWidth, window.MinHeight);
        var body = (FrameworkElement)window.Content;
        double width = design.Width - FrameWidth, height = bodyHeight > 0 ? bodyHeight : design.Height - FrameHeight;
        window.Content = null;
        var host = new ScrollViewer { Focusable = false, Content = body, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled };
        host.SizeChanged += (_, e) =>
        {
            var (horizontal, vertical) = WindowFit.Overflow(e.NewSize.Width, e.NewSize.Height, width, height);
            host.HorizontalScrollBarVisibility = horizontal ? ScrollBarVisibility.Visible : ScrollBarVisibility.Disabled;
            host.VerticalScrollBarVisibility = vertical ? ScrollBarVisibility.Visible : ScrollBarVisibility.Disabled;
            body.Width = horizontal ? width - body.Margin.Left - body.Margin.Right : double.NaN;
            body.Height = vertical ? height - body.Margin.Top - body.Margin.Bottom : double.NaN;
        };
        window.Content = host;
        window.ResizeMode = ResizeMode.CanResize;
        window.MinWidth = WindowFit.SmallestWidth; window.MinHeight = WindowFit.SmallestHeight;
        Windows.Add(window, new(design, body, host));
    }

    /// <summary>Aviso ou confirmação, com a altura do próprio texto: também estica, e o texto rola se faltar altura.</summary>
    internal static void EnableNotice(Window window)
    {
        var body = (FrameworkElement)window.Content;
        window.Content = null;
        window.Content = new ScrollViewer { Focusable = false, Content = body, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        window.ResizeMode = ResizeMode.CanResize;
        window.MinWidth = WindowFit.SmallestWidth; window.MinHeight = 140;
    }

    /// <summary>Conteúdo da janela, sem a rolagem em volta.</summary>
    internal static FrameworkElement Body(Window window) => Windows.TryGetValue(window, out var state) ? state.Body : (FrameworkElement)window.Content;
    /// <summary>Menor tamanho em que a janela inteira aparece sem rolar.</summary>
    internal static Size Design(Window window) => Windows.TryGetValue(window, out var state) ? state.Design : new(window.MinWidth, window.MinHeight);
    internal static ScrollViewer Host(Window window) => Windows.TryGetValue(window, out var state) ? state.Host : throw new InvalidOperationException($"Janela sem redimensionamento: {window.Title}");
}
