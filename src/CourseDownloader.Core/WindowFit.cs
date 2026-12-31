namespace CourseDownloader.Core;

/// <summary>Tamanho de uma janela auxiliar em telas baixas ou com escala alta: nem a altura mínima pode passar da área útil, senão os botões ficam fora da tela.</summary>
public static class WindowFit
{
    /// <summary>Menor espaço reservado ao registro quando o cabeçalho passa a rolar.</summary>
    public const double MinimumLog=64;

    /// <param name="available">Área útil da tela, já sem a moldura da janela; zero ou menos quando não se sabe.</param>
    public static (double Size,double Minimum) Fit(double size,double minimum,double available)=>
        available>0&&double.IsFinite(available)?(Math.Min(size,available),Math.Min(minimum,available)):(size,minimum);

    /// <summary>Menor tamanho a que o usuário pode reduzir qualquer janela do Studio.</summary>
    public const double SmallestWidth=360,SmallestHeight=240;
    /// <summary>Espaço que uma barra de rolagem ocupa.</summary>
    public const double ScrollBar=18;

    /// <summary>Em que direções a janela precisa de barra de rolagem, quando é menor que o conteúdo pede.</summary>
    public static (bool Horizontal,bool Vertical) Overflow(double width,double height,double contentWidth,double contentHeight)
    {
        var horizontal=width<contentWidth-0.5;
        var vertical=height-(horizontal?ScrollBar:0)<contentHeight-0.5;
        return (horizontal||vertical&&width-ScrollBar<contentWidth-0.5,vertical);
    }
}
