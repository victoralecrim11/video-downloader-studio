using System.ComponentModel;
using System.IO;
using System.Net.Http;
using System.Windows;
using CourseDownloader.Core;
using Microsoft.Win32;

namespace CourseDownloader.Desktop;

/// <summary>"Capturar vídeos pelo navegador": cola a URL de uma aula, o Studio usa o navegador selecionado e captura o curso.</summary>
public partial class CaptureWindow : Window
{
    private readonly Version version;
    private readonly bool removeDuplicates;
    private CancellationTokenSource? running;
    private CaptureResult? partial;
    private readonly (string Folder, bool Direct) initial;
    internal bool IsRunning => running != null;
    /// <summary>Janela que abriu esta. Não é a dona: com dona, minimizar o Studio levava esta junto.</summary>
    internal Window? Studio { get; set; }
    /// <summary>O Studio está sendo encerrado: interrompe sem perguntar.</summary>
    internal void Abort() => running?.Cancel();
    public CaptureResult? Result { get; private set; }
    /// <summary>Destino escolhido nesta janela; null quando não mudou (vale o que estiver na Biblioteca).</summary>
    public (string Folder, bool Direct)? NewDestination => Chosen == initial ? null : Chosen;
    private (string Folder, bool Direct) Chosen => (Destination.Text.Trim(), DirectDestination.IsChecked == true);

    public CaptureWindow(Version version, bool removeDuplicates, string destination, bool direct, bool hasLessons = false, bool listOnly = false)
    {
        this.version = version; this.removeDuplicates = removeDuplicates;
        InitializeComponent();
        WindowResize.Enable(this, 420);
        Destination.Text = destination; DirectDestination.IsChecked = direct; initial = Chosen;
        this.hasLessons = hasLessons; ListOnly.IsEnabled = hasLessons; ListOnly.IsChecked = hasLessons && listOnly;
        ListOnly.Checked += (_, _) => EnableDestination(); ListOnly.Unchecked += (_, _) => EnableDestination(); EnableDestination();
        WindowFocus.Fit(this, SystemParameters.WorkArea.Width, SystemParameters.WorkArea.Height); // telas baixas ou com escala alta
        Browser.ItemsSource = CourseCapture.BrowserLabels; Browser.SelectedIndex = 0;
        void ShowSetup()
        {
            bool supported = CourseCapture.SupportsOpenBrowser(SelectedBrowser);
            OpenBrowser.Visibility = supported ? Visibility.Visible : Visibility.Collapsed;
            OpenBrowser.IsEnabled = supported && running == null;
            OpenBrowserSetup.Visibility = supported && OpenBrowser.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
            SetupUrl.Text = CourseCapture.OpenBrowserSetupUrl(SelectedBrowser);
            BrowserHint.Text = CourseCapture.BrowserHint(SelectedBrowser); BrowserHint.Visibility = supported ? Visibility.Collapsed : Visibility.Visible;
        }
        Browser.SelectionChanged += (_, _) => ShowSetup();
        OpenBrowser.Checked += (_, _) => ShowSetup();
        OpenBrowser.Unchecked += (_, _) => ShowSetup();
        ShowSetup();
        Loaded += (_, _) => Url.Focus();
    }

    private void FitHeader(object sender, SizeChangedEventArgs e)
    {
        var grid = WindowResize.Body(this);
        var limit = Math.Max(60, grid.ActualHeight - CaptureState.ActualHeight - CaptureFooter.ActualHeight - CaptureFooter.Margin.Top - WindowFit.MinimumLog);
        if (grid.ActualHeight > 0 && Math.Abs(HeaderScroll.MaxHeight - limit) > 0.5) HeaderScroll.MaxHeight = limit;
    }

    private readonly bool hasLessons;
    // Só buscar os módulos não usa a pasta: vale a da Biblioteca.
    private void EnableDestination() => Destination.IsEnabled = BrowseDestination.IsEnabled = DirectDestination.IsEnabled = running == null && ListOnly.IsChecked != true;

    private string SelectedBrowser => CourseCapture.Browsers[Math.Max(0, Browser.SelectedIndex)];

    private void CopySetupClick(object sender, RoutedEventArgs e)
    {
        try { Clipboard.SetText(SetupUrl.Text); Message.Text = "Endereço copiado. Cole na barra do navegador."; }
        catch (System.Runtime.InteropServices.ExternalException) { SetupUrl.Focus(); SetupUrl.SelectAll(); Message.Text = "Não foi possível copiar. Use Ctrl+C no endereço selecionado."; }
    }

