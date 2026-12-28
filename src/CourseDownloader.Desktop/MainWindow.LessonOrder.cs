using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using CourseDownloader.Core;

namespace CourseDownloader.Desktop;

/// <summary>Mudar a ordem das aulas: arrastar pela alça, Alt+setas, botões ou número da posição. As regras ficam em <see cref="LessonOrder"/>.</summary>
public partial class MainWindow
{
    private readonly System.Windows.Threading.DispatcherTimer dragScroll = new() { Interval = TimeSpan.FromMilliseconds(60) };
    private Point? dragStart;
    private int? dropGap;

    private void SetUpLessonOrder()
    {
        dragScroll.Tick += (_, _) => ScrollWhileDragging();
        LessonGrid.PreviewKeyDown += (_, e) =>
        {
            var key = e.Key == Key.System ? e.SystemKey : e.Key;
            if (Keyboard.Modifiers == ModifierKeys.Alt && key is (Key.Up or Key.Down)) { ShiftLessons(key == Key.Up); e.Handled = true; }
            else if (key == Key.Escape && dragStart != null) { EndDrag(); e.Handled = true; }
        };
        LessonGrid.PreviewMouseLeftButtonDown += (_, e) =>
        {
            if (HandleRow(e.OriginalSource as DependencyObject) is not { } row) return;
            e.Handled = true;
            if (!StartDrag(row)) return;
            dragStart = e.GetPosition(LessonGrid);
            LessonGrid.CaptureMouse();
        };
        LessonGrid.PreviewMouseMove += (_, e) =>
        {
            if (dragStart is not { } start) return;
            e.Handled = true;
            var point = e.GetPosition(LessonGrid);
            if (dropGap == null && Math.Abs(point.Y - start.Y) < SystemParameters.MinimumVerticalDragDistance) return;
            ShowDropLine(point.Y);
            dragScroll.Start();
        };
        LessonGrid.PreviewMouseLeftButtonUp += (_, e) =>
        {
            if (dragStart == null) return;
            var gap = dropGap;
            EndDrag();
            e.Handled = true;
            if (gap is { } target) DropLessons(target);
        };
        LessonGrid.LostMouseCapture += (_, _) => EndDrag();
    }

    private void MoveUpClick(object sender, RoutedEventArgs e) => ShiftLessons(true);
    private void MoveDownClick(object sender, RoutedEventArgs e) => ShiftLessons(false);
    private void MoveToClick(object sender, RoutedEventArgs e)
    {
        if (!int.TryParse(MoveNumber.Text.Trim(), out var number) || number < 1) { Summary.Text = LessonOrder.InvalidNumber; return; }
        MoveLessons((all, selected) => LessonOrder.MoveTo(all, selected, r => r.Ordem, number));
    }
    private void MoveNumberKeyDown(object sender, KeyEventArgs e) { if (e.Key == Key.Enter) { MoveToClick(sender, e); e.Handled = true; } }
    private void ShiftLessons(bool up) => MoveLessons((all, selected) => LessonOrder.Shift(all, selected, up));
    private void DropLessons(int gap) => MoveLessons((all, selected) => LessonOrder.Drop(all, selected, gap));

    private void MoveLessons(Func<List<LessonRow>, HashSet<LessonRow>, List<LessonRow>> arrange)
    {
        if (cancellation != null) { Summary.Text = LessonOrder.Busy; return; }
        if (!LessonGrid.CommitEdit(DataGridEditingUnit.Cell, true) || !LessonGrid.CommitEdit(DataGridEditingUnit.Row, true)) { Summary.Text = "Corrija a edição da tabela."; return; }
        var selected = SelectedRows().ToHashSet();
        if (selected.Count == 0) { Summary.Text = LessonOrder.NothingSelected; return; }
        var focused = LessonGrid.IsKeyboardFocusWithin;
        ShowInOrder();
        var target = arrange([.. rows], selected);
        if (target.SequenceEqual(rows)) return;
        var numbers = LessonOrder.Numbers(rows, r => r.Ordem);
        LinkFiles(target.Where((row, i) => row.Ordem != numbers[i]).ToHashSet());
        for (var i = 0; i < target.Count; i++) target[i].Ordem = numbers[i];
        Arrange(target);
        LessonGrid.UnselectAllCells();
        foreach (var row in target.Where(selected.Contains)) LessonGrid.SelectedItems.Add(row);
        var first = target.First(selected.Contains);
        LessonGrid.ScrollIntoView(target.Last(selected.Contains)); LessonGrid.ScrollIntoView(first);
        LessonGrid.CurrentCell = new DataGridCellInfo(first, TitleColumn);
        // A célula com o foco sai da tela ao mover; sem devolver o foco, Alt+seta só funcionaria uma vez.
        if (focused) { LessonGrid.UpdateLayout(); ((IInputElement?)TitleColumn.GetCellContent(first)?.Parent ?? LessonGrid).Focus(); }
        ScanExisting();
        Summary.Text = LessonOrder.Done(selected.Count);
    }

