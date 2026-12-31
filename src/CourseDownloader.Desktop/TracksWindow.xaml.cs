using System.ComponentModel;
using System.IO;
using System.Net.Http;
using System.Windows;
using System.Windows.Controls;
using CourseDownloader.Core;

namespace CourseDownloader.Desktop;

/// <summary>"Montar JSON com vídeos baixados": lê os nomes das trilhas no site, casa com os MP4 da pasta e monta a lista.</summary>
public partial class TracksWindow : Window
{
    private readonly Version version;
    private readonly string folder;
    private readonly IReadOnlyList<LocalVideo> videos;
    private readonly string cache;
    private List<TrackFile> files = [];
    private CourseTracks? tracks;
    private CancellationTokenSource? running;
    private string suggested = "";
    private readonly IReadOnlyList<TrackSituation> situations = TrackSituation.List();
    public CourseManifest? Result { get; private set; }

    public TracksWindow(Version version, string folder, IReadOnlyList<LocalVideo> videos, string? cache = null)
    {
        this.version = version; this.folder = folder; this.videos = videos; this.cache = cache ?? TrackCatalog.DefaultPath;
        InitializeComponent();
        WindowResize.Enable(this);
        foreach (var (box, hint) in new[] { (Url, UrlExample), (Filter, FilterExample), (Search, SearchExample), (ListName, ListNameExample) }) FieldHint.Attach(box, hint);
        WindowFocus.Fit(this, SystemParameters.WorkArea.Width, SystemParameters.WorkArea.Height);
        Browser.ItemsSource = CourseCapture.BrowserLabels; Browser.SelectedIndex = 0;
        Situation.ItemsSource = situations; Situation.SelectedIndex = 0;
        Message.Text = CourseTracks.FolderSummary(folder, videos.Count);
        ReadButton.IsEnabled = AllButton.IsEnabled = UpButton.IsEnabled = DownButton.IsEnabled = false;
        Loaded += async (_, _) => await PrepareAsync();
    }

    private async Task PrepareAsync()
    {
        ReadStatus.Text = $"Conferindo a duração de {videos.Count} vídeos..."; Progress.IsIndeterminate = true;
        files = await Task.Run(() => TrackFile.Read(videos));
        Progress.IsIndeterminate = false; ReadButton.IsEnabled = running == null;
        ReadStatus.Text = "";
        if (await Task.Run(() => TrackCatalog.Load(cache)) is { } last)
        {
            if (Url.Text.Length == 0) Url.Text = last.Url;
            Show(last);
        }
        Url.Focus();
    }

    internal void Show(TrackCatalog catalog)
    {
        tracks = new(catalog, files, folder);
        tracks.Changed += Refresh;
        LessonGrid.ItemsSource = tracks.Shown; Situation.SelectedIndex = 0;
        ReadStatus.Text = tracks.Summary(catalog);
        ListName.Text = suggested = "";
        ShowAll.IsChecked = tracks.Tracks.All(t => !t.HasFiles);
        Filtered(); Refresh();
    }

    internal void Choose() => CourseTracksFixture.Choose(tracks!);

    private List<TrackChoice> Shown => tracks!.Visible(Search.Text, ShowAll.IsChecked == true);
    private void Filtered() { if (tracks != null) { TrackGrid.ItemsSource = Shown; EnableAll(); } }
    private void EnableAll() { AllButton.IsEnabled = Shown.Any(t => t.HasFiles); AllButton.Content = CourseTracks.AllMarked(Shown) ? CourseTracks.UnmarkAllLabel : CourseTracks.MarkAllLabel; }
    private void AllClick(object sender, RoutedEventArgs e) => tracks?.ToggleAll(Shown);
    private void SituationChanged(object sender, SelectionChangedEventArgs e) => tracks?.Filter(Situation.SelectedItem as TrackSituation);
    private void SearchChanged(object sender, RoutedEventArgs e) => Filtered();

