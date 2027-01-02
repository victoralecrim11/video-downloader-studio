using System.ComponentModel;
using System.IO;
using System.Net.Http;
using System.Windows;
using CourseDownloader.Core;

namespace CourseDownloader.Desktop;

/// <summary>"Detectar vídeos de uma página": você reproduz no navegador e escolhe na lista o que vai para a tabela.</summary>
public partial class DetectWindow : Window
{
    private readonly Version version;
    private readonly DetectionList list = new();
    private DetectionRun? running;
    private bool closing;
    internal bool IsRunning => running != null;
    internal DetectionList List => list;
    public CaptureResult? Result { get; private set; }

    /// <summary>Os campos só rolam quando a lista ficaria menor que o mínimo.</summary>
    private void FitHeader(object sender, SizeChangedEventArgs e) => FitHeader();
    private void FitHeader() => HeaderScroll.MaxHeight = Math.Max(60, Layout.ActualHeight - MediaDetection.MinimumList - 52 - (Notice.IsVisible ? Notice.ActualHeight + 10 : 0));

    public DetectWindow(Version version)
    {
        this.version = version;
        InitializeComponent();
        WindowResize.Enable(this, 420);
        WindowFocus.Fit(this, SystemParameters.WorkArea.Width, SystemParameters.WorkArea.Height);
        Browser.ItemsSource = CourseCapture.BrowserLabels; Browser.SelectedIndex = 0;
        Mode.ItemsSource = MediaDetection.ModeLabels; Mode.SelectedIndex = 0;
        Mode.SelectionChanged += (_, _) => { if (running == null) Message.Text = Automatic ? MediaDetection.AutomaticHint : MediaDetection.ManualHint; };
        Quality.ItemsSource = MediaDetection.HeightLabels; Quality.SelectedIndex = 0;
        VideoGrid.ItemsSource = list.Videos;
        list.Changed += EnableAdd;
        Browser.SelectionChanged += (_, _) => ShowSetup();
        OpenBrowser.Checked += (_, _) => ShowSetup(); OpenBrowser.Unchecked += (_, _) => ShowSetup();
        ShowSetup(); EnableAdd();
        Notice.SizeChanged += (_, _) => FitHeader(); Notice.IsVisibleChanged += (_, _) => FitHeader();
        Loaded += (_, _) => Url.Focus();
    }

    private string SelectedBrowser => CourseCapture.Browsers[Math.Max(0, Browser.SelectedIndex)];
    private bool Automatic => Mode.SelectedIndex == 1;
    private bool Sent => running?.Sent == true;
    private void EnableAdd()
    {
        AddButton.IsEnabled = running != null && !Sent && list.Marked.Count > 0;
        MarkButton.IsEnabled = !Sent && list.Videos.Any(v => v.Disponivel);
        MarkButton.Content = list.AllMarked ? CourseTracks.UnmarkAllLabel : CourseTracks.MarkAllLabel;
        RemoveButton.IsEnabled = ApplyModule.IsEnabled = !Sent && list.Marked.Count > 0;
    }
    private void MarkClick(object sender, RoutedEventArgs e) => list.ToggleAll();
    private void RemoveClick(object sender, RoutedEventArgs e) => Remove(list.Marked);
    private void RemoveOneClick(object sender, RoutedEventArgs e) { if ((sender as FrameworkElement)?.DataContext is DetectedVideo video) Remove([video.Id]); }
    private void Remove(IReadOnlyCollection<int> ids) { if (!Sent && list.Remove(ids) is > 0 and var count) Message.Text = MediaDetection.Removed(count); }
    private void ApplyModuleClick(object sender, RoutedEventArgs e) { if (!Sent) Message.Text = MediaDetection.ModuleApplied(ModuleText.Text, list.SetModule(ModuleText.Text)); }
    private void ShowSetup()
    {
        var supported = CourseCapture.SupportsOpenBrowser(SelectedBrowser);
        OpenBrowser.Visibility = supported ? Visibility.Visible : Visibility.Collapsed;
        // Com a página aberta, o espaço é da lista.
        OpenBrowserSetup.Visibility = supported && OpenBrowser.IsChecked == true && running == null ? Visibility.Visible : Visibility.Collapsed;
        SetupUrl.Text = CourseCapture.OpenBrowserSetupUrl(SelectedBrowser);
        BrowserHint.Text = CourseCapture.BrowserHint(SelectedBrowser); BrowserHint.Visibility = supported || running != null ? Visibility.Collapsed : Visibility.Visible;
    }
    /// <summary>Módulos lidos do curso, ou o aviso de que a página não os informa.</summary>
    internal void ShowModules()
    {
        ModulesNote.Text = list.ModulesNote; ModulesNote.ToolTip = list.ModulesTip;
        ModulesNote.Visibility = ModulesNote.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
    }
    private void ShowState()
    {
        var waiting = running?.Waiting == true; var searching = running != null && !waiting;
        StartButton.IsEnabled = Url.IsEnabled = Mode.IsEnabled = Browser.IsEnabled = OpenBrowser.IsEnabled = !searching && !Sent;
        // Com vídeos na lista, um Enter por engano não pode recomeçar a leitura e apagá-los.
        StartButton.Content = waiting ? MediaDetection.AgainLabel : MediaDetection.OpenLabel; StartButton.IsDefault = !waiting; StartButton.ToolTip = waiting ? MediaDetection.AgainTip : null;
        CloseButton.Content = searching ? "Parar" : "Fechar";
        ShowNotice(); ShowSetup(); EnableAdd();
    }
    /// <summary>Aviso de que a detecção está em pausa, foi interrompida ou deixou vídeos para trás.</summary>
    private void ShowNotice()
    {
        Progress.IsIndeterminate = running is { Waiting: false, Paused: false };
        NoticeText.Text = Sent ? "" : running?.Notice ?? ""; Notice.Visibility = NoticeText.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        ResumeButton.Content = running?.ResumeLabel; ResumeButton.Visibility = running?.CanResume == true ? Visibility.Visible : Visibility.Collapsed;
    }
    private void ResumeClick(object sender, RoutedEventArgs e) { if (running?.Resume() != true) return; Message.Text = MediaDetection.Resuming; ShowState(); }
    /// <summary>Um evento do capturador; "pronto" e "parado" encerram a procura e mantêm a lista.</summary>
    private void Follow(DetectionRun run, CaptureEvent e, bool automatic)
    {
        if (running != run) return;
        var sent = run.Sent;
        run.Follow(e); list.Follow(e);
        if (e.Kind == "midias") list.Merge(e.Items, automatic);
        ShowModules();
        if (!sent) Message.Text = MediaDetection.Text(e, automatic, list.Videos.Count);
        if (!run.Waiting) { ShowNotice(); return; }
        ShowState();
        if (e.Kind == "interrompido" || StudioTray.Current?.IsHidden(this) == true) WindowFocus.BringToFront(this); // a escolha é sua: sai do segundo plano
    }
    /// <summary>Detecção de mentira, sem navegador, para conferir a janela (--verify-import).</summary>
    internal void Simulate(DetectionRun run, params CaptureEvent[] events)
    {
        running = run; ShowState();
        foreach (var e in events) Follow(run, e, true);
    }
    internal void EndSimulation() { running = null; ShowState(); }

