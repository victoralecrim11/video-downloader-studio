using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using CourseDownloader.Core;

namespace CourseDownloader.AvaloniaDesktop;

/// <summary>Troca de aba pelo teclado em qualquer ponto da janela, inclusive com o cursor em um campo de texto.</summary>
internal static class TabKeys
{
    internal static void Enable(Window window,TabControl tabs)
    {
        window.AddHandler(InputElement.KeyDownEvent,(_,e)=>
        {
            int? target=null;
            if(e.Key==Key.Tab&&(e.KeyModifiers&~KeyModifiers.Shift)==KeyModifiers.Control)
                target=TabShortcuts.Next(tabs.SelectedIndex,tabs.ItemCount,e.KeyModifiers.HasFlag(KeyModifiers.Shift));
            else if(e.KeyModifiers==KeyModifiers.Control&&Digit(e.Key) is { } digit)
                target=TabShortcuts.ForDigit(digit,tabs.ItemCount);
            if(target is not { } index||index<0)return;
            e.Handled=true;
            if(index==tabs.SelectedIndex)return;
            // Foco antes da troca, como no clique: confirma o que foi digitado enquanto o campo ainda está na tela.
            // Na ordem inversa, o LostFocus mexe na janela durante a remoção da aba e o Avalonia encerra o app.
            (tabs.Items[index] as TabItem)?.Focus(NavigationMethod.Tab);
            tabs.SelectedIndex=index;
        },RoutingStrategies.Tunnel);
        for(var i=0;i<tabs.ItemCount;i++)
            if(tabs.Items[i] is TabItem item&&ToolTip.GetTip(item) is string help)ToolTip.SetTip(item,TabShortcuts.Hint(help,i));
    }
    private static int? Digit(Key key)=>key switch
    {
        >=Key.D1 and <=Key.D9=>key-Key.D0,
        >=Key.NumPad1 and <=Key.NumPad9=>key-Key.NumPad0,
        _=>null
    };
}
