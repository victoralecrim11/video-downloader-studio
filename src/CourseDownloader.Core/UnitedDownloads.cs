namespace CourseDownloader.Core;

/// <summary>
/// Download com MP4 único (por módulo ou do curso): as aulas são só matéria-prima da união. Elas ficam em
/// .aulas, dentro da pasta do curso, e saem depois que o MP4 unido foi conferido. A pasta própria é o que separa
/// o que o Studio pode apagar do que já era do usuário: um vídeo fora dela nunca é removido.
/// </summary>
public static class UnitedDownloads
{
    public const string FolderName = ".aulas";
    public const string KeepLessonsLabel = "Manter também os vídeos separados";
    public const string KeepLessonsTip = "Vale para MP4 único por módulo ou do curso. Desmarcado (padrão): os vídeos baixados são temporários e saem depois que o MP4 unido fica pronto e conferido. Marcado: cada vídeo também fica na pasta do curso. Arquivos que já estavam na pasta nunca são apagados.";
    /// <summary>Situação da aula sem arquivo próprio que já está dentro de um MP4 unido.</summary>
    public const string UnitedStatus = "Já existe (no MP4 unido)";
    public const string AlreadyUnited = "Os MP4 unidos já existem em .compilados e não foram refeitos. Para gerar de novo, mova ou renomeie os arquivos de lá.";
    public const string PendingNotice = "MP4 unido não gerado: há vídeos pendentes. Os vídeos já baixados foram guardados; clique em Baixar para continuar.";

    private static readonly StringComparison PathComparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

    public static string Folder(CourseManifest manifest, string root, bool direct) => Path.Combine(manifest.CourseDirectory(root, direct), FolderName);

    /// <summary>Pasta em que a aula deve ser baixada.</summary>
    public static string Destination(CourseManifest manifest, string root, Lesson lesson, bool direct, bool temporary)
    {
        if (!temporary) return manifest.Destination(root, lesson, direct);
        var folder = Folder(manifest, root, direct);
        if (IsLink(folder)) throw new IOException($"A pasta {FolderName} é um atalho para outro lugar. Remova-o para baixar com MP4 único.");
        return folder;
    }

    public static bool IsTemporary(string? path) =>
        path != null && string.Equals(Path.GetFileName(Path.GetDirectoryName(path)), FolderName, PathComparison);

    /// <summary>MP4 unidos previstos para a lista inteira; as entradas ainda não têm caminho.</summary>
    private static List<CompilationJob> Jobs(CourseManifest manifest, string root, bool direct, CompilationMode mode) =>
        VideoCompiler.Plan(manifest, root, direct, mode, manifest.Aulas.Select(a => new CompilationInput(a, "")).ToList());

    /// <summary>
    /// Mudar a ordem das aulas pode mudar o número de um módulo já unido ("002 - B.mp4" passa a ser o primeiro). O arquivo
    /// continua valendo: sem isto, as aulas dele, que já saíram da pasta, seriam baixadas de novo.
    /// </summary>
    private static List<CompilationJob> Renumbered(List<CompilationJob> jobs)
    {
        static string Name(string path) => System.Text.RegularExpressions.Regex.Replace(Path.GetFileName(path), @"^\d{3,} - ", "");
        if (jobs.Count == 0 || Path.GetDirectoryName(jobs[0].Output) is not { } folder || !Directory.Exists(folder)) return jobs;
        var files = Directory.EnumerateFiles(folder, "*.mp4").Where(ExistingVideos.IsUsable).ToLookup(Name, StringComparer.OrdinalIgnoreCase);
        var names = jobs.ToLookup(j => Name(j.Output), StringComparer.OrdinalIgnoreCase);
        return jobs.Select(j => !Exists(j.Output) && names[Name(j.Output)].Count() == 1 && files[Name(j.Output)].ToList() is [var file] ? j with { Output = file } : j).ToList();
    }

    /// <summary>Uniões que ainda faltam: as que já têm arquivo em .compilados ficam como estão.</summary>
    /// <param name="wholeList">Falso para uma seleção: só conta o arquivo com o nome exato.</param>
    public static List<CompilationJob> Pending(CourseManifest manifest, string root, bool direct, CompilationMode mode, Func<Lesson, string> locate, bool wholeList = true) =>
        Plan(manifest, root, direct, mode, wholeList).Where(j => !Exists(j.Output))
            .Select(j => j with { Inputs = j.Inputs.Select(i => i with { Path = locate(i.Lesson) }).ToList() }).ToList();

    private static List<CompilationJob> Plan(CourseManifest manifest, string root, bool direct, CompilationMode mode, bool wholeList)
    {
        var jobs = Jobs(manifest, root, direct, mode);
        return wholeList && mode == CompilationMode.PerModule ? Renumbered(jobs) : jobs;
    }

