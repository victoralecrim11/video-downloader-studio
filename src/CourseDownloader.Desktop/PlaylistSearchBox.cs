using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using CourseDownloader.Core;

namespace CourseDownloader.Desktop;

/// <summary>
/// Campo de playlist em que se digita para pesquisar (nome, privacidade ou ID) e se escolhe na lista logo abaixo.
/// Mantém a API usada do ComboBox (ItemsSource, SelectedItem, SelectedValue, SelectionChanged).
/// </summary>
internal sealed class PlaylistSearchBox : UserControl
{
    internal const double FieldHeight = 38;
    private const string Hint = "Digite para pesquisar pelo nome ou ID da playlist";
    private readonly TextBox box = new() { Height = FieldHeight, MinHeight = FieldHeight, Margin = new Thickness(0), VerticalAlignment = VerticalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center, Padding = new Thickness(8, 4, 8, 4), ToolTip = Hint };
    private readonly TextBlock hint = new() { Text = Hint, Margin = new Thickness(9, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false, Opacity = 0.6 };
    private readonly Button toggle = new() { Width = FieldHeight, MinWidth = FieldHeight, Height = FieldHeight, MinHeight = FieldHeight, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(4, 0, 0, 0), Padding = new Thickness(0), ToolTip = "Mostrar todas as playlists", Focusable = false };
    private readonly ComboBox filter = new() { ItemsSource = PlaylistPrivacyFilter.Options, SelectedIndex = 0, Width = 130, Height = FieldHeight, MinHeight = FieldHeight, Margin = new Thickness(0, 0, 4, 0), VerticalAlignment = VerticalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center, ToolTip = "Mostra só as playlists com esta visibilidade" };
    private readonly ListBox list = new() { MaxHeight = 320, BorderThickness = new Thickness(0) };
    private readonly TextBlock footer = new() { Margin = new Thickness(8, 4, 8, 4), FontSize = 11, Opacity = 0.8 };
    private readonly Border panel = new() { BorderThickness = new Thickness(1) };
    private readonly Popup popup = new() { Placement = PlacementMode.Bottom, StaysOpen = false, AllowsTransparency = true };
    private List<PlaylistChoice> items = [];
    private PlaylistChoice? selected;
    private bool syncing;
    private DateTime closedAt;

    public event EventHandler? SelectionChanged;

    public PlaylistSearchBox()
    {
        var arrow=new System.Windows.Shapes.Path{Data=System.Windows.Media.Geometry.Parse("M 1,2 L 6,7 L 11,2"),StrokeThickness=1.6,Width=12,Height=9,Stretch=System.Windows.Media.Stretch.Uniform,HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center};
        arrow.SetResourceReference(System.Windows.Shapes.Shape.StrokeProperty,"StudioText");toggle.Content=arrow;
        ScrollViewer.SetHorizontalScrollBarVisibility(list, ScrollBarVisibility.Disabled);
        var template = new DataTemplate(typeof(PlaylistChoice));
        var text = new FrameworkElementFactory(typeof(TextBlock));
        text.SetBinding(TextBlock.TextProperty, new System.Windows.Data.Binding(nameof(PlaylistChoice.Label)));
        text.SetBinding(ToolTipProperty, new System.Windows.Data.Binding(nameof(PlaylistChoice.Label)));
        text.SetValue(TextBlock.TextTrimmingProperty, TextTrimming.CharacterEllipsis);
        template.VisualTree = text;
        list.ItemTemplate = template;
        foreach (var element in new FrameworkElement[] { panel, list }) element.SetResourceReference(BackgroundProperty, "StudioSurface");
        panel.SetResourceReference(Border.BorderBrushProperty, "StudioBorder");
        list.SetResourceReference(ForegroundProperty, "StudioText");
        footer.SetResourceReference(TextBlock.ForegroundProperty, "StudioText");
        var inner = new DockPanel();
        DockPanel.SetDock(footer, Dock.Bottom);
        inner.Children.Add(footer);
        inner.Children.Add(list);
        panel.Child = inner;
        popup.Child = panel;
        popup.Closed += (_, _) => { closedAt = DateTime.UtcNow; ShowSelected(); };

        var field = new Grid();
        field.Children.Add(box);
        field.Children.Add(hint);
        var grid = new Grid();
        popup.PlacementTarget = grid;
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Grid.SetColumn(field, 1);
        Grid.SetColumn(toggle, 2);
        System.Windows.Automation.AutomationProperties.SetName(filter, "Filtrar playlists por visibilidade");
        grid.Children.Add(filter);
        grid.Children.Add(field);
        grid.Children.Add(toggle);
        grid.Children.Add(popup);
        Height = FieldHeight;
        VerticalAlignment = VerticalAlignment.Center;
        Content = grid;

        FieldHint.Attach(box, hint);
        box.TextChanged += (_, _) =>
        {
            hint.Visibility = string.IsNullOrEmpty(box.Text) ? Visibility.Visible : Visibility.Collapsed;
            if (!syncing && box.IsKeyboardFocused) Open(box.Text);
        };
        box.PreviewKeyDown += OnKeyDown;
        box.GotKeyboardFocus += (_, _) => box.SelectAll();
        // Com StaysOpen=false o clique no botão já fecha a lista antes do Click; sem esta checagem ela reabriria na hora.
        toggle.Click += (_, _) => { if (popup.IsOpen) popup.IsOpen = false; else if ((DateTime.UtcNow - closedAt).TotalMilliseconds > 250) { box.Focus(); Open(null); } };
        list.PreviewMouseLeftButtonUp += (_, e) =>
        {
            if (ItemsControl.ContainerFromElement(list, (DependencyObject)e.OriginalSource) is ListBoxItem { Content: PlaylistChoice choice }) Choose(choice);
        };
    }

    internal void VerifyHint() => FieldHint.Verify(box, hint, "playlist");
    internal void VerifyChrome()
    {
        Measure(new Size(420,FieldHeight));Arrange(new Rect(0,0,420,FieldHeight));UpdateLayout();
        if(Math.Abs(box.ActualHeight-toggle.ActualHeight)>0.5||Math.Abs(toggle.ActualHeight-FieldHeight)>0.5||
           Math.Abs(filter.ActualHeight-FieldHeight)>0.5||Math.Abs(filter.TranslatePoint(new Point(0,0),this).Y-toggle.TranslatePoint(new Point(0,0),this).Y)>0.5||
           Math.Abs(toggle.ActualWidth-FieldHeight)>0.5||
           Math.Abs(box.TranslatePoint(new Point(0,0),this).Y-toggle.TranslatePoint(new Point(0,0),this).Y)>0.5)
            throw new InvalidOperationException("Playlist selector arrow and input are not aligned.");
    }
    /// <summary>Índice em PlaylistPrivacyFilter.Options. Filtra a lista sem mudar a playlist já escolhida.</summary>
    internal int PrivacyFilter { get => filter.SelectedIndex; set => filter.SelectedIndex = value; }
    public string Text => box.Text;
    public bool IsDropDownOpen => popup.IsOpen;
    public IReadOnlyList<PlaylistChoice> Visible => list.ItemsSource as IReadOnlyList<PlaylistChoice> ?? [];

    public IEnumerable<PlaylistChoice>? ItemsSource
    {
        get => items;
        set
        {
            items = value?.ToList() ?? [];
            var keep = selected == null ? null : items.FirstOrDefault(i => i.Id == selected.Id);
            SetSelected(keep, keep != selected);
            if (popup.IsOpen) Open(box.Text);
        }
    }

    public PlaylistChoice? SelectedItem { get => selected; set => SetSelected(value, true); }

    public string? SelectedValue
    {
        get => selected?.Id;
        set => SetSelected(value == null ? null : items.FirstOrDefault(i => i.Id == value), true);
    }

    /// <summary>Aplica o mesmo filtro da digitação; usado pelo autoteste.</summary>
    public void Search(string? text)
    {
        syncing = true; box.Text = text ?? ""; syncing = false;
        Open(text);
    }

    public void CloseDropDown() { popup.IsOpen = false; ShowSelected(); }

    private void SetSelected(PlaylistChoice? value, bool notify)
    {
        if (Equals(selected, value)) { ShowSelected(); return; }
        selected = value;
        ShowSelected();
        if (notify) SelectionChanged?.Invoke(this, EventArgs.Empty);
    }

    private void ShowSelected()
    {
        if (popup.IsOpen) return;
        syncing = true;
        box.Text = selected?.Label ?? "";
        syncing = false;
    }

    private void Open(string? query)
    {
        // Com o texto igual ao da playlist já escolhida, mostra todas do filtro para o usuário poder trocar.
        var allowed = items.Where(p => PlaylistPrivacyFilter.Matches(PrivacyFilter, p.Privacy)).ToList();
        var shown = string.IsNullOrWhiteSpace(query) || items.Any(i => i.Label == query) ? allowed
            : CourseDownloader.Core.TextSearch.Filter(allowed, query, p => p.Title, p => PlaylistPrivacyFilter.SearchWords(p.Privacy), p => p.Id).ToList();
        list.ItemsSource = shown;
        list.SelectedItem = selected != null && shown.Contains(selected) ? selected : shown.FirstOrDefault();
        footer.Text = items.Count == 0 ? "Nenhuma playlist carregada. Use Atualizar playlists." :
            allowed.Count == 0 ? PlaylistPrivacyFilter.Empty(PrivacyFilter) :
            shown.Count == 0 ? "Nenhuma playlist encontrada com esse texto." :
            shown.Count == items.Count ? $"{items.Count} playlist(s)" : $"{shown.Count} de {items.Count} playlist(s)";
        panel.Width = Math.Max(ActualWidth, 260);
        if (!popup.IsOpen) popup.IsOpen = true;
        if (list.SelectedItem != null) list.ScrollIntoView(list.SelectedItem);
    }

    private void Choose(PlaylistChoice choice)
    {
        popup.IsOpen = false;
        SetSelected(choice, true);
        ShowSelected();
        box.CaretIndex = 0;
    }

    private void OnKeyDown(object sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Down or Key.Up:
                if (!popup.IsOpen) { Open(null); e.Handled = true; return; }
                var shown = Visible;
                if (shown.Count == 0) return;
                list.SelectedIndex = Math.Clamp(list.SelectedIndex + (e.Key == Key.Down ? 1 : -1), 0, shown.Count - 1);
                list.ScrollIntoView(list.SelectedItem);
                e.Handled = true;
                break;
            case Key.Enter:
                if (popup.IsOpen && list.SelectedItem is PlaylistChoice choice) { Choose(choice); e.Handled = true; }
                break;
            case Key.Tab:
                popup.IsOpen = false;
                break;
            case Key.Escape:
                if (popup.IsOpen) { popup.IsOpen = false; e.Handled = true; }
                break;
        }
    }
}
