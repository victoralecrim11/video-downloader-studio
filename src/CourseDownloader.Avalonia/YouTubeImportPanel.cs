using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Data;
using Avalonia.VisualTree;
using Avalonia.Controls.Primitives;
using CourseDownloader.Core;

namespace CourseDownloader.AvaloniaDesktop;

// Read-only metadata search. Downloads use the existing library queue and permission checkbox.
internal sealed class YouTubeImportPanel : Grid
{
    private readonly TextBox url=new(){Watermark="Link do YouTube ou da página do vídeo (Vimeo, Twitch, Dailymotion...)"};
    private readonly ComboBox mode=new(){ItemsSource=new[]{"Vídeo único","Playlist"},SelectedIndex=0};
    private readonly DataGrid results=new(){AutoGenerateColumns=false,IsReadOnly=true,CanUserSortColumns=false,
        CanUserReorderColumns=false,CanUserResizeColumns=true,SelectionMode=DataGridSelectionMode.Extended,
        HeadersVisibility=DataGridHeadersVisibility.Column,RowHeight=36,
        VerticalScrollBarVisibility=ScrollBarVisibility.Visible,HorizontalScrollBarVisibility=ScrollBarVisibility.Auto,
        HorizontalAlignment=HorizontalAlignment.Stretch,VerticalAlignment=VerticalAlignment.Stretch};
    private readonly TextBlock status=new(){Text="Informe uma URL pública. Selecione os vídeos que tem autorização para baixar.",TextWrapping=TextWrapping.Wrap};
    private readonly Button query=new(){Content="Consultar",MinHeight=36};
    private readonly Button cancel=new(){Content="Cancelar consulta",MinHeight=36,IsEnabled=false};
    private readonly Button add=new(){Content="Adicionar selecionados à biblioteca",MinHeight=36,IsEnabled=false};
    private readonly Button all=new(){Content="Selecionar todos",MinHeight=36,IsEnabled=false};
    private CourseManifest? manifest;
    private CancellationTokenSource? operation;
    public YouTubeImportPanel(Window owner,Func<CourseManifest,Task<bool>> import,Func<CancellationToken,Task<IReadOnlyList<PlaylistChoice>>> loadPlaylists,Func<string> currentChannel,Func<PlaylistChoice,CancellationToken,Task<CourseManifest>> inspectOwned)
    {
        Margin=new Thickness(14);RowDefinitions=new("Auto,Auto,*,Auto");
        var top=new StackPanel{Spacing=8,Children={new TextBlock{Text="Downloads do YouTube e de outros sites",FontSize=20,FontWeight=FontWeight.SemiBold},
            new TextBlock{Text="Consulte um vídeo ou playlist pública do YouTube ou a página do vídeo em outro site (Vimeo, Twitch, Dailymotion e outros suportados pelo yt-dlp). Selecione apenas os vídeos que deseja baixar; eles serão enviados à fila da biblioteca, sem alterar seus arquivos existentes.",TextWrapping=TextWrapping.Wrap},
            url,new WrapPanel{Children={mode,query,cancel}}}};
        foreach(var c in new Control[]{mode,query,cancel,all,add})c.Margin=new Thickness(0,0,10,8);
        var picker=new PlaylistSearchBox();var refresh=new Button{Content="Atualizar playlists",Height=PlaylistSearchBox.FieldHeight,MinHeight=PlaylistSearchBox.FieldHeight,VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(8,0,0,0)};
        refresh.Classes.Add("blue");
        var catalogRow=new Grid{Height=PlaylistSearchBox.FieldHeight,ColumnDefinitions=new ColumnDefinitions("*,Auto"),IsVisible=false};
        Grid.SetColumn(refresh,1);catalogRow.Children.Add(picker);catalogRow.Children.Add(refresh);
        top.Children.Insert(3,catalogRow);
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
        mode.SelectionChanged+=async(_,_)=>{catalogRow.IsVisible=mode.SelectedIndex==1;if(catalogRow.IsVisible)await LoadCatalog();};
        AttachedToVisualTree+=async(_,_)=>{if(mode.SelectedIndex==1)await LoadCatalog();};
        refresh.Click+=async(_,_)=>await LoadCatalog();
        picker.SelectionChanged+=(_,_)=>{if(picker.SelectedValue is string id)url.Text="https://www.youtube.com/playlist?list="+Uri.EscapeDataString(id);};
        Children.Add(top);
        var actions=new WrapPanel{Margin=new Thickness(0,8),Children={all,add}};SetRow(actions,1);Children.Add(actions);
        query.Classes.Add("blue");cancel.Classes.Add("red");all.Classes.Add("purple");add.Classes.Add("green");
        void Column(string header,string field,double width,bool star=false,double min=48)
        {
            results.Columns.Add(new DataGridTextColumn{Header=header,Binding=new Binding(field){Mode=BindingMode.OneWay},
                Width=new DataGridLength(width,star?DataGridLengthUnitType.Star:DataGridLengthUnitType.Pixel),MinWidth=min});
        }
        Column("Ordem",nameof(Choice.Order),84,min:84);
        Column("Título do vídeo",nameof(Choice.Title),2,true,460);
        Column("URL",nameof(Choice.Url),1.4,true,410);
        SetRow(results,2);Children.Add(results);SetRow(status,3);status.Margin=new Thickness(0,8);Children.Add(status);
        results.SelectionChanged+=(_,_)=>add.IsEnabled=operation==null&&results.SelectedItems?.Count>0;
        all.Click+=(_,_)=>{if(manifest!=null)foreach(var lesson in results.ItemsSource!.Cast<Choice>())if(!results.SelectedItems!.Contains(lesson))results.SelectedItems.Add(lesson);};
        cancel.Click+=(_,_)=>operation?.Cancel();
        owner.Closing+=(_,e)=>{if(!e.Cancel)operation?.Cancel();};
        query.Click+=async(_,_)=>{
            if(operation!=null)return;
            manifest=null;results.ItemsSource=null;all.IsEnabled=add.IsEnabled=false;
            operation=new CancellationTokenSource(TimeSpan.FromMinutes(5));query.IsEnabled=url.IsEnabled=mode.IsEnabled=false;cancel.IsEnabled=true;
            status.Text="Consultando metadados públicos...";
            try{
                var choice=picker.SelectedItem;
                var owned=mode.SelectedIndex==1&&choice!=null&&catalogChannel==currentChannel()&&url.Text?.Trim()=="https://www.youtube.com/playlist?list="+Uri.EscapeDataString(choice.Id);
                manifest=owned?await inspectOwned(choice!,operation.Token):await MediaSources.InspectAsync(ToolPaths.Resolve(null,"yt-dlp"),url.Text?.Trim()??"",mode.SelectedIndex==1,operation.Token);
                results.ItemsSource=manifest.Aulas.Select(l=>new Choice(l)).ToArray();
                all.IsEnabled=true;status.Text=MediaSources.InspectSummary(manifest)+(owned?" Metadados autenticados; vídeos particulares podem não estar disponíveis para download.":"");
                if(manifest.Aulas.Count==1)results.SelectedIndex=0;
            }catch(OperationCanceledException){status.Text="Consulta cancelada ou tempo excedido.";}
            catch(FormatException ex){status.Text=ex.Message;}
            catch(IOException ex){status.Text=ex.Message;}
            catch(Exception){status.Text="Falha ao consultar. Confira a URL e o motor yt-dlp.";}
            finally{operation.Dispose();operation=null;query.IsEnabled=url.IsEnabled=mode.IsEnabled=true;cancel.IsEnabled=false;add.IsEnabled=results.SelectedItems?.Count>0;}
        };
        add.Click+=async(_,_)=>{
            if(operation!=null||manifest==null)return;
            var selected=results.SelectedItems!.OfType<Choice>().Select(x=>x.Lesson).OrderBy(x=>x.Ordem).ToList();
            if(selected.Count==0)return;
            add.IsEnabled=false;
            try{if(await import(manifest with{Aulas=selected}))status.Text="Seleção enviada. Confira o destino e confirme a autorização na biblioteca antes de baixar.";}
            finally{add.IsEnabled=results.SelectedItems?.Count>0;}
        };
    }
    internal void VerifyUi(Action layout)
    {
        new PlaylistSearchBox().VerifyChrome();
        var sample=Enumerable.Range(1,80).Select(i=>new Choice(new Lesson(i,$"Vídeo de teste {i}",$"https://example.com/{i}"))).ToArray();
        results.ItemsSource=sample;
        results.MaxWidth=620;
        layout();
        results.ScrollIntoView(sample[^1],null);
        layout();
        var bars=results.GetVisualDescendants().OfType<ScrollBar>().ToArray();
        if(!bars.Any(b=>b.Orientation==Orientation.Vertical&&b.Maximum>0)||
           !bars.Any(b=>b.Orientation==Orientation.Horizontal&&b.Maximum>0))
            throw new InvalidOperationException("YouTube results scrollbar regression.");
        results.SelectedItems.Add(sample[0]);results.SelectedItems.Add(sample[79]);
        if(results.SelectedItems.Count!=2)throw new InvalidOperationException("YouTube multiple selection regression.");
        if(!query.Classes.Contains("blue")||!cancel.Classes.Contains("red")||!add.Classes.Contains("green")||!all.Classes.Contains("purple"))
            throw new InvalidOperationException("YouTube action palette regression.");
        results.ItemsSource=null;results.MaxWidth=double.PositiveInfinity;layout();
        Console.WriteLine("PASS: YouTube results palette, horizontal and vertical scroll, multiple selection");
    }
    private sealed record Choice(Lesson Lesson)
    {
        public int Order=>Lesson.Ordem;
        public string Title=>Lesson.Titulo;
        public string Url=>Lesson.Url;
    }
}
