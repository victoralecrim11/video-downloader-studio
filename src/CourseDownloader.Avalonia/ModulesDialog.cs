using Avalonia;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Layout;
using Avalonia.Media;
using CourseDownloader.Core;

namespace CourseDownloader.AvaloniaDesktop;

internal sealed class ModulesDialog : Window
{
    private readonly List<Lesson> original;
    private List<Lesson> draft;
    private readonly RadioButton manual=new(){Content="Manual por seleção",GroupName="mode",IsChecked=true,Margin=new Thickness(0,0,20,0)};
    private readonly RadioButton automatic=new(){Content="Automática por quantidade",GroupName="mode",Margin=new Thickness(0,0,20,0)};
    private readonly RadioButton divide=new(){Content="Dividir pelo número de módulos",GroupName="mode"};
    private readonly TextBox prefix=new(){Text="Módulo"};
    private readonly NumericUpDown number=new(){Minimum=1,Maximum=int.MaxValue,Value=1};
    private readonly NumericUpDown quantity=new(){Minimum=1,Maximum=int.MaxValue,Value=1};
    private readonly NumericUpDown total=new(){Minimum=1,Maximum=int.MaxValue,Value=1};
    private readonly TextBlock numberLabel=new();
    private readonly DataGrid preview=new(){AutoGenerateColumns=false,IsReadOnly=true,SelectionMode=DataGridSelectionMode.Extended,CanUserSortColumns=false};
    private readonly TextBlock message=new(){TextWrapping=TextWrapping.Wrap};
    private readonly CheckBox move=new(){Content="Mover também os MP4 existentes para os novos módulos"};
    private readonly Button assign=Action("Atribuir à seleção","purple");
    private readonly Button apply=Action("Aplicar módulos","green");
    private readonly WrapPanel manualActions=new();
    public List<Lesson>? Result {get;private set;}
    /// <summary>O usuário preferiu ler os módulos do site do curso em vez de atribuir à mão.</summary>
    public bool FetchModules{get;private set;}
    private readonly Button fetch=Action(VideoCompiler.FetchModulesLabel,"blue");
    internal bool CanFetch=>fetch.IsEffectivelyVisible;
    internal bool CanApply=>apply.IsEnabled;
    internal void UseAutomatic()=>automatic.IsChecked=true;
    internal void UseDivision(int modules){divide.IsChecked=true;total.Value=modules;}
    public bool MoveFiles=>move.IsChecked==true;
    private static Button Action(string text,string color)
    {
        var b=new Button{Content=text,MinHeight=40,Padding=new Thickness(16,8),Margin=new Thickness(0,0,10,6)};
        if(color!="")b.Classes.Add(color);return b;
    }
    private static Control Field(string label,Control input)=>new StackPanel{Spacing=4,Children={new TextBlock{Text=label},input}};
    private readonly Control perModule,moduleTotal;
    // Módulos só para a união: todas as aulas precisam de um, e nenhum arquivo é movido.
    private readonly bool forUnion;
    public ModulesDialog(List<Lesson> lessons,string initialPrefix,int initialNumber,int initialQuantity,bool moveExisting,bool forUnion=false)
    {
        this.forUnion=forUnion;
        original=lessons.OrderBy(a=>a.Ordem).ToList();draft=original.ToList();
        Title=forUnion?"Módulos para o MP4 único":"Distribuir módulos";Width=850;Height=640;MinWidth=570;MinHeight=480;WindowStartupLocation=WindowStartupLocation.CenterOwner;
        prefix.Text=initialPrefix;number.Value=initialNumber;quantity.Value=initialQuantity;total.Value=CourseManifest.ModuleCount(original);move.IsChecked=moveExisting;
        if(forUnion){move.IsVisible=false;apply.Content="Continuar";}
        preview.Columns.Add(new DataGridTextColumn{Header="Ordem",Binding=new Binding(nameof(Lesson.Ordem)),Width=new DataGridLength(65)});
        preview.Columns.Add(new DataGridTextColumn{Header="Vídeo",Binding=new Binding(nameof(Lesson.Titulo)),Width=new DataGridLength(1,DataGridLengthUnitType.Star),MinWidth=160});
        preview.Columns.Add(new DataGridTextColumn{Header="Módulo",Binding=new Binding(nameof(Lesson.Modulo)),Width=new DataGridLength(160)});
        var select=Action("Selecionar todos","blue");var reset=Action("Restaurar original","amber");var cancel=Action("Cancelar","red");cancel.IsCancel=true;
        apply.IsDefault=true;apply.FontWeight=FontWeight.SemiBold;apply.Margin=new Thickness(0,0,0,6);
        var fields=new Grid{ColumnDefinitions=new ColumnDefinitions("2*,*,*"),ColumnSpacing=10};
        var a=Field("Prefixo",prefix);var b=new StackPanel{Spacing=4,Children={numberLabel,number}};perModule=Field("Vídeos por módulo",quantity);moduleTotal=Field("Total de módulos",total);
        Grid.SetColumn(b,1);Grid.SetColumn(perModule,2);Grid.SetColumn(moduleTotal,2);fields.Children.Add(a);fields.Children.Add(b);fields.Children.Add(perModule);fields.Children.Add(moduleTotal);
        manualActions.Children.Add(select);manualActions.Children.Add(assign);manualActions.Children.Add(reset);
        var header=new StackPanel{Spacing=10,Children={new TextBlock{Text=forUnion?VideoCompiler.ModulesPrompt:"Selecione vídeos com Ctrl/Shift e atribua um módulo por vez. Ou deixe o Studio distribuir: por quantidade fixa de vídeos ou dividindo o total entre os módulos.",TextWrapping=TextWrapping.Wrap},new WrapPanel{Children={manual,automatic,divide}},fields,manualActions}};
        var footer=new StackPanel{Spacing=8,Children={message,move,new WrapPanel{HorizontalAlignment=HorizontalAlignment.Right,Children={fetch,cancel,apply}}}};
        var grid=new Grid{Margin=new Thickness(20),RowDefinitions=new RowDefinitions("Auto,*,Auto"),RowSpacing=10};
        Grid.SetRow(preview,1);Grid.SetRow(footer,2);grid.Children.Add(header);grid.Children.Add(preview);grid.Children.Add(footer);Content=grid;WindowResize.Enable(this);
        manual.IsCheckedChanged+=(_,_)=>Refresh();automatic.IsCheckedChanged+=(_,_)=>Refresh();divide.IsCheckedChanged+=(_,_)=>Refresh();
        prefix.TextChanged+=(_,_)=>Refresh();number.ValueChanged+=(_,_)=>Refresh();quantity.ValueChanged+=(_,_)=>Refresh();total.ValueChanged+=(_,_)=>Refresh();
        preview.SelectionChanged+=(_,_)=>assign.IsEnabled=preview.SelectedItems.Count>0;
        select.Click+=(_,_)=>{preview.SelectedItems.Clear();foreach(var lesson in Result??[])preview.SelectedItems.Add(lesson);};
        reset.Click+=(_,_)=>{draft=original.ToList();Refresh();};
        assign.Click+=(_,_)=>{
            try{draft=CourseManifest.AssignModule(draft,preview.SelectedItems.OfType<Lesson>().Select(a=>a.Ordem),prefix.Text??"",decimal.ToInt32(number.Value??0));if(forUnion&&number.Value<number.Maximum)number.Value++;Refresh();}
            catch(FormatException ex){message.Text=ex.Message;}
        };
        fetch.IsVisible=forUnion;ToolTip.SetTip(fetch,VideoCompiler.FetchModulesTip);fetch.Click+=(_,_)=>{FetchModules=true;Close(false);};
        cancel.Click+=(_,_)=>Close(false);apply.Click+=(_,_)=>{if(Result!=null)Close(true);};Refresh();
    }
    private void Refresh()
    {
        var isManual=manual.IsChecked==true;var dividing=divide.IsChecked==true;perModule.IsVisible=!dividing;moduleTotal.IsVisible=dividing;numberLabel.Text=isManual?"Número do módulo":"Primeiro módulo";quantity.IsEnabled=!isManual;manualActions.IsVisible=isManual;
        try
        {
            Result=isManual?draft:dividing?CourseManifest.DivideModules(original,prefix.Text??"",decimal.ToInt32(number.Value??0),decimal.ToInt32(total.Value??0)):CourseManifest.ApplyModules(original,prefix.Text??"",decimal.ToInt32(number.Value??0),decimal.ToInt32(quantity.Value??0));
            if(!ReferenceEquals(preview.ItemsSource,Result))preview.ItemsSource=Result;
            assign.IsEnabled=preview.SelectedItems.Count>0;
            var assigned=Result.Count(a=>!string.IsNullOrWhiteSpace(a.Modulo));
            message.Text=$"{assigned}/{Result.Count} vídeos com módulo; {Result.Where(a=>!string.IsNullOrWhiteSpace(a.Modulo)).Select(a=>a.Modulo).Distinct().Count()} módulos{(dividing?CourseManifest.PerModuleText(Result):"")}."+(forUnion?"":" Arquivos não serão movidos automaticamente.");
            apply.IsEnabled=!forUnion||assigned==Result.Count;
        }
        catch(Exception ex) when(ex is FormatException or OverflowException){Result=null;preview.ItemsSource=null;message.Text=ex.Message;apply.IsEnabled=false;}
    }
}
