using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Data;
using Avalonia.Layout;
using Avalonia.Media;
using CourseDownloader.Core;

namespace CourseDownloader.AvaloniaDesktop;

/// <summary>"Montar JSON com vídeos baixados": lê os nomes das trilhas no site, casa com os MP4 da pasta e monta a lista.</summary>
internal sealed class TracksDialog : Window
{
    private readonly Version version;
    private readonly string folder;
    private readonly IReadOnlyList<LocalVideo> videos;
    private readonly string cache;
    private List<TrackFile> files=[];
    private CourseTracks? tracks;
    private CancellationTokenSource? running;
    private bool closing,ready;
    private string suggested="";
    private readonly TextBox url=new(){Watermark=CourseTracks.UrlHint};
    private readonly TextBox filter=new(){Watermark=CourseTracks.FilterHint};
    private readonly ComboBox browser=new(){ItemsSource=CourseCapture.BrowserLabels,SelectedIndex=0,MinWidth=150};
    private readonly Button read=Action("Ler nomes do site","blue");
    private readonly CheckBox openBrowser=new(){Content=CourseTracks.OpenBrowserLabel};
    private readonly ProgressBar progress=new(){Minimum=0,Maximum=1,Height=6};
    private readonly TextBlock readStatus=new(){TextWrapping=TextWrapping.Wrap};
    private readonly TextBox search=new(){Watermark=CourseTracks.SearchHint};
    private readonly CheckBox showAll=new(){Content="Mostrar sem vídeo",Margin=new Thickness(10,0,0,0)};
    private readonly DataGrid trackGrid=Grid();
    private readonly IReadOnlyList<TrackSituation> situations=TrackSituation.List();
    private readonly ComboBox situation=new(){HorizontalAlignment=HorizontalAlignment.Stretch,ItemTemplate=new FuncDataTemplate<TrackSituation>((_,_)=>new TextBlock{[!TextBlock.TextProperty]=new Binding(nameof(TrackSituation.Text))})};
    private readonly DataGrid lessonGrid=Grid();
    private readonly Button all=new(){Content=CourseTracks.MarkAllLabel};
    private readonly Button up=new(){Content="Subir"};
    private readonly Button down=new(){Content="Descer"};
    private readonly TextBox listName=new(){Watermark=CourseTracks.NameHint};
    private readonly TextBlock message=new(){TextWrapping=TextWrapping.Wrap};
    private readonly Button build=Action("Montar JSON","green");
    private readonly Button cancel=Action("Cancelar","red");
    public CourseManifest? Result{get;private set;}
    internal bool CanBuild=>build.IsEnabled;
    internal CourseTracks? Tracks=>tracks;
    internal DataGrid LessonGrid=>lessonGrid;
    internal ComboBox Situation=>situation;
    /// <summary>Controles de cada linha, que devem ficar alinhados (conferido em --verify-ui).</summary>
    internal Control[][] Lines=>[[url,filter,browser,read],[listName,cancel,build],[search,situation]];

    private static Button Action(string text,string color)
    {
        var b=new Button{Content=text,MinHeight=40,Padding=new Thickness(16,8),FontWeight=FontWeight.SemiBold,Margin=new Thickness(0)};
        b.Classes.Add(color);return b;
    }
    private static new DataGrid Grid()=>new(){AutoGenerateColumns=false,SelectionMode=DataGridSelectionMode.Single,CanUserSortColumns=false,CanUserReorderColumns=false,CanUserResizeColumns=true};
    private static Control Field(string label,Control input,int column)
    {
        var field=new StackPanel{Spacing=4,Children={new TextBlock{Text=label,FontWeight=FontWeight.SemiBold},input}};
        Avalonia.Controls.Grid.SetColumn(field,column);return field;
    }
    private static DataGridTextColumn Text(string header,string property,DataGridLength width,double minimum=0)=>new(){Header=header,Binding=new Binding(property),IsReadOnly=true,Width=width,MinWidth=minimum};
    private static DataGridLength Star(double weight)=>new(weight,DataGridLengthUnitType.Star);

