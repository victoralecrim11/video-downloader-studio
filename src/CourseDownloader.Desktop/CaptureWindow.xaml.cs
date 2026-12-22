using System.ComponentModel;
using System.IO;
using System.Net.Http;
using System.Windows;
using CourseDownloader.Core;

namespace CourseDownloader.Desktop;

/// <summary>"Capturar curso pelo navegador": cola a URL de uma aula, o Studio abre o Chrome (ou Edge) e captura o curso.</summary>
public partial class CaptureWindow : Window
{
    private readonly Version version;
    private readonly bool removeDuplicates;
    private CancellationTokenSource? running;
    public CaptureResult? Result { get; private set; }

    public CaptureWindow(Version version, bool removeDuplicates)
    {
        this.version = version; this.removeDuplicates = removeDuplicates;
        InitializeComponent();
        Loaded += (_, _) => Url.Focus();
    }

    private void Append(string line)
    {
        Log.AppendText((Log.Text.Length == 0 ? "" : Environment.NewLine) + line);
        Log.ScrollToEnd();
    }

    private void SetRunning(bool value)
    {
        StartButton.IsEnabled = Url.IsEnabled = Browser.IsEnabled = Modules.IsEnabled = !value;
        CloseButton.Content = value ? "Parar" : "Fechar";
        Progress.IsIndeterminate = value;
        if (!value) Progress.Value = 0;
    }

    private async void StartClick(object sender, RoutedEventArgs e)
    {
        if (running != null) return;
        if (!CourseCapture.IsValidUrl(Url.Text, out _)) { Message.Text = "Cole o endereço (https://...) de uma aula do curso."; return; }
        running = new CancellationTokenSource();
        Log.Clear(); Message.Text = "Preparando a captura..."; SetRunning(true);
        var options = new CaptureOptions(Url.Text.Trim(), CourseCapture.Browsers[Math.Max(0, Browser.SelectedIndex)], Modules.IsChecked == true, NumberModules.IsChecked == true);
        try
        {
            Result = await CourseCapture.RunAsync(options, version, removeDuplicates, new Progress<string>(Append), new Progress<CaptureEvent>(ev =>
            {
                Append(ev.Text); Message.Text = ev.Text;
                if (ev.Kind == "aula" && ev.Total > 0) { Progress.IsIndeterminate = false; Progress.Maximum = ev.Total; Progress.Value = ev.Current; }
            }), running.Token);
            running = null; Close(); return;
        }
        catch (OperationCanceledException) { Message.Text = "Captura cancelada. Nada foi importado."; }
        catch (NodeMissingException ex) { Message.Text = ex.Message; }
        catch (Exception ex) when (ex is IOException or FormatException or HttpRequestException or UnauthorizedAccessException or Win32Exception or System.Text.Json.JsonException)
        { Message.Text = ex.Message; }
        running = null; SetRunning(false); StartButton.Content = "Tentar de novo";
    }

    private void CloseClick(object sender, RoutedEventArgs e)
    {
        if (running != null) { running.Cancel(); Message.Text = "Cancelando a captura..."; }
        else Close();
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        if (running != null) { e.Cancel = true; running.Cancel(); Message.Text = "Cancelando a captura..."; }
        base.OnClosing(e);
    }
}