    private void Refresh()
    {
        if (tracks == null) return;
        // O nome acompanha as trilhas até o usuário escrever o dele.
        if (ListName.Text == suggested) ListName.Text = suggested = tracks.SuggestedName;
        Message.Text = tracks.Message; tracks.Count(situations);
        BuildButton.IsEnabled = running == null && tracks.Blocker == null;
        TrackSelected(this, null); EnableAll();
    }

    private TrackChoice? Current => TrackGrid.SelectedItem as TrackChoice;
    private void TrackSelected(object sender, SelectionChangedEventArgs? e)
    {
        UpButton.IsEnabled = Current?.Posicao > 1;
        DownButton.IsEnabled = Current is { Posicao: > 0 } track && tracks!.Tracks.Any(t => t.Posicao > track.Posicao);
    }
    private void UpClick(object sender, RoutedEventArgs e) { if (Current is { } track) tracks?.Move(track, -1); }
    private void DownClick(object sender, RoutedEventArgs e) { if (Current is { } track) tracks?.Move(track, 1); }

    private async void ReadClick(object sender, RoutedEventArgs e)
    {
        if (running != null) { running.Cancel(); ReadStatus.Text = "Parando a leitura..."; return; }
        if (!CourseCapture.IsValidUrl(Url.Text, out _)) { ReadStatus.Text = "Cole o endereço (https://...) do curso ou do catálogo."; return; }
        running = new CancellationTokenSource();
        Url.IsEnabled = Filter.IsEnabled = Browser.IsEnabled = OpenBrowser.IsEnabled = BuildButton.IsEnabled = false; ReadButton.Content = "Parar"; Progress.IsIndeterminate = true;
        TrackCatalog? catalog = null; string status;
        try
        {
            var options = new CaptureOptions(Url.Text.Trim(), CourseCapture.Browsers[Math.Max(0, Browser.SelectedIndex)], false, OpenBrowser.IsChecked == true, Catalog: true, Filter: Filter.Text);
            var result = await CourseCapture.RunAsync(options, version, false, new Progress<string>(line => { if (running != null) ReadStatus.Text = line; }), new Progress<CaptureEvent>(ev =>
            {
                if (running == null) return;
                ReadStatus.Text = ev.Text;
                if (ev.Kind == "trilha" && ev.Total > 0) { Progress.IsIndeterminate = false; Progress.Maximum = ev.Total; Progress.Value = ev.Current; }
            }), running.Token);
            catalog = TrackCatalog.From(options.Url, result.Manifest); status = "";
        }
        catch (OperationCanceledException) { status = "Leitura cancelada."; }
        catch (Exception ex) when (ex is NodeMissingException or IOException or FormatException or HttpRequestException or UnauthorizedAccessException or Win32Exception or System.Text.Json.JsonException)
        { status = ex.Message; }
        running = null; Progress.IsIndeterminate = false; Progress.Value = 0; ReadButton.Content = "Ler nomes do site";
        Url.IsEnabled = Filter.IsEnabled = Browser.IsEnabled = OpenBrowser.IsEnabled = true; ReadStatus.Text = status;
        if (closing) { Close(); return; }
        if (catalog != null) { catalog.Save(cache); Show(catalog); } else Refresh();
        WindowFocus.BringToFront(this);
    }

    private void BuildClick(object sender, RoutedEventArgs e)
    {
        try { Result = tracks!.Build(ListName.Text); Close(); }
        catch (FormatException ex) { Message.Text = ex.Message; }
    }

    private void CloseClick(object sender, RoutedEventArgs e) => Close();
    private bool closing;
    protected override void OnClosing(CancelEventArgs e)
    {
        // Espera o navegador da leitura fechar; depois a janela fecha sozinha.
        if (running != null) { e.Cancel = closing = true; running.Cancel(); ReadStatus.Text = "Parando a leitura..."; }
        base.OnClosing(e);
        if (!e.Cancel) Owner?.Activate();
    }
}
