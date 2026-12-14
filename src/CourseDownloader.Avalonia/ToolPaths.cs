namespace CourseDownloader.AvaloniaDesktop;

internal static class ToolPaths
{
    internal static string Resolve(string? configured,string name,string? searchPath=null)
    {
        if(!string.IsNullOrWhiteSpace(configured))
        {
            var path=configured.Trim();
            if(!Path.IsPathFullyQualified(path)||!IsExecutable(path))
                throw new IOException("Motor não encontrado ou sem permissão de execução: "+name+". Confira o caminho absoluto informado.");
            return Path.GetFullPath(path);
        }
        var names=OperatingSystem.IsWindows()?new[]{name+".exe"}:
            name=="N_m3u8DL-RE"?new[]{name,"n-m3u8dl-re","n_m3u8dl-re","N-m3u8DL-RE"}:new[]{name};
        if(searchPath==null)
            foreach(var executable in names)
            {
                var managed=Path.Combine(CourseDownloader.Core.DependencyInstaller.DirectoryPath,executable);
                if(IsExecutable(managed))return managed;
            }
        foreach(var folder in (searchPath??Environment.GetEnvironmentVariable("PATH")??"").Split(Path.PathSeparator))
        {
            if(!Path.IsPathFullyQualified(folder))continue;
            foreach(var executable in names)
            {
                var candidate=Path.Combine(folder,executable);
                if(IsExecutable(candidate))return Path.GetFullPath(candidate);
            }
        }
        throw new IOException("Motor não encontrado: "+name+". Instale o motor ou informe seu caminho absoluto.");
    }

    /// <summary>Motor opcional: vazio quando não está instalado (ex.: N_m3u8DL-RE só para live DASH).</summary>
    internal static string TryResolve(string? configured,string name)
    {
        try{return Resolve(configured,name);}catch(IOException){return "";}
    }

    private static bool IsExecutable(string path)
    {
        if(!File.Exists(path))return false;
        if(OperatingSystem.IsWindows())return true;
        try
        {
            const UnixFileMode execute=UnixFileMode.UserExecute|UnixFileMode.GroupExecute|UnixFileMode.OtherExecute;
            return (File.GetUnixFileMode(path)&execute)!=0;
        }
        catch(IOException){return false;}
        catch(UnauthorizedAccessException){return false;}
    }

    internal static void Verify()
    {
        if(!OperatingSystem.IsLinux())return;
        var root=Path.Combine(Path.GetTempPath(),"studio-tools-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var first=Directory.CreateDirectory(Path.Combine(root,"first")).FullName;
            var second=Directory.CreateDirectory(Path.Combine(root,"second")).FullName;
            var search=first+Path.PathSeparator+second;
            foreach(var name in new[]{"N_m3u8DL-RE","n-m3u8dl-re","n_m3u8dl-re","N-m3u8DL-RE"})
            {
                var file=Path.Combine(first,name);
                File.WriteAllText(file,"synthetic");
                File.SetUnixFileMode(file,UnixFileMode.UserRead|UnixFileMode.UserExecute);
                if(Resolve(null,"N_m3u8DL-RE",search)!=file||Resolve(file,"N_m3u8DL-RE",search)!=file)
                    throw new InvalidOperationException("Motor alias detection failed: "+name);
                File.Delete(file);
            }
            var invalid=Path.Combine(first,"N_m3u8DL-RE");
            File.WriteAllText(invalid,"synthetic");
            File.SetUnixFileMode(invalid,UnixFileMode.UserRead);
            var valid=Path.Combine(second,"n-m3u8dl-re");
            File.WriteAllText(valid,"synthetic");
            File.SetUnixFileMode(valid,UnixFileMode.UserRead|UnixFileMode.UserExecute);
            if(Resolve(null,"N_m3u8DL-RE",search)!=valid)
                throw new InvalidOperationException("Non-executable candidate was not skipped.");
            try{Resolve(invalid,"N_m3u8DL-RE",search);throw new InvalidOperationException("Invalid explicit path accepted.");}catch(IOException){}
            var ff=Path.Combine(first,"ffmpeg");
            File.WriteAllText(ff,"synthetic");File.SetUnixFileMode(ff,UnixFileMode.UserRead|UnixFileMode.UserExecute);
            if(Resolve(null,"ffmpeg",search)!=ff)throw new InvalidOperationException("FFmpeg detection failed.");
            try{Resolve(null,"missing-engine",search);throw new InvalidOperationException("Missing engine accepted.");}catch(IOException){}
            Console.WriteLine("PASS: Linux tool aliases, explicit path, permissions and FFmpeg detection");
        }
        finally{Directory.Delete(root,true);}
    }
}
