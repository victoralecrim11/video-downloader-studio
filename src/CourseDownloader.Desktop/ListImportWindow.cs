using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using CourseDownloader.Core;

namespace CourseDownloader.Desktop;

/// <summary>A biblioteca já tem vídeos: somar a lista nova ao fim ou substituir a atual.</summary>
internal sealed class ListImportWindow : Window
{
    private readonly Button cancel, replace, add;
    internal ListImportChoice Choice { get; private set; }
    internal ListImportWindow(int rows, int total, int added)
    {
        Title = ListImport.Title; Width = 540; SizeToContent = SizeToContent.Height; WindowStartupLocation = WindowStartupLocation.CenterOwner; ShowInTaskbar = false;
        SetResourceReference(BackgroundProperty, "StudioBackground"); SetResourceReference(ForegroundProperty, "StudioText");
        Button Action(string text, string color, double right, ListImportChoice choice)
        {
            var button = new Button { Content = text, MinHeight = 40, MinWidth = 112, Padding = new Thickness(16, 8, 16, 8), Margin = new Thickness(0, 0, right, 0), FontWeight = FontWeights.SemiBold, Foreground = Brushes.White };
            button.SetResourceReference(BackgroundProperty, color); button.Click += (_, _) => Pick(choice); return button;
        }
        cancel = Action(ListImport.CancelLabel, "StudioActionRed", 10, ListImportChoice.Cancel); cancel.IsCancel = true;
        replace = Action(ListImport.ReplaceLabel, "StudioActionBlue", 10, ListImportChoice.Replace);
        add = Action(ListImport.AddLabel, "StudioActionGreen", 0, ListImportChoice.Add); add.IsEnabled = added > 0;
        (added > 0 ? add : cancel).IsDefault = true;
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Children = { cancel, replace, add } };
        Content = new StackPanel { Margin = new Thickness(20), Children = { new TextBlock { Text = ListImport.Prompt(rows, total, added), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 16) }, buttons } };
        WindowResize.EnableNotice(this);
    }
    internal void Pick(ListImportChoice choice) { Choice = choice; Close(); }
    internal static void Verify(Window owner)
    {
        void Require(bool ok, string message) { if (!ok) throw new InvalidOperationException("List import: " + message); }
        foreach (var (added, pick) in new[] { (8, ListImportChoice.Add), (8, ListImportChoice.Replace), (0, ListImportChoice.Cancel) })
        {
            var dialog = new ListImportWindow(20, 11, added) { Owner = owner }; dialog.Show(); dialog.UpdateLayout();
            try
            {
                Button[] buttons = [dialog.cancel, dialog.replace, dialog.add];
                var body = (FrameworkElement)dialog.Content;
                Require(dialog.add.IsEnabled == added > 0 && dialog.add.IsDefault == added > 0 && !dialog.replace.IsDefault, "wrong default button");
                var places = buttons.Select(b => b.TransformToAncestor(body).TransformBounds(new Rect(b.RenderSize))).ToArray();
                Require(places.All(p => p.Left >= 0 && p.Right <= body.ActualWidth && p.Bottom <= body.ActualHeight && Math.Abs(p.Top - places[0].Top) < 0.6) && places[0].Right < places[1].Left && places[1].Right < places[2].Left, "buttons cut or misaligned");
                if (pick == ListImportChoice.Add && Environment.GetEnvironmentVariable("COURSE_STUDIO_TEST_SCREENSHOTS") is { Length: > 0 } shots)
                {
                    Directory.CreateDirectory(shots);
                    var bitmap = new System.Windows.Media.Imaging.RenderTargetBitmap((int)dialog.ActualWidth, (int)dialog.ActualHeight, 96, 96, PixelFormats.Pbgra32); bitmap.Render(dialog);
                    var png = new System.Windows.Media.Imaging.PngBitmapEncoder(); png.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bitmap));
                    using var file = File.Create(Path.Combine(shots, "windows-adicionar-ou-substituir.png")); png.Save(file);
                }
                buttons[pick == ListImportChoice.Cancel ? 0 : pick == ListImportChoice.Replace ? 1 : 2].RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
                Require(dialog.Choice == pick && !dialog.IsVisible, $"{pick} button gave {dialog.Choice}");
            }
            finally { dialog.Close(); }
        }
    }
}
