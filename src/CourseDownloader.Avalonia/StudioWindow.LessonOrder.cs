using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.VisualTree;
using CourseDownloader.Core;

namespace CourseDownloader.AvaloniaDesktop;

/// <summary>Mudar a ordem das aulas: arrastar pela alça, Alt+setas, botões ou número da posição. As regras ficam em <see cref="LessonOrder"/>.</summary>
public sealed partial class StudioWindow
{
    private const string HandleClass = "mover-aula";
    private readonly NumericUpDown moveNumber=new(){Minimum=1,Maximum=99999,Value=1,FormatString="0",Width=120,VerticalContentAlignment=VerticalAlignment.Center,Margin=new Thickness(0,0,10,8)};
    private readonly Border dropLine=new(){Height=3,Background=Avalonia.Media.Brushes.DodgerBlue,VerticalAlignment=VerticalAlignment.Top,IsHitTestVisible=false,IsVisible=false};
    private readonly Avalonia.Threading.DispatcherTimer dragScroll=new(){Interval=TimeSpan.FromMilliseconds(60)};
    private Point? dragStart;
    private double dragY;
    private int? dropGap;

    private static DataGridColumn MoveColumn()=>new DataGridTemplateColumn{Header="",Width=new DataGridLength(34),MinWidth=34,IsReadOnly=true,CanUserResize=false,
        CellTemplate=new FuncDataTemplate<LessonRow>((_,_)=>
        {
            var handle=new Border{Background=Avalonia.Media.Brushes.Transparent,Cursor=new Cursor(StandardCursorType.SizeNorthSouth),
                Child=new TextBlock{Text=LessonOrder.HandleText,FontSize=17,HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center}};
            handle.Classes.Add(HandleClass);ToolTip.SetTip(handle,LessonOrder.HandleTip);
            return handle;
        })};

    private Control[] MoveControls()
    {
        locked.Add(moveNumber);ToolTip.SetTip(moveNumber,LessonOrder.MoveToTip);
        return [ActionButton(LessonOrder.UpLabel,()=>RunSync(()=>ShiftLessons(true))),ActionButton(LessonOrder.DownLabel,()=>RunSync(()=>ShiftLessons(false))),
            ActionButton(LessonOrder.MoveToLabel,()=>RunSync(MoveToNumber)),moveNumber];
    }

    private void SetUpLessonOrder()
    {
        dragScroll.Tick+=(_,_)=>ScrollWhileDragging();
        list.AddHandler(KeyDownEvent,(_,e)=>
        {
            if(e.KeyModifiers==KeyModifiers.Alt&&e.Key is (Key.Up or Key.Down)){ShiftLessons(e.Key==Key.Up);e.Handled=true;}
            else if(e.Key==Key.Escape&&dragStart!=null){EndDrag();e.Handled=true;}
        },RoutingStrategies.Tunnel);
        list.AddHandler(PointerPressedEvent,(_,e)=>
        {
            if(!e.GetCurrentPoint(list).Properties.IsLeftButtonPressed||HandleRow(e.Source as Visual) is not {} row)return;
            e.Handled=true;
            if(!StartDrag(row))return;
            dragStart=e.GetPosition(list);e.Pointer.Capture(list);
        },RoutingStrategies.Tunnel);
        list.AddHandler(PointerMovedEvent,(_,e)=>
        {
            if(dragStart is not {} start)return;
            e.Handled=true;dragY=e.GetPosition(list).Y;
            if(dropGap==null&&Math.Abs(dragY-start.Y)<4)return;
            ShowDropLine(dragY);dragScroll.Start();
        },RoutingStrategies.Tunnel);
        list.AddHandler(PointerReleasedEvent,(_,e)=>
        {
            if(dragStart==null)return;
            var gap=dropGap;EndDrag();e.Pointer.Capture(null);e.Handled=true;
            if(gap is {} target)DropLessons(target);
        },RoutingStrategies.Tunnel);
        list.PointerCaptureLost+=(_,_)=>EndDrag();
    }

    private void MoveToNumber()
    {
        if(moveNumber.Value is not {} number){status.Text=LessonOrder.InvalidNumber;return;}
        MoveLessons((all,selected)=>LessonOrder.MoveTo(all,selected,r=>r.Order,decimal.ToInt32(number)));
    }
    private void ShiftLessons(bool up)=>MoveLessons((all,selected)=>LessonOrder.Shift(all,selected,up));
    private void DropLessons(int gap)=>MoveLessons((all,selected)=>LessonOrder.Drop(all,selected,gap));

