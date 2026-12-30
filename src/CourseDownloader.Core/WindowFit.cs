namespace CourseDownloader.Core;

/// <summary>Tamanho de uma janela auxiliar em telas baixas ou com escala alta: nem a altura mínima pode passar da área útil, senão os botões ficam fora da tela.</summary>
public static class WindowFit
{
    /// <summary>Menor espaço reservado ao registro quando o cabeçalho passa a rolar.</summary>
    public const double MinimumLog=64;

    /// <param name="available">Área útil da tela, já sem a moldura da janela; zero ou menos quando não se sabe.</param>
    public static (double Size,double Minimum) Fit(double size,double minimum,double available)=>
        available>0&&double.IsFinite(available)?(Math.Min(size,available),Math.Min(minimum,available)):(size,minimum);
}
