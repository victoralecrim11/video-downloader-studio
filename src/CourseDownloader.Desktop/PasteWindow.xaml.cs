using System.Windows;
using System.Windows.Controls;
using CourseDownloader.Core;

namespace CourseDownloader.Desktop;

public partial class PasteWindow : Window
{
    private readonly string course;
    private readonly bool removeDuplicateUrls;
    public CourseManifest? Result { get; private set; }
    public PasteWindow(string course, string initialText = "", bool removeDuplicateUrls = false)
    {
        this.removeDuplicateUrls = removeDuplicateUrls;
        this.course = string.IsNullOrWhiteSpace(course) ? "Curso" : course;
        InitializeComponent();
        WindowResize.Enable(this);
        FileDrop.Enable(this, paths => DroppedFiles.Read(paths, DropPlace.TextEditor), files => OpenText(files.Paths[0]));
        Input.Text = initialText;
        Refresh();
    }
    private void InputChanged(object sender, TextChangedEventArgs e) => Refresh();
    private void Refresh()
    {
        if (Input == null || Preview == null || ImportButton == null || Message == null) return;
        try
        {
            Result = CourseManifest.FromText(Input.Text, course, removeDuplicateUrls);
            Preview.ItemsSource = Result.Aulas;
            Message.Text = $"{Result.Aulas.Count} vídeos válidos{CourseManifestText.DuplicatesRemoved(Result)}. A sequência das linhas define a ordem.";
            ImportButton.IsEnabled = true;
        }
        catch (FormatException ex)
        {
            Result = null; Preview.ItemsSource = null; ImportButton.IsEnabled = false;
            Message.Text = string.IsNullOrWhiteSpace(Input.Text) ? "Cole ou digite sua lista acima." : ex.Message;
        }
    }
    private void OpenTextClick(object sender, RoutedEventArgs e)
    {
        var dialog=new Microsoft.Win32.OpenFileDialog{Filter="Texto (*.txt)|*.txt",Multiselect=false};
        if(dialog.ShowDialog(this)==true)OpenText(dialog.FileName);
    }
    private void OpenText(string path)
    {
        try{Input.Text=StudioHelp.ReadTextList(path);}
        catch(Exception ex) when(ex is FormatException || ex is System.IO.IOException || ex is UnauthorizedAccessException)
        {Message.Text="Não foi possível abrir o TXT: "+ex.Message;}
    }
    private void ImportClick(object sender, RoutedEventArgs e)
    {
        if (Result != null) DialogResult = true;
    }
}