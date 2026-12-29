namespace CourseDownloader.Core;

/// <summary>Título e texto de exemplo do campo de playlist do YouTube Studio, conforme a opção escolhida em "Playlists".</summary>
public static class PlaylistField
{
    public static string Label(int mode) => mode switch
    {
        1 => "Nome da nova playlist (opcional)",
        2 => "Início do nome das novas playlists (opcional)",
        3 => "Playlist do canal: pesquise e escolha",
        _ => ""
    };

    /// <summary>O que acontece com o campo em branco; vazio quando a opção não pede nome.</summary>
    public static string Example(int mode) => mode switch
    {
        1 => "Em branco, usa o nome do curso da biblioteca",
        2 => "Em branco, usa o nome do curso da biblioteca, seguido do módulo",
        _ => ""
    };
}
