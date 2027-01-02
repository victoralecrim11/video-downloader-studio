using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Windows;
using CourseDownloader.Core;
using Microsoft.Win32;

namespace CourseDownloader.Desktop;

public sealed class LessonRow(Lesson lesson) : INotifyPropertyChanged
{
    // Keeps the type hint and captured headers that the grid does not show.
    private readonly Lesson source = lesson;
    private int order = lesson.Ordem;
    public int Ordem { get => order; set { order = value; PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Ordem))); } }
    public string Titulo { get; set; } = lesson.Titulo;
    public string Url { get; set; } = lesson.Url;
    public string? Duracao { get; set; } = lesson.Duracao;
    public string? Modulo { get; set; } = lesson.WithModule().Modulo;
    public string? LocalPath { get; set; }
    private double? percent;
    private double? speed;
    private TimeSpan? eta;
    public double PercentValue => percent ?? 0;
    public string PercentText => percent.HasValue ? $"{percent:0.#}%" : "—";
    public string SpeedText => FormatSpeed(speed);
    public string EtaText => eta.HasValue ? eta.Value.ToString(@"hh\:mm\:ss") : "—";
    public double? BytesPerSecond => speed;
    public TimeSpan? Eta => eta;
    public bool HasPercent => percent.HasValue;
    public static string FormatSpeed(double? value) => value is not { } b ? "—" :
        b >= 1048576 ? $"{b / 1048576:0.##} MB/s" : $"{b / 1024:0.##} KB/s";
    public void UpdateTelemetry(DownloadTelemetry sample)
    {
        if (sample.Percent.HasValue) percent = sample.Percent;
        if (sample.BytesPerSecond.HasValue) speed = sample.BytesPerSecond;
        if (sample.Eta.HasValue) eta = sample.Eta;
        NotifyTelemetry();
    }
    public void ResetTelemetry(bool completed = false)
    {
        percent = completed ? 100 : null; speed = null; eta = null; NotifyTelemetry();
    }
    private void NotifyTelemetry()
    {
        foreach (var name in new[] { nameof(PercentValue), nameof(PercentText), nameof(SpeedText), nameof(EtaText), nameof(HasPercent) })
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }
    private string status = "Na fila";
    public string Status { get => status; set { status = value; PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Status))); PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(ShortStatus))); NotifyTelemetry(); } }
    /// <summary>Texto da coluna Situação: numa falha, só o motivo; o texto inteiro fica no aviso sob o cursor.</summary>
    public string ShortStatus => FailureReport.Short(status);
    public event PropertyChangedEventHandler? PropertyChanged;
    public Lesson ToLesson() => source with { Ordem = Ordem, Titulo = Titulo, Url = Url, Duracao = Duracao, Modulo = Modulo, Nivel = null };
}
public partial class MainWindow : Window
{
    private readonly ObservableCollection<LessonRow> rows = [];
    private CancellationTokenSource? cancellation;
    private bool themeReady,scanningDestination,localLibraryLoaded;
    // Pasta cuja tabela foi limpa: a descoberta automática não repõe os vídeos até o usuário pedir.
    private string? clearedRoot;
    private string? localFolderLoaded;
    // Pasta da última verificação: a da caixa de autorização e a das aulas da tabela (nula quando a lista acabou de chegar).
    private string? authorizedRoot,tableRoot;
    private readonly bool verifyImport=Environment.GetCommandLineArgs().Contains("--verify-import",StringComparer.Ordinal);
    private DownloadHistory history = new();
    private int historyFailures;
    // Tabela guardada no perfil do usuário: volta ao reabrir, inclusive depois de atualizar. Só na janela principal.
    private SavedTableStore? tableStore;
    private bool tableUnreadable,closeWithoutTable;
    private readonly System.Windows.Threading.DispatcherTimer tableTimer=new(){Interval=TimeSpan.FromSeconds(1.5)};
    private static SavedTableStore OpenTableStore(string directory)=>new(Path.Combine(directory,SavedTableStore.FileName),
        plain=>System.Security.Cryptography.ProtectedData.Protect(plain,null,System.Security.Cryptography.DataProtectionScope.CurrentUser),
        data=>System.Security.Cryptography.ProtectedData.Unprotect(data,null,System.Security.Cryptography.DataProtectionScope.CurrentUser));
    private void ScheduleTableSave(){if(tableStore!=null&&!tableUnreadable&&!tableTimer.IsEnabled)tableTimer.Start();}
    private bool SaveTable()
    {
        tableTimer.Stop();
        if(tableStore==null||tableUnreadable)return true;
        return tableStore.Save(new(CourseName.Text,ModuleName.Text,OutputFormats.Id(SelectedFormat),localLibraryLoaded?localFolderLoaded:null,
            rows.Select(r=>new SavedRow(r.ToLesson(),r.LocalPath)).ToList()));
    }
    // Nome e módulo que chegaram com a tabela atual; iguais aos campos, não foram digitados para a próxima lista.
    private (string? Course,string? Module) tableNames;
    private CourseManifest NewList(CourseManifest list)=>TableCleanup.NewList(list,CourseName.Text,ModuleName.Text,tableNames,rows.Select(r=>r.ToLesson()));
    private SavedTable? RestoreTable()
    {
        if(tableStore==null)return null;
        var (state,table)=tableStore.Load();
        tableUnreadable=state==TableLoad.Unreadable;
        if(table==null)return null;
        rows.Clear();
        CourseName.Text=table.Curso;ModuleName.Text=table.Modulo??"";tableNames=(CourseName.Text,ModuleName.Text);
        DownloadFormat.SelectedIndex=Math.Max(0,Array.FindIndex(OutputFormats.All.ToArray(),f=>OutputFormats.Id(f)==table.Formato));
        foreach(var row in table.Rows)rows.Add(new(row.Lesson){LocalPath=row.LocalPath});
        localLibraryLoaded=table.LocalFolder!=null;localFolderLoaded=table.LocalFolder;clearedRoot=null;tableRoot=null;
        return table;
    }
    private readonly Dictionary<int, DownloadJobGate> gates = new();
    private StudioUpdate? availableUpdate;
    private StudioUpdate? downloadedUpdate;
    private string? downloadedUpdatePath;
    private PreparedUpdate? pendingInstall;
    private CancellationTokenSource? updateOperation;
    // Janela extra: lista, pasta, downloads, captura e fila do YouTube próprios. Atualizações, dependências e preferências são do Studio inteiro e ficam na principal.
    private readonly MainWindow? primary;
    private readonly int windowNumber=1;
    private readonly List<MainWindow> extraWindows=[];
    private MainWindow Main=>primary??this;
    private bool Working=>cancellation!=null||PublicationPanel.IsBusy||captureWindow?.IsRunning==true||detectWindow?.IsRunning==true||reading;
    // Segundo plano: o que continua quando a janela é fechada. Um ícone só para o Studio inteiro, cuidado pela principal.
    private BackgroundWork OwnWork=>(captureWindow?.IsRunning==true?BackgroundWork.Capture:0)|(detectWindow?.IsSearching==true?BackgroundWork.Detection:0)
        |(cancellation!=null?BackgroundWork.Download:0)|(PublicationPanel.IsUploading?BackgroundWork.Upload:0);
    private BackgroundWork StudioWork=>extraWindows.Aggregate(OwnWork,(all,w)=>all|w.OwnWork);
    private StudioTray? tray;
    private StudioTray Tray=>Main.tray??=new(()=>Main.StudioWork,()=>_=Main.Quit());
    private IEnumerable<Window> OwnWindows=>new Window?[]{detectWindow,captureWindow,this}.OfType<Window>();
    /// <summary>Fechar com trabalho em andamento manda para o segundo plano: a principal leva o Studio inteiro; a janela extra, só ela.</summary>
    private bool GoToBackground()
    {
        var windows=primary!=null?[this]:extraWindows.Append(this).ToList();
        if(pendingInstall!=null||App.SessionEnding||windows.Any(w=>w.reading)||windows.All(w=>w.OwnWork==BackgroundWork.None))return false;
        Tray.Send(windows.SelectMany(w=>w.OwnWindows).ToList());return true;
    }
    /// <summary>"Encerrar o Studio" no ícone: com trabalho em andamento, pergunta, para tudo e só então fecha.</summary>
    private async Task Quit()
    {
        Tray.Reopen();WindowFocus.BringToFront(this);
        if(StudioWork is var running&&running!=BackgroundWork.None)
        {
            if(MessageBox.Show(this,BackgroundMode.QuitQuestion(running)+"\n\n"+BackgroundMode.QuitConfirm+"?",BackgroundMode.QuitTitle,MessageBoxButton.YesNo,MessageBoxImage.Warning,MessageBoxResult.No)!=MessageBoxResult.Yes)return;
            Summary.Text=BackgroundMode.Quitting;
            foreach(var window in extraWindows.Append(this).ToList())
            {
                window.cancellation?.Cancel();window.captureWindow?.Abort();window.detectWindow?.Abort();window.PublicationPanel.CancelUpload();
            }
            for(var i=0;i<150&&StudioWork!=BackgroundWork.None;i++)await Task.Delay(200);
            if(StudioWork!=BackgroundWork.None){Summary.Text=BackgroundMode.QuitBlocked;return;}
        }
        Close();
    }
    internal void EndBackground(){tray?.Dispose();tray=null;}
    /// <summary>O programa foi aberto de novo: mostra este.</summary>
    internal void ShowAgain(){tray?.Reopen();WindowFocus.BringToFront(this);}
    /// <summary>A captura não tem mais dona, então não fecha sozinha com a janela que a abriu.</summary>
    private void CloseSiteWindows(){captureWindow?.Close();detectWindow?.Close();}
    private bool ExtraWindowBusy=>extraWindows.Any(w=>w.Working);
    private void NewWindowClick(object sender,RoutedEventArgs e)=>Try(()=>
    {
        var window=Main.OpenExtraWindow(this);window.Show();
        if(!verifyImport)window.PublicationPanel.InitializePersistence(window.windowNumber);
    });
    private MainWindow OpenExtraWindow(MainWindow source)
    {
        var window=new MainWindow(this,ExtraWindows.NextNumber(extraWindows.Select(w=>w.windowNumber)),source);
        extraWindows.Add(window);
        window.Closed+=(_,_)=>extraWindows.Remove(window);
        return window;
    }
    private void UpdateWindowTitle(){if(primary!=null)Title=ExtraWindows.Title(windowNumber,Destination.Text);}
    private Version InstalledVersion=>typeof(MainWindow).Assembly.GetName().Version??new Version(1,1,1);
    // Só há uma instalação do Studio: atualizações e dependências abrem na janela principal, venha o clique de onde vier.
    private void UpdatesOpenClick(object sender,RoutedEventArgs e)
    {
        Main.StudioTabs.SelectedItem=Main.SettingsTab;
        if(primary!=null)WindowFocus.BringToFront(Main);
    }
    private async void CheckUpdateClick(object sender,RoutedEventArgs e)=>await CheckUpdatesAsync();
    private readonly UpdateWatch updateWatch=new();
    /// <summary>Repete a consulta com o Studio aberto; não mexe em transferência nem em pacote já baixado.</summary>
    internal async Task WatchUpdatesAsync()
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
    private void ShowUpdateNotice()
    {
        var notice=updateWatch.Notice(InstalledVersion);
        UpdateNoticeText.Text=notice??"";
        UpdateNotice.Visibility=notice==null?Visibility.Collapsed:Visibility.Visible;
        foreach(var window in extraWindows.Prepend(this))window.UpdatesHeader.Content=updateWatch.HasUpdate?"Atualização disponível":"Atualizações";
    }
    private void DismissUpdateClick(object sender,RoutedEventArgs e){updateWatch.Dismiss();ShowUpdateNotice();}
    private async Task CheckUpdatesAsync(bool background=false)
    {
        if(updateOperation!=null)return;
        ReleaseUpdater.PruneAutomaticCache(InstalledVersion);
        var asset=ReleaseUpdater.CurrentAsset();
        if(asset==null){UpdateStatus.Text="Formato de instalação não reconhecido.";return;}
        updateOperation=new CancellationTokenSource(TimeSpan.FromSeconds(25));
        CheckUpdate.IsEnabled=DownloadUpdate.IsEnabled=InstallUpdate.IsEnabled=false;
        downloadedUpdate=null;downloadedUpdatePath=null;
        try
        {
            var result=await ReleaseUpdater.CheckAsync(InstalledVersion,asset,updateOperation.Token);
            updateWatch.Record(result,DateTimeOffset.UtcNow);
            ShowUpdateNotice();
            // Uma falha passageira em segundo plano não esconde a versão já encontrada.
            if(UpdateWatch.Failed(result.State)&&background&&updateWatch.HasUpdate)return;
            if(!UpdateWatch.Failed(result.State))availableUpdate=result.Update;
            UpdateStatus.Text=result.Message(InstalledVersion);
        }
        catch{updateWatch.Record(new(ReleaseCheckState.InvalidResponse),DateTimeOffset.UtcNow);UpdateStatus.Text="Não foi possível validar a consulta de atualizações. Nenhum pacote será baixado.";}
        finally{updateOperation.Dispose();updateOperation=null;CheckUpdate.IsEnabled=true;DownloadUpdate.IsEnabled=availableUpdate!=null;}
    }
    private async void DownloadUpdateClick(object sender,RoutedEventArgs e)
    {
        if(updateOperation!=null||availableUpdate==null)return;
        string? portableFolder=null;
        if(PortableUpdateInstaller.Supported(availableUpdate.AssetName))
        {
            var folder=new OpenFolderDialog{Title="Escolher destino da instalação portátil"};
            if(folder.ShowDialog(this)!=true||updateOperation!=null)return;
            portableFolder=folder.FolderName;
        }
        updateOperation=new CancellationTokenSource(TimeSpan.FromMinutes(10));
        CheckUpdate.IsEnabled=DownloadUpdate.IsEnabled=InstallUpdate.IsEnabled=false;CancelUpdate.IsEnabled=true;UpdateProgress.Value=0;
        downloadedUpdate=null;downloadedUpdatePath=null;
        try
        {
            UpdateStatus.Text="Baixando atualização oficial do GitHub...";
            var staged=await ReleaseUpdater.StageAsync(availableUpdate,portableFolder??ReleaseUpdater.AutomaticDownloadRoot(),new Progress<double>(v=>UpdateProgress.Value=v),updateOperation.Token);
            var file=staged.Path;
            downloadedUpdate=availableUpdate;downloadedUpdatePath=file;
            UpdateStatus.Text=(staged.Reused?"Pacote existente revalidado: ":"Pacote validado por SHA-256: ")+file+((UpdateInstaller.Supported(availableUpdate.AssetName)||PortableUpdateInstaller.Supported(availableUpdate.AssetName))?" . Clique em Instalar atualização para aplicar.":" . Este formato exige instalação manual; feche o Studio antes de substituir a pasta portátil.");
        }
        catch(OperationCanceledException){UpdateStatus.Text="Transferência cancelada.";}
        catch(Exception){UpdateStatus.Text="Não foi possível salvar ou validar o pacote. Confira espaço, rede e se o arquivo já existe.";}
        finally{updateOperation.Dispose();updateOperation=null;CheckUpdate.IsEnabled=true;DownloadUpdate.IsEnabled=availableUpdate!=null;CancelUpdate.IsEnabled=false;InstallUpdate.IsEnabled=downloadedUpdate!=null&&(UpdateInstaller.Supported(downloadedUpdate.AssetName)||PortableUpdateInstaller.Supported(downloadedUpdate.AssetName));}
    }
    private async void InstallUpdateClick(object sender,RoutedEventArgs e)
    {
        if(updateOperation!=null||downloadedUpdate==null||downloadedUpdatePath==null)return;
        if(ExtraWindowBusy){UpdateStatus.Text=ExtraWindows.CloseBlocked;return;}
        if(Working){UpdateStatus.Text="Finalize os downloads, as capturas e as operações do YouTube antes de atualizar.";return;}
        if(MessageBox.Show("O Studio será fechado para a instalação do EXE único. No ZIP, a nova versão será extraída em outra pasta ao lado do pacote baixado, sem fechar ou alterar a edição atual. A tabela da biblioteca fica guardada e volta quando o Studio reabrir. Continuar?","Instalar atualização",MessageBoxButton.YesNo,MessageBoxImage.Question)!=MessageBoxResult.Yes)return;
        updateOperation=new CancellationTokenSource(TimeSpan.FromMinutes(5));
        CheckUpdate.IsEnabled=DownloadUpdate.IsEnabled=InstallUpdate.IsEnabled=false;CancelUpdate.IsEnabled=true;
        PreparedUpdate? prepared=null;
        try{UpdateStatus.Text="Preparando e verificando novamente o pacote...";if(PortableUpdateInstaller.Supported(downloadedUpdate.AssetName))
            {
                var executable=await PortableUpdateInstaller.InstallAsync(downloadedUpdate,downloadedUpdatePath,updateOperation.Token);
                UpdateStatus.Text="Nova versão instalada em "+executable+" . Feche o Studio e abra o novo executável. A edição anterior permanece intacta.";
                downloadedUpdate=null;downloadedUpdatePath=null;return;
            }
            prepared=await UpdateInstaller.PrepareAsync(downloadedUpdate,downloadedUpdatePath,updateOperation.Token);}
        catch(OperationCanceledException){UpdateStatus.Text="Preparação cancelada.";}
        catch(Exception ex){UpdateStatus.Text="Não foi possível preparar a instalação: "+ex.Message;}
        finally{updateOperation.Dispose();updateOperation=null;CheckUpdate.IsEnabled=true;DownloadUpdate.IsEnabled=availableUpdate!=null;InstallUpdate.IsEnabled=downloadedUpdate!=null&&(UpdateInstaller.Supported(downloadedUpdate.AssetName)||PortableUpdateInstaller.Supported(downloadedUpdate.AssetName));CancelUpdate.IsEnabled=false;}
        if(prepared==null)return;
        using(prepared){pendingInstall=prepared;try{Close();}finally{pendingInstall=null;}}
    }
    private void CancelUpdateClick(object sender,RoutedEventArgs e)=>updateOperation?.Cancel();
    private void ExportLicenseNoticesClick(object sender,RoutedEventArgs e)
    {
        Try(() =>
        {
            using var source=LicenseNotices.Open();
            var dialog=new Microsoft.Win32.SaveFileDialog{Filter="ZIP|*.zip",FileName="THIRD-PARTY-NOTICES.zip",OverwritePrompt=true};
            if(dialog.ShowDialog(this)!=true)return;
            using var output=File.Create(dialog.FileName);
            source.CopyTo(output);
        });
    }
    private bool dependencyInstalling;
    private static bool DependencyAvailable(string name)
    {
        var variable=name=="ffmpeg.exe"?"COURSE_STUDIO_FFMPEG":name=="N_m3u8DL-RE.exe"?"COURSE_STUDIO_DOWNLOADER":name=="yt-dlp.exe"?"COURSE_STUDIO_YTDLP":"COURSE_STUDIO_FFPROBE";
        try{EnginePaths.ResolveTool(name,variable);return true;}catch(FileNotFoundException){return false;}
    }
    private bool RefreshDependencyButton()
    {
        var ready=DependencyInstaller.Missing(DependencyAvailable).Length==0;
        InstallDependencies.Content=ready?"Baixar novamente":"Instalar dependências";
        InstallDependencies.ToolTip=ready?DependencyInstaller.ReinstallTooltip:DependencyInstaller.Tooltip;
        return ready;
    }
    private bool ConfirmDependencyInstall(bool reinstall)
    {
        var dialog=new Window { Title="Confirmar instalação de dependências", Owner=this,
            WindowStartupLocation=WindowStartupLocation.CenterOwner, SizeToContent=SizeToContent.Height,
            Width=520, ShowInTaskbar=false };
        dialog.SetResourceReference(Window.BackgroundProperty,"StudioBackground");
        dialog.SetResourceReference(Window.ForegroundProperty,"StudioText");
        var panel=new System.Windows.Controls.StackPanel{Margin=new Thickness(20)};
        var heading=new System.Windows.Controls.TextBlock{Text=reinstall?"Baixar novamente as dependências?":"Instalar dependências ausentes?",FontSize=20,FontWeight=FontWeights.SemiBold,TextWrapping=TextWrapping.Wrap};
        panel.Children.Add(heading);
        panel.Children.Add(new System.Windows.Controls.TextBlock{Text=(reinstall?DependencyInstaller.ReinstallTooltip:DependencyInstaller.Tooltip)+"\n\nOs arquivos serão obtidos das fontes oficiais e verificados por SHA-256. Nenhuma instalação começa antes da confirmação.",TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,12,0,16)});
        var buttons=new System.Windows.Controls.WrapPanel{HorizontalAlignment=HorizontalAlignment.Right};
        var cancel=new System.Windows.Controls.Button{Content="Cancelar",IsCancel=true,IsDefault=true,MinHeight=40,MinWidth=112,Padding=new Thickness(16,8,16,8),Margin=new Thickness(0,0,10,0),ToolTip="Fecha a janela sem instalar dependências."};
        var install=new System.Windows.Controls.Button{Content="Confirmar instalação",MinHeight=40,MinWidth=170,Padding=new Thickness(16,8,16,8),Margin=new Thickness(0),FontWeight=FontWeights.SemiBold,ToolTip=DependencyInstaller.Tooltip};
        cancel.SetResourceReference(System.Windows.Controls.Control.BackgroundProperty,"StudioActionRed");
        install.SetResourceReference(System.Windows.Controls.Control.BackgroundProperty,"StudioActionGreen");
        foreach(var b in new[]{cancel,install})b.Foreground=System.Windows.Media.Brushes.White;
        install.Click+=(_,_)=>dialog.DialogResult=true;
        buttons.Children.Add(cancel);buttons.Children.Add(install);panel.Children.Add(buttons);
        dialog.Content=panel;WindowResize.EnableNotice(dialog);
        return dialog.ShowDialog()==true;
    }
    private async void InstallDependenciesClick(object sender,RoutedEventArgs e)
    {
        if(ExtraWindowBusy){DependencyStatus.Text=ExtraWindows.CloseBlocked;return;}
        if(dependencyInstalling||cancellation!=null||PublicationPanel.IsBusy||updateOperation!=null)return;
        var reinstall=RefreshDependencyButton();
        if(!ConfirmDependencyInstall(reinstall))return;
        dependencyInstalling=true;
        InstallDependencies.IsEnabled=false;
        InstallDependencies.Content="Instalando...";
        try
        {
            using var timeout=new CancellationTokenSource(TimeSpan.FromMinutes(30));
            await DependencyInstaller.InstallAsync(DependencyAvailable,new Progress<string>(s=>DependencyStatus.Text=s),timeout.Token,reinstall);
            RefreshDependencyButton();
            MessageBox.Show(this,"Todas as dependências necessárias foram encontradas. Você já pode iniciar downloads autorizados.","Instalação concluída",MessageBoxButton.OK,MessageBoxImage.Information);
        }
        catch(Exception ex){DependencyStatus.Text="Instalação não concluída: "+ex.Message;}
        finally{dependencyInstalling=false;InstallDependencies.IsEnabled=true;RefreshDependencyButton();}
    }
    private void OpenReleasesClick(object sender,RoutedEventArgs e)
    {
        try{Process.Start(new ProcessStartInfo(ReleaseUpdater.ReleasesPage){UseShellExecute=true});}catch{UpdateStatus.Text=ReleaseUpdater.ReleasesPage;}
    }
    public MainWindow():this(null,1,null){}
    private MainWindow(MainWindow? primary,int number,MainWindow? source)
    {
        this.primary=primary;windowNumber=number;
        InitializeComponent();
        WindowResize.Enable(this);
        HeaderVersion.Text="Versão "+InstalledVersion.ToString(3)+" • "+HeaderVersion.Text;
        SettingsVersion.Text="Versão instalada: "+InstalledVersion.ToString(3);
        RefreshDependencyButton();
        Activated+=(_,_)=>{if(!dependencyInstalling)RefreshDependencyButton();};
        LibraryLayout.SizeChanged+=(_,_)=>ResizeLibrarySettings();
        LibraryTools.SizeChanged+=(_,_)=>ResizeLibrarySettings();
        LibraryFooter.SizeChanged+=(_,_)=>ResizeLibrarySettings();
        LibraryViewControls.SizeChanged+=(_,_)=>ResizeLibrarySettings();
        LibraryFooterActions.SizeChanged+=(_,_)=>ResizeLibrarySettings();
        var saved=verifyImport||primary!=null?null:LibraryPreferences.Load();
        Destination.Text=saved?.Path??Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyVideos),"Cursos");
        DirectDestination.IsChecked=saved?.Direct??false;
        CourseName.Text=saved?.Course??"";
        RemoveDuplicateUrls.IsChecked=saved?.RemoveDuplicateUrls??true;
        KeepLessons.IsChecked=saved?.KeepLessons??false;KeepLessons.IsEnabled=SelectedCompilation!=CompilationMode.Separate;
        LessonGrid.ItemsSource = rows;
        DownloadFormat.ItemsSource = OutputFormats.Labels; DownloadFormat.SelectedIndex = 0;
        if(primary==null)
        {
            ThemeToggle.IsChecked = ThemePreferences.Load();
            ApplyTheme(ThemeToggle.IsChecked == true);
        }
        else SetUpExtraWindow(source??primary);
        YouTubeDownloadsTab.Content=new YouTubeImportPanel(this,manifest=>ImportReceived(this,manifest),PublicationPanel.DownloadPlaylistCatalog,()=>PublicationPanel.DownloadCatalogChannel,PublicationPanel.InspectOwnedPlaylist);
        PublicationPanel.Course = () => CourseName.Text;
        PublicationPanel.Library = GetUploadRows;
        PublicationPanel.LibraryPlace = () => (rows.Count, Destination.Text.Trim());
        if(primary==null&&!verifyImport)
        {
            tableStore=OpenTableStore(Path.GetDirectoryName(LibraryPreferences.DefaultPath)!);
            ModuleFolders.IsChecked=LibraryPreferences.UseModuleFolders(saved,RestoreTable());
        }
        tableTimer.Tick+=(_,_)=>{if(!SaveTable())Summary.Text=SavedTableStore.SaveFailed;};
        rows.CollectionChanged+=(_,_)=>ScheduleTableSave();
        DownloadFormat.SelectionChanged+=(_,_)=>ScheduleTableSave();
        ReceivedListsButton.ToolTip = ReceivedLists.Help;
        if (!verifyImport)
        {
            inboxTimer.Tick += (_, _) => ShowReceivedLists(NativeInbox.Count());
            Closed += (_, _) => inboxTimer.Stop();
            ShowReceivedLists(NativeInbox.Count()); inboxTimer.Start();
        }
        TabKeys.Enable(this, StudioTabs);
        SetUpLessonOrder();
        FileDrop.Enable(this, ReadDrop, files => Try(() => DropFiles(files)), ShowDropHint);
        themeReady = true;
        ScanExisting(loadWhenEmpty: saved!=null);
        if(tableUnreadable)Summary.Text=SavedTableStore.UnreadableNotice;
    }
    // Listas enviadas pela extensão ("Enviar ao Studio"): não têm aba; o botão da Biblioteca aparece quando chega uma.
    private readonly System.Windows.Threading.DispatcherTimer inboxTimer=new(){Interval=TimeSpan.FromSeconds(3)};
    private void ShowReceivedLists(int count)
    {
        var label = ReceivedLists.Label(count);
        ReceivedListsButton.Visibility = label == null ? Visibility.Collapsed : Visibility.Visible;
        if (label != null) ReceivedListsButton.Content = label;
    }
    private void ReceivedListsClick(object sender, RoutedEventArgs e) => Try(() =>
    {
        new InboxWindow(ImportReceived) { Owner = this }.ShowDialog();
        ShowReceivedLists(NativeInbox.Count());
    });
    private bool ImportReceived(Window owner, CourseManifest manifest)
    {
        if (cancellation != null) { MessageBox.Show(owner, "Aguarde o término dos downloads."); return false; }
        return ImportList(manifest, AskListImport(owner, manifest));
    }
    private ListImportChoice AskListImport(Window owner, CourseManifest manifest)
    {
        if (rows.Count == 0) return ListImportChoice.Replace;
        CommitTable();
        var dialog = new ListImportWindow(rows.Count, manifest.Aulas.Count, ListImport.ToAdd(rows.Select(r => r.ToLesson()).ToList(), manifest).Count) { Owner = owner };
        dialog.ShowDialog(); return dialog.Choice;
    }
    private bool ImportList(CourseManifest manifest, ListImportChoice choice, DateTimeOffset? expires = null)
    {
        if (choice == ListImportChoice.Cancel) return false;
        if (choice == ListImportChoice.Replace) LoadManifest(ListImport.WithoutRepeated(manifest));
        else
        {
            CommitTable();
            var lessons = ListImport.ToAdd(rows.Select(r => r.ToLesson()).ToList(), manifest);
            AppendLessons(lessons);
            Summary.Text = MediaDetection.Summary(lessons.Count, manifest.Aulas.Count - lessons.Count, expires);
        }
        StudioTabs.SelectedIndex = 0; return true;
    }
    private void CommitTable() { LessonGrid.CommitEdit(System.Windows.Controls.DataGridEditingUnit.Cell, true); LessonGrid.CommitEdit(System.Windows.Controls.DataGridEditingUnit.Row, true); }
    /// <summary>Entram no fim da tabela; o que já estava nela continua.</summary>
    private void AppendLessons(List<Lesson> lessons)
    {
        if (lessons.Count == 0) return;
        localLibraryLoaded = false; // a tabela agora tem o que baixar: trocar de pasta não pode esvaziá-la
        foreach (var lesson in lessons) rows.Add(new(lesson) { LocalPath = lesson.ArquivoLocal });
        FitColumns(); ScanExisting();
    }
    private void SetUpExtraWindow(MainWindow source)
    {
        WindowState=WindowState.Normal;
        StudioTabs.Items.Remove(SettingsTab);
        ShowTheme(primary!.ThemeToggle.IsChecked==true);UpdatesHeader.Content=primary.UpdatesHeader.Content;
        HeaderVersion.Text=ExtraWindows.Subtitle(windowNumber);
        Destination.Text=ExtraWindows.InitialRoot(source.Destination.Text,source.Direct);
        RemoveDuplicateUrls.IsChecked=source.RemoveDuplicateUrls.IsChecked;ModuleFolders.IsChecked=source.ModuleFolders.IsChecked;KeepLessons.IsChecked=source.KeepLessons.IsChecked;
        Concurrency.Text=source.Concurrency.Text;SpeedLimit.Text=source.SpeedLimit.Text;RetryCount.SelectedIndex=source.RetryCount.SelectedIndex;
        UpdateWindowTitle();
    }
    private void ThemeChanged(object sender, RoutedEventArgs e)
    {
        if (!themeReady) return;
        var dark = ThemeToggle.IsChecked == true;
        ApplyTheme(dark);
        ThemePreferences.Save(dark);
        // O tema é do aplicativo: o botão das outras janelas acompanha.
        foreach (var window in Main.extraWindows.Prepend(Main)) if (window != this) window.ShowTheme(dark);
    }
    private void ApplyTheme(bool dark)
    {
        ThemePreferences.Apply(dark);
        ShowTheme(dark);
    }
    private void ShowTheme(bool dark)
    {
        var ready = themeReady; themeReady = false;
        try { ThemeToggle.IsChecked = dark; } finally { themeReady = ready; }
        var label = dark ? "Tema claro" : "Tema escuro";
        ThemeToggle.Content = label;
        ThemeToggle.ToolTip = dark ? "Mudar para o tema claro" : "Mudar para o tema escuro";
        System.Windows.Automation.AutomationProperties.SetName(ThemeToggle, label);
    }
    private void LoadManifest(CourseManifest manifest)
    {
        localLibraryLoaded=false;localFolderLoaded=null;clearedRoot=null;tableRoot=null;tableUnreadable=false;
        rows.Clear();
        CourseName.Text = manifest.Curso;
        ModuleName.Text = manifest.Modulo ?? "";
        tableNames = (CourseName.Text, ModuleName.Text);
        if (manifest.Formato != null) DownloadFormat.SelectedIndex = OutputFormats.All.ToList().IndexOf(OutputFormats.Parse(manifest.Formato));
        if (manifest.PastaLocal is { } local)
        {
            // Vídeos já baixados: a pasta deles é a do curso.
            scanningDestination = true;
            try { Destination.Text = local; DirectDestination.IsChecked = true; } finally { scanningDestination = false; }
        }
        foreach (var lesson in manifest.Aulas) rows.Add(new(lesson) { LocalPath = lesson.ArquivoLocal });
        FitColumns();
        Summary.Text = $"{rows.Count} vídeo(s) importado(s){CourseManifestText.DuplicatesRemoved(manifest)}. Confira títulos e ordem.";
        ScanExisting();
    }
    private void FitColumns()
    {
        var (titleWeight, moduleWeight) = LibraryColumns.Weights(rows.Select(r => r.ToLesson()).ToList());
        TitleColumn.Width = new System.Windows.Controls.DataGridLength(titleWeight, System.Windows.Controls.DataGridLengthUnitType.Star);
        ModuleColumn.Width = new System.Windows.Controls.DataGridLength(moduleWeight, System.Windows.Controls.DataGridLengthUnitType.Star);
    }
    /// <summary>Preenche os módulos das aulas indicadas; nenhum arquivo muda de lugar.</summary>
    private void SetModules(IEnumerable<Lesson> lessons)
    {
        LessonGrid.CommitEdit(System.Windows.Controls.DataGridEditingUnit.Cell, true); LessonGrid.CommitEdit(System.Windows.Controls.DataGridEditingUnit.Row, true);
        var modules = lessons.ToDictionary(a => a.Ordem, a => a.Modulo);
        foreach (var row in rows.Where(r => modules.ContainsKey(r.Ordem))) row.Modulo = modules[row.Ordem];
        LessonGrid.Items.Refresh(); FitColumns(); ScheduleTableSave();
    }
    private CourseManifest Current(bool organize = false)
    {
        if (!LessonGrid.CommitEdit(System.Windows.Controls.DataGridEditingUnit.Cell, true) ||
            !LessonGrid.CommitEdit(System.Windows.Controls.DataGridEditingUnit.Row, true))
            throw new FormatException("Corrija a edição da tabela.");

        return CourseManifest.Validate(Snapshot(), organizeOnly: organize);
    }
    private List<LessonRow> SelectedRows() => LessonGrid.SelectedItems.OfType<LessonRow>()
        .Concat(LessonGrid.SelectedCells.Select(c => c.Item).OfType<LessonRow>()).Distinct().OrderBy(r => r.Ordem).ToList();
    // Clicar numa célula seleciona só a célula: SelectedItem fica nulo. Usa a linha da célula também.
    private LessonRow? FocusedRow() => LessonGrid.SelectedItem as LessonRow ?? SelectedRows().FirstOrDefault() ?? LessonGrid.CurrentItem as LessonRow;
    private void SelectionChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e) => UpdateSelectionLabel();
    private void CellsChanged(object sender, System.Windows.Controls.SelectedCellsChangedEventArgs e) => UpdateSelectionLabel();
    private void UpdateSelectionLabel()
    {
        if (LibraryLabel == null || LessonGrid == null) return;
        LibraryLabel.Text = $"Vídeos: {rows.Count} | Selecionados: {SelectedRows().Count} • Ctrl/Shift para selecionar • arraste pelo {LessonOrder.HandleText} para mudar a ordem";
    }
    private void SelectAllClick(object sender, RoutedEventArgs e) => LessonGrid.SelectAllCells();
    private CourseManifest BatchManifest()
    {
        var manifest = Current(organize: true);
        if (SelectedOnly.IsChecked != true) return manifest;
        var ids = SelectedRows().Select(r => r.Ordem).ToHashSet();
        if (ids.Count == 0) throw new FormatException("Selecione um ou mais vídeos na tabela.");
        return manifest with { Aulas = manifest.Aulas.Where(a => ids.Contains(a.Ordem)).ToList() };
    }

    private bool Direct => DirectDestination.IsChecked == true;
    private string Root() => ExistingVideos.NormalizeRoot(Destination.Text);
    private CourseManifest Snapshot() => new(CourseName.Text, ModuleName.Text, rows.Select(r => r.ToLesson()).ToList()) { Formato = OutputFormats.Id(SelectedFormat), SemSubpastas = ModuleFolders.IsChecked != true };
    private OutputFormat SelectedFormat => OutputFormats.All[Math.Max(0, DownloadFormat.SelectedIndex)];
    private string DownloadExtension => OutputFormats.Extension(SelectedFormat);

    private void BrowseClick(object sender, RoutedEventArgs e)
    {
        Try(() =>
        {
            var dialog = new OpenFolderDialog { Title = "Selecione a pasta de destino" };
            try { var current = Root(); if (Directory.Exists(current)) dialog.InitialDirectory = current; }
            catch (Exception ex) when (ex is FormatException or ArgumentException or IOException) { }
            if (dialog.ShowDialog(this) == true)
            {
                Destination.Text = dialog.FolderName;
                ScanExisting(loadWhenEmpty:true);
                OfferSubfolders();
            }
        });
    }
    /// <summary>Pasta raiz de um curso dividido em subpastas: pergunta antes de carregar tudo. Não mexe em aulas que ainda vão ser baixadas.</summary>
    private void OfferSubfolders()
    {
        if (cancellation != null || rows.Any(r => r.LocalPath == null)) return;
        var root = Root();
        if (LocalLibrary.SubfolderPrompt(root, CourseName.Text, Direct) is not { } prompt || MessageBox.Show(this, prompt, LocalLibrary.SubfolderTitle,
            MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes) return;
        LoadWholeFolder(root);
    }
    private void LoadWholeFolder(string root)
    {
        var loaded = LoadLocalRows(root, subfolders: true);
        ScanExisting();
        if (!loaded) Summary.Text = LocalLibrary.NoVideos;
    }
    private void DestinationChanged(object sender, RoutedEventArgs e) => ScanExisting(loadWhenEmpty: ReferenceEquals(sender, Destination));
    private void DestinationModeChanged(object sender, RoutedEventArgs e) => ScanExisting(loadWhenEmpty: true);
    private void ModuleFoldersChanged(object sender, RoutedEventArgs e) => ScanExisting();
    private void DestinationKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == System.Windows.Input.Key.Enter) { ScanExisting(loadWhenEmpty: true); e.Handled = true; Try(OfferSubfolders); }
    }
    private void LessonEditEnding(object sender, System.Windows.Controls.DataGridCellEditEndingEventArgs e)
    {
        if (e.EditAction == System.Windows.Controls.DataGridEditAction.Commit)
            Dispatcher.BeginInvoke(new Action(() => ScanExisting()), System.Windows.Threading.DispatcherPriority.Background);
    }
    private void ScanClick(object sender, RoutedEventArgs e) => Try(() =>
    {
        if (rows.Count > 0) Current(organize: true);
        ScanExisting(loadWhenEmpty: true);
    });

    private void ScanExisting(bool loadWhenEmpty = false) { ScanFiles(loadWhenEmpty); ShowCounters(); }
    private void ScanFiles(bool loadWhenEmpty)
    {
        if (!themeReady || cancellation != null || scanningDestination) return;
        scanningDestination=true;
        UpdateWindowTitle();
        try
        {
            var root = Root();
            SaveDestination();
            if(clearedRoot!=null&&!string.Equals(clearedRoot,root,StringComparison.OrdinalIgnoreCase))clearedRoot=null;
            if(authorizedRoot!=null&&!LocalLibrary.SameFolder(authorizedRoot,root))Authorized.IsChecked=false;
            authorizedRoot=root;PublicationPanel.LibraryFolderChanged(root);
            var left=LeaveCourse(root);
            if((loadWhenEmpty||left)&&!(rows.Count==0&&clearedRoot!=null)&&(rows.Count==0||localLibraryLoaded&&localFolderLoaded!=root))
            {
                if(localLibraryLoaded&&localFolderLoaded!=root&&Directory.Exists(root))rows.Clear();
                if(rows.Count==0&&!LoadLocalRows(root)&&left)Summary.Text=LocalLibrary.NoLooseVideos.Replace("Carregar MP4 da pasta","Carregar vídeos da pasta");
            }
            if(tableRoot==null||!localLibraryLoaded||Directory.Exists(root))tableRoot=root;
            var manifest = Snapshot();
            var folders = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { root };
            if (!string.IsNullOrWhiteSpace(manifest.Curso))
            {
                folders.Add(manifest.CourseDirectory(root, Direct));
                folders.Add(manifest.Destination(root, null, Direct));
                foreach (var lesson in manifest.Aulas) folders.Add(Path.GetDirectoryName(ExistingVideos.Locate(root, manifest, lesson, Direct, DownloadExtension))!);
            }
            if (!string.IsNullOrWhiteSpace(manifest.Curso)) LinkDownloaded(manifest, root, Direct, DownloadExtension);
            var owned = OwnedFiles();
            var united = string.IsNullOrWhiteSpace(manifest.Curso) ? [] : UnitedDownloads.FindAny(manifest, root, Direct);
            int files = folders.Sum(ExistingVideos.Count), exact = 0;
            foreach (var row in rows)
            {
                if (row.LocalPath != null)
                {
                    var present = LocalLibrary.IsInside(root, row.LocalPath) && ExistingVideos.IsUsable(row.LocalPath);
                    row.Status = present ? "Já existe (local)" : "Arquivo local ausente";
                    row.ResetTelemetry(completed: present);
                    if (present) exact++;
                    continue;
                }
                var match = string.IsNullOrWhiteSpace(manifest.Curso) ? null : ExistingVideos.Find(root, manifest, row.ToLesson(), Direct, DownloadExtension, owned);
                if (match?.Exact == true)
                {
                    exact++;
                    if (!DownloadStatus.IsCompleted(row.Status)) row.Status = "Já existe (ignorado)";
                    row.ResetTelemetry(completed: true);
                }
                else if (united.ContainsKey(row.Ordem)) { row.Status = UnitedDownloads.UnitedStatus; row.ResetTelemetry(completed: true); }
                else if (DownloadStatus.IsCompleted(row.Status) || row.Status.StartsWith("Já existe"))
                {
                    row.Status = "Na fila"; row.ResetTelemetry();
                }
            }
            files = Math.Max(files, rows.Count(r => r.LocalPath != null && LocalLibrary.IsInside(root, r.LocalPath) && ExistingVideos.IsUsable(r.LocalPath)));
            ExistingSummary.Text = $"MP4 encontrados: {files} | Já baixados da lista: {exact}";
            if (rows.Count > 0) RefreshMetrics();
            UpdateSelectionLabel();
            SaveDestination();ScheduleTableSave();
        }
        catch (Exception ex) when (ex is FormatException or ArgumentException or IOException or UnauthorizedAccessException or NotSupportedException)
        { ExistingSummary.Text = "Não foi possível verificar a pasta: " + ex.Message; }
        finally{scanningDestination=false;}
    }

    /// <summary>Liga cada aula ao arquivo que ela já tem na pasta com outro número ou nome, para não baixar de novo.</summary>
    private void LinkDownloaded(CourseManifest manifest, string root, bool direct, string extension)
    {
        var owned = OwnedFiles();
        var missing = rows.Where(r => !HasFile(r, root) && ExistingVideos.Find(root, manifest, r.ToLesson(), direct, extension, owned)?.Exact != true).ToList();
        var found = ExistingVideos.FindDownloaded(root, manifest, missing.Select(r => r.ToLesson()).ToList(), history.Read, direct, extension, owned);
        for (var i = 0; i < found.Length; i++) if (found[i] != null) missing[i].LocalPath = found[i];
    }
    /// <summary>Outra pasta com o curso anterior já baixado na tabela: tira as aulas, o nome e a opção de pasta dele. Os arquivos ficam onde estão.</summary>
    private bool LeaveCourse(string root)
    {
        if(!LocalLibrary.LeavesTable(tableRoot,root,localLibraryLoaded,rows.Select(r=>r.PercentValue>=100)))return false;
        localLibraryLoaded=true;
        if(!Directory.Exists(root))return false;
        rows.Clear();ModuleName.Text="";DirectDestination.IsChecked=false;
        if(!LocalLibrary.HasCourse(root,CourseName.Text))CourseName.Text="";
        return true;
    }
    private void SaveDestination()
    {
        if(!themeReady||verifyImport||primary!=null)return;
        try{LibraryPreferences.Save(new(Root(),Direct,CourseName.Text,RemoveDuplicates,ModuleFolders.IsChecked==true,KeepLessons.IsChecked==true));}catch(FormatException){}
    }
    private bool LoadLocalRows(string root, bool subfolders = false)
    {
        var discovery=LocalLibrary.Discover(root,CourseName.Text,Direct,subfolders);
        var folder=discovery.Folder;var videos=discovery.Videos;
        if(videos.Count==0)return false;
        // Outra pasta de curso carregada a pedido: o nome guardado é o do curso anterior.
        var otherCourse=discovery.Direct&&(subfolders||localFolderLoaded!=null)&&!LocalLibrary.SameFolder(localFolderLoaded,root);
        rows.Clear();localLibraryLoaded=true;localFolderLoaded=tableRoot=root;clearedRoot=null;
        foreach (var video in videos)
        {
            var row = new LessonRow(video.Lesson with { Url = history.Read(video.Path) ?? "" }) { LocalPath = video.Path, Status = "Já existe (local)" };
            row.ResetTelemetry(completed: true);
            rows.Add(row);
        }
        if (otherCourse || string.IsNullOrWhiteSpace(CourseName.Text))
            CourseName.Text = LocalLibrary.CourseName(folder);
        tableNames = (CourseName.Text, ModuleName.Text);
        if (discovery.Direct)
            DirectDestination.IsChecked = true;
        LessonGrid.Items.Refresh();
        Summary.Text = $"{LocalLibrary.Summary(rows.Select(r => r.ToLesson()))}: lista local carregada. Confira a ordem antes de organizar.";
        ShowCounters();
        return true;
    }
    private Func<string, string?>? askMovedFolder; // nas verificações, responde no lugar das janelas
    /// <summary>Pasta de destino que não existe mais: avisa e pede a nova. Falso quando a pessoa não escolhe.</summary>
    private bool FindMovedFolder()
    {
        var previous = Root();
        if (Directory.Exists(previous)) return true;
        if ((askMovedFolder ?? AskMovedFolder)(previous) is not { } current) { Summary.Text = MovedFolder.Canceled; return false; }
        if (MovedFolder.KeepsTable(previous, current, Snapshot(), rows.Select(r => r.LocalPath).ToList(), Direct, DownloadExtension))
        {
            // Só o nome da pasta mudou: a tabela continua, com links e módulos.
            foreach (var row in rows) row.LocalPath = MovedFolder.Relocate(previous, current, row.LocalPath);
            tableRoot = current;
            if (localLibraryLoaded) localFolderLoaded = current;
        }
        Destination.Text = current;
        ScanExisting(loadWhenEmpty: true);
        return true;
    }
    private string? AskMovedFolder(string previous)
    {
        if (MessageBox.Show(this, MovedFolder.Prompt(previous), MovedFolder.Title, MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.Yes) != MessageBoxResult.Yes) return null;
        var dialog = new OpenFolderDialog { Title = MovedFolder.PickTitle };
        if (MovedFolder.NearestParent(previous) is { } parent) dialog.InitialDirectory = parent;
        return dialog.ShowDialog(this) == true ? dialog.FolderName : null;
    }
    private void LoadFolderClick(object sender, RoutedEventArgs e) => Try(() =>
    {
        if (!FindMovedFolder()) return;
        var root = Root();
        if (rows.Count > 0 && MessageBox.Show(this, "Substituir a lista atual pelos vídeos da pasta e das subpastas? Nenhum arquivo será excluído.",
            "Carregar vídeos", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes) return;
        LoadWholeFolder(root);
    });
    private int OrganizeFiles(string root, CourseManifest manifest, List<Lesson> updated, bool keepLocalFolder)
    {
        // Mover para os módulos cria as subpastas, mesmo que os downloads estejam configurados para ficar soltos.
        if (!keepLocalFolder) manifest = manifest with { SemSubpastas = false };
        var byOrder = updated.ToDictionary(a => a.Ordem);
        var involved = rows.Where(r => byOrder.ContainsKey(r.Ordem)).ToList();
        var sources = involved.Where(r => r.LocalPath != null).ToDictionary(r => r.Ordem, r => r.LocalPath!);
        var previous = manifest.Aulas.ToDictionary(a => a.Ordem, a => sources.TryGetValue(a.Ordem, out var path) ? path :
            ExistingVideos.Locate(root, manifest, a, Direct));
        var known = previous.ToDictionary(p => p.Key, p => history.Read(p.Value));
        int count = LessonFileRenamer.Organize(root, manifest, updated, sources, Direct, keepLocalFolder);
        foreach (var row in involved)
        {
            var lesson = byOrder[row.Ordem];
            var from = previous[row.Ordem];
            var folder = keepLocalFolder ? Path.GetDirectoryName(from)! : manifest.Destination(root, lesson, Direct);
            var path = Path.Combine(folder, CourseManifest.FileStem(lesson) + ".mp4");
            if (!ExistingVideos.IsUsable(path)) continue;
            if (row.LocalPath != null) row.LocalPath = path;
            if (known[row.Ordem] is { } url && !string.Equals(from, path, StringComparison.OrdinalIgnoreCase)
                && !File.Exists(from))
            {
                if (history.Save(path, url)) history.Forget(from);
                else historyFailures++;
            }
        }
        return count;
    }

    private void AssociateClick(object sender, RoutedEventArgs e) => Try(() =>
    {
        var manifest = Current(organize: true);
        var root = Root();
        var owned = OwnedFiles();
        var matches = manifest.Aulas.Select(a => (Lesson: a, Match: ExistingVideos.Find(root, manifest, a, Direct, owned: owned)))
            .Where(x => x.Match is { Exact: false }).ToList();
        if (matches.Count == 0) { ScanExisting(); MessageBox.Show(this, "Nenhum vídeo com nome diferente e ordem única foi encontrado nas pastas previstas."); return; }
        var preview = string.Join("\n", matches.Take(12).Select(x => $"{x.Lesson.Ordem:D3}: {x.Lesson.Titulo} -> {x.Match!.Title}"));
        if (matches.Count > 12) preview += $"\n... e mais {matches.Count - 12}";
        if (MessageBox.Show(this, "Confirme que os arquivos pertencem aos mesmos vídeos da lista. Os títulos da lista serão atualizados; nenhum arquivo será movido.\n\n" + preview,
            "Associar vídeos existentes", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes) return;
        foreach (var pair in matches)
            rows.Single(r => r.Ordem == pair.Lesson.Ordem).Titulo = pair.Match!.Title;
        LessonGrid.Items.Refresh();
        ScanExisting();
    });
    private void ModulesClick(object sender, RoutedEventArgs e) => Try(() =>
    {
        var manifest = BatchManifest();
        var dialog = new ModulesWindow(manifest.Aulas) { Owner = this };
        if (dialog.ShowDialog() != true || dialog.Result == null) return;
        int moved = 0;
        if (dialog.MoveFiles)
        {
            var root = Root();
            if (MessageBox.Show(this, "Mover os MP4 correspondentes para as novas pastas de módulo, sem sobrescrever?\n" + root,
                "Organizar arquivos existentes", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes) return;
            moved = OrganizeFiles(root, manifest, dialog.Result, keepLocalFolder: false);
        }
        SetModules(dialog.Result);
        if (dialog.MoveFiles) ModuleFolders.IsChecked = true;
        ScanExisting();
        Summary.Text = $"{dialog.Result.Count} vídeos distribuídos; {moved} MP4 movidos. Confira os módulos antes de baixar.";
    });
    // Uma captura por janela do Studio; janelas diferentes capturam ao mesmo tempo.
    private CaptureWindow? captureWindow;
    private bool reading;
    private void CaptureClick(object sender, RoutedEventArgs e) => OpenCapture();
    private void OpenCapture(bool listOnly = false)
    {
        Try(() =>
        {
            if (cancellation != null) { MessageBox.Show(this, "Aguarde o término dos downloads."); return; }
            if (ShowOpenCapture()) return;
            // Janela não modal: o Studio continua livre (mover, redimensionar) enquanto o navegador captura.
            var dialog = captureWindow = new CaptureWindow(InstalledVersion, RemoveDuplicates, Destination.Text, Direct, rows.Count > 0, listOnly) { Studio = this };
            dialog.Closed += (_, _) => { captureWindow = null; StudioTray.Forget(dialog); WindowFocus.BringToFront(this); Try(() => ImportCapture(dialog)); };
            WindowFocus.ShowBeside(dialog, this);
        });
    }
    /// <summary>Já há uma captura ou uma detecção nesta janela: traz para a frente em vez de abrir outra.</summary>
    private bool ShowOpenCapture()
    {
        if (((Window?)captureWindow ?? detectWindow) is not { } open) return false;
        WindowFocus.BringToFront(open); return true;
    }
    private DetectWindow? detectWindow;
    private void DetectClick(object sender, RoutedEventArgs e) => Try(() =>
    {
        if (cancellation != null) { MessageBox.Show(this, "Aguarde o término dos downloads."); return; }
        if (ShowOpenCapture()) return;
        var dialog = detectWindow = new DetectWindow(InstalledVersion) { Studio = this };
        dialog.Closed += (_, _) => { detectWindow = null; StudioTray.Forget(dialog); WindowFocus.BringToFront(this); if (dialog.Result is { } result) Try(() => AddDetected(result)); };
        WindowFocus.ShowBeside(dialog, this);
    });
    /// <summary>Os vídeos entram no fim da tabela; o que já estava nela continua.</summary>
    private void AddDetected(CaptureResult result)
    {
        if (cancellation != null) { Summary.Text = "Vídeos descartados: há downloads em andamento. Detecte de novo quando terminarem."; return; }
        CommitTable();
        var found = result.Manifest.Aulas;
        var lessons = MediaDetection.NewLessons(rows.Select(r => r.ToLesson()).ToList(), found, result.NumberModules, result.CourseModules);
        if (rows.Count == 0) LoadManifest(NewList(result.Manifest with { Aulas = lessons }));
        else AppendLessons(lessons);
        Summary.Text = MediaDetection.Summary(lessons.Count, found.Count - lessons.Count, result.Expires, result.BestOnly);
    }
    private void TracksClick(object sender, RoutedEventArgs e) => Try(() =>
    {
        if (cancellation != null) { MessageBox.Show(this, "Aguarde o término dos downloads."); return; }
        if (ShowOpenCapture() || !FindMovedFolder()) return;
        var (folder, _, videos) = LocalLibrary.Discover(Root(), CourseName.Text, Direct, subfolders: true);
        if (videos.Count == 0) { Summary.Text = CourseTracks.NoVideos; MessageBox.Show(this, CourseTracks.NoVideos, CourseTracks.WindowTitle); return; }
        videos = videos.Select(v => v with { Lesson = v.Lesson with { Url = history.Read(v.Path) ?? "" } }).ToList();
        OpenTracks(new TracksWindow(InstalledVersion, folder, videos) { Owner = this });
    });
    private void OpenTracks(TracksWindow dialog)
    {
        // Não modal, com só esta janela bloqueada: ShowDialog travaria também as outras janelas do Studio.
        reading = true; IsEnabled = false;
        dialog.Closed += (_, _) => { reading = false; IsEnabled = true; Activate(); Try(() => ImportTracks(dialog)); };
        try { dialog.Show(); } catch { reading = false; IsEnabled = true; throw; }
    }
    private void ImportTracks(TracksWindow dialog)
    {
        if (dialog.Result is not { } list) return;
        var pending = rows.Count(r => r.LocalPath == null);
        if (pending > 0 && MessageBox.Show(this, $"Substituir a lista atual ({pending} vídeos para baixar) por {list.Aulas.Count} vídeos de {list.Curso}? Nenhum vídeo será excluído.", CourseTracks.WindowTitle, MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes)
        { Summary.Text = "A lista atual foi mantida."; return; }
        LoadTracks(list);
    }
    private void LoadTracks(CourseManifest list)
    {
        LoadManifest(list);
        Summary.Text = CourseTracks.BuiltSummary(list) + CourseJson.SaveAndDescribe(() => Current(), Root, Direct);
    }
    private void ImportCapture(CaptureWindow dialog)
    {
        {
            if (dialog.Result is not { } result) return;
            if (cancellation != null) { Summary.Text = "Captura descartada: há downloads em andamento. Capture de novo quando terminarem."; return; }
            if (result.ListOnly)
            {
                var (filled, matched) = CourseManifest.FillModules(rows.Select(r => r.ToLesson()).ToList(), result.Manifest.Aulas);
                if (matched > 0) { SetModules(filled); ScanExisting(); }
                Summary.Text = result.ModulesSummary(filled, matched) + (matched > 0 ? CourseJson.UpdateAndDescribe(CourseName.Text, filled, Root, Direct) : "");
                return;
            }
            // Parada no meio, a captura pode completar a lista que já está na tabela em vez de trocá-la.
            var choice = result.Stopped ? AskListImport(this, result.Manifest) : ListImportChoice.Replace;
            if (choice == ListImportChoice.Add) { ImportList(result.Manifest, choice, result.Expires); return; }
            if (choice == ListImportChoice.Cancel || !result.Stopped && rows.Count > 0 && MessageBox.Show(this, $"Substituir a lista atual por {result.Manifest.Aulas.Count} vídeos de {result.Manifest.Curso}? Nenhum vídeo será excluído.", "Importar captura", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes)
            { Summary.Text = "Captura descartada; a lista atual foi mantida."; return; }
            if (dialog.NewDestination is { } destination)
            {
                // Lista local antiga não pode ser relida da pasta nova: as aulas capturadas entram logo abaixo.
                scanningDestination = true;
                try { Destination.Text = destination.Folder; DirectDestination.IsChecked = destination.Direct; }
                finally { scanningDestination = false; }
            }
            LoadManifest(result.Manifest);
            Summary.Text = result.Summary + CourseJson.SaveAndDescribe(() => Current(), Root, Direct, result.Stopped);
        }
    }
    private void ImportClick(object sender, RoutedEventArgs e)
    {
        Try(() =>
        {
            var dialog = new OpenFileDialog { Filter = "Listas de vídeos|*.txt;*.csv;*.json" };
            if (dialog.ShowDialog(this) == true) ImportFile(dialog.FileName);
        });
    }
    private bool RemoveDuplicates => RemoveDuplicateUrls.IsChecked == true;
    private void SaveDestinationClick(object sender, RoutedEventArgs e) => SaveDestination();
    private CourseManifest ReadList(string path) => NewList(CourseManifest.Import(path, removeDuplicateUrls: RemoveDuplicates));
    private void ImportFile(string path) => LoadManifest(ReadList(path));
    private DropPlace CurrentDropPlace => StudioTabs.SelectedItem == PublicationTab ? DropPlace.UploadQueue : DropPlace.Library;
    private DroppedFiles ReadDrop(IReadOnlyList<string>? paths)
    {
        var place = CurrentDropPlace;
        if (place == DropPlace.Library && cancellation != null) return new(DropKind.Rejected, [], "Aguarde o término dos downloads.");
        if (place == DropPlace.UploadQueue && PublicationPanel.IsBusy) return new(DropKind.Rejected, [], "Aguarde a operação do YouTube terminar.");
        return DroppedFiles.Read(paths, place);
    }
    private void ShowDropHint(DroppedFiles? files)
    {
        DropHint.Visibility = files == null ? Visibility.Collapsed : Visibility.Visible;
        if (files != null) DropHintText.Text = files.Message;
    }
    // Arrastar é fácil de fazer sem querer: com aulas na tabela, pergunta antes de trocar a lista.
    private Func<string, bool>? confirmDrop;
    private bool ConfirmDrop(string message) => confirmDrop?.Invoke(message)
        ?? MessageBox.Show(this, message, "Importar lista", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) == MessageBoxResult.Yes;
    private void DropFiles(DroppedFiles files)
    {
        if (files.Kind == DropKind.Videos) { PublicationPanel.AddFiles(files.Paths); return; }
        if (cancellation != null) { Summary.Text = "Aguarde o término dos downloads."; return; }
        if (files.Kind == DropKind.Folder)
        {
            Destination.Text = files.Paths[0];
            ScanExisting(loadWhenEmpty: true);
        }
        else
        {
            var manifest = ReadList(files.Paths[0]);
            if (rows.Count > 0 && !ConfirmDrop($"Substituir a lista atual por {manifest.Aulas.Count} vídeos de {manifest.Curso}? Nenhum vídeo será excluído."))
            { Summary.Text = "Importação cancelada; a lista atual foi mantida."; return; }
            LoadManifest(manifest);
        }
        StudioTabs.SelectedIndex = 0;
    }

    // Real WPF rendering regression: a valid import must instantiate the progress cells.
    private void VerifyDialogThemes()
    {
        var original = ThemeToggle.IsChecked == true;
        var lessons = new List<Lesson> { new(1, "Aula de teste", "https://example.com/a.m3u8") };
        try
        {
            foreach (bool dark in new[] { false, true })
            {
                ApplyTheme(dark);
                foreach (var dialog in new Window[] {
                    new TitlesWindow(lessons), new ModulesWindow(lessons),
                    new PasteWindow("Curso", "Teste | https://example.com/a.m3u8") })
                {
                    dialog.Owner = this;
                    dialog.ShowInTaskbar = false;
                    try
                    {
                        dialog.Show();
                        dialog.UpdateLayout();
                        Dispatcher.Invoke(System.Windows.Threading.DispatcherPriority.ApplicationIdle, new Action(() => { }));
                        var expectedBackground = dark ? "#ff111827" : "#ffe9edf2";
                        var expectedText = dark ? "#fff1f5f9" : "#ff182536";
                        if (dialog.Background.ToString().ToLowerInvariant() != expectedBackground || dialog.Foreground.ToString().ToLowerInvariant() != expectedText)
                            throw new InvalidOperationException($"Wrong palette: {dialog.Title}, dark={dark}");
                        if(dialog is TitlesWindow titles)
                        {
                            if(!titles.TitlesExample.IsVisible||titles.CountLabel.Text!="1 vídeo na tabela: escreva 1 título.")throw new InvalidOperationException("Batch titles without an example: "+titles.CountLabel.Text);
                            FieldHint.Verify(titles.Titles,titles.TitlesExample,"batch titles");
                            WindowsUiRegression.Save(titles,$"titles-{(dark?"dark":"light")}");
                            var fixture=Path.Combine(Path.GetTempPath(),"studio-titles-"+Guid.NewGuid()+".txt");
                            try
                            {
                                File.WriteAllText(fixture,"Título importado");
                                titles.ImportTitlesFile(fixture);
                                if(titles.Result?.Single().Titulo!="Título importado"||titles.TitlesExample.IsVisible)throw new InvalidOperationException("TXT title import regression.");
                                File.WriteAllText(fixture,"Um\nDois");
                                try{titles.ImportTitlesFile(fixture);throw new InvalidOperationException("Mismatched TXT accepted.");}
                                catch(FormatException){}
                                if(titles.Result?.Single().Titulo!="Título importado")throw new InvalidOperationException("Invalid TXT changed the result.");
                                if(titles.FindName("Titles") is not System.Windows.Controls.TextBox editor||
                                   editor.Foreground.ToString().ToLowerInvariant()!=expectedText||
                                   editor.Background.ToString().ToLowerInvariant()!=(dark?"#ff1e293b":"#fff2f4f7"))
                                    throw new InvalidOperationException("Unreadable title editor.");
                            }
                            finally{File.Delete(fixture);}
                        }
                        WindowsUiRegression.VerifyResize(dialog);
                        var labelName = dialog is TitlesWindow ? "CountLabel" : "Message";
                        if (dialog.FindName(labelName) is not System.Windows.Controls.TextBlock label ||
                            label.Foreground.ToString().ToLowerInvariant() != expectedText)
                            throw new InvalidOperationException($"Unreadable validation label: {dialog.Title}, dark={dark}");
                        if (dialog.FindName("Preview") is not System.Windows.Controls.DataGrid grid ||
                            grid.Background.ToString().ToLowerInvariant() != (dark ? "#ff1e293b" : "#fff2f4f7") ||
                            grid.Foreground.ToString().ToLowerInvariant() != expectedText)
                            throw new InvalidOperationException($"Wrong table palette: {dialog.Title}, dark={dark}");
                    }
                    finally { dialog.Close(); }
                }
                var capture = new CaptureWindow(InstalledVersion, RemoveDuplicates, Destination.Text, Direct) { Owner = this, ShowInTaskbar = false };
                try { capture.Show(); WindowsUiRegression.VerifyResize(capture); WindowsUiRegression.VerifyCapture(capture, dark); WindowsUiRegression.VerifyStopped(capture, StoppedCapture("a", "b") with { Captured = 638 }, dark); }
                finally { capture.Close(); }
                var detect = new DetectWindow(InstalledVersion) { Owner = this, ShowInTaskbar = false };
                try { detect.Show(); WindowsUiRegression.VerifyResize(detect); WindowsUiRegression.VerifyDetect(detect, dark); }
                finally { detect.Close(); }
            }
            VerifyDetected();
            VerifyStoppedCapture();
            WindowsUiRegression.VerifyBringToFront(this);
            WindowsUiRegression.VerifyCaptureClose(this, () => { CaptureClick(this, new RoutedEventArgs()); return captureWindow!; });
        }
        finally { ApplyTheme(original); }
    }

    /// <summary>Vídeos detectados entram no fim da tabela, sem repetir nem apagar o que já estava nela.</summary>
    private void VerifyDetected()
    {
        void Require(bool ok, string message) { if (!ok) throw new InvalidOperationException("Detected: " + message); }
        var (course, module, before, local, folder) = (CourseName.Text, ModuleName.Text, rows.ToList(), localLibraryLoaded, localFolderLoaded);
        try
        {
            CaptureResult Found(params string[] names) => new(new("Vídeos de site.com", null, names.Select((n, i) => new Lesson(i + 1, n, $"https://site.com/{n}.m3u8")).ToList()), names.Length, names.Length, [], null);
            rows.Clear(); CourseName.Text = ""; ModuleName.Text = "";
            AddDetected(Found("a", "b"));
            Require(CourseName.Text == "Vídeos de site.com" && rows.Select(r => (r.Ordem, r.Titulo)).SequenceEqual([(1, "a"), (2, "b")]), "empty table");
            localLibraryLoaded = true;
            AddDetected(Found("b", "c"));
            Require(rows.Select(r => (r.Ordem, r.Titulo)).SequenceEqual([(1, "a"), (2, "b"), (3, "c")]) && !localLibraryLoaded, "appended");
            Require(Summary.Text == "1 vídeo adicionado à tabela. 1 já estava nela.", "summary: " + Summary.Text);
            CourseManifest Playlist(params string[] ids) => new("Playlist", null, ids.Select((id, i) => new Lesson(i + 1, "v" + id, $"https://www.youtube.com/watch?v=abcdefghij{id}")).ToList());
            localLibraryLoaded = true; CourseName.Text = "Minha lista"; var tab = StudioTabs.SelectedIndex;
            Require(!ImportList(Playlist("1"), ListImportChoice.Cancel) && rows.Count == 3, "canceled import changed the table");
            Require(ImportList(Playlist("1", "2"), ListImportChoice.Add) && ImportList(Playlist("2", "3", "3"), ListImportChoice.Add), "playlist refused");
            Require(rows.Select(r => (r.Ordem, r.Titulo)).SequenceEqual([(1, "a"), (2, "b"), (3, "c"), (4, "v1"), (5, "v2"), (6, "v3")]) && !localLibraryLoaded && CourseName.Text == "Minha lista", "playlist replaced the table");
            Require(Summary.Text == "1 vídeo adicionado à tabela. 2 já estavam nela.", "playlist summary: " + Summary.Text);
            Require(ImportList(Playlist("4", "4"), ListImportChoice.Replace) && rows.Count == 1 && CourseName.Text == "Playlist", "playlist did not replace the table");
            Require(StudioTabs.SelectedIndex == 0, "library not shown after importing"); StudioTabs.SelectedIndex = tab;
            ListImportWindow.Verify(this);
            DetectClick(this, new RoutedEventArgs()); var open = detectWindow;
            DetectClick(this, new RoutedEventArgs()); CaptureClick(this, new RoutedEventArgs());
            Require(open != null && detectWindow == open && captureWindow == null, "a second window opened");
            open!.Close(); Require(detectWindow == null, "closed window still tracked");
            var place = Destination.Text;
            CourseName.Text = "Curso anterior"; ModuleName.Text = "Módulo anterior"; ClearTable();
            Require(rows.Count == 0 && CourseName.Text == "" && ModuleName.Text == "" && Destination.Text == place, "cleared table kept the course name");
            AddDetected(Found("d"));
            Require(CourseName.Text == "Vídeos de site.com" && ModuleName.Text == "", "previous course name used for new videos");
        }
        finally
        {
            CourseName.Text = course; ModuleName.Text = module; rows.Clear(); foreach (var row in before) rows.Add(row);
            (localLibraryLoaded, localFolderLoaded) = (local, folder); ScanExisting();
        }
    }

    private static CaptureResult StoppedCapture(params string[] names) => new(new("Curso parado", null, names.Select((n, i) => new Lesson(i + 1, n, $"https://site.com/{n}.m3u8")).ToList()), names.Length, 638, [], null) { Stopped = true };
    /// <summary>Parar a captura no meio não perde o que já foi capturado: entra na tabela quando a pessoa pede, e só aí.</summary>
    private void VerifyStoppedCapture()
    {
        void Require(bool ok, string message) { if (!ok) throw new InvalidOperationException("Stopped capture: " + message); }
        var (place, direct, course, module, before, local, folder) = (Destination.Text, DirectDestination.IsChecked, CourseName.Text, ModuleName.Text, rows.ToList(), localLibraryLoaded, localFolderLoaded);
        var temp = Directory.CreateTempSubdirectory("studio-stopped-").FullName; var tab = StudioTabs.SelectedIndex;
        var click = new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent);
        try
        {
            Destination.Text = temp; DirectDestination.IsChecked = true; rows.Clear();
            CaptureWindow Stop(params string[] names) { CaptureClick(this, new RoutedEventArgs()); captureWindow!.ShowPartial(StoppedCapture(names)); return captureWindow; }
            Stop("a", "b").Close();
            Require(rows.Count == 0, "closing the window changed the table");
            Stop("a", "b").AddButton.RaiseEvent(click);
            Require(rows.Select(r => (r.Ordem, r.Titulo)).SequenceEqual([(1, "a"), (2, "b")]) && CourseName.Text == "Curso parado", "captured lessons not added to the table");
            Require(Summary.Text.StartsWith("Captura parada antes do fim: 2 de 638 ", StringComparison.Ordinal) && File.Exists(Path.Combine(temp, "Curso parado.json")), "summary: " + Summary.Text);
            var stopped = Stop("b", "c");
            // A pergunta é modal: a resposta entra na fila antes de ela abrir.
            Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.ApplicationIdle, () => OwnedWindows.OfType<ListImportWindow>().Single().Pick(ListImportChoice.Add));
            stopped.AddButton.RaiseEvent(click);
            Require(rows.Select(r => (r.Ordem, r.Titulo)).SequenceEqual([(1, "a"), (2, "b"), (3, "c")]), "captured lessons replaced the table");
        }
        finally
        {
            Destination.Text = place; DirectDestination.IsChecked = direct; CourseName.Text = course; ModuleName.Text = module; rows.Clear(); foreach (var row in before) rows.Add(row);
            (localLibraryLoaded, localFolderLoaded) = (local, folder); ScanExisting(); StudioTabs.SelectedIndex = tab;
            Directory.Delete(temp, true);
        }
    }

    /// <summary>Trilhas do catálogo + MP4 da pasta: a tabela e o JSON saem na sequência escolhida e reabrem com os vídeos.</summary>
    private void VerifyTracks()
    {
        void Require(bool ok, string message) { if (!ok) throw new InvalidOperationException("Tracks: " + message); }
        var folder = Directory.CreateTempSubdirectory("studio-tracks-").FullName;
        var (root, direct, course, module) = (Destination.Text, DirectDestination.IsChecked, CourseName.Text, ModuleName.Text);
        try
        {
            var (videos, cache) = CourseTracksFixture.Create(folder);
            var dialog = new TracksWindow(InstalledVersion, folder, videos, cache) { Owner = this, ShowInTaskbar = false };
            try { dialog.Show(); WindowsUiRegression.VerifyTracks(dialog); } finally { dialog.Close(); }
            Require(dialog.Result != null, "nothing built");
            LoadTracks(dialog.Result!);
            void CheckRows(string step)
            {
                Require(rows.Select(r => r.Titulo).SequenceEqual(CourseTracksFixture.Titles) && rows.Select(r => r.Modulo).SequenceEqual(CourseTracksFixture.Modules) && rows.Select(r => r.Ordem).SequenceEqual([1, 2, 3, 4]), step + ": wrong sequence");
                Require(rows.All(r => r.LocalPath != null && r.Status == "Já existe (local)") && Direct, step + ": videos not found");
            }
            CheckRows("built");
            Require(Summary.Text.Contains("JSON salvo em", StringComparison.Ordinal), "JSON not saved: " + Summary.Text);
            rows.Clear(); Destination.Text = Path.GetTempPath(); DirectDestination.IsChecked = false;
            LoadManifest(CourseManifest.Import(Path.Combine(folder, CourseTracksFixture.Name + ".json"))); CheckRows("JSON");
        }
        finally
        {
            rows.Clear(); (Destination.Text, DirectDestination.IsChecked, CourseName.Text, ModuleName.Text) = (root, direct, course, module);
            Directory.Delete(folder, true);
        }
    }

    /// <summary>Links repetidos, formato vindo da lista, rolagem de listas longas e limite de downloads (o Linux confere o mesmo).</summary>
    private void VerifyListImport()
    {
        void Require(bool ok, string message) { if (!ok) throw new InvalidOperationException("List import: " + message); }
        var (root, course, module, format, limit) = (Destination.Text, CourseName.Text, ModuleName.Text, DownloadFormat.SelectedIndex, Concurrency.Text);
        var folder = Directory.CreateTempSubdirectory("studio-list-").FullName;
        try
        {
            Destination.Text = folder;
            var list = Path.Combine(folder, "lista.txt");
            File.WriteAllText(list, "https://example.com/a.m3u8\nhttps://example.com/a.m3u8\nhttps://example.com/b.m3u8");
            Require(RemoveDuplicateUrls.IsChecked == true, "duplicate link option is off by default");
            LoadManifest(ReadList(list));
            Require(rows.Count == 2 && rows[1].Ordem == 2, $"repeated link kept: {rows.Count} lessons");
            LoadManifest(new CourseManifest("Curso anterior", "Módulo anterior", [new(1, "Antiga", "https://example.com/antiga.m3u8")]));
            LoadManifest(ReadList(list));
            Require(CourseName.Text == "lista" && ModuleName.Text == "", $"previous course name used for a new list: {CourseName.Text}");
            LoadManifest(new CourseManifest("Curso anterior", null, [new(1, "Antiga", "https://example.com/antiga.m3u8")])); CourseName.Text = "Nome digitado";
            LoadManifest(ReadList(list)); LoadManifest(ReadList(list));
            Require(CourseName.Text == "Nome digitado", $"typed course name lost: {CourseName.Text}");
            LoadManifest(new CourseManifest("Formato", null, [new(1, "Podcast", "https://example.com/a.mp3")]) { Formato = "mp3" });
            Require(SelectedFormat == OutputFormat.Mp3 && Snapshot().Formato == "mp3", $"format of the list ignored: {SelectedFormat}");
            LoadManifest(new CourseManifest("Rolagem", null, Enumerable.Range(1, 80).Select(i => new Lesson(i, $"Aula {i}", $"https://example.com/{i}.mp4")).ToList()));
            StudioTabs.SelectedIndex = 0; UpdateLayout();
            LessonGrid.ScrollIntoView(rows[^1]); UpdateLayout();
            Dispatcher.Invoke(System.Windows.Threading.DispatcherPriority.ApplicationIdle, new Action(() => { }));
            Require(LessonGrid.ItemContainerGenerator.ContainerFromItem(rows[^1]) is FrameworkElement { IsVisible: true }, "last of 80 lessons not reachable");
            foreach (var (text, expected) in new (string, int?)[] { ("Ilimitado", null), ("16", 16), ("5", 5), ("2", 2) })
            {
                Concurrency.Text = text;
                Require(DownloadLimit() == expected, $"download limit \"{text}\" read as {DownloadLimit()}");
            }
            Concurrency.Text = "0";
            try { DownloadLimit(); Require(false, "zero downloads accepted"); } catch (FormatException) { }
        }
        finally
        {
            rows.Clear(); (Destination.Text, CourseName.Text, ModuleName.Text, DownloadFormat.SelectedIndex, Concurrency.Text) = (root, course, module, format, limit);
            Directory.Delete(folder, true); UpdateLayout();
        }
    }

    // Usa o destino de OLE registrado no Windows, o mesmo que o Explorador chama ao soltar um arquivo.
    private void VerifyFileDrop()
    {
        void Require(bool ok, string message) { if (!ok) throw new InvalidOperationException("File drop: " + message); }
        var folder = Directory.CreateTempSubdirectory("studio-drop-").FullName;
        var saved = (Destination.Text, CourseName.Text, ModuleName.Text);
        try
        {
            string Fixture(string name, string text) { var path = Path.Combine(folder, name); File.WriteAllText(path, text); return path; }
            var json = Fixture("Microsserviços com Node.json", System.Text.Json.JsonSerializer.Serialize(new CourseManifest("Curso solto", null, [new(1, "Aula A", "https://example.com/a.m3u8"), new(2, "Aula B", "https://example.com/b.m3u8")])));
            var text = Fixture("lista.txt", "Aula C | https://example.com/c.m3u8");
            var image = Fixture("foto.png", "x");
            Require(rows.Count == 0, "table should start empty");
            Require(!WindowsUiRegression.Drop(this, CourseName, [image], () => Require(DropHint.IsVisible, "missing hint for a refused file")), "PNG accepted");
            Require(!DropHint.IsVisible && rows.Count == 0, "refused file left traces");
            // Campo de texto, botão e tabela: a janela inteira aceita.
            foreach (var target in new FrameworkElement[] { CourseName, StartButton, LessonGrid })
            {
                rows.Clear(); CourseName.Text = "";
                Require(WindowsUiRegression.Drop(this, target, [json], () => Require(DropHint.IsVisible && DropHintText.Text.Contains("Microsserviços com Node.json"), "missing hint")), "JSON refused over " + target.Name);
                Require(rows.Count == 2 && !DropHint.IsVisible, $"JSON not imported over {target.Name}: {rows.Count}");
            }
            var asked = 0;
            confirmDrop = _ => { asked++; return false; };
            WindowsUiRegression.Drop(this, LessonGrid, [text]);
            Require(asked == 1 && rows.Count == 2, "declined replacement changed the table");
            confirmDrop = _ => true;
            WindowsUiRegression.Drop(this, LessonGrid, [text]);
            Require(rows.Count == 1 && rows[0].Titulo == "Aula C", "TXT not imported");
            Require(!WindowsUiRegression.Drop(this, LessonGrid, [json, text]), "two lists accepted");
            Require(File.Exists(json) && File.Exists(text), "original file removed");
            Require(WindowsUiRegression.Drop(this, LessonGrid, [folder]) && Destination.Text == folder, "folder not used as destination");
            StudioTabs.SelectedItem = PublicationTab; UpdateLayout();
            Require(!WindowsUiRegression.Drop(this, PublicationPanel, [json]), "JSON accepted in the upload queue");
            StudioTabs.SelectedIndex = 0; UpdateLayout();
            var paste = new PasteWindow("Curso") { Owner = this, ShowInTaskbar = false };
            try
            {
                paste.Show(); paste.UpdateLayout();
                Require(WindowsUiRegression.Drop(paste, (FrameworkElement)paste.FindName("Input"), [text]) && paste.Result?.Aulas.Count == 1, "TXT not opened in the paste window");
            }
            finally { paste.Close(); }
            var titles = new TitlesWindow([new(1, "Antigo", "https://example.com/a.m3u8")]) { Owner = this, ShowInTaskbar = false };
            try
            {
                titles.Show(); titles.UpdateLayout();
                var names = Fixture("titulos.txt", "Título novo");
                Require(WindowsUiRegression.Drop(titles, (FrameworkElement)titles.FindName("Titles"), [names]) && titles.Result?.Single().Titulo == "Título novo" && titles.IsVisible, "TXT not opened in the titles window");
            }
            finally { titles.Close(); }
        }
        finally
        {
            confirmDrop = null;
            rows.Clear();
            (Destination.Text, CourseName.Text, ModuleName.Text) = saved;
            StudioTabs.SelectedIndex = 0; UpdateLayout();
            Directory.Delete(folder, true);
        }
    }

    /// <summary>Sem lista o botão some; com lista ele abre a prévia, e importar leva as aulas para a tabela.</summary>
    private void VerifyReceivedLists(List<InboxItem> received)
    {
        static void Require(bool ok, string message) { if (!ok) throw new InvalidOperationException("Received lists: " + message + "."); }
        Require(!StudioTabs.Items.OfType<System.Windows.Controls.TabItem>().Any(t => t.Header as string == "Extensão"), "extension tab is back");
        StudioTabs.SelectedIndex = 0; UpdateLayout();
        Require(!ReceivedListsButton.IsVisible, "button visible without lists");
        ShowReceivedLists(received.Count); UpdateLayout();
        Require(ReceivedListsButton.IsVisible && ReceivedListsButton.Content as string == "Ver lista recebida", "button missing");
        var original = ThemeToggle.IsChecked == true;
        CourseManifest? imported = null;
        try
        {
            foreach (bool dark in new[] { true, false })
            {
                ApplyTheme(dark);
                var window = new InboxWindow((_, manifest) => { imported = manifest; return true; }) { Owner = this, ShowInTaskbar = false };
                var closed = false; window.Closed += (_, _) => closed = true;
                try
                {
                    window.Show(); WindowsUiRegression.VerifyResize(window); window.Panel.UpdateInbox(received, true);
                    WindowsUiRegression.ReceivedLists(window, window.Panel, dark);
                    // A mensagem de teste é apagada pelo próprio Importar no segundo tema; no primeiro só confere a tela.
                    if (dark) continue;
                    ((System.Windows.Controls.Button)window.Panel.FindName("Accept")).RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
                    Require(closed && imported?.Aulas.Count == 2 && !File.Exists(received[0].Path), "import did not finish");
                }
                finally { if (!closed) window.Close(); }
            }
        }
        finally { ApplyTheme(original); ShowReceivedLists(0); }
        Require(ReceivedListsButton.Visibility == Visibility.Collapsed, "button stayed after import");
    }

    // Versão publicada com o Studio aberto: a faixa aparece inteira na janela mínima, some em Depois e volta na próxima versão.
    private void VerifyUpdateNotice()
    {
        ReleaseCheckResult Found(int major)=>new(ReleaseCheckState.Available,new(new Version(major,0,0),"",new Uri(ReleaseUpdater.ReleasesPage),"",1));
        var (width,height,tab)=(Width,Height,StudioTabs.SelectedIndex);
        try
        {
            Width=1000;Height=600;StudioTabs.SelectedIndex=0;
            updateWatch.Record(Found(98),DateTimeOffset.UtcNow);ShowUpdateNotice();
            WindowsUiRegression.VerifyUpdateNotice(this,UpdateNotice,[UpdateNoticeOpen,UpdateNoticeLater]);
            if(!UpdateNoticeText.Text.Contains("98.0.0"))throw new InvalidOperationException("Update notice without the new version.");
            UpdatesOpenClick(this,new RoutedEventArgs());
            if(StudioTabs.SelectedItem!=SettingsTab)throw new InvalidOperationException("Update notice did not open the settings.");
            DismissUpdateClick(this,new RoutedEventArgs());
            if(UpdateNotice.Visibility!=Visibility.Collapsed)throw new InvalidOperationException("Dismissed update notice still visible.");
            updateWatch.Record(Found(99),DateTimeOffset.UtcNow);ShowUpdateNotice();
            if(UpdateNotice.Visibility!=Visibility.Visible)throw new InvalidOperationException("Newer version did not show the notice.");
        }
        finally
        {
            updateWatch.Record(new(ReleaseCheckState.NoCompatibleUpdate),DateTimeOffset.UtcNow);ShowUpdateNotice();
            Width=width;Height=height;StudioTabs.SelectedIndex=tab;UpdateLayout();
        }
    }
    internal void VerifyImportRendering(string path)
    {
        WindowsUiRegression.VerifyExecutableIcon();
        VerifyUpdateNotice();
        WindowsUiRegression.Verify(this,StudioTabs,ApplyTheme,PublicationPanel,ThemeToggle.IsChecked==true);
        StudioTabs.SelectedItem=YouTubeDownloadsTab;UpdateLayout();
        ((YouTubeImportPanel)YouTubeDownloadsTab.Content).VerifyUi();
        StudioTabs.SelectedIndex=0;UpdateLayout();
        VerifyDialogThemes();
        VerifyTracks();
        WindowsUiRegression.Accents(CourseName);
        WindowsUiRegression.TabShortcuts(this,StudioTabs,CourseName);
        VerifyFileDrop();
        VerifyListImport();
        if (SelectedCompilation != CompilationMode.Separate) throw new InvalidOperationException("Default download mode changed.");
        // Visibility (not IsVisible): the library tab may not be rendered at this point of the regression run.
        if (SelectedFormat != OutputFormat.Mp4 || DownloadFormat.Items.Count != 6 || DownloadFormat.Visibility != Visibility.Visible)
            throw new InvalidOperationException($"Default download format changed: {SelectedFormat}, {DownloadFormat.Items.Count} itens, {DownloadFormat.Visibility}.");
        OutputMode.SelectedIndex = 1;
        CompilationQuality.SelectedIndex = 1;
        if (SelectedCompilation != CompilationMode.PerModule || CompilationHeight != 720) throw new InvalidOperationException("Module compilation controls failed.");
        OutputMode.SelectedIndex = 2;
        CompilationQuality.SelectedIndex = 0;
        if (SelectedCompilation != CompilationMode.WholeCourse || CompilationHeight != 1080) throw new InvalidOperationException("Course compilation controls failed.");
        OutputMode.SelectedIndex = 0;
        var inboxFolder = Path.Combine(Path.GetTempPath(), "studio-inbox-" + Guid.NewGuid().ToString("N"));
        try
        {
            using var input = new MemoryStream();
            using var output = new MemoryStream();
            var payload = System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(new {
                type = "import", manifest = new CourseManifest("Teste", null, [new(1,"Aula A","https://example.com/a.m3u8", Modulo:"Módulo A"),new(2,"Aula B","https://example.com/b.m3u8", Modulo:"Módulo B")])
            });
            using (var writer = new BinaryWriter(input, System.Text.Encoding.UTF8, true)) { writer.Write(payload.Length); writer.Write(payload); }
            input.Position = 0;
            NativeInbox.Run(input, output, inboxFolder);
            var received = NativeInbox.Read(inboxFolder);
            if (received.Count != 1 || received[0].Manifest.Aulas[1].Modulo != "Módulo B")
                throw new InvalidOperationException("Native message module preservation failed.");
            using (var pingInput = new MemoryStream())
            using (var pingOutput = new MemoryStream())
            {
                var pingBytes = System.Text.Encoding.UTF8.GetBytes("{\"type\":\"ping\"}");
                using (var writer = new BinaryWriter(pingInput, System.Text.Encoding.UTF8, true)) { writer.Write(pingBytes.Length); writer.Write(pingBytes); }
                pingInput.Position = 0;
                NativeInbox.Run(pingInput,pingOutput,inboxFolder);
                using var ping = System.Text.Json.JsonDocument.Parse(pingOutput.ToArray().AsMemory(4));
                if (!ping.RootElement.GetProperty("ok").GetBoolean() || ping.RootElement.GetProperty("protocol").GetInt32() != 1)
                    throw new InvalidOperationException("Native ping failed.");
                if (NativeInbox.Read(inboxFolder).Count != 1) throw new InvalidOperationException("Ping changed inbox.");
            }
            if (NativeInbox.Count(inboxFolder) != 1) throw new InvalidOperationException("Inbox count failed.");
            VerifyReceivedLists(received);
            NativeInbox.Remove(received[0]);
            if (NativeInbox.Read(inboxFolder).Count != 0 || NativeInbox.Count(inboxFolder) != 0) throw new InvalidOperationException("Inbox removal failed.");
            StudioTabs.SelectedItem = PublicationTab; UpdateLayout();
            if (!PublicationPanel.IsVisible) throw new InvalidOperationException("YouTube tab not visible.");
            PublicationPanel.VerifyUploadUi();
            var savedState=WindowState;
            var savedWidth=Width;
            var savedHeight=Height;
            try
            {
                WindowState=WindowState.Normal;
                foreach(var (width,height) in new[]{(1000d,600d),(1200d,800d)})
                {
                    Width=width;Height=height;
                    UpdateLayout();
                    Dispatcher.Invoke(System.Windows.Threading.DispatcherPriority.ApplicationIdle,new Action(()=>{}));
                    UpdateLayout();
                    PublicationPanel.VerifyQueueLayout();
                }
            }
            finally
            {
                Width=savedWidth;Height=savedHeight;WindowState=savedState;
                UpdateLayout();
            }
            PublicationPanel.VerifyPersistence();
            PublicationPanel.VerifyCleanupUi();
            PublicationPanel.VerifyPlaylistUi();
            StudioTabs.SelectedIndex = 0; UpdateLayout();
        }
        finally { if (Directory.Exists(inboxFolder)) Directory.Delete(inboxFolder,true); }
        ImportFile(path);
        if (rows.Count != 2) throw new InvalidOperationException("Expected two imported lessons.");
        ClearTable(); ScanExisting(loadWhenEmpty: true);
        if (rows.Count != 0 || !File.Exists(path)) throw new InvalidOperationException("Clear table regression.");
        ImportFile(path);
        if (rows.Count != 2) throw new InvalidOperationException("Import after clear table failed.");
        LessonGrid.ScrollIntoView(rows[0], LessonGrid.Columns[6]);
        UpdateLayout();
        Dispatcher.Invoke(System.Windows.Threading.DispatcherPriority.ApplicationIdle, new Action(() => { }));
        var cell = LessonGrid.Columns[6].GetCellContent(rows[0])
            ?? throw new InvalidOperationException("Progress cell was not rendered.");
        var bar = FindProgressBar(cell) ?? throw new InvalidOperationException("ProgressBar missing.");
        rows[0].Status = rows[1].Status = "Baixando...";
        Dispatcher.Invoke(System.Windows.Threading.DispatcherPriority.ApplicationIdle, new Action(() => { }));
        if (bar.IsVisible) throw new InvalidOperationException("Progress bar shown without a percentage.");
        rows[0].UpdateTelemetry(new DownloadTelemetry(42, 1048576, TimeSpan.FromSeconds(10)));
        Dispatcher.Invoke(System.Windows.Threading.DispatcherPriority.ApplicationIdle, new Action(() => { }));
        if (!bar.IsVisible) throw new InvalidOperationException("Progress bar hidden with a percentage.");
        RefreshMetrics(); UpdateLayout();
        if (Progress.Value != 21 || ProgressText.Text != "21% · 0 de 2 vídeos concluídos" || ProgressText.ActualHeight <= 0 || ProgressBox.ActualHeight > Progress.ActualHeight)
            throw new InvalidOperationException($"Overall progress without its figures: {ProgressText.Text} {ProgressBox.ActualHeight}/{Progress.ActualHeight}");
        if (FailureTip() != null) throw new InvalidOperationException("Failure notice shown without failures.");
        rows[1].Status = FailureReport.Status(DownloadFailures.ForStatus(403, false)); RefreshMetrics(); AddSummary(" | aviso"); UpdateLayout();
        var chips = Counters.Children.OfType<System.Windows.Controls.Border>().ToArray();
        if (chips.Length != 8 || chips.Any(c => c.CornerRadius.TopLeft != 6 || c.Padding.Left != 8 || StudioCounters.Tip(c)?.Contains("HTTP 403") != true) || Summary.Text != "aviso" || !Summary.IsVisible)
            throw new InvalidOperationException("Failure notice missing in the download totals.");
        rows[1].Status = "Baixando..."; RefreshMetrics();
        if (Counters.Children.OfType<System.Windows.Controls.Border>().Any(c => StudioCounters.Tip(c) != null) || Summary.IsVisible)
            throw new InvalidOperationException("Failure notice kept after the failure was cleared.");
        VerifyFailureColumn();
        var telemetryShown = ShowDetails.IsChecked; var themeBefore = ThemeToggle.IsChecked == true;
        try
        {
            ShowDetails.IsChecked = true;
            LessonGrid.UnselectAllCells(); LessonGrid.SelectedItems.Add(rows[1]);
            foreach (var dark in new[] { false, true })
            {
                ApplyTheme(dark);
                WindowsUiRegression.VerifyCellText(this, LessonGrid, SpeedColumn, dark ? "progresso-escuro" : "progresso-claro");
                WindowsUiRegression.VerifyBlockedGrid(this, LessonGrid, dark ? "tabela-bloqueada-escuro" : "tabela-bloqueada-claro", () => ApplyTheme(!dark));
            }
        }
        finally { ApplyTheme(themeBefore); LessonGrid.UnselectAllCells(); ShowDetails.IsChecked = telemetryShown; rows[0].Status = rows[1].Status = "Na fila"; UpdateLayout(); }
        if (Math.Abs(bar.Value - 42) > 0.01)
            throw new InvalidOperationException("Progress binding did not update.");
        var testRoot = Path.Combine(Path.GetTempPath(), "course-studio-ui-" + Guid.NewGuid().ToString("N"));
        try
        {
            VerifyExtraWindow(testRoot);
            VerifyBackground();
            VerifySavedTable(testRoot);
            VerifyLessonOrder(testRoot);
            Destination.Text = testRoot;
            CourseName.Text = "Curso de teste";
            ModuleName.Text = "Padrao";
            rows[0].Modulo = "Modulo 1";
            rows[1].Modulo = "Modulo 2";
            if (ModuleFolders.IsChecked == true || Snapshot().Destination(testRoot, rows[0].ToLesson()) != Path.Combine(testRoot, "Curso de teste"))
                throw new InvalidOperationException("Lessons should stay loose by default.");
            ModuleFolders.IsChecked = true;
            var manifest = Snapshot();
            var folder = manifest.Destination(testRoot, rows[0].ToLesson());
            if (folder != Path.Combine(testRoot, "Curso de teste", "Modulo 1")) throw new InvalidOperationException("Module subfolder option ignored.");
            Directory.CreateDirectory(folder);
            File.WriteAllText(Path.Combine(folder, CourseManifest.FileStem(rows[0].ToLesson()) + ".mp4"), "synthetic");
            ScanExisting();
            if (!rows[0].Status.StartsWith("Já existe") || rows[1].Status != "Na fila" || rows[0].PercentValue != 100)
                throw new InvalidOperationException("Existing file recognition failed.");
            ModuleFolders.IsChecked = false;
            if (!rows[0].Status.StartsWith("Já existe") || rows[1].Status != "Na fila") throw new InvalidOperationException("Changing the folder option lost an existing file.");
            var modules = new ModulesWindow(manifest.Aulas) { Owner = this, ShowInTaskbar = false };
            modules.Show();
            ((System.Windows.Controls.RadioButton)modules.FindName("Automatic")).IsChecked=true;
            modules.UpdateLayout();
            if (modules.Result is not { Count: 2 } || modules.Result[0].Modulo != "Módulo 1" || modules.Result[1].Modulo != "Módulo 2")
                throw new InvalidOperationException("Module preview failed.");
            ((System.Windows.Controls.RadioButton)modules.FindName("Divide")).IsChecked = true;
            var moduleTotal = (System.Windows.Controls.TextBox)modules.FindName("Total");
            moduleTotal.Text = "1"; modules.UpdateLayout();
            if (!moduleTotal.IsVisible || modules.Result is not { Count: 2 } || modules.Result.Any(a => a.Modulo != "Módulo 1"))
                throw new InvalidOperationException("Videos not divided between modules.");
            moduleTotal.Text = "3";
            if (modules.Result != null || ((System.Windows.Controls.Button)modules.FindName("ApplyButton")).IsEnabled)
                throw new InvalidOperationException("More modules than videos accepted.");
            modules.Close();
            var union = new ModulesWindow(manifest.Aulas.Select(a => a with { Modulo = null }).ToList(), forUnion: true) { Owner = this, ShowInTaskbar = false };
            union.Show(); union.UpdateLayout();
            var continueUnion = (System.Windows.Controls.Button)union.FindName("ApplyButton");
            var blockedUnion = !continueUnion.IsEnabled;
            ((System.Windows.Controls.RadioButton)union.FindName("Automatic")).IsChecked = true;
            if (!blockedUnion || !continueUnion.IsEnabled || ((UIElement)union.FindName("MoveExisting")).IsVisible || !((UIElement)union.FindName("FetchButton")).IsVisible)
                throw new InvalidOperationException("Union modules dialog failed.");
            union.Close();
            var paste = new PasteWindow("Curso", "Aula A | https://example.com/a.m3u8\nhttps://example.com/b.m3u8 | Aula B") { Owner = this, ShowInTaskbar = false };
            paste.Show(); paste.UpdateLayout();
            if (paste.Result?.Aulas.Count != 2 || paste.Result.Aulas[1].Titulo != "Aula B")
                throw new InvalidOperationException("Paste preview failed.");
            paste.Close();
            UpdateLayout();
            var originalHeight = LessonGrid.ActualHeight;
            FocusTable.IsChecked = true;
            UpdateLayout();
            Dispatcher.Invoke(System.Windows.Threading.DispatcherPriority.ApplicationIdle, new Action(() => { }));
            UpdateLayout();
            if (SettingsPanel.Visibility != Visibility.Collapsed || LessonGrid.ActualHeight <= originalHeight)
                throw new InvalidOperationException($"Focus mode did not increase table height: {originalHeight} -> {LessonGrid.ActualHeight}; visibility={SettingsPanel.Visibility}.");
            ShowDetails.IsChecked = true;
            if (UrlColumn.Visibility != Visibility.Visible || SpeedColumn.Visibility != Visibility.Visible)
                throw new InvalidOperationException("Detailed columns not visible.");
            ShowDetails.IsChecked = false;
            FocusTable.IsChecked = false;
            HideTableClick(HideTable,new RoutedEventArgs());
            if(LessonGrid.Visibility!=Visibility.Collapsed||LibraryTableRow.Height.Value!=0||!LibrarySettingsRow.Height.IsAuto||!LibrarySpareRow.Height.IsStar||rows.Count!=2)throw new InvalidOperationException("Library hide regression.");
            UpdateLayout();
            VerifyCompactSettings();
            FocusTable.IsChecked=true;
            if(LessonGrid.Visibility!=Visibility.Visible||!LibraryTableRow.Height.IsStar||LibrarySpareRow.Height.Value!=0)throw new InvalidOperationException("Library expand from hidden regression.");
            FocusTable.IsChecked=false;
            UpdateLayout();
            if (!SettingsExpander.IsExpanded || UrlColumn.Visibility != Visibility.Collapsed)
                throw new InvalidOperationException("Compact view not restored.");
            VerifyCompactSettings();
            var localFolder = Path.Combine(testRoot, "local");
            Directory.CreateDirectory(localFolder);
            for (int i = 1; i <= 7; i++)
                File.WriteAllText(Path.Combine(localFolder, $"{i:D3} - Aula {i:D3}.mp4"), $"synthetic {i}");
            rows.Clear();
            Destination.Text = localFolder;
            DirectDestination.IsChecked = true;
            ScanExisting(loadWhenEmpty: true);
            if (rows.Count != 7 || rows.Any(r => r.LocalPath == null || !string.IsNullOrEmpty(r.Url) || r.PercentValue != 100))
                throw new InvalidOperationException("Seven local MP4 rows were not loaded.");
            history = new DownloadHistory(Path.Combine(testRoot, "history"));
            const string sourceUrl = "https://example.com/a.m3u8?token=synthetic";
            var firstPath = rows[0].LocalPath!;
            if (!history.Save(firstPath, sourceUrl) || history.Read(firstPath) != sourceUrl)
                throw new InvalidOperationException("History roundtrip failed.");
            if (Directory.EnumerateFiles(Path.Combine(testRoot, "history")).Any(p => System.Text.Encoding.UTF8.GetString(File.ReadAllBytes(p)).Contains(sourceUrl)))
                throw new InvalidOperationException("History stores URL in plaintext.");
            rows.Clear();
            LoadLocalRows(localFolder);
            if (rows[0].Url != sourceUrl || rows.Skip(1).Any(r => !string.IsNullOrEmpty(r.Url)))
                throw new InvalidOperationException("History restored wrong URLs.");
            LessonGrid.SelectedCells.Clear();
            LessonGrid.SelectedCells.Add(new System.Windows.Controls.DataGridCellInfo(rows[0], LessonGrid.Columns[1]));
            LessonGrid.SelectedCells.Add(new System.Windows.Controls.DataGridCellInfo(rows[2], LessonGrid.Columns[1]));
            SelectedOnly.IsChecked = true;
            var subset = BatchManifest();
            if (!subset.Aulas.Select(a => a.Ordem).SequenceEqual(new[] { 1, 3 }))
                throw new InvalidOperationException("Batch selection failed.");
            var renamedSubset = CourseManifest.ApplyTitles(subset.Aulas, "Primeiro\nTerceiro");
            if (OrganizeFiles(localFolder, subset, renamedSubset, true) != 2 || history.Read(rows[0].LocalPath!) != sourceUrl || history.Read(firstPath) != null)
                throw new InvalidOperationException("Selected rename or history migration failed.");
            foreach (var row in rows.Where(r => r.Ordem == 1 || r.Ordem == 3))
                row.Titulo = renamedSubset.Single(a => a.Ordem == row.Ordem).Titulo;
            if (rows[1].Titulo != "Aula 002") throw new InvalidOperationException("Unselected row changed.");
            SelectedOnly.IsChecked = false;
            if (BatchManifest().Aulas.Count != 7) throw new InvalidOperationException("All-row batch failed.");
            // Invoke the actual two buttons, dismissing their dialogs after checking they opened.
            bool titlesOpened = false, modulesOpened = false;
            Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.ApplicationIdle, new Action(() =>
            {
                var dialog = OwnedWindows.OfType<TitlesWindow>().FirstOrDefault();
                if (dialog != null) { titlesOpened = true; dialog.Close(); }
            }));
            TitlesClick(this, new RoutedEventArgs());
            Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.ApplicationIdle, new Action(() =>
            {
                var dialog = OwnedWindows.OfType<ModulesWindow>().FirstOrDefault();
                if (dialog != null) { modulesOpened = true; dialog.Close(); }
            }));
            ModulesClick(this, new RoutedEventArgs());
            if (!titlesOpened || !modulesOpened) throw new InvalidOperationException("Local batch buttons did not open.");
            var local = Current(organize: true);
            var named = CourseManifest.ApplyTitles(local.Aulas, string.Join("\n", Enumerable.Range(1, 7).Select(i => $"Titulo {i}")));
            if (OrganizeFiles(localFolder, local, named, keepLocalFolder: true) != 7)
                throw new InvalidOperationException("Local title batch failed.");
            foreach (var row in rows) row.Titulo = named.Single(a => a.Ordem == row.Ordem).Titulo;
            local = Current(organize: true);
            var assigned = CourseManifest.ApplyModules(local.Aulas, "Modulo", 1, 1);
            if (OrganizeFiles(localFolder, local, assigned, keepLocalFolder: false) != 7)
                throw new InvalidOperationException("Local module move failed.");
            foreach (var row in rows) row.Modulo = assigned.Single(a => a.Ordem == row.Ordem).Modulo;
            ScanExisting();
            if (rows.Any(r => r.PercentValue != 100 || !File.Exists(r.LocalPath) || !r.LocalPath!.Contains("Modulo ")))
                throw new InvalidOperationException("Local file state lost after moving.");
            var finalPath = rows[0].LocalPath!;
            if (history.Read(finalPath) != sourceUrl) throw new InvalidOperationException("History lost on module move.");
            rows.Clear();
            LoadLocalRows(localFolder);
            if (rows[0].Url != sourceUrl) throw new InvalidOperationException("History lost on reload.");
            File.AppendAllText(finalPath, "changed");
            if (history.Read(finalPath) != null) throw new InvalidOperationException("Stale cache accepted.");
            VerifySubfolders(Path.Combine(testRoot, "Curso em pastas"));
            VerifyFolderChange(Path.Combine(testRoot, "Troca de pasta"));
            VerifyUnitedDownloads();
        }
        finally { if (Directory.Exists(testRoot)) Directory.Delete(testRoot, true); }
    }
    // Pasta raiz sem vídeos soltos: a escolha da pasta só pergunta; o pedido carrega todas as subpastas como módulos.
    private void VerifySubfolders(string folder)
    {
        void Require(bool ok, string message) { if (!ok) throw new InvalidOperationException($"Subfolders: {message} [{Summary.Text}]"); }
        foreach (var name in new[] { "Modulo 0 - Introdução/01 - Boas-vindas", "Modulo 1 - Back End/01 - API", "Modulo 1 - Back End/02 - RBAC" })
        {
            var path = Path.Combine(folder, name + ".mp4");
            Directory.CreateDirectory(Path.GetDirectoryName(path)!); File.WriteAllText(path, name);
        }
        rows.Clear(); localLibraryLoaded = false; CourseName.Text = "Curso anterior"; Destination.Text = folder; DirectDestination.IsChecked = false;
        ScanExisting(loadWhenEmpty: true);
        Require(rows.Count == 0 && !Direct, "loaded without asking");
        Require(LocalLibrary.SubfolderPrompt(Root(), CourseName.Text, Direct)?.Contains("3 vídeos em 2 subpastas") == true, "folder not offered");
        LoadWholeFolder(Root());
        Require(rows.Select(r => $"{r.Ordem} {r.Modulo}/{r.Titulo}").SequenceEqual(["1 Modulo 0 - Introdução/Boas-vindas", "2 Modulo 1 - Back End/API", "3 Modulo 1 - Back End/RBAC"])
            && rows.All(r => r.PercentValue == 100) && Direct && CourseName.Text == "Curso em pastas", "modules not loaded in order");
        ScanExisting(loadWhenEmpty: true);
        Require(rows.Count == 3 && rows.All(r => r.PercentValue == 100), "rescan lost the videos");
    }
    // Trocar a pasta não pode deixar aulas, nome do curso nem caixas marcadas da pasta anterior.
    private void VerifyFolderChange(string folder)
    {
        void Require(bool ok, string message) { if (!ok) throw new InvalidOperationException($"Folder change: {message} [{CourseName.Text}] [{Summary.Text}] [{string.Join(" | ", rows.Select(r => r.Titulo + ": " + r.Status))}]"); }
        void Video(string path) { path = Path.Combine(folder, path); Directory.CreateDirectory(Path.GetDirectoryName(path)!); File.WriteAllText(path, "sintético"); }
        void Go(string name) { Destination.Text = Path.Combine(folder, name); ScanExisting(loadWhenEmpty: true); }
        Video("Curso A/001 - Um.mp4"); Video("Curso A/002 - Dois.mp4"); Video("FastAPI/.compilados/Modulo 1.mp4"); Video("Em módulos/Modulo 1/01 - Aula.mp4");
        Directory.CreateDirectory(Path.Combine(folder, "Vazia"));
        void Import(params string[] titles)
        {
            Destination.Text = Path.Combine(folder, "Curso A"); DirectDestination.IsChecked = true;
            LoadManifest(new CourseManifest("Curso A", null, titles.Select((t, i) => new Lesson(i + 1, t, $"https://example.com/{i}.m3u8")).ToList()));
            Authorized.IsChecked = true;
        }
        Import("Um", "Dois");
        Require(rows.Count == 2 && rows.All(r => r.PercentValue == 100), "downloaded course not recognized");
        ScanExisting(loadWhenEmpty: true);
        Require(rows.Count == 2 && Authorized.IsChecked == true, "same folder must change nothing");
        Go("FastAPI/.compilados");
        Require(rows.Count == 1 && rows[0].Titulo == "Modulo 1" && CourseName.Text == "FastAPI" && Direct && Authorized.IsChecked == false, "previous course stayed");
        Authorized.IsChecked = true; Go("Vazia");
        Require(rows.Count == 0 && CourseName.Text == "" && !Direct && Authorized.IsChecked == false, "empty folder shows the previous course");
        Go("Curso A"); Require(rows.Count == 2 && Direct && CourseName.Text == "Curso A", "videos not loaded when coming back");
        Go("Em módulos"); Require(rows.Count == 0 && !Direct, "subfolders loaded without asking");
        Import("Um", "Dois", "Três"); Go("Vazia");
        Require(rows.Count == 3 && CourseName.Text == "Curso A" && Direct && Authorized.IsChecked == false, "list with a pending lesson must follow the new folder");
        // Verificar a pasta não pode esconder por que o download não andou.
        Import("Um", "Dois", "Três"); rows[2].Status = FailureReport.Status(new IOException("Motivo sintético.")); ScanExisting();
        Require(FailureReport.IsFailure(rows[2].Status) && rows[0].PercentValue == 100, "failure reason lost after checking the folder");
        // Pasta renomeada fora do Studio: o aviso pede a nova, e a tabela continua com links e módulos.
        Import("Um", "Dois"); foreach (var row in rows) row.Modulo = "Módulo 1";
        var renamed = Path.Combine(folder, "Curso renomeado"); Directory.Move(Path.Combine(folder, "Curso A"), renamed);
        string? asked = null, answer = null;
        askMovedFolder = missing => { asked = missing; return answer; };
        try
        {
            TracksClick(this, new RoutedEventArgs());
            Require(asked == Path.Combine(folder, "Curso A") && Summary.Text == MovedFolder.Canceled && rows.Count == 2, "missing folder not explained");
            answer = renamed;
            Require(FindMovedFolder() && Root() == renamed && rows.Count == 2 && rows.All(r => r.PercentValue == 100 && r.Url.Length > 0 && r.Modulo == "Módulo 1"), "table lost when the folder was renamed");
            asked = null; Require(FindMovedFolder() && asked == null, "existing folder must not ask");
            Destination.Text = Path.Combine(folder, "Curso A"); answer = Path.Combine(folder, "FastAPI", ".compilados");
            Require(FindMovedFolder() && rows.Count == 1 && CourseName.Text == "FastAPI", "another course must replace the table");
        }
        finally { askMovedFolder = null; }
        rows.Clear();
    }
    // Baixa e une um curso sintético: as aulas ficam em .aulas até a união e só elas são apagadas.
    private void VerifyUnitedDownloads()
    {
        void Require(bool ok, string message) { if (!ok) throw new InvalidOperationException($"United downloads: {message} [{Summary.Text}] [{string.Join(" | ", rows.Select(r => r.Status))}]"); }
        void Start()
        {
            // Espera pela própria fila. Um DispatcherTimer aqui às vezes não disparava quando não sobrava
            // nenhuma outra mensagem na janela, e a verificação ficava parada para sempre.
            var run = StartAsync();
            if (!run.IsCompleted)
            {
                var frame = new System.Windows.Threading.DispatcherFrame();
                run.ContinueWith(_ => frame.Continue = false, TaskScheduler.Default);
                System.Windows.Threading.Dispatcher.PushFrame(frame);
            }
            run.GetAwaiter().GetResult();
            Require(cancellation == null, "queue still running after it finished.");
        }
        string ffmpeg;
        try { ffmpeg = EnginePaths.ResolveFFmpeg(); }
        catch (FileNotFoundException) { return; }
        using var fixture = Task.Run(() => UnitedDownloadsFixture.CreateAsync(ffmpeg)).GetAwaiter().GetResult();
        Require(!KeepLessons.IsEnabled && KeepLessons.IsChecked == false, "option should start off and disabled.");
        rows.Clear(); Destination.Text = fixture.Root; DirectDestination.IsChecked = false; CourseName.Text = ModuleName.Text = "";
        ModuleFolders.IsChecked = false;
        LoadManifest(fixture.Manifest); Authorized.IsChecked = true;
        OutputMode.SelectedIndex = 1;
        Require(KeepLessons.IsEnabled, "option disabled with a single MP4.");
        Start();
        Require(Summary.Text.Contains(UnitedDownloads.PendingNotice) && File.Exists(fixture.Temporary(2)) && !File.Exists(fixture.Lesson(2)) && !Directory.Exists(Path.GetDirectoryName(fixture.United("x"))), "failed queue must keep the lessons and unite nothing.");
        fixture.LastAvailable = true; var before = fixture.Requests;
        Start();
        Require(File.Exists(fixture.United("001 - Um")) && File.Exists(fixture.United("002 - Dois")) && File.Exists(fixture.Lesson(1)) && !File.Exists(fixture.Lesson(2)) && !Directory.Exists(Path.GetDirectoryName(fixture.Temporary(2))), "only the union and the user's own video should remain.");
        Require(fixture.Requests > before && rows[1].Status == UnitedDownloads.UnitedStatus && rows[1].LocalPath == null, "row state after the union.");
        before = fixture.Requests; ScanExisting();
        Require(rows[2].Status == UnitedDownloads.UnitedStatus && GetUploadRows().Single().Path == fixture.Lesson(1), "scan after the union.");
        Start();
        Require(Summary.Text == UnitedDownloads.AlreadyUnited && fixture.Requests == before, "united course downloaded again.");
        OutputMode.SelectedIndex = 2; KeepLessons.IsChecked = true;
        Start();
        Require(File.Exists(fixture.United("Curso - Curso completo")) && Enumerable.Range(1, 3).All(i => File.Exists(fixture.Lesson(i))), "lessons should stay when asked.");
        // Outra lista na mesma pasta: número igual não é o mesmo vídeo, e o link já baixado com outro nome não baixa de novo.
        OutputMode.SelectedIndex = 0; Directory.Delete(Path.GetDirectoryName(fixture.United("x"))!, true);
        LoadManifest(fixture.Manifest with { Aulas = [new(1, "Vídeo novo", fixture.Manifest.Aulas[0].Url + "?novo"), new(2, "Outro título", fixture.Manifest.Aulas[2].Url)] }); Authorized.IsChecked = true;
        Require(rows[0].Status == "Na fila" && rows[1].PercentValue == 100 && rows[1].LocalPath == fixture.Lesson(3), "downloaded link not recognized.");
        Start();
        Require(File.Exists(Path.Combine(fixture.Course, "001 - Vídeo novo.mp4")) && !File.Exists(Path.Combine(fixture.Course, "002 - Outro título.mp4")) && Summary.Text.Contains(ExistingVideos.SkippedNotice(1)), "only the missing video should be downloaded.");
        OutputMode.SelectedIndex = 0; KeepLessons.IsChecked = false; rows.Clear();
    }
    // Fechar e reabrir (é o que a atualização faz) precisa trazer de volta aulas pendentes, edições e links.
    private void VerifySavedTable(string folder)
    {
        var before = rows.Select(r => r.ToLesson()).ToList();
        var (course, module) = (CourseName.Text, ModuleName.Text);
        Directory.CreateDirectory(folder);
        try
        {
            tableStore = OpenTableStore(folder);
            rows[0].Titulo = "Título editado"; ModuleName.Text = "Módulo salvo"; DownloadFormat.SelectedIndex = 1;
            var expected = rows.Select(r => r.ToLesson()).ToList();
            if (!SaveTable()) throw new InvalidOperationException("Table was not saved.");
            tableStore = OpenTableStore(folder);
            rows.Clear(); CourseName.Text = ModuleName.Text = ""; DownloadFormat.SelectedIndex = 0;
            RestoreTable(); ScanExisting(loadWhenEmpty: true);
            if (!rows.Select(r => r.ToLesson()).SequenceEqual(expected) || CourseName.Text != course || ModuleName.Text != "Módulo salvo" || DownloadFormat.SelectedIndex != 1 || rows.Any(r => r.Status != "Na fila"))
                throw new InvalidOperationException("Library table lost after reopening.");
            File.WriteAllText(Path.Combine(folder, SavedTableStore.FileName), "corrompido");
            RestoreTable(); SaveTable();
            if (!tableUnreadable || File.ReadAllText(Path.Combine(folder, SavedTableStore.FileName)) != "corrompido")
                throw new InvalidOperationException("Unreadable table was overwritten.");
            ClearTable(); SaveTable();
            if (tableStore.Exists) throw new InvalidOperationException("Cleared table kept on disk.");
        }
        finally
        {
            tableStore = null; tableUnreadable = false; tableTimer.Stop();
            LoadManifest(new CourseManifest(course, module, before)); DownloadFormat.SelectedIndex = 0;
        }
        Console.WriteLine("PASS: library table restored after reopening");
    }
    private void VerifyExtraWindow(string folder)
    {
        var (savedDestination,savedDirect,savedRows,savedTitle)=(Destination.Text,DirectDestination.IsChecked,rows.Count,Title);
        themeReady=false;
        try
        {
            Destination.Text=Path.Combine(folder,"Curso A");DirectDestination.IsChecked=true;
            var second=OpenExtraWindow(this);second.ShowInTaskbar=false;second.Show();second.UpdateLayout();WindowsUiRegression.VerifyResize(second);
            var third=second.Main.OpenExtraWindow(second);third.ShowInTaskbar=false;third.Show();
            if(second.windowNumber!=2||third.windowNumber!=3||third.primary!=this||extraWindows.Count!=2)throw new InvalidOperationException("Extra window numbering failed.");
            if(second.Destination.Text!=folder||second.Direct||second.rows.Count!=0||second.StudioTabs.Items.Count!=3||!second.StudioTabs.Items.Contains(second.PublicationTab)||!second.ThemeToggle.IsVisible||!second.UpdatesHeader.IsVisible||!second.NewWindowButton.IsVisible||Title!=savedTitle)
                throw new InvalidOperationException("Extra window initial state failed.");
            second.LoadManifest(new CourseManifest("Curso B",null,[new Lesson(1,"Aula","https://example.com/z.mp4")]));
            if(rows.Count!=savedRows||third.rows.Count!=0)throw new InvalidOperationException("Extra windows share the lesson list.");
            var manifest=second.Current();
            using(DestinationClaims.Claim(manifest,second.Root(),false))
            {
                using(DestinationClaims.Claim([Path.Combine(folder,"Curso A")])){}
                try{using var same=DestinationClaims.Claim(manifest,second.Root(),false);throw new InvalidOperationException("Same folder accepted twice.");}catch(FormatException){}
            }
            // Uma captura por janela, ao mesmo tempo; clicar de novo na mesma janela só traz a dela para a frente.
            CaptureClick(this,new RoutedEventArgs());second.CaptureClick(second,new RoutedEventArgs());
            var (mine,hers)=(captureWindow,second.captureWindow);second.CaptureClick(second,new RoutedEventArgs());
            if(mine==null||hers==null||mine==hers||hers.Owner!=null||second.captureWindow!=hers)throw new InvalidOperationException("Extra window does not have its own capture.");
            mine.Close();hers.Close();
            if(captureWindow!=null||second.captureWindow!=null)throw new InvalidOperationException("Closed capture still tracked.");
            // A leitura do site bloqueia só a janela que a abriu.
            var tracks=new TracksWindow(InstalledVersion,folder,[],Path.Combine(folder,"catalogo.json")){Owner=second,ShowInTaskbar=false};
            second.OpenTracks(tracks);second.Close();
            if(second.IsEnabled||!IsEnabled||!ExtraWindowBusy||!extraWindows.Contains(second))throw new InvalidOperationException("Reading dialog must block only its own window.");
            tracks.Close();
            if(!second.IsEnabled||ExtraWindowBusy)throw new InvalidOperationException("Window still blocked after the reading dialog.");
            var tab=StudioTabs.SelectedItem;second.UpdatesOpenClick(second,new RoutedEventArgs());
            if(StudioTabs.SelectedItem!=SettingsTab)throw new InvalidOperationException("Updates of an extra window did not open the main settings.");
            StudioTabs.SelectedItem=tab;
            third.Close();second.cancellation=new();
            if(!ExtraWindowBusy)throw new InvalidOperationException("Busy extra window not detected.");
            second.cancellation.Dispose();second.cancellation=null;second.Close();
            if(extraWindows.Count!=0)throw new InvalidOperationException("Closed extra window still tracked.");
        }
        finally{Destination.Text=savedDestination;DirectDestination.IsChecked=savedDirect;themeReady=true;}
        Console.WriteLine("PASS: extra windows with independent lists, folders and folder reservation");
    }
    /// <summary>Minimizar o Studio não leva a captura junto, e fechar com trabalho em andamento não o interrompe.</summary>
    private void VerifyBackground()
    {
        static void Require(bool ok,string message){if(!ok)throw new InvalidOperationException("Background: "+message);}
        void Pump(){for(var i=0;i<10;i++){Dispatcher.Invoke(System.Windows.Threading.DispatcherPriority.ApplicationIdle,new Action(()=>{}));Thread.Sleep(20);}}
        var (state,notices)=(WindowState,new List<string>());
        using(var native=new NotifyIcon(()=>{},()=>{}))Console.WriteLine("Notification area icon accepted: "+native.Show());
        var show=Tray.ShowIcon;Tray.Notify=notices.Add;
        try
        {
            WindowState=WindowState.Normal;Pump();
            CaptureClick(this,new RoutedEventArgs());DetectClick(this,new RoutedEventArgs());Pump();
            var capture=captureWindow!;
            Require(capture.Owner==null&&detectWindow==null,"capture still tied to the Studio window");
            var center=new Point(capture.Left+capture.ActualWidth/2-Left-ActualWidth/2,capture.Top+capture.ActualHeight/2-Top-ActualHeight/2);
            Require(Math.Abs(center.X)<60&&Math.Abs(center.Y)<60,"capture not opened over the Studio: "+center);
            WindowState=WindowState.Minimized;Pump();
            Require(WindowFocus.IsShown(capture)&&capture.WindowState==WindowState.Normal,"capture minimized with the Studio");
            WindowState=WindowState.Normal;Pump();
            capture.WindowState=WindowState.Minimized;Pump();
            Require(WindowState==WindowState.Normal&&WindowFocus.IsShown(this),"Studio minimized with the capture");
            capture.WindowState=WindowState.Normal;Pump();

            var work=cancellation=new();
            Tray.ShowIcon=()=>false;Close();Pump();
            Require(IsVisible&&!Tray.Active&&WindowState==WindowState.Minimized,"Studio hidden on a system without tray icons");
            WindowState=WindowState.Normal;capture.WindowState=WindowState.Normal;Pump();
            Tray.ShowIcon=()=>true;Close();Pump();
            Require(!IsVisible&&!capture.IsVisible&&Tray.Active&&!work.IsCancellationRequested,"closing the window interrupted the work");
            Require(notices.SequenceEqual([BackgroundMode.Started(BackgroundWork.Download)]),"notice: "+string.Join(" | ",notices));
            ShowAgain();Pump();
            Require(IsVisible&&capture.IsVisible&&!Tray.Active&&WindowState==WindowState.Normal,"Studio did not come back from the background");
            Close();Pump();capture.Close();Pump();
            Require(IsVisible&&!Tray.Active&&captureWindow==null,"Studio still hidden after the capture ended");

            var second=OpenExtraWindow(this);second.ShowInTaskbar=false;second.Show();second.cancellation=new();second.Close();Pump();
            Require(IsVisible&&!second.IsVisible&&extraWindows.Contains(second),"closing an extra window must hide only that window");
            second.cancellation.Dispose();second.cancellation=null;
            ShowAgain();Pump();Require(second.IsVisible,"extra window did not come back");
            second.Close();Pump();Require(extraWindows.Count==0,"idle extra window must close");
        }
        finally{cancellation?.Dispose();cancellation=null;captureWindow?.Close();Tray.ShowIcon=show;tray?.Dispose();tray=null;WindowState=state;Pump();}
        Console.WriteLine("PASS: independent capture window and work kept in the background");
    }
    private static System.Windows.Controls.ProgressBar? FindProgressBar(DependencyObject element)
    {
        if (element is System.Windows.Controls.ProgressBar bar) return bar;
        for (int i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(element); i++)
            if (FindProgressBar(System.Windows.Media.VisualTreeHelper.GetChild(element, i)) is { } found)
                return found;
        return null;
    }

    private void DetailsChanged(object sender, RoutedEventArgs e)
    {
        if (UrlColumn == null || SpeedColumn == null || EtaColumn == null) return;
        var visibility = ShowDetails.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        UrlColumn.Visibility = SpeedColumn.Visibility = EtaColumn.Visibility = visibility;
    }
    private void FocusChanged(object sender, RoutedEventArgs e)
    {
        if (SettingsExpander == null || FocusTable == null) return;
        var expanded = FocusTable.IsChecked == true;
        if(expanded)SetTableHidden(false);
        SettingsExpander.IsExpanded = !expanded;
        SettingsPanel.Visibility = expanded ? Visibility.Collapsed : Visibility.Visible;
        LibrarySettingsScroll.Visibility=SettingsPanel.Visibility;
        FocusTable.Content = expanded ? "Restaurar configurações" : "Expandir tabela";
    }
    private void SetTableHidden(bool hidden)
    {
        if(LessonGrid==null||HideTable==null||LibraryTableRow==null||LibrarySettingsRow==null)return;
        LessonGrid.Visibility=hidden?Visibility.Collapsed:Visibility.Visible;
        LibraryTableRow.Height=hidden?new GridLength(0):new GridLength(1,GridUnitType.Star);
        LibrarySettingsRow.Height=GridLength.Auto;
        LibrarySpareRow.Height=hidden?new GridLength(1,GridUnitType.Star):new GridLength(0);
        ResizeLibrarySettings();
        HideTable.Content=hidden?"Mostrar tabela":"Ocultar tabela";
    }
    private void VerifyCompactSettings()
    {
        SettingsExpander.IsExpanded=true;UpdateLayout();
        var openHeight=SettingsPanel.ActualHeight;
        SettingsExpander.IsExpanded=false;UpdateLayout();
        Dispatcher.Invoke(System.Windows.Threading.DispatcherPriority.ApplicationIdle,new Action(()=>{}));UpdateLayout();
        var closedHeight=SettingsPanel.ActualHeight;
        if(closedHeight>90||openHeight-closedHeight<20||LibrarySettingsRow.ActualHeight>closedHeight+16)
            throw new InvalidOperationException($"Course settings reserve unused height: {openHeight:0.0} -> {closedHeight:0.0}, row {LibrarySettingsRow.ActualHeight:0.0}.");
        SettingsExpander.IsExpanded=true;UpdateLayout();
        if(SettingsPanel.ActualHeight<=closedHeight+20)throw new InvalidOperationException("Course settings did not reopen.");
        Console.WriteLine($"PASS: compact course settings {openHeight:0.0} -> {closedHeight:0.0} DIP");
    }
    private const double SettingsFrameChrome=18;
    private void ResizeLibrarySettings()
    {
        if(LibrarySettingsScroll==null||LibraryToolsScroll==null||LibraryFooterScroll==null||LibraryLayout==null||LibraryViewRow==null||LessonGrid==null||LibraryFooterActions==null)return;
        var height=LibraryLayout.ActualHeight;
        if(height<=0)return;
        // Reserve the fixed download actions, view controls, and a usable table.
        var viewHeight=LibraryViewRow.ActualHeight;
        var actionsHeight=LibraryFooterActions.ActualHeight+12;
        var reserve=LessonGrid.Visibility==Visibility.Collapsed?0:80;
        var budget=Math.Max(0,height-viewHeight-actionsHeight-reserve);
        // Allocate full command rows when possible; status can scroll but actions stay pinned.
        var status=Math.Clamp(budget*0.19,34,112);
        var tools=Math.Clamp(budget*0.38,45,160);
        LibraryToolsScroll.MaxHeight=tools;
        LibraryFooterScroll.MaxHeight=status;
        var remaining=Math.Max(42,budget-tools-status);
        // Wide/tall windows should show the entire form rather than a fixed percentage.
        var limit=LessonGrid.Visibility==Visibility.Collapsed
            ?Math.Max(48,height-viewHeight-actionsHeight-LibraryToolsScroll.ActualHeight-LibraryFooterScroll.ActualHeight)
            :remaining;
        // The rounded settings frame sits outside the scroller (padding + bottom margin).
        limit=Math.Max(42,limit-SettingsFrameChrome);
        if(Math.Abs(LibrarySettingsScroll.MaxHeight-limit)>0.5||double.IsPositiveInfinity(LibrarySettingsScroll.MaxHeight))LibrarySettingsScroll.MaxHeight=limit;
    }
    private void HideTableClick(object sender,RoutedEventArgs e)
    {
        var hidden=LessonGrid.Visibility!=Visibility.Collapsed;
        if(hidden)
        {
            if(!LessonGrid.CommitEdit(System.Windows.Controls.DataGridEditingUnit.Cell,true)||!LessonGrid.CommitEdit(System.Windows.Controls.DataGridEditingUnit.Row,true))return;
            FocusTable.IsChecked=false;
        }
        SetTableHidden(hidden);
    }
    private int? DownloadLimit()
    {
        var text = Concurrency.Text.Trim();
        if (text.Equals("Ilimitado", StringComparison.OrdinalIgnoreCase)) return null;
        return int.TryParse(text, out int value) && value > 0 ? value : throw new FormatException("Informe um número positivo ou Ilimitado.");
    }
    private void PasteClick(object sender, RoutedEventArgs e)
    {
        Try(() =>
        {
            string initial = "";
            try { if (Clipboard.ContainsText()) initial = Clipboard.GetText(); }
            catch (System.Runtime.InteropServices.ExternalException) { }
            var dialog = new PasteWindow("", initial, RemoveDuplicates) { Owner = this };
            if (dialog.ShowDialog() != true || dialog.Result == null) return;
            LoadManifest(NewList(dialog.Result));
        });
    }
    private void TitlesClick(object sender, RoutedEventArgs e)
    {
        Try(() =>
        {
            var manifest = BatchManifest();
            var dialog = new TitlesWindow(manifest.Aulas, SelectedOnly.IsChecked == true) { Owner = this };
            if (dialog.ShowDialog() != true || dialog.Result == null) return;
            var renamed = dialog.Result.ToDictionary(a => a.Ordem);
            int moved = 0;
            string? directory = null;
            if (dialog.RenameFiles)
            {
                if (string.IsNullOrWhiteSpace(Destination.Text)) throw new FormatException("Informe a pasta de destino.");
                directory = Root();
                if (MessageBox.Show(this, "Confirme a ordem e a pasta dos arquivos:\n" + directory +
                    "\n\nOs MP4 que correspondem aos nomes antigos serão renomeados sem sobrescrever arquivos. Continuar?",
                    "Renomear arquivos existentes", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes) return;
                moved = OrganizeFiles(directory, manifest, dialog.Result, keepLocalFolder: true);
            }
            foreach (var row in rows.Where(r => renamed.ContainsKey(r.Ordem)))
            {
                if (row.Titulo == renamed[row.Ordem].Titulo) continue;
                row.Titulo = renamed[row.Ordem].Titulo;
                var exists = directory != null && File.Exists(ExistingVideos.Locate(directory, manifest, row.ToLesson(), Direct, DownloadExtension));
                row.Status = exists ? "Já existe (ignorado)" : "Na fila";
                row.ResetTelemetry(completed: exists);
            }
            LessonGrid.Items.Refresh();
            ScanExisting();
            Summary.Text = $"{renamed.Count} títulos associados por ordem. " +
                (dialog.RenameFiles ? $"{moved} arquivos renomeados." : "Arquivos já baixados não foram renomeados.");
        });
    }

    private void ExportClick(object sender, RoutedEventArgs e)
    {
        Try(() =>
        {
            var manifest = Current(organize: true);
            var paths = rows.Where(r => r.LocalPath != null).ToDictionary(r => r.Ordem, r => r.LocalPath);
            var dialog = new SaveFileDialog { Filter = "JSON|*.json", FileName = CourseJson.SuggestedFile(CourseName.Text) };
            if (paths.Count > 0 && Directory.Exists(Root())) dialog.InitialDirectory = Root();
            if (dialog.ShowDialog() != true) return;
            manifest = LocalFiles.ForExport(manifest, Path.GetDirectoryName(dialog.FileName)!, a => paths.GetValueOrDefault(a.Ordem));
            File.WriteAllText(dialog.FileName, JsonSerializer.Serialize(manifest.WithoutCapturedHeaders(), new JsonSerializerOptions { WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase }));
        });
    }
    private void RemoveClick(object sender, RoutedEventArgs e)
    {
        foreach (var row in SelectedRows()) rows.Remove(row);
        ScanExisting(); UpdateSelectionLabel();
    }
    private void ClearTableClick(object sender, RoutedEventArgs e)
    {
        var active = rows.Count(r => r.Status.StartsWith("Baixando", StringComparison.Ordinal) || r.Status == "Pausado" || LiveStreams.IsRecordingStatus(r.Status));
        if (TableCleanup.LibraryBlocker(cancellation != null, active) is string blocker) { Summary.Text = blocker; return; }
        if (rows.Count == 0) { Summary.Text = "A tabela já está vazia."; return; }
        if (MessageBox.Show(this, TableCleanup.LibraryPrompt(rows.Count, rows.Count(r => r.LocalPath == null)), "Limpar tabela",
            MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes) return;
        ClearTable();
    }
    internal void ClearTable()
    {
        if (cancellation != null) return;
        var total = rows.Count;
        tableUnreadable = false;
        LessonGrid.UnselectAllCells(); LessonGrid.UnselectAll(); rows.Clear(); localLibraryLoaded = false;
        // O nome e o módulo são do curso que saiu; a pasta de destino é escolha do usuário e fica.
        CourseName.Text = ModuleName.Text = ""; tableNames = default; SaveDestination();
        try { clearedRoot = Root(); } catch (Exception ex) when (ex is FormatException or ArgumentException) { clearedRoot = ""; }
        ExistingSummary.Text = "Lista vazia; use Carregar vídeos da pasta para recuperar os arquivos.";
        UpdateSelectionLabel(); RefreshMetrics();
        Summary.Text = TableCleanup.LibraryDone(total).Replace("Carregar MP4 da pasta", "Carregar vídeos da pasta");
    }
    private void OpenClick(object sender, RoutedEventArgs e)
    {
        Try(() =>
        {
            var path = Root();
            if (!Directory.Exists(path)) throw new DirectoryNotFoundException("A pasta ainda não existe.");
            Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
        });
    }
    private CompilationMode SelectedCompilation => (CompilationMode)OutputMode.SelectedIndex;
    private int CompilationHeight => CompilationQuality.SelectedIndex == 1 ? 720 : 1080;
    private void OutputModeChanged(object sender, RoutedEventArgs e) { if (KeepLessons != null) KeepLessons.IsEnabled = SelectedCompilation != CompilationMode.Separate; }
    /// <summary>As aulas guardadas para uma união passam para a pasta do curso, com o histórico de links.</summary>
    private void ReleaseLessons(CourseManifest manifest, string root, bool direct)
    {
        foreach (var (from, to) in UnitedDownloads.Release(manifest, root, direct, rows.Where(r => r.LocalPath != null).ToDictionary(r => r.Ordem, r => r.LocalPath!)))
        {
            foreach (var row in rows.Where(r => string.Equals(r.LocalPath, from, StringComparison.OrdinalIgnoreCase))) row.LocalPath = to;
            if (rows.FirstOrDefault(r => CourseManifest.FileStem(r.ToLesson()) == Path.GetFileNameWithoutExtension(to)) is { } lesson) history.Save(to, lesson.Url);
            history.Forget(from);
        }
    }
    /// <summary>"Por módulo" numa lista sem módulos: pergunta quais são, em vez de juntar o curso inteiro. Null se o usuário desistir.</summary>
    private CourseManifest? WithCompilationModules(CourseManifest manifest, CompilationMode mode)
    {
        if (!VideoCompiler.NeedsModules(manifest, mode)) return manifest;
        var dialog = new ModulesWindow(manifest.Aulas, forUnion: true) { Owner = this };
        if (dialog.ShowDialog() != true || dialog.Result == null)
        {
            Summary.Text = VideoCompiler.ModulesMissing;
            if (dialog.FetchModules) OpenCapture(listOnly: true);
            return null;
        }
        SetModules(dialog.Result);
        return manifest with { Aulas = dialog.Result };
    }
    /// <param name="wholeList">A lista inteira, e não uma seleção: pula o que já foi unido e trata as aulas de .aulas como temporárias.</param>
    private async Task CompileFiles(CourseManifest manifest, string root, bool direct, CompilationMode mode, int height, CancellationToken token, bool wholeList = true)
    {
        var jobs = UnitedDownloads.Pending(manifest, root, direct, mode, lesson =>
        {
            var row = rows.Single(r => r.Ordem == lesson.Ordem);
            var path = row.LocalPath ?? ExistingVideos.Locate(root, manifest, lesson, direct, DownloadExtension);
            if (!LocalLibrary.IsInside(root,path) || !ExistingVideos.IsUsable(path))
                throw new IOException($"Vídeo {lesson.Ordem}: MP4 ausente. Conclua os downloads antes de unir.");
            return path;
        }, wholeList);
        if (wholeList && jobs.Count == 0) { Summary.Text = UnitedDownloads.AlreadyUnited; return; }
        if (!wholeList && UnitedDownloads.Find(manifest, root, direct, mode, wholeList: false).Count > 0)
            throw new IOException("Já existe um compilado com o nome previsto. Renomeie ou mova o arquivo existente antes de gerar outro.");
        var ffmpeg = EnginePaths.ResolveFFmpeg();
        PauseButton.IsEnabled = ResumeButton.IsEnabled = StopLiveButton.IsEnabled = false;
        var clean = wholeList && KeepLessons.IsChecked != true;
        int removed = 0, left = 0, unverified = 0;
        var compiling = true;
        ShowTotal(OverallProgress.Joining(null)); Progress.IsIndeterminate = true;
        try
        {
            for (int i = 0; i < jobs.Count; i++)
            {
                var prefix = $"Compilado {i+1}/{jobs.Count}: ";
                var progress = new Progress<CompilationProgress>(s =>
                {
                    if (token.IsCancellationRequested || !compiling) return;
                    Summary.Text = prefix + s.Message;
                    ShowCounters(s.Metrics);
                    Progress.IsIndeterminate = s.Percent == null;
                    ShowTotal(OverallProgress.Joining(s.Percent));
                });
                await VideoCompiler.CompileAsync(ffmpeg,jobs[i],height,token,progress);
                if (!clean) continue;
                // Módulo a módulo: libera espaço e, se a operação parar aqui, o que já foi unido não volta a ser baixado.
                var gone = await UnitedDownloads.RemoveLessonsAsync(ffmpeg,jobs[i],manifest,root,direct);
                if (gone == null) unverified++;
                removed += gone?.Count ?? 0;
                left += jobs[i].Inputs.Count(input => UnitedDownloads.IsTemporary(input.Path) && File.Exists(input.Path));
                foreach (var path in gone ?? []) history.Forget(path);
                foreach (var input in jobs[i].Inputs.Where(input => !File.Exists(input.Path)))
                {
                    var row = rows.Single(r => r.Ordem == input.Lesson.Ordem);
                    row.LocalPath = null; row.Status = UnitedDownloads.UnitedStatus; row.ResetTelemetry(completed: true);
                }
                ScheduleTableSave();
            }
            compiling = false;
            Summary.Text = UnitedDownloads.Summary(jobs.Count, removed, left, unverified);
        }
        finally
        {
            compiling = false;
            Progress.IsIndeterminate = false;
            ShowCounters();
        }
    }
    private async void CompileExistingClick(object sender, RoutedEventArgs e)
    {
        if (cancellation != null) return;
        try
        {
            var mode = SelectedCompilation;
            if (mode == CompilationMode.Separate) throw new FormatException("Selecione MP4 único por módulo ou MP4 único do curso.");
            if (WithCompilationModules(BatchManifest(), mode) is not { } manifest) return;
            var root = Root(); var direct = Direct; var height = CompilationHeight;
            var wholeList = manifest.Aulas.Count == rows.Count;
            var originals = wholeList && KeepLessons.IsChecked != true && Directory.Exists(UnitedDownloads.Folder(manifest, root, direct))
                ? "Os vídeos baixados só para esta união saem depois que o MP4 unido for conferido. Os outros MP4 serão preservados." : "Os MP4 originais serão preservados.";
            if (MessageBox.Show(this, $"Unir {manifest.Aulas.Count} vídeos locais em {height}p?\n\nSerá gerado: {VideoCompiler.Describe(manifest, mode)}.\n\n{originals} A conversão pode consumir espaço e CPU.", "Compilar vídeos", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes) return;
            using var claim = DestinationClaims.Claim(manifest, root, direct);
            cancellation = new(); SetBusy(true);
            if (wholeList && KeepLessons.IsChecked == true) ReleaseLessons(manifest, root, direct);
            await CompileFiles(manifest,root,direct,mode,height,cancellation.Token,wholeList);
        }
        catch (OperationCanceledException) { Summary.Text = "Compilação cancelada. Vídeos individuais preservados."; }
        catch (Exception ex) { MessageBox.Show(ex.Message,"Video Downloader Studio",MessageBoxButton.OK,MessageBoxImage.Warning); }
        finally { cancellation?.Dispose(); cancellation = null; SetBusy(false); }
    }

    private async void StartClick(object sender, RoutedEventArgs e) => await StartAsync();
    private async Task StartAsync()
    {
        if (cancellation != null) return;
        var local = rows.Count > 0 && rows.All(r => r.LocalPath != null && !UnitedDownloads.IsTemporary(r.LocalPath) && (string.IsNullOrWhiteSpace(r.Url) || HasFile(r)));
        if (local && SelectedCompilation != CompilationMode.Separate) { CompileExistingClick(this,new RoutedEventArgs()); return; }
        try
        {
            if (local) { ScanExisting(); Summary.Text = "Lista de vídeos locais. Use os botões de organização; não é necessário baixar novamente."; return; }
            if (Authorized.IsChecked != true) throw new InvalidOperationException("Confirme as autorizações antes de iniciar.");
            if (rows.Any(r => string.IsNullOrWhiteSpace(r.Url))) throw new FormatException("Há vídeos sem link na lista. Para juntar os vídeos que já estão na pasta, use Unir vídeos existentes.");
            if (string.IsNullOrWhiteSpace(Destination.Text)) throw new FormatException("Informe a pasta de destino.");
            var mode = SelectedCompilation;
            if (WithCompilationModules(Current(), mode) is not { } manifest) return;
            var root = Root();
            var direct = Direct;
            var height = CompilationHeight; var format = SelectedFormat;
            using var claim = DestinationClaims.Claim(manifest, root, direct);
            OutputFormats.EnsureCompatible(format, mode, manifest.Aulas.Select(a => a.Url));
            // Com MP4 único, as aulas são temporárias, a não ser que o usuário peça para ficar com elas.
            var temporary = mode != CompilationMode.Separate && KeepLessons.IsChecked != true;
            if (!temporary) ReleaseLessons(manifest, root, direct);
            var united = temporary ? UnitedDownloads.Find(manifest, root, direct, mode) : [];
            LinkDownloaded(manifest, root, direct, OutputFormats.Extension(format));
            var owned = OwnedFiles();
            // Depois de mudar a ordem, o arquivo da aula continua com o número antigo no nome: vale o caminho guardado.
            var linked = rows.Where(r => HasFile(r, root) && string.Equals(Path.GetExtension(r.LocalPath), OutputFormats.Extension(format), StringComparison.OrdinalIgnoreCase)).ToDictionary(r => r.Ordem, r => r.LocalPath!);
            var existing = manifest.Aulas.ToDictionary(a => a.Ordem, a => linked.TryGetValue(a.Ordem, out var path) ? new VideoMatch(path, true, a.Titulo)
                : ExistingVideos.Find(root, manifest, a, direct, OutputFormats.Extension(format), owned));
            bool Done(int order) => existing[order]?.Exact == true || united.ContainsKey(order);
            var skipped = ExistingVideos.SkippedNotice(existing.Keys.Count(Done));
            if (existing.Keys.All(Done))
            {
                var remaining = PruneWorkspaces(manifest, root, direct); ScanExisting();
                Summary.Text = "Todos os vídeos já existem no destino. Nenhum download necessário." + WorkspaceNotice(remaining);
                if (mode != CompilationMode.Separate)
                {
                    cancellation = new(); SetBusy(true);
                    await CompileFiles(manifest,root,direct,mode,height,cancellation.Token);
                }
                return;
            }
            foreach (var lesson in manifest.Aulas.Where(a => !Done(a.Ordem)))
                ExistingVideos.EnsureNotOwned(UnitedDownloads.Destination(manifest, root, lesson, direct, temporary), lesson, owned, OutputFormats.Extension(format));
            var kinds=manifest.Aulas.Select(a=>MediaSources.Classify(a.Url,a.Tipo)).ToHashSet();
            // DASH só precisa do N_m3u8DL-RE se for ao vivo: sem ele, o VOD continua pelo FFmpeg.
            var downloaderPath=kinds.Contains(MediaKind.Hls)||kinds.Contains(MediaKind.Unknown)?EnginePaths.ResolveDownloader():
                kinds.Contains(MediaKind.Dash)?EnginePaths.TryResolveDownloader():"";
            // yt-dlp: obrigatório para YouTube e páginas; opcional para links sem extensão (só se o link for uma página).
            string? ytDlp=null;
            if(kinds.Overlaps([MediaKind.YouTube,MediaKind.Page]))ytDlp=EnginePaths.ResolveTool("yt-dlp.exe","COURSE_STUDIO_YTDLP");
            else if(kinds.Contains(MediaKind.Unknown))try{ytDlp=EnginePaths.ResolveTool("yt-dlp.exe","COURSE_STUDIO_YTDLP");}catch(FileNotFoundException){}
            YouTubePace.Shared.Restart();
            var engine = new DownloadEngine(downloaderPath,EnginePaths.ResolveFFmpeg(),ytDlp);
            var selected = rows.ToDictionary(r => r.Ordem);
            var limit = DownloadLimit();
            if ((!limit.HasValue || limit > 8) && MessageBox.Show(
                "Muitos downloads simultâneos podem sobrecarregar a máquina, a rede e o servidor. Continue somente com permissão e respeite os limites do serviço. Deseja prosseguir?",
                "Concorrência alta", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes) return;
            string? maxSpeed = null;
            if (!string.IsNullOrWhiteSpace(SpeedLimit.Text))
            {
                if (!int.TryParse(SpeedLimit.Text, out int mbps) || mbps <= 0) throw new FormatException("Informe um limite inteiro positivo em Mbps.");
                maxSpeed = mbps.ToString(System.Globalization.CultureInfo.InvariantCulture) + "M";
            }
            int retries = Math.Max(0, RetryCount.SelectedIndex);
            historyFailures = 0;
            var connections = DownloadConnections.PerDownload(limit, manifest.Aulas.Count(a => !Done(a.Ordem)));
            cancellation = new();
            var token = cancellation.Token;
            foreach (var lesson in manifest.Aulas) gates.Add(lesson.Ordem, new());
            SetBusy(true);
            ShowDetails.IsChecked = true;
            foreach (var row in rows) { var found = Done(row.Ordem); row.Status = !found ? "Na fila" : existing[row.Ordem]?.Exact == true ? "Já existe (ignorado)" : UnitedDownloads.UnitedStatus; row.ResetTelemetry(completed: found); }
            RefreshMetrics();
            await DownloadQueue.RunAsync(manifest.Aulas.Where(a => !Done(a.Ordem)), limit.HasValue ? Math.Min(limit.Value, manifest.Aulas.Count) : null, async (lesson, slots, global) =>
            {
                var row = selected[lesson.Ordem];
                var gate = gates[lesson.Ordem];
                int failures = 0;
                int generation = 0;
                try
                {
                    while (true)
                    {
                        global.ThrowIfCancellationRequested();
                        await gate.WaitAsync(global);
                        row.Status = "Na fila"; RefreshMetrics();
                        QueueSlot? slot = null;
                        try
                        {
                            slot = await QueueSlot.AcquireAsync(slots, global);
                            // Live em gravação devolve a vaga: os outros vídeos da playlist seguem baixando.
                            gate.Live.RecordingStarted = slot.Release;
                            if (gate.IsPaused) continue;
                            var attempt = gate.Begin(global);
                            var currentGeneration = ++generation;
                            row.ResetTelemetry();
                            var folder = UnitedDownloads.Destination(manifest, root, lesson, direct, temporary);
                            row.Status = "Baixando..."; RefreshMetrics();
                            if(FollowDownload.IsChecked==true&&LessonGrid.IsVisible)LessonGrid.ScrollIntoView(row);
                            var progress = new Progress<DownloadTelemetry>(sample =>
                            {
                                if (currentGeneration == generation && !attempt.IsCancellationRequested && (row.Status == "Baixando..." || YouTubePace.IsPauseStatus(row.Status) || LiveStreams.IsRecordingStatus(row.Status)))
                                {
                                    if (sample.Live) row.Status = LiveStreams.RecordingStatus(sample);
                                    else row.Status = sample.Pause ?? "Baixando...";
                                    row.UpdateTelemetry(sample); RefreshMetrics();
                                }
                            });
                            row.Status = await engine.DownloadAsync(lesson, folder, attempt, progress, maxSpeed, format, gate.Live, connections);
                            var output = Path.Combine(folder, CourseManifest.FileStem(lesson) + OutputFormats.Extension(format));
                            // MP4 keeps the historical behavior; other formats track the real file for renames and compilation.
                            if ((format != OutputFormat.Mp4 || row.LocalPath != null) && ExistingVideos.IsUsable(output)) row.LocalPath = output;
                            if (DownloadStatus.IsCompleted(row.Status) && !history.Save(output, lesson.Url)) historyFailures++;
                            row.ResetTelemetry(completed: true);
                            break;
                        }
                        catch (OperationCanceledException) when (!global.IsCancellationRequested)
                        {
                            row.Status = gate.IsPaused ? "Pausado" : "Na fila"; row.ResetTelemetry();
                        }
                        catch (IOException ex) when (ex is not DownloadFailedException { Permanent: true } && !global.IsCancellationRequested && !gate.IsPaused && !gate.Live.StopRequested && failures < retries)
                        {
                            failures++;
                            row.Status = $"Nova tentativa {failures}/{retries}"; row.ResetTelemetry();
                        }
                        finally
                        {
                            generation++;
                            gate.End();
                            gate.Live.RecordingStarted = null;
                            slot?.Release();
                            RefreshMetrics();
                        }
                        if (row.Status.StartsWith("Nova tentativa")) await Task.Delay(TimeSpan.FromSeconds(3 * failures), global);
                    }
                }
                catch (OperationCanceledException) { row.Status = "Cancelado"; row.ResetTelemetry(); }
                catch (Exception ex)
                {
                    // O motivo fica visível na coluna Situação (e no tooltip), não só "falhou".
                    row.Status = FailureReport.Status(ex);
                    row.ResetTelemetry();
                }
                finally { RefreshMetrics(); }
            }, token);
            var remainingWorkspaces = PruneWorkspaces(manifest, root, direct);
            RefreshMetrics();
            AddSummary(WorkspaceNotice(remainingWorkspaces));
            if (mode == CompilationMode.Separate && skipped != "") AddSummary(" | " + skipped);
            if (historyFailures > 0) AddSummary($" | {historyFailures} links não puderam ser salvos no histórico.");
            if (mode != CompilationMode.Separate && !token.IsCancellationRequested)
            {
                if (rows.All(r => DownloadStatus.IsCompleted(r.Status) || r.Status.StartsWith("Já existe")))
                    await CompileFiles(manifest,root,direct,mode,height,token);
                else AddSummary(" | " + UnitedDownloads.PendingNotice);
            }
        }
        catch (OperationCanceledException) { Summary.Text = "Operação cancelada. MP4 concluídos preservados."; }
        catch (Exception ex) { MessageBox.Show(ex.Message, "Video Downloader Studio", MessageBoxButton.OK, MessageBoxImage.Warning); }
        finally
        {
            foreach (var gate in gates.Values) gate.Dispose();
            gates.Clear(); cancellation?.Dispose(); cancellation = null; SetBusy(false);
        }
    }
    private static int PruneWorkspaces(CourseManifest manifest, string root, bool direct) =>
        manifest.Aulas.Select(a => manifest.Destination(root, a, direct)).Append(UnitedDownloads.Folder(manifest, root, direct))
            .Distinct(StringComparer.OrdinalIgnoreCase).Count(path => !DownloadWorkspace.Prune(path));

    private static string WorkspaceNotice(int remaining) => remaining == 0 ? "" :
        $" | {remaining} pasta(s) .incompletos mantida(s): fragmentos pendentes ou limpeza bloqueada.";

    private void AddSummary(string text) => Summary.Text = (Summary.Text + text).TrimStart(' ', '|');
    private string? FailureTip() => FailureReport.Downloads(rows.Select(r => (r.Ordem, r.Titulo, r.Status)));
    private void RefreshMetrics()
    {
        Summary.Text = "";
        ShowCounters();
        FitStatusColumn();
    }
    /// <summary>O motivo de cada falha conhecida aparece inteiro na coluna Situação, e o aviso sob o cursor traz a explicação completa.</summary>
    private void VerifyFailureColumn()
    {
        void Idle() { UpdateLayout(); Dispatcher.Invoke(System.Windows.Threading.DispatcherPriority.ApplicationIdle, new Action(() => { })); UpdateLayout(); }
        var before = rows[1].Status;
        LessonGrid.ScrollIntoView(rows[1], StatusColumn); Idle();
        if (Math.Abs(StatusColumn.ActualWidth - FailureReport.ColumnWidth) > 1) throw new InvalidOperationException($"Status column wide without failures: {StatusColumn.ActualWidth}.");
        // A pausa do YouTube cabe na coluna estreita.
        var pause = YouTubePace.PauseStatus(new DateTime(2027, 1, 1, 20, 48, 0));
        foreach (var failure in DownloadFailures.KnownStatuses().Prepend(pause))
        {
            rows[1].Status = failure; RefreshMetrics(); LessonGrid.ScrollIntoView(rows[1], StatusColumn); Idle();
            var label = StatusColumn.GetCellContent(rows[1]) as System.Windows.Controls.TextBlock ?? throw new InvalidOperationException("Status cell was not rendered.");
            var full = new System.Windows.Controls.TextBlock { Text = label.Text, FontFamily = label.FontFamily, FontSize = label.FontSize };
            full.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            // A célula menos a margem do texto: com reticências, a largura do próprio texto já viria reduzida.
            var room = StatusColumn.ActualWidth - 2 * label.TranslatePoint(new Point(0, 0), (UIElement)FindCell(label)).X;
            if (label.Text != FailureReport.Short(failure) || full.DesiredSize.Width > room + 0.5) throw new InvalidOperationException((failure == pause ? "YouTube pause cut in the table: " : "Failure reason cut in the table: ") + $"{label.Text} needs {full.DesiredSize.Width:0} of {room:0}.");
            var tip = label.ToolTip as System.Windows.Controls.ToolTip ?? throw new InvalidOperationException("Failure details missing under the cursor.");
            tip.PlacementTarget = label; tip.IsOpen = true; Idle();
            var details = (tip.Content as System.Windows.Controls.TextBlock)?.Text; tip.IsOpen = false;
            if (details != failure) throw new InvalidOperationException($"Failure details missing under the cursor: {details}");
        }
        rows[1].Status = before; RefreshMetrics(); Idle();
        if (Math.Abs(StatusColumn.ActualWidth - FailureReport.ColumnWidth) > 1) throw new InvalidOperationException("Status column stayed wide after the failures were cleared.");
        static DependencyObject FindCell(DependencyObject item)
        {
            while (item is not System.Windows.Controls.DataGridCell) item = System.Windows.Media.VisualTreeHelper.GetParent(item);
            return item;
        }
    }
    private bool statusWide;
    /// <summary>Alarga a coluna Situação quando há falha, para o motivo caber. Só age quando isso muda, para não desfazer o ajuste manual.</summary>
    private void FitStatusColumn()
    {
        var wide = rows.Any(r => FailureReport.IsFailure(r.Status));
        if (wide == statusWide || StatusColumn == null) return;
        statusWide = wide;
        if (!wide || StatusColumn.ActualWidth < FailureReport.FailureColumnWidth)
            StatusColumn.Width = new System.Windows.Controls.DataGridLength(wide ? FailureReport.FailureColumnWidth : FailureReport.ColumnWidth);
    }
    /// <summary>
    /// Etiquetas dos totais, com o mesmo visual das do envio ao YouTube. Passar o cursor nelas mostra quais vídeos falharam e por quê.
    /// Durante a união, <paramref name="metrics"/> traz a velocidade e o restante da conversão.
    /// </summary>
    private void ShowTotal(OverallProgress total)
    {
        Progress.Value = total.Percent; ProgressText.Text = total.Text;
        ProgressBox.Visibility = total.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
    }
    private void ShowCounters(string? metrics = null)
    {
        if (Counters == null) return;
        if (metrics == null) ShowTotal(OverallProgress.Of(rows.Select(r => (r.PercentValue, r.Status))));
        int done = rows.Count(r => DownloadStatus.IsCompleted(r.Status));
        int skipped = rows.Count(r => r.Status.StartsWith("Já existe"));
        int failed = rows.Count(r => FailureReport.IsFailure(r.Status));
        int canceled = rows.Count(r => r.Status == "Cancelado");
        int paused = rows.Count(r => r.Status == "Pausado");
        var active = rows.Where(r => r.Status == "Baixando..." || LiveStreams.IsRecordingStatus(r.Status)).ToArray();
        double? speed = active.Any(r => r.BytesPerSecond.HasValue) ? active.Sum(r => r.BytesPerSecond ?? 0) : null;
        var eta = active.Length > 0 && active.All(r => r.Eta.HasValue) ? active.Max(r => r.Eta) : null;
        metrics ??= $"Ativos: {active.Length} | Velocidade medida: {LessonRow.FormatSpeed(speed)} | Restante dos ativos: {(eta.HasValue ? eta.Value.ToString(@"hh\:mm\:ss") : "—")}";
        var failures = FailureTip();
        StudioCounters.Render(Counters, $"{metrics} | Concluídos: {done} | Existentes: {skipped} | Falhas: {failed} | Pausados: {paused} | Cancelados: {canceled}", _ => failures);
    }
    private void PauseClick(object sender, RoutedEventArgs e)
    {
        if (FocusedRow() is LessonRow row && gates.TryGetValue(row.Ordem, out var gate) &&
            (row.Status == "Baixando..." || row.Status == "Na fila" || YouTubePace.IsPauseStatus(row.Status) || row.Status.StartsWith("Nova tentativa")))
        { gate.Pause(); row.Status = "Pausado"; row.ResetTelemetry(); RefreshMetrics(); }
    }
    private void StopLiveClick(object sender, RoutedEventArgs e)
    {
        var recording = SelectedRows().Append(FocusedRow()).OfType<LessonRow>().Distinct()
            .Where(r => gates.TryGetValue(r.Ordem, out var g) && g.Live.IsRecording && LiveStreams.IsRecordingStatus(r.Status)).ToList();
        // Com nada selecionado e uma única gravação em andamento, para essa.
        if (recording.Count == 0 && rows.Where(r => LiveStreams.IsRecordingStatus(r.Status)).ToList() is [var only]) recording.Add(only);
        if (recording.Count == 0)
        {
            MessageBox.Show("Selecione um vídeo com estado \"Ao vivo\" para parar e salvar.", "Video Downloader Studio", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        foreach (var row in recording) { gates[row.Ordem].Live.RequestStop(); row.Status = LiveStreams.SavingStatus; }
        RefreshMetrics();
    }
    private void ResumeClick(object sender, RoutedEventArgs e)
    {
        if (FocusedRow() is LessonRow row && gates.TryGetValue(row.Ordem, out var gate) && gate.IsPaused)
        { gate.Resume(); row.Status = "Na fila"; RefreshMetrics(); }
    }
    private void SetBusy(bool busy)
    {
        Options.IsEnabled = !busy; ImportActions.IsEnabled = !busy; CompilationOptions.IsEnabled = !busy; MoveActions.IsEnabled = !busy; LessonGrid.IsReadOnly = busy;
        Authorized.IsEnabled = !busy; StartButton.IsEnabled = !busy; CancelButton.IsEnabled = busy; PauseButton.IsEnabled = busy; ResumeButton.IsEnabled = busy; StopLiveButton.IsEnabled = busy;
    }
    private void CancelClick(object sender, RoutedEventArgs e) => cancellation?.Cancel();
    private IEnumerable<UploadRow> GetUploadRows()
    {
        if (cancellation != null) throw new InvalidOperationException("Aguarde o término dos downloads.");
        if (rows.Count == 0) yield break;
        var manifest = Current(organize: true);
        var root = Root();
        // Curso guardado só como MP4 unido: são eles que vão para o YouTube.
        if (rows.All(r => !ExistingVideos.IsUsable(r.LocalPath ?? ExistingVideos.Locate(root, manifest, r.ToLesson(), Direct))))
        {
            foreach (var (path, index) in UnitedDownloads.FindAny(manifest, root, Direct).Values.Distinct().Order(StringComparer.OrdinalIgnoreCase).Select((p, i) => (p, i)))
                yield return new UploadRow(index + 1, Path.GetFileNameWithoutExtension(path), "", path);
            yield break;
        }
        foreach (var row in rows.OrderBy(r => r.Ordem))
        {
            var lesson = row.ToLesson();
            var path = row.LocalPath ?? ExistingVideos.Locate(root, manifest, lesson, Direct);
            if (LocalLibrary.IsInside(root, path) && ExistingVideos.IsUsable(path) && !OutputFormats.IsAudioFile(path))
                yield return new UploadRow(lesson.Ordem, CourseManifest.FileStem(lesson), lesson.Modulo ?? manifest.Modulo ?? "", path);
        }
    }

    internal void InitializeYouTube()=>PublicationPanel.InitializePersistence();
    private void WindowClosing(object? sender, CancelEventArgs e)
    {
        if(GoToBackground()){e.Cancel=true;return;}
        if(updateOperation!=null){updateOperation.Cancel();e.Cancel=true;return;}
        if (PublicationPanel.IsBusy) { e.Cancel = true; MessageBox.Show("Cancele ou aguarde a operação do YouTube."); return; }
        if (cancellation != null) { e.Cancel = true; if(pendingInstall==null)cancellation.Cancel(); Summary.Text = "Finalize a operação antes de fechar."; return; }
        if(reading||captureWindow?.IsRunning==true||detectWindow?.IsRunning==true)
        {
            e.Cancel=true;Summary.Text=ExtraWindows.CaptureRunning;
            if(((Window?)captureWindow??detectWindow??OwnedWindows.OfType<Window>().FirstOrDefault(w=>w is TracksWindow)) is { } site)WindowFocus.BringToFront(site);
            return;
        }
        if(primary!=null){if(!PublicationPanel.SaveForClose())e.Cancel=true;else CloseSiteWindows();return;}
        if(extraWindows.FirstOrDefault(w=>w.Working) is { } busy)
        {
            e.Cancel=true;Summary.Text=UpdateStatus.Text=ExtraWindows.CloseBlocked;
            if(busy.WindowState==WindowState.Minimized)busy.WindowState=WindowState.Normal;
            busy.Activate();return;
        }
        if(!PublicationPanel.SaveForClose()){e.Cancel=true;return;}
        LessonGrid.CommitEdit(System.Windows.Controls.DataGridEditingUnit.Cell,true);LessonGrid.CommitEdit(System.Windows.Controls.DataGridEditingUnit.Row,true);
        if(!closeWithoutTable&&!SaveTable())
        {
            if(MessageBox.Show(this,SavedTableStore.SaveFailed+"\n\nFechar mesmo assim?","Guardar tabela",MessageBoxButton.YesNo,MessageBoxImage.Warning,MessageBoxResult.No)!=MessageBoxResult.Yes){e.Cancel=true;return;}
            closeWithoutTable=true;
        }
        CloseSiteWindows();
        foreach(var window in extraWindows.ToArray())window.Close();
        SaveDestination();
        if(pendingInstall!=null)
        {
            try{pendingInstall.Launch();}
            catch(Exception ex){e.Cancel=true;UpdateStatus.Text="Não foi possível iniciar o instalador: "+ex.Message;}
        }
    }
    private static void Try(Action action)
    {
        try { action(); } catch (Exception ex) { MessageBox.Show(ex.Message, "Video Downloader Studio", MessageBoxButton.OK, MessageBoxImage.Warning); }
    }
}