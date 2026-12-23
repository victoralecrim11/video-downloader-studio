using System.Windows;
using System.Windows.Threading;
using CourseDownloader.Core;

namespace CourseDownloader.Desktop;

/// <summary>Aceita arquivos arrastados do Explorador em qualquer ponto da janela, inclusive sobre campos de texto.</summary>
internal static class FileDrop
{
    internal static void Enable(Window window, Func<IReadOnlyList<string>?, DroppedFiles> read, Action<DroppedFiles> dropped, Action<DroppedFiles?>? hint = null)
    {
        var over = false;
        void Over(object sender, DragEventArgs e)
        {
            // Texto arrastado continua com o comportamento normal dos campos.
            if (!e.Data.GetDataPresent(DataFormats.FileDrop)) return;
            var files = read(Paths(e));
            // Sempre cópia: o arquivo original fica onde está.
            e.Effects = files.Kind == DropKind.Rejected ? DragDropEffects.None : DragDropEffects.Copy;
            e.Handled = true;
            over = true;
            hint?.Invoke(files);
        }
        window.AllowDrop = true;
        window.PreviewDragEnter += Over;
        window.PreviewDragOver += Over;
        window.PreviewDragLeave += (_, _) =>
        {
            // Também dispara ao passar de um controle para outro; só some se nenhum outro receber o arquivo em seguida.
            over = false;
            window.Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() => { if (!over) hint?.Invoke(null); }));
        };
        window.PreviewDrop += (_, e) =>
        {
            if (!e.Data.GetDataPresent(DataFormats.FileDrop)) return;
            var files = read(Paths(e));
            e.Effects = files.Kind == DropKind.Rejected ? DragDropEffects.None : DragDropEffects.Copy;
            e.Handled = true;
            over = false;
            hint?.Invoke(null);
            if (files.Kind == DropKind.Rejected) return;
            // O Explorador fica travado até este evento terminar; perguntas e importação vêm depois.
            window.Dispatcher.BeginInvoke(new Action(() => { window.Activate(); dropped(files); }));
        };
    }
    private static string[]? Paths(DragEventArgs e) => e.Data.GetData(DataFormats.FileDrop) as string[];
}
