using Avalonia.VisualTree;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Platform.Storage;
using Avalonia.Styling;
using CourseDownloader.Core;

namespace CourseDownloader.AvaloniaDesktop;
internal sealed class LessonRow(Lesson lesson, string? path = null) : INotifyPropertyChanged
{
    public Lesson Lesson { get; private set; } = lesson;
    public string? LocalPath { get; set; } = path;
    public string State { get; private set; } = path == null ? "Aguardando" : "Local";
    /// <summary>Texto da coluna Situação: numa falha, só o motivo; o texto inteiro fica no aviso sob o cursor.</summary>
    public string ShortState => FailureReport.Short(State);
    public double Percent { get; private set; } = path == null ? 0 : 100;
    public int Order => Lesson.Ordem;
    public string Title => Lesson.Titulo;
    public string Module => Lesson.Modulo ?? "";
    public string Url => Lesson.Url;
    public string PercentText => $"{Percent:0}%";
    public string Speed { get; private set; } = "—";
    public string Remaining { get; private set; } = "—";
    public string Display => $"{Lesson.Ordem:D3}  ·  {Lesson.Titulo}" +
        (string.IsNullOrWhiteSpace(Lesson.Modulo) ? "" : $"  |  {Lesson.Modulo}") + $"  —  {State}";
    public void Edit(Lesson value) { Lesson = value; Notify(); }
    public void Update(string state, double? percent = null)
    {
        State = state; if (percent.HasValue) Percent = Math.Clamp(percent.Value, 0, 100);
        if(state!="Baixando"&&!LiveStreams.IsRecordingStatus(state)){Speed="—";Remaining="—";}Notify();
    }
    public void Telemetry(DownloadTelemetry p)
    {
        if(p.BytesPerSecond is double b)Speed=$"{b/1048576:0.00} MiB/s";
        if(p.Eta is TimeSpan t)Remaining=t.ToString(@"hh\:mm\:ss");
        if(p.Live){Update(LiveStreams.RecordingStatus(p));return;}
        Update(p.Pause??"Baixando",p.Percent);
    }
    public event PropertyChangedEventHandler? PropertyChanged;
    private void Notify() => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(null));
}

