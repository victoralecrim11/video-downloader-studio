using System.Text.Json;

namespace CourseDownloader.Core;

/// <param name="RemoveDuplicateUrls">Ao importar listas, descarta links repetidos em vez de recusar o arquivo. Ausente = ligado.</param>
/// <param name="ModuleFolders">Baixar em subpastas por módulo. Ausente = versão antiga, em que ter módulo já significava ter subpasta.</param>
/// <param name="KeepLessons">Com MP4 único, guardar também as aulas separadas. Ausente = as aulas são temporárias.</param>
public sealed record LibraryDestination(string Path,bool Direct,string? Course,bool RemoveDuplicateUrls=true,bool? ModuleFolders=null,bool KeepLessons=false);
public static class LibraryPreferences
{
    public const string ModuleFoldersLabel="Separar os downloads em subpastas por módulo";
    public const string ModuleFoldersTip="Desmarcado (padrão): os vídeos ficam soltos na pasta do curso. Marcado: uma subpasta por módulo. O módulo de cada vídeo continua na tabela, no JSON e no MP4 único por módulo. Mudar aqui não move nem baixa de novo o que já existe.";
    /// <summary>A escolha guardada; na primeira abertura depois de atualizar, segue o que a tabela antiga fazia (módulo preenchido = subpasta).</summary>
    public static bool UseModuleFolders(LibraryDestination? saved,SavedTable? table)=>saved?.ModuleFolders??
        (table!=null&&(!string.IsNullOrWhiteSpace(table.Modulo)||table.Rows.Any(r=>!string.IsNullOrWhiteSpace(r.Lesson.Modulo))));
    public static string DefaultPath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "CourseDownloaderStudio","library-destination.json");
    public static LibraryDestination? Load(string? file=null)
    {
        try
        {
            file??=DefaultPath;
            if(!File.Exists(file))return null;
            var value=JsonSerializer.Deserialize<LibraryDestination>(File.ReadAllText(file));
            return value==null||string.IsNullOrWhiteSpace(value.Path)?null:value with {Path=ExistingVideos.NormalizeRoot(value.Path)};
        }
        catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or JsonException or ArgumentException or FormatException or NotSupportedException){return null;}
    }
    public static bool Save(LibraryDestination value,string? file=null)
    {
        string? temp=null;
        try
        {
            file??=DefaultPath;
            value=value with {Path=ExistingVideos.NormalizeRoot(value.Path)};
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            temp=file+"."+Guid.NewGuid().ToString("N")+".tmp";
            var options=new FileStreamOptions{Mode=FileMode.CreateNew,Access=FileAccess.Write,Share=FileShare.None};
            if(OperatingSystem.IsLinux())options.UnixCreateMode=UnixFileMode.UserRead|UnixFileMode.UserWrite;
            using(var stream=new FileStream(temp,options)){JsonSerializer.Serialize(stream,value);stream.Flush(true);}
            File.Move(temp,file,true);return true;
        }
        catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or ArgumentException or FormatException or NotSupportedException){return false;}
        finally{if(temp!=null)try{File.Delete(temp);}catch(IOException){}catch(UnauthorizedAccessException){}}
    }
}
