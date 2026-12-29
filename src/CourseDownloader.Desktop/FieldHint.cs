using System.Windows;
using System.Windows.Controls;

namespace CourseDownloader.Desktop;

/// <summary>
/// Põe o texto de exemplo exatamente onde o cursor e o texto digitado começam.
/// A posição é medida no próprio campo, porque o WPF soma recuos internos ao Padding.
/// </summary>
internal static class FieldHint
{
    internal static void Attach(TextBox box, TextBlock hint) => box.LayoutUpdated += (_, _) =>
    {
        // Abaixo de 0,6 é só arredondamento de pixel; ajustar de novo repetiria o layout à toa.
        if (Offset(box, hint) is not double offset || Math.Abs(offset) < 0.6) return;
        hint.Margin = new Thickness(hint.Margin.Left + offset, hint.Margin.Top, hint.Margin.Right, hint.Margin.Bottom);
    };

    /// <summary>Distância do início do exemplo até o cursor; null enquanto não dá para medir.</summary>
    internal static double? Offset(TextBox box, TextBlock hint)
    {
        if (!box.IsVisible || !hint.IsVisible || box.Text.Length > 0) return null;
        var caret = box.GetRectFromCharacterIndex(0);
        return caret.IsEmpty || !double.IsFinite(caret.X) ? null : box.TranslatePoint(caret.TopLeft, hint).X;
    }

    internal static void Verify(TextBox box, TextBlock hint, string name)
    {
        if (Offset(box, hint) is not double offset || Math.Abs(offset) >= 1)
            throw new InvalidOperationException($"Hint does not start at the cursor: {name} {Offset(box, hint)}");
    }
}
