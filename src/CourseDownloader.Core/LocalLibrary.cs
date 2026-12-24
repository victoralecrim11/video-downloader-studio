using System.Text.RegularExpressions;

namespace CourseDownloader.Core;

public sealed record LocalVideo(Lesson Lesson, string Path);

public static class LocalLibrary
{
    private static readonly Regex Numbered = new(@"^(\d+)\s*[-_.]\s*(.+)$", RegexOptions.Compiled);
    public static List<LocalVideo> Read(string folder, bool includeModules)
    {
        if (!Directory.Exists(folder)) return [];
        var directories = new List<string> { folder };
        if (includeModules)
            directories.AddRange(Directory.EnumerateDirectories(folder).Where(p =>
                !Path.GetFileName(p).StartsWith('.') && (File.GetAttributes(p) & (FileAttributes.ReparsePoint | FileAttributes.Hidden)) == 0));
        var items = directories.SelectMany(dir => Directory.EnumerateFiles(dir, "*", SearchOption.TopDirectoryOnly)
            .Where(p => string.Equals(Path.GetExtension(p),".mp4",StringComparison.OrdinalIgnoreCase) && ExistingVideos.IsUsable(p) && !Path.GetFileName(p).StartsWith('.') && (File.GetAttributes(p) & (FileAttributes.ReparsePoint | FileAttributes.Hidden)) == 0)
            .Select(p =>
            {
                var stem = Path.GetFileNameWithoutExtension(p);
                var m = Numbered.Match(stem);
                int n = m.Success && int.TryParse(m.Groups[1].Value, out var parsed) && parsed > 0 ? parsed : 0;
                return (Path: p, Number: n, Title: n > 0 ? m.Groups[2].Value.Trim() : stem,
                    Module: dir == folder ? null : Path.GetFileName(dir));
            })).OrderBy(x => x.Number == 0 ? int.MaxValue : x.Number)
            .ThenBy(x => x.Path, StringComparer.OrdinalIgnoreCase).ToList();
        bool preserve = items.All(x => x.Number > 0) && items.Select(x => x.Number).Distinct().Count() == items.Count;
        return CourseJson.RestoreModules(folder, items.Select((x, i) => new LocalVideo(new Lesson(preserve ? x.Number : i + 1, x.Title, "", Modulo: x.Module), x.Path)).ToList());
    }

    public static (string Folder,bool Direct,List<LocalVideo> Videos) Discover(string root,string? course,bool direct)
    {
        root=ExistingVideos.NormalizeRoot(root);
        if(direct||string.IsNullOrWhiteSpace(course))
        {
            var found=Read(root,direct);
            return (root,direct||found.Count>0,found);
        }
        var child=new CourseManifest(course,null,[]).CourseDirectory(root);
        var videos=Read(child,true);
        if(videos.Count>0)return (child,false,videos);
        var fallback=Read(root,false);
        return fallback.Count>0?(root,true,fallback):(child,false,videos);
    }

    public static bool IsInside(string root, string path)
    {
        var relative = Path.GetRelativePath(Path.GetFullPath(root), Path.GetFullPath(path));
        return relative != ".." && !relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal)
            && !Path.IsPathRooted(relative);
    }
}