    public TracksDialog(Version version,string folder,IReadOnlyList<LocalVideo> videos,string? cache=null)
    {
        this.version=version;this.folder=folder;this.videos=videos;this.cache=cache??TrackCatalog.DefaultPath;
        Title=CourseTracks.WindowTitle;Width=1280;Height=760;MinWidth=900;MinHeight=600;WindowStartupLocation=WindowStartupLocation.CenterOwner;
        ToolTip.SetTip(up,"Subir na sequência");ToolTip.SetTip(down,"Descer na sequência");ToolTip.SetTip(filter,CourseTracks.FilterTip);ToolTip.SetTip(search,CourseTracks.SearchTip);ToolTip.SetTip(situation,CourseTracks.SituationTip);ToolTip.SetTip(openBrowser,CourseTracks.OpenBrowserTip);ToolTip.SetTip(listName,CourseTracks.NameTip);
        message.Text=CourseTracks.FolderSummary(folder,videos.Count);
        read.IsEnabled=all.IsEnabled=up.IsEnabled=down.IsEnabled=build.IsEnabled=false;read.VerticalAlignment=VerticalAlignment.Bottom;
        // Controles de uma mesma linha com a mesma altura: assim os botões alinham com os campos.
        foreach(var c in new Control[]{url,filter,browser,read,search,situation}){c.MinHeight=0;c.Height=38;c.Margin=new Thickness(0);}
        foreach(var c in new TextBox[]{url,filter,listName,search})c.VerticalContentAlignment=VerticalAlignment.Center;
        Avalonia.Controls.Grid.SetColumn(read,3);
        var source=new Grid{ColumnDefinitions=new ColumnDefinitions("*,200,Auto,Auto"),ColumnSpacing=10,Children={
            Field("Endereço do curso ou do catálogo",url,0),Field(CourseTracks.FilterLabel,filter,1),Field("Navegador",browser,2),read}};
        var header=new StackPanel{Spacing=8,Children={new TextBlock{Text=CourseTracks.ReadIntro,TextWrapping=TextWrapping.Wrap},source,openBrowser,progress,readStatus}};

        trackGrid.Columns.Add(new DataGridTemplateColumn{Header="Usar",Width=new DataGridLength(76),CellTemplate=new FuncDataTemplate<TrackChoice>((_,_)=>
            new CheckBox{HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center,[!CheckBox.IsCheckedProperty]=new Binding(nameof(TrackChoice.Marcada),BindingMode.TwoWay)})});
        trackGrid.Columns.Add(Text("Ordem",nameof(TrackChoice.PosicaoTexto),new DataGridLength(82)));
        trackGrid.Columns.Add(Text("Módulo",nameof(TrackChoice.Nome),Star(1),110));
        trackGrid.Columns.Add(Text("Vídeos",nameof(TrackChoice.Resumo),new DataGridLength(140)));
        lessonGrid.Columns.Add(Text("Módulo",nameof(TrackLesson.Trilha),Star(1),80));
        lessonGrid.Columns.Add(Text("Vídeo no site",nameof(TrackLesson.Titulo),Star(1.4),120));
        lessonGrid.Columns.Add(Text("Duração",nameof(TrackLesson.Duracao),new DataGridLength(96)));
        lessonGrid.Columns.Add(new DataGridTemplateColumn{Header="Arquivo",Width=Star(1.6),MinWidth=110,CellTemplate=new FuncDataTemplate<TrackLesson>((_,_)=>
            new ComboBox{HorizontalAlignment=HorizontalAlignment.Stretch,MinHeight=28,Padding=new Thickness(8,3),PlaceholderText="Escolha o arquivo",
                ItemTemplate=new FuncDataTemplate<TrackOption>((option,_)=>new TextBlock{Text=option?.Text}),
                [!ItemsControl.ItemsSourceProperty]=new Binding(nameof(TrackLesson.Options)),
                [!Avalonia.Controls.Primitives.SelectingItemsControl.SelectedItemProperty]=new Binding(nameof(TrackLesson.Selected),BindingMode.TwoWay)})});
        lessonGrid.Columns.Add(Text("Situação",nameof(TrackLesson.Situacao),Star(1.6),80));

        var tools=new DockPanel{Margin=new Thickness(0,6),Children={showAll,search}};DockPanel.SetDock(showAll,Dock.Right);
        var moves=new WrapPanel{Children={all,up,down}};all.Margin=up.Margin=new Thickness(0,8,8,0);down.Margin=new Thickness(0,8,0,0);
        var leftTitle=new TextBlock{Text="1. Marque as trilhas ou os módulos na sequência desejada",FontWeight=FontWeight.SemiBold};
        var left=new DockPanel{Children={leftTitle,tools,moves,trackGrid}};
        DockPanel.SetDock(leftTitle,Dock.Top);DockPanel.SetDock(tools,Dock.Top);DockPanel.SetDock(moves,Dock.Bottom);
        var rightTitle=new TextBlock{Text="2. Confira o arquivo de cada vídeo",FontWeight=FontWeight.SemiBold,};
        var situationLabel=new TextBlock{Text=CourseTracks.SituationLabel,VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(0,0,10,0)};
        var view=new DockPanel{Margin=new Thickness(0,6),Children={situationLabel,situation}};DockPanel.SetDock(situationLabel,Dock.Left);
        var right=new DockPanel{Children={rightTitle,view,lessonGrid}};DockPanel.SetDock(rightTitle,Dock.Top);DockPanel.SetDock(view,Dock.Top);
        Avalonia.Controls.Grid.SetColumn(right,1);
        var body=new Grid{ColumnDefinitions=new ColumnDefinitions("7*,11*"),ColumnSpacing=12,Children={left,right}};

        cancel.IsCancel=true;cancel.Click+=(_,_)=>Close(false);
        var nameLabel=new TextBlock{Text="Nome da lista",FontWeight=FontWeight.SemiBold,VerticalAlignment=VerticalAlignment.Center};
        Control[] line=[nameLabel,listName,cancel,build];
        for(var n=0;n<line.Length;n++)Avalonia.Controls.Grid.SetColumn(line[n],n);
        foreach(var c in line.Skip(1)){c.MinHeight=0;c.Height=40;c.Margin=new Thickness(0);}
        Avalonia.Controls.Grid.SetRow(message,1);Avalonia.Controls.Grid.SetColumnSpan(message,line.Length);
        var footer=new Grid{ColumnDefinitions=new ColumnDefinitions("Auto,*,Auto,Auto"),RowDefinitions=new RowDefinitions("Auto,Auto"),ColumnSpacing=10,RowSpacing=8,Children={nameLabel,listName,cancel,build,message}};
        var layout=new Grid{Margin=new Thickness(20),RowDefinitions=new RowDefinitions("Auto,*,Auto"),RowSpacing=10,Children={header,body,footer}};
        Avalonia.Controls.Grid.SetRow(body,1);Avalonia.Controls.Grid.SetRow(footer,2);Content=layout;WindowResize.Enable(this);

        read.Click+=async(_,_)=>await ReadSite();
        situation.ItemsSource=situations;situation.SelectedIndex=0;
        situation.SelectionChanged+=(_,_)=>tracks?.Filter(situation.SelectedItem as TrackSituation);
        search.TextChanged+=(_,_)=>Filtered();showAll.IsCheckedChanged+=(_,_)=>Filtered();
        trackGrid.SelectionChanged+=(_,_)=>EnableMoves();
        all.Click+=(_,_)=>tracks?.ToggleAll(Shown);
        up.Click+=(_,_)=>{if(Current is {} track)tracks?.Move(track,-1);};
        down.Click+=(_,_)=>{if(Current is {} track)tracks?.Move(track,1);};
        build.Click+=(_,_)=>Build();
        Opened+=async(_,_)=>await Prepare();
        // Espera o navegador da leitura fechar; depois a janela fecha sozinha.
        Closing+=(_,e)=>{if(running!=null){e.Cancel=closing=true;running.Cancel();readStatus.Text="Parando a leitura...";}};
    }

