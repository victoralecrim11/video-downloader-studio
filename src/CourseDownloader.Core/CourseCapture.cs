using System.Diagnostics;
using System.Formats.Tar;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace CourseDownloader.Core;

/// <summary>Uma etapa da captura, lida das linhas "::studio::{json}" que o course-scraper escreve com --eventos.</summary>
public sealed record CaptureEvent(string Kind, int Current = 0, int Total = 0, string Title = "", bool Ok = false, string Error = "")
{
    /// <summary>No "fim": posições das aulas que ficaram sem link.</summary>
    public IReadOnlyList<int> Missing { get; init; } = [];
    /// <summary>No "navegador": a captura usa uma aba do curso que já estava aberta, em vez de abrir outra.</summary>
    public bool ExistingTab { get; init; }
    /// <summary>No "navegador": outra captura está em andamento e esta abriu uma janela própria no mesmo navegador.</summary>
    public bool NewWindow { get; init; }
    /// <summary>No "fim": quando o primeiro link expira (ISO 8601), se o link informa.</summary>
    public DateTimeOffset? Expires { get; init; }
    /// <summary>No "fim" da detecção: vídeos que vão na melhor qualidade porque o site não oferece a escolhida.</summary>
    public int BestOnly { get; init; }
    /// <summary>No "midias": todos os vídeos vistos até agora, na ordem em que apareceram.</summary>
    public IReadOnlyList<MediaItem> Items { get; init; } = [];
    /// <summary>No "modulo": quantos módulos a página lida mostra. Na "lista": quantos o curso tem.</summary>
    public int Modules { get; init; }
    /// <summary>Na "lista": os módulos do curso, na ordem. Vazio quando a página não informa os módulos.</summary>
    public IReadOnlyList<CourseModule> CourseModules { get; init; } = [];
    /// <summary>No "erro": o rastro interno, só para o registro. A janela mostra <see cref="Error"/>.</summary>
    public string Detail { get; init; } = "";
    /// <summary>Na "pausa" e no "interrompido": por que o site deixou de entregar os vídeos (limite, login, recusa, rede, navegador ou pagina).</summary>
    public string Reason { get; init; } = "";
    /// <summary>O código HTTP da recusa, se houve um.</summary>
    public int Code { get; init; }
    /// <summary>O que a própria página mostrou, como "Não foi possível carregar o vídeo".</summary>
    public string PageMessage { get; init; } = "";
    /// <summary>Na "pausa": em quantos segundos o capturador tenta de novo.</summary>
    public int Seconds { get; init; }
    /// <summary>Vídeos do curso que ainda não foram lidos ou ficaram sem link.</summary>
    public int Left { get; init; }
    public string Text => Kind switch
    {
        "erro" => Error,
        "detectando" => MediaDetection.PlayHint,
        "lendo" => MediaDetection.ReadingModules,
        "midias" => MediaDetection.Found(Items.Count),
        "pronto" => MediaDetection.Ready(Current, Total),
        "parado" => MediaDetection.Stopped(Current),
        "pausa" => "Detecção em pausa.",
        "retomada" => $"Continuando de onde parou: {(Left == 1 ? "falta 1 vídeo" : $"faltam {Left} vídeos")}.",
        "semvideo" => $"{Current} vídeos seguidos sem link.",
        "fechado" => "O navegador foi fechado. Você ainda pode adicionar os vídeos da lista.",
        "login" => "Procurando os vídeos do curso. Se a plataforma pedir login, entre na janela do navegador.",
        "espera" => $"A plataforma pediu {Title}: resolva na janela do navegador. A leitura continua sozinha.",
        "permissao" => $"Procurando seu login no {Title} já aberto. Se ele perguntar \"Permitir a depuração remota?\" (Allow remote debugging?), clique em Permitir (Allow).",
        "navegador" => Ok ? $"Usando o {Title} que já estava aberto, " + (ExistingTab ? "na sua aba do curso. Não use nem feche essa aba até o fim; depois ela volta para a página em que estava. Outras duas abas abrem em segundo plano para acelerar e fecham sozinhas."
                : NewWindow ? "numa janela nova, porque há outra captura em andamento. Não feche essa janela até o fim. Outras duas abas abrem em segundo plano para acelerar e fecham sozinhas."
                : "numa aba nova, porque não havia aba da plataforma aberta. Não feche essa aba até o fim. Outras duas abrem em segundo plano para acelerar e fecham sozinhas.")
            : $"Não deu para usar o navegador já aberto: {Error}. Abrindo uma janela própria.",
        "modulo" when Modules > 1 => $"{Modules} módulos encontrados, com {Total} vídeos.",
        "modulo" when Title.Length == 0 => $"{Total} vídeos encontrados.",
        "modulo" => $"Módulo {Current}: {Title} ({Total} vídeos).",
        "trilhas" => Total == 1 ? "Lendo os vídeos..." : $"Lendo os vídeos de {Total} cursos ou trilhas...",
        "trilha" => $"[{Current}/{Total}] {Title}: " + (Ok ? "vídeos lidos" + (Error.Length > 0 ? " (" + Error + ")" : "") : Error),
        "lista" when Modules > 1 => $"{Total} vídeos em {Modules} módulos encontrados em {Title}.",
        "lista" => $"{Total} vídeos encontrados em {Title}.",
        "inicio" => $"Capturando {Total} vídeos...",
        "aula" => $"[{Current}/{Total}] {Title}: " + (Ok ? "link capturado" : "sem link (" + Error + ")"),
        "fim" => $"{Current} de {Total} vídeos com link.",
        _ => Kind
    };
}

