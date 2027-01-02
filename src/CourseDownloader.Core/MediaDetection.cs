using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.Text.Json;

namespace CourseDownloader.Core;

/// <summary>Um vídeo visto na página. O endereço e os cookies ficam no capturador até a escolha.</summary>
public sealed record MediaItem(int Id, string Titulo, string Formato, string Site, IReadOnlyList<int> Alturas, string Duracao, bool AoVivo, bool Drm, long Bytes, string Modulo = "")
{
    internal static MediaItem? Parse(JsonElement item)
    {
        if (item.ValueKind != JsonValueKind.Object || !item.TryGetProperty("id", out var idValue) || idValue.ValueKind != JsonValueKind.Number || !idValue.TryGetInt32(out var id) || id < 1) return null;
        string Str(string name) => item.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";
        bool Flag(string name) => item.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.True;
        var heights = item.TryGetProperty("alturas", out var list) && list.ValueKind == JsonValueKind.Array
            ? list.EnumerateArray().Where(h => h.ValueKind == JsonValueKind.Number && h.TryGetInt32(out _)).Select(h => h.GetInt32()).ToList() : [];
        long bytes = item.TryGetProperty("bytes", out var size) && size.ValueKind == JsonValueKind.Number && size.TryGetInt64(out var n) ? n : 0;
        return new(id, Str("titulo"), Str("formato"), Str("site"), heights, Str("duracao"), Flag("aoVivo"), Flag("drm"), bytes, Str("modulo"));
    }

    public string Detalhes => string.Join(" · ", new[]
    {
        Drm ? "Protegido por DRM, não pode ser baixado" : "",
        AoVivo ? "Ao vivo" : "",
        Alturas.Count > 0 ? "até " + Alturas.Max() + "p" : "",
        Duracao,
        Bytes > 0 ? (Bytes / 1048576d).ToString("0.#", CultureInfo.GetCultureInfo("pt-BR")) + " MB" : "",
        Formato switch { "hls" => "HLS", "dash" => "DASH", "video" => "arquivo de vídeo", "player" => "player incorporado", _ => Formato },
        Site
    }.Where(t => t.Length > 0));
}

/// <summary>Um módulo do curso e quantas aulas a página lista nele.</summary>
public sealed record CourseModule(string Nome, int Aulas)
{
    internal static CourseModule? Parse(JsonElement item) =>
        item.ValueKind == JsonValueKind.Object && item.TryGetProperty("nome", out var name) && name.ValueKind == JsonValueKind.String && name.GetString() is { } text && text.Trim().Length > 0
            ? new(text.Trim(), item.TryGetProperty("aulas", out var count) && count.ValueKind == JsonValueKind.Number && count.TryGetInt32(out var n) ? n : 0) : null;
}

/// <summary>Linha da lista de vídeos detectados, igual nas duas interfaces.</summary>
public sealed class DetectedVideo(MediaItem item) : INotifyPropertyChanged
{
    private bool marked;
    private string? module;
    public int Id => Item.Id;
    public MediaItem Item { get; private set; } = item;
    public string Titulo => Item.Titulo;
    public string Detalhes => Item.Detalhes;
    public bool Disponivel => !Item.Drm;
    public bool Marcado { get => marked; set { value &= Disponivel; if (marked == value) return; marked = value; PropertyChanged?.Invoke(this, new(nameof(Marcado))); } }
    /// <summary>Módulo da aula: o que a página mostrou, ou o que você escreveu.</summary>
    public string Modulo { get => module ?? Item.Modulo; set { value ??= ""; if (Modulo == value) return; module = value; PropertyChanged?.Invoke(this, new(nameof(Modulo))); } }
    internal bool ModuleEdited => module != null && module.Trim() != Item.Modulo;
    public event PropertyChangedEventHandler? PropertyChanged;
    internal void Update(MediaItem item)
    {
        Item = item;
        if (item.Drm) Marcado = false;
        foreach (var name in new[] { nameof(Titulo), nameof(Detalhes), nameof(Disponivel), nameof(Modulo) }) PropertyChanged?.Invoke(this, new(name));
    }
}

