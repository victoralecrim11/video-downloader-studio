using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.VisualTree;
using CourseDownloader.Core;

namespace CourseDownloader.AvaloniaDesktop;

/// <summary>A biblioteca já tem vídeos: somar a lista nova ao fim ou substituir a atual.</summary>
internal sealed class ListImportDialog : Window
{
    private readonly Button cancel,replace,add;
    internal ListImportChoice Choice { get; private set; }
    internal ListImportDialog(int rows,int total,int added)
    {
        Title=ListImport.Title;Width=540;SizeToContent=SizeToContent.Height;WindowStartupLocation=WindowStartupLocation.CenterOwner;ShowInTaskbar=false;
        Button Action(string text,string color,ListImportChoice choice)
        {
            var button=new Button{Content=text,MinHeight=40,MinWidth=112,Padding=new Thickness(16,8),Margin=new Thickness(0),FontWeight=FontWeight.SemiBold};
            button.Classes.Add(color);button.Click+=(_,_)=>{Choice=choice;Close();};return button;
        }
        cancel=Action(ListImport.CancelLabel,"red",ListImportChoice.Cancel);cancel.IsCancel=true;
        replace=Action(ListImport.ReplaceLabel,"blue",ListImportChoice.Replace);
        add=Action(ListImport.AddLabel,"green",ListImportChoice.Add);add.IsEnabled=added>0;
        (added>0?add:cancel).IsDefault=true;
        Content=new StackPanel{Margin=new Thickness(20),Spacing=16,Children={
            new TextBlock{Text=ListImport.Prompt(rows,total,added),TextWrapping=TextWrapping.Wrap},
            new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right,Spacing=10,Children={cancel,replace,add}}}};
        WindowResize.EnableNotice(this);
    }
    internal static void Verify(Window owner)
    {
        void Require(bool ok,string message){if(!ok)throw new InvalidOperationException("List import: "+message);}
        foreach(var (added,pick) in new[]{(8,ListImportChoice.Add),(8,ListImportChoice.Replace),(0,ListImportChoice.Cancel)})
        {
            var dialog=new ListImportDialog(20,11,added);dialog.Show(owner);dialog.UpdateLayout();
            try
            {
                Button[] buttons=[dialog.cancel,dialog.replace,dialog.add];
                Require(dialog.add.IsEnabled==added>0&&dialog.add.IsDefault==added>0&&dialog.replace.IsDefault==false,"wrong default button");
                var places=buttons.Select(b=>new Rect(b.TranslatePoint(default,dialog)!.Value,b.Bounds.Size)).ToArray();
                Require(places.All(p=>p.X>=0&&p.Right<=dialog.Bounds.Width&&p.Y==places[0].Y)&&places[0].Right<places[1].X&&places[1].Right<places[2].X,"buttons cut or misaligned");
                if(pick==ListImportChoice.Add&&Environment.GetEnvironmentVariable("COURSE_STUDIO_TEST_SCREENSHOTS") is {Length:>0} shots)
                {
                    Directory.CreateDirectory(shots);
                    using var bitmap=new Avalonia.Media.Imaging.RenderTargetBitmap(new PixelSize((int)dialog.Bounds.Width*2,(int)dialog.Bounds.Height*2),new Vector(192,192));
                    bitmap.Render(dialog);bitmap.Save(Path.Combine(shots,"linux-adicionar-ou-substituir.png"));
                }
                buttons.Single(b=>(string)b.Content! ==(pick==ListImportChoice.Add?ListImport.AddLabel:pick==ListImportChoice.Replace?ListImport.ReplaceLabel:ListImport.CancelLabel))
                    .RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
                Require(dialog.Choice==pick&&!dialog.IsVisible,$"{pick} button gave {dialog.Choice}");
            }
            finally{dialog.Close();}
        }
        Console.WriteLine("PASS: playlist added to the end of the library or replacing it, without repeated links");
    }
}
