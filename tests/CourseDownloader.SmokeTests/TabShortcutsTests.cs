using CourseDownloader.Core;

/// <summary>Atalhos de abas no estilo do navegador.</summary>
static class TabShortcutsTests
{
    public static void Run(Action<bool, string> check)
    {
        check(Enumerable.Range(1, 5).All(n => TabShortcuts.ForDigit(n, 5) == n - 1), "Ctrl+1 to Ctrl+5 open each tab");
        check(TabShortcuts.ForDigit(9, 5) == 4 && TabShortcuts.ForDigit(9, 3) == 2, "Ctrl+9 opens the last tab");
        check(new[] { 0, 6, 7, 8, 10 }.All(n => TabShortcuts.ForDigit(n, 5) == null) && TabShortcuts.ForDigit(4, 3) == null && TabShortcuts.ForDigit(1, 0) == null, "Missing tabs are ignored");
        check(TabShortcuts.Next(4, 5, false) == 0 && TabShortcuts.Next(0, 5, true) == 4 && TabShortcuts.Next(1, 5, false) == 2, "Ctrl+Tab wraps around");
    }
}
