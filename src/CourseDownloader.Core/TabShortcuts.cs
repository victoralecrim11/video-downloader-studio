namespace CourseDownloader.Core;

/// <summary>Atalhos de abas iguais aos do navegador: Ctrl+1 a Ctrl+8, Ctrl+9 para a última e Ctrl+Tab.</summary>
public static class TabShortcuts
{
    /// <summary>Índice da aba para Ctrl+<paramref name="digit"/>, ou null se essa aba não existe.</summary>
    public static int? ForDigit(int digit, int count)
    {
        if (digit < 1 || digit > 9 || count < 1) return null;
        if (digit == 9) return count - 1;
        return digit <= count ? digit - 1 : null;
    }

    /// <summary>Próxima aba (Ctrl+Tab) ou anterior (Ctrl+Shift+Tab), dando a volta nas pontas.</summary>
    public static int Next(int current, int count, bool back) => count < 1 ? -1 : (current + (back ? -1 : 1) + count) % count;

    public static string Hint(string help, int index) => index < 8 ? $"{help}\nAtalho: Ctrl+{index + 1}" : help;
}
