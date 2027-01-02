using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace CourseDownloader.Core;

public sealed record CatalogLesson(string Titulo, string? Duracao = null);
public sealed record CatalogTrack(string Nome, List<CatalogLesson> Aulas);

/// <summary>Trilhas e aulas lidas da tela de um catálogo ou curso, inclusive das bloqueadas: só nomes e durações, sem links.</summary>
public sealed record TrackCatalog(string Url, DateTimeOffset LidoEm, List<CatalogTrack> Trilhas)
{
    /// <summary>Nome do curso quando as trilhas são os módulos de um curso só.</summary>
    public string? Curso { get; init; }
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
    /// <summary>Última leitura, para montar outra lista sem abrir o navegador de novo.</summary>
    public static string DefaultPath => Path.Combine(Path.GetDirectoryName(CourseCapture.RootPath)!, "catalogo-de-aulas.json");

    /// <summary>Nome que o scraper dá à leitura de vários cursos (runCatalog, em course-scraper.js).</summary>
    private const string CatalogName = "Catálogo";

    /// <summary>Cada módulo da lista lida pelo scraper vira uma trilha; sem módulos, a lista inteira é uma só.</summary>
    public static TrackCatalog From(string url, CourseManifest list)
    {
        var tracks = new List<CatalogTrack>();
        foreach (var lesson in list.Aulas.OrderBy(a => a.Ordem).Select(a => a.WithModule()))
        {
            var name = string.IsNullOrWhiteSpace(lesson.Modulo) ? list.Curso : lesson.Modulo.Trim();
            if (tracks.Count == 0 || tracks[^1].Nome != name) tracks.Add(new(name, []));
            tracks[^1].Aulas.Add(new(lesson.Titulo.Trim(), lesson.Duracao));
        }
        return new(url, DateTimeOffset.Now, tracks) { Curso = tracks.Count > 1 && list.Curso != CatalogName ? list.Curso : null };
    }

