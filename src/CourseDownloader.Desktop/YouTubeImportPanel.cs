using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using CourseDownloader.Core;

namespace CourseDownloader.Desktop;

// Metadata only; selection goes through the existing library and its authorization gate.
internal sealed class YouTubeImportPanel : Grid
{
    private readonly TextBox url=new(){MinWidth=280,ToolTip="URL pública de um vídeo ou playlist do YouTube, ou da página do vídeo em outro site (Vimeo, Twitch, Dailymotion...)"};
    private readonly ComboBox mode=new(){MinWidth=160,ItemsSource=new[]{"Vídeo único","Playlist"},SelectedIndex=0};
    private readonly Button query=new(){Content="Consultar"};
    private readonly Button cancel=new(){Content="Cancelar consulta",IsEnabled=false};
    private readonly Button add=new(){Content="Adicionar selecionados à biblioteca",IsEnabled=false};
    private readonly Button all=new(){Content="Selecionar todos",IsEnabled=false};
    private readonly TextBlock status=new(){Text="Informe uma URL pública. Selecione os vídeos que tem autorização para baixar.",TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,8,0,0)};
    private readonly DataGrid results=new(){AutoGenerateColumns=false,IsReadOnly=true,CanUserAddRows=false,CanUserDeleteRows=false,SelectionMode=DataGridSelectionMode.Extended,SelectionUnit=DataGridSelectionUnit.FullRow,RowHeight=32,HeadersVisibility=DataGridHeadersVisibility.Column};
    private CourseManifest? manifest;
    private CancellationTokenSource? operation;
    internal YouTubeImportPanel(Window owner,Func<CourseManifest,bool> import)
    {
        Margin=new Thickness(14);
        RowDefinitions.Add(new(){Height=GridLength.Auto});RowDefinitions.Add(new(){Height=new GridLength(1,GridUnitType.Star)});RowDefinitions.Add(new(){Height=GridLength.Auto});
        var top=new StackPanel();
        top.Children.Add(new TextBlock{Text="Downloads do YouTube e de outros sites",FontSize=22,FontWeight=FontWeights.SemiBold});
        top.Children.Add(new TextBlock{Text="Cole o link de um vídeo ou playlist do YouTube ou a página do vídeo em outro site (Vimeo, Twitch, Dailymotion e outros suportados pelo yt-dlp). Selecione os vídeos autorizados e envie à biblioteca.",TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,6,0,8)});
        url.Margin=new Thickness(0,0,0,8);top.Children.Add(url);
        mode.Margin=new Thickness(0,0,8,6);
        foreach(var (button,key) in new[]{(query,"StudioActionBlue"),(cancel,"StudioActionRed"),(all,"StudioActionPurple"),(add,"StudioActionGreen")})
        {button.SetResourceReference(Control.BackgroundProperty,key);button.Foreground=Brushes.White;}
        top.Children.Add(new WrapPanel{Children={mode,query,cancel}});
        top.Children.Add(new WrapPanel{Margin=new Thickness(0,4,0,4),Children={all,add}});
        Children.Add(top);
        results.SetResourceReference(Control.BackgroundProperty,"StudioSurface");
        results.SetResourceReference(Control.ForegroundProperty,"StudioText");
        results.SetResourceReference(DataGrid.RowBackgroundProperty,"StudioSurface");
        results.SetResourceReference(DataGrid.AlternatingRowBackgroundProperty,"StudioAlternate");
        results.SetResourceReference(Control.BorderBrushProperty,"StudioBorder");
        ScrollViewer.SetHorizontalScrollBarVisibility(results,ScrollBarVisibility.Auto);ScrollViewer.SetVerticalScrollBarVisibility(results,ScrollBarVisibility.Visible);
        results.Columns.Add(new DataGridTextColumn{Header="Ordem",Binding=new System.Windows.Data.Binding(nameof(Lesson.Ordem)),Width=72});
        results.Columns.Add(new DataGridTextColumn{Header="Título do vídeo",Binding=new System.Windows.Data.Binding(nameof(Lesson.Titulo)),Width=new DataGridLength(2,DataGridLengthUnitType.Star),MinWidth=330});
        results.Columns.Add(new DataGridTextColumn{Header="URL",Binding=new System.Windows.Data.Binding(nameof(Lesson.Url)),Width=new DataGridLength(1.4,DataGridLengthUnitType.Star),MinWidth=350});
        SetRow(results,1);Children.Add(results);SetRow(status,2);Children.Add(status);
        results.SelectionChanged+=(_,_)=>add.IsEnabled=operation==null&&results.SelectedItems.Count>0;
        all.Click+=(_,_)=>results.SelectAll();cancel.Click+=(_,_)=>operation?.Cancel();owner.Closing+=(_,_)=>operation?.Cancel();
        query.Click+=async(_,_)=>{
            if(operation!=null)return;
            manifest=null;results.ItemsSource=null;all.IsEnabled=add.IsEnabled=false;
            operation=new CancellationTokenSource(TimeSpan.FromMinutes(2));query.IsEnabled=url.IsEnabled=mode.IsEnabled=false;cancel.IsEnabled=true;
            status.Text="Consultando metadados públicos...";
            try{
                manifest=await MediaSources.InspectAsync(EnginePaths.ResolveTool("yt-dlp.exe","COURSE_STUDIO_YTDLP"),url.Text.Trim(),mode.SelectedIndex==1,operation.Token);
                results.ItemsSource=manifest.Aulas;all.IsEnabled=true;
                status.Text=$"{manifest.Aulas.Count} vídeo(s) encontrado(s). Selecione os desejados.";
                if(manifest.Aulas.Count==1)results.SelectedIndex=0;
            }catch(OperationCanceledException){status.Text="Consulta cancelada ou tempo excedido.";}
            catch(FormatException ex){status.Text=ex.Message;}
            catch(IOException ex){status.Text=ex.Message;}
            catch(Exception){status.Text="Falha na consulta. Confira a URL e o motor yt-dlp.";}
            finally{operation.Dispose();operation=null;query.IsEnabled=url.IsEnabled=mode.IsEnabled=true;cancel.IsEnabled=false;add.IsEnabled=results.SelectedItems.Count>0;}
        };
        add.Click+=(_,_)=>{
            if(operation!=null||manifest==null)return;
            var selected=results.SelectedItems.OfType<Lesson>().OrderBy(x=>x.Ordem).ToList();
            if(selected.Count>0&&import(manifest with{Aulas=selected}))status.Text="Seleção enviada à biblioteca. Confira o destino e a autorização.";
        };
    }
    internal void VerifyUi()
    {
        var sample=Enumerable.Range(1,80).Select(i=>new Lesson(i,$"Vídeo {i}",$"https://example.com/{i}.mp4")).ToArray();
        results.ItemsSource=sample;results.MaxWidth=620;UpdateLayout();results.ScrollIntoView(sample[^1]);UpdateLayout();
        Dispatcher.Invoke(DispatcherPriority.ApplicationIdle,new Action(()=>{}));UpdateLayout();
        results.SelectedItems.Clear();results.SelectedItems.Add(sample[0]);results.SelectedItems.Add(sample[^1]);
        if(results.SelectedItems.Count!=2||!add.IsEnabled||results.ActualHeight<64)throw new InvalidOperationException("Windows YouTube selection or layout regression.");
        results.ItemsSource=null;results.MaxWidth=double.PositiveInfinity;
    }
}
