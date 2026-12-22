using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using CourseDownloader.Core;

namespace CourseDownloader.AvaloniaDesktop;

/// <summary>"Capturar curso pelo navegador": cola a URL de uma aula, o Studio usa o Chrome (ou Edge) e captura o curso.</summary>
internal sealed class CaptureDialog : Window
{
    private readonly TextBox url=new(){Watermark="https://... (endereço de uma aula do curso)"};
    private readonly ComboBox browser=new(){ItemsSource=new[]{"Google Chrome","Microsoft Edge"},SelectedIndex=0,MinWidth=180};
    private readonly CheckBox modules=new(){Content="Separar as aulas em subpastas por módulo"};
    private readonly CheckBox number=new(){Content="Numerar as subpastas na ordem do curso (01 - , 02 - ...)",IsChecked=true,IsEnabled=false};
    private readonly CheckBox openBrowser=new(){Content=CourseCapture.OpenBrowserLabel,IsChecked=true};
    private readonly TextBox setupUrl=new(){IsReadOnly=true};
    private readonly ProgressBar progress=new(){Minimum=0,Maximum=1,Height=8};
    private readonly TextBlock message=new(){TextWrapping=TextWrapping.Wrap};
    private readonly TextBox log=new(){IsReadOnly=true,AcceptsReturn=true,TextWrapping=TextWrapping.Wrap,FontFamily=new FontFamily("monospace"),FontSize=12};
    private readonly Button start=Action("Capturar","green");
    private readonly Button close=Action("Cancelar","red");
    private readonly Version version;
    private readonly bool removeDuplicates;
    private CancellationTokenSource? running;
    public CaptureResult? Result{get;private set;}

    private static Button Action(string text,string color)
    {
        var b=new Button{Content=text,MinHeight=40,MinWidth=120,Padding=new Thickness(16,8),Margin=new Thickness(10,0,0,0)};
        b.Classes.Add(color);return b;
    }

    public CaptureDialog(Version version,bool removeDuplicates)
    {
        this.version=version;this.removeDuplicates=removeDuplicates;
        Title="Capturar curso pelo navegador";Width=760;Height=720;MinWidth=600;MinHeight=660;WindowStartupLocation=WindowStartupLocation.CenterOwner;
        start.IsDefault=true;start.FontWeight=FontWeight.SemiBold;close.IsCancel=true;
        ToolTip.SetTip(number,"Ex.: \"01 - Fundamentos de Microsserviços\", \"02 - Comunicação entre microsserviços\". Assim as pastas ficam na ordem do curso.");
        modules.IsCheckedChanged+=(_,_)=>number.IsEnabled=modules.IsChecked==true&&running==null;
        ToolTip.SetTip(modules,"Desmarcado (padrão): todas as aulas ficam direto na pasta escolhida. Marcado: uma subpasta por módulo do curso.");
        ToolTip.SetTip(openBrowser,CourseCapture.OpenBrowserTip);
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
        openBrowser.IsCheckedChanged+=(_,_)=>setup.IsVisible=openBrowser.IsChecked==true;
        void ShowSetup()=>setupUrl.Text=CourseCapture.OpenBrowserSetupUrl(SelectedBrowser);
        browser.SelectionChanged+=(_,_)=>ShowSetup();ShowSetup();
        var header=new StackPanel{Spacing=8,Children={
            new TextBlock{Text="Cole o endereço de uma aula do curso. O Studio captura o link de vídeo de cada aula e coloca todas na tabela, prontas para baixar.",TextWrapping=TextWrapping.Wrap},
            new TextBlock{Text="Se o navegador pedir login, entre e deixe uma aula aberta com a lista de aulas visível: a captura começa sozinha. Use só em cursos que você tem direito de acessar.",TextWrapping=TextWrapping.Wrap,FontSize=12},
            new TextBlock{Text="Endereço da aula",FontWeight=FontWeight.SemiBold},url,
            new WrapPanel{Children={new TextBlock{Text="Navegador",VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(0,0,8,0)},browser,new Border{Width=20},modules}},number,openBrowser,setup,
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

    private string SelectedBrowser=>CourseCapture.Browsers[Math.Max(0,browser.SelectedIndex)];

    private void Append(string line)
    {
        log.Text=string.IsNullOrEmpty(log.Text)?line:log.Text+Environment.NewLine+line;
        log.CaretIndex=log.Text.Length;
    }

    private async Task Capture()
    {
        if(running!=null)return;
        if(!CourseCapture.IsValidUrl(url.Text,out _)){message.Text="Cole o endereço (https://...) de uma aula do curso.";return;}
        running=new CancellationTokenSource();
        start.IsEnabled=false;url.IsEnabled=browser.IsEnabled=modules.IsEnabled=number.IsEnabled=openBrowser.IsEnabled=false;close.Content="Parar";
        log.Text="";progress.IsIndeterminate=true;message.Text="Preparando a captura...";
        var options=new CaptureOptions(url.Text!.Trim(),SelectedBrowser,modules.IsChecked==true,number.IsChecked==true,openBrowser.IsChecked==true);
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
        start.IsEnabled=url.IsEnabled=browser.IsEnabled=modules.IsEnabled=openBrowser.IsEnabled=true;number.IsEnabled=modules.IsChecked==true;start.Content="Tentar de novo";close.Content="Fechar";
        WindowFocus.BringToFront(this); // o navegador estava na frente: mostra o motivo
    }
}
