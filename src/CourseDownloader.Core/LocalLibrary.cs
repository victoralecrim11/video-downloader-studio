using System.Globalization;
using System.Text.RegularExpressions;

namespace CourseDownloader.Core;

public sealed record LocalVideo(Lesson Lesson, string Path);

public static class LocalLibrary
{
    private static readonly Regex Numbered = new(@"^(\d+)\s*[-_.]\s*(.+)$", RegexOptions.Compiled);
    /// <summary>Compara "Aula 2" antes de "Aula 10" e "Modulo 9" antes de "Modulo 10".</summary>
    private static readonly StringComparer Natural = StringComparer.Create(CultureInfo.InvariantCulture, CompareOptions.IgnoreCase | CompareOptions.NumericOrdering);
    private const int MaxDepth = 8;

    /// <param name="includeModules">Lê também as subpastas, em qualquer nível. A primeira pasta abaixo de <paramref name="folder"/> é o módulo da aula.</param>
    public static List<LocalVideo> Read(string folder, bool includeModules)
    {
        if (!Directory.Exists(folder)) return [];
        // Pela ordem das pastas e, em cada uma, pelo número e pelo nome do arquivo.
        var items = Folders(folder, null, includeModules ? MaxDepth : 0).SelectMany(dir => Entries(dir.Path, dir.Path == folder, Directory.EnumerateFiles)
            .Where(p => string.Equals(Path.GetExtension(p), ".mp4", StringComparison.OrdinalIgnoreCase) && ExistingVideos.IsUsable(p))
            .Select(p =>
            {
                var stem = Path.GetFileNameWithoutExtension(p);
                var m = Numbered.Match(stem);
                int n = m.Success && int.TryParse(m.Groups[1].Value, out var parsed) && parsed > 0 ? parsed : 0;
                return (Path: p, Number: n, Title: n > 0 ? m.Groups[2].Value.Trim() : stem, dir.Module);
            }).OrderBy(x => x.Number == 0 ? int.MaxValue : x.Number).ThenBy(x => x.Path, Natural)).ToList();
        // Numeração única no curso inteiro (como o Studio grava) vale como ordem, desde que não misture as aulas dos módulos.
        var numbered = items.OrderBy(x => x.Number).ToList();
        bool preserve = items.All(x => x.Number > 0) && items.Select(x => x.Number).Distinct().Count() == items.Count
            && numbered.Where((x, i) => i == 0 || x.Module != numbered[i - 1].Module).Count() == items.Select(x => x.Module).Distinct().Count();
        return CourseJson.RestoreModules(folder, (preserve ? numbered : items)
            .Select((x, i) => new LocalVideo(new Lesson(preserve ? x.Number : i + 1, x.Title, "", Modulo: x.Module), x.Path)).ToList());
    }

    private static IEnumerable<(string Path, string? Module)> Folders(string folder, string? module, int depth)
    {
        yield return (folder, module);
        if (depth == 0) yield break;
        foreach (var child in Entries(folder, module == null, Directory.EnumerateDirectories).OrderBy(p => p, Natural))
            foreach (var found in Folders(child, module ?? Path.GetFileName(child), depth - 1)) yield return found;
    }

    /// <summary>Arquivos prontos da pasta do curso e das subpastas, sem as pastas de trabalho.</summary>
    internal static List<string> Files(string folder, string extension) => !Directory.Exists(folder) ? [] : Folders(folder, null, MaxDepth)
        .SelectMany(dir => Entries(dir.Path, dir.Path == folder, Directory.EnumerateFiles))
        .Where(p => string.Equals(Path.GetExtension(p), extension, StringComparison.OrdinalIgnoreCase) && ExistingVideos.IsUsable(p)).ToList();

    /// <summary>Sem ocultos, pastas de trabalho (".aulas", ".compilados") nem links. Só a pasta escolhida acusa falta de permissão; uma subpasta bloqueada é pulada.</summary>
    private static IEnumerable<string> Entries(string folder, bool root, Func<string, string, EnumerationOptions, IEnumerable<string>> list) =>
        list(folder, "*", new EnumerationOptions { IgnoreInaccessible = !root, AttributesToSkip = FileAttributes.ReparsePoint | FileAttributes.Hidden })
            .Where(p => !Path.GetFileName(p).StartsWith('.'));

    /// <param name="subfolders">Pedido explícito do usuário: sem vídeos soltos, procura nas subpastas e trata a pasta escolhida como a do curso.</param>
    public static (string Folder,bool Direct,List<LocalVideo> Videos) Discover(string root,string? course,bool direct,bool subfolders=false)
    {
        root=ExistingVideos.NormalizeRoot(root);
        if(direct||string.IsNullOrWhiteSpace(course))
        {
            var found=Read(root,direct||subfolders);
            return (root,direct||found.Count>0,found);
        }
        var child=new CourseManifest(course,null,[]).CourseDirectory(root);
        var videos=Read(child,true);
        if(videos.Count>0)return (child,false,videos);
        var fallback=Read(root,subfolders);
        return fallback.Count>0?(root,true,fallback):(child,false,videos);
    }

