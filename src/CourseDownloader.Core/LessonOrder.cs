namespace CourseDownloader.Core;

/// <summary>
/// Mudar a ordem das aulas na tabela, igual no Windows e no Linux. A ordem define a sequência dos downloads, o número
/// no nome dos próximos arquivos e a posição na união. Nenhum arquivo existente é renomeado: a aula guarda o caminho dele.
/// </summary>
public static class LessonOrder
{
    public const string UpLabel = "Subir";
    public const string DownLabel = "Descer";
    public const string MoveToLabel = "Mover para o nº";
    public const string UpTip = "Sobe os vídeos selecionados uma posição (Alt+Seta para cima). A ordem da tabela é a ordem dos downloads e da união.";
    public const string DownTip = "Desce os vídeos selecionados uma posição (Alt+Seta para baixo). A ordem da tabela é a ordem dos downloads e da união.";
    public const string MoveToTip = "Leva os vídeos selecionados, juntos, para o número informado. Os outros são renumerados.";
    public const string HandleTip = "Arraste para mudar a ordem. Com vários vídeos selecionados, todos vão juntos.";
    public const string HandleText = "≡";
    public const string Busy = "Aguarde o término da operação atual para mudar a ordem dos vídeos.";
    public const string NothingSelected = "Selecione um ou mais vídeos na tabela para mover.";
    public const string InvalidNumber = "Informe o número da posição para onde os vídeos vão.";
    public const string ViewRestored = "A tabela voltou para a ordem dos vídeos. Agora arraste o vídeo para a nova posição.";

    public static string Done(int count) =>
        (count == 1 ? "1 vídeo movido." : $"{count} vídeos movidos.") + " Os downloads e a união seguem a nova ordem; arquivos já baixados não foram renomeados.";

    public static List<T> Sorted<T>(IEnumerable<T> items, Func<T, int> order) => items.OrderBy(order).ToList();

    /// <summary>Uma posição para cima ou para baixo. As que já estão no limite ficam, e a seleção não troca de ordem entre si.</summary>
    public static List<T> Shift<T>(IReadOnlyList<T> items, IReadOnlySet<T> selected, bool up)
    {
        var result = items.ToList();
        for (var n = 1; n < result.Count; n++)
        {
            var from = up ? n : result.Count - 1 - n;
            var to = up ? from - 1 : from + 1;
            if (selected.Contains(result[from]) && !selected.Contains(result[to]))
                (result[from], result[to]) = (result[to], result[from]);
        }
        return result;
    }

    /// <summary>Junta as selecionadas, na ordem em que estão, no espaço antes do item <paramref name="gap"/> (o total de itens = no fim).</summary>
    public static List<T> Drop<T>(IReadOnlyList<T> items, IReadOnlySet<T> selected, int gap)
    {
        gap = Math.Clamp(gap, 0, items.Count);
        return [.. items.Take(gap).Where(i => !selected.Contains(i)), .. items.Where(selected.Contains), .. items.Skip(gap).Where(i => !selected.Contains(i))];
    }

    /// <summary>A primeira selecionada fica com o número pedido, ou com o mais próximo que existir, e as outras logo depois.</summary>
    public static List<T> MoveTo<T>(IReadOnlyList<T> items, IReadOnlySet<T> selected, Func<T, int> order, int number)
    {
        var others = items.Where(i => !selected.Contains(i)).ToList();
        var index = Math.Min(Numbers(items, order).Count(n => n < number), others.Count);
        return [.. others.Take(index), .. items.Where(selected.Contains), .. others.Skip(index)];
    }

    /// <summary>Números da tabela, em sequência. Os que já existem são reaproveitados, então só muda quem saiu do lugar;
    /// com número repetido ou inválido, a tabela inteira é renumerada a partir de 1.</summary>
    public static List<int> Numbers<T>(IReadOnlyList<T> items, Func<T, int> order)
    {
        var numbers = items.Select(order).Order().ToList();
        return numbers.Count > 0 && (numbers[0] < 1 || numbers.Distinct().Count() != numbers.Count) ? Enumerable.Range(1, numbers.Count).ToList() : numbers;
    }
}
