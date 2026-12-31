namespace CourseDownloader.Core;

/// <summary>Pasta de destino renomeada ou movida fora do Studio: o aviso, e como a tabela acompanha os vídeos.</summary>
public static class MovedFolder
{
    public const string Title = "Pasta de destino não encontrada";
    public const string PickTitle = "Escolha a pasta com o nome novo";
    public const string PickLabel = "Escolher pasta";
    public const string Canceled = "A pasta de destino não existe mais. Escolha na Biblioteca a pasta com o nome novo.";
    public static string Prompt(string root) =>
        $"A pasta de destino não existe mais:\n{root}\n\nEla pode ter sido renomeada ou movida. Quer escolher a pasta nova agora? Nenhum arquivo será alterado.";

    /// <summary>Pasta existente mais próxima, para a escolha já abrir perto da antiga.</summary>
    public static string? NearestParent(string root)
    {
        for (var path = Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(root)); !string.IsNullOrEmpty(path); path = Path.GetDirectoryName(path))
            if (Directory.Exists(path)) return path;
        return null;
    }

    /// <summary>O arquivo no mesmo lugar dentro da pasta nova; sem ele lá, o caminho fica como está.</summary>
    public static string? Relocate(string previous, string current, string? path)
    {
        if (path == null || !LocalLibrary.IsInside(previous, path)) return path;
        var moved = Path.Combine(current, Path.GetRelativePath(previous, path));
        return ExistingVideos.IsUsable(moved) ? moved : path;
    }

    /// <summary>A pasta escolhida é a mesma de antes, com outro nome: pelo menos metade das aulas da tabela tem o vídeo nela.</summary>
    /// <param name="paths">Arquivo ligado a cada aula de <paramref name="manifest"/>, na mesma sequência; nulo quando não há.</param>
    public static bool KeepsTable(string previous, string current, CourseManifest manifest, IReadOnlyList<string?> paths, bool direct, string extension = ".mp4")
    {
        var named = !string.IsNullOrWhiteSpace(manifest.Curso);
        var found = manifest.Aulas.Where((lesson, i) => paths[i] is { } path
            ? Relocate(previous, current, path) is { } moved && LocalLibrary.IsInside(current, moved) && ExistingVideos.IsUsable(moved)
            : named && ExistingVideos.Find(current, manifest, lesson, direct, extension)?.Exact == true).Count();
        return found > 0 && found * 2 >= manifest.Aulas.Count;
    }
}
