using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Presenters;
using Avalonia.Markup.Xaml.MarkupExtensions;
using Avalonia.Styling;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.VisualTree;
using CourseDownloader.Core;

namespace CourseDownloader.AvaloniaDesktop;

/// <summary>
/// Seletor de playlist pesquisável: digite parte do nome, da privacidade ou do ID para filtrar.
/// A lista abre logo abaixo do campo e tem sempre a mesma largura dele, para não sair do lugar
/// quando os nomes são longos ou a janela está perto da borda da tela.
/// </summary>
internal sealed class PlaylistSearchBox : UserControl
{
    internal const double FieldHeight=38;
    private readonly TextBox input=new(){Height=FieldHeight,Watermark="Digite para pesquisar a playlist (nome ou ID)",MinHeight=38,Margin=new Thickness(0),CornerRadius=new CornerRadius(6),VerticalAlignment=VerticalAlignment.Stretch,VerticalContentAlignment=VerticalAlignment.Center};
    private readonly ToggleButton toggle=new(){Width=FieldHeight,MinWidth=FieldHeight,Height=FieldHeight,MinHeight=FieldHeight,Padding=new Thickness(0),Margin=new Thickness(0),BorderThickness=new Thickness(1),CornerRadius=new CornerRadius(6),HorizontalContentAlignment=HorizontalAlignment.Center,VerticalContentAlignment=VerticalAlignment.Center,VerticalAlignment=VerticalAlignment.Stretch};
    private readonly Avalonia.Controls.Shapes.Path arrow=new(){Data=Geometry.Parse("M 1,2 L 6,7 L 11,2"),StrokeThickness=1.6,Width=12,Height=9,Stretch=Stretch.Uniform,HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center};
    private readonly ComboBox filter=new(){ItemsSource=PlaylistPrivacyFilter.Options,SelectedIndex=0,Width=140,Height=FieldHeight,MinHeight=FieldHeight,Margin=new Thickness(0),VerticalAlignment=VerticalAlignment.Center,VerticalContentAlignment=VerticalAlignment.Center};
    private readonly ListBox list=new(){MaxHeight=320};
    private readonly TextBlock empty=new(){Text="Nenhuma playlist encontrada.",Margin=new Thickness(10,8),Opacity=0.7,IsVisible=false};
    private readonly Popup popup;
    private readonly Grid root=new(){ColumnDefinitions=new ColumnDefinitions("Auto,*,Auto"),ColumnSpacing=4};
    private IReadOnlyList<PlaylistChoice> items=[];
    private PlaylistChoice? selected;
    private bool syncing;
    private DateTime closedAt;

    public event EventHandler? SelectionChanged;

