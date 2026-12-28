namespace CourseDownloader.Core;

/// <summary>Pasta com vídeos e um catálogo de exemplo, para as verificações de interface do Windows e do Linux.</summary>
public static class CourseTracksFixture
{
    public static (List<LocalVideo> Videos, string Catalog) Create(string folder)
    {
        foreach (var name in new[] { "1_Estrutura em HTML", "2_Estilos em CSS", "1_Os pilares do React", "1_Projeto com Spring Boot" })
            File.WriteAllText(Path.Combine(folder, name + ".mp4"), name);
        var cache = Path.Combine(folder, ".catalogo.json");
        new TrackCatalog("https://example.com/catalogo", DateTimeOffset.Now, [
            new("NLW - Java", [new("Projeto com Spring Boot", "01:03:57")]),
            new("NLW - HTML", [new("Estrutura em…", "01:02:13"), new("Estilos em CSS", "01:03:23"), new("Publicando", "00:44:32")]),
            new("NLW - React", [new("Os pilares do React", "01:06:00")]),
            new("NLW antigo", [new("Aula que não foi baixada", "00:10:00")])]).Save(cache);
        return (LocalLibrary.Discover(folder, null, true).Videos, cache);
    }

    /// <summary>Marca Java, HTML e React e põe na sequência HTML, React, Java.</summary>
    public static void Choose(CourseTracks tracks)
    {
        foreach (var track in tracks.Tracks.Take(3)) track.Marcada = true;
        tracks.Move(tracks.Tracks[0], 1); tracks.Move(tracks.Tracks[0], 1);
    }

    public const string Name = "NLW - HTML + React + Java";
    public static readonly string[] Titles = ["Estrutura em HTML", "Estilos em CSS", "Os pilares do React", "Projeto com Spring Boot"];
    public static readonly string[] Modules = ["NLW - HTML", "NLW - HTML", "NLW - React", "NLW - Java"];
}