    private void MoveLessons(Func<List<LessonRow>,HashSet<LessonRow>,List<LessonRow>> arrange)
    {
        if(operation!=null){status.Text=LessonOrder.Busy;return;}
        var selected=list.SelectedItems.OfType<LessonRow>().ToHashSet();
        if(selected.Count==0){status.Text=LessonOrder.NothingSelected;return;}
        var focused=list.IsKeyboardFocusWithin;
        var current=LessonOrder.Sorted(rows,r=>r.Order);
        var target=arrange(current,selected);
        if(target.SequenceEqual(rows))return;
        var numbers=LessonOrder.Numbers(rows,r=>r.Order);
        LinkFiles(target.Where((row,i)=>row.Order!=numbers[i]).ToList());
        for(var i=0;i<target.Count;i++)if(target[i].Order!=numbers[i])target[i].Edit(target[i].Lesson with {Ordem=numbers[i]});
        Arrange(target);
        list.SelectedItems.Clear();
        foreach(var row in target.Where(selected.Contains))list.SelectedItems.Add(row);
        list.ScrollIntoView(target.Last(selected.Contains),null);list.ScrollIntoView(target.First(selected.Contains),null);
        if(focused)list.Focus();
        ScanDestination();Refresh();ScheduleTableSave();
        status.Text=LessonOrder.Done(selected.Count);
    }
    private void Arrange(List<LessonRow> target)
    {
        for(var i=0;i<target.Count;i++)
            if(!ReferenceEquals(rows[i],target[i])){rows.Remove(target[i]);rows.Insert(i,target[i]);}
    }
    /// <summary>Guarda na aula o arquivo que ela já tem, antes de o número mudar: o nome dele continua com o número antigo.</summary>
    private void LinkFiles(List<LessonRow> moving)
    {
        string destination;
        try{destination=Root();}catch(Exception ex) when(ex is FormatException or ArgumentException or NotSupportedException){return;}
        var manifest=new CourseManifest(CourseName(),module.Text,[]){SemSubpastas=moduleFolders.IsChecked!=true};
        var owned=OwnedFiles();
        foreach(var row in moving.Where(r=>r.LocalPath==null))
            if(ExistingVideos.Find(destination,manifest,row.Lesson,direct.IsChecked==true,DownloadExtension,owned) is {Exact:true} match)row.LocalPath=match.Path;
    }
    private HashSet<string> OwnedFiles()=>ExistingVideos.Owned(rows.Select(r=>r.LocalPath));

    private static LessonRow? HandleRow(Visual? source)=>
        source?.GetSelfAndVisualAncestors().OfType<Border>().FirstOrDefault(b=>b.Classes.Contains(HandleClass))?.DataContext as LessonRow;
    private bool StartDrag(LessonRow row)
    {
        if(operation!=null){status.Text=LessonOrder.Busy;return false;}
        if(!list.SelectedItems.Contains(row)){list.SelectedItems.Clear();list.SelectedItems.Add(row);}
        // Números repetidos ou fora de sequência vindos de uma lista antiga: mostra a ordem real antes de arrastar.
        var ordered=LessonOrder.Sorted(rows,r=>r.Order);
        if(!ordered.SequenceEqual(rows)){Arrange(ordered);list.ScrollIntoView(row,null);status.Text=LessonOrder.ViewRestored;return false;}
        list.Focus();
        return true;
    }
    private void EndDrag(){dragScroll.Stop();dragStart=null;dropGap=null;dropLine.IsVisible=false;}
    private List<(int Index,double Top,double Height)> VisibleRows()=>list.GetVisualDescendants().OfType<DataGridRow>().Where(r=>r.IsVisible&&r.DataContext is LessonRow)
        .Select(r=>(rows.IndexOf((LessonRow)r.DataContext!),r.TranslatePoint(default,list)?.Y??0,r.Bounds.Height)).Where(r=>r.Item1>=0).OrderBy(r=>r.Item1).ToList();
    /// <summary>Espaço entre linhas mais perto do ponteiro, com a linha azul que mostra onde as aulas vão ficar.</summary>
    private void ShowDropLine(double y)
    {
        var visible=VisibleRows();if(visible.Count==0)return;
        var above=visible.LastOrDefault(r=>y>r.Top+r.Height/2,(-1,0,0));
        double line;
        (dropGap,line)=above.Item1<0?(visible[0].Index,visible[0].Top):(above.Item1+1,above.Item2+above.Item3);
        dropLine.Margin=new Thickness(0,Math.Clamp(line-1.5,0,Math.Max(0,list.Bounds.Height-dropLine.Height)),0,0);
        dropLine.IsVisible=true;
    }
    private void ScrollWhileDragging()
    {
        if(dropGap==null)return;
        var visible=VisibleRows();if(visible.Count==0)return;
        int next;
        if(dragY<visible[0].Top+12||dragY<40)next=visible[0].Index-1;
        else if(dragY>list.Bounds.Height-20)next=visible[^1].Index+1;
        else return;
        if(next<0||next>=rows.Count)next=Math.Clamp(next,0,rows.Count-1);
        list.ScrollIntoView(rows[next],null);list.UpdateLayout();ShowDropLine(dragY);
    }