    /// <summary>Guarda na aula o arquivo que ela já tem, antes de o número mudar: o nome dele continua com o número antigo.</summary>
    private void LinkFiles(IReadOnlySet<LessonRow> moving)
    {
        string root;
        try { root = Root(); } catch (Exception ex) when (ex is FormatException or ArgumentException or NotSupportedException) { return; }
        var manifest = Snapshot();
        var owned = OwnedFiles();
        foreach (var row in moving.Where(r => r.LocalPath == null))
            if (ExistingVideos.Find(root, manifest, row.ToLesson(), Direct, DownloadExtension, owned) is { Exact: true } match) row.LocalPath = match.Path;
    }
    private HashSet<string> OwnedFiles() => ExistingVideos.Owned(rows.Select(r => r.LocalPath));
    /// <summary>A aula tem o próprio arquivo, na pasta escolhida.</summary>
    private static bool HasFile(LessonRow row, string root) => row.LocalPath != null && LocalLibrary.IsInside(root, row.LocalPath) && ExistingVideos.IsUsable(row.LocalPath);

    private bool HasFile(LessonRow row)
    {
        try { return HasFile(row, Root()); }
        catch (Exception ex) when (ex is FormatException or ArgumentException or NotSupportedException) { return false; }
    }

    /// <summary>Volta a tabela para a sequência das aulas, se estiver ordenada por outra coluna ou com números editados à mão.</summary>
    /// <returns>Verdadeiro se as linhas mudaram de lugar na tela.</returns>
    private bool ShowInOrder()
    {
        var before = LessonGrid.Items.OfType<LessonRow>().ToList();
        LessonGrid.Items.SortDescriptions.Clear();
        foreach (var column in LessonGrid.Columns) column.SortDirection = null;
        Arrange(LessonOrder.Sorted(rows, r => r.Ordem));
        return !before.SequenceEqual(rows);
    }
    private void Arrange(List<LessonRow> target)
    {
        for (var i = 0; i < target.Count; i++)
            if (!ReferenceEquals(rows[i], target[i])) rows.Move(rows.IndexOf(target[i]), i);
    }

