namespace CourseDownloader.Core;

/// <summary>Botão da Biblioteca que só aparece quando a extensão do navegador enviou uma lista ao Studio.</summary>
public static class ReceivedLists
{
    public const string WindowTitle = "Listas recebidas da extensão";
    public const string Help = "A extensão do navegador enviou uma lista de vídeos. Abre a prévia para conferir antes de importar.";

    /// <summary>Texto do botão, ou null quando não há lista esperando.</summary>
    public static string? Label(int count) => count switch
    {
        < 1 => null,
        1 => "Ver lista recebida",
        _ => $"Ver listas recebidas ({count})"
    };
}
