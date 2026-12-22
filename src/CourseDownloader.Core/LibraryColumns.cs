namespace CourseDownloader.Core;

/// <summary>Divide a largura da tabela entre "Nome da aula" e "Módulo da aula" pelo tamanho real dos textos,
/// para não sobrar um vão depois dos nomes curtos enquanto módulos longos aparecem cortados.</summary>
public static class LibraryColumns
{
    public const double DefaultTitle = 3, DefaultModule = 1.3;

    /// <summary>Pesos (proporções "*") das colunas de nome e de módulo.</summary>
    public static (double Title, double Module) Weights(IEnumerable<Lesson> lessons)
    {
        int title = 0, module = 0;
        foreach (var lesson in lessons)
        {
            title = Math.Max(title, lesson.Titulo?.Trim().Length ?? 0);
            module = Math.Max(module, lesson.Modulo?.Trim().Length ?? 0);
        }
        if (title == 0 && module == 0) return (DefaultTitle, DefaultModule);
        // Mínimos pelo tamanho do cabeçalho; máximos para um texto enorme não espremer a outra coluna.
        double t = Math.Clamp(title, 14, 90), m = module == 0 ? 10 : Math.Clamp(module, 14, 70);
        return (Math.Round(t / 10, 2), Math.Round(m / 10, 2));
    }
}
