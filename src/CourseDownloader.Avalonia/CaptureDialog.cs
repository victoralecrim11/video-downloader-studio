using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using CourseDownloader.Core;

namespace CourseDownloader.AvaloniaDesktop;

/// <summary>"Capturar vídeos pelo navegador": cola a URL de uma aula, o Studio usa o navegador selecionado e captura o curso.</summary>
internal sealed class CaptureDialog : Window
{
    private readonly TextBox url=new(){Watermark="https://... (página do curso ou de um vídeo)"};
    private readonly TextBox destination=new();
    private readonly Button browse=new(){Content="Procurar...",Margin=new Thickness(8,0,0,0)};
    private readonly CheckBox direct=new(){Content="Pasta escolhida já é a pasta do curso"};
    internal bool IsRunning=>running!=null;
    private readonly ComboBox browser=new(){ItemsSource=CourseCapture.BrowserLabels,SelectedIndex=0,MinWidth=180};
    private readonly CheckBox number=new(){Content=CourseCapture.NumberModulesLabel,IsChecked=true};
    private readonly CheckBox listOnly=new(){Content=CourseCapture.ListOnlyLabel};
    private readonly bool hasLessons;
    private readonly CheckBox openBrowser=new(){Content=CourseCapture.OpenBrowserLabel,IsChecked=true};
    private readonly TextBox setupUrl=new(){IsReadOnly=true};
    private readonly ProgressBar progress=new(){Minimum=0,Maximum=1,Height=8};
    private readonly TextBlock message=new(){TextWrapping=TextWrapping.Wrap};
    private readonly TextBox log=new(){IsReadOnly=true,AcceptsReturn=true,TextWrapping=TextWrapping.Wrap,FontFamily=new FontFamily("monospace"),FontSize=12};
    private readonly Button start=Action("Capturar","green");
    private readonly Button close=Action("Cancelar","red");
    private readonly Button add=Action("","blue");
    private readonly Version version;
    private readonly bool removeDuplicates;
    private readonly ScrollViewer headerScroll,logView;
    private readonly StackPanel footer;
    private CancellationTokenSource? running;
    private CaptureResult? partial;
    private readonly (string Folder,bool Direct) initial;
    public CaptureResult? Result{get;private set;}
    /// <summary>Destino escolhido nesta janela; null quando não mudou (vale o que estiver na Biblioteca).</summary>
    public (string Folder,bool Direct)? NewDestination=>Chosen==initial?null:Chosen;
    private (string Folder,bool Direct) Chosen=>((destination.Text??"").Trim(),direct.IsChecked==true);

    private static Button Action(string text,string color)
    {
        var b=new Button{Content=text,MinHeight=40,MinWidth=120,Padding=new Thickness(16,8),Margin=new Thickness(10,0,0,0)};
        b.Classes.Add(color);return b;
    }