    internal async Task Prepare()
    {
        if(ready)return;ready=true;
        readStatus.Text=$"Conferindo a duração de {videos.Count} vídeos...";progress.IsIndeterminate=true;
        files=await Task.Run(()=>TrackFile.Read(videos));
        progress.IsIndeterminate=false;read.IsEnabled=true;readStatus.Text="";
        if(await Task.Run(()=>TrackCatalog.Load(cache)) is {} last)
        {
            if(string.IsNullOrEmpty(url.Text))url.Text=last.Url;
            Show(last);
        }
        url.Focus();
    }

    internal void Show(TrackCatalog catalog)
    {
        tracks=new(catalog,files,folder);
        tracks.Changed+=Refresh;
        lessonGrid.ItemsSource=tracks.Shown;situation.SelectedIndex=0;
        readStatus.Text=tracks.Summary(catalog);
        listName.Text=suggested="";
        showAll.IsChecked=tracks.Tracks.All(t=>!t.HasFiles);
        Filtered();Refresh();
    }

    private List<TrackChoice> Shown=>tracks!.Visible(search.Text,showAll.IsChecked==true);
    private void Filtered(){if(tracks!=null){trackGrid.ItemsSource=Shown;EnableAll();}}
    private void EnableAll(){all.IsEnabled=Shown.Any(t=>t.HasFiles);all.Content=CourseTracks.AllMarked(Shown)?CourseTracks.UnmarkAllLabel:CourseTracks.MarkAllLabel;}

