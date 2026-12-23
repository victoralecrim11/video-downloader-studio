using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using CourseDownloader.Core;

namespace CourseDownloader.Desktop;

/// <summary>Troca de aba pelo teclado em qualquer ponto da janela, inclusive com o cursor em um campo de texto.</summary>
internal static class TabKeys
{
    internal static void Enable(Window window, TabControl tabs)
    {
        window.PreviewKeyDown += (_, e) =>
        {
            var modifiers = Keyboard.Modifiers;
            int? target = null;
            if (e.Key == Key.Tab && (modifiers & ~ModifierKeys.Shift) == ModifierKeys.Control)
                target = TabShortcuts.Next(tabs.SelectedIndex, tabs.Items.Count, modifiers.HasFlag(ModifierKeys.Shift));
            else if (modifiers == ModifierKeys.Control && Digit(e.Key) is { } digit)
                target = TabShortcuts.ForDigit(digit, tabs.Items.Count);
            if (target is not { } index || index < 0) return;
            e.Handled = true;
            if (index == tabs.SelectedIndex) return;
            // Foco antes da troca, como no clique: confirma o que foi digitado enquanto o campo ainda está na tela.
            (tabs.Items[index] as TabItem)?.Focus();
            tabs.SelectedIndex = index;
        };
        for (var i = 0; i < tabs.Items.Count; i++)
            if (tabs.Items[i] is TabItem { ToolTip: string help } item) item.ToolTip = TabShortcuts.Hint(help, i);
    }
    private static int? Digit(Key key) => key switch
    {
        >= Key.D1 and <= Key.D9 => key - Key.D0,
        >= Key.NumPad1 and <= Key.NumPad9 => key - Key.NumPad0,
        _ => null
    };
}