/// <summary>Lista de vídeos da tela: acompanha a página sem perder o que já estava marcado.</summary>
public sealed class DetectionList
{
    public ObservableCollection<DetectedVideo> Videos { get; } = [];
    // O capturador reenvia a lista inteira a cada vídeo novo: o que foi removido não pode voltar.
    private readonly HashSet<int> removed = [];
    public IReadOnlyList<int> Marked => Videos.Where(v => v.Marcado).Select(v => v.Id).ToList();
    /// <summary>A lista ou uma marcação mudou.</summary>
    public event Action? Changed;
    /// <summary>Todos os que podem ser baixados estão marcados.</summary>
    public bool AllMarked => Videos.Any(v => v.Disponivel) && Videos.All(v => v.Marcado || !v.Disponivel);

    public void ToggleAll() { var mark = !AllMarked; foreach (var video in Videos.ToList()) video.Marcado = mark; }
    /// <summary>Módulos escritos nos vídeos marcados, por número da lista.</summary>
    public IReadOnlyDictionary<int, string> EditedModules => Videos.Where(v => v.Marcado && v.ModuleEdited).ToDictionary(v => v.Id, v => v.Modulo.Trim());
    /// <summary>Põe os vídeos marcados no mesmo módulo; vazio deixa sem módulo.</summary>
    public int SetModule(string? name) { var chosen = Videos.Where(v => v.Marcado).ToList(); foreach (var video in chosen) video.Modulo = (name ?? "").Trim(); return chosen.Count; }
    /// <summary>Tira os vídeos da lista até a próxima detecção.</summary>
    public int Remove(IReadOnlyCollection<int> ids)
    {
        var gone = Videos.Where(v => ids.Contains(v.Id)).ToList();
        foreach (var video in gone) { removed.Add(video.Id); Remove(video); }
        if (gone.Count > 0) Changed?.Invoke();
        return gone.Count;
    }

    /// <param name="mark">Marca os vídeos novos (captura automática); os que já estavam ficam como você deixou.</param>
    public void Merge(IReadOnlyList<MediaItem> items, bool mark = false)
    {
        items = items.Where(i => !removed.Contains(i.Id)).ToList();
        foreach (var gone in Videos.Where(v => items.All(i => i.Id != v.Id)).ToList()) Remove(gone);
        for (var i = 0; i < items.Count; i++)
        {
            if (Videos.FirstOrDefault(v => v.Id == items[i].Id) is { } known) { known.Update(items[i]); continue; }
            var video = new DetectedVideo(items[i]) { Marcado = mark };
            video.PropertyChanged += Notify;
            Videos.Insert(Math.Min(i, Videos.Count), video);
        }
        Changed?.Invoke();
    }
    public void Clear() { removed.Clear(); reading = false; course = null; Merge([]); }

    private CaptureEvent? course;
    private bool reading;
    /// <summary>Guarda os módulos que o capturador leu do curso, antes das aulas.</summary>
    public void Follow(CaptureEvent e)
    {
        if (e.Kind == "lendo") reading = true;
        else if (e.Kind == "lista") { reading = false; course = e; }
    }
    /// <summary>Nomes dos módulos do curso, na ordem.</summary>
    public IReadOnlyList<string> CourseModules => course?.CourseModules.Select(m => m.Nome).ToList() ?? [];
    /// <summary>Módulos encontrados, com o número de aulas de cada um, ou o aviso de que a página não os informa.</summary>
    public string ModulesNote => reading ? MediaDetection.ReadingModules : course is { } c ? MediaDetection.ModulesFound(c) : Videos.Count > 0 ? MediaDetection.NoModules : "";
    /// <summary>A lista inteira, um módulo por linha; null sem módulos.</summary>
    public string? ModulesTip => reading || course is not { CourseModules.Count: > 0 } c ? null : string.Join('\n', c.CourseModules.Select((m, i) => $"{i + 1}. {MediaDetection.Module(m)}"));
    private void Remove(DetectedVideo video) { video.PropertyChanged -= Notify; Videos.Remove(video); }
    private void Notify(object? sender, PropertyChangedEventArgs e) { if (e.PropertyName == nameof(DetectedVideo.Marcado)) Changed?.Invoke(); }
}

