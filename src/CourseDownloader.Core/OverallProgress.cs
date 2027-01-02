using System.Globalization;

namespace CourseDownloader.Core;

/// <summary>Barra geral da biblioteca: a média das aulas da tabela e o texto mostrado dentro da barra, igual no Windows e no Linux.</summary>
public readonly record struct OverallProgress(double Percent, string Text)
{
    public static OverallProgress Of(IEnumerable<(double Percent, string Status)> lessons)
    {
        int total = 0, done = 0;
        double sum = 0;
        foreach (var (percent, status) in lessons)
        {
            total++;
            // Falha não conta como andamento: a barra só enche quando todas as aulas estão prontas.
            if (FailureReport.IsFailure(status)) continue;
            sum += Math.Clamp(percent, 0, 100);
            if (percent >= 100 && !status.StartsWith("Baixando", StringComparison.Ordinal) && !LiveStreams.IsRecordingStatus(status) && status != "Cancelado") done++;
        }
        if (total == 0) return new(0, "");
        var average = done == total ? 100 : Math.Min(99.9, sum / total);
        return new(average, $"{Format(average)} · {done} de {total} {(total == 1 ? "vídeo concluído" : "vídeos concluídos")}");
    }

    /// <summary>União de vídeos: a porcentagem é a da etapa; sem ela, a barra diz só o que está acontecendo.</summary>
    public static OverallProgress Joining(double? percent) =>
        percent is { } value ? new(Math.Clamp(value, 0, 100), $"Unindo vídeos: {Format(Math.Clamp(value, 0, 100))}") : new(0, "Unindo vídeos...");

    // Uma casa decimal, sem arredondar para cima: numa lista longa, cada aula vale menos de 1%.
    private static string Format(double value) =>
        (Math.Floor(value * 10 + 1e-6) / 10).ToString("0.#", CultureInfo.InvariantCulture).Replace('.', ',') + "%";
}