    /// <summary>MP4 unido de cada aula (pela ordem) no modo escolhido, quando ele já existe.</summary>
    public static Dictionary<int, string> Find(CourseManifest manifest, string root, bool direct, CompilationMode mode, bool wholeList = true)
    {
        if (mode == CompilationMode.Separate || manifest.Aulas.Count == 0 || VideoCompiler.NeedsModules(manifest, mode)
            || manifest.Aulas.Select(a => a.Ordem).Distinct().Count() != manifest.Aulas.Count) return [];
        return Plan(manifest, root, direct, mode, wholeList).Where(j => ExistingVideos.IsUsable(j.Output))
            .SelectMany(j => j.Inputs.Select(i => (i.Lesson.Ordem, j.Output))).ToDictionary(p => p.Ordem, p => p.Output);
    }

    /// <summary>O mesmo em qualquer modo, para mostrar a situação da aula na tabela e oferecer os MP4 ao YouTube.</summary>
    public static Dictionary<int, string> FindAny(CourseManifest manifest, string root, bool direct)
    {
        var found = Find(manifest, root, direct, CompilationMode.PerModule);
        foreach (var (order, path) in Find(manifest, root, direct, CompilationMode.WholeCourse)) found.TryAdd(order, path);
        return found;
    }

    /// <summary>
    /// Leva para a pasta normal as aulas temporárias da lista, quando o usuário passa a querer as aulas separadas.
    /// Não sobrescreve. Devolve os arquivos movidos.
    /// </summary>
    /// <param name="linked">Arquivo já ligado a cada aula (pela ordem): depois de mudar a ordem, o nome dele tem o número antigo.</param>
    public static List<(string From, string To)> Release(CourseManifest manifest, string root, bool direct, IReadOnlyDictionary<int, string>? linked = null)
    {
        var owned = ExistingVideos.Owned(linked?.Values ?? []);
        var folder = Folder(manifest, root, direct);
        var moved = new List<(string, string)>();
        if (!Directory.Exists(folder) || IsLink(folder)) return moved;
        foreach (var lesson in manifest.Aulas)
            foreach (var extension in OutputFormats.All.Select(OutputFormats.Extension))
            {
                var name = CourseManifest.FileStem(lesson) + extension;
                var from = Path.Combine(folder, name);
                if (linked?.GetValueOrDefault(lesson.Ordem) is { } path && IsTemporary(path) && string.Equals(Path.GetExtension(path), extension, StringComparison.OrdinalIgnoreCase)) from = path;
                else if (owned.Contains(from)) continue;
                var target = manifest.Destination(root, lesson, direct);
                var to = Path.Combine(target, name);
                if (!ExistingVideos.IsUsable(from) || Exists(to)) continue;
                Directory.CreateDirectory(target);
                File.Move(from, to, overwrite: false);
                moved.Add((from, to));
            }
        RemoveIfEmpty(folder);
        return moved;
    }

    /// <summary>
    /// Apaga as aulas temporárias de uma união pronta, só depois de conferir o MP4 unido. Os vídeos que estão fora de
    /// .aulas são preservados. Devolve os arquivos apagados; null se a conferência falhou e nada foi apagado.
    /// Não é cancelável: leva poucos segundos e, pela metade, deixaria para trás aulas de um módulo já unido.
    /// </summary>
    public static async Task<List<string>?> RemoveLessonsAsync(string ffmpeg, CompilationJob job, CourseManifest manifest, string root, bool direct)
    {
        var folder = Path.GetFullPath(Folder(manifest, root, direct));
        var temporary = job.Inputs.Select(i => Path.GetFullPath(i.Path))
            .Where(p => string.Equals(Path.GetDirectoryName(p), folder, PathComparison)).ToList();
        if (temporary.Count == 0 || IsLink(folder)) return [];
        if (!await VideoCompiler.VerifyAsync(ffmpeg, job, CancellationToken.None)) return null;
        var removed = new List<string>();
        foreach (var path in temporary)
            try { File.Delete(path); removed.Add(path); }
            // Arquivo aberto em outro programa: fica para o usuário apagar.
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        RemoveIfEmpty(folder);
        return removed;
    }

    /// <summary>Resumo do fim da união.</summary>
    /// <param name="left">Aulas temporárias que não puderam ser apagadas.</param>
    /// <param name="unverified">MP4 unidos que não passaram na conferência.</param>
    public static string Summary(int generated, int removed, int left, int unverified)
    {
        var text = (generated == 1 ? "1 MP4 unido gerado" : $"{generated} MP4 unidos gerados") + " em .compilados.";
        text += removed switch
        {
            0 when left == 0 => " Vídeos individuais preservados.",
            0 => "",
            1 => " O vídeo temporário foi removido.",
            _ => $" Os {removed} vídeos temporários foram removidos."
        };
        if (unverified > 0) text += $" {unverified} MP4 com duração diferente da soma dos vídeos ou com erro de leitura: confira antes de usar.";
        if (left > 0) text += $" {left} vídeo(s) continuam na pasta {FolderName}.";
        return text;
    }

    private static bool Exists(string path) => File.Exists(path) || Directory.Exists(path);
    private static bool IsLink(string folder) => Directory.Exists(folder) && (File.GetAttributes(folder) & FileAttributes.ReparsePoint) != 0;
    private static void RemoveIfEmpty(string folder)
    {
        try { if (Directory.Exists(folder) && !Directory.EnumerateFileSystemEntries(folder).Any()) Directory.Delete(folder); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }
}
