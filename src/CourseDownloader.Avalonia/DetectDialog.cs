using Avalonia.VisualTree;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Data;
using Avalonia.Layout;
using Avalonia.Media;
using CourseDownloader.Core;

namespace CourseDownloader.AvaloniaDesktop;

/// <summary>"Detectar vídeos de uma página": você reproduz no navegador e escolhe na lista o que vai para a tabela.</summary>
internal sealed class DetectDialog : Window
{
    private readonly Version version;
    private readonly DetectionList list=new();
    private readonly TextBox url=new(){Watermark=MediaDetection.UrlHint};
    private readonly Button start=Action(MediaDetection.OpenLabel,"blue",120);
    private readonly ComboBox mode=new(){ItemsSource=MediaDetection.ModeLabels,SelectedIndex=0,MinWidth=130};
    private readonly ComboBox browser=new(){ItemsSource=CourseCapture.BrowserLabels,SelectedIndex=0,MinWidth=160};
    private readonly ComboBox quality=new(){ItemsSource=MediaDetection.HeightLabels,SelectedIndex=0,MinWidth=150};
    private readonly TextBox module=new(){Watermark=MediaDetection.ModuleHint};
    private readonly Button apply=Action(MediaDetection.ApplyModuleLabel,"blue",0);
    private readonly CheckBox number=new(){Content=CourseCapture.NumberModulesLabel,IsChecked=true};
    private readonly TextBlock browserHint=new(){TextWrapping=TextWrapping.Wrap,FontSize=12};
    private readonly CheckBox openBrowser=new(){Content=CourseCapture.OpenBrowserLabel,IsChecked=true};
    private readonly TextBox setupUrl=new(){IsReadOnly=true};
    private readonly StackPanel setup;
    private readonly ProgressBar progress=new(){Minimum=0,Maximum=1,Height=6};
    private readonly TextBlock message=new(){TextWrapping=TextWrapping.Wrap,MinHeight=34};
    private readonly DataGrid grid=new(){AutoGenerateColumns=false,IsReadOnly=true,SelectionMode=DataGridSelectionMode.Single,CanUserSortColumns=false,CanUserReorderColumns=false,CanUserResizeColumns=true};
    private readonly Button close=Action("Fechar","red",120);
    private readonly Button add=Action(MediaDetection.AddLabel,"green",160);
    private readonly Button mark=Action(CourseTracks.MarkAllLabel,"blue",136);
    private readonly Button remove=Action(MediaDetection.RemoveLabel,"amber",136);
    private DetectionRun? running;
    private bool closing;
    internal bool IsRunning=>running!=null;
    internal DetectionList List=>list;
    internal bool CanAdd=>add.IsEnabled;
    internal Button Start=>start;
    internal Button StopOrClose=>close;
    internal string? Message=>message.Text;
    internal bool Searching=>progress.IsIndeterminate;
    internal DataGrid Grid=>grid;
    /// <summary>Controles de cada linha, que devem ficar alinhados (conferido em --verify-ui).</summary>
    internal Control[][] Lines=>[[url,start],[mode,browser,quality],[module,apply],[mark,remove,close,add]];
    private readonly TextBlock modules=new(){TextWrapping=TextWrapping.Wrap,TextTrimming=TextTrimming.CharacterEllipsis,MaxLines=3,FontSize=12,IsVisible=false};
    internal TextBlock Modules=>modules;
    private readonly TextBlock noticeText=new(){TextWrapping=TextWrapping.Wrap,Foreground=Brushes.White,VerticalAlignment=VerticalAlignment.Center};
    private readonly Button resume=Action(MediaDetection.ResumeLabel,"blue",0);
    private readonly Border notice=new(){Background=new SolidColorBrush(Color.Parse("#92400E")),CornerRadius=new CornerRadius(6),Padding=new Thickness(12,8),Margin=new Thickness(0,10,0,0),IsVisible=false};
    internal Border Notice=>notice;
    internal string? NoticeText=>noticeText.Text;
    internal Button Resume=>resume;
    internal Button Mark=>mark;
    internal TextBox Module=>module;
    internal Button ApplyModule=>apply;
    internal Button RemoveMarked=>remove;
    public CaptureResult? Result{get;private set;}

