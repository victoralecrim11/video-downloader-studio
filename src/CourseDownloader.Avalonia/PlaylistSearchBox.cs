using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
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
    private readonly TextBox input=new(){Watermark="Digite para pesquisar a playlist (nome ou ID)"};
    private readonly ToggleButton toggle=new(){Content="▾",Width=36,HorizontalContentAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Stretch};
    private readonly ListBox list=new(){MaxHeight=320};
    private readonly TextBlock empty=new(){Text="Nenhuma playlist encontrada.",Margin=new Thickness(10,8),Opacity=0.7,IsVisible=false};
    private readonly Popup popup;
    private readonly Grid root=new(){ColumnDefinitions=new ColumnDefinitions("*,Auto"),ColumnSpacing=4};
    private IReadOnlyList<PlaylistChoice> items=[];
    private PlaylistChoice? selected;
    private bool syncing;
    private DateTime closedAt;

    public event EventHandler? SelectionChanged;

    public PlaylistSearchBox()
    {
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
        Grid.SetColumn(toggle,1);
        root.Children.Add(input);root.Children.Add(toggle);root.Children.Add(popup);
        Content=root;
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
            Filter(popup.IsOpen?input.Text:"");
            SetSelected(selected==null?null:items.FirstOrDefault(p=>p.Id==selected.Id));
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

    /// <summary>Texto atual do campo (usado pelo teste de interface).</summary>
    internal string Query{get=>input.Text??"";set{input.Text=value;Filter(value);}}
    internal IReadOnlyList<PlaylistChoice> VisibleItems=>(IReadOnlyList<PlaylistChoice>?)list.ItemsSource??[];
    internal void ChooseFirstVisible(){if(VisibleItems.FirstOrDefault() is PlaylistChoice c)Choose(c);}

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
        var visible=CourseDownloader.Core.TextSearch.Filter(items,query,p=>p.Title,p=>p.Id,p=>p.Privacy,p=>PrivacyLabel(p.Privacy));
        list.ItemsSource=visible;
        list.SelectedItem=selected!=null&&visible.Contains(selected)?selected:null;
        empty.Text=items.Count==0?"Nenhuma playlist carregada. Use Atualizar playlists.":"Nenhuma playlist encontrada.";
        empty.IsVisible=visible.Count==0;
    }

    private static string PrivacyLabel(string privacy)=>privacy switch{"private"=>"privada","unlisted"=>"não listada","public"=>"pública",_=>privacy};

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
