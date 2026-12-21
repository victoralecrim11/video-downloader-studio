using System.Text.Json;

namespace CourseDownloader.Core;

/// <param name="RemoveDuplicateUrls">Ao importar listas, descarta links repetidos em vez de recusar o arquivo. Ausente = ligado.</param>
public sealed record LibraryDestination(string Path,bool Direct,string? Course,bool RemoveDuplicateUrls=true);
public static class LibraryPreferences
{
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