/// <param name="NumberModules">Prefixa cada módulo com a posição dele no curso ("01 - Fundamentos").</param>
/// <param name="ListOnly">Só lê a lista de aulas e módulos, sem abrir as aulas nem capturar links.</param>
/// <param name="Catalog">Lê só os nomes das trilhas de um catálogo e das aulas delas, mesmo bloqueadas.</param>
/// <param name="Filter">Com <paramref name="Catalog"/>, só as trilhas com estas palavras no nome.</param>
/// <param name="Detect">Lista os vídeos que a página pedir enquanto você a usa, sem procurar aulas. Ver <see cref="MediaDetection"/>.</param>
/// <param name="Automatic">Com <paramref name="Detect"/>, abre as aulas da página uma por uma, sem esperar o seu play.</param>
/// <param name="UseOpenBrowser">Tenta antes o Chrome ou o Edge já aberto e logado; sem ele, abre a janela com o perfil próprio.</param>
public sealed record CaptureOptions(string Url, string Browser = "chrome", bool NumberModules = true, bool UseOpenBrowser = true, bool ListOnly = false,
    bool Catalog = false, string Filter = "", bool Detect = false, bool Automatic = false);

public sealed record CaptureResult(CourseManifest Manifest, int Captured, int Total, IReadOnlyList<int> Missing, DateTimeOffset? Expires)
{
    /// <summary>Só a lista de aulas e módulos foi lida: as aulas não têm link e servem para preencher os módulos da tabela.</summary>
    public bool ListOnly { get; init; }
    /// <summary>A captura foi parada no meio: só as aulas que já tinham link. Entram na tabela se a pessoa pedir.</summary>
    public bool Stopped { get; init; }
    /// <summary>Botão que aparece na janela de captura depois de parar.</summary>
    public string AddLabel => Captured == 1 ? "Adicionar 1 vídeo à tabela" : $"Adicionar {Captured} vídeos à tabela";
    public string StoppedMessage => $"Parada com {Captured} de {Total} vídeos. Capturar de novo recomeça do início.";
    /// <summary>Ver <see cref="CaptureEvent.BestOnly"/>.</summary>
    public int BestOnly { get; init; }
    /// <summary>Detecção: numerar os módulos ao juntar os vídeos à tabela, que pode já ter outros.</summary>
    public bool NumberModules { get; init; }
    /// <summary>Detecção: nomes dos módulos do curso, na ordem, para numerar cada um pela posição dele no curso.</summary>
    public IReadOnlyList<string> CourseModules { get; init; } = [];

    /// <summary>Frase para depois de preencher a tabela com os módulos lidos do site.</summary>
    public string ModulesSummary(IReadOnlyList<Lesson> filled, int matched)
    {
        var modules = filled.Select(a => a.Modulo?.Trim()).Where(m => !string.IsNullOrEmpty(m)).Distinct().Count();
        if (matched == 0) return Manifest.Aulas.All(a => string.IsNullOrWhiteSpace(a.Modulo))
            ? $"O site mostrou {Manifest.Aulas.Count} vídeos de {Manifest.Curso}, mas sem divisão em módulos. A tabela não mudou."
            : $"Nenhum vídeo da tabela tem o mesmo título dos vídeos de {Manifest.Curso}. Confira se é o mesmo curso; a tabela não mudou.";
        return $"Módulo preenchido em {matched} de {filled.Count} vídeos ({modules} {(modules == 1 ? "módulo" : "módulos")}). Nenhum vídeo foi baixado nem movido.";
    }

    public string Summary
    {
        get
        {
            var text = (Stopped ? "Captura parada antes do fim: " : "") + $"{Captured} de {Total} vídeos capturados de {Manifest.Curso}.";
            var modules = Manifest.Aulas.Select(a => a.Modulo).Where(n => !string.IsNullOrWhiteSpace(n)).Distinct().Count();
            text += modules > 1 ? $" {modules} módulos reconhecidos." : " O site não mostrou divisão em módulos.";
            if (Missing.Count > 0) text += " Sem link: " + string.Join(", ", Missing.Select(n => n.ToString("D3"))) + ".";
            if (Expires is { } expires) text += $" Os links expiram às {expires.ToLocalTime():HH:mm} de {expires.ToLocalTime():dd/MM}; baixe antes disso.";
            return text;
        }
    }
}

