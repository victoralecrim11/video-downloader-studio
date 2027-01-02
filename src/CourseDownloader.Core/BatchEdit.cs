namespace CourseDownloader.Core;

/// <summary>Textos da edição em lote, iguais no Windows e no Linux.</summary>
public static class BatchEdit
{
    public const string SectionTitle = "Edição em lote: títulos e módulos";
    public const string TitlesHeading = "Trocar os títulos de vários vídeos";
    public const string TitlesHelp = "Escreva ou cole os novos títulos, um por linha, na mesma ordem da tabela: a primeira linha é o título do primeiro vídeo, a segunda é o do segundo, e assim por diante. Depois clique em Aplicar títulos.";
    public const string ImportHelp = "Já tem os títulos num arquivo .txt? Use Importar TXT: eles são aplicados na hora.";
    public const string TitlesLabel = "Novos títulos (um por linha)";
    public const string TitlesExample = "Exemplo:\nBoas-vindas ao curso\nInstalando os programas\nPrimeiro projeto na prática";
    public const string SelectedOnly = "Trocar só nos vídeos selecionados na tabela";
    public const string SelectedOnlyTip = "Vale para os títulos e para os módulos. Desmarcado, a edição vale para todos os vídeos da tabela. Para selecionar vários, use Ctrl ou Shift ao clicar.";
    public const string RenameFiles = "Renomear também os arquivos MP4 já baixados";
    public const string RenameFilesTip = "Dá aos arquivos da pasta os mesmos títulos novos, sem substituir nenhum arquivo. Desmarcado, só a tabela muda.";
    public const string ImportTip = "Lê um arquivo .txt com um título por linha e aplica na hora. Se a quantidade não bater com a de vídeos, nada é alterado.";
    public const string ModulesHeading = "Organizar os vídeos em módulos";
    public const string ModulesHelp = "Escolha quantos vídeos entram em cada módulo e clique em Distribuir módulos. Você confere o resultado numa prévia antes de aplicar.";

    /// <summary>Um título por linha; linhas em branco não contam.</summary>
    internal static string[] Lines(string text) => text.Split('\n').Select(t => t.Trim().TrimStart('\uFEFF')).Where(t => t.Length > 0).ToArray();

    public static int Titles(string? text) => Lines(text ?? "").Length;

    /// <summary>Compara os títulos digitados com os vídeos que vão recebê-los e diz o que falta.</summary>
    public static string Count(int videos, string? text, bool selectedOnly = false)
    {
        if (videos == 0) return selectedOnly
            ? "Nenhum vídeo selecionado. Selecione os vídeos na tabela ou desmarque a opção de trocar só nos selecionados."
            : "A tabela está vazia. Adicione os vídeos antes de trocar os títulos.";
        var titles = Titles(text);
        var target = Plural(videos, "vídeo", "vídeos") + (selectedOnly ? videos == 1 ? " selecionado" : " selecionados" : " na tabela");
        if (titles == 0) return $"{target}: escreva {Plural(videos, "título", "títulos")}.";
        var start = $"{Plural(titles, "título", "títulos")} para {target}. ";
        return start + (titles < videos ? (videos - titles == 1 ? "Falta 1 título." : $"Faltam {videos - titles} títulos.")
            : titles > videos ? (titles - videos == 1 ? "Sobra 1 título." : $"Sobram {titles - videos} títulos.")
            : "Pronto para aplicar.");
    }
    private static string Plural(int n, string one, string many) => $"{n} {(n == 1 ? one : many)}";
}
