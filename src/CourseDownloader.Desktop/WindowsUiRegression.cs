using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace CourseDownloader.Desktop;

internal static class WindowsUiRegression
{
    private static void Layout(Window window)
    {
        window.UpdateLayout();
        window.Dispatcher.Invoke(DispatcherPriority.ApplicationIdle,new Action(()=>{}));
        window.UpdateLayout();
    }
    private static void Require(bool ok,string message)
    {
        if(!ok)throw new InvalidOperationException(message);
    }
    private static string Color(Brush? brush)=>brush?.ToString().ToLowerInvariant()??"missing";
    private static T Part<T>(Control control,string name) where T:FrameworkElement
    {
        control.ApplyTemplate();
        return control.Template.FindName(name,control) as T??throw new InvalidOperationException($"Missing rendered {control.Name} / {name}");
    }
    private static void Combo(ComboBox combo,bool dark)
    {
        var chrome=Part<Border>(combo,"ComboChrome");
        var selection=Part<ContentPresenter>(combo,"SelectionText");
        var editor=Part<TextBox>(combo,"PART_EditableTextBox");
        var arrow=Part<ToggleButton>(combo,"DropDownToggle");
        var popup=Part<Popup>(combo,"PART_Popup");
        var expected=combo.IsEnabled?(dark?"#ff1e293b":"#fff2f4f7"):(dark?"#ff273345":"#ffe3e8ee");
        Require(Color(chrome.Background)==expected,$"Wrong rendered dropdown {combo.Name}: {Color(chrome.Background)} (expected {expected})");
        Require(combo.ActualHeight>=32&&chrome.ActualHeight>=30&&arrow.ActualWidth>=24,$"Collapsed dropdown {combo.Name}: {combo.ActualWidth}x{combo.ActualHeight}");
        Require(combo.IsEditable?editor.Visibility==Visibility.Visible:selection.Visibility==Visibility.Visible,$"Missing selection display: {combo.Name}");
        if(combo.IsEditable)Require(editor.ActualHeight>=20,"Editable dropdown text area collapsed.");
        if(combo.SelectedItem!=null&&!combo.IsEditable)Require(selection.Content!=null,"Selected value not displayed.");
    }
    internal static void Save(Window window,string name)
    {
        var folder=Environment.GetEnvironmentVariable("COURSE_STUDIO_TEST_SCREENSHOTS");
        if(string.IsNullOrWhiteSpace(folder))return;
        Directory.CreateDirectory(folder);
        var visual=window.Content as FrameworkElement??throw new InvalidOperationException("Missing window content");
        var width=(int)Math.Ceiling(visual.ActualWidth);
        var height=(int)Math.Ceiling(visual.ActualHeight);
        Require(width>0&&height>0,"Invalid screenshot bounds");
        var bitmap=new RenderTargetBitmap(width,height,96,96,PixelFormats.Pbgra32);
        var drawing=new DrawingVisual();
        using(var dc=drawing.RenderOpen())
        {
            var bounds=new Rect(0,0,width,height);
            dc.DrawRectangle(window.Background,null,bounds);
            dc.DrawRectangle(new VisualBrush(visual){Stretch=Stretch.Fill},null,bounds);
        }
        bitmap.Render(drawing);
        var encoder=new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var output=File.Create(Path.Combine(folder,name+".png"));
        encoder.Save(output);
    }
    [System.Runtime.InteropServices.DllImport("shell32.dll",CharSet=System.Runtime.InteropServices.CharSet.Unicode)]
    private static extern uint ExtractIconEx(string file,int index,IntPtr[] large,IntPtr[] small,uint count);
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool DestroyIcon(IntPtr icon);
    /// <summary>O .exe leva o ícone do Studio; o WPF usa esse mesmo ícone nas janelas e na barra de tarefas.</summary>
    internal static void VerifyExecutableIcon()
    {
        var large=new IntPtr[1];var small=new IntPtr[1];
        ExtractIconEx(Environment.ProcessPath!,0,large,small,1);
        try
        {
            Require(large[0]!=IntPtr.Zero&&small[0]!=IntPtr.Zero,"Studio executable has no icon.");
            var image=new FormatConvertedBitmap(System.Windows.Interop.Imaging.CreateBitmapSourceFromHIcon(large[0],Int32Rect.Empty,BitmapSizeOptions.FromEmptyOptions()),PixelFormats.Bgra32,null,0);
            var pixel=new byte[4];
            image.CopyPixels(new Int32Rect(image.PixelWidth/8,image.PixelHeight/2,1,1),pixel,4,0);
            Require(pixel[3]>200&&pixel[0]>180&&pixel[2]<150,$"Unexpected Studio icon color: {string.Join(",",pixel)}");
            var folder=Environment.GetEnvironmentVariable("COURSE_STUDIO_TEST_SCREENSHOTS");
            if(string.IsNullOrWhiteSpace(folder))return;
            Directory.CreateDirectory(folder);
            var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(image));
            using var output=File.Create(Path.Combine(folder,"studio-icon.png"));encoder.Save(output);
        }
        finally
        {
            foreach(var icon in new[]{large[0],small[0]})if(icon!=IntPtr.Zero)DestroyIcon(icon);
        }
    }
    /// <summary>Com a janela bloqueada (por exemplo, ao montar o JSON), a tabela continua com as cores do tema.</summary>
    internal static void VerifyBlockedGrid(Window window,DataGrid grid,string name,Action? changeTheme=null)
    {
        void Check(string moment)
        {
            Layout(window);Thread.Sleep(60);Layout(window);
            var surface=Color((Brush)Application.Current.Resources["StudioSurface"]);
            var shown=Color(Part<Border>(grid,"border").Background);
            Require(shown==surface,$"Table without the theme colors {moment} ({name}): {shown} (expected {surface})");
        }
        Check("before blocking");
        try
        {
            window.IsEnabled=false;Check("while blocked");
            Save(window,name);
            if(changeTheme!=null){changeTheme();Check("after changing the theme while blocked");}
        }
        finally{window.IsEnabled=true;}
        Check("after unblocking");
    }
    /// <summary>Tabela: o texto de cada coluna fica no meio da altura da linha, e não encostado no topo.</summary>
    internal static void VerifyCellText(Window window,DataGrid grid,DataGridColumn last,string name)
    {
        Layout(window);
        grid.ScrollIntoView(grid.Items[0],last);
        Layout(window);
        var measured=0;
        foreach(var column in grid.Columns.OfType<DataGridTextColumn>())
            foreach(var item in grid.Items)
            {
                if(column.GetCellContent(item) is not TextBlock text||text.ActualHeight<=0)continue;
                DependencyObject parent=text;
                while(parent is not null and not DataGridCell)parent=VisualTreeHelper.GetParent(parent);
                if(parent is not DataGridCell cell)continue;
                var middle=text.TranslatePoint(new Point(0,text.ActualHeight/2),cell).Y;
                Require(Math.Abs(middle-cell.ActualHeight/2)<=1.5&&text.ActualHeight<cell.ActualHeight-4,$"Text of column {column.Header} is not centered: {middle:0.#} of {cell.ActualHeight:0.#}");
                measured++;
            }
        Require(measured>0&&last.GetCellContent(grid.Items[0])!=null,"No table text measured.");
        Save(window,name);
    }
    private static IEnumerable<T> Visuals<T>(DependencyObject parent) where T:DependencyObject
    {
        foreach(var child in LogicalTreeHelper.GetChildren(parent).OfType<DependencyObject>())
        {
            if(child is T grid)yield return grid;
            else foreach(var inner in Visuals<T>(child))yield return inner;
        }
    }
    /// <summary>Inteira no tamanho de projeto; bem menor, a janela aceita o tamanho e rola até o último canto; maior, o conteúdo acompanha.</summary>
    internal static void VerifyResize(Window window)
    {
        var host=WindowResize.Host(window);var design=WindowResize.Design(window);var body=WindowResize.Body(window);
        var (state,before,beforeHeight)=(window.WindowState,window.Width,window.Height);
        Require(window.ResizeMode==ResizeMode.CanResize&&double.IsPositiveInfinity(window.MaxWidth)&&double.IsPositiveInfinity(window.MaxHeight),$"Fixed size window: {window.Title}");
        window.WindowState=WindowState.Normal;
        void Size(double width,double height){window.Width=width;window.Height=height;Layout(window);Layout(window);}
        Size(design.Width,design.Height);
        Require(host.ScrollableWidth<1&&host.ScrollableHeight<1,$"{window.Title} scrolls at its design size {design}: {host.ScrollableWidth} x {host.ScrollableHeight}");
        // Coluna que divide a largura não pode sumir quando as vizinhas crescem.
        foreach(var column in Visuals<DataGrid>(window).SelectMany(g=>g.Columns).Where(c=>c.Width.IsStar))
            Require(column.MinWidth>=80,$"{window.Title}: column without a readable minimum: {column.Header}");
        // Botões vizinhos com margens diferentes ficavam em degrau no Linux, como "Cancelar" e "Aplicar módulos".
        foreach(var line in Visuals<Button>(window).Where(b=>b.GetType()==typeof(Button)&&b.IsVisible&&b.Parent is WrapPanel or StackPanel{Orientation:Orientation.Horizontal}).GroupBy(b=>(Panel)b.Parent))
            foreach(var (left,right) in line.Zip(line.Skip(1)))
            {
                double top=left.TranslatePoint(default,line.Key).Y,next=right.TranslatePoint(default,line.Key).Y;
                Require(next>=top+left.ActualHeight||Math.Abs(top-next)<=0.6&&Math.Abs(top+left.ActualHeight-next-right.ActualHeight)<=0.6,$"{window.Title}: buttons out of line: {left.Content} {top}+{left.ActualHeight}, {right.Content} {next}+{right.ActualHeight}");
            }
        Size(420,300);
        Require(window.ActualWidth<=421&&window.ActualHeight<=301,$"{window.Title} cannot shrink: {window.ActualWidth}x{window.ActualHeight}");
        Require(host.ScrollableWidth>0&&host.ScrollableHeight>0,$"{window.Title} cuts its content when small.");
        host.ScrollToRightEnd();host.ScrollToBottom();Layout(window);
        var corner=body.TranslatePoint(new Point(body.ActualWidth,body.ActualHeight),host);
        Require(corner.X<=host.ActualWidth+0.6&&corner.Y<=host.ActualHeight+0.6,$"{window.Title}: last corner out of reach: {corner} in {host.RenderSize}");
        host.ScrollToHome();
        // A tela do teste pode ser menor que a janela: o conteúdo acompanha o que couber.
        Size(design.Width+100,design.Height+60);
        Require(host.ScrollableWidth<1&&host.ScrollableHeight<1&&body.ActualWidth+body.Margin.Left+body.Margin.Right>=host.ActualWidth-1,$"{window.Title} content does not grow: {body.ActualWidth} of {host.ActualWidth}");
        Size(before,beforeHeight);window.WindowState=state;Layout(window);
    }
    /// <summary>Janela de captura: botões do rodapé alinhados, com a mesma altura e, como os campos, inteiros dentro da margem.</summary>
    internal static void VerifyCapture(Window window,bool dark)
    {
        foreach(var (width,height) in new[]{(window.Width,window.Height),(WindowResize.Design(window).Width,WindowResize.Design(window).Height)})
        {
            window.Width=width;window.Height=height;Layout(window);
            // Mede contra a área da janela: um Grid sem espaço cresce além dela, e o ActualHeight dele esconderia o corte.
            var content=WindowResize.Body(window);
            var root=(FrameworkElement)VisualTreeHelper.GetParent(content);
            var inside=new Rect(content.Margin.Left-0.6,content.Margin.Top-0.6,root.ActualWidth-content.Margin.Left-content.Margin.Right+1.2,root.ActualHeight-content.Margin.Top-content.Margin.Bottom+1.2);
            Rect Bounds(string name)
            {
                var element=(FrameworkElement)window.FindName(name);
                return element.TransformToAncestor(root).TransformBounds(new Rect(element.RenderSize));
            }
            var close=Bounds("CloseButton");var start=Bounds("StartButton");
            Require(Math.Abs(close.Top-start.Top)<0.6&&Math.Abs(close.Height-start.Height)<0.6,$"Capture buttons misaligned: {close} / {start}");
            Require(Math.Abs(start.Right-Bounds("Url").Right)<0.6,$"Capture button not aligned to the fields: {start} / {Bounds("Url")}");
            foreach(var name in new[]{"Url","Destination","BrowseDestination","DirectDestination","Browser","NumberModules","ListOnly","OpenBrowser","SetupUrl","CopySetupUrl","Log","CloseButton","StartButton"})
            {
                var bounds=Bounds(name);
                Require(bounds.Width>0&&bounds.Height>0&&inside.Contains(bounds),
                    $"Capture control clipped at {width}x{height}: {name} {bounds} in {inside}");
            }
            Require(Bounds("Log").Height>=60,$"Capture log collapsed at {width}x{height}: {Bounds("Log")}");
            Save(window,$"capture-{width:0}x{height:0}-{(dark?"dark":"light")}");
        }
        // Tela baixa ou com escala alta: os campos rolam; andamento, registro e botões ficam inteiros.
        WindowFocus.Fit(window,800,500);Layout(window);
        Require(window.MinHeight<=500&&window.ActualHeight<=500.6,$"Capture window larger than a low screen: {window.ActualHeight}");
        var body=WindowResize.Body(window);var frame=(FrameworkElement)VisualTreeHelper.GetParent(body);
        var visible=new Rect(-0.6,-0.6,frame.ActualWidth+1.2,frame.ActualHeight+1.2);
        foreach(var name in new[]{"Progress","Log","CloseButton","StartButton"})
        {
            var element=(FrameworkElement)window.FindName(name);
            var bounds=element.TransformToAncestor(frame).TransformBounds(new Rect(element.RenderSize));
            Require(bounds.Width>0&&bounds.Height>0&&visible.Contains(bounds),$"Capture control outside a low screen: {name} {bounds} in {visible}");
        }
        Require(((FrameworkElement)window.FindName("Log")).ActualHeight>=60&&((ScrollViewer)window.FindName("HeaderScroll")).ScrollableHeight>0,"Capture fields do not scroll on a low screen.");
        Save(window,$"capture-low-{(dark?"dark":"light")}");
    }
    /// <summary>Captura parada no meio: o botão de adicionar cabe na largura mínima, ao lado dos outros, e é o do Enter.</summary>
    internal static void VerifyStopped(CaptureWindow window,CourseDownloader.Core.CaptureResult result,bool dark)
    {
        window.ShowPartial(result);
        window.Width=WindowResize.Design(window).Width;Layout(window);
        var footer=(FrameworkElement)window.FindName("CaptureFooter");
        var body=WindowResize.Body(window);
        var place=footer.TransformToAncestor(body).TransformBounds(new Rect(footer.RenderSize));
        Rect Bounds(Button button)=>button.TransformToAncestor(footer).TransformBounds(new Rect(button.RenderSize));
        var (start,add)=(Bounds(window.StartButton),Bounds(window.AddButton));
        Require(window.AddButton.IsVisible&&window.AddButton.IsDefault&&!window.StartButton.IsDefault,"Stopped capture not offered.");
        Require(place.Left>=-0.6&&add.Right<=footer.ActualWidth+0.6&&place.Right<=body.ActualWidth+0.6&&add.Left>=start.Right&&Math.Abs(add.Top-start.Top)<0.6,$"Stopped capture button clipped: {add} in {place}");
        Save(window,$"capture-stopped-{(dark?"dark":"light")}");
    }
    /// <summary>Janela de detecção: controles inteiros nos dois tamanhos, lista visível e "Adicionar" só com algo marcado.</summary>
    internal static void VerifyDetect(DetectWindow window,bool dark)
    {
        window.List.Merge([new(1,"Aula de violão","hls","cdn.site.com",[1080,720],"00:12:30",false,false,0),new(2,"Protegido","dash","site.com",[],"",false,true,0)]);
        window.List.Videos[0].Marcado=true;window.List.Videos[1].Marcado=true;
        var headerScroll=(ScrollViewer)window.FindName("HeaderScroll");
        Require(window.List.Marked.SequenceEqual([1]),"DRM video can be marked.");
        foreach(var (width,height) in new[]{(window.Width,window.Height),(WindowResize.Design(window).Width,WindowResize.Design(window).Height)})
        {
            window.Width=width;window.Height=height;Layout(window);
            var content=WindowResize.Body(window);var root=(FrameworkElement)VisualTreeHelper.GetParent(content);
            var inside=new Rect(19,19,root.ActualWidth-38,root.ActualHeight-38);
            Rect Bounds(string name){var element=(FrameworkElement)window.FindName(name);return element.TransformToAncestor(root).TransformBounds(new Rect(element.RenderSize));}
            foreach(var name in new[]{"Url","StartButton","Mode","Browser","Quality","ModuleText","ApplyModule","NumberModules","OpenBrowser","SetupUrl","CopySetupUrl","VideoGrid","MarkButton","RemoveButton","CloseButton","AddButton"})
            {
                var bounds=Bounds(name);
                Require(bounds.Width>0&&bounds.Height>0&&inside.Contains(bounds),$"Detect control clipped at {width}x{height}: {name} {bounds} in {inside}");
            }
            foreach(var (a,b) in new[]{("Url","StartButton"),("Mode","Browser"),("Browser","Quality"),("ModuleText","ApplyModule"),("MarkButton","RemoveButton"),("RemoveButton","CloseButton"),("CloseButton","AddButton")})
                Require(Math.Abs(Bounds(a).Top-Bounds(b).Top)<0.6&&Math.Abs(Bounds(a).Height-Bounds(b).Height)<0.6,$"Detect controls misaligned: {a} {Bounds(a)} / {b} {Bounds(b)}");
            Require(Bounds("RemoveButton").Right+8<=Bounds("CloseButton").Left,$"Detect buttons overlap at {width}x{height}: {Bounds("RemoveButton")} / {Bounds("CloseButton")}");
            Require(Bounds("VideoGrid").Height>=110,$"Detect list collapsed at {width}x{height}: {Bounds("VideoGrid")}");
            var grid=(DataGrid)window.FindName("VideoGrid");var title=grid.Columns.Single(c=>Equals(c.Header,"Vídeo"));
            string Widths()=>string.Join(" | ",grid.Columns.Select(c=>$"{c.Header} {c.ActualWidth:0}"));
            Require(grid.Columns.All(c=>c.ActualWidth<=title.ActualWidth)&&grid.Columns.Sum(c=>c.ActualWidth)<=grid.ActualWidth+1,$"Detect table columns at {width}x{height}: {Widths()}");
            // Colunas vizinhas alargadas e a do vídeo arrastada até o fim: o nome da aula continua legível.
            var widths=grid.Columns.Select(c=>c.Width).ToList();
            foreach(var column in grid.Columns.Where(c=>c.Width.IsStar))column.Width=new DataGridLength(column==title?1:400);
            Layout(window);Require(title.ActualWidth>=230,$"Detect: video name squeezed: {Widths()}");
            for(var i=0;i<widths.Count;i++)grid.Columns[i].Width=widths[i];
            Layout(window);
            Require(headerScroll.ScrollableHeight<1,$"Detect fields scroll at {width}x{height}: {headerScroll.ScrollableHeight:0} hidden.");
            Require(!((Button)window.FindName("AddButton")).IsEnabled,"Add enabled without an open page.");
            Save(window,$"detect-{width:0}x{height:0}-{(dark?"dark":"light")}");
        }
        // Os módulos do curso aparecem antes das aulas; sem eles, a janela avisa em vez de inventar.
        var modules=(TextBlock)window.FindName("ModulesNote");
        Require(modules.Visibility==Visibility.Collapsed,"Detect: modules shown before the page is open.");
        window.ShowModules();Require(modules.Text==CourseDownloader.Core.MediaDetection.NoModules,"Detect: missing modules warning.");
        window.List.Follow(new("lista",Total:300){CourseModules=Enumerable.Range(1,24).Select(i=>new CourseDownloader.Core.CourseModule($"Assunto número {i}",i)).ToList()});
        window.ShowModules();Layout(window);
        Require(modules.Text.StartsWith("Módulos do curso (24, com 300 vídeos; passe o mouse para ver todos): Assunto número 1 (1 vídeo)",StringComparison.Ordinal)&&(modules.ToolTip as string)?.Split('\n').Length==24
            &&modules.ActualHeight is >10 and <51,$"Detect: modules of the course: {modules.ActualHeight:0} {modules.Text}");
        Require(((FrameworkElement)window.FindName("VideoGrid")).ActualHeight>=110,"Detect: list collapsed by the modules.");
        Save(window,$"detect-modules-{(dark?"dark":"light")}");
        // 1366x768 com escala de 125%: os campos rolam, a lista e os botões ficam.
        WindowFocus.Fit(window,800,500);Layout(window);
        Require(window.ActualHeight<=500.6,$"Detect window larger than a low screen: {window.ActualHeight}");
        var low=(FrameworkElement)VisualTreeHelper.GetParent(WindowResize.Body(window));
        foreach(var name in new[]{"VideoGrid","CloseButton","AddButton"})
        {
            var element=(FrameworkElement)window.FindName(name);var bounds=element.TransformToAncestor(low).TransformBounds(new Rect(element.RenderSize));
            Require(bounds.Height>0&&bounds.Bottom<=low.ActualHeight-19,$"Detect control hidden on a low screen: {name} {bounds}");
        }
        Require(headerScroll.ScrollableHeight>0,"Detect fields cut on a low screen.");
        // Marcar todos, desmarcar, remover os marcados e tirar uma linha pelo ✕ (inclusive a protegida por DRM).
        void Click(Button button){button.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));Layout(window);}
        Button mark=(Button)window.FindName("MarkButton"),remove=(Button)window.FindName("RemoveButton");
        Require(Equals(mark.Content,CourseDownloader.Core.CourseTracks.UnmarkAllLabel)&&remove.IsEnabled,"Detect: all marked not shown.");
        Click(mark);Require(window.List.Marked.Count==0&&!remove.IsEnabled&&Equals(mark.Content,CourseDownloader.Core.CourseTracks.MarkAllLabel),"Detect: unmark all.");
        Click(mark);Require(window.List.Marked.SequenceEqual([1]),"Detect: mark all.");
        ((TextBox)window.FindName("ModuleText")).Text=" Fundamentos ";Click((Button)window.FindName("ApplyModule"));
        Require(window.List.EditedModules.Single() is {Key:1,Value:"Fundamentos"}&&window.List.Videos[1].Modulo=="","Detect: module of the marked videos.");
        Require(Below((DataGrid)window.FindName("VideoGrid")).OfType<TextBox>().Any(b=>b.Text=="Fundamentos"),"Detect: module column.");
        Click(remove);Require(window.List.Videos.Select(v=>v.Id).SequenceEqual([2])&&!mark.IsEnabled&&!remove.IsEnabled,"Detect: remove marked.");
        static IEnumerable<DependencyObject> Below(DependencyObject parent){for(var i=0;i<VisualTreeHelper.GetChildrenCount(parent);i++){var child=VisualTreeHelper.GetChild(parent,i);yield return child;foreach(var inner in Below(child))yield return inner;}}
        var row=Below((DataGrid)window.FindName("VideoGrid")).OfType<Button>().Single(b=>Equals(b.Content,"✕"));
        Click(row);Require(window.List.Videos.Count==0,"Detect: remove one row.");
        // Terminar ou parar mantém a lista e mostra que acabou; fechar sem querer no meio da procura não apaga nada.
        Button start=(Button)window.FindName("StartButton"),close=(Button)window.FindName("CloseButton"),add=(Button)window.FindName("AddButton");var progress=(ProgressBar)window.FindName("Progress");
        foreach(var end in new CourseDownloader.Core.CaptureEvent[]{new("pronto",2,2),new("parado",2)})
        {
            var run=new CourseDownloader.Core.DetectionRun();
            window.Simulate(run,new CourseDownloader.Core.CaptureEvent("midias"){Items=[new(11,"A","hls","s",[],"",false,false,0),new(12,"B","hls","s",[],"",false,false,0)]});
            Require(progress.IsIndeterminate&&Equals(close.Content,"Parar")&&!start.IsEnabled,"Detect: detection in progress not shown.");
            if(end.Kind=="parado"){Click(close);Require(window.IsVisible&&run.StopRequested&&!run.Token.IsCancellationRequested,"Detect: stop discarded the detection.");}
            window.Simulate(run,end);Layout(window);
            Click(close);Require(window.IsVisible&&!run.Token.IsCancellationRequested,"Detect: double click on stop discarded the videos.");
            Require(window.List.Videos.Count==2&&add.IsEnabled&&!progress.IsIndeterminate,"Detect: videos lost when the detection ends: "+end.Kind);
            Require(Equals(close.Content,"Fechar")&&Equals(start.Content,CourseDownloader.Core.MediaDetection.AgainLabel)&&start.IsEnabled&&!start.IsDefault,"Detect: detection can restart by accident: "+end.Kind);
            if(end.Kind=="parado")Save(window,$"detect-stopped-{(dark?"dark":"light")}");
            window.EndSimulation();window.List.Clear();
        }
        // O site parou de entregar os vídeos: a janela diz por quê e deixa continuar, sem perder a lista.
        var notice=(Border)window.FindName("Notice");var text=(TextBlock)window.FindName("NoticeText");var resume=(Button)window.FindName("ResumeButton");
        var halted=new CourseDownloader.Core.DetectionRun();Layout(window);
        Require(!notice.IsVisible,"Detect: notice without a reason.");
        window.Simulate(halted,new("midias"){Items=[new(11,"A","hls","s",[],"",false,false,0)]},new("pausa"){Reason="pagina",PageMessage="Não foi possível carregar o vídeo. Tente recarregar.",Seconds=120,Left=319});Layout(window);
        Require(notice.IsVisible&&text.Text.StartsWith("Detecção em pausa. A página parou de carregar os vídeos",StringComparison.Ordinal)&&!progress.IsIndeterminate&&Equals(resume.Content,CourseDownloader.Core.MediaDetection.RetryNowLabel)&&Equals(close.Content,"Parar"),"Detect: paused detection not explained: "+text.Text);
        window.Simulate(halted,new CourseDownloader.Core.CaptureEvent("retomada"){Left=319});Layout(window);
        Require(!notice.IsVisible&&progress.IsIndeterminate,"Detect: notice kept after the pause.");
        window.Simulate(halted,new CourseDownloader.Core.CaptureEvent("interrompido",1){Reason="login",Left=319});Layout(window);
        Require(notice.IsVisible&&resume.IsVisible&&Equals(close.Content,"Fechar")&&add.IsEnabled,"Detect: interrupted detection not explained.");
        Require(((DataGrid)window.FindName("VideoGrid")).ActualHeight>=CourseDownloader.Core.MediaDetection.MinimumList-1,"Detect: list collapsed by the notice.");
        Save(window,$"detect-interrupted-{(dark?"dark":"light")}");
        Click(resume);Layout(window);
        Require(!notice.IsVisible&&progress.IsIndeterminate&&window.List.Videos.Count==1&&Equals(close.Content,"Parar"),"Detect: interrupted detection did not continue from where it was.");
        window.EndSimulation();window.List.Clear();
    }
    /// <summary>Marca as trilhas do exemplo, confere os controles nos dois tamanhos e clica em Montar JSON.</summary>
    internal static void VerifyTracks(TracksWindow window)
    {
        var tracks=(DataGrid)window.FindName("TrackGrid");var lessons=(DataGrid)window.FindName("LessonGrid");var build=(Button)window.FindName("BuildButton");
        for(var i=0;i<100&&tracks.Items.Count==0;i++){Thread.Sleep(50);Layout(window);}
        Require(tracks.Items.Count==3&&!build.IsEnabled,$"Last catalog not loaded: {tracks.Items.Count} tracks");
        window.Choose();Layout(window);
        foreach(var (width,height) in new[]{(window.Width,window.Height),(WindowResize.Design(window).Width,WindowResize.Design(window).Height)})
        {
            window.Width=width;window.Height=height;Layout(window);
            var content=WindowResize.Body(window);var root=(FrameworkElement)VisualTreeHelper.GetParent(content);
            var inside=new Rect(19,19,root.ActualWidth-38,root.ActualHeight-38);
            foreach(var name in new[]{"Url","Filter","Browser","ReadButton","OpenBrowser","Search","ShowAll","TrackGrid","AllButton","UpButton","DownButton","Situation","LessonGrid","ListName","CloseButton","BuildButton"})
            {
                var element=(FrameworkElement)window.FindName(name);
                var bounds=element.TransformToAncestor(root).TransformBounds(new Rect(element.RenderSize));
                Require(bounds.Width>0&&bounds.Height>0&&inside.Contains(bounds),$"Tracks control clipped at {width}x{height}: {name} {bounds} in {inside}");
            }
            // Campo vazio mostra o exemplo inteiro; preenchido, esconde.
            foreach(var name in new[]{"Url","Filter","Search","ListName"})
            {
                var field=(TextBox)window.FindName(name);var hint=((Panel)field.Parent).Children.OfType<TextBlock>().Single(t=>t.Style==window.FindResource("Hint")&&BindingOperations.GetBinding(t,FrameworkElement.TagProperty)?.ElementName==name);
                var text=field.Text;
                field.Text="";Layout(window);
                var full=new TextBlock{Text=hint.Text,FontFamily=hint.FontFamily,FontSize=hint.FontSize};full.Measure(new Size(double.PositiveInfinity,double.PositiveInfinity));
                Require(hint.IsVisible&&hint.ActualWidth+0.6>=full.DesiredSize.Width,$"Tracks hint clipped at {width}x{height}: {name} {hint.ActualWidth} of {full.DesiredSize.Width}");
                FieldHint.Verify(field,hint,name);
                if(name=="Search")Save(window,$"tracks-hint-{width:0}x{height:0}");
                field.Text="x";Layout(window);
                Require(!hint.IsVisible,$"Tracks hint over the text: {name}");
                field.Text=text;Layout(window);
            }
            // Os controles de uma mesma linha têm o mesmo topo e a mesma altura.
            foreach(var line in new[]{new[]{"Url","Filter","Browser","ReadButton"},new[]{"ListName","CloseButton","BuildButton"},new[]{"Search","Situation"}})
            {
                var boxes=line.Select(n=>(FrameworkElement)window.FindName(n)).Select(e=>e.TransformToAncestor(root).TransformBounds(new Rect(e.RenderSize))).ToList();
                Require(boxes.All(b=>Math.Abs(b.Top-boxes[0].Top)<1&&Math.Abs(b.Height-boxes[0].Height)<1),"Tracks controls misaligned: "+string.Join(", ",line.Zip(boxes)));
            }
            foreach(var header in Headers(window))
                Require(header.ActualWidth>=header.DesiredWidth,$"Tracks header clipped: {header.Text}");
            Require(lessons.ActualHeight>=150,$"Tracks table collapsed: {lessons.ActualHeight}");
            Save(window,$"tracks-{width:0}x{height:0}");
        }
        Require(lessons.Items.Count==5&&((ComboBox)Find(lessons,typeof(ComboBox))!).SelectedItem!=null,"File of each lesson not shown");
        // O filtro pela situação mostra só as aulas pedidas, com a quantidade, e não muda a lista montada.
        var situation=(ComboBox)window.FindName("Situation");
        foreach(var (option,text,count) in new[]{(2,"Sem arquivo (1)",1),(1,"Em dúvida (0)",0),(3,"Com arquivo (4)",4)})
        {
            situation.SelectedIndex=option;Layout(window);
            Require(lessons.Items.Count==count&&Find(situation,typeof(ContentPresenter)) is ContentPresenter shown&&Find(shown,typeof(TextBlock)) is TextBlock label&&label.Text==text,$"Lessons not filtered by file: {text} {lessons.Items.Count}");
            if(option==2)Save(window,"tracks-sem-arquivo");
        }
        Require(build.IsEnabled,"Build button disabled");
        VerifyBlockedGrid(window,tracks,"trilhas-bloqueada");
        build.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
    }
    /// <summary>Textos dos cabeçalhos das tabelas, com a largura que cada um precisa para não ser cortado.</summary>
    private static List<(string Text,double ActualWidth,double DesiredWidth)> Headers(DependencyObject parent)
    {
        var found=new List<(string,double,double)>();
        for(var i=0;i<VisualTreeHelper.GetChildrenCount(parent);i++)
        {
            var child=VisualTreeHelper.GetChild(parent,i);
            if(child is DataGridColumnHeader{Column:not null,Content:string} header&&Find(header,typeof(TextBlock)) is TextBlock text)
            {
                var free=new TextBlock{Text=text.Text,FontFamily=text.FontFamily,FontSize=text.FontSize,FontWeight=text.FontWeight,FontStyle=text.FontStyle,FontStretch=text.FontStretch};
                free.Measure(new Size(double.PositiveInfinity,double.PositiveInfinity));
                var room=header.ActualWidth-text.TranslatePoint(new Point(),header).X;
                found.Add((text.Text,room,free.DesiredSize.Width));
            }
            else found.AddRange(Headers(child));
        }
        return found;
    }
    private static DependencyObject? Find(DependencyObject parent,Type type)
    {
        for(var i=0;i<VisualTreeHelper.GetChildrenCount(parent);i++)
        {
            var child=VisualTreeHelper.GetChild(parent,i);
            if(type.IsInstanceOfType(child))return child;
            if(Find(child,type) is {} found)return found;
        }
        return null;
    }
    /// <summary>No fim da captura o Studio volta para a frente de outro programa, mesmo minimizado, e no estado em que estava.</summary>
    internal static void VerifyBringToFront(Window window)
    {
        var oldState=window.WindowState;
        using var other=System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("notepad.exe"){UseShellExecute=false})!;
        try
        {
            for(var i=0;i<100&&other.MainWindowHandle==IntPtr.Zero;i++){Thread.Sleep(100);other.Refresh();}
            Require(other.MainWindowHandle!=IntPtr.Zero,"The covering window did not open.");
            foreach(var state in new[]{WindowState.Maximized,WindowState.Normal})
            {
                window.WindowState=state;Layout(window);
                window.WindowState=WindowState.Minimized;Layout(window);
                WindowFocus.BringToFront(window);Layout(window);
                Require(window.WindowState==state,$"Studio not restored after a capture: {window.WindowState} (expected {state})");
                Require(!window.Topmost,"Studio stayed always on top after a capture.");
                Require(WindowFocus.IsAbove(window,other.MainWindowHandle),$"Studio left behind another program after a capture ({state}).");
            }
        }
        finally{if(!other.HasExited)other.Kill();window.WindowState=oldState;Layout(window);}
    }
    /// <summary>Fechar a janela de captura (Fechar ou X, com ou sem captura antes) devolve o Studio, com o navegador aberto por cima dele.</summary>
    internal static void VerifyCaptureClose(Window window,Func<CaptureWindow> open)
    {
        var oldState=window.WindowState;
        try
        {
            foreach(var state in new[]{WindowState.Maximized,WindowState.Normal})
            foreach(var minimized in new[]{false,true})
            foreach(var afterCapture in new[]{false,true})
            foreach(var button in new[]{true,false})
            {
                var scenario=$"{state}, minimized={minimized}, afterCapture={afterCapture}, button={button}";
                window.WindowState=state;WindowFocus.BringToFront(window);Layout(window);
                var capture=open();Layout(capture);
                using var other=System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("notepad.exe"){UseShellExecute=false})!;
                try
                {
                    for(var i=0;i<100&&other.MainWindowHandle==IntPtr.Zero;i++){Thread.Sleep(100);other.Refresh();}
                    Require(other.MainWindowHandle!=IntPtr.Zero,"The covering window did not open.");
                    if(minimized){window.WindowState=WindowState.Minimized;Layout(window);}
                    // Depois de falhar ou cancelar, a captura se traz para a frente; senão, a pessoa clica nela.
                    if(afterCapture||minimized)WindowFocus.BringToFront(capture);else capture.Activate();
                    Layout(capture);
                    if(button)((Button)capture.FindName("CloseButton")).RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
                    else capture.Close();
                    Layout(window);Thread.Sleep(200);Layout(window);
                    Require(!capture.IsVisible,$"Capture window still open ({scenario}).");
                    Require(window.IsVisible&&window.WindowState==state,$"Studio gone after closing the capture window: {window.WindowState} ({scenario}).");
                    Require(WindowFocus.IsAbove(window,other.MainWindowHandle),$"Studio left behind another program after closing the capture window ({scenario}).");
                }
                finally{if(!other.HasExited)other.Kill();if(capture.IsVisible)capture.Close();}
            }
        }
        finally{window.WindowState=oldState;Layout(window);}
    }
    [System.Runtime.InteropServices.DllImport("user32.dll",CharSet=System.Runtime.InteropServices.CharSet.Unicode)]
    private static extern IntPtr GetProp(IntPtr window,string name);
    private delegate int DragCall(IntPtr self,IntPtr data,int keys,long point,ref int effect);
    private delegate int DragOverCall(IntPtr self,int keys,long point,ref int effect);
    private delegate int DragLeaveCall(IntPtr self);
    /// <summary>Arrasta arquivos até o centro do controle pela interface IDropTarget da janela. Devolve se ela aceitou.</summary>
    internal static bool Drop(Window window,FrameworkElement target,string[] files,Action? hovering=null)
    {
        const int copy=1,move=2,link=4,leftButton=1;
        Layout(window);
        var drop=GetProp(new System.Windows.Interop.WindowInteropHelper(window).Handle,"OleDropTargetInterface");
        Require(drop!=IntPtr.Zero,"Window does not accept dropped files: "+window.Title);
        var table=System.Runtime.InteropServices.Marshal.ReadIntPtr(drop);
        T Method<T>(int slot) where T:Delegate=>System.Runtime.InteropServices.Marshal.GetDelegateForFunctionPointer<T>(System.Runtime.InteropServices.Marshal.ReadIntPtr(table,slot*IntPtr.Size));
        var center=target.PointToScreen(new Point(target.ActualWidth/2,target.ActualHeight/2));
        var point=((long)(int)center.Y<<32)|(uint)(int)center.X;
        var data=System.Runtime.InteropServices.Marshal.GetComInterfaceForObject(new DataObject(DataFormats.FileDrop,files),typeof(System.Runtime.InteropServices.ComTypes.IDataObject));
        try
        {
            void Ok(int result)=>System.Runtime.InteropServices.Marshal.ThrowExceptionForHR(result);
            var effect=copy|move|link;
            Ok(Method<DragCall>(3)(drop,data,leftButton,point,ref effect));
            effect=copy|move|link;
            Ok(Method<DragOverCall>(4)(drop,leftButton,point,ref effect));
            Require(effect is 0 or copy,$"Dropping must copy, never move or link: {effect}");
            Layout(window);hovering?.Invoke();
            var accepted=effect==copy;
            if(accepted){effect=copy|move|link;Ok(Method<DragCall>(6)(drop,data,0,point,ref effect));}
            else Ok(Method<DragLeaveCall>(5)(drop));
            Layout(window);
            return accepted;
        }
        finally{System.Runtime.InteropServices.Marshal.Release(data);}
    }
    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern bool GetKeyboardState(byte[] keys);
    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern bool SetKeyboardState(byte[] keys);
    /// <summary>Pressiona as teclas com Ctrl marcado no estado de teclado desta thread, o mesmo que o WPF consulta.</summary>
    internal static void Accents(TextBox field)
    {
        const string name="Programação é fácil: C# & UX/UI (1ª edição)";
        var typed=field.Text;
        field.Text="";field.Focus();
        foreach(var letter in name)
            field.RaiseEvent(new TextCompositionEventArgs(Keyboard.PrimaryDevice,new TextComposition(InputManager.Current,field,letter.ToString())){RoutedEvent=TextCompositionManager.TextInputEvent});
        Require(field.Text==name,"Course name lost accents: "+field.Text);
        field.Text=typed;
        Console.WriteLine("PASS: accents and symbols in the course name");
    }
    internal static void TabShortcuts(Window window,TabControl tabs,TextBox field)
    {
        var original=new byte[256];GetKeyboardState(original);
        var typed=field.Text;
        int Press(Key key,params Key[] held)
        {
            var state=(byte[])original.Clone();
            foreach(var modifier in new[]{Key.LeftCtrl,Key.RightCtrl,Key.LeftShift,Key.RightShift,Key.LeftAlt,Key.RightAlt})state[KeyInterop.VirtualKeyFromKey(modifier)]=0;
            foreach(var modifier in held)state[KeyInterop.VirtualKeyFromKey(modifier)]=0x80;
            SetKeyboardState(state);
            try
            {
                var source=PresentationSource.FromVisual(window)!;
                var target=tabs.SelectedIndex==0?(UIElement)field:(TabItem)tabs.SelectedItem;
                target.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice,source,0,key){RoutedEvent=Keyboard.PreviewKeyDownEvent});
            }
            finally{SetKeyboardState(original);}
            Layout(window);
            return tabs.SelectedIndex;
        }
        tabs.SelectedIndex=0;Layout(window);field.Focus();
        foreach(var (key,expected) in new[]{(Key.NumPad4,3),(Key.NumPad1,0),(Key.D2,1),(Key.D5,1),(Key.D1,0),(Key.NumPad9,3),(Key.Tab,0),(Key.D7,0),(Key.D0,0)})
            Require(Press(key,Key.LeftCtrl)==expected,$"Ctrl+{key} opened tab {tabs.SelectedIndex}, expected {expected}.");
        Require(Press(Key.Tab,Key.LeftCtrl,Key.LeftShift)==3,"Ctrl+Shift+Tab did not go back.");
        tabs.SelectedIndex=0;Layout(window);
        Require(Press(Key.NumPad3)==0&&Press(Key.D3,Key.LeftCtrl,Key.LeftAlt)==0&&field.Text==typed,"Typing a number changed the tab.");
        Require(((TabItem)tabs.Items[1]).ToolTip is string help&&help.EndsWith("Ctrl+2",StringComparison.Ordinal),"Tab shortcut missing from the tooltip.");
        Console.WriteLine("PASS: browser-style tab shortcuts");
    }
    internal static void ReceivedLists(Window window,FrameworkElement panel,bool dark)
    {
        Layout(window);
        Combo((ComboBox)panel.FindName("Messages"),dark);
        Require(Color(window.Background)==(dark?"#ff111827":"#ffe9edf2"),"Received lists window palette mismatch.");
        Require(((DataGrid)panel.FindName("Preview")).Items.Count==2&&((Button)panel.FindName("Accept")).IsEnabled,"Received list not shown.");
        Save(window,$"{(dark?"dark":"light")}-received-lists");
    }
    internal static void VerifyUpdateNotice(Window window,FrameworkElement notice,FrameworkElement[] buttons)
    {
        Layout(window);
        Require(notice.IsVisible&&notice.ActualHeight is >=30 and <90,$"Update notice height: {notice.ActualHeight}");
        foreach(var button in buttons)
        {
            var at=button.TranslatePoint(new Point(0,0),notice);
            Require(button.ActualHeight>=24&&at.X>=0&&at.Y>=0&&at.X+button.ActualWidth<=notice.ActualWidth+1&&at.Y+button.ActualHeight<=notice.ActualHeight+1,"Update notice button clipped.");
        }
        Save(window,"update-notice");
    }
    internal static void Verify(Window window,TabControl tabs,Action<bool> theme,FrameworkElement youtube,bool originalTheme)
    {
        var oldWidth=window.Width;var oldHeight=window.Height;var oldState=window.WindowState;var oldTab=tabs.SelectedIndex;
        try
        {
            window.WindowState=WindowState.Normal;
            foreach(var (width,height) in new[]{(1000d,600d),(1280d,800d)})
            foreach(bool dark in new[]{false,true})
            {
                window.Width=width;window.Height=height;
                theme(dark);
                tabs.SelectedIndex=0;Layout(window);
                var mode=(ComboBox)window.FindName("OutputMode");
                var concurrency=(ComboBox)window.FindName("Concurrency");
                var quality=(ComboBox)window.FindName("CompilationQuality");
                Combo(mode,dark);Combo(concurrency,dark);Combo(quality,dark);
                var check=(CheckBox)window.FindName("DirectDestination");
                Require(Part<Border>(check,"CheckChrome").ActualHeight>=16,"Checkbox collapsed.");
                var start=(Button)window.FindName("StartButton");
                Require(Color(Part<Border>(start,"ButtonChrome").Background)=="#ff1d4ed8","Primary action palette mismatch.");
                var installed=window.GetType().Assembly.GetName().Version!.ToString(3);
                var headerVersion=(TextBlock)window.FindName("HeaderVersion");
                Require(headerVersion.Text.StartsWith("Versão "+installed+" ",StringComparison.Ordinal)&&headerVersion.ActualHeight>0,"Installed version missing from header: "+headerVersion.Text);
                Require(((TextBlock)window.FindName("SettingsVersion")).Text=="Versão instalada: "+installed,"Installed version missing from settings.");
                var header=Part<System.Windows.Controls.Primitives.TabPanel>(tabs,"HeaderPanel");
                foreach(TabItem item in tabs.Items)
                {
                    var position=item.TranslatePoint(new Point(0,0),header);
                    Require(position.Y>=-1&&position.Y+item.ActualHeight<=header.ActualHeight+1,"Tab header clipped.");
                    // TabPanel arranges without Margin; the chrome must still get its full desired size.
                    var chrome=Part<Border>(item,"TabChrome");
                    Require(item.Margin==new Thickness(0),"TabItem margin is ignored by TabPanel and clips the tab chrome.");
                    Require(chrome.ActualHeight+0.5>=chrome.DesiredSize.Height&&chrome.ActualWidth+0.5>=chrome.DesiredSize.Width,$"Tab chrome clipped: {item.Header} {chrome.ActualWidth:0.0}x{chrome.ActualHeight:0.0} < {chrome.DesiredSize.Width:0.0}x{chrome.DesiredSize.Height:0.0}.");
                }
                var tab=(TabItem)tabs.Items[0];
                Require(Color(Part<Border>(tab,"TabChrome").Background)=="#ff1d4ed8","Selected tab is not blue.");
                var table=(DataGrid)window.FindName("LessonGrid");
                var action=(Button)window.FindName("StartButton");
                var actionBottom=action.TranslatePoint(new Point(0,action.ActualHeight),window).Y;
                Require(actionBottom<=window.ActualHeight-8,$"Download action outside window: {actionBottom} / {window.ActualHeight}");
                Require(table.ActualHeight>=64&&((RowDefinition)window.FindName("LibraryTableRow")).ActualHeight>=64,$"Library table collapsed or clipped: {width}x{height}, row={((RowDefinition)window.FindName("LibraryTableRow")).ActualHeight}, window={window.ActualHeight}.");
                Save(window,$"{width:0}x{height:0}-{(dark?"dark":"light")}-library");
                // Exercise actual editable and selected-value templates, not just Control.Background.
                var text=concurrency.Text;
                concurrency.Text="7";Layout(window);
                Require(Part<TextBox>(concurrency,"PART_EditableTextBox").Text=="7","Editable concurrency binding failed.");
                concurrency.Text=text;
                var original=mode.SelectedIndex;
                mode.SelectedIndex=1;Layout(window);
                Require(Part<ContentPresenter>(mode,"SelectionText").Content?.ToString()?.Contains("módulo")==true,"Selected output mode not rendered.");
                mode.SelectedIndex=original;
                mode.IsDropDownOpen=true;Layout(window);
                try
                {
                    Require(Part<Popup>(mode,"PART_Popup").IsOpen,"Dropdown popup failed to open.");
                    Require(Color(Part<Border>(mode,"PopupChrome").Background)==(dark?"#ff1e293b":"#fff2f4f7"),"Popup palette mismatch.");
                }
                finally{mode.IsDropDownOpen=false;}
                tabs.SelectedIndex=1;Layout(window);
                foreach(var name in new[]{"LoginBrowser","SavedAccounts","Privacy","PlaylistMode","Audience"})Combo((ComboBox)youtube.FindName(name),dark);
                var queue=(DataGrid)youtube.FindName("Queue");
                Require(queue.ActualHeight>=64&&((RowDefinition)youtube.FindName("QueueTableRow")).ActualHeight>=64,$"YouTube queue collapsed or clipped: {width}x{height}, row={((RowDefinition)youtube.FindName("QueueTableRow")).ActualHeight}.");
                var id=(TextBox)youtube.FindName("ExistingVideoId");
                Require(Part<Border>(id,"InputChrome").ActualHeight>=32,"Video ID field collapsed.");
                var options=(ScrollViewer)youtube.FindName("OptionsScroll");
                options.ScrollToTop();Layout(window);
                Save(window,$"{width:0}x{height:0}-{(dark?"dark":"light")}-youtube");
                tabs.SelectedIndex=2;Layout(window);
                Save(window,$"{width:0}x{height:0}-{(dark?"dark":"light")}-settings");
                tabs.SelectedIndex=3;Layout(window);
                Save(window,$"{width:0}x{height:0}-{(dark?"dark":"light")}-youtube-downloads");
            }
        }
        finally
        {
            theme(originalTheme);window.Width=oldWidth;window.Height=oldHeight;window.WindowState=oldState;tabs.SelectedIndex=oldTab;Layout(window);
        }
    }
}
