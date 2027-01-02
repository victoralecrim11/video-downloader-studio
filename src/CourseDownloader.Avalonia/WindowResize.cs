using System.Runtime.CompilerServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.VisualTree;
using CourseDownloader.Core;

namespace CourseDownloader.AvaloniaDesktop;

/// <summary>Deixa o usuário aumentar e diminuir qualquer janela: menor que o conteúdo pede, ela ganha barras de rolagem em vez de cortar botões.</summary>
internal static class WindowResize
{
    private sealed record State(Size Design,Control Body,ScrollViewer Host);
    private static readonly ConditionalWeakTable<Window,State> Windows=new();

    /// <summary>Chame depois de definir o conteúdo. MinWidth e MinHeight da janela passam a ser o tamanho em que nada rola.</summary>
    /// <param name="bodyHeight">Altura mínima do conteúdo, quando ele já tem campos que rolam por conta própria.</param>
    internal static void Enable(Window window,double bodyHeight=0)
    {
        var design=new Size(window.MinWidth,window.MinHeight);
        var body=(Control)window.Content!;
        double width=design.Width,height=bodyHeight>0?bodyHeight:design.Height;
        window.Content=null;
        var host=new ScrollViewer{Focusable=false,AllowAutoHide=false,Content=body,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,VerticalScrollBarVisibility=ScrollBarVisibility.Disabled};
        host.SizeChanged+=(_,e)=>{
            var (horizontal,vertical)=WindowFit.Overflow(e.NewSize.Width,e.NewSize.Height,width,height);
            host.HorizontalScrollBarVisibility=horizontal?ScrollBarVisibility.Visible:ScrollBarVisibility.Disabled;
            host.VerticalScrollBarVisibility=vertical?ScrollBarVisibility.Visible:ScrollBarVisibility.Disabled;
            body.Width=horizontal?width-body.Margin.Left-body.Margin.Right:double.NaN;
            body.Height=vertical?height-body.Margin.Top-body.Margin.Bottom:double.NaN;
        };
        window.Content=host;
        window.CanResize=true;window.MinWidth=WindowFit.SmallestWidth;window.MinHeight=WindowFit.SmallestHeight;
        Windows.Add(window,new(design,body,host));
    }

    /// <summary>Aviso ou confirmação, com a altura do próprio texto: também estica, e o texto rola se faltar altura.</summary>
    internal static void EnableNotice(Window window)
    {
        var body=(Control)window.Content!;
        window.Content=null;
        window.Content=new ScrollViewer{Focusable=false,Content=body,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled};
        window.CanResize=true;window.MinWidth=WindowFit.SmallestWidth;window.MinHeight=120;
    }

    /// <summary>Solta o conteúdo, para outra janela poder usá-lo.</summary>
    internal static void Release(Window window){Host(window).Content=null;window.Content=null;}
    /// <summary>Conteúdo da janela, sem a rolagem em volta.</summary>
    internal static Control Body(Window window)=>Windows.TryGetValue(window,out var state)?state.Body:(Control)window.Content!;
    /// <summary>Menor tamanho em que a janela inteira aparece sem rolar.</summary>
    internal static Size Design(Window window)=>Windows.TryGetValue(window,out var state)?state.Design:new(window.MinWidth,window.MinHeight);
    internal static ScrollViewer Host(Window window)=>Windows.TryGetValue(window,out var state)?state.Host:throw new InvalidOperationException($"Window without resizing: {window.Title}");

    /// <summary>--verify-ui: muda o tamanho e espera a tela confirmar.</summary>
    internal static void Resize(Window window,double width,double height)
    {
        window.Width=width;window.Height=height;
        for(var i=0;i<15&&(i<5||Math.Abs(window.Bounds.Width-width)>1||Math.Abs(window.Bounds.Height-height)>1);i++)
        {
            // O novo tamanho só chega com os eventos da tela, que RunJobs não lê.
            var frame=new Avalonia.Threading.DispatcherFrame();
            Avalonia.Threading.DispatcherTimer.RunOnce(()=>frame.Continue=false,TimeSpan.FromMilliseconds(20));
            Avalonia.Threading.Dispatcher.UIThread.PushFrame(frame);
        }
        window.UpdateLayout();
    }