    /// <summary>Pergunta para uma pasta escolhida que só tem vídeos nas subpastas; null quando não é o caso.
    /// Não carrega sozinho: a pasta pode ser só o lugar onde um curso novo vai ser baixado.</summary>
    public static string? SubfolderPrompt(string root,string? course,bool direct)
    {
        if(direct||Discover(root,course,false).Videos.Count>0)return null;
        var videos=Discover(root,course,false,subfolders:true).Videos;
        if(videos.Count==0)return null;
        var modules=videos.GroupBy(v=>v.Lesson.Modulo).ToList();
        var lines=modules.Take(10).Select(g=>$"• {g.Key}: {Count(g.Count())}").ToList();
        if(modules.Count>10)lines.Add($"• e mais {modules.Count-10}");
        return $"Esta pasta tem {Count(videos.Count)} em {modules.Count} {(modules.Count==1?"subpasta":"subpastas")}:\n\n{string.Join("\n",lines)}\n\n"+
            "Carregar tudo como um curso só, com cada subpasta como um módulo? Nenhum arquivo será movido ou renomeado.\n\nSe a pasta é só o destino de um curso novo, escolha não carregar.";
    }
    public const string SubfolderTitle="Vídeos em subpastas";
    public const string NoVideos="Nenhum MP4 encontrado nesta pasta nem nas subpastas.";
    public const string NoLooseVideos="Nenhum MP4 solto na pasta. Se o curso está dividido em subpastas, use Carregar MP4 da pasta.";
    /// <summary>"45 vídeos em 4 módulos".</summary>
    public static string Summary(IEnumerable<Lesson> lessons)
    {
        var list=lessons.ToList();var modules=list.Select(a=>a.Modulo).Where(m=>!string.IsNullOrWhiteSpace(m)).Distinct().Count();
        return Count(list.Count)+(modules==0?"":$" em {modules} {(modules==1?"módulo":"módulos")}");
    }
    private static string Count(int videos)=>$"{videos} {(videos==1?"vídeo":"vídeos")}";

    /// <summary>Compara duas pastas digitadas ou escolhidas; um caminho inválido nunca é igual.</summary>
    public static bool SameFolder(string? a,string? b)
    {
        try
        {
            return a!=null&&b!=null&&string.Equals(Path.TrimEndingDirectorySeparator(ExistingVideos.NormalizeRoot(a)),Path.TrimEndingDirectorySeparator(ExistingVideos.NormalizeRoot(b)),
                OperatingSystem.IsWindows()?StringComparison.OrdinalIgnoreCase:StringComparison.Ordinal);
        }
        catch(Exception ex) when(ex is FormatException or ArgumentException or IOException or NotSupportedException){return false;}
    }
    /// <summary>A tabela mostra vídeos que já estão na pasta anterior: ao trocar de pasta, eles saem. Uma lista com aula por baixar acompanha a nova pasta.</summary>
    /// <param name="previous">Pasta da última verificação destas aulas; nulo quando a lista acabou de chegar.</param>
    public static bool LeavesTable(string? previous,string current,bool loadedFromFolder,IEnumerable<bool> finished)
    {
        if(previous==null||SameFolder(previous,current))return false;
        var rows=finished.ToList();
        return rows.Count>0&&(loadedFromFolder||rows.All(done=>done));
    }
    /// <summary>O nome do curso continua valendo na outra pasta: ela tem uma subpasta dele com vídeos.</summary>
    public static bool HasCourse(string root,string? course)=>!string.IsNullOrWhiteSpace(course)&&Discover(root,course,false) is {Direct:false,Videos.Count:>0};
    /// <summary>Nome do curso pela pasta. As pastas de trabalho do Studio (".compilados", ".aulas") usam o nome da pasta de cima.</summary>
    public static string CourseName(string folder)
    {
        for(var path=Path.TrimEndingDirectorySeparator(folder);!string.IsNullOrEmpty(path);path=Path.GetDirectoryName(path)??"")
            if(Path.GetFileName(path) is {Length:>0} name&&!name.StartsWith('.'))return name;
        return "Curso";
    }

    public static bool IsInside(string root, string path)
    {
        var relative = Path.GetRelativePath(Path.GetFullPath(root), Path.GetFullPath(path));
        return relative != ".." && !relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal)
            && !Path.IsPathRooted(relative);
    }
}
