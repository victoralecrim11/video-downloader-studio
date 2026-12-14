using System.Diagnostics;
using System.IO;

namespace CourseDownloader.Desktop;

internal sealed record EnginePaths(string Downloader, string FFmpeg)
{
    public static EnginePaths Resolve()=>new(ResolveDownloader(),ResolveFFmpeg());
    public static string ResolveDownloader()=>ResolveTool("N_m3u8DL-RE.exe","COURSE_STUDIO_DOWNLOADER");
    /// <summary>N_m3u8DL-RE opcional (só a live DASH precisa dele): vazio quando não está instalado.</summary>
    public static string TryResolveDownloader(){try{return ResolveDownloader();}catch(FileNotFoundException){return "";}}
    public static string ResolveFFmpeg()=>ResolveTool("ffmpeg.exe","COURSE_STUDIO_FFMPEG");

    // Explicit local paths take priority; managed tools are installed only with confirmation.
    internal static string ResolveTool(string name,string variable,string? configured=null,string? searchPath=null,string? appDirectory=null,bool useEnvironment=true)
    {
        if(useEnvironment)
        {
            configured=Environment.GetEnvironmentVariable(variable);
            searchPath=Environment.GetEnvironmentVariable("PATH");
            appDirectory=AppContext.BaseDirectory;
        }
        if(!string.IsNullOrWhiteSpace(configured))
        {
            if(Path.IsPathFullyQualified(configured)&&File.Exists(configured)&&
                string.Equals(Path.GetFileName(configured),name,StringComparison.OrdinalIgnoreCase))
                return Path.GetFullPath(configured);
            throw new FileNotFoundException($"Caminho inválido em {variable}. Informe o caminho absoluto para {name}.");
        }
        if(!string.IsNullOrWhiteSpace(appDirectory)&&Path.IsPathFullyQualified(appDirectory))
        {
            var sibling=Path.Combine(appDirectory,name);
            if(File.Exists(sibling))return sibling;
        }
        if(useEnvironment)
        {
            var managed=Path.Combine(CourseDownloader.Core.DependencyInstaller.DirectoryPath,name);
            if(File.Exists(managed))return managed;
        }
        foreach(var directory in (searchPath??"").Split(Path.PathSeparator,StringSplitOptions.RemoveEmptyEntries|StringSplitOptions.TrimEntries))
        {
            var candidateDirectory=directory.Trim('"');
            if(!Path.IsPathFullyQualified(candidateDirectory))continue;
            var candidate=Path.Combine(candidateDirectory,name);
            if(File.Exists(candidate))return candidate;
        }
        throw new FileNotFoundException($"Motor externo não encontrado: {name}. Instale pela fonte oficial, coloque na pasta do Studio ou no PATH, ou configure {variable} com o caminho completo. Consulte Configurações.");
    }

    // Packaging test deliberately does not depend on user-installed executables.
    public static void VerifyExternalPackage()
    {
        if(typeof(EnginePaths).Assembly.GetManifestResourceNames().Any(x=>x.StartsWith("CourseStudio.Tools.",StringComparison.Ordinal)))
            throw new InvalidDataException("O pacote contém motores incorporados.");
        foreach(var name in new[]{"ffmpeg.exe","N_m3u8DL-RE.exe","ffprobe.exe"})
            if(File.Exists(Path.Combine(AppContext.BaseDirectory,name)))throw new InvalidDataException("Motor distribuído junto ao Studio: "+name);
        var dir=Directory.CreateTempSubdirectory("studio-external-tools-").FullName;
        try
        {
            var bin=Directory.CreateDirectory(Path.Combine(dir,"bin")).FullName;
            var file=Path.Combine(bin,"ffmpeg.exe");File.WriteAllText(file,"fixture; never executed");
            var sibling=Path.Combine(dir,"ffmpeg.exe");File.WriteAllText(sibling,"fixture; never executed");
            if(ResolveTool("ffmpeg.exe","FIXTURE",file,dir,dir,false)!=file||
               ResolveTool("ffmpeg.exe","FIXTURE",null,bin,dir,false)!=sibling||
               ResolveTool("ffmpeg.exe","FIXTURE",null,bin,null,false)!=file)
                throw new InvalidOperationException("External engine discovery regression.");
            try{ResolveTool("ffmpeg.exe","FIXTURE","ffmpeg.exe",bin,dir,false);throw new InvalidOperationException("Relative override accepted.");}
            catch(FileNotFoundException){}
            try{ResolveTool("N_m3u8DL-RE.exe","FIXTURE",null,".",null,false);throw new InvalidOperationException("Missing motor accepted.");}
            catch(FileNotFoundException){}
        }
        finally{Directory.Delete(dir,true);}
    }

    public static void VerifyExecutable(string path, string argument)
    {
        var info = new ProcessStartInfo(path) { UseShellExecute = false, CreateNoWindow = true,
            WorkingDirectory = Path.GetDirectoryName(path)! };
        info.ArgumentList.Add(argument);
        using var process = Process.Start(info) ?? throw new IOException("Não foi possível iniciar o motor.");
        if (!process.WaitForExit(30000))
        {
            process.Kill(entireProcessTree: true);
            throw new TimeoutException("Tempo de verificação excedido.");
        }
        if (process.ExitCode != 0) throw new IOException("Motor retornou código " + process.ExitCode);
    }
}