    private void BrowseClick(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog { Title = "Selecione a pasta de destino" };
        try { var current = ExistingVideos.NormalizeRoot(Destination.Text); if (Directory.Exists(current)) dialog.InitialDirectory = current; }
        catch (Exception ex) when (ex is FormatException or ArgumentException or IOException or NotSupportedException) { }
        if (dialog.ShowDialog(this) == true) Destination.Text = dialog.FolderName;
    }

    private void Append(string line)
    {
        Log.AppendText((Log.Text.Length == 0 ? "" : Environment.NewLine) + line);
        Log.ScrollToEnd();
    }

    private void SetRunning(bool value)
    {
        StartButton.IsEnabled = Url.IsEnabled = Browser.IsEnabled = NumberModules.IsEnabled = !value;
        OpenBrowser.IsEnabled = !value && CourseCapture.SupportsOpenBrowser(SelectedBrowser);
        ListOnly.IsEnabled = !value && hasLessons; EnableDestination();
        CloseButton.Content = value ? "Parar" : "Fechar";
        Progress.IsIndeterminate = value;
        if (!value) Progress.Value = 0;
    }

    /// <summary>Captura parada no meio: a janela continua aberta e oferece as aulas que já têm link.</summary>
    internal void ShowPartial(CaptureResult? result)
    {
        partial = result;
        AddButton.Visibility = result == null ? Visibility.Collapsed : Visibility.Visible;
        // Enter não pode recomeçar a captura e perder o que já foi capturado.
        AddButton.IsDefault = result != null; StartButton.IsDefault = result == null;
        if (result == null) return;
        AddButton.Content = result.AddLabel; Message.Text = result.StoppedMessage; StartButton.Content = "Capturar de novo";
    }

    private void AddClick(object sender, RoutedEventArgs e)
    {
        if (running != null || partial == null) return;
        Result = partial; Close();
    }

    private async void StartClick(object sender, RoutedEventArgs e)
    {
        if (running != null) return;
        if (!CourseCapture.IsValidUrl(Url.Text, out _)) { Message.Text = "Cole o endereço (https://...) do curso ou de um vídeo."; return; }
        try { ExistingVideos.NormalizeRoot(Destination.Text); }
        catch (Exception ex) when (ex is FormatException or ArgumentException or IOException or NotSupportedException) { Message.Text = ex.Message; Destination.Focus(); return; }
        running = new CancellationTokenSource();
        Log.Clear(); ShowPartial(null); Message.Text = "Preparando a captura..."; SetRunning(true);
        var options = new CaptureOptions(Url.Text.Trim(), SelectedBrowser, NumberModules.IsChecked == true, OpenBrowser.IsChecked == true, ListOnly.IsChecked == true);
        CaptureResult? stopped = null;
        try
        {
            var result = await CourseCapture.RunAsync(options, version, removeDuplicates, new Progress<string>(Append), new Progress<CaptureEvent>(ev =>
            {
                Append(ev.Text); Message.Text = ev.Text;
                if (ev.Kind == "aula" && ev.Total > 0) { Progress.IsIndeterminate = false; Progress.Maximum = ev.Total; Progress.Value = ev.Current; }
            }), running.Token);
            if (!result.Stopped) { Result = result; running = null; Close(); return; }
            stopped = result;
        }
        catch (OperationCanceledException) { Message.Text = "Captura cancelada. Nada foi importado."; }
        catch (NodeMissingException ex) { Message.Text = ex.Message; }
        catch (Exception ex) when (ex is IOException or FormatException or HttpRequestException or UnauthorizedAccessException or Win32Exception or System.Text.Json.JsonException)
        { Message.Text = ex.Message; }
        running = null; SetRunning(false); StartButton.Content = "Tentar de novo";
        if (stopped != null) ShowPartial(stopped);
        WindowFocus.BringToFront(this); // o navegador estava na frente: mostra o motivo
    }

    private void CloseClick(object sender, RoutedEventArgs e)
    {
        if (running != null) { running.Cancel(); Message.Text = "Parando a captura..."; }
        else Close();
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        if (running != null) { e.Cancel = true; running.Cancel(); Message.Text = "Parando a captura..."; }
        base.OnClosing(e);
        // Passa o foco antes de fechar: senão o Windows ativa o navegador, que está logo abaixo, e o Studio some atrás dele.
        if (!e.Cancel && Studio is { IsVisible: true } studio && studio.WindowState != WindowState.Minimized) studio.Activate();
    }
}