    public PlaylistSearchBox()
    {
        // The Fluent ToggleButton default has different padding and colors from the text box.
        // Keep this selector's chrome scoped, including the hover/checked template states.
        toggle.Classes.Add("playlist-arrow");
        toggle.Content=arrow;
        toggle.Focusable=false;
        ToolTip.SetTip(toggle,"Mostrar todas as playlists");
        AutomationProperties.SetName(toggle,"Mostrar todas as playlists");
        input.Bind(TextBox.BackgroundProperty,input.GetResourceObservable("StudioBackground"));
        input.Bind(TextBox.BorderBrushProperty,input.GetResourceObservable("StudioBorder"));
        toggle.Bind(ToggleButton.BackgroundProperty,toggle.GetResourceObservable("StudioBackground"));
        toggle.Bind(ToggleButton.BorderBrushProperty,toggle.GetResourceObservable("StudioBorder"));
        toggle.Bind(ToggleButton.ForegroundProperty,toggle.GetResourceObservable("StudioForeground"));
        arrow.Bind(Avalonia.Controls.Shapes.Path.StrokeProperty,arrow.GetResourceObservable("StudioForeground"));
        foreach(var (state,resource) in new[]{(":pointerover","StudioTabHover"),(":checked","StudioSurface"),(":pressed","StudioTabHover")})
            Styles.Add(new Style(x=>x.OfType<ToggleButton>().Class("playlist-arrow").Class(state).Template().OfType<ContentPresenter>().Name("PART_ContentPresenter"))
            {Setters={new Setter(ContentPresenter.BackgroundProperty,new DynamicResourceExtension(resource)),new Setter(ContentPresenter.BorderBrushProperty,new DynamicResourceExtension("StudioBorder"))}});
        list.ItemTemplate=new FuncDataTemplate<PlaylistChoice>((choice,_)=>
        {
            var text=new TextBlock{Text=choice?.Label,TextTrimming=TextTrimming.CharacterEllipsis,TextWrapping=TextWrapping.NoWrap};
            ToolTip.SetTip(text,choice?.Label);
            return text;
        });
        var frame=new Border{BorderThickness=new Thickness(1),CornerRadius=new CornerRadius(4),Padding=new Thickness(0,2),Child=new StackPanel{Children={empty,list}}};
        frame.Bind(Border.BackgroundProperty,frame.GetResourceObservable("ComboBoxDropDownBackground"));
        frame.Bind(Border.BorderBrushProperty,frame.GetResourceObservable("ComboBoxDropDownBorderBrush"));
        popup=new Popup{PlacementTarget=root,Placement=PlacementMode.BottomEdgeAlignedLeft,IsLightDismissEnabled=true,Child=frame};
        ToolTip.SetTip(filter,"Mostra só as playlists com esta visibilidade.");
        AutomationProperties.SetName(filter,"Filtrar playlists por visibilidade");
        filter.SelectionChanged+=(_,_)=>Filter("");
        Grid.SetColumn(input,1);Grid.SetColumn(toggle,2);
        root.Children.Add(filter);root.Children.Add(input);root.Children.Add(toggle);root.Children.Add(popup);
        Height=FieldHeight;VerticalAlignment=VerticalAlignment.Center;Content=root;
        root.PropertyChanged+=(_,e)=>{if(e.Property==BoundsProperty)popup.Width=Math.Max(0,root.Bounds.Width);};
        popup.Opened+=(_,_)=>popup.Width=Math.Max(0,root.Bounds.Width);
        popup.Closed+=(_,_)=>{closedAt=DateTime.UtcNow;toggle.IsChecked=false;if(!input.IsKeyboardFocusWithin)ShowSelected();};
        toggle.Click+=(_,_)=>
        {
            // A click on the arrow first light-dismisses the open list; do not reopen it right away.
            if(DateTime.UtcNow-closedAt<TimeSpan.FromMilliseconds(250)){toggle.IsChecked=false;return;}
            if(toggle.IsChecked==true){Filter("");Open();input.Focus();input.SelectAll();}else popup.IsOpen=false;
        };
        input.TextChanged+=(_,_)=>{if(syncing||!input.IsKeyboardFocusWithin)return;Filter(input.Text);Open();};
        input.GotFocus+=(_,_)=>input.SelectAll();
        input.LostFocus+=(_,_)=>{if(!popup.IsOpen)ShowSelected();};
        input.AddHandler(KeyDownEvent,OnInputKey,RoutingStrategies.Tunnel);
        list.AddHandler(PointerReleasedEvent,(_,e)=>
        {
            if((e.Source as Visual)?.FindAncestorOfType<ListBoxItem>(true)?.DataContext is PlaylistChoice c)Choose(c);
        },RoutingStrategies.Bubble,handledEventsToo:true);
        list.KeyDown+=(_,e)=>
        {
            if(e.Key==Key.Enter&&list.SelectedItem is PlaylistChoice c){Choose(c);e.Handled=true;}
            else if(e.Key==Key.Escape){popup.IsOpen=false;input.Focus();e.Handled=true;}
        };
    }

    public IReadOnlyList<PlaylistChoice> ItemsSource
    {
        get=>items;
        set
        {
            items=value??[];
            var keep=selected==null?null:items.FirstOrDefault(p=>p.Id==selected.Id);
            if(selected!=null&&keep==null)popup.IsOpen=false;
            SetSelected(keep);
            Filter(popup.IsOpen&&selected==null?input.Text:"");
        }
    }

    public PlaylistChoice? SelectedItem
    {
        get=>selected;
        set=>SetSelected(value==null?null:items.FirstOrDefault(p=>p.Id==value.Id));
    }

    public string? SelectedValue
    {
        get=>selected?.Id;
        set=>SetSelected(value==null?null:items.FirstOrDefault(p=>p.Id==value));
    }

