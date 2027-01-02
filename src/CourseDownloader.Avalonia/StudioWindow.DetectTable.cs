using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.VisualTree;
using CourseDownloader.Core;
namespace CourseDownloader.AvaloniaDesktop;
public sealed partial class StudioWindow
{
    /// <summary>
    /// Detecção longa com você rolando, escrevendo, marcando e removendo: nenhuma linha pode ficar por cima de outra, fora de ordem ou sem os controles.
    /// Os vídeos chegam fora de ordem, como nas três abas da captura, e um ou outro sai da lista.
    /// </summary>
    internal void VerifyDetectTable()
    {
        static void Check(bool ok,string what){if(!ok)throw new InvalidOperationException("detection table: "+what);}
        foreach(var seed in new[]{7,30,40})
        {
            var dialog=new DetectDialog(InstalledVersion){Height=670};dialog.Show(this);
            var random=new Random(seed);var run=new DetectionRun();
            void Layout(){Avalonia.Threading.Dispatcher.UIThread.RunJobs();dialog.UpdateLayout();Avalonia.Threading.Dispatcher.UIThread.RunJobs();}
            T? Any<T>()where T:Control{var all=dialog.Grid.GetVisualDescendants().OfType<T>().Where(c=>c.DataContext is DetectedVideo&&c.IsEffectivelyVisible).ToList();return all.Count==0?null:all[random.Next(all.Count)];}
            using var pointer=new Pointer(Pointer.GetNextFreeId(),PointerType.Mouse,true);
            void Wheel(double lines){dialog.Grid.RaiseEvent(new PointerWheelEventArgs(dialog.Grid,pointer,dialog,new Point(200,500),0,new PointerPointProperties(),KeyModifiers.None,new Vector(0,lines)));}
            var found=new List<MediaItem>();
            void Send(int id)
            {
                found.Add(new(id,$"{id:00}. Vídeo","hls","cdn.site.com",[1080],"00:12:30",false,false,0,$"{id/10+1:00}. Módulo"));found.Sort((a,b)=>a.Id-b.Id);
                dialog.Simulate(run,new CaptureEvent("midias"){Items=found.ToList()},new CaptureEvent("aula",id,426,id%4==0?new string('x',random.Next(20,200)):"Vídeo"));
            }
            dialog.Simulate(run);Layout();
            var order=Enumerable.Range(1,90).ToList();
            for(var i=0;i+3<order.Count;i+=2){var j=i+random.Next(3);(order[i],order[j])=(order[j],order[i]);}
            foreach(var id in order)
            {
                if(random.Next(6)==0)found.RemoveAll(f=>f.Id==id-1);
                Send(id);
                if(random.Next(2)==0)Layout();
                if(random.Next(3)==0)Any<TextBox>()?.Focus();else if(random.Next(5)==0)Any<CheckBox>()?.Focus();
                if(random.Next(4)==0&&dialog.Grid.IsReadOnly==false&&Any<TextBox>()?.DataContext is {} row){dialog.Grid.SelectedItem=row;dialog.Grid.CurrentColumn=dialog.Grid.Columns[3];dialog.Grid.BeginEdit();}
                if(random.Next(5)==0&&dialog.List.Videos.Count>5)dialog.List.Remove([dialog.List.Videos[random.Next(dialog.List.Videos.Count)].Id]);
                if(random.Next(2)==0)Wheel(random.Next(2)==0?-random.Next(1,60):random.Next(1,20));
                Layout();
                var rows=dialog.Grid.GetVisualDescendants().OfType<DataGridRow>().Where(r=>r.IsVisible&&r.Clip is not {Bounds.Height:<=0}).OrderBy(r=>r.Bounds.Top).ToList();
                string Shown()=>$"seed {seed}, after {id}: "+string.Join(", ",rows.Select(r=>$"{(r.DataContext as DetectedVideo)?.Id}@{r.Bounds.Top:0}"));
                Check(rows.Zip(rows.Skip(1)).All(p=>p.Second.Bounds.Top>=p.First.Bounds.Bottom-1),"rows on top of each other, "+Shown());
                var ids=rows.Select(r=>dialog.List.Videos.IndexOf((r.DataContext as DetectedVideo)!)).ToList();
                Check(ids.Count>0&&ids.All(i=>i>=0)&&ids.Zip(ids.Skip(1)).All(p=>p.Second==p.First+1),"wrong rows, "+Shown());
                Check(rows.All(r=>r.GetVisualDescendants().OfType<TextBox>().Any(c=>c.Bounds.Height>0)&&r.GetVisualDescendants().OfType<CheckBox>().Any(c=>c.Bounds.Height>0)&&r.GetVisualDescendants().OfType<Button>().Any(c=>c.Bounds.Height>0)),"row without its controls, "+Shown());
            }
            // Um vídeo novo no meio não tira você do campo que está preenchendo nem rola a tabela.
            var typing=Any<TextBox>()!;var video=(DetectedVideo)typing.DataContext!;
            typing.Focus();typing.Text="Módulo em digitação";typing.SelectionStart=typing.SelectionEnd=6;Layout();
            Send(500);Layout();
            Check(dialog.FocusManager?.GetFocusedElement() is TextBox{Text:"Módulo em digitação",SelectionStart:6} box&&box.DataContext==video&&video.Modulo=="Módulo em digitação","typing interrupted by a new video");
            dialog.EndSimulation();dialog.Close();Layout();
        }
        Console.WriteLine("PASS: detection table keeps one line per video while the list grows");
    }
}