public sealed partial class StudioWindow : Window
{
    private readonly ObservableCollection<LessonRow> rows = [];
    private bool destinationReady,scanningDestination,localLibraryLoaded;
    private string? lastLocalFolder;
    // Pasta da última verificação: a da caixa de autorização e a das aulas da tabela (nula quando a lista acabou de chegar).
    private string? authorizedRoot,tableRoot;
    private readonly TextBox course = new() { Watermark = "Nome do curso" };
    private readonly TextBox module = new() { Watermark = "Módulo padrão (opcional)" };
    private readonly TextBox root = new() { Watermark = "Pasta de destino (absoluta)" };
    private readonly TextBox downloader = new() { Watermark = "Caminho absoluto de N_m3u8DL-RE (ou PATH)" };
    private readonly TextBox ffmpeg = new() { Watermark = "Caminho absoluto de ffmpeg (ou PATH)" };
    private readonly TextBlock motorStatus = new() { TextWrapping = Avalonia.Media.TextWrapping.Wrap };
    private readonly TextBox paste = new() { AcceptsReturn = true, MinHeight = 180, Height = 230, TextWrapping = Avalonia.Media.TextWrapping.Wrap, Watermark = "Título | URL, um vídeo por linha" };
    private readonly TextBox editTitle = new() { Watermark = "Novo título do vídeo selecionado" };
    private readonly TextBox editModule = new() { Watermark = "Módulo do vídeo selecionado" };
    private readonly CheckBox direct = new() { Content = "Pasta escolhida já é a pasta do curso" };
    private readonly CheckBox moduleFolders = new() { Content = LibraryPreferences.ModuleFoldersLabel };
    private readonly CheckBox keepLessons = new() { Content = UnitedDownloads.KeepLessonsLabel, IsEnabled = false, Margin = new Thickness(0,0,10,8), VerticalAlignment = VerticalAlignment.Center };
    private LibraryDestination? savedDestination;
    private readonly CheckBox authorized = new() { Content = "Tenho autorização para baixar este conteúdo, sem contornar proteção." };
    private readonly ComboBox concurrency = new() { ItemsSource = new[] { "1", "2", "3", "4", "6", "8", "16", "Ilimitado", "Personalizado" }, SelectedIndex = 1 };
    private readonly NumericUpDown customConcurrency=new(){Minimum=1,Maximum=int.MaxValue,Value=2,IsVisible=false};
    private readonly ComboBox compilation = new() { ItemsSource = new[] { "MP4 por vídeo (original)", "MP4 único por módulo", "MP4 único do curso" }, SelectedIndex = 0, MinWidth=220 };
    private readonly ComboBox compilationQuality = new(){ItemsSource=new[]{"1080p","720p"},SelectedIndex=0,MinWidth=100};
    private readonly ComboBox downloadFormat = new(){ItemsSource=OutputFormats.Labels,SelectedIndex=0,MinWidth=210};
    private readonly TextBox speedLimit=new(){Watermark="Vazio = sem limite"};
    private readonly ComboBox retries=new(){ItemsSource=new[]{"0","1","2","3"},SelectedIndex=1};
    private readonly TextBlock existingSummary=new(){TextWrapping=Avalonia.Media.TextWrapping.Wrap,FontSize=12};
    private bool suppressAutoDiscovery;
    private CompilationMode OutputMode=>(CompilationMode)compilation.SelectedIndex;
    private int CompilationHeight=>compilationQuality.SelectedIndex==1?720:1080;
    private OutputFormat DownloadFormat=>OutputFormats.All[Math.Max(0,downloadFormat.SelectedIndex)];
    private string DownloadExtension=>OutputFormats.Extension(DownloadFormat);
    private readonly TextBlock status = new() { Text = "Importe uma lista autorizada ou carregue seus MP4 locais.", TextWrapping = Avalonia.Media.TextWrapping.Wrap };
    private readonly WrapPanel counters = new();
    private readonly ProgressBar totalProgress = new() { Minimum = 0, Maximum = 100, Height = 20 };
    private readonly TextBlock totalProgressText = new() { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, FontSize = 12, FontWeight = Avalonia.Media.FontWeight.SemiBold };
    // Caixa atrás do texto, como no Windows: sobre a parte azul da barra, a letra sozinha fica difícil de ler.
    private readonly Border totalProgressBox = new() { CornerRadius = new CornerRadius(3), Padding = new Thickness(6,0), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
    private readonly DataGrid list = new()
    {
        AutoGenerateColumns=false,IsReadOnly=true,SelectionMode=DataGridSelectionMode.Extended,
        CanUserSortColumns=false,CanUserResizeColumns=true,CanUserReorderColumns=false,
        RowHeight=34,HeadersVisibility=DataGridHeadersVisibility.Column,
        GridLinesVisibility=DataGridGridLinesVisibility.Horizontal,
        VerticalScrollBarVisibility=Avalonia.Controls.Primitives.ScrollBarVisibility.Visible,HorizontalScrollBarVisibility=Avalonia.Controls.Primitives.ScrollBarVisibility.Auto,
        HorizontalAlignment=HorizontalAlignment.Stretch,VerticalAlignment=VerticalAlignment.Stretch
    };
    private readonly TextBlock emptyLibrary=new(){Text="Nenhum vídeo na biblioteca. Importe uma lista ou carregue vídeos da pasta.",TextWrapping=Avalonia.Media.TextWrapping.Wrap,HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(18),IsHitTestVisible=false};
    private Grid? libraryGrid;
    private Grid? libraryTableArea;
    private readonly Button focusLibrary=new(){Content="Expandir tabela",Margin=new Thickness(0,0,10,8)};
    private readonly Button hideLibrary=new(){Content="Ocultar tabela",Margin=new Thickness(0,0,10,8)};
    private ScrollViewer? settingsScroll;
    private Control? libraryTools,libraryFooter;
    private ScrollViewer? libraryUpper;
    // Minimum height kept for the lesson table (rows + header + margins) so small windows never hide it.
    internal const double MinimumTableHeight=150;
    private Expander? courseSettings, pasteSettings, editSettings, batchSettings;
    private DataGridColumn? urlColumn;
    private readonly CheckBox followDownload=new(){Content="Acompanhar vídeo ativo",IsChecked=true};
    private readonly CheckBox showUrl=new(){Content="Mostrar URL",IsChecked=false};
    private readonly CheckBox showTelemetry=new(){Content="Mostrar velocidade e restante",IsChecked=true};
    private DownloadHistory history=new();
    // Tabela guardada no perfil do usuário: volta ao reabrir, inclusive depois de atualizar. Só na janela principal.
    private SavedTableStore? tableStore;
    private bool tableUnreadable,tableLoading,closeWithoutTable;
    private readonly Avalonia.Threading.DispatcherTimer tableTimer=new(){Interval=TimeSpan.FromSeconds(1.5)};
    private static SavedTableStore OpenTableStore(string directory)=>new(Path.Combine(directory,SavedTableStore.FileName),
        plain=>{LinuxSecrets.PrivateDirectory(directory);return LinuxSecrets.Protect(plain);},LinuxSecrets.Unprotect);
    private void ScheduleTableSave(){if(tableStore!=null&&!tableUnreadable&&!tableLoading&&!tableTimer.IsEnabled)tableTimer.Start();}
    private bool SaveTable()
    {
        tableTimer.Stop();
        if(tableStore==null||tableUnreadable||tableLoading)return true;
        return tableStore.Save(new(course.Text??"",module.Text,OutputFormats.Id(DownloadFormat),localLibraryLoaded?lastLocalFolder:null,
            rows.Select(r=>new SavedRow(r.Lesson,r.LocalPath)).ToList()));
    }
    // Nome e módulo que chegaram com a tabela atual; iguais aos campos, não foram digitados para a próxima lista.
    private (string? Course,string? Module) tableNames;
    private string? importedPaste;
    private CourseManifest NewList(CourseManifest list)=>TableCleanup.NewList(list,course.Text,module.Text,tableNames,rows.Select(r=>r.Lesson));
    private void RestoreTable((TableLoad State,SavedTable? Table) loaded)
    {
        tableUnreadable=loaded.State==TableLoad.Unreadable;
        if(loaded.Table is not {} table)return;
        rows.Clear();
        course.Text=table.Curso;module.Text=table.Modulo;tableNames=(course.Text,module.Text);
        downloadFormat.SelectedIndex=Math.Max(0,Array.FindIndex(OutputFormats.All.ToArray(),f=>OutputFormats.Id(f)==table.Formato));
        foreach(var row in table.Rows)rows.Add(new(row.Lesson.WithModule(),row.LocalPath));
        moduleFolders.IsChecked=LibraryPreferences.UseModuleFolders(savedDestination,table);
        localLibraryLoaded=table.LocalFolder!=null;lastLocalFolder=table.LocalFolder;suppressAutoDiscovery=false;tableRoot=null;
    }
    // O cofre pode pedir desbloqueio; a leitura fica fora da thread da interface para a janela abrir na hora.
    private async Task RestoreTableOnOpen()
    {
        var store=tableStore!;
        var loaded=await Task.Run(store.Load);
        tableLoading=false;
        if(rows.Count==0)RestoreTable(loaded);
        ScanDestination();
        if(tableUnreadable)status.Text=SavedTableStore.UnreadableNotice;
    }
    private readonly Dictionary<LessonRow,DownloadJobGate> gates=new();
    private readonly Button pause=new(){Content="Pausar download",IsEnabled=false};
    private readonly Button resume=new(){Content="Retomar download",IsEnabled=false};
    private readonly Button stopLive=new(){Content="Parar e salvar",IsEnabled=false};
    private readonly List<Control> locked = [];
    private readonly Button cancel = new() { Content = "Cancelar operação", IsEnabled = false };
    private CancellationTokenSource? operation;
    private readonly YouTubePanel youtube = new();
    private TabControl? mainTabs;
    private StudioUpdate? availableUpdate;
    private StudioUpdate? downloadedUpdate;
    private string? downloadedUpdatePath;
    private PreparedUpdate? pendingInstall;
    private CancellationTokenSource? updateOperation;
    private readonly TextBlock updateStatus=new(){Text="Atualizações: consulta automática ao abrir.",TextWrapping=Avalonia.Media.TextWrapping.Wrap};
    private readonly ProgressBar updateProgress=new(){Minimum=0,Maximum=100,Height=8};
    private readonly Button checkUpdate=new(){Content="Verificar atualizações"};
    private readonly Button downloadUpdate=new(){Content="Baixar atualização verificada",IsEnabled=false};
    private readonly Button installUpdate=new(){Content="Instalar atualização",IsEnabled=false};
    private readonly Button cancelUpdate=new(){Content="Cancelar transferência",IsEnabled=false};
    private readonly Button updatesHeader=new(){Content="Atualizações"};
    private readonly Button copyUpdateCommand=new(){Content="Copiar comando de atualização"};
    // Janela extra: lista, pasta, downloads, captura e fila do YouTube próprios. Atualizações, dependências e preferências são do Studio inteiro e ficam na principal.
    private readonly StudioWindow? primary;
    private readonly int windowNumber=1;
    private readonly List<StudioWindow> extraWindows=[];
    private StudioWindow Main=>primary??this;
    private bool Working=>operation!=null||youtube.IsBusy||captureDialog?.IsRunning==true||detectDialog?.IsRunning==true||reading;
    // Segundo plano: o que continua quando a janela é fechada. Um ícone só para o Studio inteiro, cuidado pela principal.
    private BackgroundWork OwnWork=>(captureDialog?.IsRunning==true?BackgroundWork.Capture:0)|(detectDialog?.IsSearching==true?BackgroundWork.Detection:0)
        |(operation!=null?BackgroundWork.Download:0)|(youtube.IsUploading?BackgroundWork.Upload:0);
    private BackgroundWork StudioWork=>extraWindows.Aggregate(OwnWork,(all,w)=>all|w.OwnWork);
    private StudioTray? tray;
    private StudioTray Tray=>Main.tray??=new(()=>Main.StudioWork,()=>_=Main.Quit());
    private IEnumerable<Window> OwnWindows=>new Window?[]{detectDialog,captureDialog,this}.OfType<Window>();
    /// <summary>Fechar com trabalho em andamento manda para o segundo plano: a principal leva o Studio inteiro; a janela extra, só ela.</summary>
    private bool GoToBackground()
    {
        var windows=primary!=null?[this]:extraWindows.Append(this).ToList();
        if(pendingInstall!=null||windows.Any(w=>w.reading)||windows.All(w=>w.OwnWork==BackgroundWork.None))return false;
        _=Tray.Send(windows.SelectMany(w=>w.OwnWindows).ToList());return true;
    }
    /// <summary>"Encerrar o Studio" no ícone: com trabalho em andamento, pergunta, para tudo e só então fecha.</summary>
    private async Task Quit()
    {
        Tray.Reopen();WindowFocus.BringToFront(this);
        if(StudioWork is var running&&running!=BackgroundWork.None)
        {
            if(!await ConfirmAction(BackgroundMode.QuitTitle,BackgroundMode.QuitQuestion(running),BackgroundMode.QuitConfirm))return;
            status.Text=BackgroundMode.Quitting;
            foreach(var window in extraWindows.Append(this).ToList())
            {
                window.operation?.Cancel();window.captureDialog?.Abort();window.detectDialog?.Abort();window.youtube.CancelUpload();
            }
            for(var i=0;i<150&&StudioWork!=BackgroundWork.None;i++)await Task.Delay(200);
            if(StudioWork!=BackgroundWork.None){status.Text=BackgroundMode.QuitBlocked;return;}
        }
        Close();
    }
    /// <summary>O programa foi aberto de novo: mostra este.</summary>
    internal void ShowAgain(){tray?.Reopen();WindowFocus.BringToFront(this);}
    /// <summary>A captura não tem mais dona, então não fecha sozinha com a janela que a abriu.</summary>
    private void CloseSiteWindows(){captureDialog?.Close();detectDialog?.Close();}
    private void OnFirstOpened(Action action)
    {
        // Opened se repete quando a janela volta do segundo plano.
        void Once(object? sender,EventArgs e){Opened-=Once;action();}
        Opened+=Once;
    }
    internal void VerifyWhenOpened(Action verify)=>OnFirstOpened(()=>Avalonia.Threading.Dispatcher.UIThread.Post(verify,Avalonia.Threading.DispatcherPriority.Background));
    private StudioWindow? BusyExtraWindow=>extraWindows.FirstOrDefault(w=>w.Working);
    private StudioWindow OpenExtraWindow(StudioWindow source)
    {
        var window=new StudioWindow(this,ExtraWindows.NextNumber(extraWindows.Select(w=>w.windowNumber)),source);
        extraWindows.Add(window);
        window.Closed+=(_,_)=>extraWindows.Remove(window);
        return window;
    }
    private void UpdateWindowTitle(){if(primary!=null)Title=ExtraWindows.Title(windowNumber,root.Text);}
    private Version InstalledVersion=>Program.AppVersion;
    private Control UpdateSettings()
    {
        foreach(var b in new[]{checkUpdate,downloadUpdate,installUpdate,cancelUpdate})ToolTip.SetTip(b,StudioHelp.Describe((string)b.Content!));
        checkUpdate.Click+=async (_,_)=>await CheckUpdatesAsync();
        downloadUpdate.Click+=async (_,_)=>await DownloadUpdateAsync();
        installUpdate.Click+=async (_,_)=>await InstallUpdateAsync();
        cancelUpdate.Click+=(_,_)=>updateOperation?.Cancel();
        var releases=new Button{Content="Abrir GitHub Releases"};ToolTip.SetTip(releases,StudioHelp.Describe("Abrir GitHub Releases"));
        releases.Click+=(_,_)=>{try{System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(ReleaseUpdater.ReleasesPage){UseShellExecute=true});}catch{updateStatus.Text=ReleaseUpdater.ReleasesPage;}};
        var manager=ReleaseUpdater.InstalledPackageManager();
        copyUpdateCommand.IsVisible=manager!=null;ToolTip.SetTip(copyUpdateCommand,StudioHelp.Describe("Copiar comando de atualização"));
        copyUpdateCommand.Click+=async (_,_)=>{
            if(manager is not LinuxPackageManager m)return;
            var command=ReleaseUpdater.TerminalUpdateCommand(m);
            try{if(Clipboard is { } clipboard){await clipboard.SetTextAsync(command);updateStatus.Text="Comando copiado. Feche o Studio e cole no terminal: "+command;}else updateStatus.Text=command;}
            catch{updateStatus.Text=command;}
        };
        var notices=new Button{Content="Salvar avisos de licenças"};ToolTip.SetTip(notices,StudioHelp.Describe("Salvar avisos de licenças"));
        notices.Click+=async (_,_)=>{
            try
            {
                using var source=CourseDownloader.Desktop.LicenseNotices.Open();
                var file=await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions{Title="Salvar avisos de licenças",SuggestedFileName="THIRD-PARTY-NOTICES.zip",DefaultExtension="zip",FileTypeChoices=[new FilePickerFileType("ZIP"){Patterns=["*.zip"]}]});
                if(file==null)return;
                await using var stream=await file.OpenWriteAsync();stream.SetLength(0);await source.CopyToAsync(stream);
            }
            catch(Exception ex){updateStatus.Text=ex.Message;}
        };
        var dependencyStatus=new TextBlock{TextWrapping=Avalonia.Media.TextWrapping.Wrap};
        var dependencies=new Button{Content="Instalar dependências",FontWeight=Avalonia.Media.FontWeight.SemiBold};dependencies.Classes.Add("green");
        bool Available(string name)=>ToolPaths.TryResolve(name=="N_m3u8DL-RE"?downloader.Text:name=="ffmpeg"?ffmpeg.Text:null,name)!="";
        bool installing=false;
        bool RefreshDependencies()
        {
            var ready=DependencyInstaller.Missing(Available).Length==0;
            dependencies.Content=ready?"Baixar novamente":"Instalar dependências";
            ToolTip.SetTip(dependencies,ready?DependencyInstaller.ReinstallTooltip:DependencyInstaller.Tooltip);
            return ready;
        }
        RefreshDependencies();
        Activated+=(_,_)=>{if(!installing)RefreshDependencies();};
        dependencies.Click+=async (_,_)=>{
            if(BusyExtraWindow!=null){dependencyStatus.Text=ExtraWindows.CloseBlocked;return;}
            if(installing||operation!=null||updateOperation!=null)return;
            var reinstall=RefreshDependencies();
            if(!await ConfirmAction("Instalar dependências",(reinstall?DependencyInstaller.ReinstallTooltip:DependencyInstaller.Tooltip)+"\nContinuar com a instalação pelas fontes oficiais?", "Confirmar instalação"))return;
            installing=true;
            dependencies.IsEnabled=false;
            dependencies.Content="Instalando...";
            try{
                using var timeout=new CancellationTokenSource(TimeSpan.FromMinutes(30));
                await DependencyInstaller.InstallAsync(Available,new Progress<string>(s=>dependencyStatus.Text=s),timeout.Token,reinstall);
                CheckMotors();RefreshDependencies();
                var ok=new Button{Content="OK",MinHeight=40,MinWidth=112,IsDefault=true,HorizontalAlignment=HorizontalAlignment.Right};ok.Classes.Add("green");
                var notice=new Window{Title="Instalação concluída",Width=480,SizeToContent=SizeToContent.Height,WindowStartupLocation=WindowStartupLocation.CenterOwner,
                    Content=new StackPanel{Margin=new Thickness(20),Spacing=16,Children={Help("Todas as dependências necessárias foram encontradas. Você já pode iniciar downloads autorizados."),ok}}};
                ok.Click+=(_,_)=>notice.Close();StudioTray.EnsureVisible(this);WindowResize.EnableNotice(notice);await notice.ShowDialog(this);
            }catch(Exception ex){dependencyStatus.Text="Instalação não concluída: "+ex.Message;}
            finally{installing=false;dependencies.IsEnabled=true;RefreshDependencies();}
        };
        return new ScrollViewer{Content=new StackPanel{Margin=new Thickness(18),Spacing=12,Children={
            new TextBlock{Text="Atualizações e preferências",FontSize=22,FontWeight=Avalonia.Media.FontWeight.SemiBold},
            Help("Verifique, baixe e instale versões estáveis do GitHub. Passe o mouse nos controles para saber o que cada opção faz."),
            new TextBlock{Text="Versão instalada: "+InstalledVersion.ToString(3),FontWeight=Avalonia.Media.FontWeight.SemiBold},
            updateStatus,updateProgress,new WrapPanel{Children={checkUpdate,downloadUpdate,installUpdate,cancelUpdate,copyUpdateCommand,releases,notices,dependencies}},dependencyStatus,
            new TextBlock{Text="Somente versões estáveis oficiais. O pacote é baixado do GitHub e verificado automaticamente no cache local. Arquivos portáteis ZIP/TAR.GZ exigem um destino de instalação separado. Ao clicar em Instalar atualização, guarde alterações da biblioteca: nos formatos não portáteis, o aplicativo fechará e abrirá o instalador. Pacotes Arch/DEB substituem a versão instalada, removendo os arquivos obsoletos, e pedem confirmação e senha pelo gerenciador do sistema. Com o repositório assinado configurado, a instalação nativa também atualiza pelo terminal: sudo pacman -Syu (Arch/CachyOS), sudo apt update && sudo apt full-upgrade (Debian, Ubuntu, Kubuntu, Mint) ou sudo dnf upgrade --refresh video-downloader-studio (Fedora); feche o Studio antes. Executável único e AppImage mantêm backup. TAR.GZ instala em uma nova pasta ao lado do pacote baixado, preservando a edição atual.",TextWrapping=Avalonia.Media.TextWrapping.Wrap}
        }}};
    }
    private readonly UpdateWatch updateWatch=new();
    /// <summary>Repete a consulta com o Studio aberto; não mexe em transferência nem em pacote já baixado.</summary>
    private async Task WatchUpdatesAsync()
    {
        using var stop=new CancellationTokenSource();
        Closed+=(_,_)=>stop.Cancel();
        Activated+=(_,_)=>_=RecheckUpdatesAsync(true);
        await CheckUpdatesAsync();
        using var timer=new PeriodicTimer(UpdateWatch.Tick);
        try{while(await timer.WaitForNextTickAsync(stop.Token))await RecheckUpdatesAsync(false);}
        catch(OperationCanceledException){}
    }
    private Task RecheckUpdatesAsync(bool activated)=>
        updateOperation==null&&downloadedUpdate==null&&updateWatch.Due(DateTimeOffset.UtcNow,activated)?CheckUpdatesAsync(background:true):Task.CompletedTask;
    private readonly TextBlock updateNoticeText=new(){FontSize=15,FontWeight=Avalonia.Media.FontWeight.SemiBold,Foreground=Avalonia.Media.Brushes.White,TextWrapping=Avalonia.Media.TextWrapping.Wrap,VerticalAlignment=VerticalAlignment.Center};
    private readonly Border updateNotice=new(){IsVisible=false,Background=new Avalonia.Media.SolidColorBrush(Avalonia.Media.Color.Parse("#166534")),CornerRadius=new CornerRadius(10),Padding=new Thickness(12,6),Margin=new Thickness(14,0,14,8)};
    private Border BuildUpdateNotice(TabControl tabs)
    {
        var open=new Button{Content=UpdateWatch.ShowLabel,Margin=new Thickness(8,0,0,0)};open.Classes.Add("blue");ToolTip.SetTip(open,UpdateWatch.ShowTip);
        open.Click+=(_,_)=>tabs.SelectedIndex=2;
        var later=new Button{Content=UpdateWatch.LaterLabel,Margin=new Thickness(8,0,0,0)};ToolTip.SetTip(later,UpdateWatch.LaterTip);
        later.Click+=(_,_)=>{updateWatch.Dismiss();ShowUpdateNotice();};
        var row=new DockPanel{LastChildFill=true};
        foreach(var button in new[]{later,open}){DockPanel.SetDock(button,Dock.Right);row.Children.Add(button);}
        row.Children.Add(updateNoticeText);updateNotice.Child=row;return updateNotice;
    }
    private void ShowUpdateNotice()
    {
        var notice=updateWatch.Notice(InstalledVersion);
        updateNoticeText.Text=notice??"";updateNotice.IsVisible=notice!=null;
        foreach(var window in extraWindows.Prepend(this))window.updatesHeader.Content=updateWatch.HasUpdate?"Atualização disponível":"Atualizações";
    }
    private async Task CheckUpdatesAsync(bool background=false)
    {
        if(updateOperation!=null)return;
        ReleaseUpdater.PruneAutomaticCache(InstalledVersion);
        var asset=ReleaseUpdater.CurrentAsset();
        var manager=ReleaseUpdater.InstalledPackageManager();
        // RPM (Fedora) is updated only by DNF; the check still tells whether a newer stable version exists.
        var terminalOnly=asset==null&&manager is LinuxPackageManager.Dnf or LinuxPackageManager.Rpm;
        if(asset==null&&!terminalOnly){updateStatus.Text="Formato de instalação não reconhecido.";return;}
        asset??="video-downloader-studio-linux-x64.tar.gz";
        updateOperation=new CancellationTokenSource(TimeSpan.FromSeconds(25));
        checkUpdate.IsEnabled=downloadUpdate.IsEnabled=installUpdate.IsEnabled=false;
        downloadedUpdate=null;downloadedUpdatePath=null;
        try
        {
            var result=await ReleaseUpdater.CheckAsync(InstalledVersion,asset,updateOperation.Token);
            updateWatch.Record(result,DateTimeOffset.UtcNow);
            ShowUpdateNotice();
            // Uma falha passageira em segundo plano não esconde a versão já encontrada.
            if(UpdateWatch.Failed(result.State)&&background&&updateWatch.HasUpdate)return;
            if(!UpdateWatch.Failed(result.State))availableUpdate=terminalOnly?null:result.Update;
            updateStatus.Text=result.Message(InstalledVersion);
            if(manager is LinuxPackageManager m&&result.State is ReleaseCheckState.Available or ReleaseCheckState.NoCompatibleUpdate)
                updateStatus.Text+=terminalOnly
                    ?(result.State==ReleaseCheckState.Available?" Instalação RPM: feche o Studio e atualize pelo terminal: ":" Instalação RPM: as próximas versões chegam pelo terminal: ")+ReleaseUpdater.TerminalUpdateCommand(m)
                    :(result.State==ReleaseCheckState.Available?" Com o repositório assinado configurado, também dá para atualizar pelo terminal: "+ReleaseUpdater.TerminalUpdateCommand(m):"");
        }
        catch{updateWatch.Record(new(ReleaseCheckState.InvalidResponse),DateTimeOffset.UtcNow);updateStatus.Text="Não foi possível validar a consulta de atualizações. Nenhum pacote será baixado.";}
        finally{updateOperation.Dispose();updateOperation=null;checkUpdate.IsEnabled=true;downloadUpdate.IsEnabled=availableUpdate!=null;}
    }
    private async Task DownloadUpdateAsync()
    {
        if(updateOperation!=null||availableUpdate==null)return;
        updateOperation=new CancellationTokenSource(TimeSpan.FromMinutes(10));
        checkUpdate.IsEnabled=downloadUpdate.IsEnabled=installUpdate.IsEnabled=false;cancelUpdate.IsEnabled=true;updateProgress.Value=0;
        downloadedUpdate=null;downloadedUpdatePath=null;
        try
        {
            string folder;
            if(PortableUpdateInstaller.Supported(availableUpdate.AssetName))
            {
                var chosen=await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions{Title="Escolher destino da instalação portátil",AllowMultiple=false});
                if(chosen.FirstOrDefault()?.TryGetLocalPath() is not string selected)return;
                folder=selected;
            }
            else folder=ReleaseUpdater.AutomaticDownloadRoot();
            updateStatus.Text="Baixando atualização oficial do GitHub...";
            updateOperation.Token.ThrowIfCancellationRequested();
            var staged=await ReleaseUpdater.StageAsync(availableUpdate,folder,new Progress<double>(v=>updateProgress.Value=v),updateOperation.Token);
            var file=staged.Path;
            downloadedUpdate=availableUpdate;downloadedUpdatePath=file;
            updateStatus.Text=(staged.Reused?"Pacote existente revalidado: ":"Pacote validado por SHA-256: ")+file+((UpdateInstaller.Supported(availableUpdate.AssetName)||PortableUpdateInstaller.Supported(availableUpdate.AssetName))?" . Clique em Instalar atualização para aplicar.":" . Este formato exige instalação manual; feche o Studio antes de substituir a pasta portátil.");
        }
        catch(OperationCanceledException){updateStatus.Text="Transferência cancelada.";}
        catch{updateStatus.Text="Não foi possível salvar ou validar o pacote. Confira espaço, rede e se o arquivo já existe.";}
        finally{updateOperation.Dispose();updateOperation=null;checkUpdate.IsEnabled=true;downloadUpdate.IsEnabled=availableUpdate!=null;cancelUpdate.IsEnabled=false;installUpdate.IsEnabled=downloadedUpdate!=null&&(UpdateInstaller.Supported(downloadedUpdate.AssetName)||PortableUpdateInstaller.Supported(downloadedUpdate.AssetName));}
    }
    private async Task InstallUpdateAsync()
    {
        if(updateOperation!=null||downloadedUpdate==null||downloadedUpdatePath==null)return;
        if(BusyExtraWindow!=null){updateStatus.Text=ExtraWindows.CloseBlocked;return;}
        if(Working){updateStatus.Text="Finalize os downloads, as capturas e as operações do YouTube antes de atualizar.";return;}
        updateOperation=new CancellationTokenSource(TimeSpan.FromMinutes(5));
        checkUpdate.IsEnabled=downloadUpdate.IsEnabled=installUpdate.IsEnabled=false;cancelUpdate.IsEnabled=true;
        PreparedUpdate? prepared=null;
        try{updateStatus.Text="Preparando e verificando novamente o pacote...";if(PortableUpdateInstaller.Supported(downloadedUpdate.AssetName))
            {
                var executable=await PortableUpdateInstaller.InstallAsync(downloadedUpdate,downloadedUpdatePath,updateOperation.Token);
                updateStatus.Text="Nova versão instalada em "+executable+" . Feche o Studio e abra o novo executável. A edição anterior permanece intacta.";
                downloadedUpdate=null;downloadedUpdatePath=null;return;
            }
            prepared=await UpdateInstaller.PrepareAsync(downloadedUpdate,downloadedUpdatePath,updateOperation.Token);}
        catch(OperationCanceledException){updateStatus.Text="Preparação cancelada.";}
        catch(Exception ex){updateStatus.Text="Não foi possível preparar a instalação: "+ex.Message;}
        finally{updateOperation.Dispose();updateOperation=null;checkUpdate.IsEnabled=true;downloadUpdate.IsEnabled=availableUpdate!=null;installUpdate.IsEnabled=downloadedUpdate!=null&&(UpdateInstaller.Supported(downloadedUpdate.AssetName)||PortableUpdateInstaller.Supported(downloadedUpdate.AssetName));cancelUpdate.IsEnabled=false;}
        if(prepared==null)return;
        using(prepared){pendingInstall=prepared;try{Close();}finally{pendingInstall=null;}}
    }
    private readonly ComboBox inbox = new(){MinWidth=300};
    private readonly DataGrid inboxPreview=new(){AutoGenerateColumns=false,IsReadOnly=true,CanUserSortColumns=false,HeadersVisibility=DataGridHeadersVisibility.Column,RowHeight=32,VerticalScrollBarVisibility=Avalonia.Controls.Primitives.ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=Avalonia.Controls.Primitives.ScrollBarVisibility.Auto};
    private CourseManifest? inboxPending;
    private InboxItem? inboxMessage;
    private Button? inboxAccept,inboxRemove;
    private readonly TextBlock inboxStatus = new(){TextWrapping=Avalonia.Media.TextWrapping.Wrap};
    private readonly TextBox batchTitles = new(){AcceptsReturn=true,Height=104,Watermark=BatchEdit.TitlesExample};
    private readonly TextBlock batchCount=new(){TextWrapping=Avalonia.Media.TextWrapping.Wrap,FontWeight=Avalonia.Media.FontWeight.SemiBold};
    private Button? distributeModules,importBatchTitles;
    private YouTubeImportPanel? youtubeImportPanel;
    private readonly TextBox groupPrefix = new(){Text="Módulo"};
    private readonly NumericUpDown groupStart = new(){Minimum=1,Maximum=9999,Value=1};
    private readonly NumericUpDown groupSize = new(){Minimum=1,Maximum=9999,Value=7};
    private readonly CheckBox selectedOnly=new(){Content=BatchEdit.SelectedOnly};
    private readonly CheckBox renameLocal = new(){Content=BatchEdit.RenameFiles};
    private readonly CheckBox removeDuplicateUrls=new(){Content="Remover links repetidos ao importar",IsChecked=true,VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(8,0)};
    private bool RemoveDuplicates=>removeDuplicateUrls.IsChecked==true;

    public StudioWindow():this(null,1,null){}
    private StudioWindow(StudioWindow? primary,int number,StudioWindow? source)
    {
        this.primary=primary;windowNumber=number;
        Title = "Video Downloader Studio — Avalonia (prévia)";
        Width = 1280; Height = 850; MinWidth = 760; MinHeight = 560;
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var saved=Program.VerifyUi||primary!=null?null:LibraryPreferences.Load();
        var defaultVideos=Environment.GetFolderPath(Environment.SpecialFolder.MyVideos);
        root.Text=saved?.Path??(string.IsNullOrWhiteSpace(defaultVideos)?Path.Combine(home,"Videos"):defaultVideos);
        direct.IsChecked=saved?.Direct??false;
        savedDestination=saved;moduleFolders.IsChecked=saved?.ModuleFolders??false;
        course.Text=saved?.Course??"";
        removeDuplicateUrls.IsChecked=saved?.RemoveDuplicateUrls??true;
        keepLessons.IsChecked=saved?.KeepLessons??false;
        if(source!=null)
        {
            root.Text=ExtraWindows.InitialRoot(source.root.Text??"",source.direct.IsChecked==true);
            removeDuplicateUrls.IsChecked=source.removeDuplicateUrls.IsChecked;moduleFolders.IsChecked=source.moduleFolders.IsChecked;keepLessons.IsChecked=source.keepLessons.IsChecked;
            downloader.Text=source.downloader.Text;ffmpeg.Text=source.ffmpeg.Text;
            concurrency.SelectedIndex=source.concurrency.SelectedIndex;customConcurrency.Value=source.customConcurrency.Value;customConcurrency.IsVisible=source.customConcurrency.IsVisible;
            speedLimit.Text=source.speedLimit.Text;retries.SelectedIndex=source.retries.SelectedIndex;
            UpdateWindowTitle();
        }
        ToolTip.SetTip(removeDuplicateUrls,"Ao importar TXT, CSV, JSON ou colar links, mantém só o primeiro vídeo de cada URL repetida e renumera os demais, em vez de recusar a lista.");
        removeDuplicateUrls.IsCheckedChanged+=(_,_)=>SaveDestination();
        keepLessons.IsCheckedChanged+=(_,_)=>SaveDestination();
        compilation.SelectionChanged+=(_,_)=>keepLessons.IsEnabled=OutputMode!=CompilationMode.Separate&&operation==null;
        if(primary==null&&!Program.VerifyUi&&OperatingSystem.IsLinux())
        {
            tableStore=OpenTableStore(LinuxSecrets.StateDirectory);
            if(tableStore.Exists){tableLoading=true;OnFirstOpened(async()=>await RestoreTableOnOpen());}
        }
        // Depois de uma falha (cofre bloqueado) só tenta de novo ao fechar, para não travar a janela a cada edição.
        var saveFailed=false;
        tableTimer.Tick+=(_,_)=>{if(saveFailed){tableTimer.Stop();return;}if(!SaveTable()){saveFailed=true;status.Text=SavedTableStore.SaveFailed;}};
        rows.CollectionChanged+=(_,_)=>ScheduleTableSave();
        downloadFormat.SelectionChanged+=(_,_)=>ScheduleTableSave();
        list.ItemsSource = rows;
        BuildLibraryColumns();
        rows.CollectionChanged+=(_,_)=>emptyLibrary.IsVisible=rows.Count==0;
        list.SelectionChanged += (_, _) =>
        {
            if (list.SelectedItem is LessonRow row) { editTitle.Text = row.Lesson.Titulo; editModule.Text = row.Lesson.Modulo; }
            Refresh();
        };
        cancel.Click += (_, _) => operation?.Cancel();
        pause.Click+=(_,_)=>{if(list.SelectedItem is LessonRow row&&gates.TryGetValue(row,out var gate)&&!gate.Live.IsRecording){gate.Pause();row.Update("Pausado");Refresh();}};
        stopLive.Click+=(_,_)=>{
            if(list.SelectedItem is LessonRow row&&gates.TryGetValue(row,out var gate)&&gate.Live.IsRecording&&LiveStreams.IsRecordingStatus(row.State))
            {gate.Live.RequestStop();row.Update(LiveStreams.SavingStatus);Refresh();}
            else status.Text="Selecione um vídeo com estado \"Ao vivo\" para parar e salvar.";
        };
        resume.Click+=(_,_)=>{if(list.SelectedItem is LessonRow row&&gates.TryGetValue(row,out var gate)){gate.Resume();row.Update("Aguardando",0);Refresh();}};
        Closing += (_, e) => {
            // No fim da sessão do sistema não há segundo plano: valem os avisos de sempre.
            if(e.CloseReason==WindowCloseReason.WindowClosing&&GoToBackground()){e.Cancel=true;return;}
            if(updateOperation!=null){updateOperation.Cancel();e.Cancel=true;return;}
            if(operation!=null){e.Cancel=true;if(pendingInstall==null)operation.Cancel();status.Text="Finalize a operação antes de fechar.";return;}
            if(reading||captureDialog?.IsRunning==true||detectDialog?.IsRunning==true)
            {
                e.Cancel=true;status.Text=ExtraWindows.CaptureRunning;
                if(((Window?)captureDialog??detectDialog??OwnedWindows.FirstOrDefault(w=>w is TracksDialog)) is {} site)WindowFocus.BringToFront(site);
                return;
            }
            if(primary!=null)
            {
                if(youtube.IsBusy){e.Cancel=true;status.Text="Cancele ou aguarde a operação do YouTube antes de fechar.";return;}
                if(!Program.VerifyUi&&!youtube.SaveForClose())e.Cancel=true;else CloseSiteWindows();
                return;
            }
            if(BusyExtraWindow is {} busy)
            {
                e.Cancel=true;status.Text=updateStatus.Text=ExtraWindows.CloseBlocked;
                if(busy.WindowState==WindowState.Minimized)busy.WindowState=WindowState.Normal;
                busy.Activate();return;
            }
            if(!Program.VerifyUi&&!youtube.SaveForClose()){e.Cancel=true;return;}
            if(!closeWithoutTable&&!SaveTable())
            {
                closeWithoutTable=true;e.Cancel=true;
                status.Text=updateStatus.Text=SavedTableStore.SaveFailed+" Feche de novo para sair sem guardar.";return;
            }
            CloseSiteWindows();
            foreach(var window in extraWindows.ToArray())window.Close();
            if(!Program.VerifyUi)SaveDestination();
            if(pendingInstall!=null)
            {
                try{pendingInstall.Launch();}
                catch(Exception ex){e.Cancel=true;updateStatus.Text="Não foi possível iniciar o instalador: "+ex.Message;}
            }
        };
        youtube.Library=()=>rows.All(r=>!ExistingVideos.IsUsable(r.LocalPath??""))
            // Curso guardado só como MP4 unido: são eles que vão para o YouTube.
            ?rows.Count==0?[]:UnitedDownloads.FindAny(Snapshot(true),Root(),direct.IsChecked==true).Values.Distinct().Order(StringComparer.Ordinal).Select((p,i)=>new UploadRow(i+1,Path.GetFileNameWithoutExtension(p),"",p))
            :rows.Where(r=>r.LocalPath!=null&&ExistingVideos.IsUsable(r.LocalPath)&&!OutputFormats.IsAudioFile(r.LocalPath)&&LocalLibrary.IsInside(Root(),r.LocalPath)).Select(r=>new UploadRow(r.Lesson.Ordem,r.Lesson.Titulo,r.Lesson.Modulo??"",r.LocalPath!));
        youtube.LibraryPlace=()=>(rows.Count,root.Text?.Trim());
        youtube.Course=CourseName;youtube.Ffmpeg=()=>ffmpeg.Text;
        if(!Program.VerifyUi)OnFirstOpened(()=>{youtube.InitializePersistence(windowNumber);if(primary==null)_=WatchUpdatesAsync();});
        if(primary==null)Closed+=(_,_)=>tray?.Dispose();
        var folderRow=new Grid{ColumnDefinitions=new ColumnDefinitions("*,Auto")};
        folderRow.Children.Add(Labeled("Pasta de destino",root));
        var browse=ActionButton("Procurar...",PickFolder);browse.VerticalAlignment=VerticalAlignment.Bottom;browse.Margin=new Thickness(10,0,0,0);
        Grid.SetColumn(browse,1);folderRow.Children.Add(browse);
        var motorOptions=new StackPanel{Spacing=6,Children={
            Pair(Labeled("Motor N_m3u8DL-RE",downloader),Labeled("FFmpeg",ffmpeg)),
            Pair(Labeled("Limite por download (Mbps, HLS)",speedLimit),Labeled("Novas tentativas (0 a 3)",retries)),
            ActionButton("Verificar motores",()=>RunSync(CheckMotors)),motorStatus
        }};
        var config = new StackPanel { Spacing = 10, Children = {
            Pair(Labeled("Nome do curso",course),Labeled("Módulo padrão (opcional)",module)),
            folderRow,direct,moduleFolders,
            Pair(Labeled("Downloads simultâneos",concurrency),customConcurrency),existingSummary,
            Section("Motores e opções avançadas",motorOptions,false)
        }};
        concurrency.SelectionChanged+=(_,_)=>customConcurrency.IsVisible=concurrency.SelectedItem as string=="Personalizado";
        ToolTip.SetTip(customConcurrency,"Informe um número inteiro positivo de downloads simultâneos.");
        courseSettings=Section("Configurações do curso e download",config,true);
        ScrollViewer.SetVerticalScrollBarVisibility(paste,Avalonia.Controls.Primitives.ScrollBarVisibility.Auto);
        pasteSettings=Section("Colar links e títulos",new StackPanel{Spacing=8,Children={
            Help("Cole um vídeo por linha (Título | URL, URL | Título ou apenas URL). Abra um TXT para revisar seu conteúdo; depois clique em Adicionar à biblioteca. Para uma lista só de títulos, use Edição em lote."),
            new WrapPanel{Children={ActionButton("Importar TXT",ImportTextFile),ActionButton("Adicionar à biblioteca",()=>RunSync(ImportPaste))}},paste
        }},false);
        pasteSettings.PropertyChanged+=(_,e)=>{if(e.Property==Expander.IsExpandedProperty)ResizeLibrarySettings();};
        editSettings=Section("Editar vídeo selecionado",new StackPanel{Spacing=6,Children={Help("Selecione um vídeo na tabela para alterar seu título e módulo. Aplicar edição atualiza a lista sem renomear o MP4 local."),Pair(Labeled("Título",editTitle),Labeled("Módulo",editModule)),ActionButton("Aplicar edição",()=>RunSync(EditLesson))}},false);
        importBatchTitles=ActionButton("Importar TXT",ImportBatchTitles);
        ToolTip.SetTip(importBatchTitles,BatchEdit.ImportTip);
        distributeModules=ActionButton("Distribuir módulos",()=>BatchModules(automatic:true));
        distributeModules.VerticalAlignment=VerticalAlignment.Bottom;
        distributeModules.HorizontalAlignment=HorizontalAlignment.Left;
        distributeModules.Margin=new Thickness(0);
        groupSize.MinHeight=38;
        ScrollViewer.SetVerticalScrollBarVisibility(batchTitles,Avalonia.Controls.Primitives.ScrollBarVisibility.Auto);
        batchTitles.PropertyChanged+=(_,e)=>{if(e.Property==TextBox.TextProperty)ShowBatchCount();};selectedOnly.IsCheckedChanged+=(_,_)=>ShowBatchCount();
        rows.CollectionChanged+=(_,_)=>ShowBatchCount();ShowBatchCount();
        var moduleFields=new Grid{ColumnDefinitions=new ColumnDefinitions("2*,*,*,Auto"),ColumnSpacing=10,Children={Labeled("Nome do módulo",groupPrefix),Labeled("Começar no número",groupStart),Labeled("Vídeos por módulo",groupSize),distributeModules}};
        for(var i=0;i<moduleFields.Children.Count;i++)Grid.SetColumn(moduleFields.Children[i],i);
        batchSettings=Section(BatchEdit.SectionTitle,new StackPanel{Spacing=8,Children={
            Heading(BatchEdit.TitlesHeading),Help(BatchEdit.TitlesHelp),
            Pair(Labeled(BatchEdit.TitlesLabel,batchTitles),new StackPanel{Spacing=5,Children={batchCount,selectedOnly,renameLocal,new WrapPanel{Children={ActionButton("Aplicar títulos",()=>RunSync(BatchTitles)),importBatchTitles}},Help(BatchEdit.ImportHelp)}}),
            new Separator(),
            Heading(BatchEdit.ModulesHeading),Help(BatchEdit.ModulesHelp),moduleFields
        }},false);
        batchSettings.PropertyChanged+=(_,e)=>{if(e.Property==Expander.IsExpandedProperty)ResizeLibrarySettings();};
        settingsScroll=new ScrollViewer{MaxHeight=260,VerticalAlignment=VerticalAlignment.Top,HorizontalScrollBarVisibility=Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled,VerticalScrollBarVisibility=Avalonia.Controls.Primitives.ScrollBarVisibility.Auto,
            Content=new StackPanel{Spacing=8,Children={courseSettings,pasteSettings,editSettings,batchSettings}}};
        focusLibrary.Classes.Add("blue");hideLibrary.Classes.Add("purple");pause.Classes.Add("amber");stopLive.Classes.Add("red");resume.Classes.Add("green");cancel.Classes.Add("red");
        checkUpdate.Classes.Add("blue");downloadUpdate.Classes.Add("blue");installUpdate.Classes.Add("green");cancelUpdate.Classes.Add("red");
        focusLibrary.Click+=(_,_)=>SetLibraryView(settingsScroll.IsVisible?"expanded":"normal");
        hideLibrary.Click+=(_,_)=>SetLibraryView(libraryTableArea?.IsVisible==false?"normal":"hidden");
        receivedLists=ActionButton(ReceivedLists.WindowTitle,OpenReceivedLists);
        receivedLists.Classes.Remove("blue");receivedLists.Classes.Add("green");ToolTip.SetTip(receivedLists,ReceivedLists.Help);
        ShowReceivedLists(0);
        if(!Program.VerifyUi&&OperatingSystem.IsLinux())
        {
            inboxTimer.Tick+=(_,_)=>ShowReceivedLists(NativeInbox.Count());
            Opened+=(_,_)=>{ShowReceivedLists(NativeInbox.Count());inboxTimer.Start();};
            Closed+=(_,_)=>inboxTimer.Stop();
        }
        var detect=ActionButton(MediaDetection.ButtonLabel,DetectVideos);ToolTip.SetTip(detect,MediaDetection.ButtonTip);
        var actionRow = new WrapPanel { Children = {
            ActionButton("Capturar vídeos pelo navegador", CaptureCourse),
            detect,
            ActionButton(CourseTracks.ButtonLabel, BuildFromTracks),
            ActionButton("Importar TXT / CSV / JSON", ImportFile),
            receivedLists,
            ActionButton("Colar links e títulos",()=>RunSync(()=>OpenSection(pasteSettings))),
            ActionButton("Carregar MP4 da pasta", LoadLocalConfirmed),
            ActionButton("Verificar existentes",()=>RunSync(()=>ScanDestination())),
            ActionButton("Associar por ordem",AssociateExisting),
            ActionButton("Editar vídeo",()=>RunSync(()=>OpenSection(editSettings))),
            ActionButton("Edição em lote",()=>RunSync(()=>OpenSection(batchSettings))),
            ActionButton("Distribuir módulos",()=>BatchModules()),
            ActionButton("Exportar JSON", ExportFile),
            ActionButton("Remover selecionados",()=>RunSync(RemoveSelected)),
            ActionButton("Limpar tabela",ClearTableConfirmed),
            ActionButton("Selecionar todos",()=>RunSync(()=>{list.SelectedItems.Clear();foreach(var r in rows)list.SelectedItems.Add(r);Refresh();})),
            focusLibrary,hideLibrary,removeDuplicateUrls
        }};
        var tableOptions=new WrapPanel{Children={showUrl,showTelemetry,followDownload}};
        tableOptions.Children.AddRange(MoveControls());
        ToolTip.SetTip(showUrl,"Mostra o endereço de origem de cada vídeo.");
        ToolTip.SetTip(showTelemetry,"Exibe velocidade e tempo restante estimado.");
        ToolTip.SetTip(direct,"Marque se a pasta de destino já corresponde ao curso; evita criar outra pasta com o nome do curso.");
        ToolTip.SetTip(moduleFolders,LibraryPreferences.ModuleFoldersTip);
        ToolTip.SetTip(keepLessons,UnitedDownloads.KeepLessonsTip);
        ToolTip.SetTip(selectedOnly,BatchEdit.SelectedOnlyTip);
        ToolTip.SetTip(renameLocal,BatchEdit.RenameFilesTip);
        ToolTip.SetTip(authorized,"Confirme que você tem autorização antes de iniciar downloads.");
        ToolTip.SetTip(pause,StudioHelp.Describe("Pausar download"));ToolTip.SetTip(resume,StudioHelp.Describe("Retomar download"));ToolTip.SetTip(stopLive,StudioHelp.Describe("Parar e salvar"));
        ToolTip.SetTip(cancel,StudioHelp.Describe("Cancelar operação"));
        ToolTip.SetTip(focusLibrary,StudioHelp.Describe("Expandir tabela"));ToolTip.SetTip(hideLibrary,StudioHelp.Describe("Ocultar tabela"));
        ToolTip.SetTip(followDownload,"Rola até o próximo vídeo iniciado. Desmarque para navegar livremente pela tabela durante os downloads.");
        var compileRow=new WrapPanel{Children={new TextBlock{Text="Formato de saída",VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(0,0,10,8)},compilation,compilationQuality,ActionButton("Unir vídeos existentes",CompileLocal),keepLessons,
            new TextBlock{Text="Arquivo de cada vídeo",VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(6,0,10,8)},downloadFormat}};
        compilation.Margin=compilationQuality.Margin=downloadFormat.Margin=new Thickness(0,0,10,8);
        ToolTip.SetTip(downloadFormat,"Formato do arquivo baixado por vídeo. MP4 é o padrão da biblioteca; MKV e WebM mantêm vídeo; MP3, M4A e Opus salvam só o áudio.");
        var tools=new StackPanel{Spacing=4,Margin=new Thickness(0,12,0,8),Children={new StackPanel{Spacing=2,Children={compileRow,actionRow}},tableOptions}};
        totalProgressBox.Child=totalProgressText;totalProgressBox.Bind(Border.BackgroundProperty,new Avalonia.Markup.Xaml.MarkupExtensions.DynamicResourceExtension("StudioSurface"));
        var bottom = new StackPanel { Spacing = 8, Children = {
            authorized,new Grid{Children={totalProgress,totalProgressBox}},counters,status,
            new WrapPanel { Children = { ActionButton("Baixar / tentar novamente", StartDownloads), pause,resume,stopLive,cancel,ActionButton("Abrir pasta de destino",OpenDestination) } }
        }};
        locked.AddRange([course,module,root,downloader,ffmpeg,direct,moduleFolders,paste,editTitle,editModule,authorized,concurrency,customConcurrency,compilation,compilationQuality,downloadFormat,speedLimit,retries,batchTitles,groupPrefix,groupStart,groupSize,renameLocal,selectedOnly]);
        var library = new Grid { RowDefinitions = new RowDefinitions("Auto,Auto,*,Auto,0"), Margin = new Thickness(14) };
        libraryGrid=library;libraryTools=tools;libraryFooter=bottom;
        // Settings and toolbar share one vertical scroll region: in short windows it scrolls instead of pushing the table to zero height
        // or the fixed download actions below the window.
        libraryUpper=new ScrollViewer{AllowAutoHide=false,VerticalAlignment=VerticalAlignment.Top,HorizontalScrollBarVisibility=Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled,VerticalScrollBarVisibility=Avalonia.Controls.Primitives.ScrollBarVisibility.Auto,
            Content=new StackPanel{Children={settingsScroll,tools}}};
        library.Children.Add(libraryUpper);
        var tableArea=new Grid{Margin=new Thickness(0,6,0,6),MinHeight=MinimumTableHeight-12,Children={list,emptyLibrary,dropLine}};
        SetUpLessonOrder();
        libraryTableArea=tableArea;Grid.SetRow(tableArea,2);library.Children.Add(tableArea);
        Grid.SetRow(bottom,3);library.Children.Add(bottom);
        library.SizeChanged+=(_,_)=>ResizeLibrarySettings();
        tools.SizeChanged+=(_,_)=>ResizeLibrarySettings();
        bottom.SizeChanged+=(_,_)=>ResizeLibrarySettings();
        var youtubeImport=youtubeImportPanel=new YouTubeImportPanel(this,async manifest=>{
            if(operation!=null){status.Text="Finalize a operação atual antes de importar.";return false;}
            return ImportList(manifest,await AskListImport(manifest));
        },youtube.DownloadPlaylistCatalog,()=>youtube.DownloadCatalogChannel,youtube.InspectOwnedPlaylist);
        var tabs = new TabControl { Margin=new Thickness(14,0,14,0), ItemsSource = primary!=null ? new[] {
            new TabItem { Header = "Biblioteca e Downloads", Content = library },
            new TabItem { Header = "YouTube Studio", Content = youtube },
            new TabItem { Header = "YouTube e sites", Content = youtubeImport }
        } : new[] {
            new TabItem { Header = "Biblioteca e Downloads", Content = library },
            new TabItem { Header = "YouTube Studio", Content = youtube },
            new TabItem { Header = "Configurações", Content = UpdateSettings() },
            new TabItem { Header = "YouTube e sites", Content = youtubeImport }
        }};
        mainTabs=tabs;
        var tabHelp=new[]{"Importe listas, organize vídeos, acompanhe downloads e reúna vídeos locais.","Conecte sua conta e publique vídeos próprios ou licenciados, acompanhando a fila e playlists.","Verifique releases oficiais, instale atualizações e consulte preferências e licenças."};
        for(var i=0;i<(primary==null?tabHelp.Length:2);i++)if(tabs.ItemsSource is TabItem[] items)ToolTip.SetTip(items[i],tabHelp[i]);
        TabKeys.Enable(this,tabs);
        var header = new DockPanel { Margin = new Thickness(14,10), LastChildFill = true };
        var theme = new Button { Content = "Alternar tema" };ToolTip.SetTip(theme,StudioHelp.Describe("Alternar tema"));
        theme.Click += (_, _) => { if (Application.Current is { } app) {app.RequestedThemeVariant = app.RequestedThemeVariant == ThemeVariant.Dark ? ThemeVariant.Light : ThemeVariant.Dark; if(!Program.VerifyUi)SaveTheme(app.RequestedThemeVariant);} };
        DockPanel.SetDock(theme,Dock.Right); header.Children.Add(theme);
        var newWindow=new Button{Content=ExtraWindows.ButtonLabel};ToolTip.SetTip(newWindow,StudioHelp.Describe(ExtraWindows.ButtonLabel));
        newWindow.Click+=(_,_)=>Main.OpenExtraWindow(this).Show();
        DockPanel.SetDock(newWindow,Dock.Right);header.Children.Add(newWindow);
        // Só há uma instalação do Studio: atualizações e dependências abrem na janela principal, venha o clique de onde vier.
        if(primary!=null)updatesHeader.Content=primary.updatesHeader.Content;
        updatesHeader.Click+=(_,_)=>{Main.mainTabs!.SelectedIndex=2;if(primary!=null)WindowFocus.BringToFront(Main);};DockPanel.SetDock(updatesHeader,Dock.Right);header.Children.Add(updatesHeader);
        header.Children.Add(new StackPanel{Spacing=2,Children={new TextBlock { Text = "VIDEO DOWNLOADER STUDIO", FontSize = 19, FontWeight = Avalonia.Media.FontWeight.Bold },new TextBlock{Text=primary==null?"Versão "+InstalledVersion.ToString(3)+" • Linux • Prévia multiplataforma":ExtraWindows.Subtitle(number),FontSize=12}}});
        var layout = new DockPanel(); DockPanel.SetDock(header,Dock.Top); layout.Children.Add(header);
        if(primary==null){var notice=BuildUpdateNotice(tabs);DockPanel.SetDock(notice,Dock.Top);layout.Children.Add(notice);}
        layout.Children.Add(tabs);
        Content = layout; WindowResize.Enable(this); Refresh();
        destinationReady=true;
        root.LostFocus+=(_,_)=>ScanDestination();
        root.KeyDown+=(_,e)=>{if(e.Key==Avalonia.Input.Key.Enter){ScanDestination();e.Handled=true;_=OfferSubfolders();}};
        direct.IsCheckedChanged+=(_,_)=>ScanDestination(refreshLocal:true);
        moduleFolders.IsCheckedChanged+=(_,_)=>ScanDestination();
        course.LostFocus+=(_,_)=>ScanDestination();
        module.LostFocus+=(_,_)=>ScanDestination();
        if(saved!=null&&!tableLoading)ScanDestination();
        if(!Program.VerifyUi)CheckMotors();
        if(!Program.VerifyUi&&OperatingSystem.IsLinux())try{var f=Path.Combine(LinuxSecrets.StateDirectory,"theme.txt");if(File.Exists(f)&&Application.Current is { } app)app.RequestedThemeVariant=File.ReadAllText(f)=="light"?ThemeVariant.Light:ThemeVariant.Dark;}catch{}
    }
    private static Expander Section(string title,Control content,bool expanded)=>new()
    {
        Header=title,Content=content,IsExpanded=expanded,HorizontalAlignment=HorizontalAlignment.Stretch,HorizontalContentAlignment=HorizontalAlignment.Stretch,VerticalAlignment=VerticalAlignment.Top,VerticalContentAlignment=VerticalAlignment.Top
    };
    private void SetLibraryView(string mode)
    {
        if(settingsScroll==null||libraryTableArea==null)return;
        settingsScroll.IsVisible=mode!="expanded";
        libraryTableArea.IsVisible=mode!="hidden";
        if(libraryGrid!=null)
        {
            libraryGrid.RowDefinitions[0].Height=GridLength.Auto;
            libraryGrid.RowDefinitions[2].Height=mode=="hidden"?new GridLength(0):new GridLength(1,GridUnitType.Star);
            libraryGrid.RowDefinitions[4].Height=mode=="hidden"?new GridLength(1,GridUnitType.Star):new GridLength(0);
            ResizeLibrarySettings();
        }
        focusLibrary.Content=mode=="expanded"?"Restaurar configurações":"Expandir tabela";
        hideLibrary.Content=mode=="hidden"?"Mostrar tabela":"Ocultar tabela";
    }
    private void ResizeLibrarySettings()
    {
        if(settingsScroll==null||libraryGrid==null||libraryTools==null||libraryFooter==null||libraryTableArea==null)return;
        var height=libraryGrid.Bounds.Height;
        if(height<=0)return;
        var available=Math.Max(48,height-libraryTools.Bounds.Height-libraryTools.Margin.Top-libraryTools.Margin.Bottom-libraryFooter.Bounds.Height);
        var limit=!libraryTableArea.IsVisible?available:pasteSettings?.IsExpanded==true||batchSettings?.IsExpanded==true?Math.Min(Math.Clamp(height*0.55,160,420),Math.Max(76,available-MinimumTableHeight)):Math.Min(Math.Clamp(height*0.34,76,300),Math.Max(76,available-MinimumTableHeight));
        if(Math.Abs(settingsScroll.MaxHeight-limit)>0.5||double.IsPositiveInfinity(settingsScroll.MaxHeight))settingsScroll.MaxHeight=limit;
        if(libraryUpper!=null)
        {
            var upper=Math.Max(0,height-libraryFooter.Bounds.Height-(libraryTableArea.IsVisible?MinimumTableHeight:0));
            if(Math.Abs(libraryUpper.MaxHeight-upper)>0.5||double.IsPositiveInfinity(libraryUpper.MaxHeight))libraryUpper.MaxHeight=upper;
        }
    }
    // Tab content sizes of 1000x600 and 760x560 (minimum) windows: the table keeps its minimum height and the
    // fixed actions stay inside the tab instead of being clipped at the bottom of the window.
    internal static void VerifyCompactLayout(string name,Grid grid,Control table,Control footer,Action resize,double minimumTable)
    {
        foreach(var (width,height) in new[]{(972d,484d),(732d,444d)})
        {
            for(var pass=0;pass<4;pass++)
            {
                foreach(var control in grid.GetVisualDescendants().OfType<Layoutable>().Prepend(grid))control.InvalidateMeasure();
                grid.Measure(new Size(width,height));grid.Arrange(new Rect(0,0,width,height));resize();
            }
            var tableHeight=table.Bounds.Height+table.Margin.Top+table.Margin.Bottom;
            if(tableHeight<minimumTable-1||footer.Bounds.Bottom>grid.Bounds.Height+0.5)
                throw new InvalidOperationException($"{name} compact window regression at {width}x{height}: table {tableHeight:0.0}, actions end {footer.Bounds.Bottom:0.0} of {grid.Bounds.Height:0.0}.");
            Console.WriteLine($"PASS: {name} {width}x{height} DIP keeps table {tableHeight:0} DIP and fixed actions visible");
        }
        grid.InvalidateMeasure();
    }
    private void VerifyCompactSettings()
    {
        if(courseSettings==null||settingsScroll==null||libraryGrid==null)throw new InvalidOperationException("Missing course settings.");
        courseSettings.IsExpanded=true;UpdateLayout();
        var open=courseSettings.Bounds.Height;
        courseSettings.IsExpanded=false;UpdateLayout();
        var closed=courseSettings.Bounds.Height;
        if(closed>90||open-closed<20)throw new InvalidOperationException($"Course settings reserve unused height: {open:0.0} -> {closed:0.0}.");
        courseSettings.IsExpanded=true;UpdateLayout();
        if(courseSettings.Bounds.Height<=closed+20)throw new InvalidOperationException("Course settings did not reopen.");
        Console.WriteLine($"PASS: compact course settings {open:0.0} -> {closed:0.0} DIP");
    }
    private void OpenSection(Expander? section)
    {
        if(section==null||settingsScroll==null)return;
        if(!settingsScroll.IsVisible)SetLibraryView("normal");
        foreach(var item in new[]{courseSettings,pasteSettings,editSettings,batchSettings})
            if(item!=null)item.IsExpanded=item==section;
        section.BringIntoView();
    }
    private DataGridColumn? titleColumn,moduleColumn;
    private (double,double) columnWeights=(LibraryColumns.DefaultTitle,LibraryColumns.DefaultModule);
    /// <summary>Ajusta nome/módulo ao tamanho dos textos (só quando muda, para não desfazer o redimensionamento manual à toa).</summary>
    private void FitTextColumns()
    {
        if(titleColumn==null||moduleColumn==null)return;
        var weights=LibraryColumns.Weights(rows.Select(r=>r.Lesson));
        if(weights==columnWeights)return;
        columnWeights=weights;
        titleColumn.Width=new DataGridLength(weights.Title,DataGridLengthUnitType.Star);
        moduleColumn.Width=new DataGridLength(weights.Module,DataGridLengthUnitType.Star);
    }
    private DataGridColumn? statusColumn;
    private bool statusWide;
    /// <summary>Alarga a coluna Situação quando há falha, para o motivo caber. Só age quando isso muda, para não desfazer o ajuste manual.</summary>
    private void FitStatusColumn()
    {
        var wide=rows.Any(r=>FailureReport.IsFailure(r.State));
        if(statusColumn==null||wide==statusWide)return;
        statusWide=wide;
        if(!wide||statusColumn.ActualWidth<FailureReport.FailureColumnWidth)
            statusColumn.Width=new DataGridLength(wide?FailureReport.FailureColumnWidth:FailureReport.ColumnWidth);
    }
    private void BuildLibraryColumns()
    {
        DataGridTextColumn Text(string header,string property,double width,bool star=false)
        {
            var col=new DataGridTextColumn{Header=header,Binding=new Binding(property){Mode=BindingMode.OneWay},
                Width=new DataGridLength(width,star?DataGridLengthUnitType.Star:DataGridLengthUnitType.Pixel),
                MinWidth=star?130:width,IsReadOnly=true};
            list.Columns.Add(col);return col;
        }
        list.Columns.Add(MoveColumn());
        Text("Ordem",nameof(LessonRow.Order),84);
        titleColumn=Text("Nome do vídeo",nameof(LessonRow.Title),LibraryColumns.DefaultTitle,true);
        moduleColumn=Text("Módulo do vídeo",nameof(LessonRow.Module),LibraryColumns.DefaultModule,true);
        urlColumn=Text("URL",nameof(LessonRow.Url),2,true);urlColumn.IsVisible=false;
        statusColumn=new DataGridTemplateColumn{Header="Situação",Width=new DataGridLength(FailureReport.ColumnWidth),MinWidth=FailureReport.ColumnWidth,IsReadOnly=true,
            CellTemplate=new FuncDataTemplate<LessonRow>((_,_)=>{
                var label=new TextBlock{Margin=new Thickness(12,0),VerticalAlignment=VerticalAlignment.Center,TextTrimming=Avalonia.Media.TextTrimming.CharacterEllipsis};
                label.Bind(TextBlock.TextProperty,new Binding(nameof(LessonRow.ShortState)){Mode=BindingMode.OneWay});
                var tip=new TextBlock{TextWrapping=Avalonia.Media.TextWrapping.Wrap,MaxWidth=480};
                var cell=new Border{Background=Avalonia.Media.Brushes.Transparent,Child=label};
                // O aviso fica fora da tabela e não herda os dados da linha: lê os da célula.
                tip.Bind(TextBlock.TextProperty,new Binding("DataContext.State"){Source=cell,Mode=BindingMode.OneWay});
                ToolTip.SetTip(cell,tip);
                return cell;
            })};
        list.Columns.Add(statusColumn);
        list.Columns.Add(new DataGridTemplateColumn{Header="Progresso",Width=new DataGridLength(120),MinWidth=120,IsReadOnly=true,
            CellTemplate=new FuncDataTemplate<LessonRow>((_,_)=>{
                var bar=new ProgressBar{Minimum=0,Maximum=100,Height=16,VerticalAlignment=VerticalAlignment.Center};
                bar.Bind(ProgressBar.ValueProperty,new Binding(nameof(LessonRow.Percent)){Mode=BindingMode.OneWay});
                var label=new TextBlock{HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center};
                label.Bind(TextBlock.TextProperty,new Binding(nameof(LessonRow.PercentText)){Mode=BindingMode.OneWay});
                return new Grid{Margin=new Thickness(6,0),Children={bar,label}};
            })});
        var speed=Text("Velocidade",nameof(LessonRow.Speed),116);
        var eta=Text("Restante",nameof(LessonRow.Remaining),104);
        showUrl.IsCheckedChanged+=(_,_)=>urlColumn.IsVisible=showUrl.IsChecked==true;
        showTelemetry.IsCheckedChanged+=(_,_)=>speed.IsVisible=eta.IsVisible=showTelemetry.IsChecked==true;
    }
    private void CheckMotors()
    {
        string Describe(TextBox field,string name)
        {
            try{return name+": "+ToolPaths.Resolve(field.Text,name);}
            catch(IOException ex){return ex.Message;}
        }
        motorStatus.Text=Describe(downloader,"N_m3u8DL-RE")+"\n"+Describe(ffmpeg,"ffmpeg");
    }
    private void SaveTheme(ThemeVariant variant)
    {
        if(!OperatingSystem.IsLinux())return;
        try{LinuxSecrets.PrivateDirectory(LinuxSecrets.StateDirectory);File.WriteAllText(Path.Combine(LinuxSecrets.StateDirectory,"theme.txt"),variant==ThemeVariant.Light?"light":"dark");}catch{status.Text="Não foi possível salvar a preferência de tema." ;}
    }
    private static Grid Pair(Control a, Control b)
    {
        var g = new Grid { ColumnDefinitions = new ColumnDefinitions("*,*") };
        a.Margin = new Thickness(0,0,10,0); Grid.SetColumn(b,1); g.Children.Add(a); g.Children.Add(b); return g;
    }
    private static TextBlock Heading(string text)=>new(){Text=text,FontSize=15,FontWeight=Avalonia.Media.FontWeight.Bold,TextWrapping=Avalonia.Media.TextWrapping.Wrap};
    private static TextBlock Help(string text)=>new(){Text=text,TextWrapping=Avalonia.Media.TextWrapping.Wrap,FontSize=12};
    private static StackPanel Labeled(string label, Control c) { c.HorizontalAlignment=HorizontalAlignment.Stretch;ToolTip.SetTip(c,CourseDownloader.Core.StudioHelp.Describe(label));return new(){Spacing=5,Children={new TextBlock{Text=label,FontWeight=Avalonia.Media.FontWeight.SemiBold},c}}; }
    private Button ActionButton(string label, Func<Task> action)
    {
        var b = new Button { Content = label, Margin = new Thickness(0,0,10,8) };
        ToolTip.SetTip(b,CourseDownloader.Core.StudioHelp.Describe(label));
        b.Classes.Add(label.StartsWith("Baixar")?"green":label.StartsWith("Unir")?"purple":label.StartsWith("Limpar")?"red":"blue");
        b.Click += async (_, _) =>
        {
            if (operation != null) return;
            try { await action(); }
            catch (OperationCanceledException) { status.Text = "Operação cancelada."; }
            catch (Exception ex) { status.Text = "Não foi possível concluir: " + (ex is FormatException || ex is IOException && ex.Message.StartsWith("Motor não encontrado",StringComparison.Ordinal) ? ex.Message : "confira arquivos, caminhos e permissões."); }
        };
        locked.Add(b); return b;
    }
    private static Task RunSync(Action action) { action(); return Task.CompletedTask; }
    private void Refresh()
    {
        StudioCounters.Render(counters,$"Vídeos: {rows.Count} | Selecionados: {list.SelectedItems.Count} | Ativos: {rows.Count(r=>r.State=="Baixando"||LiveStreams.IsRecordingStatus(r.State))} | Concluídos/locais: {rows.Count(r => r.Percent == 100)} | Falhas: {rows.Count(r => FailureReport.IsFailure(r.State))} | Pausados: {rows.Count(r=>r.State=="Pausado")}",
            part=>part.StartsWith("Falhas")?FailureReport.Downloads(rows.Select(r=>(r.Order,r.Title,r.State))):null);
        ShowTotal(OverallProgress.Of(rows.Select(r=>(r.Percent,r.State))));
        FitTextColumns();FitStatusColumn();ShowBatchCount();
    }
    private void ShowBatchCount()
    {
        var selected=selectedOnly.IsChecked==true;
        batchCount.Text=BatchEdit.Count(selected?list.SelectedItems.Count:rows.Count,batchTitles.Text,selected);
    }
    private void ShowTotal(OverallProgress total){totalProgress.Value=total.Percent;totalProgressText.Text=total.Text;totalProgressBox.IsVisible=total.Text.Length>0;}
    private string Root() => ExistingVideos.NormalizeRoot(root.Text ?? "");
    private string CourseName() => string.IsNullOrWhiteSpace(course.Text) ? "Curso" : course.Text.Trim();
    private CourseManifest Snapshot(bool organize = false) => CourseManifest.Validate(new(CourseName(),module.Text,rows.Select(r=>r.Lesson).ToList()){Formato=OutputFormats.Id(DownloadFormat),SemSubpastas=moduleFolders.IsChecked!=true},organizeOnly:organize);
    private void SetManifest(CourseManifest manifest)
    {
        localLibraryLoaded=false;lastLocalFolder=null;suppressAutoDiscovery=false;tableRoot=null;tableUnreadable=false;
        course.Text=manifest.Curso;module.Text=manifest.Modulo;tableNames=(course.Text,module.Text);rows.Clear();
        if(manifest.Formato!=null)downloadFormat.SelectedIndex=OutputFormats.All.ToList().IndexOf(OutputFormats.Parse(manifest.Formato));
        if(manifest.PastaLocal is {} local)
        {
            // Vídeos já baixados: a pasta deles é a do curso.
            scanningDestination=true;
            try{root.Text=local;direct.IsChecked=true;}finally{scanningDestination=false;}
        }
        foreach(var lesson in manifest.Aulas)rows.Add(new(lesson,lesson.ArquivoLocal));
        Refresh();status.Text=$"{rows.Count} vídeos importados{CourseManifestText.DuplicatesRemoved(manifest)}.";if(!Program.VerifyUi)ScanDestination();
    }
    private async Task PickFolder()
    {
        IStorageFolder? start=null;
        try{var current=Root();if(Directory.Exists(current))start=await StorageProvider.TryGetFolderFromPathAsync(current);}catch(Exception ex) when(ex is IOException or FormatException or ArgumentException or UnauthorizedAccessException){}
        var selected=await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title="Escolher destino", AllowMultiple=false,SuggestedStartLocation=start });
        if(selected.FirstOrDefault()?.TryGetLocalPath() is string path){root.Text=path;ScanDestination(refreshLocal:true);await OfferSubfolders();}
    }
    /// <summary>Pasta raiz de um curso dividido em subpastas: pergunta antes de carregar tudo. Não mexe em aulas que ainda vão ser baixadas.</summary>
    private async Task OfferSubfolders()
    {
        if(operation!=null||rows.Any(r=>r.LocalPath==null))return;
        try{if(LocalLibrary.SubfolderPrompt(Root(),course.Text,direct.IsChecked==true) is {} prompt&&await ConfirmAction(LocalLibrary.SubfolderTitle,prompt,"Carregar tudo"))ScanDestination(force:true);}
        catch(Exception ex) when(ex is IOException or FormatException or UnauthorizedAccessException or ArgumentException or NotSupportedException){status.Text="Não foi possível verificar a pasta: "+ex.Message;}
    }
    private async Task ImportFile()
    {
        var selected=await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions {
            Title="Importar lista de vídeos", AllowMultiple=false,
            FileTypeFilter=[new FilePickerFileType("Listas"){Patterns=["*.txt","*.csv","*.json"]}]
        });
        if(selected.FirstOrDefault()?.TryGetLocalPath() is string path)
            SetManifest(ReadList(path));
    }
    private CourseManifest ReadList(string path)=>NewList(CourseManifest.Import(path,removeDuplicateUrls:RemoveDuplicates));
    // Uma captura por janela do Studio; janelas diferentes capturam ao mesmo tempo.
    private CaptureDialog? captureDialog;
    private bool reading;
    private Task CaptureCourse()=>CaptureCourse(false);
    private async Task CaptureCourse(bool listOnly)
    {
        if(ShowOpenCapture())return;
        // Janela não modal: o Studio continua livre (mover, redimensionar, olhar a tabela) enquanto o navegador captura.
        var dialog=captureDialog=new CaptureDialog(InstalledVersion,RemoveDuplicates,root.Text??"",direct.IsChecked==true,rows.Count>0,listOnly);
        var closed=new TaskCompletionSource();
        dialog.Closed+=(_,_)=>closed.TrySetResult();
        WindowFocus.Track(this);WindowFocus.Track(dialog);WindowFocus.FitToScreen(dialog,this);
        WindowFocus.ShowBeside(dialog,this);
        try{await closed.Task;}finally{captureDialog=null;StudioTray.Forget(dialog);}
        WindowFocus.BringToFront(this); // com ou sem aulas capturadas: volta para o Studio, não para o navegador nem para a área de trabalho
        if(dialog.Result is not {} result)return;
        if(operation!=null){status.Text="Captura descartada: há uma operação em andamento. Capture de novo quando ela terminar.";return;}
        if(result.ListOnly)
        {
            var (filled,matched)=CourseManifest.FillModules(rows.Select(r=>r.Lesson).ToList(),result.Manifest.Aulas);
            if(matched>0){SetModules(filled);ScanDestination();}
            status.Text=result.ModulesSummary(filled,matched)+(matched>0?CourseJson.UpdateAndDescribe(CourseName(),filled,Root,direct.IsChecked==true):"");
            return;
        }
        // Parada no meio, a captura pode completar a lista que já está na tabela em vez de trocá-la.
        var choice=result.Stopped?await AskListImport(result.Manifest):ListImportChoice.Replace;
        if(choice==ListImportChoice.Add){ImportList(result.Manifest,choice,result.Expires);return;}
        if(choice==ListImportChoice.Cancel||!result.Stopped&&rows.Count>0&&!await ConfirmAction("Importar captura",$"Substituir a lista atual por {result.Manifest.Aulas.Count} vídeos de {result.Manifest.Curso}? Nenhum vídeo será excluído.","Substituir"))
        {status.Text="Captura descartada; a lista atual foi mantida.";return;}
        if(dialog.NewDestination is {} destination)
        {
            // Lista local antiga não pode ser relida da pasta nova: as aulas capturadas entram logo abaixo.
            scanningDestination=true;
            try{root.Text=destination.Folder;direct.IsChecked=destination.Direct;}finally{scanningDestination=false;}
        }
        SetManifest(result.Manifest);
        status.Text=result.Summary+CourseJson.SaveAndDescribe(()=>Snapshot(),Root,direct.IsChecked==true,result.Stopped);
    }
    /// <summary>Já há uma captura ou uma detecção nesta janela: traz para a frente em vez de abrir outra.</summary>
    private bool ShowOpenCapture()
    {
        if(((Window?)captureDialog??detectDialog) is not {} open)return false;
        WindowFocus.BringToFront(open);return true;
    }
    private DetectDialog? detectDialog;
    private async Task DetectVideos()
    {
        if(ShowOpenCapture())return;
        var dialog=detectDialog=new DetectDialog(InstalledVersion);
        WindowFocus.FitToScreen(dialog,this);
        var closed=new TaskCompletionSource();
        dialog.Closed+=(_,_)=>closed.TrySetResult();
        WindowFocus.Track(this);WindowFocus.Track(dialog);
        WindowFocus.ShowBeside(dialog,this);
        try{await closed.Task;}finally{detectDialog=null;StudioTray.Forget(dialog);}
        WindowFocus.BringToFront(this);
        if(dialog.Result is {} result)AddDetected(result);
    }
    /// <summary>Os vídeos entram no fim da tabela; o que já estava nela continua.</summary>
    private void AddDetected(CaptureResult result)
    {
        if(operation!=null){status.Text="Vídeos descartados: há uma operação em andamento. Detecte de novo quando ela terminar.";return;}
        var found=result.Manifest.Aulas;
        var lessons=MediaDetection.NewLessons(rows.Select(r=>r.Lesson).ToList(),found,result.NumberModules,result.CourseModules);
        if(rows.Count==0)SetManifest(NewList(result.Manifest with{Aulas=lessons}));
        else AppendLessons(lessons);
        status.Text=MediaDetection.Summary(lessons.Count,found.Count-lessons.Count,result.Expires,result.BestOnly);
    }
    /// <summary>Entram no fim da tabela; o que já estava nela continua.</summary>
    private void AppendLessons(List<Lesson> lessons)
    {
        if(lessons.Count==0)return;
        localLibraryLoaded=false; // a tabela agora tem o que baixar: trocar de pasta não pode esvaziá-la
        foreach(var lesson in lessons)rows.Add(new(lesson,lesson.ArquivoLocal));
        Refresh();if(!Program.VerifyUi)ScanDestination();
    }
    private async Task BuildFromTracks()
    {
        if(ShowOpenCapture()||!await FindMovedFolder())return;
        var (folder,_,videos)=LocalLibrary.Discover(Root(),course.Text,direct.IsChecked==true,subfolders:true);
        if(videos.Count==0){status.Text=CourseTracks.NoVideos;return;}
        videos=videos.Select(v=>v with{Lesson=v.Lesson with{Url=history.Read(v.Path)??""}}).ToList();
        var dialog=new TracksDialog(InstalledVersion,folder,videos);
        WindowFocus.Track(this);WindowFocus.FitToScreen(dialog,this);
        bool built;reading=true;
        try{built=await dialog.ShowDialog<bool>(this);}finally{reading=false;}
        if(!built||dialog.Result is not {} list)return;
        var pending=rows.Count(r=>r.LocalPath==null);
        if(pending>0&&!await ConfirmAction(CourseTracks.WindowTitle,$"Substituir a lista atual ({pending} vídeos para baixar) por {list.Aulas.Count} vídeos de {list.Curso}? Nenhum vídeo será excluído.","Substituir"))
        {status.Text="A lista atual foi mantida.";return;}
        LoadTracks(list);
    }
    private void LoadTracks(CourseManifest list)
    {
        SetManifest(list);
        status.Text=CourseTracks.BuiltSummary(list)+CourseJson.SaveAndDescribe(()=>Snapshot(),Root,direct.IsChecked==true);
    }
    private async Task ImportTextFile()
    {
        var selected=await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions{Title="Abrir lista TXT",AllowMultiple=false,
            FileTypeFilter=[new FilePickerFileType("Texto"){Patterns=["*.txt"]}]});
        if(selected.FirstOrDefault()?.TryGetLocalPath() is not string path)return;
        paste.Text=CourseDownloader.Core.StudioHelp.ReadTextList(path);
        status.Text="TXT carregado no editor. Revise e clique em Adicionar à biblioteca.";
    }
    private void ImportPaste(){SetManifest(NewList(CourseManifest.FromText(paste.Text??"","Curso",RemoveDuplicates)));importedPaste=paste.Text;}
    private async Task ExportFile()
    {
        var manifest=Snapshot(true);
        var paths=rows.Where(r=>r.LocalPath!=null).ToDictionary(r=>r.Order,r=>r.LocalPath);
        IStorageFolder? start=null;
        if(paths.Count>0&&Directory.Exists(Root()))start=await StorageProvider.TryGetFolderFromPathAsync(Root());
        var file=await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions { Title="Exportar manifesto", SuggestedStartLocation=start, SuggestedFileName=CourseJson.SuggestedFile(course.Text), DefaultExtension="json", FileTypeChoices=[new FilePickerFileType("JSON"){Patterns=["*.json"]}] });
        if(file==null)return;
        // Sem caminho local (ex.: pasta remota), só servem as aulas com link.
        manifest=file.TryGetLocalPath() is {} saved?LocalFiles.ForExport(manifest,Path.GetDirectoryName(saved)!,a=>paths.GetValueOrDefault(a.Ordem)):CourseManifest.Validate(manifest);
        await using var stream=await file.OpenWriteAsync();stream.SetLength(0);
        await JsonSerializer.SerializeAsync(stream,manifest.WithoutCapturedHeaders(),new JsonSerializerOptions{WriteIndented=true});
        status.Text="JSON exportado. Pode conter URLs privadas; guarde com cuidado.";
    }
    private void SaveDestination()
    {
        if(Program.VerifyUi||primary!=null)return;
        try
        {
            if(!LibraryPreferences.Save(new(Root(),direct.IsChecked==true,course.Text,RemoveDuplicates,moduleFolders.IsChecked==true,keepLessons.IsChecked==true)))
                status.Text="Não foi possível salvar a pasta de destino.";
        }
        catch(FormatException){}
    }
    /// <summary>Outra pasta com o curso anterior já baixado na tabela: tira as aulas, o nome e a opção de pasta dele. Os arquivos ficam onde estão.</summary>
    private bool LeaveCourse(string selected)
    {
        if(!LocalLibrary.LeavesTable(tableRoot,selected,localLibraryLoaded,rows.Select(r=>r.Percent>=100)))return false;
        localLibraryLoaded=true;
        if(!Directory.Exists(selected))return false;
        rows.Clear();module.Text="";direct.IsChecked=false;
        if(!LocalLibrary.HasCourse(selected,course.Text))course.Text="";
        return true;
    }
    private void ScanDestination(bool force=false,bool refreshLocal=false)
    {
        if(!destinationReady||scanningDestination||tableLoading||operation!=null)return;
        scanningDestination=true;
        UpdateWindowTitle();
        try
        {
            var selected=Root();
            SaveDestination();
            if(authorizedRoot!=null&&!LocalLibrary.SameFolder(authorizedRoot,selected))authorized.IsChecked=false;
            authorizedRoot=selected;youtube.LibraryFolderChanged(selected);
            if(LeaveCourse(selected))suppressAutoDiscovery=false;
            if(tableRoot==null||!localLibraryLoaded||Directory.Exists(selected))tableRoot=selected;
            var discovery=LocalLibrary.Discover(selected,course.Text,direct.IsChecked==true,subfolders:force);
            if(force||refreshLocal||lastLocalFolder!=null&&lastLocalFolder!=discovery.Folder)suppressAutoDiscovery=false;
            if(suppressAutoDiscovery&&rows.Count==0&&!force){existingSummary.Text="Lista vazia; use Carregar MP4 da pasta para recuperar os arquivos.";return;}
            if(rows.Count==0||force||(localLibraryLoaded&&(refreshLocal||lastLocalFolder!=discovery.Folder)))
            {
                if(discovery.Videos.Count>0)
                {
                    rows.Clear();
                    foreach(var item in discovery.Videos)rows.Add(new(item.Lesson with {Url=history.Read(item.Path)??""},item.Path));
                    localLibraryLoaded=true;lastLocalFolder=discovery.Folder;
                    direct.IsChecked=discovery.Direct;
                    if(string.IsNullOrWhiteSpace(course.Text)||discovery.Direct)
                        course.Text=LocalLibrary.CourseName(discovery.Folder);
                    tableNames=(course.Text,module.Text);
                    status.Text=$"{LocalLibrary.Summary(rows.Select(r=>r.Lesson))}: lista local carregada. Nenhum arquivo foi alterado.";
                }
                else
                {
                    if(localLibraryLoaded&&Directory.Exists(selected)){rows.Clear();lastLocalFolder=discovery.Folder;}
                    status.Text=Directory.Exists(selected)?(force?LocalLibrary.NoVideos:LocalLibrary.NoLooseVideos):"Pasta indisponível. O caminho escolhido foi mantido.";
                }
            }
            else if(rows.Count>0)
            {
                var manifest=Snapshot(true);
                var united=UnitedDownloads.FindAny(manifest,selected,direct.IsChecked==true);
                // Arquivo em outra pasta continua ligado à aula: ao voltar para ela, o número no nome pode já não ser o mesmo.
                foreach(var row in rows)if(row.LocalPath!=null&&!ExistingVideos.IsUsable(row.LocalPath))row.LocalPath=null;
                LinkDownloaded(manifest,selected,direct.IsChecked==true);
                foreach(var row in rows)
                {
                    var local=Available(row,selected);
                    if(!local&&united.ContainsKey(row.Order)){row.Update(UnitedDownloads.UnitedStatus,100);continue;}
                    // Como no Windows: sem arquivo, o motivo de uma falha continua na tabela até a próxima tentativa.
                    if(!local&&(FailureReport.IsFailure(row.State)||row.State=="Cancelado"))continue;
                    row.Update(local?"Local":"Aguardando",local?100:0);
                }
                status.Text=$"{rows.Count} vídeos na lista; {rows.Count(r=>r.State=="Local")} MP4 correspondentes. Lista importada preservada.";
            }
            existingSummary.Text=$"MP4 encontrados: {discovery.Videos.Count} | Já baixados da lista: {rows.Count(r=>r.State=="Local")}";
            Refresh();SaveDestination();ScheduleTableSave();
        }
        catch(Exception ex) when(ex is IOException or FormatException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {status.Text="Não foi possível verificar a pasta: "+ex.Message;}
        finally{scanningDestination=false;}
    }
    /// <summary>Liga cada aula ao arquivo que ela já tem na pasta, mesmo com outro número ou nome, para não baixar de novo.</summary>
    private void LinkDownloaded(CourseManifest manifest,string destination,bool isDirect)
    {
        var owned=OwnedFiles();
        foreach(var row in rows.Where(r=>!Available(r,destination)))
            if(ExistingVideos.Find(destination,manifest,row.Lesson,isDirect,DownloadExtension,owned) is {Exact:true} match)row.LocalPath=match.Path;
        var missing=rows.Where(r=>!Available(r,destination)).ToList();
        var found=ExistingVideos.FindDownloaded(destination,manifest,missing.Select(r=>r.Lesson).ToList(),history.Read,isDirect,DownloadExtension,OwnedFiles());
        for(var i=0;i<found.Length;i++)if(found[i]!=null)missing[i].LocalPath=found[i];
    }
    private Func<string,Task<string?>>? askMovedFolder; // nas verificações, responde no lugar das janelas
    /// <summary>Pasta de destino que não existe mais: avisa e pede a nova. Falso quando a pessoa não escolhe.</summary>
    private async Task<bool> FindMovedFolder()
    {
        var previous=Root();
        if(Directory.Exists(previous))return true;
        if(await (askMovedFolder??AskMovedFolder)(previous) is not {} current){status.Text=MovedFolder.Canceled;return false;}
        if(MovedFolder.KeepsTable(previous,current,Snapshot(true),rows.Select(r=>r.LocalPath).ToList(),direct.IsChecked==true,DownloadExtension))
        {
            // Só o nome da pasta mudou: a tabela continua, com links e módulos.
            foreach(var row in rows)row.LocalPath=MovedFolder.Relocate(previous,current,row.LocalPath);
            tableRoot=current;
            if(localLibraryLoaded)lastLocalFolder=LocalLibrary.Discover(current,course.Text,direct.IsChecked==true).Folder;
        }
        root.Text=current;ScanDestination();
        return true;
    }
    private async Task<string?> AskMovedFolder(string previous)
    {
        if(!await ConfirmAction(MovedFolder.Title,MovedFolder.Prompt(previous),MovedFolder.PickLabel))return null;
        var start=MovedFolder.NearestParent(previous) is {} parent?await StorageProvider.TryGetFolderFromPathAsync(parent):null;
        var selected=await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions{Title=MovedFolder.PickTitle,AllowMultiple=false,SuggestedStartLocation=start});
        return selected.FirstOrDefault()?.TryGetLocalPath();
    }
    private async Task LoadLocalConfirmed()
    {
        if(!await FindMovedFolder())return;
        if(rows.Count>0&&!await ConfirmAction("Carregar vídeos","Substituir a lista atual pelos MP4 da pasta e das subpastas? Nenhum arquivo será excluído."))return;
        ScanDestination(force:true);
    }
    private void RemoveSelected()
    {
        if(operation!=null)return;
        var selected=list.SelectedItems.OfType<LessonRow>().ToArray();
        foreach(var row in selected)rows.Remove(row);
        if(rows.Count==0){suppressAutoDiscovery=true;try{lastLocalFolder=LocalLibrary.Discover(Root(),course.Text,direct.IsChecked==true).Folder;}catch(FormatException){}}
        Refresh();status.Text=$"{selected.Length} vídeo(s) removido(s) da lista. MP4 originais preservados.";
    }
    private async Task ClearTableConfirmed()
    {
        var active=rows.Count(r=>r.State=="Baixando"||r.State=="Pausado"||LiveStreams.IsRecordingStatus(r.State));
        if(TableCleanup.LibraryBlocker(operation!=null,active) is string blocker){status.Text=blocker;return;}
        if(rows.Count==0){status.Text="A tabela já está vazia.";return;}
        if(!await ConfirmAction("Limpar tabela",TableCleanup.LibraryPrompt(rows.Count,rows.Count(r=>r.Percent<100))))return;
        ClearTable();
    }
    private void ClearTable()
    {
        if(operation!=null)return;
        var total=rows.Count;
        list.SelectedItems.Clear();rows.Clear();localLibraryLoaded=false;tableUnreadable=false;
        // Nome, módulo e textos são do curso que saiu; a pasta de destino é escolha do usuário e fica. Links colados e ainda não importados também.
        course.Text=module.Text=editTitle.Text=editModule.Text=batchTitles.Text="";tableNames=default;
        if(paste.Text==importedPaste)paste.Text="";
        importedPaste=null;SaveDestination();
        // Mantém a tabela vazia: a descoberta automática da pasta não repõe os MP4 até o usuário pedir.
        suppressAutoDiscovery=true;try{lastLocalFolder=LocalLibrary.Discover(Root(),course.Text,direct.IsChecked==true).Folder;}catch(FormatException){}
        existingSummary.Text="Lista vazia; use Carregar MP4 da pasta para recuperar os arquivos.";
        Refresh();status.Text=TableCleanup.LibraryDone(total);
    }
    private async Task OpenDestination()
    {
        var path=Root();
        if(!Directory.Exists(path)){status.Text="A pasta ainda não existe.";return;}
        await Task.Yield();
        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(path){UseShellExecute=true});
    }
    private async Task AssociateExisting()
    {
        var manifest=Snapshot(true);var destination=Root();
        var owned=OwnedFiles();
        var matches=rows.Where(r=>!Available(r,destination)).Select(r=>(Row:r,Match:ExistingVideos.Find(destination,manifest,r.Lesson,direct.IsChecked==true,DownloadExtension,owned))).Where(x=>x.Match is {Exact:false}).ToList();
        if(matches.Count==0){ScanDestination();status.Text="Nenhum vídeo com ordem única e título diferente encontrado.";return;}
        var preview=string.Join("\n",matches.Take(12).Select(x=>$"{x.Row.Order}: {x.Row.Title} → {x.Match!.Title}"));
        if(!await ConfirmAction("Associar por ordem","Confirme que os arquivos pertencem aos mesmos vídeos da lista. Nenhum MP4 será movido.\n"+preview))return;
        foreach(var pair in matches){pair.Row.Edit(pair.Row.Lesson with{Titulo=pair.Match!.Title});pair.Row.LocalPath=pair.Match.Path;pair.Row.Update("Local",100);}
        Refresh();ScheduleTableSave();status.Text=$"{matches.Count} vídeo(s) associado(s).";
    }
    private Task<bool> ConfirmAction(string title,string message,string confirmLabel="Confirmar")
    {
        var yes=new Button{Content=confirmLabel,MinHeight=40,MinWidth=140,Padding=new Thickness(16,8),Margin=new Thickness(0),FontWeight=Avalonia.Media.FontWeight.SemiBold};
        var no=new Button{Content="Cancelar",IsDefault=true,IsCancel=true,MinHeight=40,MinWidth=112,Padding=new Thickness(16,8),Margin=new Thickness(0)};
        yes.Classes.Add("green");no.Classes.Add("red");
        var dialog=new Window{Title=title,Width=520,SizeToContent=SizeToContent.Height,WindowStartupLocation=WindowStartupLocation.CenterOwner,
            Content=new StackPanel{Margin=new Thickness(20),Spacing=12,Children={Help(message),new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right,Spacing=10,Children={no,yes}}}}};
        yes.Click+=(_,_)=>dialog.Close(true);no.Click+=(_,_)=>dialog.Close(false);StudioTray.EnsureVisible(this);WindowResize.EnableNotice(dialog);return dialog.ShowDialog<bool>(inboxWindow??this);
    }
    // Listas enviadas pela extensão ("Enviar ao Studio"): não têm aba; o botão da Biblioteca aparece quando chega uma.
    private readonly Avalonia.Threading.DispatcherTimer inboxTimer=new(){Interval=TimeSpan.FromSeconds(3)};
    private Button? receivedLists;
    private Control? inboxPanel;
    private Window? inboxWindow;
    private void ShowReceivedLists(int count)
    {
        var label=ReceivedLists.Label(count);
        receivedLists!.IsVisible=label!=null;
        if(label!=null)receivedLists.Content=label;
    }
    private Window CreateInboxWindow()
    {
        var window=inboxWindow=new Window{Title=ReceivedLists.WindowTitle,Width=860,Height=560,MinWidth=560,MinHeight=400,
            WindowStartupLocation=WindowStartupLocation.CenterOwner,Content=inboxPanel??=BuildInboxPanel()};
        WindowResize.Enable(window);
        window[!BackgroundProperty]=this[!BackgroundProperty];
        window.Closed+=(_,_)=>{WindowResize.Release(window);inboxWindow=null;};
        return window;
    }
    private async Task OpenReceivedLists()
    {
        var window=CreateInboxWindow();RefreshInbox();
        await window.ShowDialog(this);
        ShowReceivedLists(NativeInbox.Count());
    }
    private Control BuildInboxPanel()
    {
        var panel=new Grid{Margin=new Thickness(14),RowDefinitions=new RowDefinitions("Auto,*,Auto")};
        inboxAccept=ActionButton("Importar lista para a biblioteca",ImportInbox);
        inboxRemove=ActionButton("Remover mensagem",RemoveInbox);inboxRemove.Classes.Remove("blue");inboxRemove.Classes.Add("red");
        inboxAccept.IsEnabled=inboxRemove.IsEnabled=false;
        var top=new StackPanel{Spacing=8,Children={
            new TextBlock{Text="Video Downloader Capture",FontSize=20,FontWeight=Avalonia.Media.FontWeight.SemiBold},
            Help("Revise listas autorizadas da extensão antes de importar. Para envio direto, registre o host Linux e desbloqueie o Secret Service. Consulte docs/BROWSER-EXTENSION.md."),
            new WrapPanel{Children={ActionButton("Atualizar caixa de entrada",()=>RunSync(RefreshInbox)),ActionButton("Importar JSON / TXT",PreviewInboxFile),inboxRemove}},
            Labeled("Listas recebidas",inbox)
        }};
        foreach(var (header,field,width) in new[]{("Ordem",nameof(Lesson.Ordem),84d),("Vídeo",nameof(Lesson.Titulo),2d),("Módulo",nameof(Lesson.Modulo),1d),("Duração",nameof(Lesson.Duracao),104d)})
            inboxPreview.Columns.Add(new DataGridTextColumn{Header=header,Binding=new Binding(field){Mode=BindingMode.OneWay},Width=new DataGridLength(width,width<10?DataGridLengthUnitType.Star:DataGridLengthUnitType.Pixel),MinWidth=width<10?110:width});
        inbox.SelectionChanged+=(_,_)=>{if(inbox.SelectedItem is InboxItem item)ShowInbox(item.Manifest,item);else ShowInbox(null,null);};
        panel.Children.Add(top);Grid.SetRow(inboxPreview,1);panel.Children.Add(inboxPreview);
        var footer=new StackPanel{Spacing=8,Children={inboxStatus,inboxAccept}};Grid.SetRow(footer,2);panel.Children.Add(footer);
        return panel;
    }
    private void ShowInbox(CourseManifest? manifest,InboxItem? message)
    {
        inboxPending=manifest;inboxMessage=message;inboxPreview.ItemsSource=manifest?.Aulas;
        if(inboxAccept!=null)inboxAccept.IsEnabled=operation==null&&manifest!=null;
        if(inboxRemove!=null)inboxRemove.IsEnabled=operation==null&&message!=null;
        inboxStatus.Text=manifest==null?"Nenhuma lista selecionada. Atualize a caixa de entrada ou importe um arquivo.":$"{manifest.Curso}: {manifest.Aulas.Count} vídeos prontos para revisão. Formato sugerido: {OutputFormats.Label(OutputFormats.Parse(manifest.Formato))}.";
    }
    private void RefreshInbox()
    {
        if(!OperatingSystem.IsLinux()){inboxStatus.Text="Disponível no Linux.";return;}
        try{
            LinuxSecrets.Protect([]);var previous=inboxMessage?.Path;var entries=NativeInbox.Read();
            inbox.ItemsSource=entries;inbox.SelectedIndex=entries.FindIndex(x=>x.Path==previous);
            if(inbox.SelectedIndex<0&&entries.Count>0)inbox.SelectedIndex=0;
            if(entries.Count==0)ShowInbox(null,null);
        }
        catch{inboxStatus.Text="Cofre indisponível. Desbloqueie KWallet/Secret Service e tente novamente.";}
    }
    private async Task PreviewInboxFile()
    {
        var selected=await (inboxWindow??this).StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions{Title="Revisar lista da extensão",AllowMultiple=false,FileTypeFilter=[new FilePickerFileType("Listas"){Patterns=["*.json","*.txt"]}]});
        if(selected.FirstOrDefault()?.TryGetLocalPath() is string path){var manifest=CourseManifest.Import(path);inbox.SelectedIndex=-1;ShowInbox(manifest,null);}
    }
    private async Task RemoveInbox()
    {
        var item=inboxMessage;if(item==null)return;
        if(!await ConfirmAction("Remover mensagem","Excluir esta mensagem da caixa de entrada? Nenhum vídeo local será apagado."))return;
        NativeInbox.Remove(item);RefreshInbox();
    }
    private async Task ImportInbox()
    {
        var manifest=inboxPending;var item=inboxMessage;if(manifest==null)return;
        if(!ImportList(manifest,await AskListImport(manifest)))return;
        if(item!=null)NativeInbox.Remove(item);
        ShowInbox(null,null);inboxWindow?.Close();
    }
    private void BatchTitles()=>ApplyBatchTitlesText(batchTitles.Text??"");
    private void ApplyBatchTitlesText(string text)
    {
        var manifest=BatchSnapshot();
        var edited=CourseManifest.ApplyTitles(manifest.Aulas,text);
        ApplyBatch(manifest,edited,true);
        status.Text=$"{edited.Count} títulos associados por ordem.";
    }
    private async Task ImportBatchTitles()
    {
        var selected=await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title="Importar títulos em lote (TXT)",AllowMultiple=false,
            FileTypeFilter=[new FilePickerFileType("Texto"){Patterns=["*.txt"]}]
        });
        if(operation!=null||selected.FirstOrDefault()?.TryGetLocalPath() is not string path)return;
        ApplyBatchTitlesText(StudioHelp.ReadTextList(path));
    }
    private async Task BatchModules(bool automatic=false)
    {
        var manifest=BatchSnapshot();
        var dialog=new ModulesDialog(manifest.Aulas,groupPrefix.Text??"Módulo",decimal.ToInt32(groupStart.Value??1),decimal.ToInt32(groupSize.Value??1),false);
        // Quem preencheu "Vídeos por módulo" espera ver essa divisão pronta, não a atribuição à mão.
        if(automatic)dialog.UseAutomatic();
        if(!await dialog.ShowDialog<bool>(this)||dialog.Result==null)return;
        if(dialog.MoveFiles&&!await ConfirmAction("Organizar arquivos existentes","Mover os MP4 correspondentes para as novas pastas de módulo, sem sobrescrever?"))return;
        var old=renameLocal.IsChecked;
        try{renameLocal.IsChecked=dialog.MoveFiles;ApplyBatch(manifest,dialog.Result,false);}
        finally{renameLocal.IsChecked=old;}
        if(dialog.MoveFiles)moduleFolders.IsChecked=true;
    }
    private CourseManifest BatchSnapshot()
    {
        var manifest=Snapshot(true);
        if(selectedOnly.IsChecked!=true)return manifest;
        var orders=list.SelectedItems!.OfType<LessonRow>().Select(r=>r.Lesson.Ordem).ToHashSet();
        if(orders.Count==0)throw new FormatException("Selecione os vídeos antes de aplicar.");
        return manifest with {Aulas=manifest.Aulas.Where(a=>orders.Contains(a.Ordem)).ToList()};
    }
    private void ApplyBatch(CourseManifest manifest,List<Lesson> edited,bool keepFolder)
    {
        // Mover para os módulos cria as subpastas, mesmo que os downloads estejam configurados para ficar soltos.
        if(!keepFolder)manifest=manifest with {SemSubpastas=false};
        var affected=rows.Where(r=>edited.Any(a=>a.Ordem==r.Lesson.Ordem)).ToList();
        var sources=affected.Where(r=>renameLocal.IsChecked==true&&Available(r,Root())).ToDictionary(r=>r.Lesson.Ordem,r=>r.LocalPath!);
        if(renameLocal.IsChecked==true&&sources.Count>0)
        {
            if(sources.Count!=affected.Count)throw new FormatException("Selecione somente vídeos locais para renomear/mover.");
            LessonFileRenamer.Organize(Root(),manifest,edited,sources,direct.IsChecked==true,keepFolder);
        }
        foreach(var row in affected)
        {
            var next=edited.Single(a=>a.Ordem==row.Lesson.Ordem);
            if(renameLocal.IsChecked==true&&row.LocalPath!=null)
            {
                var target=Path.Combine(keepFolder?Path.GetDirectoryName(row.LocalPath)!:manifest.Destination(Root(),next,direct.IsChecked==true),CourseManifest.FileStem(next)+".mp4");
                if(File.Exists(target)){var old=row.LocalPath;row.LocalPath=target;if(!File.Exists(old)&&!string.IsNullOrWhiteSpace(row.Lesson.Url)&&history.Save(target,row.Lesson.Url))history.Forget(old);}
            }
            row.Edit(next);
        }
        ScheduleTableSave();status.Text="Edição em lote concluída.";
    }
    private void EditLesson()
    {
        if(list.SelectedItem is not LessonRow row||string.IsNullOrWhiteSpace(editTitle.Text))return;
        row.Edit(row.Lesson with {Titulo=editTitle.Text.Trim(),Modulo=editModule.Text});ScheduleTableSave();status.Text="Metadados alterados na lista; arquivo local preservado.";
    }
    private void Busy(bool value)
    {
        foreach(var control in locked)control.IsEnabled=!value;
        keepLessons.IsEnabled=!value&&OutputMode!=CompilationMode.Separate;
        if(inboxAccept!=null)inboxAccept.IsEnabled=!value&&inboxPending!=null;
        if(inboxRemove!=null)inboxRemove.IsEnabled=!value&&inboxMessage!=null;
        cancel.IsEnabled=value;pause.IsEnabled=value&&gates.Count>0;resume.IsEnabled=value&&gates.Count>0;stopLive.IsEnabled=value&&gates.Count>0;
    }
    private async Task<ListImportChoice> AskListImport(CourseManifest manifest)
    {
        if(rows.Count==0)return ListImportChoice.Replace;
        var dialog=new ListImportDialog(rows.Count,manifest.Aulas.Count,ListImport.ToAdd(rows.Select(r=>r.Lesson).ToList(),manifest).Count);
        StudioTray.EnsureVisible(this);await dialog.ShowDialog(inboxWindow??this);return dialog.Choice;
    }
    private bool ImportList(CourseManifest manifest,ListImportChoice choice,DateTimeOffset? expires=null)
    {
        if(choice==ListImportChoice.Cancel)return false;
        if(choice==ListImportChoice.Replace)SetManifest(ListImport.WithoutRepeated(manifest));
        else
        {
            var lessons=ListImport.ToAdd(rows.Select(r=>r.Lesson).ToList(),manifest);
            AppendLessons(lessons);
            status.Text=MediaDetection.Summary(lessons.Count,manifest.Aulas.Count-lessons.Count,expires);
        }
        mainTabs!.SelectedIndex=0;return true;
    }
    private int? DownloadLimit() => concurrency.SelectedItem is string value
        ? value == "Ilimitado" ? null : value=="Personalizado" ? decimal.ToInt32(customConcurrency.Value??2) : int.Parse(value,System.Globalization.CultureInfo.InvariantCulture)
        : throw new FormatException("Selecione um limite de downloads.");

    private Task<bool> ConfirmHighConcurrency()
    {
        var proceed=new Button{Content="Prosseguir",MinWidth=110};
        var cancelDialog=new Button{Content="Cancelar",MinWidth=110,IsDefault=true,IsCancel=true};
        var dialog=new Window
        {
            Title="Concorrência alta",Width=470,SizeToContent=SizeToContent.Height,
            WindowStartupLocation=WindowStartupLocation.CenterOwner,
            Content=new StackPanel{Margin=new Thickness(20),Spacing=16,Children={
                new TextBlock{Text="Muitos downloads simultâneos podem sobrecarregar a máquina, a rede e o servidor. Continue somente com permissão e respeite os limites do serviço. Deseja prosseguir?",TextWrapping=Avalonia.Media.TextWrapping.Wrap},
                new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right,Spacing=10,Children={cancelDialog,proceed}}
            }}
        };
        proceed.Click+=(_,_)=>dialog.Close(true);
        cancelDialog.Click+=(_,_)=>dialog.Close(false);
        StudioTray.EnsureVisible(this);WindowResize.EnableNotice(dialog);return dialog.ShowDialog<bool>(this);
    }

    private const string AuthorizationMissing="Nenhum vídeo começou a baixar. Se você tem autorização para baixar este conteúdo, marque a caixa \"Tenho autorização para baixar este conteúdo\", abaixo da tabela, e clique em Baixar de novo.";
    private Func<string,string,Task>? showNotice; // nas verificações, responde no lugar da janela
    private Task ShowNotice(string title,string message)
    {
        var ok=new Button{Content="Entendi",IsDefault=true,IsCancel=true,MinWidth=110,HorizontalAlignment=HorizontalAlignment.Right};
        var notice=new Window{Title=title,Width=470,SizeToContent=SizeToContent.Height,WindowStartupLocation=WindowStartupLocation.CenterOwner,
            Content=new StackPanel{Margin=new Thickness(20),Spacing=16,Children={Help(message),ok}}};
        ok.Click+=(_,_)=>notice.Close();StudioTray.EnsureVisible(this);WindowResize.EnableNotice(notice);return notice.ShowDialog(this);
    }
    private async Task StartDownloads()
    {
        if(rows.Count>0){LinkDownloaded(Snapshot(true),Root(),direct.IsChecked==true);foreach(var row in rows.Where(r=>Available(r,Root())))row.Update("Local",100);Refresh();}
        if(rows.Count>0&&rows.All(r=>Available(r,Root())&&!UnitedDownloads.IsTemporary(r.LocalPath)))
        {
            if(OutputMode!=CompilationMode.Separate){await CompileLocal();return;}
            status.Text="Todos os vídeos já estão disponíveis localmente.";return;
        }
        if(authorized.IsChecked!=true){status.Text="Confirme a autorização antes de baixar.";await (showNotice??ShowNotice)("Download não iniciado",AuthorizationMissing);authorized.Focus();return;}
        if(rows.Any(r=>string.IsNullOrWhiteSpace(r.Lesson.Url))){status.Text="Use uma lista de links para baixar; MP4 locais podem ser compilados separadamente.";return;}
        var limit=DownloadLimit();
        if((limit is null||limit>8)&&!await ConfirmHighConcurrency())return;
        var mode=OutputMode;
        if(await WithCompilationModules(Snapshot(),mode) is not {} manifest)return;
        var destination=Root();var isDirect=direct.IsChecked==true;
        using var claim=DestinationClaims.Claim(manifest,destination,isDirect);
        var kinds=manifest.Aulas.Select(a=>MediaSources.Classify(a.Url,a.Tipo)).ToHashSet();
        // DASH só precisa do N_m3u8DL-RE se for ao vivo: sem ele, o VOD continua pelo FFmpeg.
        var downloaderPath=kinds.Contains(MediaKind.Hls)||kinds.Contains(MediaKind.Unknown)?ToolPaths.Resolve(downloader.Text,"N_m3u8DL-RE"):
            kinds.Contains(MediaKind.Dash)?ToolPaths.TryResolve(downloader.Text,"N_m3u8DL-RE"):"";
        // yt-dlp: obrigatório para YouTube e páginas; opcional para links sem extensão (só se o link for uma página).
        string? ytDlp=null;
        if(kinds.Overlaps([MediaKind.YouTube,MediaKind.Page]))ytDlp=ToolPaths.Resolve(null,"yt-dlp");
        else if(kinds.Contains(MediaKind.Unknown))try{ytDlp=ToolPaths.Resolve(null,"yt-dlp");}catch(IOException){}
        YouTubePace.Shared.Restart();
        var engine=new DownloadEngine(downloaderPath,ToolPaths.Resolve(ffmpeg.Text,"ffmpeg"),ytDlp);
        var height=CompilationHeight;var format=DownloadFormat;
        OutputFormats.EnsureCompatible(format,mode,manifest.Aulas.Select(a=>a.Url));
        string? maxSpeed=null;
        if(!string.IsNullOrWhiteSpace(speedLimit.Text))
        {
            if(!int.TryParse(speedLimit.Text,out var mbps)||mbps<=0)throw new FormatException("Informe um limite inteiro positivo em Mbps.");
            if(kinds.Any(k=>k!=MediaKind.Hls))throw new FormatException("Limite de velocidade disponível apenas para HLS.");
            maxSpeed=mbps.ToString(System.Globalization.CultureInfo.InvariantCulture)+"M";
        }
        // Com MP4 único, as aulas são temporárias, a não ser que o usuário peça para ficar com elas.
        var temporary=mode!=CompilationMode.Separate&&keepLessons.IsChecked!=true;
        if(!temporary)ReleaseLessons(manifest,destination,isDirect);
        var united=temporary?UnitedDownloads.Find(manifest,destination,isDirect,mode):[];
        var retryCount=Math.Max(0,retries.SelectedIndex);
        var owned=OwnedFiles();
        var pending=rows.Where(r=>!united.ContainsKey(r.Order)&&!Available(r,destination)).ToArray();
        foreach(var row in pending)ExistingVideos.EnsureNotOwned(UnitedDownloads.Destination(manifest,destination,row.Lesson,isDirect,temporary),row.Lesson,owned,OutputFormats.Extension(format));
        foreach(var row in pending)gates[row]=new DownloadJobGate();
        var skipped=ExistingVideos.SkippedNotice(rows.Count-pending.Length);
        int historyFailures=0;var connections=DownloadConnections.PerDownload(limit,pending.Length);
        operation=new();Busy(true);var token=operation.Token;
        try
        {
            async Task Work(LessonRow row,SemaphoreSlim? slots,CancellationToken global)
            {
                var gate=gates[row];int failures=0,generation=0;
                try
                {
                    while(true)
                    {
                        await gate.WaitAsync(token);
                        var slot=await QueueSlot.AcquireAsync(slots,token);
                        // Live em gravação devolve a vaga: os outros vídeos da playlist seguem baixando.
                        gate.Live.RecordingStarted=slot.Release;
                        try
                        {
                            if(gate.IsPaused)continue;
                            var attempt=gate.Begin(token);var currentGeneration=++generation;
                            row.LocalPath=null;row.Update("Baixando",0);Refresh();
                            if(followDownload.IsChecked==true&&list.IsVisible&&libraryTableArea?.IsVisible==true)list.ScrollIntoView(row,null);
                            var progress=new Progress<DownloadTelemetry>(p=>{
                                if(currentGeneration!=generation||attempt.IsCancellationRequested||!(row.State.StartsWith("Baixando",StringComparison.Ordinal)||YouTubePace.IsPauseStatus(row.State)||LiveStreams.IsRecordingStatus(row.State)))return;
                                row.Telemetry(p);Refresh();
                            });
                            var folder=UnitedDownloads.Destination(manifest,destination,row.Lesson,isDirect,temporary);
                            var result=await engine.DownloadAsync(row.Lesson,folder,attempt,progress,maxSpeed,format,gate.Live,connections);
                            row.LocalPath=Path.Combine(folder,CourseManifest.FileStem(row.Lesson)+OutputFormats.Extension(format));row.Update(result,100);
                            if(DownloadStatus.IsCompleted(result)&&!history.Save(row.LocalPath,row.Lesson.Url))historyFailures++;
                            break;
                        }
                        catch(OperationCanceledException) when(!token.IsCancellationRequested){row.Update(gate.IsPaused?"Pausado":"Aguardando");}
                        catch(IOException ex) when(ex is not DownloadFailedException{Permanent:true}&&!token.IsCancellationRequested&&!gate.IsPaused&&!gate.Live.StopRequested&&failures<retryCount){failures++;row.Update($"Nova tentativa {failures}/{retryCount}",0);}
                        finally{generation++;gate.End();gate.Live.RecordingStarted=null;slot.Release();Refresh();}
                        if(row.State.StartsWith("Nova tentativa"))await Task.Delay(TimeSpan.FromSeconds(3*failures),token);
                    }
                }
                catch(OperationCanceledException){row.Update("Cancelado");}
                catch(Exception ex)
                {
                    row.Update(FailureReport.Status(ex));
                }
                finally{gates.Remove(row);gate.Dispose();Refresh();}
            }
            await DownloadQueue.RunAsync(pending,limit,Work,token);
            var result=pending.Length==0&&mode==CompilationMode.Separate?"Todos os vídeos já estão disponíveis localmente.":"Fila concluída; confira os estados individuais.";
            if(!token.IsCancellationRequested&&mode!=CompilationMode.Separate)
                result=rows.All(r=>united.ContainsKey(r.Order)||Available(r,destination))?await Compile(manifest,destination,isDirect,mode,height,token):UnitedDownloads.PendingNotice;
            status.Text=token.IsCancellationRequested?"Operação cancelada.":result;
            if(mode==CompilationMode.Separate&&pending.Length>0&&skipped!="")status.Text+=" "+skipped;
            if(historyFailures>0)status.Text+=$" Histórico protegido indisponível para {historyFailures} vídeo(s).";
        }
        finally{foreach(var gate in gates.Values)gate.Dispose();gates.Clear();operation.Dispose();operation=null;Busy(false);Refresh();ScheduleTableSave();}
    }
    private async Task CompileLocal()
    {
        var mode=OutputMode;
        if(mode==CompilationMode.Separate){status.Text="Selecione MP4 único por módulo ou MP4 único do curso.";return;}
        if(await WithCompilationModules(BatchSnapshot(),mode) is not {} manifest)return;
        var destination=Root();var height=CompilationHeight;
        var isDirect=direct.IsChecked==true;var wholeList=manifest.Aulas.Count==rows.Count;var keep=keepLessons.IsChecked==true;
        var originals=wholeList&&!keep&&Directory.Exists(UnitedDownloads.Folder(manifest,destination,isDirect))
            ?"Os vídeos baixados só para esta união saem depois que o MP4 unido for conferido. Os outros MP4 serão preservados.":"Os MP4 individuais serão preservados.";
        if(!await ConfirmAction("Compilar vídeos",$"Unir {manifest.Aulas.Count} vídeo(s) em {height}p?\n\nSerá gerado: {VideoCompiler.Describe(manifest,mode)}.\n\n{originals}"))return;
        using var claim=DestinationClaims.Claim(manifest,destination,isDirect);
        operation=new();Busy(true);
        try
        {
            if(wholeList&&keep)ReleaseLessons(manifest,destination,isDirect);
            status.Text=await Compile(manifest,destination,isDirect,mode,height,operation.Token,wholeList);
        }
        finally{operation.Dispose();operation=null;Busy(false);}
    }
    /// <summary>"Por módulo" numa lista sem módulos: pergunta quais são, em vez de juntar o curso inteiro. Null se o usuário desistir.</summary>
    private async Task<CourseManifest?> WithCompilationModules(CourseManifest manifest,CompilationMode mode)
    {
        if(!VideoCompiler.NeedsModules(manifest,mode))return manifest;
        var dialog=new ModulesDialog(manifest.Aulas,"Módulo",1,1,false,forUnion:true);
        if(!await dialog.ShowDialog<bool>(this)||dialog.Result==null)
        {
            status.Text=VideoCompiler.ModulesMissing;
            if(dialog.FetchModules)await CaptureCourse(listOnly:true);
            return null;
        }
        SetModules(dialog.Result);
        return manifest with {Aulas=dialog.Result};
    }
    /// <summary>Preenche os módulos das aulas indicadas; nenhum arquivo muda de lugar.</summary>
    private void SetModules(IEnumerable<Lesson> lessons)
    {
        var modules=lessons.ToDictionary(a=>a.Ordem,a=>a.Modulo);
        foreach(var row in rows.Where(r=>modules.ContainsKey(r.Order)))row.Edit(row.Lesson with {Modulo=modules[row.Order]});
        Refresh();ScheduleTableSave();
    }
    private static bool Available(LessonRow row,string destination)=>row.LocalPath!=null&&LocalLibrary.IsInside(destination,row.LocalPath)&&ExistingVideos.IsUsable(row.LocalPath);
    /// <summary>As aulas guardadas para uma união passam para a pasta do curso, com o histórico de links.</summary>
    private void ReleaseLessons(CourseManifest manifest,string destination,bool isDirect)
    {
        foreach(var (from,to) in UnitedDownloads.Release(manifest,destination,isDirect,rows.Where(r=>r.LocalPath!=null).ToDictionary(r=>r.Order,r=>r.LocalPath!)))
        {
            foreach(var row in rows.Where(r=>r.LocalPath==from)){row.LocalPath=to;history.Save(to,row.Lesson.Url);}
            history.Forget(from);
        }
    }
    private string LocalVideo(Lesson lesson,string destination)
    {
        var row=rows.Single(r=>r.Order==lesson.Ordem);
        return Available(row,destination)?row.LocalPath!:throw new FormatException($"Vídeo {lesson.Ordem}: MP4 ausente. Confira os vídeos locais.");
    }
    /// <param name="wholeList">A lista inteira, e não uma seleção: pula o que já foi unido e trata as aulas de .aulas como temporárias.</param>
    private async Task<string> Compile(CourseManifest manifest,string destination,bool isDirect,CompilationMode mode,int height,CancellationToken token,bool wholeList=true)
    {
        var executable=ToolPaths.Resolve(ffmpeg.Text,"ffmpeg");
        var jobs=UnitedDownloads.Pending(manifest,destination,isDirect,mode,a=>LocalVideo(a,destination),wholeList);
        if(wholeList&&jobs.Count==0)return UnitedDownloads.AlreadyUnited;
        if(!wholeList&&UnitedDownloads.Find(manifest,destination,isDirect,mode,wholeList:false).Count>0)throw new FormatException("Já existe um compilado com o nome previsto. Os originais não serão alterados.");
        var compiling=true;var clean=wholeList&&keepLessons.IsChecked!=true;
        int removed=0,left=0,unverified=0;
        var progress=new Progress<CompilationProgress>(s=>
        {
            if(!compiling||token.IsCancellationRequested)return;
            status.Text=s.Message;StudioCounters.Render(counters,s.Metrics);ShowTotal(OverallProgress.Joining(s.Percent));
        });
        try
        {
            foreach(var job in jobs)
            {
                await VideoCompiler.CompileAsync(executable,job,height,token,progress);
                if(!clean)continue;
                // Módulo a módulo: libera espaço e, se a operação parar aqui, o que já foi unido não volta a ser baixado.
                var gone=await UnitedDownloads.RemoveLessonsAsync(executable,job,manifest,destination,isDirect);
                if(gone==null)unverified++;
                removed+=gone?.Count??0;
                left+=job.Inputs.Count(i=>UnitedDownloads.IsTemporary(i.Path)&&File.Exists(i.Path));
                foreach(var path in gone??[])history.Forget(path);
                foreach(var input in job.Inputs.Where(i=>!File.Exists(i.Path)))
                {
                    var row=rows.Single(r=>r.Order==input.Lesson.Ordem);row.LocalPath=null;row.Update(UnitedDownloads.UnitedStatus,100);
                }
                ScheduleTableSave();
            }
            return UnitedDownloads.Summary(jobs.Count,removed,left,unverified);
        }
        finally{compiling=false;Refresh();}
    }
    // Fechar e reabrir (é o que a atualização faz) precisa trazer de volta aulas pendentes, edições e links.
    private void VerifySavedTable()
    {
        var before=rows.Select(r=>r.Lesson).ToList();var (savedCourse,savedModule)=(course.Text,module.Text);
        var folder=Directory.CreateTempSubdirectory("studio-table-").FullName;var file=Path.Combine(folder,SavedTableStore.FileName);
        try
        {
            tableStore=OpenTableStore(folder);
            rows[0].Edit(rows[0].Lesson with{Titulo="Título editado"});module.Text="Módulo salvo";downloadFormat.SelectedIndex=1;
            var expected=rows.Select(r=>r.Lesson).ToList();
            if(!SaveTable())throw new InvalidOperationException("Table was not saved.");
            tableStore=OpenTableStore(folder);
            rows.Clear();course.Text=module.Text="";downloadFormat.SelectedIndex=0;
            RestoreTable(tableStore.Load());
            if(!rows.Select(r=>r.Lesson).SequenceEqual(expected)||course.Text!=savedCourse||module.Text!="Módulo salvo"||downloadFormat.SelectedIndex!=1)
                throw new InvalidOperationException("Library table lost after reopening.");
            File.WriteAllText(file,"corrompido");
            RestoreTable(tableStore.Load());SaveTable();
            if(!tableUnreadable||File.ReadAllText(file)!="corrompido")throw new InvalidOperationException("Unreadable table was overwritten.");
            ClearTable();SaveTable();
            if(tableStore.Exists)throw new InvalidOperationException("Cleared table kept on disk.");
        }
        finally
        {
            tableStore=null;tableUnreadable=false;tableTimer.Stop();Directory.Delete(folder,true);
            SetManifest(new CourseManifest(savedCourse??"Curso",savedModule,before));downloadFormat.SelectedIndex=0;
        }
        Console.WriteLine("PASS: library table restored after reopening");
    }
    /// <summary>Trilhas do catálogo + MP4 da pasta: a tabela e o JSON saem na sequência escolhida e reabrem com os vídeos.</summary>
    private void VerifyTracks()
    {
        void Require(bool ok,string message){if(!ok)throw new InvalidOperationException("Tracks: "+message);}
        var (oldRoot,oldDirect,oldCourse,oldModule,oldFormat,before)=(root.Text,direct.IsChecked,course.Text,module.Text,downloadFormat.SelectedIndex,rows.Select(r=>r.Lesson).ToList());
        var folder=Directory.CreateTempSubdirectory("studio-tracks-").FullName;
        try
        {
            var (videos,cache)=CourseTracksFixture.Create(folder);
            var dialog=new TracksDialog(InstalledVersion,folder,videos,cache);
            void Pump(Func<bool> done){for(var i=0;i<100&&!done();i++){Avalonia.Threading.Dispatcher.UIThread.RunJobs();Thread.Sleep(20);}}
            dialog.Show(this);Pump(()=>dialog.Tracks!=null);
            Require(dialog.Tracks!=null&&!dialog.CanBuild,"last catalog not loaded");
            WindowResize.Verify(dialog);
            CourseTracksFixture.Choose(dialog.Tracks!);dialog.UpdateLayout();
            var pass=0;Pump(()=>pass++>10);dialog.UpdateLayout();
            Require(dialog.CanBuild&&dialog.LessonGrid.GetVisualDescendants().OfType<ComboBox>().Count(c=>c.SelectedItem is TrackOption)==5,"file of each lesson not shown");
            foreach(var line in dialog.Lines)
            {
                var boxes=line.Select(c=>new Rect(c.TranslatePoint(new Point(),dialog)!.Value,c.Bounds.Size)).ToList();
                Require(boxes.All(b=>Math.Abs(b.Top-boxes[0].Top)<1&&Math.Abs(b.Height-boxes[0].Height)<1),"misaligned controls: "+string.Join(" | ",boxes));
            }
            var shots=Environment.GetEnvironmentVariable("COURSE_STUDIO_TEST_SCREENSHOTS");
            if(!string.IsNullOrWhiteSpace(shots))
            {
                Directory.CreateDirectory(shots);
                using var bitmap=new Avalonia.Media.Imaging.RenderTargetBitmap(new PixelSize((int)dialog.Bounds.Width,(int)dialog.Bounds.Height),new Vector(96,96));
                bitmap.Render(dialog);bitmap.Save(Path.Combine(shots,"linux-tracks.png"));
            }
            // O filtro pela situação mostra só as aulas pedidas, com a quantidade, e não muda a lista montada.
            foreach(var (option,text,count) in new[]{(2,"Sem arquivo (1)",1),(1,"Em dúvida (0)",0),(3,"Com arquivo (4)",4)})
            {
                dialog.Situation.SelectedIndex=option;pass=0;Pump(()=>pass++>5);dialog.UpdateLayout();
                Require(dialog.LessonGrid.ItemsSource!.Cast<object>().Count()==count&&dialog.Situation.GetVisualDescendants().OfType<TextBlock>().Any(t=>t.Text==text),"lessons not filtered by file: "+text);
            }
            dialog.Build();
            Require(dialog.Result!=null,"nothing built");
            LoadTracks(dialog.Result!);
            void CheckRows(string step)
            {
                Require(rows.Select(r=>r.Title).SequenceEqual(CourseTracksFixture.Titles)&&rows.Select(r=>r.Module).SequenceEqual(CourseTracksFixture.Modules)&&rows.Select(r=>r.Order).SequenceEqual([1,2,3,4]),step+": wrong sequence");
                Require(rows.All(r=>Available(r,Root()))&&direct.IsChecked==true,step+": videos not found");
            }
            CheckRows("built");
            Require(status.Text!.Contains("JSON salvo em",StringComparison.Ordinal),"JSON not saved: "+status.Text);
            ScanDestination();CheckRows("scan");
            var json=Path.Combine(folder,CourseTracksFixture.Name+".json");
            rows.Clear();root.Text=Path.GetTempPath();direct.IsChecked=false;
            SetManifest(CourseManifest.Import(json));CheckRows("JSON");
        }
        finally
        {
            root.Text=oldRoot;direct.IsChecked=oldDirect;
            SetManifest(new CourseManifest(oldCourse??"Curso",oldModule,before));downloadFormat.SelectedIndex=oldFormat;
            Directory.Delete(folder,true);
        }
        Console.WriteLine("PASS: downloaded videos listed in the chosen track sequence, with a JSON that reopens them");
    }
    /// <summary>Janela de detecção alinhada; os vídeos entram no fim da tabela, sem repetir nem apagar o que já estava nela.</summary>
    private void VerifyDetect()
    {
        void Require(bool ok,string message){if(!ok)throw new InvalidOperationException("Detected: "+message);}
        var (oldCourse,oldModule,before,local,folder)=(course.Text,module.Text,rows.ToList(),localLibraryLoaded,lastLocalFolder);
        try
        {
            CaptureResult Found(params string[] names)=>new(new("Vídeos de site.com",null,names.Select((n,i)=>new Lesson(i+1,n,$"https://site.com/{n}.m3u8")).ToList()),names.Length,names.Length,[],null);
            rows.Clear();course.Text="";module.Text="";
            AddDetected(Found("a","b"));
            Require(course.Text=="Vídeos de site.com"&&rows.Select(r=>(r.Order,r.Title)).SequenceEqual([(1,"a"),(2,"b")]),"empty table");
            localLibraryLoaded=true;
            AddDetected(Found("b","c"));
            Require(rows.Select(r=>(r.Order,r.Title)).SequenceEqual([(1,"a"),(2,"b"),(3,"c")])&&!localLibraryLoaded,"appended");
            Require(status.Text=="1 vídeo adicionado à tabela. 1 já estava nela.","summary: "+status.Text);
            CourseManifest Playlist(params string[] ids)=>new("Playlist",null,ids.Select((id,i)=>new Lesson(i+1,"v"+id,$"https://www.youtube.com/watch?v=abcdefghij{id}")).ToList());
            localLibraryLoaded=true;course.Text="Minha lista";var tab=mainTabs!.SelectedIndex;
            Require(!ImportList(Playlist("1"),ListImportChoice.Cancel)&&rows.Count==3,"canceled import changed the table");
            Require(ImportList(Playlist("1","2"),ListImportChoice.Add)&&ImportList(Playlist("2","3","3"),ListImportChoice.Add),"playlist refused");
            Require(rows.Select(r=>(r.Order,r.Title)).SequenceEqual([(1,"a"),(2,"b"),(3,"c"),(4,"v1"),(5,"v2"),(6,"v3")])&&!localLibraryLoaded&&course.Text=="Minha lista","playlist replaced the table");
            Require(status.Text=="1 vídeo adicionado à tabela. 2 já estavam nela.","playlist summary: "+status.Text);
            Require(ImportList(Playlist("4","4"),ListImportChoice.Replace)&&rows.Count==1&&course.Text=="Playlist","playlist did not replace the table");
            Require(mainTabs.SelectedIndex==0,"library not shown after importing");mainTabs.SelectedIndex=tab;
            ListImportDialog.Verify(this);
            _=DetectVideos();var dialog=detectDialog;_=DetectVideos();_=CaptureCourse();
            Require(dialog!=null&&detectDialog==dialog&&captureDialog==null,"a second window opened");
            dialog!.Close();Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            Require(detectDialog==null,"closed window still tracked");
            var place=root.Text;var links=paste.Text;
            paste.Text="Aula | https://example.com/colada.m3u8";ImportPaste();
            course.Text="Curso anterior";module.Text="Módulo anterior";editTitle.Text=editModule.Text=batchTitles.Text="Aula anterior";ClearTable();
            Require(rows.Count==0&&course.Text==""&&module.Text==""&&editTitle.Text==""&&editModule.Text==""&&batchTitles.Text==""&&paste.Text==""&&root.Text==place,"cleared table kept the course name");
            paste.Text="Nova | https://example.com/nova.m3u8";ClearTable();Require(paste.Text!="","links not imported yet were lost");paste.Text=links;
            AddDetected(Found("d"));
            Require(course.Text=="Vídeos de site.com"&&string.IsNullOrEmpty(module.Text),"previous course name used for new videos");
            var lists=Directory.CreateTempSubdirectory("studio-list-").FullName;
            try
            {
                var list=Path.Combine(lists,"lista.txt");File.WriteAllText(list,"https://example.com/a.m3u8\nhttps://example.com/b.m3u8");
                void Previous()=>SetManifest(new("Curso anterior","Módulo anterior",[new(1,"Antiga","https://example.com/antiga.m3u8")]));
                Previous();SetManifest(ReadList(list));
                Require(course.Text=="lista"&&string.IsNullOrEmpty(module.Text),"previous course name used for a new list: "+course.Text);
                Previous();course.Text="Nome digitado";SetManifest(ReadList(list));SetManifest(ReadList(list));
                Require(course.Text=="Nome digitado","typed course name lost: "+course.Text);
            }
            finally{Directory.Delete(lists,true);}
            foreach(var size in new[]{"normal","mínimo","tela baixa"})
            {
                dialog=new DetectDialog(InstalledVersion);
                if(size=="mínimo")(dialog.Width,dialog.Height)=(WindowResize.Design(dialog).Width,WindowResize.Design(dialog).Height);
                if(size=="tela baixa")WindowFocus.Fit(dialog,800,480);
                var (width,height)=(dialog.Width,dialog.Height);
                dialog.Show(this);
                if(size=="normal")WindowResize.Verify(dialog);
                dialog.List.Merge([new(1,"Aula de violão","hls","cdn.site.com",[1080,720],"00:12:30",false,false,0),new(2,"Transmissão","hls","site.com",[720],"",true,false,0),new(3,"Protegido","dash","site.com",[],"",false,true,0)]);
                foreach(var video in dialog.List.Videos)video.Marcado=true;
                Require(dialog.List.Marked.SequenceEqual([1,2])&&!dialog.CanAdd,"DRM video marked or add enabled without a page");
                for(var i=0;i<10;i++){Avalonia.Threading.Dispatcher.UIThread.RunJobs();Thread.Sleep(20);}
                dialog.UpdateLayout();
                Require(Math.Abs(dialog.Bounds.Width-width)<=1&&Math.Abs(dialog.Bounds.Height-height)<=1,$"wrong size: {dialog.Bounds}");
                foreach(var line in size=="tela baixa"?dialog.Lines[^1..]:dialog.Lines)
                {
                    var boxes=line.Select(c=>new Rect(c.TranslatePoint(new Point(),dialog)!.Value,c.Bounds.Size)).ToList();
                    Require(boxes.All(b=>Math.Abs(b.Top-boxes[0].Top)<1&&Math.Abs(b.Height-boxes[0].Height)<1&&b.Right<=dialog.Bounds.Width-19&&b.Bottom<=dialog.Bounds.Height-19),"misaligned or clipped controls: "+string.Join(" | ",boxes));
                }
                Require(dialog.Grid.Bounds.Height>=MediaDetection.MinimumList,$"list collapsed at {width}x{height}: {dialog.Grid.Bounds}");
                var video1=dialog.Grid.Columns.Single(c=>Equals(c.Header,"Vídeo"));
                Require(dialog.Grid.Columns.All(c=>c.ActualWidth<=video1.ActualWidth)&&dialog.Grid.Columns.Sum(c=>c.ActualWidth)<=dialog.Grid.Bounds.Width+1,"table columns: "+string.Join(" | ",dialog.Grid.Columns.Select(c=>$"{c.Header} {c.ActualWidth:0}")));
                var shots=Environment.GetEnvironmentVariable("COURSE_STUDIO_TEST_SCREENSHOTS");
                if(!string.IsNullOrWhiteSpace(shots))
                {
                    Directory.CreateDirectory(shots);
                    using var bitmap=new Avalonia.Media.Imaging.RenderTargetBitmap(new PixelSize((int)dialog.Bounds.Width,(int)dialog.Bounds.Height),new Vector(96,96));
                    bitmap.Render(dialog);bitmap.Save(Path.Combine(shots,$"linux-detect-{width:0}.png"));
                }
                // Colunas vizinhas alargadas e a do vídeo arrastada até o fim: o nome da aula continua legível.
                var widths=dialog.Grid.Columns.Select(c=>c.Width).ToList();
                foreach(var column in dialog.Grid.Columns.Where(c=>c.Width.IsStar))column.Width=new DataGridLength(column==video1?1:400);
                dialog.UpdateLayout();
                Require(video1.ActualWidth>=230,$"video name squeezed: {video1.ActualWidth}");
                for(var i=0;i<widths.Count;i++)dialog.Grid.Columns[i].Width=widths[i];
                dialog.UpdateLayout();
                void Click(Button button){button.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));Avalonia.Threading.Dispatcher.UIThread.RunJobs();dialog.UpdateLayout();}
                Require(Equals(dialog.Mark.Content,CourseTracks.UnmarkAllLabel),"all marked not shown");
                // Os módulos do curso aparecem antes das aulas; sem eles, a janela avisa em vez de inventar.
                Require(!dialog.Modules.IsVisible,"modules shown before the page is open");
                dialog.ShowModules();Require(dialog.Modules.Text==MediaDetection.NoModules,"missing modules warning: "+dialog.Modules.Text);
                var modules=Enumerable.Range(1,24).Select(i=>new CourseModule($"Assunto número {i}",i)).ToList();
                dialog.List.Follow(new("lista",Total:300){CourseModules=modules});dialog.ShowModules();
                for(var i=0;i<5;i++){Avalonia.Threading.Dispatcher.UIThread.RunJobs();dialog.UpdateLayout();}
                Require(dialog.Modules.IsVisible&&dialog.Modules.Text!.StartsWith("Módulos do curso (24, com 300 vídeos; passe o mouse para ver todos): Assunto número 1 (1 vídeo)",StringComparison.Ordinal)
                    &&(ToolTip.GetTip(dialog.Modules) as string)?.Split('\n').Length==24&&dialog.Modules.Bounds.Height is >10 and <60,"modules of the course: "+dialog.Modules.Text+dialog.Modules.Bounds);
                Require(dialog.Grid.Bounds.Height>=MediaDetection.MinimumList,$"list collapsed by the modules at {width}x{height}: {dialog.Grid.Bounds}");
                if(!string.IsNullOrWhiteSpace(shots))
                {
                    using var bitmap=new Avalonia.Media.Imaging.RenderTargetBitmap(new PixelSize((int)dialog.Bounds.Width,(int)dialog.Bounds.Height),new Vector(96,96));
                    bitmap.Render(dialog);bitmap.Save(Path.Combine(shots,$"linux-detect-modules-{width:0}.png"));
                }
                Click(dialog.Mark);Require(dialog.List.Marked.Count==0&&!dialog.RemoveMarked.IsEnabled,"unmark all");
                Click(dialog.Mark);Require(dialog.List.Marked.SequenceEqual([1,2]),"mark all");
                dialog.Module.Text=" Fundamentos ";Click(dialog.ApplyModule);
                Require(dialog.List.EditedModules.Count==2&&dialog.List.EditedModules.Values.All(m=>m=="Fundamentos")&&dialog.List.Videos[2].Modulo=="","module of the marked videos");
                var cell=dialog.Grid.GetVisualDescendants().OfType<TextBox>().First(b=>b.DataContext is DetectedVideo{Id:1});
                Require(cell.Text=="Fundamentos","module column: "+cell.Text);cell.Text="Outro";Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                Require(dialog.List.EditedModules[1]=="Outro","module typed in the row");
                Click(dialog.RemoveMarked);Require(dialog.List.Videos.Select(v=>v.Id).SequenceEqual([3])&&!dialog.Mark.IsEnabled,"remove marked");
                Click(dialog.Grid.GetVisualDescendants().OfType<Button>().First(b=>Equals(b.Content,"✕")&&b.IsEffectivelyVisible&&b.DataContext is DetectedVideo));
                Require(dialog.List.Videos.Count==0,"remove one row");
                // Terminar ou parar mantém a lista e mostra que acabou; fechar sem querer no meio da procura não apaga nada.
                foreach(var end in new CaptureEvent[]{new("pronto",2,2),new("parado",2)})
                {
                    var run=new DetectionRun();
                    dialog.Simulate(run,new CaptureEvent("midias"){Items=[new(11,"A","hls","s",[],"",false,false,0),new(12,"B","hls","s",[],"",false,false,0)]});
                    Require(dialog.Searching&&Equals(dialog.StopOrClose.Content,"Parar")&&!dialog.Start.IsEnabled,"detection in progress not shown");
                    if(end.Kind=="parado"){Click(dialog.StopOrClose);Require(dialog.IsVisible&&run.StopRequested&&!run.Token.IsCancellationRequested,"stop discarded the detection");}
                    dialog.Simulate(run,end);dialog.UpdateLayout();
                    Click(dialog.StopOrClose);Require(dialog.IsVisible&&!run.Token.IsCancellationRequested,"double click on stop discarded the videos");
                    Require(dialog.List.Videos.Count==2&&dialog.CanAdd&&!dialog.Searching,"videos lost when the detection ends: "+end.Kind);
                    Require(Equals(dialog.StopOrClose.Content,"Fechar")&&Equals(dialog.Start.Content,MediaDetection.AgainLabel)&&dialog.Start.IsEnabled&&!dialog.Start.IsDefault,"detection can restart by accident: "+end.Kind);
                    var boxes=dialog.Lines[^1].Concat(size=="tela baixa"?[]:dialog.Lines[0]).Select(c=>new Rect(c.TranslatePoint(new Point(),dialog)!.Value,c.Bounds.Size)).ToList();
                    Require(boxes.All(b=>b.Right<=dialog.Bounds.Width-19&&b.Bottom<=dialog.Bounds.Height-19),"clipped after the detection: "+string.Join(" | ",boxes));
                    if(!string.IsNullOrWhiteSpace(shots)&&end.Kind=="parado")
                    {
                        using var bitmap=new Avalonia.Media.Imaging.RenderTargetBitmap(new PixelSize((int)dialog.Bounds.Width*2,(int)dialog.Bounds.Height*2),new Vector(192,192));
                        bitmap.Render(dialog);bitmap.Save(Path.Combine(shots,$"linux-detect-stopped-{width:0}.png"));
                    }
                    dialog.EndSimulation();dialog.List.Clear();
                }
                // O site parou de entregar os vídeos: a janela diz por quê e deixa continuar, sem perder a lista.
                var halted=new DetectionRun();
                void Settle(){for(var i=0;i<4;i++){Avalonia.Threading.Dispatcher.UIThread.RunJobs();dialog.UpdateLayout();}}
                Require(!dialog.Notice.IsVisible,"notice without a reason");
                dialog.Simulate(halted,new CaptureEvent("midias"){Items=[new(11,"A","hls","s",[],"",false,false,0)]},new("pausa"){Reason="pagina",PageMessage="Não foi possível carregar o vídeo. Tente recarregar.",Seconds=120,Left=319});Settle();
                Require(dialog.Notice.IsVisible&&dialog.NoticeText!.StartsWith("Detecção em pausa. A página parou de carregar os vídeos",StringComparison.Ordinal)&&!dialog.Searching&&Equals(dialog.Resume.Content,MediaDetection.RetryNowLabel)&&Equals(dialog.StopOrClose.Content,"Parar"),"paused detection not explained: "+dialog.NoticeText);
                if(!string.IsNullOrWhiteSpace(shots))
                {
                    using var bitmap=new Avalonia.Media.Imaging.RenderTargetBitmap(new PixelSize((int)dialog.Bounds.Width*2,(int)dialog.Bounds.Height*2),new Vector(192,192));
                    bitmap.Render(dialog);bitmap.Save(Path.Combine(shots,$"linux-detect-paused-{width:0}.png"));
                }
                dialog.Simulate(halted,new CaptureEvent("retomada"){Left=319});Settle();
                Require(!dialog.Notice.IsVisible&&dialog.Searching,"notice kept after the pause");
                dialog.Simulate(halted,new CaptureEvent("interrompido",1){Reason="login",Left=319});Settle();
                Require(dialog.Notice.IsVisible&&dialog.Resume.IsVisible&&Equals(dialog.StopOrClose.Content,"Fechar")&&dialog.CanAdd,"interrupted detection not explained");
                Require(dialog.Grid.Bounds.Height>=MediaDetection.MinimumList-1,$"list collapsed by the notice at {width}x{height}: {dialog.Grid.Bounds}");
                Click(dialog.Resume);
                Require(!dialog.Notice.IsVisible&&dialog.Searching&&dialog.List.Videos.Count==1&&Equals(dialog.StopOrClose.Content,"Parar"),"interrupted detection did not continue from where it was");
                dialog.EndSimulation();dialog.List.Clear();
                dialog.Close();
            }
        }
        finally
        {
            course.Text=oldCourse;module.Text=oldModule;rows.Clear();foreach(var row in before)rows.Add(row);
            (localLibraryLoaded,lastLocalFolder)=(local,folder);Refresh();
        }
        Console.WriteLine("PASS: detected videos are added to the end of the table");
        VerifyDetectTable();
    }
    /// <summary>Sem lista o botão some; com lista ele abre a prévia, e importar leva as aulas para a tabela.</summary>
    private void VerifyReceivedLists()
    {
        if(mainTabs!.Items.OfType<TabItem>().Any(t=>t.Header as string=="Extensão"))throw new InvalidOperationException("Extension tab is back.");
        if(receivedLists!.IsVisible)throw new InvalidOperationException("Received lists button visible without lists.");
        ShowReceivedLists(2);
        if(!receivedLists.IsVisible||receivedLists.Content as string!="Ver listas recebidas (2)")throw new InvalidOperationException("Received lists button missing.");
        var before=rows.Select(r=>r.Lesson).ToList();var (savedCourse,savedModule)=(course.Text,module.Text);
        foreach(var _ in new[]{1,2}) // abrir de novo reaproveita o painel
        {
            rows.Clear();
            var window=CreateInboxWindow();window.Show(this);WindowResize.Verify(window);
            ShowInbox(new CourseManifest("Lista recebida",null,[new Lesson(1,"Aula A","https://example.com/a.m3u8"),new Lesson(2,"Aula B","https://example.com/b.m3u8")]),null);
            window.UpdateLayout();
            if(inboxPreview.Bounds.Height<100||window.Background is not Avalonia.Media.ISolidColorBrush brush||brush.Color!=((Avalonia.Media.ISolidColorBrush)Background!).Color)throw new InvalidOperationException("Received lists window layout regression.");
            inboxAccept!.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            if(inboxWindow!=null||rows.Count!=2||course.Text!="Lista recebida")throw new InvalidOperationException("Received list import regression.");
        }
        ShowReceivedLists(0);
        SetManifest(new CourseManifest(string.IsNullOrWhiteSpace(savedCourse)?"Curso":savedCourse,string.IsNullOrWhiteSpace(savedModule)?null:savedModule,before));
        Console.WriteLine("PASS: received lists button, preview window and import");
    }
    private void VerifyAccents()
    {
        const string name="Programação é fácil: C# & UX/UI (1ª edição)";
        var typed=course.Text;
        mainTabs!.SelectedIndex=0;UpdateLayout();course.Text="";course.Focus();
        foreach(var letter in name)course.RaiseEvent(new TextInputEventArgs{RoutedEvent=TextInputEvent,Text=letter.ToString(),Source=course});
        if(course.Text!=name||CourseName()!=name)throw new InvalidOperationException("Course name lost accents: "+course.Text);
        course.Text=typed;
        Console.WriteLine("PASS: accents and symbols in the course name");
    }
    private void VerifyTabKeys()
    {
        var tabs=mainTabs!;var typed=course.Text;
        int Press(Key key,KeyModifiers modifiers=KeyModifiers.Control)
        {
            var source=(InputElement?)FocusManager?.GetFocusedElement()??this;
            source.RaiseEvent(new KeyEventArgs{RoutedEvent=KeyDownEvent,Key=key,KeyModifiers=modifiers,Source=source});
            UpdateLayout();return tabs.SelectedIndex;
        }
        tabs.SelectedIndex=0;UpdateLayout();course.Focus();
        foreach(var (key,expected) in new[]{(Key.NumPad4,3),(Key.NumPad1,0),(Key.D2,1),(Key.D5,1),(Key.D1,0),(Key.NumPad9,3),(Key.Tab,0),(Key.D7,0),(Key.D0,0)})
            if(Press(key)!=expected)throw new InvalidOperationException($"Tab shortcut regression: {key} -> {tabs.SelectedIndex}.");
        if(Press(Key.Tab,KeyModifiers.Control|KeyModifiers.Shift)!=3)throw new InvalidOperationException("Previous tab shortcut regression.");
        tabs.SelectedIndex=0;UpdateLayout();course.Focus();
        if(Press(Key.NumPad3,KeyModifiers.None)!=0||Press(Key.D3,KeyModifiers.Control|KeyModifiers.Alt)!=0||course.Text!=typed)throw new InvalidOperationException("Typing a number changed the tab.");
        // Sai do campo Curso pelo próprio atalho; as próximas verificações trocam de aba por código.
        if(Press(Key.D2)!=1)throw new InvalidOperationException("Tab shortcut from a text field regression.");
        Console.WriteLine("PASS: browser-style tab shortcuts");
    }
    /// <summary>Janela de captura inteira em telas baixas e o Studio de volta, no estado em que estava, quando ela fecha.</summary>
    private void VerifyCaptureDialog()
    {
        var theme=Application.Current!.RequestedThemeVariant;
        void Pump(){for(var i=0;i<5;i++){Avalonia.Threading.Dispatcher.UIThread.RunJobs();Thread.Sleep(10);}}
        try
        {
            foreach(var variant in new[]{ThemeVariant.Light,ThemeVariant.Dark})
            {
                Application.Current.RequestedThemeVariant=variant;
                var dialog=new CaptureDialog(InstalledVersion,true,Path.GetTempPath(),false);
                dialog.Show(this);dialog.UpdateLayout();
                try{WindowResize.Verify(dialog);dialog.VerifyLayout(variant.ToString());dialog.ShowPartial(StoppedCapture("a","b") with{Captured=638});dialog.VerifyLayout(variant.ToString());}finally{dialog.Close();}
            }
            foreach(var small in new Window[]{new CaptureDialog(InstalledVersion,true,"",false),new TracksDialog(InstalledVersion,Path.GetTempPath(),[],Path.Combine(Path.GetTempPath(),"studio-no-catalog.json"))})
            {
                WindowFocus.Fit(small,800,540);
                if(small.Height>540||small.MinHeight>540||small.Width>800||small.MinWidth>800)throw new InvalidOperationException($"Dialog larger than a low screen: {small.Title} {small.Width}x{small.Height}");
            }
            WindowFocus.Track(this);
            var state=WindowState;
            foreach(var afterwards in new[]{WindowState.Maximized,WindowState.Normal})
            {
                WindowState=afterwards;Pump();
                _=CaptureCourse();var capture=captureDialog!;Pump();
                WindowState=WindowState.Minimized;Pump();
                capture.Close();Pump();
                if(captureDialog!=null||WindowState!=afterwards||Topmost||!IsVisible)throw new InvalidOperationException($"Studio not restored after a capture: {WindowState} (expected {afterwards}).");
            }
            WindowState=state;Pump();
            VerifyStoppedCapture(Pump);
        }
        finally{Application.Current.RequestedThemeVariant=theme;}
        Console.WriteLine("PASS: capture dialog fits low screens and returns the Studio to its previous state");
    }
    private static CaptureResult StoppedCapture(params string[] names)=>new(new("Curso parado",null,names.Select((n,i)=>new Lesson(i+1,n,$"https://site.com/{n}.m3u8")).ToList()),names.Length,638,[],null){Stopped=true};
    /// <summary>Parar a captura no meio não perde o que já foi capturado: entra na tabela quando a pessoa pede, e só aí.</summary>
    private void VerifyStoppedCapture(Action pump)
    {
        void Require(bool ok,string message){if(!ok)throw new InvalidOperationException("Stopped capture: "+message);}
        var (oldCourse,oldModule,oldRoot,oldDirect,before,local,folder)=(course.Text,module.Text,root.Text,direct.IsChecked,rows.ToList(),localLibraryLoaded,lastLocalFolder);
        var temp=Directory.CreateTempSubdirectory("studio-stopped-").FullName;var tab=mainTabs!.SelectedIndex;
        try
        {
            root.Text=temp;direct.IsChecked=true;rows.Clear();
            CaptureDialog Stop(params string[] names){_=CaptureCourse();pump();captureDialog!.ShowPartial(StoppedCapture(names));return captureDialog;}
            Stop("a","b").Close();pump();
            Require(rows.Count==0,"closing the window changed the table");
            Stop("a","b").AddPartial();pump();
            Require(rows.Select(r=>(r.Order,r.Title)).SequenceEqual([(1,"a"),(2,"b")])&&course.Text=="Curso parado","captured lessons not added to the table");
            Require(status.Text!.StartsWith("Captura parada antes do fim: 2 de 638 ",StringComparison.Ordinal)&&File.Exists(Path.Combine(temp,"Curso parado.json")),"summary: "+status.Text);
            Stop("b","c").AddPartial();pump();
            var ask=OwnedWindows.OfType<ListImportDialog>().Single();
            Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(ask).OfType<Button>().Single(b=>b.Content as string==ListImport.AddLabel).RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));pump();
            Require(rows.Select(r=>(r.Order,r.Title)).SequenceEqual([(1,"a"),(2,"b"),(3,"c")]),"captured lessons replaced the table");
        }
        finally
        {
            root.Text=oldRoot;direct.IsChecked=oldDirect;course.Text=oldCourse;module.Text=oldModule;rows.Clear();foreach(var row in before)rows.Add(row);
            (localLibraryLoaded,lastLocalFolder)=(local,folder);Refresh();mainTabs.SelectedIndex=tab;
            Directory.Delete(temp,true);
        }
        Console.WriteLine("PASS: a stopped capture offers the lessons already captured");
    }
    /// <summary>O motivo de cada falha conhecida aparece inteiro na coluna Situação, e o aviso sob o cursor traz a explicação completa.</summary>
    private void VerifyFailureColumn()
    {
        var tab=mainTabs!.SelectedIndex;var before=rows.Select(r=>r.Lesson).ToList();var (name,part)=(course.Text,module.Text);
        void Pump(){UpdateLayout();Avalonia.Threading.Dispatcher.UIThread.RunJobs();UpdateLayout();}
        try
        {
            WindowResize.Resize(this,1280,850);mainTabs.SelectedIndex=0;SetLibraryView("expanded");
            var known=DownloadFailures.KnownStatuses().ToArray();
            SetManifest(new("Falhas",null,[new(1,"Aula A","https://example.com/a.mp4")]));Pump();
            if(statusColumn!.ActualWidth!=FailureReport.ColumnWidth)throw new InvalidOperationException($"Status column wide without failures: {statusColumn.ActualWidth}.");
            // A pausa do YouTube chega pela telemetria e cabe na coluna estreita.
            var pause=YouTubePace.PauseStatus(new DateTime(2027,1,1,20,48,0));
            rows[0].Telemetry(DownloadTelemetry.Paused(pause));
            if(rows[0].State!=pause||statusColumn.ActualWidth!=FailureReport.ColumnWidth)throw new InvalidOperationException("YouTube pause not shown in the table.");
            foreach(var failure in known.Prepend(pause))
            {
                rows[0].Update(failure);Refresh();Pump();
                var cell=list.GetVisualDescendants().OfType<Border>().Single(b=>b.IsEffectivelyVisible&&b.DataContext==rows[0]&&ToolTip.GetTip(b) is TextBlock{MaxWidth:480});
                var label=(TextBlock)cell.Child!;
                var full=new TextBlock{Text=label.Text,FontFamily=label.FontFamily,FontSize=label.FontSize};full.Measure(Size.Infinity);
                if(label.Text!=FailureReport.Short(failure)||full.DesiredSize.Width>label.Bounds.Width+0.5)throw new InvalidOperationException((failure==pause?"YouTube pause cut in the table: ":"Failure reason cut in the table: ")+$"{label.Text} needs {full.DesiredSize.Width:0} of {label.Bounds.Width:0}.");
                if(((TextBlock)ToolTip.GetTip(cell)!).Text!=failure)throw new InvalidOperationException("Failure details missing under the cursor.");
            }
            if(Environment.GetEnvironmentVariable("COURSE_STUDIO_TEST_SCREENSHOTS") is {Length:>0} shots)
            {
                SetManifest(new("Falhas",null,known.Select((_,i)=>new Lesson(i+1,"Aula "+(i+1),$"https://example.com/{i}.mp4")).ToList()));
                for(var i=0;i<known.Length;i++)rows[i].Update(known[i]);
                Refresh();Pump();Directory.CreateDirectory(shots);
                using var bitmap=new Avalonia.Media.Imaging.RenderTargetBitmap(new PixelSize((int)Bounds.Width,(int)Bounds.Height),new Vector(96,96));
                bitmap.Render(this);bitmap.Save(Path.Combine(shots,"linux-falhas.png"));
            }
            foreach(var row in rows)row.Update("Aguardando");
            Refresh();Pump();
            if(statusColumn.ActualWidth!=FailureReport.ColumnWidth)throw new InvalidOperationException("Status column stayed wide after the failures were cleared.");
        }
        finally
        {
            rows.Clear();foreach(var lesson in before)rows.Add(new(lesson,lesson.ArquivoLocal));
            course.Text=name;module.Text=part;SetLibraryView("normal");Refresh();mainTabs.SelectedIndex=tab;UpdateLayout();
        }
        Console.WriteLine("PASS: every known failure reason fits the table and is explained under the cursor");
    }
    /// <summary>Textos centralizados na linha, porcentagem dentro da coluna e velocidade/restante só enquanto baixa.</summary>
    private void VerifyProgressCells()
    {
        var tab=mainTabs!.SelectedIndex;var before=rows.Select(r=>r.Lesson).ToList();var (name,part)=(course.Text,module.Text);
        try
        {
            mainTabs.SelectedIndex=0;
            SetManifest(new("Progresso",null,[new(1,"Aula A","https://example.com/a.mp4"),new(2,"Aula B","https://example.com/b.mp4")]));
            rows[0].Telemetry(new DownloadTelemetry(42,1048576,TimeSpan.FromSeconds(10)));
            SetLibraryView("expanded");UpdateLayout();Avalonia.Threading.Dispatcher.UIThread.RunJobs();UpdateLayout();
            if(rows[0] is not {PercentText:"42%",Speed:"1,00 MiB/s" or "1.00 MiB/s",Remaining:"00:00:10"})throw new InvalidOperationException($"Download figures missing: {rows[0].PercentText} {rows[0].Speed} {rows[0].Remaining}");
            var cells=list.GetVisualDescendants().OfType<DataGridCell>().Where(c=>c.IsEffectivelyVisible&&c.DataContext is LessonRow).ToList();
            var bars=cells.SelectMany(c=>c.GetVisualDescendants().OfType<ProgressBar>()).OrderBy(b=>b.Value).ToList();
            if(bars.Count!=2||bars[0].Value!=0||bars[1].Value!=42)throw new InvalidOperationException("Progress column does not follow the download.");
            Refresh();SetLibraryView("normal");UpdateLayout();
            var (area,label)=(totalProgress.Bounds,totalProgressBox.Bounds);
            if(totalProgress.Value!=21||totalProgressText.Text!="21% · 0 de 2 vídeos concluídos"||label.Height<=0||label.Height>area.Height||Math.Abs(label.Center.X-area.Center.X)>1||Math.Abs(label.Center.Y-area.Center.Y)>1)
                throw new InvalidOperationException($"Overall progress without its figures: {totalProgressText.Text} {label} {area}");
            SetLibraryView("expanded");UpdateLayout();
            var texts=cells.SelectMany(c=>c.GetVisualDescendants().OfType<TextBlock>().Where(t=>t.IsEffectivelyVisible&&t.Bounds.Height>0&&!string.IsNullOrEmpty(t.Text)&&t.FindAncestorOfType<ProgressBar>()==null).Select(t=>(Cell:c,Text:t))).ToList();
            foreach(var (cell,text) in texts)
            {
                var middle=text.TranslatePoint(new Point(0,text.Bounds.Height/2),cell)!.Value.Y;
                if(Math.Abs(middle-cell.Bounds.Height/2)>1.5||text.Bounds.Height>cell.Bounds.Height)throw new InvalidOperationException($"Text not centered in the table: {text.Text} at {middle:0.#} of {cell.Bounds.Height:0.#}");
            }
            foreach(var expected in new[]{"42%","0%",rows[0].Speed,"00:00:10"})
                if(!texts.Any(t=>t.Text.Text==expected))throw new InvalidOperationException("Download figure not shown in the table: "+expected);
            // Desativada, a tabela recebe um véu claro do tema padrão: durante uma operação ela só pode ficar com os botões bloqueados em volta.
            var appTheme=Application.Current!.RequestedThemeVariant;
            try
            {
                foreach(var variant in new[]{ThemeVariant.Light,ThemeVariant.Dark})
                {
                    Application.Current.RequestedThemeVariant=variant;Busy(true);UpdateLayout();Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                    var surface=Avalonia.Media.Color.Parse(variant==ThemeVariant.Dark?"#1E293B":"#F2F4F7");
                    if(!list.IsEffectivelyEnabled||(list.Background as Avalonia.Media.ISolidColorBrush)?.Color!=surface)throw new InvalidOperationException($"Table without the theme colors while busy: {list.Background}");
                }
            }
            finally{Busy(false);Application.Current.RequestedThemeVariant=appTheme;}
            rows[0].Update("Concluído",100);
            if(rows[0].Speed!="—"||rows[0].Remaining!="—"||rows[0].PercentText!="100%")throw new InvalidOperationException("Speed kept after the download ended.");
        }
        finally{SetLibraryView("normal");SetManifest(new(name??"Curso",part,before));mainTabs.SelectedIndex=tab;UpdateLayout();}
        Console.WriteLine("PASS: progress, speed and remaining time shown and centered in the table");
    }
    private void VerifyExtraWindow()
    {
        var (savedRoot,savedDirect,savedRows,savedTitle)=(root.Text,direct.IsChecked,rows.Count,Title);
        var folder=Directory.CreateTempSubdirectory("studio-windows-").FullName;
        try
        {
            root.Text=Path.Combine(folder,"Curso A");direct.IsChecked=true;
            var second=OpenExtraWindow(this);second.Show();second.UpdateLayout();WindowResize.Verify(second);
            var third=second.Main.OpenExtraWindow(second);third.Show();
            if(second.windowNumber!=2||third.windowNumber!=3||third.primary!=this||extraWindows.Count!=2)throw new InvalidOperationException("Extra window numbering regression.");
            if(second.root.Text!=folder||second.direct.IsChecked==true||second.rows.Count!=0||second.mainTabs!.ItemCount!=3||Title!=savedTitle)throw new InvalidOperationException("Extra window initial state regression.");
            second.SetManifest(new CourseManifest("Curso B",null,[new Lesson(1,"Aula","https://example.com/z.mp4")]));
            if(rows.Count!=savedRows||third.rows.Count!=0)throw new InvalidOperationException("Extra windows share the lesson list.");
            var manifest=second.Snapshot();
            using(DestinationClaims.Claim(manifest,second.Root(),false))
            {
                using(DestinationClaims.Claim([Path.Combine(folder,"Curso A")])){}
                try{using var same=DestinationClaims.Claim(manifest,second.Root(),false);throw new InvalidOperationException("Same folder accepted twice.");}catch(FormatException){}
            }
            // Uma captura por janela, ao mesmo tempo; clicar de novo na mesma janela só traz a dela para a frente.
            _=CaptureCourse();_=second.CaptureCourse();
            var (mine,hers)=(captureDialog,second.captureDialog);_=second.CaptureCourse();
            if(mine==null||hers==null||mine==hers||hers.Owner!=null||second.captureDialog!=hers)throw new InvalidOperationException("Extra window does not have its own capture.");
            mine.Close();hers.Close();Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            if(captureDialog!=null||second.captureDialog!=null)throw new InvalidOperationException("Closed capture still tracked.");
            third.Close();second.operation=new();
            if(BusyExtraWindow!=second)throw new InvalidOperationException("Busy extra window not detected.");
            second.operation.Dispose();second.operation=null;second.Close();
            if(extraWindows.Count!=0||BusyExtraWindow!=null)throw new InvalidOperationException("Closed extra window still tracked.");
        }
        finally{root.Text=savedRoot;direct.IsChecked=savedDirect;Directory.Delete(folder,true);}
        Console.WriteLine("PASS: extra windows with independent lists, folders and folder reservation");
    }
    /// <summary>Minimizar o Studio não leva a captura junto, e fechar com trabalho em andamento não o interrompe.</summary>
    private void VerifyBackground()
    {
        static void Require(bool ok,string message){if(!ok)throw new InvalidOperationException("Background: "+message);}
        static void Pump(){for(var i=0;i<20;i++){Avalonia.Threading.Dispatcher.UIThread.RunJobs();Thread.Sleep(10);}}
        var (state,opened,notices)=(WindowState,0,new List<string>());
        OnFirstOpened(()=>opened++);
        Tray.Notify=notices.Add;
        try
        {
            WindowState=WindowState.Normal;
            _=CaptureCourse();_=DetectVideos();Pump();
            var capture=captureDialog!;
            Require(capture.Owner==null&&detectDialog==null,"capture still tied to the Studio window");
            WindowState=WindowState.Minimized;Pump();
            Require(capture.IsVisible&&capture.WindowState==WindowState.Normal,"capture minimized with the Studio");
            WindowState=WindowState.Normal;Pump();
            capture.WindowState=WindowState.Minimized;Pump();
            Require(WindowState==WindowState.Normal,"Studio minimized with the capture");
            capture.WindowState=WindowState.Normal;Pump();

            var work=operation=new();
            Tray.Available=()=>Task.FromResult(false);Close();Pump();
            Require(IsVisible&&!Tray.Active&&WindowState==WindowState.Minimized&&notices.Count==1,"Studio hidden on a system without tray icons");
            WindowState=WindowState.Normal;capture.WindowState=WindowState.Normal;Pump();
            Tray.Available=()=>Task.FromResult(true);Close();Pump();
            Require(!IsVisible&&!capture.IsVisible&&Tray.Active&&!work.IsCancellationRequested,"closing the window interrupted the work");
            Require(notices.Count==2&&notices[1]==BackgroundMode.Started(BackgroundWork.Download),"notice: "+string.Join(" | ",notices));
            ShowAgain();Pump();
            Require(IsVisible&&capture.IsVisible&&!Tray.Active&&WindowState==WindowState.Normal,"Studio did not come back from the background");
            Require(opened==1,"opening steps repeated when the window came back: "+opened);
            Close();Pump();capture.Close();Pump();
            Require(IsVisible&&!Tray.Active&&captureDialog==null,"Studio still hidden after the capture ended");

            var second=OpenExtraWindow(this);second.Show();second.operation=new();second.Close();Pump();
            Require(IsVisible&&!second.IsVisible&&extraWindows.Contains(second),"closing an extra window must hide only that window");
            second.operation.Dispose();second.operation=null;
            ShowAgain();Pump();Require(second.IsVisible,"extra window did not come back");
            second.Close();Pump();Require(extraWindows.Count==0,"idle extra window must close");
        }
        finally{operation?.Dispose();operation=null;captureDialog?.Close();tray?.Dispose();tray=null;WindowState=state;Pump();}
        Console.WriteLine("PASS: independent capture window and work kept in the background");
    }
    // Baixa e une um curso sintético: as aulas ficam em .aulas até a união e só elas são apagadas.
    private void VerifyUnitedDownloads()
    {
        static void Require(bool ok,string message){if(!ok)throw new InvalidOperationException("United downloads: "+message);}
        void Wait(Func<Task> action)
        {
            using var done=new CancellationTokenSource();
            var task=action();task.ContinueWith(_=>done.Cancel(),TaskScheduler.Default);
            if(!task.IsCompleted)Avalonia.Threading.Dispatcher.UIThread.MainLoop(done.Token);
            task.GetAwaiter().GetResult();
        }
        string executable;
        try{executable=ToolPaths.Resolve(null,"ffmpeg");}
        catch(IOException){Console.WriteLine("SKIP: united downloads need FFmpeg");return;}
        using var fixture=Task.Run(()=>UnitedDownloadsFixture.CreateAsync(executable)).GetAwaiter().GetResult();
        var (savedRoot,savedCourse,savedDirect,savedAuthorized)=(root.Text,course.Text,direct.IsChecked,authorized.IsChecked);
        // A verificação usa uma chave descartável: o histórico real do usuário não pode receber estes registros.
        var savedHistory=history;history=new(Path.Combine(fixture.Root,"history"));
        try
        {
            Require(!keepLessons.IsEnabled&&keepLessons.IsChecked==false,"option should start off and disabled.");
            root.Text=fixture.Root;direct.IsChecked=false;course.Text="";
            SetManifest(fixture.Manifest);ScanDestination();authorized.IsChecked=true;
            compilation.SelectedIndex=1;
            Require(keepLessons.IsEnabled,"option disabled with a single MP4.");
            Wait(StartDownloads);
            Require(status.Text==UnitedDownloads.PendingNotice&&File.Exists(fixture.Temporary(2))&&!File.Exists(fixture.Lesson(2))&&!Directory.Exists(Path.GetDirectoryName(fixture.United("x"))),"failed queue must keep the lessons and unite nothing: "+status.Text);
            fixture.LastAvailable=true;var before=fixture.Requests;
            Wait(StartDownloads);
            Require(File.Exists(fixture.United("001 - Um"))&&File.Exists(fixture.United("002 - Dois"))&&File.Exists(fixture.Lesson(1))&&!File.Exists(fixture.Lesson(2))&&!Directory.Exists(Path.GetDirectoryName(fixture.Temporary(2))),"only the union and the user's own video should remain: "+status.Text);
            Require(fixture.Requests>before&&rows[1].State==UnitedDownloads.UnitedStatus&&rows[1].LocalPath==null&&rows[0].LocalPath==fixture.Lesson(1),"row state after the union.");
            before=fixture.Requests;ScanDestination();
            Require(rows[2].State==UnitedDownloads.UnitedStatus&&youtube.Library!().Single().Path==fixture.Lesson(1),"scan after the union.");
            Wait(StartDownloads);
            Require(status.Text==UnitedDownloads.AlreadyUnited&&fixture.Requests==before,"united course downloaded again: "+status.Text);
            compilation.SelectedIndex=2;keepLessons.IsChecked=true;
            Wait(StartDownloads);
            Require(File.Exists(fixture.United("Curso - Curso completo"))&&Enumerable.Range(1,3).All(i=>File.Exists(fixture.Lesson(i))),"lessons should stay when asked: "+status.Text);
            // Outra lista na mesma pasta: número igual não é o mesmo vídeo, e o link já baixado com outro nome não baixa de novo.
            compilation.SelectedIndex=0;Directory.Delete(Path.GetDirectoryName(fixture.United("x"))!,true);
            SetManifest(fixture.Manifest with{Aulas=[new(1,"Vídeo novo",fixture.Manifest.Aulas[0].Url+"?novo"),new(2,"Outro título",fixture.Manifest.Aulas[2].Url)]});ScanDestination();authorized.IsChecked=true;
            Require(rows[0].State=="Aguardando"&&rows[1].State=="Local"&&rows[1].LocalPath==fixture.Lesson(3),"downloaded link not recognized: "+string.Join(" | ",rows.Select(r=>r.State)));
            Wait(StartDownloads);
            Require(File.Exists(Path.Combine(fixture.Course,"001 - Vídeo novo.mp4"))&&!File.Exists(Path.Combine(fixture.Course,"002 - Outro título.mp4"))&&status.Text!.Contains(ExistingVideos.SkippedNotice(1)),"only the missing video should be downloaded: "+status.Text);
        }
        finally
        {
            compilation.SelectedIndex=0;keepLessons.IsChecked=false;rows.Clear();history=savedHistory;
            (root.Text,course.Text,direct.IsChecked,authorized.IsChecked)=(savedRoot,savedCourse,savedDirect,savedAuthorized);
        }
        Console.WriteLine("PASS: single MP4 removes only the temporary lessons, resumes and is not downloaded again");
    }
    // Trocar a pasta não pode deixar aulas, nome do curso nem caixas marcadas da pasta anterior.
    private void VerifyFolderChange(string folder)
    {
        void Require(bool ok,string message){if(!ok)throw new InvalidOperationException($"Folder change: {message} [{course.Text}] [{status.Text}] [{string.Join(" | ",rows.Select(r=>r.Title+": "+r.State))}]");}
        void Video(string path){path=Path.Combine(folder,path);Directory.CreateDirectory(Path.GetDirectoryName(path)!);File.WriteAllText(path,"sintético");}
        void Go(string name){root.Text=Path.Combine(folder,name);ScanDestination(refreshLocal:true);}
        Video("Curso A/001 - Um.mp4");Video("Curso A/002 - Dois.mp4");Video("FastAPI/.compilados/Modulo 1.mp4");Video("Em módulos/Modulo 1/01 - Aula.mp4");
        Directory.CreateDirectory(Path.Combine(folder,"Vazia"));
        void Import(params string[] titles)
        {
            root.Text=Path.Combine(folder,"Curso A");direct.IsChecked=true;
            SetManifest(new CourseManifest("Curso A",null,titles.Select((t,i)=>new Lesson(i+1,t,$"https://example.com/{i}.m3u8")).ToList()));
            ScanDestination();authorized.IsChecked=true;
        }
        Import("Um","Dois");
        Require(rows.Count==2&&rows.All(r=>r.Percent==100),"downloaded course not recognized");
        ScanDestination();
        Require(rows.Count==2&&authorized.IsChecked==true,"same folder must change nothing");
        Go("FastAPI/.compilados");
        Require(rows.Count==1&&rows[0].Title=="Modulo 1"&&course.Text=="FastAPI"&&direct.IsChecked==true&&authorized.IsChecked==false,"previous course stayed");
        authorized.IsChecked=true;Go("Vazia");
        Require(rows.Count==0&&course.Text==""&&direct.IsChecked==false&&authorized.IsChecked==false,"empty folder shows the previous course");
        Go("Curso A");Require(rows.Count==2&&direct.IsChecked==true&&course.Text=="Curso A","videos not loaded when coming back");
        Go("Em módulos");Require(rows.Count==0&&direct.IsChecked==false,"subfolders loaded without asking");
        Import("Um","Dois","Três");Go("Vazia");
        Require(rows.Count==3&&course.Text=="Curso A"&&direct.IsChecked==true&&authorized.IsChecked==false,"list with a pending lesson must follow the new folder");
        // Verificar a pasta (sair de um campo já faz isso) não pode esconder por que o download não andou.
        Import("Um","Dois","Três");rows[2].Update(FailureReport.Status(new IOException("Motivo sintético.")),40);ScanDestination();
        Require(FailureReport.IsFailure(rows[2].State)&&rows[0].State=="Local","failure reason lost after checking the folder");
        Video("Curso A/003 - Três.mp4");ScanDestination();Require(rows[2].State=="Local","downloaded file still shown as a failure");
        File.Delete(Path.Combine(folder,"Curso A","003 - Três.mp4"));ScanDestination();
        string? notice=null;showNotice=(_,message)=>{notice=message;return Task.CompletedTask;};
        try{authorized.IsChecked=false;Require(StartDownloads().IsCompleted&&notice==AuthorizationMissing&&operation==null&&rows[2].State=="Aguardando","download without authorization not explained");}
        finally{showNotice=null;}
        // Pasta renomeada fora do Studio: o aviso pede a nova, e a tabela continua com links e módulos.
        Import("Um","Dois");foreach(var row in rows)row.Edit(row.Lesson with{Modulo="Módulo 1"});
        var renamed=Path.Combine(folder,"Curso renomeado");Directory.Move(Path.Combine(folder,"Curso A"),renamed);
        string? asked=null;string? answer=null;
        askMovedFolder=missing=>{asked=missing;return Task.FromResult(answer);};
        try
        {
            Require(BuildFromTracks().IsCompleted&&asked==Path.Combine(folder,"Curso A")&&status.Text==MovedFolder.Canceled&&rows.Count==2,"missing folder not explained");
            answer=renamed;
            Require(FindMovedFolder() is {IsCompleted:true,Result:true}&&Root()==renamed&&rows.Count==2&&rows.All(r=>r.Percent==100&&r.Url.Length>0&&r.Module=="Módulo 1")&&rows.All(r=>Available(r,renamed)),"table lost when the folder was renamed");
            asked=null;Require(FindMovedFolder().Result&&asked==null,"existing folder must not ask");
            root.Text=Path.Combine(folder,"Curso A");answer=Path.Combine(folder,"FastAPI/.compilados");
            Require(FindMovedFolder().Result&&rows.Count==1&&course.Text=="FastAPI","another course must replace the table");
        }
        finally{askMovedFolder=null;}
        rows.Clear();
        Console.WriteLine("PASS: changing folders leaves nothing from the previous course");
    }
    // Versão publicada com o Studio aberto: a faixa aparece inteira, some em Depois e volta na próxima versão.
    private void VerifyUpdateNotice()
    {
        ReleaseCheckResult Found(int major)=>new(ReleaseCheckState.Available,new(new Version(major,0,0),"",new Uri(ReleaseUpdater.ReleasesPage),"",1));
        void Press(string label)=>((DockPanel)updateNotice.Child!).Children.OfType<Button>().Single(b=>(string?)b.Content==label).RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        var (tabs,width,height)=(mainTabs!,Width,Height);var tab=tabs.SelectedIndex;
        try
        {
            Width=1000;Height=600;tabs.SelectedIndex=0;
            updateWatch.Record(Found(98),DateTimeOffset.UtcNow);ShowUpdateNotice();UpdateLayout();
            if(updateNotice.Bounds.Height is <30 or >90||updateNoticeText.Text?.Contains("98.0.0",StringComparison.Ordinal)!=true)throw new InvalidOperationException("Update notice not displayed: "+updateNotice.Bounds);
            var shots=Environment.GetEnvironmentVariable("COURSE_STUDIO_TEST_SCREENSHOTS");
            if(!string.IsNullOrWhiteSpace(shots))
            {
                Directory.CreateDirectory(shots);var visual=(Control)Content!;
                using var bitmap=new Avalonia.Media.Imaging.RenderTargetBitmap(new PixelSize((int)Math.Ceiling(visual.Bounds.Width),(int)Math.Ceiling(visual.Bounds.Height)),new Vector(96,96));
                bitmap.Render(visual);bitmap.Save(Path.Combine(shots,"linux-update-notice.png"));
            }
            Press(UpdateWatch.ShowLabel);
            if(tabs.SelectedIndex!=2)throw new InvalidOperationException("Update notice did not open the settings.");
            Press(UpdateWatch.LaterLabel);
            if(updateNotice.IsVisible)throw new InvalidOperationException("Dismissed update notice still visible.");
            updateWatch.Record(Found(99),DateTimeOffset.UtcNow);ShowUpdateNotice();
            if(!updateNotice.IsVisible)throw new InvalidOperationException("Newer version did not show the notice.");
        }
        finally
        {
            updateWatch.Record(new(ReleaseCheckState.NoCompatibleUpdate),DateTimeOffset.UtcNow);ShowUpdateNotice();
            Width=width;Height=height;tabs.SelectedIndex=tab;UpdateLayout();
        }
        Console.WriteLine("PASS: update notice for a version published while open");
    }
    internal void VerifyUi()
    {
        ToolPaths.Verify();
        if(Icon==null)throw new InvalidOperationException("Studio window icon missing.");
        Console.WriteLine("PASS: Studio window icon");
        VerifyUnitedDownloads();
        if(concurrency.SelectedItem as string!="2"||DownloadLimit()!=2)
            throw new InvalidOperationException("Default concurrency regression.");
        concurrency.SelectedItem="Ilimitado";
        if(concurrency.SelectedItem as string!="Ilimitado"||DownloadLimit()!=null)
            throw new InvalidOperationException("Unlimited concurrency regression.");
        concurrency.SelectedItem="16";
        if(DownloadLimit()!=16)throw new InvalidOperationException("Numeric concurrency regression.");
        concurrency.SelectedItem="Personalizado";customConcurrency.Value=5;if(DownloadLimit()!=5)throw new InvalidOperationException("Custom concurrency regression.");
        concurrency.SelectedItem="2";
        Console.WriteLine("PASS: Linux concurrency presets, unlimited queue and default limit");
        if((string?)showUrl.Content!="Mostrar URL"||(string?)urlColumn?.Header!="URL")
            throw new InvalidOperationException("Generic URL label regression.");
        SetManifest(new("Scroll fixture",null,Enumerable.Range(1,80).Select(i=>new Lesson(i,$"Aula {i}",$"https://example.com/{i}.mp4")).ToList()));
        SetLibraryView("expanded");UpdateLayout();
        list.ScrollIntoView(rows[^1],null);UpdateLayout();
        if(!list.GetVisualDescendants().OfType<Avalonia.Controls.Primitives.ScrollBar>().Any(b=>b.Orientation==Orientation.Vertical&&b.Maximum>0))
            throw new InvalidOperationException("Library vertical scroll regression.");
        rows.Clear();SetLibraryView("normal");
        Console.WriteLine("PASS: library vertical scrolling with 80 synthetic rows");
        var localTest=Directory.CreateTempSubdirectory("studio-local-detect-").FullName;
        try
        {
            File.WriteAllText(Path.Combine(localTest,"001 - Introdução.MP4"),"synthetic");
            File.WriteAllBytes(Path.Combine(localTest,"002 - Vazio.mp4"),[]);
            root.Text=localTest;course.Text="";direct.IsChecked=false;
            ScanDestination();
            if(rows.Count!=1||rows[0].Percent!=100||direct.IsChecked!=true||course.Text!=Path.GetFileName(localTest))
                throw new InvalidOperationException("Automatic local library discovery failed.");
            compilation.SelectedIndex=1;compilationQuality.SelectedIndex=1;
            if(OutputMode!=CompilationMode.PerModule||CompilationHeight!=720||!File.Exists(LocalVideo(Snapshot(true).Aulas.Single(),Root())))throw new InvalidOperationException("Compilation control regression.");
            var division=new ModulesDialog(Enumerable.Range(1,7).Select(i=>new Lesson(i,$"Vídeo {i}",$"https://example.com/{i}.mp4")).ToList(),"Módulo",1,1,false);
            division.Show(this);division.UseDivision(3);WindowResize.Verify(division);
            if(division.Result?.Select(a=>a.Modulo![^1]).SequenceEqual("1112233")!=true||!division.CanApply)throw new InvalidOperationException("Videos not divided between modules.");
            division.UseDivision(8);if(division.CanApply)throw new InvalidOperationException("More modules than videos accepted.");
            division.Close();
            var union=new ModulesDialog(Snapshot(true).Aulas,"Módulo",1,1,false,forUnion:true);
            union.Show(this);union.UpdateLayout();WindowResize.Verify(union);var blocked=!union.CanApply;union.UseAutomatic();
            if(!blocked||!union.CanApply||!union.CanFetch||union.Result is not [{Modulo:"Módulo 1"}])throw new InvalidOperationException("Union modules dialog failed.");
            union.Close();
            compilation.SelectedIndex=2;compilationQuality.SelectedIndex=0;
            if(OutputMode!=CompilationMode.WholeCourse||CompilationHeight!=1080)throw new InvalidOperationException("Compilation quality regression.");
            compilation.SelectedIndex=0;
            list.SelectedItems.Clear();list.SelectedItems.Add(rows[0]);RemoveSelected();ScanDestination();
            if(rows.Count!=0||!File.Exists(Path.Combine(localTest,"001 - Introdução.MP4")))throw new InvalidOperationException("Remove selected restored or deleted MP4.");
            ScanDestination(force:true);
            if(rows.Count!=1)throw new InvalidOperationException("Local library reload before clear failed.");
            ClearTable();ScanDestination();
            if(rows.Count!=0||!File.Exists(Path.Combine(localTest,"001 - Introdução.MP4")))throw new InvalidOperationException("Clear table restored rows or deleted MP4.");
            ScanDestination(force:true);
            if(rows.Count!=1)throw new InvalidOperationException("Load after clear table failed.");
            ClearTable();
            // Pasta raiz sem vídeos soltos: a escolha da pasta só pergunta; o pedido carrega todas as subpastas como módulos.
            var split=Path.Combine(localTest,"Curso em pastas");
            foreach(var name in new[]{"Modulo 0 - Introdução/01 - Boas-vindas","Modulo 1 - Back End/01 - API","Modulo 1 - Back End/02 - RBAC"})
            {var path=Path.Combine(split,name+".mp4");Directory.CreateDirectory(Path.GetDirectoryName(path)!);File.WriteAllText(path,name);}
            course.Text="Curso anterior";root.Text=split;direct.IsChecked=false;ScanDestination(refreshLocal:true);
            if(rows.Count!=0||LocalLibrary.SubfolderPrompt(Root(),course.Text,false)?.Contains("3 vídeos em 2 subpastas")!=true)throw new InvalidOperationException("Subfolder course not offered.");
            ScanDestination(force:true);ScanDestination();
            if(!rows.Select(r=>$"{r.Order} {r.Lesson.Modulo}/{r.Title}").SequenceEqual(["1 Modulo 0 - Introdução/Boas-vindas","2 Modulo 1 - Back End/API","3 Modulo 1 - Back End/RBAC"])||rows.Any(r=>r.Percent!=100)||course.Text!="Curso em pastas")
                throw new InvalidOperationException("Subfolder course not loaded as modules.");
            ClearTable();
            VerifyFolderChange(Path.Combine(localTest,"Troca de pasta"));
            suppressAutoDiscovery=false;
            rows.Clear();localLibraryLoaded=false;lastLocalFolder=null;course.Text="";
            root.Text=Path.Combine(localTest,"missing");direct.IsChecked=false;
        }
        finally{Directory.Delete(localTest,true);}
        Console.WriteLine("PASS: automatic MP4 discovery, output modes, quality, removal and clear table without file deletion");
        if(libraryTools is not StackPanel toolStack||toolStack.Children.Count!=2||toolStack.Margin.Top<10||showUrl.Margin.Right<12||showTelemetry.Margin.Right<12||focusLibrary.MinHeight<36||focusLibrary.CornerRadius.TopLeft<6)throw new InvalidOperationException("Library toolbar spacing/style regression.");
        if(paste.Height<180||list.VerticalScrollBarVisibility!=Avalonia.Controls.Primitives.ScrollBarVisibility.Visible)throw new InvalidOperationException("Import editor or scroll regression.");
        if(list.Columns.Count!=9||urlColumn?.IsVisible!=false||batchSettings?.IsExpanded!=false||courseSettings?.HorizontalContentAlignment!=HorizontalAlignment.Stretch)throw new InvalidOperationException("Library layout regression.");
        SetManifest(CourseManifest.FromText("Aula A | https://example.com/a.m3u8\nAula B | https://example.com/b.m3u8","Synthetic"));
        if(emptyLibrary.IsVisible||rows.Count!=2||Snapshot().Aulas[1].Ordem!=2)throw new InvalidOperationException("Importação da interface falhou.");
        string? FailureTip()=>counters.Children.OfType<Border>().Select(StudioCounters.Tip).SingleOrDefault(t=>t!=null);
        Refresh();var firstChip=counters.Children[0];
        if(FailureTip()!=null)throw new InvalidOperationException("Failure notice shown without failures.");
        rows[1].Update(FailureReport.Status(DownloadFailures.ForStatus(403,false)));Refresh();
        if(FailureTip()?.Contains("HTTP 403")!=true||counters.Children[0]!=firstChip)throw new InvalidOperationException("Failure notice missing in the download totals.");
        rows[1].Update("Aguardando");Refresh();
        if(FailureTip()!=null)throw new InvalidOperationException("Failure notice kept after the failure was cleared.");
        VerifyLessonOrder(UpdateLayout);
        if(removeDuplicateUrls.IsChecked!=true||!removeDuplicateUrls.IsVisible)throw new InvalidOperationException("Opção de remover links repetidos ausente.");
        var pasted=paste.Text;paste.Text="https://example.com/a.m3u8\nhttps://example.com/a.m3u8\nhttps://example.com/b.m3u8";ImportPaste();paste.Text=pasted;
        if(rows.Count!=2||!status.Text!.Contains("1 link repetido removido",StringComparison.Ordinal))throw new InvalidOperationException("Importação com link repetido falhou.");
        showUrl.IsChecked=true;if(urlColumn?.IsVisible!=true)throw new InvalidOperationException("URL toggle failed.");showUrl.IsChecked=false;
        list.SelectedItems.Add(rows[0]);list.SelectedItems.Add(rows[1]);if(list.SelectedItems.Count!=2)throw new InvalidOperationException("Library selection failed.");
        SetLibraryView("expanded");UpdateLayout();
        if(settingsScroll?.IsVisible!=false||libraryTableArea?.IsVisible!=true)throw new InvalidOperationException("Library expand regression.");
        SetLibraryView("hidden");UpdateLayout();
        if(libraryTableArea?.IsVisible!=false||libraryGrid?.RowDefinitions[2].Height.Value!=0||libraryGrid?.RowDefinitions[0].Height.IsAuto!=true||libraryGrid?.RowDefinitions[4].Height.IsStar!=true||settingsScroll?.IsVisible!=true)throw new InvalidOperationException("Library hide regression.");
        VerifyCompactSettings();
        SetLibraryView("expanded");UpdateLayout();
        if(libraryTableArea?.IsVisible!=true||libraryGrid?.RowDefinitions[2].Height.IsStar!=true||libraryGrid?.RowDefinitions[4].Height.Value!=0)throw new InvalidOperationException("Library expand from hidden regression.");
        SetLibraryView("normal");UpdateLayout();
        VerifyCompactSettings();
        if(list.SelectedItems.Count!=2||rows.Count!=2)throw new InvalidOperationException("Library view lost selection.");
        selectedOnly.IsChecked=true;
        var titlesFixture=Path.Combine(Path.GetTempPath(),"studio-titles-"+Guid.NewGuid()+".txt");
        try
        {
            File.WriteAllText(titlesFixture,"Novo A\nNovo B");
            ApplyBatchTitlesText(StudioHelp.ReadTextList(titlesFixture));
            if(rows[0].Title!="Novo A"||rows[1].Title!="Novo B")throw new InvalidOperationException("Automatic TXT titles regression.");
            File.WriteAllText(titlesFixture,"Quantidade incorreta");
            try{ApplyBatchTitlesText(StudioHelp.ReadTextList(titlesFixture));throw new InvalidOperationException("Mismatched title count accepted.");}
            catch(FormatException){}
            if(rows[0].Title!="Novo A"||rows[1].Title!="Novo B")throw new InvalidOperationException("Invalid TXT altered titles.");
            list.SelectedItems.Clear();list.SelectedItems.Add(rows[1]);batchTitles.Text="Manual B";
            if(batchCount.Text!="1 título para 1 vídeo selecionado. Pronto para aplicar.")throw new InvalidOperationException("Batch title count does not follow the selection: "+batchCount.Text);
            BatchTitles();
            if(rows[0].Title!="Novo A"||rows[1].Title!="Manual B")throw new InvalidOperationException("Manual selected title regression.");
        }
        finally{File.Delete(titlesFixture);}
        selectedOnly.IsChecked=false;
        if(batchCount.Text!="1 título para 2 vídeos na tabela. Falta 1 título.")throw new InvalidOperationException("Batch title count does not follow the selection: "+batchCount.Text);
        batchTitles.Text="";
        if(batchTitles.Watermark!=BatchEdit.TitlesExample)throw new InvalidOperationException("Batch titles without an example.");
        if(importBatchTitles?.Content as string!="Importar TXT"||distributeModules?.VerticalAlignment!=VerticalAlignment.Bottom)
            throw new InvalidOperationException("Batch action layout regression.");
        VerifyReceivedLists();
        ShowInbox(new CourseManifest("Inbox fixture",null,[new Lesson(1,"Aula","https://example.com/a.mp4")]),null);
        if(inboxPending?.Aulas.Count!=1||inboxPreview.ItemsSource==null||inboxAccept?.IsEnabled!=true||inboxRemove?.IsEnabled!=false)throw new InvalidOperationException("Inbox preview regression.");
        ShowInbox(null,null);
        Console.WriteLine("PASS: automatic TXT titles, selected manual titles, module action alignment and inbox preview");
        if(DownloadFormat!=OutputFormat.Mp4||downloadFormat.ItemCount!=6||Snapshot().Formato!=null)throw new InvalidOperationException("Default download format regression.");
        var savedRows=rows.Select(r=>r.Lesson).ToList();var savedCourse=course.Text;var savedModule=module.Text;
        SetManifest(new CourseManifest("Formato fixture",null,[new Lesson(1,"Podcast","https://example.com/a.mp3")]){Formato="mp3"});
        if(DownloadFormat!=OutputFormat.Mp3||Snapshot().Formato!="mp3"||!downloadFormat.IsVisible)throw new InvalidOperationException("Imported download format regression.");
        try{OutputFormats.EnsureCompatible(OutputFormat.Mp3,CompilationMode.WholeCourse,[]);throw new InvalidOperationException("Audio compilation allowed.");}catch(FormatException){}
        downloadFormat.SelectedIndex=0;
        SetManifest(new CourseManifest(savedCourse??"Curso",string.IsNullOrWhiteSpace(savedModule)?null:savedModule,savedRows));
        Console.WriteLine("PASS: download format selector, imported list format and audio compilation guard");
        rows[0].Update("Concluído",100);Refresh();
        if(totalProgress.Value!=50||totalProgressText.Text!="50% · 1 de 2 vídeos concluídos")throw new InvalidOperationException("Progresso geral incorreto.");
        if(Application.Current is { } app)app.RequestedThemeVariant=ThemeVariant.Light;
        var folder=Path.Combine(Path.GetTempPath(),"studio-native-"+Guid.NewGuid());
        try{using var input=new MemoryStream();using var output=new MemoryStream();var bytes=JsonSerializer.SerializeToUtf8Bytes(new{type="import",manifest=Snapshot()});input.Write(BitConverter.GetBytes(bytes.Length));input.Write(bytes);input.Position=0;NativeInbox.Run(input,output,folder);if(NativeInbox.Read(folder).Count!=1||NativeInbox.Count(folder)!=1)throw new InvalidOperationException("Native inbox failed.");}finally{if(Directory.Exists(folder))Directory.Delete(folder,true);}
        var histDir=Path.Combine(Path.GetTempPath(),"studio-history-"+Guid.NewGuid());
        try{Directory.CreateDirectory(histDir);var file=Path.Combine(histDir,"test.mp4");File.WriteAllText(file,"synthetic");var h=new DownloadHistory(histDir);if(!h.Save(file,"https://example.com/test.m3u8")||h.Read(file)!="https://example.com/test.m3u8")throw new InvalidOperationException("History failed.");File.AppendAllText(file,"changed");if(h.Read(file)!=null)throw new InvalidOperationException("Stale history.");}finally{if(Directory.Exists(histDir))Directory.Delete(histDir,true);}
        if(mainTabs!=null)
        {
            foreach(var variant in new[]{ThemeVariant.Light,ThemeVariant.Dark})
            {
                if(Application.Current is { } application)application.RequestedThemeVariant=variant;
                UpdateLayout();
                var expected=variant==ThemeVariant.Light?Avalonia.Media.Color.Parse("#E9EDF2"):Avalonia.Media.Color.Parse("#111827");
                if(Background is not Avalonia.Media.ISolidColorBrush background||background.Color!=expected)
                    throw new InvalidOperationException("Window palette regression.");
                foreach(var index in new[]{0,1,2,3})
                {
                    mainTabs.SelectedIndex=index;UpdateLayout();
                    var selected=(TabItem)mainTabs.SelectedItem!;
                    var pipe=selected.GetVisualDescendants().OfType<Border>().FirstOrDefault(x=>x.Name=="PART_SelectedPipe");
                    if(pipe==null||pipe.Opacity>0.01)throw new InvalidOperationException("Selected tab underline regression.");
                    if(selected.Background is not Avalonia.Media.ISolidColorBrush brush||brush.Color!=Avalonia.Media.Color.Parse("#1D4ED8"))throw new InvalidOperationException("Selected tab color regression.");
                    if(index==3)youtubeImportPanel!.VerifyUi(UpdateLayout);
                    if(index==0)
                    {
                        var screenshotFolder=Environment.GetEnvironmentVariable("COURSE_STUDIO_TEST_SCREENSHOTS");
                        if(!string.IsNullOrWhiteSpace(screenshotFolder))
                        {
                            Directory.CreateDirectory(screenshotFolder);
                            var visual=(Control)Content!;
                            using var bitmap=new Avalonia.Media.Imaging.RenderTargetBitmap(new PixelSize((int)Math.Ceiling(visual.Bounds.Width),(int)Math.Ceiling(visual.Bounds.Height)),new Vector(96,96));
                            bitmap.Render(visual);
                            bitmap.Save(Path.Combine(screenshotFolder,variant==ThemeVariant.Dark?"linux-dark-library.png":"linux-light-library.png"));
                        }
                    }
                }
            }
            VerifyAccents();
            VerifyTabKeys();
            mainTabs.SelectedIndex=0;UpdateLayout();
            VerifyCompactLayout("Biblioteca",libraryGrid!,libraryTableArea!,libraryFooter!,ResizeLibrarySettings,MinimumTableHeight);
            mainTabs.SelectedIndex=1;UpdateLayout();
            youtube.VerifyCompactWindow();
            UpdateLayout();
        }
        VerifyUpdateNotice();
        VerifySavedTable();
        VerifyTracks();VerifyDetect();
        VerifyCaptureDialog();
        VerifyProgressCells();
        VerifyFailureColumn();
        VerifyExtraWindow();
        VerifyBackground();
        Console.WriteLine("PASS: rounded selected tabs without underline in light/dark themes, spaced controls");
        youtube.VerifyPersistence();youtube.VerifyCleanupUi();youtube.VerifyPlaylistUi();youtube.VerifyUploadUi();
        Console.WriteLine("PASS: Avalonia UI import, progress, theme, encrypted persistence and upload states");
    }
}