/// <summary>
/// "Capturar vídeos pelo navegador": roda o tools/course-scraper (Node + playwright-core, navegador selecionado)
/// e devolve as aulas no formato do Studio. O Studio não embute o scraper nem o playwright-core: na primeira vez
/// baixa os arquivos do scraper da tag desta versão no GitHub (ou da main, em builds de desenvolvimento) e o
/// playwright-core do registro do npm, conferindo o SHA-512 do package-lock. Precisa do Node.js instalado.
/// </summary>
public static class CourseCapture
{
    public const string Repository = "victoralecrim11/video-downloader-studio";
    public const string EventPrefix = "::studio::";
    /// <summary>Pasta local com o scraper (ex.: um clone do repositório); pula o download dos arquivos.</summary>
    public const string DirectoryOverride = "COURSE_STUDIO_SCRAPER_DIR";
    /// <summary>Tag ou branch de onde baixar o scraper, no lugar da tag desta versão.</summary>
    public const string RefOverride = "COURSE_STUDIO_SCRAPER_REF";
    public const string NodeDownloadUrl = "https://nodejs.org/pt/download";
    public static readonly string[] Files = ["course-scraper.js", "lesson_list.js", "package.json", "package-lock.json"];
    public static readonly string[] Browsers = ["chrome", "msedge", "firefox", "opera", "brave", "vivaldi", "chromium"];
    public static readonly string[] BrowserLabels = ["Google Chrome", "Microsoft Edge", "Mozilla Firefox", "Opera", "Brave", "Vivaldi", "Chromium"];
    public static bool SupportsOpenBrowser(string browser) => browser is "chrome" or "msedge";
    public static string BrowserHint(string browser) => browser == "firefox"
        ? "Capturar abre o Firefox do Playwright em um perfil próprio do Studio, separado do seu Firefox instalado. Na primeira captura, o navegador pode ser baixado e pedir login. O perfil fica salvo para as próximas capturas."
        : SupportsOpenBrowser(browser) ? "" : "Este navegador usa um perfil separado do Studio. Instale o navegador no sistema e faça login na primeira captura.";
    public const int MinimumNodeMajor = 20;
    public const string NumberModulesLabel = "Numerar os módulos (01 - , 02 - ...)";
    public const string NumberModulesTip = "Ex.: \"01 - Fundamentos de Microsserviços\", \"02 - Comunicação entre microsserviços\". Assim os módulos ficam na ordem do curso, na tabela e nas pastas. Para baixar em subpastas, marque a opção na Biblioteca.";
    public const string ListOnlyLabel = "Só buscar os módulos dos vídeos que já estão na tabela";
    public const string ListOnlyTip = "Lê a lista do curso e preenche a coluna Módulo do vídeo. Não captura links, não baixa e não move nada. Serve para um curso que você já baixou.";
    public const string OpenBrowserLabel = "Usar o Chrome ou o Edge já aberto, com o meu login";
    public const string OpenBrowserTip = "O Studio procura um Chrome ou Edge aberto com a depuração remota ativada e captura na aba do curso que já estiver aberta (sem nenhuma, abre uma nova), sem novo login. O navegador pede sua permissão a cada captura. Capturas em janelas diferentes do Studio rodam ao mesmo tempo, cada uma na sua aba. Se não encontrar, abre a janela própria do Studio.";
    public const string OpenBrowserSetup = "Ative uma vez: cole este endereço na barra do navegador e marque \"Allow remote debugging for this browser instance\". Permita só capturas que você iniciou.";
    /// <summary>Página do navegador onde se ativa a depuração remota (ele não deixa outro programa abri-la).</summary>
    public static string OpenBrowserSetupUrl(string browser) => SupportsOpenBrowser(browser) ? (browser == "msedge" ? "edge" : "chrome") + "://inspect/#remote-debugging" : "";
    public static string RootPath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "CourseDownloaderStudio", "course-scraper");

    public static bool IsValidUrl(string? text, out Uri? uri)
    {
        uri = null;
        if (!Uri.TryCreate(text?.Trim(), UriKind.Absolute, out var parsed) || parsed.Scheme is not ("http" or "https") ||
            parsed.UserInfo.Length != 0 || parsed.Host.Length == 0) return false;
        uri = parsed;
        return true;
    }

    /// <summary>Argumentos do scraper: sempre com janela e --login (espera o login se a sessão não estiver aberta).</summary>
    public static List<string> Arguments(string script, CaptureOptions options, string output)
    {
        var browser = Browsers.Contains(options.Browser) ? options.Browser : "chrome";
        var args = new List<string> { script, options.Url.Trim(), "--login", "--eventos", "--parar-pela-entrada", "--saida", output, "--navegador", browser };
        if (options.UseOpenBrowser && SupportsOpenBrowser(browser)) args.Add("--navegador-aberto");
        if (options.Detect) args.AddRange(options.Automatic ? ["--detectar", "--automatico"] : ["--detectar", "--curso=" + MediaDetection.CourseName(options.Url)]); // no automático, o nome é o do curso
        else if (options.Catalog)
        {
            args.Add("--catalogo");
            if (!string.IsNullOrWhiteSpace(options.Filter)) args.Add("--filtro=" + options.Filter.Trim()); // com "=", um texto que começa com "-" não vira opção
        }
        else if (options.ListOnly) args.Add("--somente-lista");
        return args;
    }

    public static CaptureEvent? ParseEvent(string? line)
    {
        if (line == null || !line.StartsWith(EventPrefix, StringComparison.Ordinal)) return null;
        try
        {
            using var json = JsonDocument.Parse(line[EventPrefix.Length..]);
            var root = json.RootElement;
            string Str(string name) => root.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";
            int Int(string name) => root.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out var n) ? n : 0;
            var kind = Str("tipo");
            return kind switch
            {
                "login" => new(kind),
                "espera" => new(kind, Title: Str("nome")),
                "permissao" => new(kind, Title: Str("nome")),
                "navegador" => new(kind, Title: Str("nome"), Ok: root.TryGetProperty("aberto", out var open) && open.ValueKind == JsonValueKind.True, Error: Str("motivo")) {
                    ExistingTab = root.TryGetProperty("abaExistente", out var tab) && tab.ValueKind == JsonValueKind.True,
                    NewWindow = root.TryGetProperty("janelaNova", out var window) && window.ValueKind == JsonValueKind.True },
                "modulo" => new(kind, Int("pagina"), Int("aulas"), Str("nome")) { Modules = Int("modulos") },
                "trilhas" => new(kind, Total: Int("total")),
                "trilha" => new(kind, Int("atual"), Int("total"), Str("nome"), Int("aulas") > 0, Str("erro")),
                "lista" => new(kind, Total: Int("aulas"), Title: Str("curso")) { Modules = Int("modulos"),
                    CourseModules = root.TryGetProperty("detalhe", out var modules) && modules.ValueKind == JsonValueKind.Array
                        ? modules.EnumerateArray().Select(CourseModule.Parse).OfType<CourseModule>().ToList() : [] },
                "inicio" => new(kind, Total: Int("total")),
                "aula" => new(kind, Int("atual"), Int("total"), Str("titulo"),
                    root.TryGetProperty("ok", out var ok) && ok.ValueKind == JsonValueKind.True, Str("erro")),
                "fim" => new(kind, Int("ok"), Int("total")) {
                    BestOnly = Int("melhorQualidade"),
                    Missing = root.TryGetProperty("semLink", out var gaps) && gaps.ValueKind == JsonValueKind.Array
                        ? gaps.EnumerateArray().Where(g => g.ValueKind == JsonValueKind.Number && g.TryGetInt32(out _)).Select(g => g.GetInt32()).ToList() : [],
                    Expires = DateTimeOffset.TryParse(Str("expira"), System.Globalization.CultureInfo.InvariantCulture,
                        System.Globalization.DateTimeStyles.AssumeUniversal, out var at) ? at : null },
                "pronto" => new(kind, Int("ok"), Int("total")) { Left = Int("faltam") },
                "parado" => new(kind, Int("ok")) { Left = Int("faltam") },
                "pausa" or "interrompido" => new(kind, Int("ok")) { Reason = Str("motivo"), Code = Int("codigo"), PageMessage = Str("mensagem"), Seconds = Int("segundos"), Left = Int("faltam") },
                "retomada" => new(kind) { Left = Int("faltam") },
                "semvideo" => new(kind, Int("seguidos")),
                "erro" => new(kind, Error: Str("motivo")) { Detail = Str("detalhe") },
                "detectando" or "lendo" or "fechado" => new(kind),
                "midias" => new(kind) { Items = root.TryGetProperty("itens", out var items) && items.ValueKind == JsonValueKind.Array
                    ? items.EnumerateArray().Select(MediaItem.Parse).OfType<MediaItem>().ToList() : [] },
                _ => null
            };
        }
        catch (JsonException) { return null; }
    }

    // ------------------------------------------------------------------ Node.js

    public static string? FindNode() => NodeCandidates().FirstOrDefault();

    private static IEnumerable<string> NodeCandidates()
    {
        var name = OperatingSystem.IsWindows() ? "node.exe" : "node";
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var path = Environment.GetEnvironmentVariable("PATH") ?? "";
        var paths = new List<string>();
        foreach (var directory in path.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            var dir = directory.Trim('"');
            if (Path.IsPathFullyQualified(dir)) paths.Add(Path.Combine(dir, name));
        }
        if (OperatingSystem.IsWindows())
        {
            foreach (var root in new[] { Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs") })
                if (Path.IsPathFullyQualified(root)) paths.Add(Path.Combine(root, "nodejs", name));
        }
        else
        {
            paths.AddRange(NvmNodeCandidates(home, Environment.GetEnvironmentVariable("NVM_BIN"),
                Environment.GetEnvironmentVariable("NVM_DIR"), Environment.GetEnvironmentVariable("XDG_CONFIG_HOME")));
            paths.Add("/usr/bin/node");
            paths.Add("/usr/local/bin/node");
            if (Path.IsPathFullyQualified(home)) paths.Add(Path.Combine(home, ".local", "bin", name));
        }
        return paths.Where(File.Exists).Distinct(OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
    }

    // Desktop launchers on Linux/macOS usually do not source .bashrc or nvm.sh.
    // Reuse the active NVM binary when present, otherwise discover installed versions
    // numerically (v26 before v9), without running shell init or installing anything.
    internal static IEnumerable<string> NvmNodeCandidates(string home, string? nvmBin, string? nvmDir, string? xdgConfig)
    {
        if (!string.IsNullOrWhiteSpace(nvmBin) && Path.IsPathFullyQualified(nvmBin))
            yield return Path.Combine(nvmBin, "node");

        var roots = new List<string>();
        if (!string.IsNullOrWhiteSpace(nvmDir) && Path.IsPathFullyQualified(nvmDir)) roots.Add(nvmDir);
        if (!string.IsNullOrWhiteSpace(xdgConfig) && Path.IsPathFullyQualified(xdgConfig)) roots.Add(Path.Combine(xdgConfig, "nvm"));
        if (Path.IsPathFullyQualified(home))
        {
            roots.Add(Path.Combine(home, ".nvm"));
            roots.Add(Path.Combine(home, ".config", "nvm"));
        }
        foreach (var root in roots.Distinct(StringComparer.Ordinal))
        {
            string[] directories;
            try { directories = Directory.GetDirectories(Path.Combine(root, "versions", "node")); }
            catch (IOException) { continue; }
            catch (UnauthorizedAccessException) { continue; }
            foreach (var item in directories
                .Select(dir => (Dir: dir, Name: Path.GetFileName(dir)))
                .Where(item => item.Name.StartsWith('v') && Version.TryParse(item.Name[1..], out _))
                .OrderByDescending(item => Version.Parse(item.Name[1..])))
                yield return Path.Combine(item.Dir, "bin", "node");
        }
    }

    public static Version? ParseNodeVersion(string? text)
    {
        var value = (text ?? "").Trim().TrimStart('v');
        var dash = value.IndexOf('-');
        if (dash > 0) value = value[..dash];
        return Version.TryParse(value, out var version) ? version : null;
    }

    private static async Task<Version?> NodeVersionAsync(string node, CancellationToken token)
    {
        var info = new ProcessStartInfo(node, "--version") { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true };
        using var process = Process.Start(info) ?? throw new IOException("Node.js não iniciou.");
        var output = process.StandardOutput.ReadToEndAsync(token);
        var error = process.StandardError.ReadToEndAsync(token);
        await Task.WhenAll(output, error);
        await process.WaitForExitAsync(token);
        return process.ExitCode == 0 ? ParseNodeVersion(await output) : null;
    }

    internal static async Task<string> FindSupportedNodeAsync(IEnumerable<string> candidates, CancellationToken token)
    {
        Version? newest = null;
        foreach (var candidate in candidates)
        {
            token.ThrowIfCancellationRequested();
            Version? version;
            try { version = await NodeVersionAsync(candidate, token); }
            catch (System.ComponentModel.Win32Exception) { continue; }
            catch (IOException) { continue; }
            catch (UnauthorizedAccessException) { continue; }
            if (version == null) continue;
            if (version.Major >= MinimumNodeMajor) return candidate;
            if (newest == null || version > newest) newest = version;
        }
        throw new NodeMissingException(newest);
    }

    // ------------------------------------------------------------------ preparo do scraper

    /// <summary>Garante o scraper e o playwright-core numa pasta local e devolve a pasta.</summary>
    public static async Task<string> PrepareAsync(Version appVersion, IProgress<string> progress, CancellationToken token)
    {
        // Capturas em janelas diferentes: uma prepara a pasta, a outra espera e a encontra pronta.
        await Preparing.WaitAsync(token);
        try { return await PrepareFolderAsync(appVersion, progress, token); }
        finally { Preparing.Release(); }
    }
    private static readonly SemaphoreSlim Preparing = new(1, 1);

    private static async Task<string> PrepareFolderAsync(Version appVersion, IProgress<string> progress, CancellationToken token)
    {
        using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(5) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("VideoDownloaderStudio/1.0");
        var local = Environment.GetEnvironmentVariable(DirectoryOverride);
        var folder = !string.IsNullOrWhiteSpace(local) ? Path.GetFullPath(local) : await FetchScraperAsync(http, appVersion, progress, token);
        foreach (var file in Files)
            if (!File.Exists(Path.Combine(folder, file))) throw new IOException($"Arquivo do scraper ausente: {Path.Combine(folder, file)}");
        await EnsurePackagesAsync(http, folder, progress, token);
        return folder;
    }

    public static IReadOnlyList<string> SourceRefs(Version appVersion)
    {
        var custom = Environment.GetEnvironmentVariable(RefOverride);
        if (!string.IsNullOrWhiteSpace(custom)) return [custom.Trim()];
        return ["v" + new Version(appVersion.Major, appVersion.Minor, Math.Max(0, appVersion.Build)), "main"];
    }

    internal static string RawUrl(string gitRef, string file) =>
        $"https://raw.githubusercontent.com/{Repository}/{string.Join('/', gitRef.Split('/').Select(Uri.EscapeDataString))}/tools/course-scraper/{file}";

    private static string SafeRef(string gitRef) => string.Concat(gitRef.Select(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '-' or '_' ? c : '_'));

    private static async Task<string> FetchScraperAsync(HttpClient http, Version appVersion, IProgress<string> progress, CancellationToken token)
    {
        Exception? last = null;
        foreach (var gitRef in SourceRefs(appVersion))
        {
            var folder = Path.Combine(RootPath, SafeRef(gitRef));
            // Tags não mudam: o que já foi baixado vale. Branches (main) são baixadas de novo a cada captura.
            var isTag = gitRef.StartsWith('v') && Version.TryParse(gitRef[1..], out _);
            if (isTag && Files.All(f => File.Exists(Path.Combine(folder, f)))) return folder;
            progress.Report($"Baixando o capturador de cursos ({gitRef})...");
            var temp = folder + ".tmp-" + Guid.NewGuid().ToString("N")[..8];
            try
            {
                Directory.CreateDirectory(temp);
                var missing = false;
                foreach (var file in Files)
                {
                    using var response = await http.GetAsync(RawUrl(gitRef, file), token);
                    if (response.StatusCode == System.Net.HttpStatusCode.NotFound) { missing = true; break; }
                    response.EnsureSuccessStatusCode();
                    await File.WriteAllBytesAsync(Path.Combine(temp, file), await response.Content.ReadAsByteArrayAsync(token), token);
                }
                if (missing) continue; // esta versão não tem o scraper (tag antiga ou build de desenvolvimento)
                Directory.CreateDirectory(folder);
                foreach (var file in Files) File.Move(Path.Combine(temp, file), Path.Combine(folder, file), overwrite: true);
                return folder;
            }
            catch (Exception ex) when (ex is HttpRequestException or IOException or TaskCanceledException && !token.IsCancellationRequested)
            {
                last = ex;
                if (Files.All(f => File.Exists(Path.Combine(folder, f)))) { progress.Report("Sem acesso ao GitHub; usando o capturador já baixado."); return folder; }
            }
            finally { try { Directory.Delete(temp, true); } catch (IOException) { } catch (UnauthorizedAccessException) { } }
        }
        throw new IOException("Não foi possível baixar o capturador de cursos do GitHub" + (last == null ? "." : ": " + last.Message), last);
    }

    /// <summary>Pacotes do package-lock (só registry.npmjs.org, com SHA-512), como faria "npm ci", sem precisar do npm.</summary>
    internal static List<(string Name, string Version, Uri Tarball, byte[] Sha512)> LockedPackages(string lockJson)
    {
        using var json = JsonDocument.Parse(lockJson);
        var list = new List<(string, string, Uri, byte[])>();
        if (!json.RootElement.TryGetProperty("packages", out var packages)) return list;
        foreach (var entry in packages.EnumerateObject())
        {
            if (!entry.Name.StartsWith("node_modules/", StringComparison.Ordinal)) continue;
            var name = entry.Name["node_modules/".Length..];
            if (name.Contains("node_modules", StringComparison.Ordinal) || name.Split('/').Any(p => p is "" or "." or ".."))
                throw new FormatException("package-lock com pacote aninhado ou inválido: " + entry.Name);
            if (entry.Value.TryGetProperty("dev", out var dev) && dev.ValueKind == JsonValueKind.True) continue;
            var resolved = entry.Value.GetProperty("resolved").GetString() ?? "";
            var integrity = entry.Value.GetProperty("integrity").GetString() ?? "";
            if (!Uri.TryCreate(resolved, UriKind.Absolute, out var tarball) || tarball.Scheme != "https" || tarball.Host != "registry.npmjs.org" ||
                !integrity.StartsWith("sha512-", StringComparison.Ordinal))
                throw new FormatException("Pacote fora do registro do npm ou sem SHA-512: " + name);
            list.Add((name, entry.Value.GetProperty("version").GetString() ?? "", tarball, Convert.FromBase64String(integrity["sha512-".Length..])));
        }
        return list;
    }

    private static async Task EnsurePackagesAsync(HttpClient http, string folder, IProgress<string> progress, CancellationToken token)
    {
        var lockText = await File.ReadAllTextAsync(Path.Combine(folder, "package-lock.json"), token);
        var lockHash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(lockText)));
        var modules = Path.Combine(folder, "node_modules");
        var marker = Path.Combine(modules, ".studio-lock");
        if (File.Exists(marker) && (await File.ReadAllTextAsync(marker, token)).Trim() == lockHash) return;
        foreach (var (name, version, tarball, sha512) in LockedPackages(lockText))
        {
            progress.Report($"Baixando {name} {version} (npm)...");
            var bytes = await http.GetByteArrayAsync(tarball, token);
            if (!CryptographicOperations.FixedTimeEquals(SHA512.HashData(bytes), sha512))
                throw new IOException($"SHA-512 de {name} não confere com o package-lock. Nada foi instalado.");
            var target = Path.Combine(modules, name.Replace('/', Path.DirectorySeparatorChar));
            if (Directory.Exists(target)) Directory.Delete(target, true);
            ExtractPackage(bytes, target);
        }
        await File.WriteAllTextAsync(marker, lockHash, token);
    }

    internal static void ExtractPackage(byte[] tgz, string target)
    {
        var full = Path.GetFullPath(target) + Path.DirectorySeparatorChar;
        using var gzip = new GZipStream(new MemoryStream(tgz), CompressionMode.Decompress);
        using var reader = new TarReader(gzip);
        while (reader.GetNextEntry() is { } entry)
        {
            if (entry.EntryType is not (TarEntryType.RegularFile or TarEntryType.V7RegularFile)) continue;
            var parts = entry.Name.Replace('\\', '/').Split('/', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 2) continue; // tudo fica em package/...
            var path = Path.GetFullPath(Path.Combine(full, Path.Combine(parts[1..])));
            if (!path.StartsWith(full, StringComparison.Ordinal) || parts.Any(p => p == "..")) throw new IOException("Caminho inválido no pacote: " + entry.Name);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            entry.ExtractToFile(path, overwrite: true);
        }
    }

    // ------------------------------------------------------------------ captura

    /// <summary>Ao parar pelo <paramref name="token"/>, devolve as aulas que já tinham link (<see cref="CaptureResult.Stopped"/>) ou, sem nenhuma, cancela.</summary>
    /// <param name="commands">Com <see cref="CaptureOptions.Detect"/>: as linhas para o capturador (<see cref="DetectionRun.Commands"/>). A última é a escolha dos vídeos.</param>
    public static async Task<CaptureResult> RunAsync(CaptureOptions options, Version appVersion, bool removeDuplicateUrls,
        IProgress<string> log, IProgress<CaptureEvent> events, CancellationToken token, System.Threading.Channels.ChannelReader<string>? commands = null)
    {
        if (!IsValidUrl(options.Url, out _)) throw new FormatException("Cole o endereço (https://...) do curso ou de um vídeo.");
        var node = await FindSupportedNodeAsync(NodeCandidates(), token);
        var folder = await PrepareAsync(appVersion, log, token);
        var captures = Path.Combine(RootPath, "capturas");
        Directory.CreateDirectory(captures);
        var output = StartOutput(captures);
        var info = new ProcessStartInfo(node) { WorkingDirectory = folder, UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true,
            RedirectStandardOutput = true, RedirectStandardError = true, StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8 };
        foreach (var arg in Arguments(Path.Combine(folder, "course-scraper.js"), options, output)) info.ArgumentList.Add(arg);
        CaptureEvent? finished = null, failure = null;
        var tail = new Queue<string>();
        void OnLine(string? line)
        {
            if (string.IsNullOrWhiteSpace(line)) return;
            if (ParseEvent(line) is { } e) { if (e.Kind == "erro") { failure = e; return; } if (e.Kind == "fim") finished = e; events.Report(e); return; }
            if (line.StartsWith(EventPrefix, StringComparison.Ordinal)) return;
            lock (tail) { tail.Enqueue(line); if (tail.Count > 8) tail.Dequeue(); }
            log.Report(line);
        }
        try
        {
            log.Report("Abrindo o navegador...");
            using var process = new Process { StartInfo = info };
            process.OutputDataReceived += (_, e) => OnLine(e.Data);
            process.ErrorDataReceived += (_, e) => OnLine(e.Data);
            process.Start();
            process.BeginOutputReadLine();
            process.BeginErrorReadLine();
            if (commands != null) _ = SendAsync(process, commands, token);
            try { await process.WaitForExitAsync(token); }
            catch (OperationCanceledException)
            {
                await StopAsync(process);
                if (!File.Exists(output)) throw;
            }
            process.WaitForExit(); // termina de ler a saída
            var stopped = token.IsCancellationRequested;
            if (!File.Exists(output) || process.ExitCode != 0 && !stopped)
            {
                string[] lines; lock (tail) lines = tail.ToArray();
                SaveFailure(Path.Combine(RootPath, "ultima-falha.txt"), appVersion, process.ExitCode, failure, lines);
                throw new IOException(process.ExitCode switch
                {
                    3 when options.Automatic => MediaDetection.NoList,
                    4 when options.Automatic => "Nenhum vídeo para adicionar: as páginas não mostraram vídeo (sem acesso, protegido por DRM ou player não reconhecido). Tente a captura manual.",
                    4 when options.Detect => "Nenhum dos vídeos marcados pode ser baixado.",
                    5 when options.Detect => "O navegador foi fechado antes de aparecer um vídeo.",
                    3 when options.Catalog => "Não encontrei a lista de vídeos nesta página. Use o endereço da página do curso que mostra os módulos e os vídeos. Se o site só mostra a lista depois do login, entre na janela do navegador que abre durante a leitura. Se usou o filtro, confira o nome.",
                    3 => "A lista de vídeos não apareceu. Use o endereço da página do curso (a que mostra os módulos) ou de um vídeo com a lista visível.",
                    4 => "Nenhum vídeo teve link capturado (sem acesso, vídeo protegido por DRM ou player não reconhecido).",
                    _ => FailureMessage(process.ExitCode, failure, lines)
                });
            }
            var imported = JsonSerializer.Deserialize<CourseManifest>(await File.ReadAllTextAsync(output, CancellationToken.None),
                new JsonSerializerOptions { PropertyNameCaseInsensitive = true }) ?? throw new FormatException("JSON vazio.");
            var manifest = options.ListOnly || options.Catalog ? CourseManifest.Validate(imported, allowMissingUrls: true)
                : CourseManifest.PreserveMetadata(imported, null, null, removeDuplicateUrls: removeDuplicateUrls);
            if (options.NumberModules && !options.Catalog && !options.Detect) manifest = manifest with { Aulas = CourseManifest.NumberModules(manifest.Aulas) };
            var total = finished?.Total ?? manifest.Aulas.Count;
            return new(manifest, manifest.Aulas.Count, total, finished?.Missing ?? [], finished?.Expires) { Stopped = stopped && !options.ListOnly, ListOnly = options.ListOnly || options.Catalog, BestOnly = finished?.BestOnly ?? 0 };
        }
        finally { FinishOutput(output); } // o JSON tem cookies e links com token: o Studio guarda só o que importou
    }

    /// <summary>O motivo para a janela, sempre em português. O rastro interno fica só no registro (<see cref="SaveFailure"/>).</summary>
    internal static string FailureMessage(int exitCode, CaptureEvent? failure, IReadOnlyList<string> lines)
    {
        if (!string.IsNullOrWhiteSpace(failure?.Error)) return "A captura falhou. " + failure.Error;
        // Sem motivo informado (o processo caiu antes): a última linha só serve se for uma explicação, não um rastro.
        var trace = lines.Any(l => l.TrimStart().StartsWith("at ", StringComparison.Ordinal) || l.StartsWith("Node.js v", StringComparison.Ordinal));
        return "A captura falhou (código " + exitCode + ")." + (trace || lines.Count == 0 ? " Tente de novo." : " " + lines[^1]);
    }

    /// <summary>Guarda só a última falha, com o rastro, para o diagnóstico.</summary>
    internal static void SaveFailure(string path, Version version, int exitCode, CaptureEvent? failure, IReadOnlyList<string> lines)
    {
        var detail = string.IsNullOrWhiteSpace(failure?.Detail) ? string.Join(Environment.NewLine, lines) : failure.Detail;
        // Endereços podem ter token: fica só o site.
        detail = System.Text.RegularExpressions.Regex.Replace(detail, @"\b((?:https?|wss?)://[^\s/""'?#]+)[^\s""']*", "$1");
        try { File.WriteAllText(path, $"Studio {version}, código {exitCode}{Environment.NewLine}{failure?.Error}{Environment.NewLine}{Environment.NewLine}{detail}{Environment.NewLine}"); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { } // o registro não pode esconder o motivo
    }

    /// <summary>Repassa as linhas ao capturador. Parar só encerra a procura: ele guarda os links e continua esperando.</summary>
    private static async Task SendAsync(Process process, System.Threading.Channels.ChannelReader<string> commands, CancellationToken token)
    {
        try
        {
            await foreach (var line in commands.ReadAllAsync(token)) { await process.StandardInput.WriteLineAsync(line.AsMemory(), token); await process.StandardInput.FlushAsync(token); }
        }
        catch (Exception ex) when (ex is OperationCanceledException or IOException or InvalidOperationException) { } // parado ou já terminou: quem espera o processo avisa
    }

    // Arquivos das capturas em andamento, uma por janela do Studio.
    private static readonly HashSet<string> Outputs = [];
    /// <summary>Reserva o arquivo desta captura e apaga as sobras (com cookies) das interrompidas, sem tocar nas que outra janela está fazendo.</summary>
    internal static string StartOutput(string folder)
    {
        lock (Outputs)
        {
            foreach (var old in Directory.EnumerateFiles(folder, "*.json")) if (!Outputs.Contains(old)) TryDelete(old);
            var output = Path.Combine(folder, Guid.NewGuid().ToString("N") + ".json");
            Outputs.Add(output);
            return output;
        }
    }
    internal static void FinishOutput(string output)
    {
        TryDelete(output);
        lock (Outputs) Outputs.Remove(output);
    }

    /// <summary>Fecha a entrada do scraper, que então fecha a aba da captura e sai; se ele não sair em 5 s, encerra o processo.</summary>
    private static async Task StopAsync(Process process)
    {
        try
        {
            process.StandardInput.Close();
            using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            await process.WaitForExitAsync(limit.Token);
        }
        catch (Exception ex) when (ex is OperationCanceledException or IOException or InvalidOperationException)
        {
            try { process.Kill(entireProcessTree: true); } catch (InvalidOperationException) { }
        }
    }

    private static void TryDelete(string path) { try { File.Delete(path); } catch (IOException) { } catch (UnauthorizedAccessException) { } }
}

public sealed class NodeMissingException(Version? found = null) : Exception(found == null
    ? $"Não foi encontrado um Node.js utilizável. Instale o Node.js {CourseCapture.MinimumNodeMajor} ou mais novo (LTS) em {CourseCapture.NodeDownloadUrl} ou configure o NVM e tente de novo."
    : $"O Node.js {found} é antigo. Instale o Node.js {CourseCapture.MinimumNodeMajor} ou mais novo (LTS) em {CourseCapture.NodeDownloadUrl}.")
{
    public Version? Found { get; } = found;
}
