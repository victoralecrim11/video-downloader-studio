using CourseDownloader.Core;

/// <summary>Janelas auxiliares em telas baixas: o mínimo também precisa caber.</summary>
internal static class WindowFitTests
{
    public static void Run(Action<bool, string> check)
    {
        check(WindowFit.Fit(760, 700, 1040) == (760, 700), "Tela alta mantém o tamanho da janela");
        check(WindowFit.Fit(760, 700, 728) == (728, 700), "Tela de 768 pontos reduz a altura");
        check(WindowFit.Fit(760, 700, 574) == (574, 574), "Com escala de 125% nem a altura mínima passa da tela");
        check(WindowFit.Fit(760, 700, 0) == (760, 700) && WindowFit.Fit(760, 700, double.NaN) == (760, 700), "Sem medida da tela vale o tamanho padrão");
    }
}
