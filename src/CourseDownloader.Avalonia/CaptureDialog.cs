using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using CourseDownloader.Core;

namespace CourseDownloader.AvaloniaDesktop;

/// <summary>"Capturar curso pelo navegador": cola a URL de uma aula, o Studio usa o Chrome (ou Edge) e captura o curso.</summary>
internal sealed class CaptureDialog : Window
{
    private readonly TextBox url=new(){Watermark="https://... (página do curso ou de uma aula)"};
    private readonly TextBox destination=new();
    private readonly Button browse=new(){Content="Procurar...",Margin=new Thickness(8,0,0,0)};
    private readonly CheckBox direct=new(){Content="Pasta escolhida já é a pasta do curso"};
    private readonly ComboBox browser=new(){ItemsSource=CourseCapture.BrowserLabels,SelectedIndex=0,MinWidth=180};
    private readonly CheckBox number=new(){Content=CourseCapture.NumberModulesLabel,IsChecked=true};
    private readonly CheckBox listOnly=new(){Content=CourseCapture.ListOnlyLabel};
    private readonly bool hasLessons;
    private readonly CheckBox openBrowser=new(){Content=CourseCapture.OpenBrowserLabel,IsChecked=true};
    private readonly Button currentFirefox=new(){Content="Abrir no Firefox atual (extensão)",HorizontalAlignment=HorizontalAlignment.Left};
    private readonly TextBox setupUrl=new(){IsReadOnly=true};
    private readonly ProgressBar progress=new(){Minimum=0,Maximum=1,Height=8};
    private readonly TextBlock message=new(){TextWrapping=TextWrapping.Wrap};
    private readonly TextBox log=new(){IsReadOnly=true,AcceptsReturn=true,TextWrapping=TextWrapping.Wrap,FontFamily=new FontFamily("monospace"),FontSize=12};
    private readonly Button start=Action("Capturar","green");
    private readonly Button close=Action("Cancelar","red");
    private readonly Version version;
    private readonly bool removeDuplicates;
    private CancellationTokenSource? running;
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
        Title="Capturar curso pelo navegador";Width=760;Height=780;MinWidth=600;MinHeight=720;WindowStartupLocation=WindowStartupLocation.CenterOwner;
        start.IsDefault=true;start.FontWeight=FontWeight.SemiBold;close.IsCancel=true;
        ToolTip.SetTip(number,CourseCapture.NumberModulesTip);
        ToolTip.SetTip(listOnly,CourseCapture.ListOnlyTip);ToolTip.SetShowOnDisabled(listOnly,true);
        ToolTip.SetTip(openBrowser,CourseCapture.OpenBrowserTip);
        ToolTip.SetTip(destination,"Onde ficam os vídeos e o JSON do curso. É a mesma Pasta de destino da Biblioteca: se você mudar aqui, muda lá quando as aulas entrarem na tabela.");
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
        currentFirefox.Click+=(_,_)=>{try{CourseCapture.OpenFirefoxCurrentProfile(url.Text??"");Close(false);}catch(Exception ex) when(ex is FormatException or IOException or System.ComponentModel.Win32Exception){message.Text=ex.Message;}};
        void ShowSetup(){
            bool supported=CourseCapture.SupportsOpenBrowser(SelectedBrowser);
            openBrowser.IsVisible=supported;openBrowser.IsEnabled=supported&&running==null;
            setup.IsVisible=supported&&openBrowser.IsChecked==true;
            setupUrl.Text=CourseCapture.OpenBrowserSetupUrl(SelectedBrowser);
            browserHint.Text=CourseCapture.BrowserHint(SelectedBrowser);browserHint.IsVisible=!supported;currentFirefox.IsVisible=SelectedBrowser=="firefox";
        }
        openBrowser.IsCheckedChanged+=(_,_)=>ShowSetup();
        browser.SelectionChanged+=(_,_)=>ShowSetup();ShowSetup();
        var header=new StackPanel{Spacing=8,Children={
            new TextBlock{Text="Cole o endereço da página do curso ou de uma aula. O Studio captura o link de vídeo e o módulo de cada aula e coloca todas na tabela, prontas para baixar. O JSON do curso fica salvo na pasta de destino.",TextWrapping=TextWrapping.Wrap},
            new TextBlock{Text="Se o navegador pedir login, entre: a captura volta para o curso e começa sozinha. Use só em cursos que você tem direito de acessar.",TextWrapping=TextWrapping.Wrap,FontSize=12},
            new TextBlock{Text="Endereço do curso ou da aula",FontWeight=FontWeight.SemiBold},url,
            new DockPanel{Children={folderLabel,browse,destination}},direct,
            new WrapPanel{Children={new TextBlock{Text="Navegador",VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(0,0,8,0)},browser,new Border{Width=20},number}},listOnly,browserHint,currentFirefox,openBrowser,setup,
            progress,message}};
        var footer=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right,Children={close,start}};
        var grid=new Grid{Margin=new Thickness(20),RowDefinitions=new RowDefinitions("Auto,*,Auto"),RowSpacing=10};
        var logView=new ScrollViewer{Content=log};
        Grid.SetRow(logView,1);Grid.SetRow(footer,2);grid.Children.Add(header);grid.Children.Add(logView);grid.Children.Add(footer);Content=grid;
        start.Click+=async(_,_)=>await Capture();
        close.Click+=(_,_)=>{if(running!=null)running.Cancel();else Close(false);};
        Closing+=(_,e)=>{if(running!=null){e.Cancel=true;running.Cancel();message.Text="Cancelando a captura...";}};
        Opened+=(_,_)=>url.Focus();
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
        if(!CourseCapture.IsValidUrl(url.Text,out _)){message.Text="Cole o endereço (https://...) do curso ou de uma aula.";return;}
        try{ExistingVideos.NormalizeRoot(destination.Text??"");}
        catch(Exception ex) when(ex is FormatException or ArgumentException or IOException){message.Text=ex.Message;destination.Focus();return;}
        running=new CancellationTokenSource();
        EnableDestination();
        currentFirefox.IsEnabled=false;start.IsEnabled=false;url.IsEnabled=browser.IsEnabled=listOnly.IsEnabled=number.IsEnabled=openBrowser.IsEnabled=false;close.Content="Parar";
        log.Text="";progress.IsIndeterminate=true;message.Text="Preparando a captura...";
        var options=new CaptureOptions(url.Text!.Trim(),SelectedBrowser,number.IsChecked==true,openBrowser.IsChecked==true,listOnly.IsChecked==true);
        try
        {
            var result=await CourseCapture.RunAsync(options,version,removeDuplicates,new Progress<string>(Append),new Progress<CaptureEvent>(e=>{
                Append(e.Text);message.Text=e.Text;
                if(e.Kind=="aula"&&e.Total>0){progress.IsIndeterminate=false;progress.Maximum=e.Total;progress.Value=e.Current;}
            }),running.Token);
            Result=result;running=null;Close(true);return;
        }
        catch(OperationCanceledException){message.Text="Captura cancelada. Nada foi importado.";}
        catch(NodeMissingException ex){message.Text=ex.Message;}
        catch(Exception ex) when(ex is IOException or FormatException or HttpRequestException or UnauthorizedAccessException or System.ComponentModel.Win32Exception or System.Text.Json.JsonException)
        {message.Text=ex.Message;}
        running=null;progress.IsIndeterminate=false;progress.Value=0;
        EnableDestination();listOnly.IsEnabled=hasLessons;
        currentFirefox.IsEnabled=true;start.IsEnabled=url.IsEnabled=browser.IsEnabled=number.IsEnabled=true;openBrowser.IsEnabled=CourseCapture.SupportsOpenBrowser(SelectedBrowser);start.Content="Tentar de novo";close.Content="Fechar";
        WindowFocus.BringToFront(this); // o navegador estava na frente: mostra o motivo
    }
}