/// <summary>
/// Uma detecção, igual nas duas interfaces. Parar, ser interrompida pelo site ou chegar ao fim só encerra a procura: o capturador
/// guarda os links e a lista continua valendo até você adicionar, continuar de onde parou, fechar ou detectar de novo.
/// </summary>
public sealed class DetectionRun
{
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(5);
    private readonly CancellationTokenSource cancellation = new();
    private readonly System.Threading.Channels.Channel<string> commands = System.Threading.Channels.Channel.CreateUnbounded<string>();
    private readonly TaskCompletionSource ended = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private static readonly TimeSpan Settle = TimeSpan.FromSeconds(2);
    private DateTime? stopping;
    private DateTime since;
    public CancellationToken Token => cancellation.Token;
    /// <summary>Linhas para o capturador: parar, continuar e, por último, a escolha.</summary>
    public System.Threading.Channels.ChannelReader<string> Commands => commands.Reader;
    public bool StopRequested => stopping != null;
    /// <summary>O capturador saiu e a janela já tratou o resultado.</summary>
    public Task Ended => ended.Task;
    public bool Sent { get; private set; }
    /// <summary>A procura acabou; falta só a escolha.</summary>
    public bool Waiting { get; private set; }

    /// <summary>O site parou de entregar os vídeos e o capturador está esperando para tentar de novo.</summary>
    public bool Paused { get; private set; }
    /// <summary>Aviso em destaque: por que a detecção está em pausa, foi interrompida ou deixou vídeos para trás. Vazio sem aviso.</summary>
    public string Notice { get; private set; } = "";
    private int left;
    /// <summary>Há o que continuar: uma pausa que pode ser encurtada ou vídeos que faltam.</summary>
    public bool CanResume => !Sent && !Token.IsCancellationRequested && (Paused && stopping == null || Waiting && left > 0);
    public string ResumeLabel => Paused ? MediaDetection.RetryNowLabel : MediaDetection.ResumeLabel;

    public void Follow(CaptureEvent e, DateTime? now = null)
    {
        if (Waiting) return;
        switch (e.Kind)
        {
            case "pausa": Paused = true; Notice = MediaDetection.PauseNotice(e, (now ?? DateTime.UtcNow).ToLocalTime().AddSeconds(e.Seconds)); break;
            case "semvideo": Notice = MediaDetection.NoVideoNotice(e.Current); break;
            case "retomada": case "aula" when e.Ok && !Paused: Paused = false; Notice = ""; break;
            case "pronto": case "parado": case "interrompido":
                Waiting = true; Paused = false; since = now ?? DateTime.UtcNow; left = e.Left;
                Notice = e.Kind == "interrompido" ? MediaDetection.InterruptedNotice(e) : MediaDetection.LeftNotice(e.Left);
                break;
        }
    }
    /// <summary>"Continuar de onde parou" lê só os vídeos que faltam; "Tentar agora" encerra a pausa. A lista fica como está.</summary>
    public bool Resume()
    {
        if (!CanResume || !commands.Writer.TryWrite("continuar")) return false;
        Waiting = Paused = false; stopping = null; left = 0; Notice = "";
        return true;
    }
    /// <summary>"Fechar" aparece no lugar de "Parar": um clique duplo em Parar não pode descartar a lista.</summary>
    public bool CanDiscard(DateTime now) => Waiting && !Sent && now - since >= Settle;
    public bool Send(string line) { if (Sent || !commands.Writer.TryWrite(line)) return false; commands.Writer.Complete(); return Sent = true; }
    public void Cancel() => cancellation.Cancel();
    public void End() => ended.TrySetResult();
    /// <summary>Botão Parar ou o X durante a procura. Sem nada na lista (ou se o capturador não responder), encerra de vez. Devolve o texto do andamento.</summary>
    public string RequestStop(int listed, DateTime now)
    {
        if (listed > 0 && !Sent && (stopping == null || now - stopping < Patience)) { if (stopping == null) { stopping = now; commands.Writer.TryWrite("parar"); } return MediaDetection.Stopping; }
        Cancel();
        return "Encerrando a detecção...";
    }
}