    public CaptureDialog(Version version,bool removeDuplicates,string folder,bool directFolder,bool hasLessons=false,bool fetchModules=false)
    {
        this.version=version;this.removeDuplicates=removeDuplicates;
        destination.Text=folder;direct.IsChecked=directFolder;initial=Chosen;
        this.hasLessons=hasLessons;listOnly.IsEnabled=hasLessons;listOnly.IsChecked=hasLessons&&fetchModules;
        listOnly.IsCheckedChanged+=(_,_)=>EnableDestination();EnableDestination();
        Title="Capturar vídeos pelo navegador";Width=760;Height=780;MinWidth=600;MinHeight=720;WindowStartupLocation=WindowStartupLocation.CenterOwner;
        start.IsDefault=true;start.FontWeight=add.FontWeight=FontWeight.SemiBold;add.IsVisible=false;close.IsCancel=true;
        ToolTip.SetTip(number,CourseCapture.NumberModulesTip);
        ToolTip.SetTip(listOnly,CourseCapture.ListOnlyTip);ToolTip.SetShowOnDisabled(listOnly,true);
        ToolTip.SetTip(openBrowser,CourseCapture.OpenBrowserTip);
        ToolTip.SetTip(destination,"Onde ficam os vídeos e o JSON do curso. É a mesma Pasta de destino da Biblioteca: se você mudar aqui, muda lá quando os vídeos entrarem na tabela.");
        ToolTip.SetTip(direct,"Marcado: tudo fica direto na pasta escolhida. Desmarcado: o Studio cria dentro dela uma pasta com o nome do curso.");
        browse.Click+=async(_,_)=>await PickFolder();
        var folderLabel=new TextBlock{Text="Pasta de destino",FontWeight=FontWeight.SemiBold,VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(0,0,8,0)};
        DockPanel.SetDock(folderLabel,Dock.Left);DockPanel.SetDock(browse,Dock.Right);
        var copy=new Button{Content="Copiar endereço",Margin=new Thickness(8,0,0,0)};
        copy.Click+=async(_,_)=>{
            try{if(Clipboard is { } clipboard){await clipboard.SetTextAsync(setupUrl.Text);message.Text="Endereço copiado. Cole na barra do navegador.";return;}}
            catch(Exception){}
            setupUrl.Focus();setupUrl.SelectAll();message.Text="Não foi possível copiar. Use Ctrl+C no endereço selecionado.";
        };
        DockPanel.SetDock(copy,Dock.Right);
        var setup=new StackPanel{Spacing=4,Margin=new Thickness(28,0,0,0),Children={
            new TextBlock{Text=CourseCapture.OpenBrowserSetup,TextWrapping=TextWrapping.Wrap,FontSize=12},
            new DockPanel{Children={copy,setupUrl}}}};
        var browserHint=new TextBlock{TextWrapping=TextWrapping.Wrap,FontSize=12};
        void ShowSetup(){
            bool supported=CourseCapture.SupportsOpenBrowser(SelectedBrowser);
            openBrowser.IsVisible=supported;openBrowser.IsEnabled=supported&&running==null;
            setup.IsVisible=supported&&openBrowser.IsChecked==true;
            setupUrl.Text=CourseCapture.OpenBrowserSetupUrl(SelectedBrowser);
            browserHint.Text=CourseCapture.BrowserHint(SelectedBrowser);browserHint.IsVisible=!supported;
        }
        openBrowser.IsCheckedChanged+=(_,_)=>ShowSetup();
        browser.SelectionChanged+=(_,_)=>ShowSetup();ShowSetup();
        var header=new StackPanel{Spacing=8,Children={
            new TextBlock{Text="Cole o endereço da página do curso ou de um vídeo. O Studio captura o link e o módulo de cada vídeo e coloca todos na tabela, prontos para baixar. O JSON do curso fica salvo na pasta de destino.",TextWrapping=TextWrapping.Wrap},
            new TextBlock{Text="Se o navegador pedir login, entre: a captura volta para o curso e começa sozinha. Use só em cursos que você tem direito de acessar.",TextWrapping=TextWrapping.Wrap,FontSize=12},
            new TextBlock{Text="Endereço do curso ou do vídeo",FontWeight=FontWeight.SemiBold},url,
            new DockPanel{Children={folderLabel,browse,destination}},direct,
            new WrapPanel{Children={new TextBlock{Text="Navegador",VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(0,0,8,0)},browser,new Border{Width=20},number}},listOnly,browserHint,openBrowser,setup
            }};
        var footer=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right,Children={close,start,add}};
        var grid=new Grid{Margin=new Thickness(20),RowDefinitions=new RowDefinitions("Auto,Auto,*,Auto"),RowSpacing=10};
        logView=new ScrollViewer{Content=log};this.footer=footer;
        // Em tela baixa os campos rolam; andamento, registro e botões continuam sempre à vista.
        headerScroll=new ScrollViewer{Content=header,AllowAutoHide=false,HorizontalScrollBarVisibility=Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled,VerticalScrollBarVisibility=Avalonia.Controls.Primitives.ScrollBarVisibility.Auto};
        var state=new StackPanel{Spacing=8,Children={progress,message}};
        Grid.SetRow(state,1);Grid.SetRow(logView,2);Grid.SetRow(footer,3);
        grid.Children.Add(headerScroll);grid.Children.Add(state);grid.Children.Add(logView);grid.Children.Add(footer);Content=grid;WindowResize.Enable(this,420);
        void FitHeader()
        {
            if(grid.Bounds.Height<=0)return;
            var limit=Math.Max(60,grid.Bounds.Height-state.Bounds.Height-footer.Bounds.Height-3*grid.RowSpacing-WindowFit.MinimumLog);
            if(Math.Abs(headerScroll.MaxHeight-limit)>0.5)headerScroll.MaxHeight=limit;
        }
        grid.SizeChanged+=(_,_)=>FitHeader();state.SizeChanged+=(_,_)=>FitHeader();footer.SizeChanged+=(_,_)=>FitHeader();
        start.Click+=async(_,_)=>await Capture();
        close.Click+=(_,_)=>{if(running!=null){running.Cancel();message.Text="Parando a captura...";}else Close(false);};
        add.Click+=(_,_)=>AddPartial();
        Closing+=(_,e)=>{if(running!=null){e.Cancel=true;running.Cancel();message.Text="Parando a captura...";}};
        Opened+=(_,_)=>url.Focus();
    }
    /// <summary>O Studio está sendo encerrado: interrompe sem perguntar.</summary>
    internal void Abort()=>running?.Cancel();

    /// <summary>Captura parada no meio: a janela continua aberta e oferece as aulas que já têm link.</summary>
    internal void ShowPartial(CaptureResult? result)
    {
        partial=result;add.IsVisible=result!=null;
        // Enter não pode recomeçar a captura e perder o que já foi capturado.
        add.IsDefault=result!=null;start.IsDefault=result==null;
        // Com fonte larga (DejaVu), três botões no tamanho normal não cabem na largura mínima da janela.
        foreach(var button in new[]{close,start,add}){button.MinWidth=result==null?120:88;button.Padding=new Thickness(result==null?16:10,8);}
        if(result==null)return;
        add.Content=result.AddLabel;message.Text=result.StoppedMessage;start.Content="Capturar de novo";close.Content="Fechar";
    }

    internal void AddPartial()
    {
        if(running!=null||partial==null)return;
        Result=partial;Close(true);
    }

    /// <summary>Confere em --verify-ui que campos e botões ficam inteiros, alinhados e, em tela baixa, que só os campos rolam.</summary>
    internal void VerifyLayout(string theme)
    {
        var grid=(Grid)WindowResize.Body(this);var design=WindowResize.Design(this);
        void Require(bool ok,string text){if(!ok)throw new InvalidOperationException($"Capture dialog ({theme}): {text}");}
        foreach(var (width,height) in new[]{(Width,Height),(design.Width,design.Height),(design.Width,480d)})
        {
            for(var pass=0;pass<4;pass++)
            {
                foreach(var control in Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(grid).OfType<Layoutable>().Prepend(grid))control.InvalidateMeasure();
                grid.Measure(new Size(width,height));grid.Arrange(new Rect(0,0,width,height));
            }
            Rect Box(Control control)=>new(control.TranslatePoint(new Point(),grid)!.Value,control.Bounds.Size);
            // O Grid cresce além da janela quando não há espaço; a referência é o tamanho pedido, não o dele.
            var inside=new Rect(0,0,width-40,height-40).Inflate(0.6);
            var (left,right)=(Box(close),Box(start));
            if(partial!=null)Require(add.IsVisible&&add.IsDefault&&!start.IsDefault&&inside.Contains(Box(add))&&Math.Abs(Box(add).Top-right.Top)<0.6&&Box(add).Left>=right.Right,$"stopped capture not offered at {width}x{height}: {Box(add)} in {inside}");
            Require(Math.Abs(left.Top-right.Top)<0.6&&Math.Abs(left.Height-right.Height)<0.6,$"buttons misaligned at {width}x{height}: {left} / {right}");
            var low=height<design.Height;
            Require(low==(headerScroll.Extent.Height>headerScroll.Viewport.Height+0.6),$"unexpected field scrolling at {width}x{height}: {headerScroll.Extent.Height} in {headerScroll.Viewport.Height}");
            Control[] always=[progress,logView,close,start],fields=[url,destination,browse,direct,browser,number,listOnly,openBrowser,setupUrl];
            foreach(var control in low?always:[..always,..fields])
            {
                var box=Box(control);
                Require(box.Width>0&&box.Height>0&&inside.Contains(box),$"control clipped at {width}x{height}: {control.GetType().Name} {box} in {inside}");
            }
            Require(Box(logView).Height>=60,$"log collapsed at {width}x{height}: {Box(logView)}");
            if(Environment.GetEnvironmentVariable("COURSE_STUDIO_TEST_SCREENSHOTS") is {Length:>0} shots)
            {
                Directory.CreateDirectory(shots);
                using var bitmap=new Avalonia.Media.Imaging.RenderTargetBitmap(new PixelSize((int)width,(int)height),new Vector(96,96));
                bitmap.Render(this);bitmap.Save(Path.Combine(shots,$"linux-capture-{(partial==null?"":"stopped-")}{width:0}x{height:0}-{theme.ToLowerInvariant()}.png"));
            }
        }
        grid.InvalidateMeasure();
    }

    // Só buscar os módulos não usa a pasta: vale a da Biblioteca.
    private void EnableDestination()=>destination.IsEnabled=browse.IsEnabled=direct.IsEnabled=running==null&&listOnly.IsChecked!=true;
    private string SelectedBrowser=>CourseCapture.Browsers[Math.Max(0,browser.SelectedIndex)];

    private async Task PickFolder()
    {
        IStorageFolder? from=null;
        try{var current=ExistingVideos.NormalizeRoot(destination.Text??"");if(Directory.Exists(current))from=await StorageProvider.TryGetFolderFromPathAsync(current);}
        catch(Exception ex) when(ex is IOException or FormatException or ArgumentException or UnauthorizedAccessException){}
        var selected=await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions{Title="Escolher destino",AllowMultiple=false,SuggestedStartLocation=from});
        if(running==null&&selected.FirstOrDefault()?.TryGetLocalPath() is string path)destination.Text=path;
    }

    private void Append(string line)
    {
        log.Text=string.IsNullOrEmpty(log.Text)?line:log.Text+Environment.NewLine+line;
        log.CaretIndex=log.Text.Length;
    }

    private async Task Capture()
    {
        if(running!=null)return;
        if(!CourseCapture.IsValidUrl(url.Text,out _)){message.Text="Cole o endereço (https://...) do curso ou de um vídeo.";return;}
        try{ExistingVideos.NormalizeRoot(destination.Text??"");}
        catch(Exception ex) when(ex is FormatException or ArgumentException or IOException){message.Text=ex.Message;destination.Focus();return;}
        running=new CancellationTokenSource();
        EnableDestination();
        start.IsEnabled=false;url.IsEnabled=browser.IsEnabled=listOnly.IsEnabled=number.IsEnabled=openBrowser.IsEnabled=false;close.Content="Parar";
        ShowPartial(null);log.Text="";progress.IsIndeterminate=true;message.Text="Preparando a captura...";
        var options=new CaptureOptions(url.Text!.Trim(),SelectedBrowser,number.IsChecked==true,openBrowser.IsChecked==true,listOnly.IsChecked==true);
        CaptureResult? stopped=null;
        try
        {
            var result=await CourseCapture.RunAsync(options,version,removeDuplicates,new Progress<string>(Append),new Progress<CaptureEvent>(e=>{
                Append(e.Text);message.Text=e.Text;
                if(e.Kind=="aula"&&e.Total>0){progress.IsIndeterminate=false;progress.Maximum=e.Total;progress.Value=e.Current;}
            }),running.Token);
            if(!result.Stopped){Result=result;running=null;Close(true);return;}
            stopped=result;
        }
        catch(OperationCanceledException){message.Text="Captura cancelada. Nada foi importado.";}
        catch(NodeMissingException ex){message.Text=ex.Message;}
        catch(Exception ex) when(ex is IOException or FormatException or HttpRequestException or UnauthorizedAccessException or System.ComponentModel.Win32Exception or System.Text.Json.JsonException)
        {message.Text=ex.Message;}
        running=null;progress.IsIndeterminate=false;progress.Value=0;
        EnableDestination();listOnly.IsEnabled=hasLessons;
        start.IsEnabled=url.IsEnabled=browser.IsEnabled=number.IsEnabled=true;openBrowser.IsEnabled=CourseCapture.SupportsOpenBrowser(SelectedBrowser);start.Content="Tentar de novo";close.Content="Fechar";
        if(stopped!=null)ShowPartial(stopped);
        WindowFocus.BringToFront(this); // o navegador estava na frente: mostra o motivo
    }
}
