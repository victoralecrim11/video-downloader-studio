using CourseDownloader.Core;

/// <summary>Baixar só o que falta: o que conta como vídeo já baixado quando o arquivo tem outro número ou nome.</summary>
internal static class ExistingVideosTests
{
    public static void Run(Action<bool, string> check)
    {
        var root = Directory.CreateTempSubdirectory("studio-existentes-").FullName;
        try
        {
            static string Url(char id) => "https://www.youtube.com/watch?v=" + new string(id, 11);
            var links = new Dictionary<string, string>();
            string Video(string name, string? url = null)
            {
                var path = Path.Combine(root, name.Replace('/', Path.DirectorySeparatorChar));
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                File.WriteAllText(path, "vídeo");
                if (url != null) links[path] = url;
                return path;
            }
            string?[] Find(params Lesson[] lessons) => ExistingVideos.FindDownloaded(root, new CourseManifest("Musicas", null, [.. lessons]),
                lessons, p => links.GetValueOrDefault(p), direct: true);

            // Duas playlists na mesma pasta: a segunda também começa no 001.
            var first = Video("001 - Primeira música.mp4", Url('a'));
            Video("002 - Segunda música.mp4");
            check(Find(new(1, "Pilar das Chamas", Url('b')), new Lesson(2, "From Ashes To New", Url('c'))).All(p => p == null), "Mesmo número com outro título é outro vídeo e será baixado");

            var moved = Video("Rock/007 - Título antigo.mp4", "https://youtu.be/" + new string('d', 11));
            check(Find(new(1, "Nome novo", Url('d')), new Lesson(2, "Outra", Url('a') + "&list=PL123")).SequenceEqual([moved, first]), "Link já baixado é reconhecido com outro número, nome, pasta ou formato de link");
            check(Find(new(1, "Nome novo", Url('d')), new Lesson(2, "Nome novo", "https://youtu.be/" + new string('d', 11))).Count(p => p != null) == 1, "Um arquivo serve a uma aula só");

            var other = Video("050 - Right Now (Legendado_Tradução).mp4");
            check(Find(new Lesson(3, "Right Now (Legendado/Tradução)", Url('e')))[0] == other, "Mesmo título com outro número é reconhecido sem link guardado");
            links[other] = Url('f');
            check(Find(new Lesson(3, "Right Now (Legendado/Tradução)", Url('e')))[0] == null, "Mesmo título com outro link do YouTube é outro vídeo");
            links[other] = "https://cdn.example.com/a.m3u8?token=1";
            check(Find(new Lesson(3, "Right Now (Legendado/Tradução)", "https://cdn.example.com/a.m3u8?token=2"))[0] == other, "Link temporário renovado não faz baixar de novo");
            check(Find(new(3, "Right Now (Legendado/Tradução)", "https://x/1.m3u8"), new Lesson(4, "Right Now (Legendado/Tradução)", "https://x/2.m3u8")).All(p => p == null), "Título repetido na lista não prova nada");

            Video("060 - Introdução.mp4"); Video("061 - Aula 003.mp4"); Video(".aulas/070 - Música em andamento.mp4");
            check(Find(new(1, "Introdução", "https://x/1.m3u8"), new(2, "Aula 003", "https://x/2.m3u8"), new Lesson(3, "Música em andamento", "https://x/3.m3u8")).All(p => p == null), "Título genérico e pasta de trabalho não fazem pular vídeo novo");

            // O arquivo com o nome exato de uma aula, ou ligado a outra, não é oferecido a mais ninguém.
            var table = new CourseManifest("Musicas", null, [new(1, "Primeira música", Url('x')), new(9, "Repetição", Url('a'))]);
            check(ExistingVideos.FindDownloaded(root, table, [table.Aulas[1]], p => links.GetValueOrDefault(p), direct: true)[0] == null
                && ExistingVideos.FindDownloaded(root, table with { Aulas = [table.Aulas[1]] }, [table.Aulas[1]], p => links.GetValueOrDefault(p), direct: true, owned: ExistingVideos.Owned([first]))[0] == null, "Arquivo de outra aula não é reaproveitado");
            check(ExistingVideos.SkippedNotice(0) == "" && ExistingVideos.SkippedNotice(1).StartsWith("1 vídeo ") && ExistingVideos.SkippedNotice(85).StartsWith("85 vídeos "), "Aviso de vídeos ignorados");
        }
        finally { Directory.Delete(root, true); }
    }
}