    private LessonRow? HandleRow(DependencyObject? source)
    {
        while (source is Visual and not DataGridCell) source = VisualTreeHelper.GetParent(source);
        return source is DataGridCell cell && cell.Column == MoveColumn ? cell.DataContext as LessonRow : null;
    }
    private bool StartDrag(LessonRow row)
    {
        if (cancellation != null) { Summary.Text = LessonOrder.Busy; return false; }
        if (!LessonGrid.CommitEdit(DataGridEditingUnit.Cell, true) || !LessonGrid.CommitEdit(DataGridEditingUnit.Row, true)) { Summary.Text = "Corrija a edição da tabela."; return false; }
        if (!SelectedRows().Contains(row)) { LessonGrid.UnselectAllCells(); LessonGrid.SelectedItems.Add(row); }
        if (ShowInOrder()) { LessonGrid.ScrollIntoView(row); Summary.Text = LessonOrder.ViewRestored; return false; }
        LessonGrid.Focus();
        return true;
    }
    private void EndDrag()
    {
        dragScroll.Stop(); dragStart = null; dropGap = null; DropLine.Visibility = Visibility.Collapsed;
        if (LessonGrid.IsMouseCaptured) LessonGrid.ReleaseMouseCapture();
    }
    /// <summary>Espaço entre linhas mais perto do ponteiro, com a linha azul que mostra onde as aulas vão ficar.</summary>
    private void ShowDropLine(double y)
    {
        double? line = null;
        for (var index = 0; index < rows.Count; index++)
        {
            if (LessonGrid.ItemContainerGenerator.ContainerFromIndex(index) is not DataGridRow { IsVisible: true } view) { if (line != null) break; continue; }
            var top = view.TranslatePoint(default, LessonGrid).Y;
            if (line == null || y > top + view.ActualHeight / 2) (dropGap, line) = y > top + view.ActualHeight / 2 ? (index + 1, top + view.ActualHeight) : (index, top);
            else break;
        }
        if (line is not { } position) return;
        DropLine.Margin = new Thickness(0, Math.Clamp(position - 1.5, 0, Math.Max(0, LessonGrid.ActualHeight - DropLine.Height)), 0, 0);
        DropLine.Visibility = Visibility.Visible;
    }
    private void ScrollWhileDragging()
    {
        if (dropGap == null || FindScroll(LessonGrid) is not { } scroll) return;
        var y = Mouse.GetPosition(LessonGrid).Y;
        if (y < 40) scroll.LineUp();
        else if (y > LessonGrid.ActualHeight - 16) scroll.LineDown();
        else return;
        LessonGrid.UpdateLayout();
        ShowDropLine(y);
    }
    private static ScrollViewer? FindScroll(DependencyObject parent)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            if ((child as ScrollViewer ?? FindScroll(child)) is { } scroll) return scroll;
        }
        return null;
    }

    private void VerifyLessonOrder(string folder)
    {
        static void Require(bool ok, string message) { if (!ok) throw new InvalidOperationException("Lesson order regression: " + message + "."); }
        var root = Path.Combine(folder, "ordem");
        Directory.CreateDirectory(root);
        var (destination, direct, course, module) = (Destination.Text, DirectDestination.IsChecked, CourseName.Text, ModuleName.Text);
        var before = rows.Select(r => r.ToLesson()).ToList();
        try
        {
            rows.Clear(); localLibraryLoaded = false;
            Destination.Text = root; DirectDestination.IsChecked = true;
            LoadManifest(new CourseManifest("Ordem", null, Enumerable.Range(1, 5).Select(i => new Lesson(i, "Aula " + (char)('A' + i - 1), $"https://example.com/{i}.m3u8")).ToList()));
            var file = Path.Combine(root, "004 - Aula D.mp4");
            File.WriteAllText(file, "sintético");
            ScanExisting();
            string Order() => string.Concat(rows.Select(r => $"{r.Ordem}{r.Titulo[^1]}"));
            void Select(params int[] indexes) { LessonGrid.UnselectAllCells(); foreach (var i in indexes) LessonGrid.SelectedItems.Add(rows[i]); }
            LessonGrid.ScrollIntoView(rows[0]);
            UpdateLayout();
            Require(MoveColumn.GetCellContent(rows[0]) is { } handle && HandleRow(handle) == rows[0] && HandleRow(TitleColumn.GetCellContent(rows[0])) == null, "drag handle not found");

            Select(3); ShiftLessons(true);
            Require(Order() == "1A2B3D4C5E" && rows[2].LocalPath == file && rows[2].PercentValue == 100 && rows[3].PercentValue == 0, "move up lost the downloaded file");
            Require(SelectedRows().Single() == rows[2], "selection lost after moving");
            Require(OwnedFiles().Contains(file) && ExistingVideos.Find(root, Snapshot(), rows[3].ToLesson(), true, ".mp4", OwnedFiles()) == null, "file offered to another lesson");

            Select(0, 2);
            LessonGrid.ScrollIntoView(rows[2]); UpdateLayout();
            // Os eventos do botão esquerdo são diretos: só o PreviewMouseDown/Up percorre a tabela, como num clique real.
            void Mouse(RoutedEvent type, object source) => ((UIElement)source).RaiseEvent(new MouseButtonEventArgs(System.Windows.Input.Mouse.PrimaryDevice, 0, MouseButton.Left) { RoutedEvent = type });
            Mouse(PreviewMouseDownEvent, MoveColumn.GetCellContent(rows[2])!);
            Require(dragStart != null && SelectedRows().Count == 2, "drag refused or selection lost");
            LessonGrid.ScrollIntoView(rows[4]);
            UpdateLayout();
            var last = (DataGridRow)LessonGrid.ItemContainerGenerator.ContainerFromIndex(4);
            ShowDropLine(last.TranslatePoint(new Point(0, last.ActualHeight - 2), LessonGrid).Y);
            Require(dropGap == 5 && DropLine.IsVisible, "drop position");
            Mouse(PreviewMouseUpEvent, LessonGrid);
            Require(Order() == "1B2C3E4A5D" && !DropLine.IsVisible && rows[4].LocalPath == file && rows[4].PercentValue == 100, "dragging several lessons");

            MoveNumber.Text = "1"; Select(4); MoveToClick(this, new RoutedEventArgs());
            Require(Order() == "1D2B3C4E5A", "move to a number");
            LessonGrid.Items.SortDescriptions.Add(new System.ComponentModel.SortDescription(nameof(LessonRow.Titulo), System.ComponentModel.ListSortDirection.Descending));
            Require(!StartDrag(rows[1]) && LessonGrid.Items.OfType<LessonRow>().SequenceEqual(rows) && Order() == "1D2B3C4E5A", "sorted view changed the lesson order");

            tableStore = OpenTableStore(root);
            Require(SaveTable(), "order not saved");
            rows.Clear(); RestoreTable();
            Require(Order() == "1D2B3C4E5A" && rows[0].LocalPath == file, "order lost after reopening");
            cancellation = new();
            Select(1); ShiftLessons(true);
            Require(Order() == "1D2B3C4E5A" && Summary.Text == LessonOrder.Busy, "order changed during a download");
        }
        finally
        {
            cancellation?.Dispose(); cancellation = null; tableStore = null; tableTimer.Stop();
            Destination.Text = destination; DirectDestination.IsChecked = direct;
            LoadManifest(new CourseManifest(course, module, before));
        }
    }
}