    /// <summary>--verify-ui: inteira no tamanho de projeto; bem menor, a janela aceita o tamanho e rola até o último canto.</summary>
    internal static void Verify(Window window)
    {
        void Require(bool ok,string text){if(!ok)throw new InvalidOperationException($"Resize ({window.Title}): {text}");}
        void Size(double width,double height)=>Resize(window,width,height);
        var host=Host(window);var design=Design(window);
        double before=window.Width,beforeHeight=window.Height;
        Require(window.CanResize&&double.IsPositiveInfinity(window.MaxWidth)&&double.IsPositiveInfinity(window.MaxHeight),"fixed size");
        Size(design.Width,design.Height);
        Require(host.Extent.Width<=host.Viewport.Width+0.6&&host.Extent.Height<=host.Viewport.Height+0.6,$"scrolls at the design size {design}: {host.Extent} in {host.Viewport}");
        // Botões vizinhos com margens diferentes ficavam em degrau, como "Cancelar" e "Aplicar módulos".
        foreach(var line in window.GetVisualDescendants().OfType<Button>().Where(b=>b.GetType()==typeof(Button)&&b.IsEffectivelyVisible&&b.Parent is WrapPanel or StackPanel{Orientation:Avalonia.Layout.Orientation.Horizontal}).GroupBy(b=>b.Parent))
            foreach(var (left,right) in line.Zip(line.Skip(1)))
                Require(right.Bounds.Y>=left.Bounds.Bottom||Math.Abs(left.Bounds.Y-right.Bounds.Y)<=0.6&&Math.Abs(left.Bounds.Bottom-right.Bounds.Bottom)<=0.6,$"buttons out of line: {left.Content} {left.Bounds}, {right.Content} {right.Bounds}");
        // Coluna que divide a largura não pode sumir quando as vizinhas crescem.
        foreach(var column in window.GetVisualDescendants().OfType<DataGrid>().SelectMany(g=>g.Columns).Where(c=>c.Width.IsStar))
            Require(column.MinWidth>=80,$"column without a readable minimum: {column.Header}");
        Size(420,300);
        Require(window.Bounds.Width<=421&&window.Bounds.Height<=301,$"cannot shrink: {window.Bounds}");
        Require(host.Extent.Width>host.Viewport.Width&&host.Extent.Height>host.Viewport.Height,$"content cut when small: {host.Extent} in {host.Viewport}");
        if(Environment.GetEnvironmentVariable("COURSE_STUDIO_TEST_SCREENSHOTS") is {Length:>0} shots)
        {
            Directory.CreateDirectory(shots);
            using var bitmap=new Avalonia.Media.Imaging.RenderTargetBitmap(new PixelSize(420,300),new Vector(96,96));
            bitmap.Render(window);bitmap.Save(Path.Combine(shots,$"linux-pequena-{window.GetType().Name}.png"));
        }
        host.Offset=new Vector(host.Extent.Width,host.Extent.Height);window.UpdateLayout();
        var body=Body(window);var corner=body.TranslatePoint(new Point(body.Bounds.Width,body.Bounds.Height),host)!.Value;
        Require(corner.X<=host.Bounds.Width+0.6&&corner.Y<=host.Bounds.Height+0.6,$"last corner out of reach: {corner} in {host.Bounds.Size}");
        host.Offset=default;
        Size(design.Width+300,design.Height+150);
        Require(body.Bounds.Width>design.Width&&body.Bounds.Height>design.Height-1,$"content does not grow: {body.Bounds}");
        Size(before,beforeHeight);
    }
}
