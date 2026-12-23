using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Microsoft.Win32;
using CourseDownloader.Core;

namespace CourseDownloader.Desktop;
public partial class IntegrationPanel : UserControl
{
    private CourseManifest? pending;
    private InboxItem? message;
    private bool updating;
    private readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromSeconds(3) };
    internal Func<CourseManifest, bool>? Import { get; set; }
    public IntegrationPanel()
    {
        InitializeComponent();
        timer.Tick += (_, _) => Safe(() => RefreshInbox());
        IsVisibleChanged += (_, _) => {
            if (IsVisible) { Safe(() => RefreshInbox()); timer.Start(); }
            else timer.Stop();
        };
        Unloaded += (_, _) => timer.Stop();
    }
    private void RefreshClick(object sender, RoutedEventArgs e) => Safe(() => RefreshInbox(true));
    private void RefreshInbox(bool force = false)
    {
        var entries = NativeInbox.Read();
        UpdateInbox(entries, force);
    }
    internal void UpdateInbox(List<InboxItem> entries, bool force = false)
    {
        var old = Messages.ItemsSource as List<InboxItem>;
        if (!force && old != null && old.Select(x => x.Path).SequenceEqual(entries.Select(x => x.Path))) return;
        var previous = message?.Path;
        var manual = pending != null && message == null;
        updating = true;
        try
        {
            Messages.ItemsSource = entries;
            Messages.IsEnabled = entries.Count > 0;
            InboxCount.Text = entries.Count == 0 ? "Nenhuma mensagem recebida. Envie uma lista pela extensão." : $"{entries.Count} mensagem(ns) recebida(s)";
            if (manual) { Messages.SelectedIndex = -1; return; }
            var index = entries.FindIndex(i => i.Path == previous);
            Messages.SelectedIndex = index >= 0 ? index : entries.Count > 0 ? 0 : -1;
            if (Messages.SelectedItem is InboxItem item) Show(item.Manifest, item);
            else Show(null, null);
        }
        finally { updating = false; }
    }
    private void SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (updating || !IsLoaded) return;
        if (Messages.SelectedItem is InboxItem item) Show(item.Manifest, item);
        else Show(null, null);
    }
    private void FileClick(object sender, RoutedEventArgs e) => Safe(() => {
        var dialog = new OpenFileDialog { Filter = "Listas|*.json;*.txt" };
        if (dialog.ShowDialog(Window.GetWindow(this)) == true)
            LoadFile(dialog.FileName);
    });
    private void LoadFile(string path)
    {
        var imported = CourseManifest.Import(path);
        Messages.SelectedIndex = -1; Show(imported, null);
    }
    internal void OpenFile(string path) => Safe(() => LoadFile(path));
    internal void CloseFile() => Show(null, null);
    private void RemoveClick(object sender, RoutedEventArgs e) => Safe(() => {
        if (message == null) return;
        if (MessageBox.Show("Excluir esta mensagem da caixa de entrada?", "Extensão", MessageBoxButton.YesNo) != MessageBoxResult.Yes) return;
        NativeInbox.Remove(message); RefreshInbox(true);
    });
    private void Show(CourseManifest? manifest, InboxItem? item)
    {
        pending = manifest; message = item; Preview.ItemsSource = manifest?.Aulas;
        RemoveMessage.IsEnabled = item != null;
        Accept.IsEnabled = manifest != null;
        Status.Text = manifest == null ? "Aguardando lista. Teste a conexão na extensão ou importe JSON/TXT manualmente." : $"{manifest.Curso}: {manifest.Aulas.Count} aulas prontas para revisão. Formato sugerido: {OutputFormats.Label(OutputFormats.Parse(manifest.Formato))}.";
    }
    private void AcceptClick(object sender, RoutedEventArgs e) => Safe(() => {
        if (pending == null || Import?.Invoke(pending) != true) return;
        if (message != null) NativeInbox.Remove(message);
        Show(null,null); RefreshInbox(true);
    });
    private void Safe(Action action) { try { action(); } catch (Exception ex) { Status.Text = ex is FormatException ? "Lista inválida. Confira os campos." : "Não foi possível concluir a operação."; } }
}