/// <summary>"Detectar vídeos de uma página": o Studio abre a página, você reproduz e escolhe na lista o que baixar.</summary>
public static class MediaDetection
{
    public const string ButtonLabel = "Detectar vídeos de uma página";
    public const string ButtonTip = "Abre qualquer página no navegador, lista os vídeos e as transmissões ao vivo que ela reproduzir e coloca na tabela os que você marcar. Não precisa de extensão. Precisa do Node.js.";
    public const string Intro = "Cole o endereço da página e clique em Abrir página. Reproduza o vídeo no navegador: ele aparece na lista. Você pode passar por várias páginas antes de adicionar.";
    public const string Rights = "Baixe só o que você tem direito de baixar. Vídeos protegidos por DRM aparecem na lista, mas não podem ser baixados.";
    public const string PlayHint = "Página aberta. Reproduza o vídeo no navegador; se o site pedir login, entre.";
    public const string UrlHint = "https://... (página com o vídeo)";
    public const string InvalidUrl = "Cole o endereço (https://...) da página com o vídeo.";
    public const string YouTubeUrl = "Vídeos do YouTube não precisam da detecção: cole o link em \"YouTube e sites\".";
    /// <summary>Altura que a lista de vídeos mantém em telas baixas.</summary>
    public const double MinimumList = 110;
    public const string ModuleHint = "Ex.: Fundamentos";
    public const string ApplyModuleLabel = "Aplicar aos marcados";
    public const string ApplyModuleTip = "Põe os vídeos marcados neste módulo. Vazio deixa sem módulo. Também dá para escrever direto na coluna Módulo.";
    public static string ModuleApplied(string? name, int count) => (string.IsNullOrWhiteSpace(name) ? "Módulo retirado de " : $"Módulo \"{name.Trim()}\" aplicado a ") + (count == 1 ? "1 vídeo." : $"{count} vídeos.");
    public const string ReadingModules = "Lendo os módulos do curso na página aberta. As seções da lista de vídeos abrem sozinhas por alguns segundos.";
    public const string NoModules = "Esta página não informa os módulos do curso. A coluna Módulo fica vazia: escreva o nome nela ou use \"" + ApplyModuleLabel + "\".";
    public static string Module(CourseModule m) => $"{m.Nome} ({m.Aulas} {(m.Aulas == 1 ? "vídeo" : "vídeos")})";
    public static string ModulesFound(CaptureEvent e) => e.CourseModules.Count == 0 ? NoModules
        : $"Módulos do curso ({e.CourseModules.Count}, com {e.CourseModules.Sum(m => m.Aulas)} vídeos{(e.CourseModules.Count > 6 ? "; passe o mouse para ver todos" : "")}): " + string.Join(" · ", e.CourseModules.Select(Module)) +
            (e.Total - e.CourseModules.Sum(m => m.Aulas) is > 0 and var loose ? $" · {loose} sem módulo" : "");
    public const string AddLabel = "Adicionar à tabela";
    public const string RemoveLabel = "Remover marcados";
    public const string RemoveTip = "Tira os vídeos marcados desta lista. Nada é apagado do computador nem da tabela.";
    public const string RemoveOneTip = "Tirar este vídeo da lista";
    public const string OpenLabel = "Abrir página";
    public const string QualityTip = "Vale para os vídeos marcados. Quando o site não permite baixar só essa qualidade, o Studio baixa a melhor e avisa no resumo.";
    public static readonly int[] Heights = [0, 1080, 720, 480, 360];
    public static readonly string[] HeightLabels = ["Melhor qualidade", "Até 1080p", "Até 720p", "Até 480p", "Até 360p"];