    private void CopySetupClick(object sender, RoutedEventArgs e)
    {
        try { Clipboard.SetText(SetupUrl.Text); Message.Text = "Endereço copiado. Cole na barra do navegador."; }
        catch (System.Runtime.InteropServices.ExternalException) { SetupUrl.Focus(); SetupUrl.SelectAll(); Message.Text = "Não foi possível copiar. Use Ctrl+C no endereço selecionado."; }
    }

    private async void StartClick(object sender, RoutedEventArgs e)
    {
        if (running is { Waiting: false } || Sent) return;
        if (MediaDetection.Problem(Url.Text) is { } problem) { Message.Text = problem; Url.Focus(); return; }
        if (running is { } previous) { StartButton.IsEnabled = false; previous.Cancel(); await previous.Ended; if (running != null || closing) return; }
        var run = running = new DetectionRun();
        list.Clear(); ShowModules(); Message.Text = "Preparando o navegador..."; ShowState();
        var options = new CaptureOptions(Url.Text.Trim(), SelectedBrowser, UseOpenBrowser: OpenBrowser.IsChecked == true, Detect: true, Automatic: Automatic);
        try
        {
            Result = (await CourseCapture.RunAsync(options, version, true, new Progress<string>(line => { if (list.Videos.Count == 0 && running != null) Message.Text = line; }), new Progress<CaptureEvent>(ev => Follow(run, ev, options.Automatic)), run.Token, run.Commands)) with { NumberModules = NumberModules.IsChecked == true, CourseModules = list.CourseModules }; // vale o que estava marcado ao adicionar
            running = null; run.End(); Close(); return;
        }
        catch (OperationCanceledException) { Message.Text = "Detecção encerrada. Nada foi adicionado."; }
        catch (Exception ex) when (ex is NodeMissingException or IOException or FormatException or HttpRequestException or UnauthorizedAccessException or Win32Exception or System.Text.Json.JsonException)
        { Message.Text = ex.Message; }
        var waited = run.Waiting && run.Token.IsCancellationRequested; // você já estava no Studio: fechou ou mandou detectar de novo
        running = null; list.Clear(); ShowModules(); ShowState(); run.End();
        if (closing) { Close(); return; }
        if (!waited) WindowFocus.BringToFront(this); // o navegador estava na frente: mostra o motivo
    }

    private void AddClick(object sender, RoutedEventArgs e)
    {
        if (list.Marked.Count == 0 || running?.Send(MediaDetection.Choice(list, Quality.SelectedIndex)) != true) return;
        Message.Text = "Adicionando à tabela..."; ShowNotice(); EnableAdd();
    }

    /// <summary>Janela que abriu esta. Não é a dona: com dona, minimizar o Studio levava esta junto.</summary>
    internal Window? Studio { get; set; }
    /// <summary>Procurando vídeos; com a lista pronta, falta só a escolha e não há o que fazer em segundo plano.</summary>
    internal bool IsSearching => running is { Waiting: false };
    /// <summary>O Studio está sendo encerrado: interrompe e fecha sem perguntar.</summary>
    internal void Abort() { if (running is not { } run) return; closing = true; run.Cancel(); }
    private void CloseClick(object sender, RoutedEventArgs e) => Close();

    protected override void OnClosing(CancelEventArgs e)
    {
        if (running is { } run)
        {
            e.Cancel = true;
            if (run.Waiting && !run.Sent) { if (run.CanDiscard(DateTime.UtcNow)) { closing = true; run.Cancel(); } } // a procura já acabou: fechar descarta a lista
            else { Message.Text = run.RequestStop(list.Videos.Count, DateTime.UtcNow); ShowNotice(); }
        }
        base.OnClosing(e);
        // Passa o foco antes de fechar: senão o Windows ativa o navegador, que está logo abaixo, e o Studio some atrás dele.
        if (!e.Cancel && Studio is { IsVisible: true } studio && studio.WindowState != WindowState.Minimized) studio.Activate();
    }
}