    /// <summary>Índice em PlaylistPrivacyFilter.Options. Filtra a lista sem mudar a playlist já escolhida.</summary>
    internal int PrivacyFilter{get=>filter.SelectedIndex;set=>filter.SelectedIndex=value;}
    /// <summary>Texto atual do campo (usado pelo teste de interface).</summary>
    internal string Query{get=>input.Text??"";set{input.Text=value;Filter(value);}}
    internal IReadOnlyList<PlaylistChoice> VisibleItems=>(IReadOnlyList<PlaylistChoice>?)list.ItemsSource??[];
    internal void ChooseFirstVisible(){if(VisibleItems.FirstOrDefault() is PlaylistChoice c)Choose(c);}
    internal void VerifyChrome()
    {
        root.Measure(new Size(420,FieldHeight));root.Arrange(new Rect(0,0,420,FieldHeight));
        if(Math.Abs(input.Bounds.Height-toggle.Bounds.Height)>1||Math.Abs(input.Bounds.Y-toggle.Bounds.Y)>1||
           Math.Abs(filter.Bounds.Height-toggle.Bounds.Height)>1||Math.Abs(filter.Bounds.Y-toggle.Bounds.Y)>1||
           toggle.Bounds.Width<36||toggle.Padding!=new Thickness(0)||toggle.Margin!=new Thickness(0)||
           toggle.CornerRadius!=input.CornerRadius||!ReferenceEquals(toggle.Content,arrow))
            throw new InvalidOperationException("Playlist search arrow is not aligned with the input.");
    }


    private void OnInputKey(object? sender,KeyEventArgs e)
    {
        switch(e.Key)
        {
            case Key.Down:
                if(!popup.IsOpen){Filter(input.Text==selected?.Label?"":input.Text);Open();}
                if(list.ItemCount>0){list.SelectedIndex=Math.Clamp(list.SelectedIndex+1,0,list.ItemCount-1);list.ScrollIntoView(list.SelectedIndex);}
                e.Handled=true;break;
            case Key.Up:
                if(popup.IsOpen&&list.ItemCount>0){list.SelectedIndex=Math.Max(0,list.SelectedIndex-1);list.ScrollIntoView(list.SelectedIndex);}
                e.Handled=true;break;
            case Key.Enter:
                if(popup.IsOpen&&(list.SelectedItem as PlaylistChoice??VisibleItems.FirstOrDefault()) is PlaylistChoice c){Choose(c);e.Handled=true;}
                break;
            case Key.Escape:
                if(popup.IsOpen){popup.IsOpen=false;ShowSelected();e.Handled=true;}
                break;
        }
    }

    private void Filter(string? query)
    {
        var allowed=items.Where(p=>PlaylistPrivacyFilter.Matches(PrivacyFilter,p.Privacy)).ToList();
        var visible=CourseDownloader.Core.TextSearch.Filter(allowed,query,p=>p.Title,p=>p.Id,p=>PlaylistPrivacyFilter.SearchWords(p.Privacy));
        list.ItemsSource=visible;
        list.SelectedItem=selected!=null&&visible.Contains(selected)?selected:null;
        empty.Text=items.Count==0?"Nenhuma playlist carregada. Use Atualizar playlists.":allowed.Count==0?PlaylistPrivacyFilter.Empty(PrivacyFilter):"Nenhuma playlist encontrada.";
        empty.IsVisible=visible.Count==0;
    }

    private void Open()
    {
        if(!IsEffectivelyEnabled||popup.IsOpen)return;
        popup.Width=Math.Max(0,root.Bounds.Width);
        popup.IsOpen=true;toggle.IsChecked=true;
    }

    private void Choose(PlaylistChoice choice)
    {
        popup.IsOpen=false;
        SetSelected(choice);
        input.Focus();input.CaretIndex=input.Text?.Length??0;
    }

    private void SetSelected(PlaylistChoice? value)
    {
        var changed=!Equals(selected,value);
        selected=value;ShowSelected();
        if(changed)SelectionChanged?.Invoke(this,EventArgs.Empty);
    }

    private void ShowSelected()
    {
        syncing=true;
        try{input.Text=selected?.Label??"";}
        finally{syncing=false;}
        ToolTip.SetTip(input,selected?.Label??"Digite parte do nome ou do ID da playlist e escolha na lista.");
    }
}