    private void VerifyLessonOrder(Action layout)
    {
        static void Require(bool ok,string message){if(!ok)throw new InvalidOperationException("Lesson order regression: "+message+".");}
        var before=Snapshot(true);var (oldRoot,oldDirect)=(root.Text,direct.IsChecked);
        var folder=Directory.CreateTempSubdirectory("studio-order-").FullName;
        try
        {
            root.Text=folder;direct.IsChecked=true;
            SetManifest(new CourseManifest("Ordem",null,Enumerable.Range(1,5).Select(i=>new Lesson(i,"Aula "+(char)('A'+i-1),$"https://example.com/{i}.m3u8")).ToList()));
            var file=Path.Combine(folder,"004 - Aula D.mp4");File.WriteAllText(file,"sintético");
            string Order()=>string.Concat(rows.Select(r=>$"{r.Order}{r.Title[^1]}"));
            void Select(params int[] indexes){list.SelectedItems.Clear();foreach(var i in indexes)list.SelectedItems.Add(rows[i]);}
            layout();
            Require(list.GetVisualDescendants().OfType<Border>().Any(b=>b.Classes.Contains(HandleClass)&&HandleRow(b)==rows[0]),"drag handle not found");

            Select(3);ShiftLessons(true);
            Require(Order()=="1A2B3D4C5E"&&rows[2].LocalPath==file,"move up lost the downloaded file");
            Require(list.SelectedItems.OfType<LessonRow>().Single()==rows[2],"selection lost after moving");
            ScanDestination();
            Require(rows[2].LocalPath==file&&rows[2].State=="Local"&&rows[3].State=="Aguardando","file offered to another lesson");

            Select(0,2);Require(StartDrag(rows[2]),"drag refused");list.ScrollIntoView(rows[^1],null);layout();
            var last=VisibleRows()[^1];ShowDropLine(last.Top+last.Height-2);
            Require(dropGap==5&&dropLine.IsVisible,"drop position");
            var gap=dropGap!.Value;EndDrag();DropLessons(gap);
            Require(Order()=="1B2C3E4A5D"&&!dropLine.IsVisible&&rows[4].LocalPath==file,"dragging several lessons");
            moveNumber.Value=1;Select(4);MoveToNumber();
            Require(Order()=="1D2B3C4E5A","move to a number");

            // Trocar de pasta e voltar não pode soltar o arquivo de uma aula que mudou de número.
            var other=Directory.CreateDirectory(Path.Combine(folder,"outra")).FullName;
            root.Text=other;ScanDestination();Require(rows[0].State=="Aguardando","file outside the folder counted as local");
            root.Text=folder;ScanDestination();Require(rows[0].LocalPath==file&&rows[0].State=="Local","file lost after changing folders");
            operation=new();Select(1);ShiftLessons(true);
            Require(Order()=="1D2B3C4E5A"&&status.Text==LessonOrder.Busy,"order changed during a download");
        }
        finally
        {
            operation?.Dispose();operation=null;
            root.Text=oldRoot;direct.IsChecked=oldDirect;Directory.Delete(folder,true);SetManifest(before);
        }
        Console.WriteLine("PASS: lessons reordered without losing downloaded files");
    }
}