    public static TrackCatalog? Load(string path)
    {
        try
        {
            var catalog = JsonSerializer.Deserialize<TrackCatalog>(File.ReadAllText(path));
            return catalog?.Trilhas is { Count: > 0 } tracks && tracks.All(t => t is { Nome: not null, Aulas.Count: > 0 } && t.Aulas.All(a => a is { Titulo: not null })) ? catalog : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { return null; }
    }

    /// <summary>Guardar é só conveniência: uma falha não impede de usar o catálogo que acabou de ser lido.</summary>
    public void Save(string path)
    {
        try { Directory.CreateDirectory(Path.GetDirectoryName(path)!); File.WriteAllText(path, JsonSerializer.Serialize(this, Options)); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }
}

/// <param name="Seconds">Duração do vídeo; 0 quando não foi possível ler.</param>
public sealed record TrackFile(string Path, string Titulo, double Seconds = 0, string Url = "", string? Modulo = null)
{
    public static List<TrackFile> Read(IEnumerable<LocalVideo> videos) => videos.Select(v => new TrackFile(v.Path, v.Lesson.Titulo,
        Mp4Tracks.Read(v.Path) is { } tracks ? Math.Max(tracks.VideoSeconds, tracks.AudioSeconds) : 0, v.Lesson.Url, v.Lesson.Modulo)).ToList();
}

public enum TrackMatch { Found, Doubt, Missing }

/// <summary>Uma opção da coluna Arquivo. Sem <see cref="File"/>, a aula fica de fora.</summary>
public sealed record TrackOption(TrackFile? File, string Text) { public override string ToString() => Text; }

public sealed class TrackLesson : INotifyPropertyChanged
{
    public const string Skip = "Sem arquivo (fica de fora)";
    internal TrackLesson(string track, CatalogLesson lesson, TrackMatch match, string reason, IReadOnlyList<TrackFile> candidates, IReadOnlyList<TrackFile> files)
    {
        Trilha = track; Titulo = lesson.Titulo; Duracao = lesson.Duracao ?? ""; Match = match; Reason = reason;
        // Primeiro os prováveis; depois os outros arquivos, para quem renomeou o vídeo.
        Options = [new(null, Skip), .. candidates.Select(Option), .. files.Except(candidates).OrderBy(f => f.Titulo, StringComparer.CurrentCultureIgnoreCase).Select(Option)];
        selected = match switch { TrackMatch.Found => Options[1], TrackMatch.Missing => Options[0], _ => null };
    }
    private static TrackOption Option(TrackFile file) => new(file, System.IO.Path.GetFileName(file.Path) + (file.Seconds > 0 ? $"  ({CourseTracks.Clock(file.Seconds)})" : ""));

    public string Trilha { get; }
    public string Titulo { get; }
    public string Duracao { get; }
    public TrackMatch Match { get; }
    private string Reason { get; }
    public IReadOnlyList<TrackOption> Options { get; }
    private TrackOption? selected;
    /// <summary>Null enquanto o usuário não decidiu uma aula em dúvida.</summary>
    public TrackOption? Selected
    {
        get => selected;
        set
        {
            if (value == null || value == selected) return; // a lista da célula manda null ao ser recriada
            selected = value; Changed?.Invoke();
            PropertyChanged?.Invoke(this, new(nameof(Selected))); PropertyChanged?.Invoke(this, new(nameof(Situacao)));
        }
    }
    public string Situacao => selected == null ? "Escolha o arquivo: " + Reason
        : selected.File == null ? Match == TrackMatch.Missing ? Reason : "Fica de fora"
        : Match == TrackMatch.Found && selected == Options[1] ? Reason : "Escolhido por você";
    /// <summary>Situação de agora, já com o que o usuário escolheu; <see cref="Match"/> é a do casamento automático.</summary>
    public TrackMatch Current => selected == null ? TrackMatch.Doubt : selected.File == null ? TrackMatch.Missing : TrackMatch.Found;
    internal Action? Changed;
    public event PropertyChangedEventHandler? PropertyChanged;
}

/// <summary>Uma opção do filtro das aulas pela situação do arquivo, com a quantidade de aulas. <see cref="Match"/> null mostra todas.</summary>
public sealed class TrackSituation : INotifyPropertyChanged
{
    private TrackSituation(TrackMatch? match, string label) { Match = match; this.label = label; }
    private readonly string label;
    public TrackMatch? Match { get; }
    public int Count { get; private set; }
    public string Text => $"{label} ({Count})";
    public override string ToString() => Text;
    public static IReadOnlyList<TrackSituation> List() => [new(null, "Todos os vídeos"), new(TrackMatch.Doubt, "Em dúvida"), new(TrackMatch.Missing, "Sem arquivo"), new(TrackMatch.Found, "Com arquivo")];
    internal void Update(IEnumerable<TrackLesson> lessons) { Count = lessons.Count(l => Match == null || l.Current == Match); PropertyChanged?.Invoke(this, new(nameof(Text))); }
    public event PropertyChangedEventHandler? PropertyChanged;
}

public sealed class TrackChoice : INotifyPropertyChanged
{
    internal TrackChoice(string name, IReadOnlyList<TrackLesson> lessons)
    {
        Nome = name; Lessons = lessons;
        int found = lessons.Count(l => l.Match == TrackMatch.Found), doubt = lessons.Count(l => l.Match == TrackMatch.Doubt);
        Resumo = $"{found} de {lessons.Count}" + (doubt > 0 ? (doubt == 1 ? ", 1 dúvida" : $", {doubt} dúvidas") : "");
        HasFiles = found + doubt > 0;
    }
    public string Nome { get; }
    public string Resumo { get; }
    public bool HasFiles { get; }
    public IReadOnlyList<TrackLesson> Lessons { get; }
    /// <summary>Posição na sequência escolhida, a partir de 1; 0 quando a trilha não foi marcada.</summary>
    public int Posicao { get; internal set; }
    public string PosicaoTexto => Posicao == 0 ? "" : Posicao + "º";
    internal Action<TrackChoice, bool>? Toggled;
    public bool Marcada { get => Posicao > 0; set { if (value != Marcada) Toggled?.Invoke(this, value); } }
    internal void Notify() { foreach (var name in new[] { nameof(Marcada), nameof(Posicao), nameof(PosicaoTexto) }) PropertyChanged?.Invoke(this, new(name)); }
    public event PropertyChangedEventHandler? PropertyChanged;
}

/// <summary>
/// Monta a lista (tabela e JSON) de vídeos já baixados a partir dos nomes que o site mostra: casa cada aula do catálogo com
/// um arquivo pelo título, confere pela duração e deixa para o usuário o que não for certo. Não baixa, move nem renomeia nada.
/// </summary>
public sealed class CourseTracks
{
    public const string ButtonLabel = "Montar JSON com vídeos baixados";
    public const string ButtonTip = "Para quem já tem os MP4: lê do site do curso (Alura, Udemy, Rocketseat e outros) só os nomes dos módulos e dos vídeos, mesmo bloqueados, casa com os arquivos da pasta e monta a tabela e o JSON na ordem do curso.";
    public const string WindowTitle = "Montar JSON com vídeos já baixados";
    public const string ReadIntro = "Cole o endereço da página do curso, de uma trilha ou do catálogo, em qualquer plataforma que mostre a lista de vídeos. O Studio lê só os nomes, mesmo com cadeado. Depois marque as trilhas ou os módulos na sequência em que devem ficar e confira o arquivo de cada vídeo. Nenhum vídeo é baixado, movido ou renomeado.";
    public const string FilterLabel = "Filtrar catálogo (opcional)";
    public const string FilterTip = "Só para catálogos com vários cursos: lê apenas os que têm este texto no nome, e fica bem mais rápido. No endereço de um curso só, deixe vazio.";
    // Exemplos dentro dos campos vazios, para cada um dizer para que serve.
    public const string UrlHint = "https://... página que mostra os módulos e os vídeos";
    public const string FilterHint = "Ex.: React";
    public const string SearchHint = "Buscar módulo ou vídeo";
    public const string SearchTip = "Mostra na lista abaixo só as trilhas ou os módulos com este texto no nome ou nos vídeos. Não muda o que já está marcado.";
    public const string SituationLabel = "Situação do arquivo";
    public const string SituationTip = "Escolha quais vídeos aparecem na lista: todos, só os em dúvida, só os sem arquivo ou só os que já têm arquivo. Não muda o que está marcado nem o JSON.\nO vídeo que você resolver continua na lista até você trocar o filtro.";
    public const string NameHint = "Preenchido ao marcar os módulos; você pode mudar";
    public const string OpenBrowserLabel = "Usar o meu Chrome ou Edge já aberto (para sites que só mostram a lista com login, como a área do aluno)";
    public const string OpenBrowserTip = CourseCapture.OpenBrowserTip + "\n" + CourseCapture.OpenBrowserSetup + "\nChrome: chrome://inspect/#remote-debugging\nEdge: edge://inspect/#remote-debugging";
    public const string NameTip = "Nome do arquivo JSON e do MP4 único. Fica preenchido com o nome das trilhas ou dos módulos marcados.";
    public static string FolderSummary(string folder, int count) => $"{count} {(count == 1 ? "vídeo" : "vídeos")} em {folder}.";
    /// <summary>Frase para depois de montar a tabela.</summary>
    public static string BuiltSummary(CourseManifest list)
    {
        var tracks = list.Aulas.Select(a => a.Modulo).Distinct().Count();
        return $"{list.Aulas.Count} {(list.Aulas.Count == 1 ? "vídeo montado" : "vídeos montados")} com os arquivos já baixados. Para juntar, escolha " +
            (tracks > 1 ? "MP4 único do curso (tudo em um arquivo) ou MP4 único por módulo (um por trilha ou módulo)" : "MP4 único do curso") + " e clique em Unir vídeos existentes.";
    }
    public string Summary(TrackCatalog catalog) => $"{Tracks.Count} {(Tracks.Count == 1 ? "trilha ou módulo lido" : "trilhas ou módulos lidos")} em {catalog.LidoEm.ToLocalTime():dd/MM/yyyy HH:mm}; {Tracks.Count(t => t.HasFiles)} com vídeos nesta pasta.";
    public const string NoVideos = "Nenhum MP4 na pasta de destino nem nas subpastas. Escolha na Biblioteca a pasta dos vídeos que você já baixou e tente de novo.";
    /// <summary>Diferença aceita entre a duração do site e a do arquivo.</summary>
    private const double Tolerance = 5;
    /// <summary>Quando o site só mostra minutos ("12min"), arredondados para cima ou para baixo.</summary>
    private const double MinuteTolerance = 60;

    private readonly string folder;
    private readonly string? course;
    private readonly List<TrackChoice> sequence = [];
    public IReadOnlyList<TrackChoice> Tracks { get; }
    /// <summary>Aulas das trilhas marcadas, na sequência final.</summary>
    public ObservableCollection<TrackLesson> Lessons { get; } = [];
    /// <summary>As aulas de <see cref="Lessons"/> que passam no filtro. Só muda o que aparece: o JSON usa sempre todas.</summary>
    public ObservableCollection<TrackLesson> Shown { get; } = [];
    private TrackMatch? situation;
    public event Action? Changed;

    /// <summary>Mostra só as aulas nessa situação. A aula resolvida depois continua à vista até o próximo filtro, para dar tempo de conferir a escolha.</summary>
    public void Filter(TrackSituation? option) { situation = option?.Match; FillShown(); }
    public void Count(IEnumerable<TrackSituation> options) { foreach (var option in options) option.Update(Lessons); }
    private void FillShown() { Shown.Clear(); foreach (var lesson in Lessons.Where(l => situation == null || l.Current == situation)) Shown.Add(lesson); }

    public CourseTracks(TrackCatalog catalog, IReadOnlyList<TrackFile> files, string folder)
    {
        this.folder = folder; course = catalog.Curso;
        Tracks = Match(catalog.Trilhas, files);
        foreach (var track in Tracks)
        {
            track.Toggled = Toggle;
            foreach (var lesson in track.Lessons) lesson.Changed = () => Changed?.Invoke();
        }
    }

    /// <summary>Trilhas para mostrar: com algum arquivo na pasta (ou todas) e com o texto da busca no nome ou nas aulas.</summary>
    public List<TrackChoice> Visible(string? search, bool all)
    {
        var words = Plain(search ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return Tracks.Where(t => t.Marcada || (all || t.HasFiles) &&
            words.All(Plain(t.Nome + " " + string.Join(' ', t.Lessons.Select(l => l.Titulo))).Contains)).ToList();
    }

    private void Toggle(TrackChoice track, bool on) { if (on) sequence.Add(track); else sequence.Remove(track); Refresh(); }

    public const string MarkAllLabel = "Marcar todos", UnmarkAllLabel = "Desmarcar todos";
    /// <summary>As trilhas mostradas que têm vídeo já estão todas marcadas.</summary>
    public static bool AllMarked(IEnumerable<TrackChoice> shown) => shown.Where(t => t.HasFiles).ToList() is { Count: > 0 } list && list.All(t => t.Marcada);
    /// <summary>Marca as que têm vídeo, na ordem do site e depois das já marcadas; se todas já estão, desmarca.</summary>
    public void ToggleAll(IEnumerable<TrackChoice> shown)
    {
        var list = shown.Where(t => t.HasFiles).ToList();
        if (AllMarked(list)) sequence.RemoveAll(list.Contains);
        else sequence.AddRange(list.Where(t => !t.Marcada));
        Refresh();
    }

    public void Move(TrackChoice track, int step)
    {
        int from = sequence.IndexOf(track), to = from + step;
        if (from < 0 || to < 0 || to >= sequence.Count) return;
        sequence.RemoveAt(from); sequence.Insert(to, track); Refresh();
    }

    private void Refresh()
    {
        foreach (var track in Tracks) { track.Posicao = sequence.IndexOf(track) + 1; track.Notify(); }
        Lessons.Clear();
        foreach (var lesson in sequence.SelectMany(t => t.Lessons)) Lessons.Add(lesson);
        FillShown();
        Changed?.Invoke();
    }

    /// <summary>"NLW #15 - HTML" e "NLW #15 - React" viram "NLW #15 - HTML + React"; sem começo comum, os nomes inteiros.</summary>
    public string SuggestedName
    {
        get
        {
            var names = sequence.Select(t => t.Nome).ToList();
            if (names.Count == 0) return "";
            // Módulos de um curso: o nome do curso, com os módulos quando são só alguns.
            if (course != null) return names.Count > 3 || Tracks.All(t => t.Marcada || !t.HasFiles) ? course : course + " - " + string.Join(" + ", names);
            if (names.Count < 2) return names[0];
            var cut = names[0].LastIndexOf(" - ", StringComparison.Ordinal) + 3;
            return cut > 2 && names.All(n => n.StartsWith(names[0][..cut], StringComparison.Ordinal))
                ? names[0][..cut] + string.Join(" + ", names.Select(n => n[cut..])) : string.Join(" + ", names);
        }
    }

    /// <summary>Por que ainda não dá para montar, ou null.</summary>
    public string? Blocker
    {
        get
        {
            if (sequence.Count == 0) return "Marque pelo menos uma trilha ou um módulo.";
            var undecided = Lessons.Count(l => l.Selected == null);
            if (undecided > 0) return undecided == 1 ? "1 vídeo em dúvida: escolha o arquivo dele na lista." : $"{undecided} vídeos em dúvida: escolha o arquivo de cada um na lista.";
            var chosen = Lessons.Where(l => l.Selected?.File != null).ToList();
            if (chosen.Count == 0) return "Nenhum vídeo do que você marcou tem arquivo.";
            var repeated = chosen.GroupBy(l => l.Selected!.File!.Path).FirstOrDefault(g => g.Count() > 1);
            return repeated == null ? null : $"O mesmo arquivo está em {repeated.Count()} vídeos: {Path.GetFileName(repeated.Key)}.";
        }
    }

    public string Message
    {
        get
        {
            if (Blocker is { } blocker) return blocker;
            int used = Lessons.Count(l => l.Selected?.File != null), missing = Lessons.Count - used;
            return $"{used} {(used == 1 ? "vídeo" : "vídeos")} em {sequence.Count} {(sequence.Count == 1 ? "trilha ou módulo" : "trilhas ou módulos")}." +
                (missing > 0 ? $" {missing} sem arquivo {(missing == 1 ? "fica" : "ficam")} de fora." : "");
        }
    }

    /// <summary>A lista na sequência escolhida, numerada de 1 a N, com a trilha como módulo e o arquivo de cada aula.</summary>
    public CourseManifest Build(string? name)
    {
        if (Blocker is { } blocker) throw new FormatException(blocker);
        var urls = new HashSet<string>(StringComparer.Ordinal);
        var lessons = Lessons.Where(l => l.Selected?.File != null).Select((l, i) =>
        {
            var file = l.Selected!.File!;
            // O site pode cortar o título com "…"; o nome do arquivo tem o texto inteiro.
            var title = IsCut(l.Titulo) ? file.Titulo : l.Titulo;
            return new Lesson(i + 1, title, urls.Add(file.Url) ? file.Url : "", l.Duracao.Length > 0 ? l.Duracao : null, l.Trilha)
            { Arquivo = LocalFiles.Relative(folder, file.Path), ArquivoLocal = file.Path };
        }).ToList();
        return CourseManifest.Validate(new CourseManifest(string.IsNullOrWhiteSpace(name) ? SuggestedName : name.Trim(), null, lessons) { PastaLocal = folder });
    }

    // ------------------------------------------------------------------ casamento

    private sealed record Result(TrackMatch Match, string Reason, List<TrackFile> Files);

    private static List<TrackChoice> Match(List<CatalogTrack> tracks, IReadOnlyList<TrackFile> files)
    {
        var keys = files.Select(f => (File: f, Key: Key(f.Titulo))).ToList();
        var lessons = tracks.SelectMany((t, n) => t.Aulas.Select(a => (Track: n, Lesson: a, Seconds: Seconds(a.Duracao), Limit: OnlyMinutes(t) ? MinuteTolerance : Tolerance,
            Files: keys.Where(k => SameTitle(a.Titulo, k.Key, k.File.Titulo)).Select(k => k.File).ToList(), Module: t.Nome))).ToList();
        var results = lessons.Select(l =>
        {
            var timed = InModule(l.Module, l.Files.Where(f => Close(l.Seconds, f.Seconds, l.Limit)).ToList());
            if (timed.Count == 1) return new Result(TrackMatch.Found, "Título e duração conferem", Prefer(timed, l.Files));
            if (timed.Count > 1) return new(TrackMatch.Doubt, "há mais de um com esse título e essa duração", Prefer(timed, l.Files));
            if (l.Files.Count == 0)
            {
                // Outro título com a duração certa: só uma sugestão.
                var same = l.Seconds > 0 && l.Limit == Tolerance ? files.Where(f => Close(l.Seconds, f.Seconds, 2)).ToList() : [];
                return new(TrackMatch.Missing, same.Count > 0 ? "Sem esse título na pasta; há arquivo com a mesma duração" : "Sem arquivo na pasta", same);
            }
            var near = InModule(l.Module, l.Files);
            if (near.All(f => l.Seconds > 0 && f.Seconds > 0)) return new(TrackMatch.Doubt, "o título confere, mas a duração é outra", Prefer(near, l.Files));
            if (near.Count > 1) return new(TrackMatch.Doubt, "há mais de um com esse título", Prefer(near, l.Files));
            return new(TrackMatch.Found, near.Count < l.Files.Count ? "O título e a pasta do módulo conferem" : "Só o título confere", Prefer(near, l.Files));
        }).ToList();
        // Um arquivo só pode ser de uma aula: o título repetido em outra trilha fica com quem tem a duração dele.
        foreach (var group in Enumerable.Range(0, results.Count).Where(i => results[i].Match == TrackMatch.Found).GroupBy(i => results[i].Files[0].Path).Where(g => g.Count() > 1).ToList())
        {
            var exact = group.Where(i => Close(lessons[i].Seconds, results[i].Files[0].Seconds, lessons[i].Limit)).ToList();
            foreach (var i in group)
                if (exact.Count != 1 || i != exact[0]) results[i] = new(TrackMatch.Doubt, "outra trilha ou outro módulo tem um vídeo com esse mesmo título", results[i].Files);
        }
        return tracks.Select((t, n) => new TrackChoice(t.Nome, Enumerable.Range(0, lessons.Count).Where(i => lessons[i].Track == n)
            .Select(i => new TrackLesson(t.Nome, lessons[i].Lesson, results[i].Match, results[i].Reason, results[i].Files, files)).ToList())).ToList();
    }

    /// <summary>Título repetido ("Introdução" em todo módulo): fica com o arquivo da subpasta que tem o nome do módulo, se houver.</summary>
    private static List<TrackFile> InModule(string module, List<TrackFile> files)
    {
        if (files.Count < 2) return files;
        var name = Key(module);
        var inside = files.Where(f => Key(f.Modulo ?? "") is { Length: >= 3 } folder && name.Length >= 3 && (folder.EndsWith(name, StringComparison.Ordinal) || name.EndsWith(folder, StringComparison.Ordinal))).ToList();
        return inside.Count > 0 ? inside : files;
    }
    private static List<TrackFile> Prefer(List<TrackFile> first, List<TrackFile> all) => [.. first, .. all.Except(first)];
    private static bool OnlyMinutes(CatalogTrack track) => track.Aulas.Select(a => Seconds(a.Duracao)).Where(s => s > 0).ToList() is { Count: > 1 } times && times.All(s => s % 60 == 0);
    private static bool Close(double site, double file, double tolerance) => site > 0 && file > 0 && Math.Abs(site - file) <= tolerance;

    private static bool IsCut(string title) => title.TrimEnd().EndsWith('…') || title.TrimEnd().EndsWith("...", StringComparison.Ordinal);

    private static bool SameTitle(string site, string fileKey, string fileTitle)
    {
        var key = Key(site);
        if (key.Length == 0 || fileKey.Length == 0) return false;
        if (key == fileKey) return true;
        // "1. Introdução" no site e "Introdução" no arquivo, ou o contrário.
        if (Key(WithoutNumber(site)) == Key(WithoutNumber(fileTitle))) return true;
        if (IsCut(site) && key.Length >= 8 && fileKey.StartsWith(key, StringComparison.Ordinal)) return true;
        // O Studio corta nomes de arquivo muito longos.
        return fileTitle.Length >= 95 && key.StartsWith(fileKey, StringComparison.Ordinal);
    }

    private static string WithoutNumber(string title)
    {
        var rest = System.Text.RegularExpressions.Regex.Replace(title, @"^\s*(?:(?:aula|lesson|lecture|clase|v[ií]deo)\s*)?\d{1,3}\s*[.:)\-–—_]\s*(?=\D)", "", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        return Key(rest).Length >= 3 ? rest : title;
    }

    /// <summary>Só letras e números, sem acentos: o nome do arquivo troca caracteres proibidos e perde pontuação.</summary>
    private static string Key(string title) => string.Concat(Plain(title).Where(char.IsLetterOrDigit));
    private static string Plain(string text) => string.Concat(text.Normalize(NormalizationForm.FormD)
        .Where(c => CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark)).ToLowerInvariant();

    internal static double Seconds(string? clock)
    {
        var parts = (clock ?? "").Trim().Split(':');
        if (parts.Length is not (2 or 3)) return 0;
        double total = 0;
        foreach (var part in parts)
        {
            if (!int.TryParse(part, NumberStyles.None, CultureInfo.InvariantCulture, out var n)) return 0;
            total = total * 60 + n;
        }
        return total;
    }
    internal static string Clock(double seconds) => TimeSpan.FromSeconds(Math.Round(seconds)).ToString(@"hh\:mm\:ss", CultureInfo.InvariantCulture);
}

/// <summary>Caminho do vídeo guardado no JSON, relativo à pasta do próprio JSON, para listas de aulas já baixadas.</summary>
public static class LocalFiles
{
    /// <summary>Null se o arquivo está fora da pasta.</summary>
    public static string? Relative(string folder, string path) =>
        LocalLibrary.IsInside(folder, path) ? Path.GetRelativePath(Path.GetFullPath(folder), Path.GetFullPath(path)).Replace('\\', '/') : null;

    private static string? Resolve(string folder, string? relative)
    {
        if (string.IsNullOrWhiteSpace(relative)) return null;
        try
        {
            var path = Path.GetFullPath(Path.Combine(folder, relative));
            return LocalLibrary.IsInside(folder, path) && ExistingVideos.IsUsable(path) ? path : null;
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or NotSupportedException or UnauthorizedAccessException) { return null; }
    }

    /// <summary>Encontra os vídeos de um JSON pela pasta em que ele está.</summary>
    internal static CourseManifest Attach(CourseManifest manifest, string folder)
    {
        var lessons = manifest.Aulas.Select(a => a with { ArquivoLocal = Resolve(folder, a.Arquivo) }).ToList();
        return lessons.All(a => a.ArquivoLocal == null) ? manifest : manifest with { Aulas = lessons, PastaLocal = Path.GetFullPath(folder) };
    }

    /// <summary>Lista pronta para gravar em <paramref name="folder"/>: aula com vídeo local leva o caminho dele e não precisa de link.</summary>
    public static CourseManifest ForExport(CourseManifest manifest, string folder, Func<Lesson, string?> locate)
    {
        var lessons = manifest.Aulas.Select(a => locate(a) is { } path ? a with { Arquivo = Relative(folder, path) } : a).ToList();
        if (lessons.FirstOrDefault(a => string.IsNullOrWhiteSpace(a.Url) && string.IsNullOrWhiteSpace(a.Arquivo)) is { } orphan)
            throw new FormatException($"O vídeo {orphan.Ordem} não tem link nem arquivo nesta pasta. Salve o JSON na pasta dos vídeos.");
        return CourseManifest.Validate(manifest with { Aulas = lessons });
    }
}
