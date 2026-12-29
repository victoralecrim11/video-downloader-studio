using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace CourseDownloader.Desktop;

internal static class StudioCounters
{
    internal static void Render(WrapPanel panel,string text,Func<string,string?>? tip=null)
    {
        var parts=text.Split(" | ",StringSplitOptions.TrimEntries);
        // Reaproveita os blocos: recriá-los a cada atualização fecharia o aviso que está aberto sob o cursor.
        if(panel.Children.Count!=parts.Length)panel.Children.Clear();
        for(var i=0;i<parts.Length;i++)
        {
            var part=parts[i];
            var brush=new SolidColorBrush((Color)ColorConverter.ConvertFromString(Tone(part)));
            if(i==panel.Children.Count)panel.Children.Add(new Border
            {
                CornerRadius=new CornerRadius(6),Padding=new Thickness(8,4,8,4),Margin=new Thickness(0,0,6,5),
                Child=new TextBlock{Foreground=Brushes.White,FontWeight=FontWeights.SemiBold}
            });
            var chip=(Border)panel.Children[i];
            chip.Background=brush;((TextBlock)chip.Child).Text=part;
            SetTip(chip,tip?.Invoke(part));
        }
    }
    internal static string? Tip(FrameworkElement element)=>(element.ToolTip as TextBlock)?.Text;
    private static void SetTip(FrameworkElement element,string? text)
    {
        if(text==null){element.ToolTip=null;return;}
        if(element.ToolTip is TextBlock current){current.Text=text;return;}
        element.ToolTip=new TextBlock{Text=text,TextWrapping=TextWrapping.Wrap,MaxWidth=480};
        ToolTipService.SetShowDuration(element,60000);ToolTipService.SetShowOnDisabled(element,true);
    }
    private static string Tone(string part)
    {
        if(part.StartsWith("Falhas")||part.StartsWith("Canceladas")||part.StartsWith("Não confirmados"))return "#B91C1C";
        if(part.StartsWith("Processados")||part.StartsWith("Concluídas")||part.StartsWith("Existentes"))return "#047857";
        if(part.StartsWith("Aguardando")||part.StartsWith("Pausadas")||part.StartsWith("Playlists pendentes"))return "#92400E";
        if(part.StartsWith("Selecionad")||part.StartsWith("Recebidos"))return "#6D28D9";
        return "#1D4ED8";
    }
}