    private static Button Action(string text,string color,double width)
    {
        var b=new Button{Content=text,Height=40,MinHeight=0,MinWidth=width,Padding=new Thickness(16,8),FontWeight=FontWeight.SemiBold,Margin=new Thickness(0)};
        b.Classes.Add(color);return b;
    }
    private static DataGridTextColumn Text(string header,string property,double weight,double minimum)=>new(){Header=header,Binding=new Binding(property),IsReadOnly=true,Width=new DataGridLength(weight,DataGridLengthUnitType.Star),MinWidth=minimum};

    public DetectDialog(Version version)
    {
        this.version=version;
        Title=MediaDetection.ButtonLabel;Width=820;Height=770;MinWidth=760;MinHeight=670;WindowStartupLocation=WindowStartupLocation.CenterOwner;
        start.IsDefault=true;close.IsCancel=true;add.IsEnabled=false;
        url.MinHeight=0;url.Height=40;url.Margin=new Thickness(0,0,10,0);url.VerticalContentAlignment=VerticalAlignment.Center;
        ToolTip.SetTip(quality,MediaDetection.QualityTip);ToolTip.SetTip(mode,MediaDetection.ModeTip);
        foreach(var c in new Control[]{mode,browser,quality}){c.MinHeight=0;c.Height=38;c.Margin=new Thickness(0);}
        module.MinHeight=0;module.Height=apply.Height=38;module.VerticalContentAlignment=VerticalAlignment.Center;module.Margin=new Thickness(0,0,10,0);apply.Padding=new Thickness(12,0);apply.VerticalContentAlignment=VerticalAlignment.Center;
        number.VerticalAlignment=VerticalAlignment.Center;number.Margin=new Thickness(16,0,0,0);
        ToolTip.SetTip(module,MediaDetection.ApplyModuleTip);ToolTip.SetTip(apply,MediaDetection.ApplyModuleTip);ToolTip.SetTip(number,CourseCapture.NumberModulesTip);
        var copy=new Button{Content="Copiar endereço",Margin=new Thickness(8,0,0,0)};
        copy.Click+=async(_,_)=>{
            try{if(Clipboard is { } clipboard){await clipboard.SetTextAsync(setupUrl.Text);message.Text="Endereço copiado. Cole na barra do navegador.";return;}}
            catch(Exception){}
            setupUrl.Focus();setupUrl.SelectAll();message.Text="Não foi possível copiar. Use Ctrl+C no endereço selecionado.";
        };
        DockPanel.SetDock(copy,Dock.Right);DockPanel.SetDock(apply,Dock.Right);DockPanel.SetDock(number,Dock.Right);DockPanel.SetDock(start,Dock.Right);
        setup=new StackPanel{Spacing=4,Margin=new Thickness(28,0,0,0),Children={
            new TextBlock{Text=CourseCapture.OpenBrowserSetup,TextWrapping=TextWrapping.Wrap,FontSize=12},new DockPanel{Children={copy,setupUrl}}}};
        TextBlock Label(string text,double left=0)=>new(){Text=text,VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(left,0,8,0)};
        var header=new StackPanel{Spacing=8,Children={
            new TextBlock{Text=MediaDetection.Intro,TextWrapping=TextWrapping.Wrap},new TextBlock{Text=MediaDetection.Rights,TextWrapping=TextWrapping.Wrap,FontSize=12},
            new TextBlock{Text="Endereço da página",FontWeight=FontWeight.SemiBold},new DockPanel{Children={start,url}},
            new WrapPanel{Children={Label("Captura"),mode,Label("Navegador",16),browser,Label("Qualidade",16),quality}},new DockPanel{Children={Label("Módulo"),number,apply,module}},browserHint,openBrowser,setup,progress,message,modules}};
        grid.Columns.Add(new DataGridTemplateColumn{Header="Usar",Width=new DataGridLength(76),CellTemplate=new FuncDataTemplate<DetectedVideo>((_,_)=>
            new CheckBox{HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center,
                [!CheckBox.IsCheckedProperty]=new Binding(nameof(DetectedVideo.Marcado),BindingMode.TwoWay),[!IsEnabledProperty]=new Binding(nameof(DetectedVideo.Disponivel))})});
        grid.Columns.Add(Text("Vídeo",nameof(DetectedVideo.Titulo),1.5,230));grid.Columns.Add(Text("Detalhes",nameof(DetectedVideo.Detalhes),1,150));
        grid.Columns.Add(new DataGridTemplateColumn{Header="Módulo",Width=new DataGridLength(1,DataGridLengthUnitType.Star),MinWidth=150,CellTemplate=new FuncDataTemplate<DetectedVideo>((_,_)=>
            new TextBox{MinHeight=0,Height=30,Padding=new Thickness(6,0),Margin=new Thickness(4,2),VerticalAlignment=VerticalAlignment.Center,VerticalContentAlignment=VerticalAlignment.Center,
                [!TextBox.TextProperty]=new Binding(nameof(DetectedVideo.Modulo),BindingMode.TwoWay)})});
        grid.Columns.Add(new DataGridTemplateColumn{Width=new DataGridLength(52),CanUserResize=false,CellTemplate=new FuncDataTemplate<DetectedVideo>((_,_)=>{
            var one=new Button{Content="✕",Width=30,Height=28,MinWidth=0,MinHeight=0,Padding=new Thickness(0),Margin=new Thickness(0),HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center,
                HorizontalContentAlignment=HorizontalAlignment.Center,VerticalContentAlignment=VerticalAlignment.Center};
            ToolTip.SetTip(one,MediaDetection.RemoveOneTip);one.Click+=(s,_)=>{if((s as Control)?.DataContext is DetectedVideo video)Remove([video.Id]);};
            return one;})});
        grid.ItemsSource=rows;
        ToolTip.SetTip(remove,MediaDetection.RemoveTip);mark.Padding=remove.Padding=new Thickness(12,8);
        DockPanel LeftRight(Control left,Control right){DockPanel.SetDock(left,Dock.Left);right.HorizontalAlignment=HorizontalAlignment.Right;return new DockPanel{Children={left,right}};}
        var footer=LeftRight(new StackPanel{Orientation=Orientation.Horizontal,Spacing=10,Children={mark,remove}},new StackPanel{Orientation=Orientation.Horizontal,Spacing=10,Children={close,add}});
        resume.Margin=new Thickness(12,0,0,0);ToolTip.SetTip(resume,MediaDetection.ResumeTip);DockPanel.SetDock(resume,Dock.Right);
        notice.Child=new DockPanel{Children={resume,noticeText}};
        // Em tela baixa os campos rolam; o aviso, a lista e os botões continuam à vista.
        var scroll=new ScrollViewer{Content=header,HorizontalScrollBarVisibility=Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled};
        var layout=new Grid{Margin=new Thickness(20),RowDefinitions=new RowDefinitions("Auto,*,Auto"),RowSpacing=10,Children={new StackPanel{Children={scroll,notice}},grid,footer}};
        Avalonia.Controls.Grid.SetRow(grid,1);Avalonia.Controls.Grid.SetRow(footer,2);Content=layout;WindowResize.Enable(this,420);
        void Fit()=>scroll.MaxHeight=Math.Max(60,layout.Bounds.Height-MediaDetection.MinimumList-60-(notice.IsVisible?notice.Bounds.Height+10:0));
        layout.SizeChanged+=(_,_)=>Fit();notice.SizeChanged+=(_,_)=>Fit();notice.PropertyChanged+=(_,e)=>{if(e.Property==IsVisibleProperty)Fit();};
        resume.Click+=(_,_)=>{if(running?.Resume()!=true)return;message.Text=MediaDetection.Resuming;ShowState();};

        list.Changed+=()=>{ShowRows();EnableAdd();};EnableAdd();
        mark.Click+=(_,_)=>list.ToggleAll();remove.Click+=(_,_)=>Remove(list.Marked);
        apply.Click+=(_,_)=>{if(!Sent)message.Text=MediaDetection.ModuleApplied(module.Text,list.SetModule(module.Text));};
        browser.SelectionChanged+=(_,_)=>ShowSetup();openBrowser.IsCheckedChanged+=(_,_)=>ShowSetup();ShowSetup();
        mode.SelectionChanged+=(_,_)=>{if(running==null)message.Text=Automatic?MediaDetection.AutomaticHint:MediaDetection.ManualHint;};
        start.Click+=async(_,_)=>await Detect();
        add.Click+=(_,_)=>{
            if(list.Marked.Count==0||running?.Send(MediaDetection.Choice(list,quality.SelectedIndex))!=true)return;
            message.Text="Adicionando à tabela...";ShowNotice();EnableAdd();
        };
        close.Click+=(_,_)=>Close();
        Closing+=(_,e)=>{
            if(running is not {} run)return;
            e.Cancel=true;
            if(run.Waiting&&!run.Sent){if(run.CanDiscard(DateTime.UtcNow)){closing=true;run.Cancel();}} // a procura já acabou: fechar descarta a lista
            else{message.Text=run.RequestStop(list.Videos.Count,DateTime.UtcNow);ShowNotice();}
        };
        Opened+=(_,_)=>url.Focus();
    }
    /// <summary>Procurando vídeos; com a lista pronta, falta só a escolha e não há o que fazer em segundo plano.</summary>
    internal bool IsSearching=>running is {Waiting:false};
    /// <summary>O Studio está sendo encerrado: interrompe e fecha sem perguntar.</summary>
    internal void Abort(){if(running is not {} run)return;closing=true;run.Cancel();}