    public static string Found(int count) => count switch { 0 => "Nenhum vídeo ainda. Reproduza o vídeo no navegador.", 1 => "1 vídeo encontrado.", _ => $"{count} vídeos encontrados." };

    public static string Removed(int count) => (count == 1 ? "1 vídeo removido" : $"{count} vídeos removidos") + " da lista. Para trazer de volta, abra a página de novo.";

    public static readonly string[] ModeLabels = ["Manual", "Automática"];
    public const string ModeTip = "Manual: você abre a página e dá play. Automática: o Studio abre os vídeos da página um por um, como na captura de cursos.";
    public const string ManualHint = "Manual: reproduza o vídeo no navegador, e ele aparece na lista.";
    public const string AutomaticHint = "Automática: o Studio abre os vídeos da página um por um e já marca os vídeos que achar. Precisa de uma página com lista de vídeos.";
    public const string NoList = "Não encontrei uma lista de vídeos nesta página. Use o endereço do curso ou de um vídeo com a lista visível, ou escolha a captura manual.";
    public static string Ready(int found, int total) => $"Leitura terminada: {found} de {total} {(total == 1 ? "página" : "páginas")} com vídeo. Confira a lista e clique em Adicionar à tabela.";

    public const string AgainLabel = "Detectar de novo";
    public const string AgainTip = "Recomeça a leitura do início e esvazia esta lista. Para guardar os vídeos dela, use antes \"" + AddLabel + "\".";
    public const string Stopping = "Parando a detecção. Os vídeos já encontrados ficam na lista.";
    public static string Stopped(int count) => $"Detecção parada com {(count == 1 ? "1 vídeo" : $"{count} vídeos")} na lista. Marque os que quiser e clique em {AddLabel}.";

    public const string ResumeLabel = "Continuar de onde parou";
    public const string RetryNowLabel = "Tentar agora";
    public const string ResumeTip = "Lê só os vídeos que faltam. Os que já estão na lista continuam nela, com as marcações e os módulos.";
    public const string Resuming = "Continuando de onde parou...";
    private static string Count(int count) => count == 1 ? "1 vídeo" : $"{count} vídeos";
    private static string LeftText(int left) => left == 0 ? "" : (left == 1 ? "Falta " : "Faltam ") + Count(left) + " do curso. ";
    /// <summary>O que o site fez, com o código e as palavras da própria página, para dar para saber a causa.</summary>
    public static string Trouble(CaptureEvent e) => (e.Reason switch
    {
        "limite" => "O site limitou os acessos seguidos",
        "login" => "O site pediu login de novo",
        "recusa" => "O site parou de entregar os vídeos",
        "rede" => "A página parou de responder",
        "navegador" => "A leitura no navegador parou",
        _ => "A página parou de carregar os vídeos"
    }) + (e.Code > 0 ? $" (código {e.Code})" : "") + (e.PageMessage.Length > 0 ? $": \"{e.PageMessage.TrimEnd('.')}\"" : "") + ". ";
    public static string PauseNotice(CaptureEvent e, DateTime retry) => "Detecção em pausa. " + Trouble(e) + LeftText(e.Left) + $"O Studio tenta de novo às {retry:HH:mm} e continua de onde parou.";
    public static string InterruptedNotice(CaptureEvent e) => "Detecção interrompida. " + Trouble(e) + LeftText(e.Left) + (e.Reason == "login"
        ? $"Entre no site pela janela do navegador e clique em {ResumeLabel}." : $"Sua lista está guardada. Espere um pouco e clique em {ResumeLabel}.");
    public static string LeftNotice(int left) => left == 0 ? "" : (left == 1 ? "Falta " : "Faltam ") + Count(left) + $" do curso, não lidos ou sem link. {ResumeLabel} lê só o que falta.";
    public static string NoVideoNotice(int count) => $"{count} vídeos seguidos ficaram sem link. Confira a página no navegador: se ela estiver com erro, clique em Parar e depois em {ResumeLabel}.";
    public static string Interrupted(int count) => $"Detecção interrompida com {Count(count)} na lista.";

