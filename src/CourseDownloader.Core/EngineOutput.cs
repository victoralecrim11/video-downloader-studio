using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace CourseDownloader.Core;

/// <summary>
/// Separa a saída redirecionada dos motores em amostras de progresso e textos de log.
/// O N_m3u8DL-RE 0.6.0 deixou de quebrar linhas quando a saída é redirecionada: barras e logs saem
/// emendados ("...6.67% -1.24MBps00:00:3615:03:52.080 INFO : ..."), então ler linha a linha só
/// devolveria algo no fim do download. Aqui cada barra é reconhecida assim que chega completa.
/// </summary>
public sealed class EngineOutput(Action<DownloadTelemetry> onProgress, Action<string> onText)
{
    // Sem quebras de linha nem barras, o texto pendente é entregue neste tamanho em vez de crescer sem limite.
    private const int MaxPending = 65536;

    // <faixa> <barra> 9/15 60.00% 33.93MB/56.55MB 5.19MBps(2) 00:00:06. A velocidade vira "-" ao terminar a faixa.
    // "ps" diferencia maiúsculas: "5000 Kbps" no nome da faixa é taxa de bits, não velocidade.
    private static readonly Regex Track = new(
        @"(?<name>(?:Vid|Aud|Sub)(?:(?!Vid|Aud|Sub)[^\r\n])*?)\d+(?:[.,]\d+)?/\d+(?:[.,]\d+)?\s+(?<percent>\d{1,3}(?:[.,]\d+)?)%" +
        @"(?:(?!Vid|Aud|Sub)[^\r\n%])*?(?:(?<speed>\d+[.,]\d{2})(?<unit>[KMG]?B)ps(?:\(\d+\))?|-)\s*" +
        @"(?<eta>\d{2}:\d{2}:\d{2}|--:--:--|\*\*:\*\*:\*\*)",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);
    private static readonly Regex LogStart = new(@"(?=\d{2}:\d{2}:\d{2}\.\d{3} [A-Z]+\s*:)", RegexOptions.Compiled | RegexOptions.CultureInvariant);
    private static readonly char[] LineBreaks = ['\r', '\n'];

    private readonly StringBuilder pending = new();
    private readonly Dictionary<string, DownloadTelemetry> tracks = [];

    /// <summary>Lê até o fim do fluxo, sem depender de quebras de linha.</summary>
    public async Task ReadAsync(TextReader reader)
    {
        var buffer = new char[4096];
        int read;
        while ((read = await reader.ReadAsync(buffer.AsMemory()).ConfigureAwait(false)) > 0) Push(buffer.AsSpan(0, read));
        Complete();
    }

    public void Push(ReadOnlySpan<char> chunk)
    {
        pending.Append(chunk);
        var text = pending.ToString();
        var end = text.LastIndexOfAny(LineBreaks);
        if (end >= 0)
        {
            foreach (var line in text[..end].Split(LineBreaks, StringSplitOptions.RemoveEmptyEntries)) Text(Samples(line));
            text = text[(end + 1)..];
        }
        text = Samples(text);
        if (text.Length > MaxPending) { Text(text); text = ""; }
        pending.Clear().Append(text);
    }

    public void Complete()
    {
        var text = pending.ToString();
        pending.Clear();
        Text(Samples(text));
    }

    // Entrega as barras completas, e os logs entre elas, e devolve o que sobrou depois da última.
    private string Samples(string text)
    {
        var position = 0;
        foreach (Match match in Track.Matches(text))
        {
            Text(text[position..match.Index]);
            position = match.Index + match.Length;
            tracks[match.Groups["name"].Value.Trim()] = new(Number(match.Groups["percent"].Value), Speed(match),
                TimeSpan.TryParse(match.Groups["eta"].Value, CultureInfo.InvariantCulture, out var eta) ? eta : null);
            onProgress(Combined());
        }
        return text[position..];
    }

    private void Text(string text)
    {
        foreach (var part in LogStart.Split(text)) if (!string.IsNullOrWhiteSpace(part)) onText(part);
    }

    // Vídeo e áudio separados têm uma barra cada: a linha da aula mostra o conjunto.
    private DownloadTelemetry Combined()
    {
        var all = tracks.Values;
        return new(all.Average(t => t.Percent), all.Any(t => t.BytesPerSecond.HasValue) ? all.Sum(t => t.BytesPerSecond ?? 0) : null, all.Max(t => t.Eta));
    }

    private static double? Speed(Match match) => !match.Groups["speed"].Success ? null :
        Number(match.Groups["speed"].Value) * match.Groups["unit"].Value switch
        {
            "KB" => 1024d, "MB" => 1048576d, "GB" => 1073741824d, _ => 1d
        };

    private static double Number(string value) => double.Parse(value.Replace(',', '.'), CultureInfo.InvariantCulture);
}