    private string SelectedBrowser=>CourseCapture.Browsers[Math.Max(0,browser.SelectedIndex)];
    private bool Automatic=>mode.SelectedIndex==1;
    private bool Sent=>running?.Sent==true;
    private void EnableAdd()
    {
        add.IsEnabled=running!=null&&!Sent&&list.Marked.Count>0;
        mark.IsEnabled=!Sent&&list.Videos.Any(v=>v.Disponivel);mark.Content=list.AllMarked?CourseTracks.UnmarkAllLabel:CourseTracks.MarkAllLabel;
        remove.IsEnabled=apply.IsEnabled=!Sent&&list.Marked.Count>0;
    }
    private void Remove(IReadOnlyCollection<int> ids){if(!Sent&&list.Remove(ids) is >0 and var count)message.Text=MediaDetection.Removed(count);}
    private void ShowSetup()
    {
        var supported=CourseCapture.SupportsOpenBrowser(SelectedBrowser);
        openBrowser.IsVisible=supported;
        // Com a página aberta, o espaço é da lista.
        setup.IsVisible=supported&&openBrowser.IsChecked==true&&running==null;
        setupUrl.Text=CourseCapture.OpenBrowserSetupUrl(SelectedBrowser);
        browserHint.Text=CourseCapture.BrowserHint(SelectedBrowser);browserHint.IsVisible=!supported&&running==null;
    }
    /// <summary>Linhas mostradas na tabela. Trocam todas de uma vez: inserir ou tirar linhas no meio faz o DataGrid do Avalonia deixar linhas antigas por cima das outras.</summary>
    private sealed class Rows:List<DetectedVideo>,System.Collections.Specialized.INotifyCollectionChanged
    {
        public event System.Collections.Specialized.NotifyCollectionChangedEventHandler? CollectionChanged;
        public void Show(IEnumerable<DetectedVideo> videos){Clear();AddRange(videos);CollectionChanged?.Invoke(this,new(System.Collections.Specialized.NotifyCollectionChangedAction.Reset));}
    }
    private readonly Rows rows=[];
    private void ShowRows()
    {
        if(rows.SequenceEqual(list.Videos))return;
        // Quem estava escrevendo um módulo continua no mesmo campo e na mesma posição; quem já rolou para longe dele não volta.
        var focused=FocusManager?.GetFocusedElement() as Control;
        var row=focused?.FindAncestorOfType<DataGridRow>();
        if(row==null||!grid.IsVisualAncestorOf(row)){rows.Show(list.Videos);return;}
        var video=row.Clip is {Bounds.Height:<=0}?null:focused!.DataContext as DetectedVideo;
        var (start,end)=focused is TextBox typing?(typing.SelectionStart,typing.SelectionEnd):(0,0);
        module.Focus(); // com o foco numa linha, o DataGrid a reaproveita na posição antiga
        rows.Show(list.Videos);
        Control? Again(){UpdateLayout();return grid.GetVisualDescendants().OfType<Control>().FirstOrDefault(c=>c.GetType()==focused!.GetType()&&c.Focusable&&c.IsEffectivelyVisible&&c.DataContext==video);}
        var again=video!=null&&rows.Contains(video)?Again():null;
        if(again==null&&video!=null&&rows.Contains(video)){grid.ScrollIntoView(video,null);again=Again();}
        (again??grid).Focus();
        if(again is TextBox box)(box.SelectionStart,box.SelectionEnd)=(start,end);
    }
    /// <summary>Módulos lidos do curso, ou o aviso de que a página não os informa.</summary>
    internal void ShowModules(){modules.Text=list.ModulesNote;modules.IsVisible=modules.Text.Length>0;ToolTip.SetTip(modules,list.ModulesTip);}
    private void ShowState()
    {
        var waiting=running?.Waiting==true;var searching=running!=null&&!waiting;
        start.IsEnabled=url.IsEnabled=mode.IsEnabled=browser.IsEnabled=openBrowser.IsEnabled=!searching&&!Sent;
        // Com vídeos na lista, um Enter por engano não pode recomeçar a leitura e apagá-los.
        start.Content=waiting?MediaDetection.AgainLabel:MediaDetection.OpenLabel;start.IsDefault=!waiting;ToolTip.SetTip(start,waiting?MediaDetection.AgainTip:null);
        close.Content=searching?"Parar":"Fechar";
        ShowNotice();ShowSetup();EnableAdd();
    }
    /// <summary>Aviso de que a detecção está em pausa, foi interrompida ou deixou vídeos para trás.</summary>
    private void ShowNotice()
    {
        progress.IsIndeterminate=running is {Waiting:false,Paused:false};
        noticeText.Text=Sent?"":running?.Notice??"";notice.IsVisible=noticeText.Text.Length>0;
        resume.Content=running?.ResumeLabel??MediaDetection.ResumeLabel;resume.IsVisible=running?.CanResume==true;
    }
    /// <summary>Um evento do capturador; "pronto" e "parado" encerram a procura e mantêm a lista.</summary>
    private void Follow(DetectionRun run,CaptureEvent e,bool automatic)
    {
        if(running!=run)return;
        var sent=run.Sent;
        run.Follow(e);list.Follow(e);
        if(e.Kind=="midias")list.Merge(e.Items,automatic);
        ShowModules();
        if(!sent)message.Text=MediaDetection.Text(e,automatic,list.Videos.Count);
        if(!run.Waiting){ShowNotice();return;}
        ShowState();
        if(e.Kind=="interrompido"||StudioTray.Current?.IsHidden(this)==true)WindowFocus.BringToFront(this); // a escolha é sua: sai do segundo plano
    }
    /// <summary>Detecção de mentira, sem navegador, para conferir a janela (--verify-ui).</summary>
    internal void Simulate(DetectionRun run,params CaptureEvent[] events)
    {
        running=run;ShowState();
        foreach(var e in events)Follow(run,e,true);
    }
    internal void EndSimulation(){running=null;ShowState();}

