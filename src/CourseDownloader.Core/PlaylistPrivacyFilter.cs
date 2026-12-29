namespace CourseDownloader.Core;

/// <summary>Filtro de visibilidade dos seletores de playlist. O índice 0 mostra todas.</summary>
public static class PlaylistPrivacyFilter
{
    // Depois de "Todas", a ordem é a mesma do campo Visibilidade: privado, não listado, público.
    public static readonly string[] Options=["Todas","Particulares","Não listadas","Públicas"];
    private static readonly string?[] values=[null,"private","unlisted","public"];

    public static bool Matches(int option,string privacy)=>option<=0||option>=values.Length||values[option]==privacy;

    /// <summary>Palavras que encontram a playlist pela visibilidade na busca digitada.</summary>
    public static string SearchWords(string privacy)=>privacy switch{"private"=>"private privada particular","unlisted"=>"unlisted não listada","public"=>"public pública",_=>privacy};

    /// <summary>Aviso para lista vazia quando o filtro, e não a busca, escondeu as playlists.</summary>
    public static string Empty(int option)=>$"Nenhuma playlist em \"{Options[option]}\" neste canal. Escolha \"Todas\" para ver as demais.";
}
