using System.Windows;
using Microsoft.Win32;
using System.IO;
using System.Windows.Controls;
using CourseDownloader.Core;

namespace CourseDownloader.Desktop;

public partial class TitlesWindow : Window
{
    private readonly List<Lesson> lessons;
    public List<Lesson>? Result { get; private set; }
    public bool RenameFiles => RenameExisting.IsChecked == true;
    public TitlesWindow(List<Lesson> lessons)
    {
        this.lessons = lessons;
        InitializeComponent();
        WindowResize.Enable(this);
        // Diferente do botão, soltar só preenche o editor: a pessoa confere a prévia e clica em Aplicar.
        FileDrop.Enable(this, paths => DroppedFiles.Read(paths, DropPlace.TextEditor), files => TryImport(files.Paths[0]));
        CountLabel.Text = $"Esperados: {lessons.Count} títulos.";
    }
    private void TitlesChanged(object sender, TextChangedEventArgs e)
    {
        if (Preview == null || ApplyButton == null || CountLabel == null) return;
        try
        {
            Result = CourseManifest.ApplyTitles(lessons, Titles.Text);
            Preview.ItemsSource = Result;
            CountLabel.Text = $"{Result.Count} de {lessons.Count} títulos associados. Confira a ordem.";
            ApplyButton.IsEnabled = true;
        }
        catch (FormatException ex)
        {
            Result = null; Preview.ItemsSource = null; CountLabel.Text = ex.Message; ApplyButton.IsEnabled = false;
        }
    }
    internal void ImportTitlesFile(string path)
    {
        // Validate before touching the editor or returning any result.
        var text=StudioHelp.ReadTextList(path);
        var validated=CourseManifest.ApplyTitles(lessons,text);
        Titles.Text=text;
        Result=validated;
    }
    private void ImportTitlesClick(object sender,RoutedEventArgs e)
    {
        var picker=new OpenFileDialog{Filter="Arquivo de texto (*.txt)|*.txt",Multiselect=false};
        if(picker.ShowDialog(this)!=true)return;
        if(TryImport(picker.FileName))DialogResult=true;
    }
    private bool TryImport(string path)
    {
        try{ImportTitlesFile(path);return true;}
        catch(Exception ex) when(ex is FormatException or IOException or UnauthorizedAccessException)
        {CountLabel.Text=ex.Message;return false;}
    }
    private void ApplyClick(object sender, RoutedEventArgs e)
    {
        if (Result != null) DialogResult = true;
    }
}