    private void Refresh()
    {
        if(tracks==null)return;
        // O nome acompanha as trilhas até o usuário escrever o dele.
        if((listName.Text??"")==suggested)listName.Text=suggested=tracks.SuggestedName;
        message.Text=tracks.Message;tracks.Count(situations);
        build.IsEnabled=running==null&&tracks.Blocker==null;
        EnableMoves();EnableAll();
    }

    private TrackChoice? Current=>trackGrid.SelectedItem as TrackChoice;
    private void EnableMoves()
    {
        up.IsEnabled=Current?.Posicao>1;
        down.IsEnabled=Current is {Posicao:>0} track&&tracks!.Tracks.Any(t=>t.Posicao>track.Posicao);
    }

    internal void Build()
    {
        try{Result=tracks!.Build(listName.Text);Close(true);}
        catch(FormatException ex){message.Text=ex.Message;}
    }

    private async Task ReadSite()
    {
        if(running!=null){running.Cancel();readStatus.Text="Parando a leitura...";return;}
        if(!CourseCapture.IsValidUrl(url.Text,out _)){readStatus.Text="Cole o endereço (https://...) do curso ou do catálogo.";return;}
        running=new CancellationTokenSource();
        url.IsEnabled=filter.IsEnabled=browser.IsEnabled=openBrowser.IsEnabled=build.IsEnabled=false;read.Content="Parar";progress.IsIndeterminate=true;
        TrackCatalog? catalog=null;string status;
        try
        {
            var options=new CaptureOptions(url.Text!.Trim(),CourseCapture.Browsers[Math.Max(0,browser.SelectedIndex)],false,openBrowser.IsChecked==true,Catalog:true,Filter:filter.Text??"");
            var result=await CourseCapture.RunAsync(options,version,false,new Progress<string>(line=>{if(running!=null)readStatus.Text=line;}),new Progress<CaptureEvent>(e=>{
                if(running==null)return;
                readStatus.Text=e.Text;
                if(e.Kind=="trilha"&&e.Total>0){progress.IsIndeterminate=false;progress.Maximum=e.Total;progress.Value=e.Current;}
            }),running.Token);
            catalog=TrackCatalog.From(options.Url,result.Manifest);status="";
        }
        catch(OperationCanceledException){status="Leitura cancelada.";}
        catch(Exception ex) when(ex is NodeMissingException or IOException or FormatException or HttpRequestException or UnauthorizedAccessException or System.ComponentModel.Win32Exception or System.Text.Json.JsonException)
        {status=ex.Message;}
        running=null;progress.IsIndeterminate=false;progress.Value=0;read.Content="Ler nomes do site";
        url.IsEnabled=filter.IsEnabled=browser.IsEnabled=openBrowser.IsEnabled=true;readStatus.Text=status;
        if(closing){Close(false);return;}
        if(catalog!=null){catalog.Save(cache);Show(catalog);}else Refresh();
        WindowFocus.BringToFront(this);
    }
}