    /// <summary>Mensagem para um evento, contando só os vídeos que continuam na lista. No automático, os textos são os da captura de cursos.</summary>
    public static string Text(CaptureEvent e, bool automatic, int listed) => e.Kind == "parado" ? Stopped(listed) : e.Kind == "interrompido" ? Interrupted(listed) : e.Kind == "midias" || (!automatic && listed > 0 && e.Kind is ("lendo" or "modulo" or "lista")) ? Found(listed) : automatic && e.Kind != "fim" ? e.Text : Text(e);

    /// <summary>Texto do andamento; o da captura de cursos fala de aulas e de abas que aqui não existem.</summary>
    public static string Text(CaptureEvent e) => e.Kind == "navegador"
        ? e.Ok ? $"Usando o {e.Title} que já estava aberto, " + (e.ExistingTab ? "na sua aba deste site." : e.NewWindow ? "numa janela nova." : "numa aba nova.")
            : $"Não deu para usar o navegador já aberto: {e.Error}. Abrindo uma janela própria."
        : e.Kind == "fim" ? $"{e.Current} vídeo(s) adicionados." : e.Text;

    /// <summary>Nome da lista (e da pasta) quando a tabela ainda não tem um: "Vídeos de site.com".</summary>
    public static string CourseName(string url)
    {
        if (!Uri.TryCreate(url.Trim(), UriKind.Absolute, out var uri) || uri.Host.Length == 0) return "Vídeos";
        return "Vídeos de " + (uri.Host.StartsWith("www.", StringComparison.OrdinalIgnoreCase) ? uri.Host[4..] : uri.Host);
    }

    /// <summary>Motivo para não abrir a página, ou null.</summary>
    public static string? Problem(string? url) => !CourseCapture.IsValidUrl(url, out _) ? InvalidUrl : MediaSources.IsYouTube(url!.Trim()) ? YouTubeUrl : null;

    /// <summary>Linha que o capturador espera na entrada: os números escolhidos, a altura máxima e os módulos escritos (JSON só com ASCII, para não depender da codificação do Windows).</summary>
    public static string Choice(IEnumerable<int> ids, int height, IReadOnlyDictionary<int, string>? modules = null) => "usar " + string.Join(',', ids) +
        (height > 0 ? " " + height.ToString(CultureInfo.InvariantCulture) : "") + (modules?.Count > 0 ? " " + JsonSerializer.Serialize(modules) : "");
    public static string Choice(DetectionList list, int quality) => Choice(list.Marked, Heights[Math.Max(0, quality)], list.EditedModules);

    /// <summary>Vídeos que entram no fim da tabela, sem repetir links que já estão nela.</summary>
    /// <param name="numberModules">Numera os módulos, continuando a numeração da tabela.</param>
    /// <param name="courseModules">Módulos do curso, na ordem: o número de cada um é a posição dele, mesmo que você só adicione algumas aulas.</param>
    public static List<Lesson> NewLessons(IReadOnlyList<Lesson> table, IReadOnlyList<Lesson> found, bool numberModules = false, IReadOnlyList<string>? courseModules = null)
    {
        var lessons = ListImport.NewLessons(table, found);
        return numberModules ? CourseManifest.NumberModules(lessons, table, courseModules) : lessons;
    }

    public static string Summary(int added, int repeated, DateTimeOffset? expires, int bestOnly = 0) =>
        (added switch { 0 => "Nenhum vídeo novo.", 1 => "1 vídeo adicionado à tabela.", _ => $"{added} vídeos adicionados à tabela." }) +
        (repeated > 0 ? $" {repeated} já {(repeated == 1 ? "estava" : "estavam")} nela." : "") +
        (bestOnly > 0 ? $" {bestOnly} {(bestOnly == 1 ? "vai" : "vão")} na melhor qualidade, porque o site não permite baixar só a escolhida." : "") +
        (added > 0 && expires is { } at ? $" Os links expiram às {at.ToLocalTime():HH:mm} de {at.ToLocalTime():dd/MM}; baixe antes disso." : "");
}
