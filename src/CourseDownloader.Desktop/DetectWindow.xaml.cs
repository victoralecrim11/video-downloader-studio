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
    private CancellationTokenSource? running;
    private TaskCompletionSource<string>? choice;
    internal bool IsRunning => running != null;
    internal DetectionList List => list;
    public CaptureResult? Result { get; private set; }

    /// <summary>Os campos só rolam quando a lista ficaria menor que o mínimo.</summary>
    private void FitHeader(object sender, SizeChangedEventArgs e) => HeaderScroll.MaxHeight = Math.Max(60, e.NewSize.Height - MediaDetection.MinimumList - 52);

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
        Loaded += (_, _) => Url.Focus();
    }

    private string SelectedBrowser => CourseCapture.Browsers[Math.Max(0, Browser.SelectedIndex)];
    private bool Automatic => Mode.SelectedIndex == 1;
    private bool Sent => choice?.Task.IsCompleted == true;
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
    private void SetRunning(bool value)
    {
        StartButton.IsEnabled = Url.IsEnabled = Mode.IsEnabled = Browser.IsEnabled = OpenBrowser.IsEnabled = !value;
        CloseButton.Content = value ? "Parar" : "Fechar";
        Progress.IsIndeterminate = value;
        ShowSetup(); EnableAdd();
    }

    private void CopySetupClick(object sender, RoutedEventArgs e)
    {
        try { Clipboard.SetText(SetupUrl.Text); Message.Text = "Endereço copiado. Cole na barra do navegador."; }
        catch (System.Runtime.InteropServices.ExternalException) { SetupUrl.Focus(); SetupUrl.SelectAll(); Message.Text = "Não foi possível copiar. Use Ctrl+C no endereço selecionado."; }
    }

    private async void StartClick(object sender, RoutedEventArgs e)
    {
        if (running != null) return;
        if (MediaDetection.Problem(Url.Text) is { } problem) { Message.Text = problem; Url.Focus(); return; }
        running = new CancellationTokenSource(); choice = new(TaskCreationOptions.RunContinuationsAsynchronously);
        list.Clear(); ShowModules(); Message.Text = "Preparando o navegador..."; SetRunning(true);
        var options = new CaptureOptions(Url.Text.Trim(), SelectedBrowser, UseOpenBrowser: OpenBrowser.IsChecked == true, Detect: true, Automatic: Automatic);
        try
        {
            Result = (await CourseCapture.RunAsync(options, version, true, new Progress<string>(line => { if (list.Videos.Count == 0 && running != null) Message.Text = line; }), new Progress<CaptureEvent>(ev =>
            {
                if (running == null) return;
                list.Follow(ev);
                if (ev.Kind == "midias") list.Merge(ev.Items, options.Automatic);
                ShowModules();
                if (choice?.Task.IsCompleted == false) Message.Text = MediaDetection.Text(ev, options.Automatic, list.Videos.Count);
            }), running.Token, choice.Task)) with { NumberModules = NumberModules.IsChecked == true, CourseModules = list.CourseModules }; // vale o que estava marcado ao adicionar
            running = null; Close(); return;
        }
        catch (OperationCanceledException) { Message.Text = "Detecção encerrada. Nada foi adicionado."; }
        catch (Exception ex) when (ex is NodeMissingException or IOException or FormatException or HttpRequestException or UnauthorizedAccessException or Win32Exception or System.Text.Json.JsonException)
        { Message.Text = ex.Message; }
        running = null; choice = null; list.Clear(); ShowModules(); SetRunning(false);
        WindowFocus.BringToFront(this); // o navegador estava na frente: mostra o motivo
    }

    private void AddClick(object sender, RoutedEventArgs e)
    {
        if (list.Marked.Count == 0 || choice?.TrySetResult(MediaDetection.Choice(list, Quality.SelectedIndex)) != true) return;
        Message.Text = "Adicionando à tabela..."; EnableAdd();
    }

    private void CloseClick(object sender, RoutedEventArgs e)
    {
        if (running != null) { running.Cancel(); Message.Text = "Encerrando a detecção..."; }
        else Close();
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        if (running != null) { e.Cancel = true; running.Cancel(); Message.Text = "Encerrando a detecção..."; }
        base.OnClosing(e);
        // Passa o foco antes de fechar: senão o Windows ativa o navegador, que está logo abaixo, e o Studio some atrás dele.
        if (!e.Cancel) Owner?.Activate();
    }
}
