using System.Windows;
using System.Windows.Controls;
using CourseDownloader.Core;

namespace CourseDownloader.Desktop;

public partial class ModulesWindow : Window
{
    private readonly List<Lesson> lessons;
    private List<Lesson> draft;
    public List<Lesson>? Result { get; private set; }
    /// <summary>O usuário preferiu ler os módulos do site do curso em vez de atribuir à mão.</summary>
    public bool FetchModules { get; private set; }
    private void FetchClick(object sender,RoutedEventArgs e){FetchModules=true;DialogResult=false;}
    public bool MoveFiles => MoveExisting.IsChecked == true;
    // Módulos só para a união: todas as aulas precisam de um, e nenhum arquivo é movido.
    private readonly bool forUnion;
    public ModulesWindow(List<Lesson> lessons,bool forUnion=false)
    {
        this.forUnion=forUnion;
        this.lessons=lessons.OrderBy(a=>a.Ordem).ToList();
        draft=this.lessons.ToList();
        InitializeComponent();
        WindowResize.Enable(this);
        Total.Text=CourseManifest.ModuleCount(this.lessons).ToString();
        if(forUnion)
        {
            Title="Módulos para o MP4 único";Intro.Text=VideoCompiler.ModulesPrompt;ApplyButton.Content="Continuar";
            MoveExisting.Visibility=Visibility.Collapsed;FetchButton.Visibility=Visibility.Visible;
        }
        Refresh();
    }
    private void InputsChanged(object sender,TextChangedEventArgs e)=>Refresh();
    private void ModeChanged(object sender,RoutedEventArgs e)=>Refresh();
    private void SelectionChanged(object sender,SelectionChangedEventArgs e)
    {
        if(Assign!=null&&Preview!=null)Assign.IsEnabled=Preview.SelectedItems.Count>0;
    }
    private void SelectAllClick(object sender,RoutedEventArgs e)=>Preview.SelectAll();
    private void ResetClick(object sender,RoutedEventArgs e){draft=lessons.ToList();Preview.ItemsSource=null;Refresh();}
    private void AssignClick(object sender,RoutedEventArgs e)
    {
        try
        {
            if(!int.TryParse(Start.Text,out var number))throw new FormatException("Informe um número inteiro positivo.");
            draft=CourseManifest.AssignModule(draft,Preview.SelectedItems.OfType<Lesson>().Select(a=>a.Ordem),Prefix.Text,number);
            Preview.ItemsSource=null;if(forUnion&&number<int.MaxValue)Start.Text=(number+1).ToString();Refresh();
        }
        catch(FormatException ex){Message.Text=ex.Message;}
    }
    private void Refresh()
    {
        if(Prefix==null||Start==null||PerModule==null||Preview==null||Message==null||ApplyButton==null||ManualActions==null||Manual==null||Divide==null||Total==null||TotalField==null||PerModuleField==null||StartLabel==null)return;
        bool manual=Manual.IsChecked==true,dividing=Divide.IsChecked==true;
        PerModuleField.Visibility=dividing?Visibility.Collapsed:Visibility.Visible;
        TotalField.Visibility=dividing?Visibility.Visible:Visibility.Collapsed;
        StartLabel.Text=manual?"Número do módulo":"Primeiro módulo";
        PerModule.IsEnabled=!manual;
        ManualActions.Visibility=manual?Visibility.Visible:Visibility.Collapsed;
        try
        {
            if(manual)Result=draft;
            else
            {
                if(!int.TryParse(Start.Text,out var start)||!int.TryParse(dividing?Total.Text:PerModule.Text,out var amount))
                    throw new FormatException("Informe números inteiros positivos.");
                Result=dividing?CourseManifest.DivideModules(lessons,Prefix.Text,start,amount):CourseManifest.ApplyModules(lessons,Prefix.Text,start,amount);
            }
            if(!ReferenceEquals(Preview.ItemsSource,Result))Preview.ItemsSource=Result;
            var assigned=Result.Count(a=>!string.IsNullOrWhiteSpace(a.Modulo));
            Message.Text=$"{assigned}/{Result.Count} vídeos com módulo; {Result.Where(a=>!string.IsNullOrWhiteSpace(a.Modulo)).Select(a=>a.Modulo).Distinct().Count()} módulos{(dividing?CourseManifest.PerModuleText(Result):"")}."+(forUnion?"":" Arquivos não serão movidos automaticamente.");
            ApplyButton.IsEnabled=!forUnion||assigned==Result.Count;
        }
        catch(Exception ex) when(ex is FormatException or OverflowException)
        {Result=null;Preview.ItemsSource=null;Message.Text=ex.Message;ApplyButton.IsEnabled=false;}
    }
    private void ApplyClick(object sender,RoutedEventArgs e){if(Result!=null)DialogResult=true;}
}
