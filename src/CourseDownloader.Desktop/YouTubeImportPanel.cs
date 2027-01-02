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
    internal YouTubeImportPanel(Window owner,Func<CourseManifest,bool> import,Func<CancellationToken,Task<IReadOnlyList<PlaylistChoice>>> loadPlaylists,Func<string> currentChannel,Func<PlaylistChoice,CancellationToken,Task<CourseManifest>> inspectOwned)
    {
        Margin=new Thickness(14);
        RowDefinitions.Add(new(){Height=GridLength.Auto});RowDefinitions.Add(new(){Height=new GridLength(1,GridUnitType.Star)});RowDefinitions.Add(new(){Height=GridLength.Auto});
        var top=new StackPanel();
        top.Children.Add(new TextBlock{Text="Downloads do YouTube e de outros sites",FontSize=22,FontWeight=FontWeights.SemiBold});
        top.Children.Add(new TextBlock{Text="Cole o link de um vídeo ou playlist do YouTube ou a página do vídeo em outro site (Vimeo, Twitch, Dailymotion e outros suportados pelo yt-dlp). Selecione os vídeos autorizados e envie à biblioteca.",TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,6,0,8)});
        url.Margin=new Thickness(0,0,0,8);top.Children.Add(url);
        var picker=new PlaylistSearchBox();var refresh=new Button{Content="Atualizar playlists",Height=PlaylistSearchBox.FieldHeight,MinHeight=PlaylistSearchBox.FieldHeight,VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(8,0,0,0)};
        refresh.SetResourceReference(Control.BackgroundProperty,"StudioActionBlue");refresh.Foreground=Brushes.White;
        var catalogRow=new DockPanel{Height=PlaylistSearchBox.FieldHeight,Margin=new Thickness(0,0,0,8),Visibility=Visibility.Collapsed};
        DockPanel.SetDock(refresh,Dock.Right);catalogRow.Children.Add(refresh);catalogRow.Children.Add(picker);top.Children.Add(catalogRow);
        string? catalogChannel=null;
        async Task LoadCatalog()
        {
            if(operation!=null)return;
            var channel=currentChannel();
            if(catalogChannel!=channel){picker.ItemsSource=Array.Empty<PlaylistChoice>();catalogChannel=null;manifest=null;results.ItemsSource=null;all.IsEnabled=add.IsEnabled=false;}
            if(string.IsNullOrEmpty(channel)){status.Text="Conecte sua conta no YouTube Studio para pesquisar playlists. Links públicos continuam disponíveis.";return;}
            operation=new CancellationTokenSource(TimeSpan.FromSeconds(45));refresh.IsEnabled=query.IsEnabled=mode.IsEnabled=url.IsEnabled=false;cancel.IsEnabled=true;
            try{var found=await loadPlaylists(operation.Token);if(channel!=currentChannel())throw new InvalidOperationException("A conta mudou.");picker.ItemsSource=found;catalogChannel=channel;status.Text=$"{found.Count} playlists do canal. Pesquise pelo nome ou ID, incluindo particulares.";}
            catch(Exception ex){status.Text="Não foi possível carregar playlists: "+ex.Message;}
            finally{operation.Dispose();operation=null;refresh.IsEnabled=query.IsEnabled=mode.IsEnabled=url.IsEnabled=true;cancel.IsEnabled=false;}
        }
        mode.SelectionChanged+=async(_,_)=>{catalogRow.Visibility=mode.SelectedIndex==1?Visibility.Visible:Visibility.Collapsed;if(mode.SelectedIndex==1)await LoadCatalog();};
        IsVisibleChanged+=async(_,_)=>{if(IsVisible&&mode.SelectedIndex==1)await LoadCatalog();};
        refresh.Click+=async(_,_)=>await LoadCatalog();
        picker.SelectionChanged+=(_,_)=>{if(picker.SelectedValue is string id)url.Text="https://www.youtube.com/playlist?list="+Uri.EscapeDataString(id);};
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
        all.Click+=(_,_)=>results.SelectAll();cancel.Click+=(_,_)=>operation?.Cancel();owner.Closing+=(_,e)=>{if(!e.Cancel)operation?.Cancel();};
        query.Click+=async(_,_)=>{
            if(operation!=null)return;
            manifest=null;results.ItemsSource=null;all.IsEnabled=add.IsEnabled=false;
            operation=new CancellationTokenSource(TimeSpan.FromMinutes(5));query.IsEnabled=url.IsEnabled=mode.IsEnabled=false;cancel.IsEnabled=true;
            status.Text="Consultando metadados públicos...";
            try{
                var choice=picker.SelectedItem;
                var owned=mode.SelectedIndex==1&&choice!=null&&catalogChannel==currentChannel()&&url.Text.Trim()=="https://www.youtube.com/playlist?list="+Uri.EscapeDataString(choice.Id);
                manifest=owned?await inspectOwned(choice!,operation.Token):await MediaSources.InspectAsync(EnginePaths.ResolveTool("yt-dlp.exe","COURSE_STUDIO_YTDLP"),url.Text.Trim(),mode.SelectedIndex==1,operation.Token);
                results.ItemsSource=manifest.Aulas;all.IsEnabled=true;
                status.Text=MediaSources.InspectSummary(manifest)+(owned?" Metadados autenticados; vídeos particulares podem não estar disponíveis para download.":"");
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
        new PlaylistSearchBox().VerifyChrome();
        var sample=Enumerable.Range(1,80).Select(i=>new Lesson(i,$"Vídeo {i}",$"https://example.com/{i}.mp4")).ToArray();
        results.ItemsSource=sample;results.MaxWidth=620;UpdateLayout();results.ScrollIntoView(sample[^1]);UpdateLayout();
        Dispatcher.Invoke(DispatcherPriority.ApplicationIdle,new Action(()=>{}));UpdateLayout();
        results.SelectedItems.Clear();results.SelectedItems.Add(sample[0]);results.SelectedItems.Add(sample[^1]);
        if(results.SelectedItems.Count!=2||!add.IsEnabled||results.ActualHeight<64)throw new InvalidOperationException("Windows YouTube selection or layout regression.");
        results.ItemsSource=null;results.MaxWidth=double.PositiveInfinity;
    }
}