    private async Task Detect()
    {
        if(running is {Waiting:false}||Sent)return;
        if(MediaDetection.Problem(url.Text) is {} problem){message.Text=problem;url.Focus();return;}
        if(running is {} previous){start.IsEnabled=false;previous.Cancel();await previous.Ended;if(running!=null||closing)return;}
        var run=running=new DetectionRun();
        list.Clear();ShowModules();message.Text="Preparando o navegador...";ShowState();
        var options=new CaptureOptions(url.Text!.Trim(),SelectedBrowser,UseOpenBrowser:openBrowser.IsChecked==true,Detect:true,Automatic:Automatic);
        try
        {
            Result=(await CourseCapture.RunAsync(options,version,true,new Progress<string>(line=>{if(list.Videos.Count==0&&running!=null)message.Text=line;}),new Progress<CaptureEvent>(e=>Follow(run,e,options.Automatic)),run.Token,run.Commands)) with{NumberModules=number.IsChecked==true,CourseModules=list.CourseModules}; // vale o que estava marcado ao adicionar
            running=null;run.End();Close();return;
        }
        catch(OperationCanceledException){message.Text="Detecção encerrada. Nada foi adicionado.";}
        catch(Exception ex) when(ex is NodeMissingException or IOException or FormatException or HttpRequestException or UnauthorizedAccessException or System.ComponentModel.Win32Exception or System.Text.Json.JsonException)
        {message.Text=ex.Message;}
        var waited=run.Waiting&&run.Token.IsCancellationRequested; // você já estava no Studio: fechou ou mandou detectar de novo
        running=null;list.Clear();ShowModules();ShowState();run.End();
        if(closing){Close();return;}
        if(!waited)WindowFocus.BringToFront(this); // o navegador estava na frente: mostra o motivo
    }
}
