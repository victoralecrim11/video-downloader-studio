using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.VisualBasic.FileIO;
using N_m3u8DL_RE_GUI.Core;

namespace CourseDownloader.Core;

public sealed record Lesson(int Ordem, string Titulo, string Url, string? Duracao = null, string? Modulo = null)
{
    /// <summary>Dica de tipo (hls, dash, video ou audio) vinda do Content-Type visto pela extensão, ou "pagina" (yt-dlp). Opcional.</summary>
    public string? Tipo { get; init; }
    /// <summary>Só para ler listas e tabelas da v1.1.61, que guardavam aqui o módulo das capturas sem subpastas. Ver <see cref="WithModule"/>.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? Nivel { get; init; }
    /// <summary>A aula com o módulo sempre em <see cref="Modulo"/>.</summary>
    public Lesson WithModule() => Nivel == null ? this : this with { Modulo = string.IsNullOrWhiteSpace(Modulo) ? Nivel.Trim() : Modulo, Nivel = null };
    /// <summary>Referer, Origin, User-Agent e Cookie capturados no navegador. Nunca saem em arquivos exportados.</summary>
    public IReadOnlyDictionary<string, string>? Cabecalhos { get; init; }
    /// <summary>Vídeo já baixado, relativo à pasta do JSON ("Aulas/001 - Introdução.mp4"). Dispensa a URL. Opcional.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? Arquivo { get; init; }
    /// <summary>Caminho completo do <see cref="Arquivo"/> que foi encontrado neste computador. Não é salvo.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public string? ArquivoLocal { get; init; }
}
public sealed record CourseManifest(string Curso, string? Modulo, List<Lesson> Aulas)
{
    /// <summary>Formato sugerido para o download (mp4, mkv, webm, mp3, m4a ou opus). Ausente significa MP4.</summary>
    public string? Formato { get; init; }

    /// <summary>Aulas soltas na pasta do curso, mesmo com módulo: ele fica só na tabela, no JSON e no MP4 único por módulo.
    /// É uma escolha feita na hora de baixar, por isso não é salva na lista.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool SemSubpastas { get; init; }

    /// <summary>Pasta dos vídeos de uma lista com <see cref="Lesson.ArquivoLocal"/>. Não é salvo.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public string? PastaLocal { get; init; }

    /// <summary>A consulta ao yt-dlp parou no limite de vídeos por playlist; só os primeiros foram listados. Não é salvo.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool ConsultaLimitada { get; init; }

    /// <summary>Quantas aulas com URL repetida foram descartadas na importação (fica a primeira). Não é salvo.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public int UrlsRepetidasRemovidas { get; init; }

    /// <summary>Cópia sem cabeçalhos capturados (cookies), para exportar em arquivo.</summary>
    public CourseManifest WithoutCapturedHeaders() => this with { Aulas = Aulas.Select(a => a with { Cabecalhos = null }).ToList() };

    public static CourseManifest Import(string path, string? currentCourse = null, string? currentModule = null, bool removeDuplicateUrls = false)
    {
        var name = Path.GetFileNameWithoutExtension(path);
        var course = string.IsNullOrWhiteSpace(currentCourse) ? name : currentCourse.Trim();
        var imported = Path.GetExtension(path).ToLowerInvariant() switch
        {
            ".json" => JsonSerializer.Deserialize<CourseManifest>(File.ReadAllText(path),
                new JsonSerializerOptions { PropertyNameCaseInsensitive = true })
                ?? throw new FormatException("JSON vazio."),
            ".csv" => FromCsv(path, course, removeDuplicateUrls),
            ".txt" => FromText(File.ReadAllText(path), course, removeDuplicateUrls),
            _ => throw new FormatException("Selecione TXT, CSV ou JSON.")
        };
        var manifest = PreserveMetadata(imported, currentCourse, currentModule, name, removeDuplicateUrls);
        return LocalFiles.Attach(manifest, Path.GetDirectoryName(Path.GetFullPath(path))!);
    }

    public static CourseManifest PreserveMetadata(CourseManifest imported, string? currentCourse, string? currentModule, string fallback = "Curso", bool removeDuplicateUrls = false)
    {
        return Validate(imported with {
            Curso = !string.IsNullOrWhiteSpace(currentCourse) ? currentCourse.Trim() :
                !string.IsNullOrWhiteSpace(imported.Curso) ? imported.Curso.Trim() : fallback,
            Modulo = !string.IsNullOrWhiteSpace(currentModule) ? currentModule.Trim() :
                string.IsNullOrWhiteSpace(imported.Modulo) ? null : imported.Modulo.Trim()
        }, removeDuplicateUrls: removeDuplicateUrls);
    }

    public static List<Lesson> ApplyTitles(IEnumerable<Lesson> lessons, string text)
    {
        var ordered = lessons.OrderBy(a => a.Ordem).ToList();
        var titles = text.Split('\n').Select(t => t.Trim().TrimStart('\uFEFF')).Where(t => t.Length > 0)
            .Select(t => Regex.Replace(t, @"\s+\d{1,3}:\d{2}:\d{2}$", "").Trim()).ToArray();
        if (ordered.Count == 0 || titles.Length != ordered.Count)
            throw new FormatException($"Quantidade diferente: {ordered.Count} vídeos e {titles.Length} títulos. Nada foi alterado.");
        if (ordered.Any(a => a.Ordem <= 0) || ordered.Select(a => a.Ordem).Distinct().Count() != ordered.Count)
            throw new FormatException("Corrija as ordens repetidas ou inválidas antes de aplicar títulos.");
        if (titles.Any(string.IsNullOrWhiteSpace)) throw new FormatException("Há um título vazio.");
        return ordered.Select((a, i) => a with { Titulo = titles[i] }).ToList();
    }

    public static CourseManifest FromText(string text, string course, bool removeDuplicateUrls = false)
    {
        var lessons = new List<Lesson>();
        int lineNumber = 0;
        foreach (var raw in text.Split('\n'))
        {
            lineNumber++;
            var line = raw.Trim().TrimStart('\uFEFF');
            if (line.Length >= 2 && line[0] == '"' && line[^1] == '"' && line[1..].StartsWith("http", StringComparison.OrdinalIgnoreCase)) line = line[1..^1].Trim();
            if (line.Length == 0 || line.StartsWith('#')) continue;
            var pair = Regex.Split(line, @"\s*\|\s*(?=https?://)", RegexOptions.IgnoreCase, TimeSpan.FromSeconds(1));
            var reverse = Regex.Match(line, @"^(https?://\S+?)\s*\|\s*(.+)$", RegexOptions.IgnoreCase, TimeSpan.FromSeconds(1));
            if (reverse.Success)
                lessons.Add(new(lessons.Count + 1, reverse.Groups[2].Value.Trim(), reverse.Groups[1].Value.Trim()));
            else if (line.StartsWith("https://", StringComparison.OrdinalIgnoreCase) || line.StartsWith("http://", StringComparison.OrdinalIgnoreCase))
                lessons.Add(new(lessons.Count + 1, $"Vídeo {lessons.Count + 1:D3}", line));
            else if (pair.Length == 2)
                lessons.Add(new(lessons.Count + 1, pair[0].Trim(), pair[1].Trim()));
            else if (BatchInputParser.TryParse(line, out var entry) && entry != null)
                lessons.Add(new(lessons.Count + 1, entry.HasCustomTitle ? entry.Title.Trim() : $"Vídeo {lessons.Count + 1:D3}", entry.Url));
            else throw new FormatException($"Linha {lineNumber} inválida.");
        }
        return Validate(new(course, null, lessons), removeDuplicateUrls: removeDuplicateUrls);
    }

    private static CourseManifest FromCsv(string path, string course, bool removeDuplicateUrls)
    {
        using var parser = new TextFieldParser(path);
        parser.SetDelimiters(",");
        parser.HasFieldsEnclosedInQuotes = true;
        var header = parser.ReadFields() ?? throw new FormatException("CSV vazio.");
        var columns = header.Select(s => s.Trim().ToLowerInvariant()).ToArray();
        if (!columns.SequenceEqual(new[] { "ordem", "titulo", "url" }) && !columns.SequenceEqual(new[] { "ordem", "titulo", "url", "modulo" }))
            throw new FormatException("Cabeçalho esperado: ordem,titulo,url");
        var lessons = new List<Lesson>();
        while (!parser.EndOfData)
        {
            var f = parser.ReadFields() ?? [];
            if (f.Length != columns.Length || !int.TryParse(f[0], NumberStyles.None, CultureInfo.InvariantCulture, out int order))
                throw new FormatException("Linha CSV inválida.");
            lessons.Add(new(order, f[1], f[2], Modulo: f.Length == 4 ? f[3] : null));
        }
        return Validate(new(course, null, lessons), removeDuplicateUrls: removeDuplicateUrls);
    }

    /// <param name="removeDuplicateUrls">Descarta as aulas cuja URL já apareceu (mantém a primeira, pela ordem) e renumera as restantes.</param>
    public static CourseManifest Validate(CourseManifest manifest, bool allowMissingUrls = false, bool organizeOnly = false, bool removeDuplicateUrls = false)
    {
        if (string.IsNullOrWhiteSpace(manifest.Curso) || manifest.Aulas is not { Count: > 0 })
            throw new FormatException("Informe o curso e pelo menos um vídeo.");
        manifest = manifest with { Formato = OutputFormats.Normalize(manifest.Formato) };
        var orders = new HashSet<int>();
        var urls = new HashSet<string>(StringComparer.Ordinal);
        var normalized = new List<Lesson>();
        int removed = 0;
        var source = removeDuplicateUrls && !organizeOnly ? manifest.Aulas.OrderBy(a => a?.Ordem ?? 0).ToList() : manifest.Aulas;
        foreach (var original in source)
        {
            if (original is null || original.Ordem < 1 || !orders.Add(original.Ordem) || string.IsNullOrWhiteSpace(original.Titulo))
                throw new FormatException("Ordem inválida/repetida ou título vazio.");
            var lesson = original.WithModule();
            if (organizeOnly) { normalized.Add(lesson); continue; }
            var url = (lesson.Url ?? "").Trim().TrimStart('\uFEFF').Trim();
            if (url.Length >= 2 && ((url[0] == '"' && url[^1] == '"') || (url[0] == '\'' && url[^1] == '\'')))
                url = url[1..^1].Trim();
            if ((allowMissingUrls || !string.IsNullOrWhiteSpace(lesson.Arquivo)) && string.IsNullOrWhiteSpace(url)) { normalized.Add(lesson with { Url = "" }); continue; }
            var tipo = MediaSources.NormalizeHint(lesson.Tipo);
            IReadOnlyDictionary<string, string>? headers;
            try
            {
                if(MediaSources.Classify(url,tipo)==MediaKind.YouTube)url=MediaSources.YouTubeUrl(url,false);
                headers=RequestHeaders.Normalize(lesson.Cabecalhos);
            }
            catch(FormatException ex){throw new FormatException($"Vídeo {lesson.Ordem}: {ex.Message}");}
            if (!urls.Add(url))
            {
                if (removeDuplicateUrls) { removed++; continue; }
                throw new FormatException($"URL repetida no vídeo {lesson.Ordem}. Marque \"Remover links repetidos\" para importar só a primeira ocorrência.");
            }
            normalized.Add(lesson with { Url = url, Tipo = tipo, Cabecalhos = headers });
        }
        var ordered = normalized.OrderBy(a => a.Ordem).ToList();
        if (removed > 0) ordered = Renumber(ordered);
        return manifest with { Aulas = ordered, UrlsRepetidasRemovidas = manifest.UrlsRepetidasRemovidas + removed };
    }

    /// <summary>Renumera 1..N mantendo a sequência; títulos automáticos "Aula NNN" acompanham o novo número.</summary>
    private static List<Lesson> Renumber(List<Lesson> lessons) => lessons.Select((a, i) =>
    {
        var title = a.Titulo;
        var auto = Regex.Match(title, @"^(?:Aula|Vídeo) (\d{3,})$", RegexOptions.None, TimeSpan.FromSeconds(1));
        if (auto.Success && int.TryParse(auto.Groups[1].Value, NumberStyles.None, CultureInfo.InvariantCulture, out int n) && n == a.Ordem)
            title = $"Vídeo {i + 1:D3}";
        return a with { Ordem = i + 1, Titulo = title };
    }).ToList();

    public static string SafeName(string value)
    {
        var name = Regex.Replace(value ?? "", "[\\x00-\\x1f<>:\"/\\\\|?*]", "_").Trim().TrimEnd('.');
        if (name.Length == 0 || name == "." || name == "..") name = "_";
        if (Regex.IsMatch(name, @"^(CON|PRN|AUX|NUL|COM[1-9]|LPT[1-9])(\.|$)", RegexOptions.IgnoreCase)) name = "_" + name;
        return name.Length > 100 ? name[..100].TrimEnd(' ', '.') : name;
    }
    public static string FileStem(Lesson lesson) => $"{lesson.Ordem:D3} - {SafeName(lesson.Titulo)}";
    public string CourseDirectory(string root, bool direct = false) => direct ? root : Path.Combine(root, SafeName(Curso));
    public string Destination(string root) => Destination(root, null);
    public string Destination(string root, Lesson? lesson, bool direct = false)
    {
        var module = SemSubpastas ? null : string.IsNullOrWhiteSpace(lesson?.Modulo) ? Modulo : lesson.Modulo;
        return Path.Combine(CourseDirectory(root, direct), string.IsNullOrWhiteSpace(module) ? "" : SafeName(module));
    }
    public static List<Lesson> AssignModule(IEnumerable<Lesson> lessons, IEnumerable<int> selectedOrders, string prefix, int number)
    {
        if(string.IsNullOrWhiteSpace(prefix)||number<1)throw new FormatException("Informe um prefixo e um número de módulo positivo.");
        var ordered=lessons.OrderBy(a=>a.Ordem).ToList();
        var selected=selectedOrders.ToHashSet();
        if(selected.Count==0||!selected.IsSubsetOf(ordered.Select(a=>a.Ordem)))
            throw new FormatException("Selecione vídeos válidos na tabela.");
        return ordered.Select(a=>selected.Contains(a.Ordem)?a with {Modulo=$"{prefix.Trim()} {number}"}:a).ToList();
    }

    /// <summary>Prefixa cada módulo com a ordem em que ele aparece no curso: "01 - Fundamentos", "02 - Comunicação".
    /// Módulos vazios e já numerados ("1 - x", "01. x", "Módulo 3") ficam como estão.</summary>
    public static List<Lesson> NumberModules(IEnumerable<Lesson> lessons)
    {
        var list = lessons.ToList();
        var names = list.Select(a => a.Modulo?.Trim()).Where(n => !string.IsNullOrEmpty(n)).Distinct(StringComparer.Ordinal).ToList();
        if (names.Count == 0 || names.All(AlreadyNumbered)) return list;
        var width = Math.Max(2, names.Count.ToString(System.Globalization.CultureInfo.InvariantCulture).Length);
        var numbered = names.Select((n, i) => (n!, AlreadyNumbered(n) ? n! : $"{(i + 1).ToString(System.Globalization.CultureInfo.InvariantCulture).PadLeft(width, '0')} - {n}"))
            .ToDictionary(p => p.Item1, p => p.Item2, StringComparer.Ordinal);
        return list.Select(a => a.Modulo?.Trim() is { Length: > 0 } n ? a with { Modulo = numbered[n] } : a).ToList();
    }
    /// <summary>
    /// Numera os módulos das aulas novas continuando os da tabela: um módulo que já está nela recebe o mesmo nome. Tabela com módulos
    /// sem número continua sem número. Com os módulos do curso, o número é a posição no curso (menos quando a tabela já segue outra numeração).
    /// </summary>
    public static List<Lesson> NumberModules(IReadOnlyList<Lesson> lessons, IReadOnlyList<Lesson> table, IReadOnlyList<string>? course = null)
    {
        var known = table.Select(a => a.Modulo?.Trim()).OfType<string>().Where(n => n.Length > 0).Distinct(StringComparer.Ordinal).ToList();
        var order = (course ?? []).Select(n => n.Trim()).Where(n => n.Length > 0).Distinct(StringComparer.Ordinal).ToList();
        if (known.Count == 0 && (order.Count == 0 || order.All(AlreadyNumbered))) return NumberModules(lessons);
        static string Plain(string name) => System.Text.RegularExpressions.Regex.Replace(name, @"^\d+\s*[-.)_]\s*", "");
        static int Number(string name) => int.TryParse(System.Text.RegularExpressions.Regex.Match(name, @"^\d+(?=\s*[-.)_])").Value, out var n) ? n : 0;
        int Position(string name) => order.FindIndex(n => string.Equals(n, name, StringComparison.OrdinalIgnoreCase)) + 1;
        var numbering = known.Count == 0 || known.Any(AlreadyNumbered);
        var sameCourse = known.All(k => Number(k) == 0 || Position(Plain(k)) == 0 || Position(Plain(k)) == Number(k)) && (known.Count == 0 || known.Any(k => Position(Plain(k)) > 0));
        var used = known.Select(Number).ToHashSet();
        var next = Math.Max(known.Count, known.Select(Number).Append(sameCourse ? order.Count : 0).Max());
        var names = new Dictionary<string, string>(StringComparer.Ordinal);
        return lessons.Select(a =>
        {
            if (a.Modulo?.Trim() is not { Length: > 0 } name) return a;
            if (!names.TryGetValue(name, out var numbered))
                names[name] = numbered = known.FirstOrDefault(k => k == name) ?? known.FirstOrDefault(k => string.Equals(Plain(k), name, StringComparison.OrdinalIgnoreCase))
                    ?? (!numbering || AlreadyNumbered(name) ? name
                        : $"{(sameCourse && Position(name) is > 0 and var at && !used.Contains(at) ? at : ++next).ToString(order.Count > 99 ? "000" : "00", System.Globalization.CultureInfo.InvariantCulture)} - {name}");
            return a with { Modulo = numbered };
        }).ToList();
    }
    private static bool AlreadyNumbered(string? name) => name != null && System.Text.RegularExpressions.Regex.IsMatch(name, @"^\d+\s*[-.)_]|\b(m[oó]dulo|n[ií]vel|module|level)\s+\d+\b", System.Text.RegularExpressions.RegexOptions.IgnoreCase);

    /// <summary>Módulo da aula para gerar um MP4 por módulo: o da aula ou o padrão do curso. Null se nenhum foi informado.</summary>
    public string? CompilationModule(Lesson lesson) =>
        new[] { lesson.Modulo, Modulo }.FirstOrDefault(m => !string.IsNullOrWhiteSpace(m))?.Trim();

    /// <summary>Copia o módulo de cada aula de outra lista do mesmo curso (nova leitura do site ou JSON), sem mudar mais nada.
    /// Casa pelo título, ignorando pontuação e caracteres trocados no nome do arquivo; títulos repetidos exigem a mesma ordem.
    /// Se as duas listas têm o mesmo tamanho e a maioria das aulas casou na mesma ordem, as de título editado seguem a ordem.</summary>
    public static (List<Lesson> Lessons, int Matched) FillModules(IReadOnlyList<Lesson> lessons, IReadOnlyList<Lesson> source)
    {
        static string Key(Lesson a) => string.Concat(SafeName(a.Titulo).Normalize().Where(char.IsLetterOrDigit)).ToLowerInvariant();
        var titles = source.GroupBy(Key).Where(g => g.Key.Length > 0).ToDictionary(g => g.Key, g => g.ToList());
        var repeated = lessons.GroupBy(Key).Where(g => g.Count() > 1).Select(g => g.Key).ToHashSet();
        var orders = source.GroupBy(a => a.Ordem).ToDictionary(g => g.Key, g => g.First());
        var found = lessons.Select(a => titles.TryGetValue(Key(a), out var same)
            ? same.Count == 1 && !repeated.Contains(Key(a)) ? same[0] : same.FirstOrDefault(s => s.Ordem == a.Ordem) : null).ToList();
        if (lessons.Count == source.Count && lessons.Where((a, i) => found[i]?.Ordem == a.Ordem).Count() * 2 > lessons.Count)
            found = lessons.Select((a, i) => found[i] ?? orders.GetValueOrDefault(a.Ordem)).ToList();
        var matched = 0;
        var result = lessons.Select((a, i) =>
        {
            if (string.IsNullOrWhiteSpace(found[i]?.WithModule().Modulo)) return a;
            matched++;
            return a with { Modulo = found[i]!.WithModule().Modulo!.Trim(), Nivel = null };
        }).ToList();
        return (result, matched);
    }

    public static List<Lesson> ApplyModules(IEnumerable<Lesson> lessons, string prefix, int start, int perModule)
    {
        if (string.IsNullOrWhiteSpace(prefix) || start < 1 || perModule < 1)
            throw new FormatException("Informe um prefixo e números positivos.");
        return lessons.OrderBy(a => a.Ordem).Select((a, i) => a with {
            Modulo = $"{prefix.Trim()} {checked(start + i / perModule)}"
        }).ToList();
    }
    /// <summary>Divide todos os vídeos, em ordem, entre os módulos; a sobra vai um a um para os primeiros.</summary>
    public static List<Lesson> DivideModules(IEnumerable<Lesson> lessons, string prefix, int start, int modules)
    {
        if (string.IsNullOrWhiteSpace(prefix) || start < 1 || modules < 1)
            throw new FormatException("Informe um prefixo e números positivos.");
        var ordered = lessons.OrderBy(a => a.Ordem).ToList();
        if (modules > ordered.Count)
            throw new FormatException($"A lista tem {ordered.Count} vídeo(s): informe no máximo {ordered.Count} módulo(s).");
        int each = ordered.Count / modules, larger = ordered.Count % modules, inLarger = larger * (each + 1);
        return ordered.Select((a, i) => a with {
            Modulo = $"{prefix.Trim()} {checked(start + (i < inLarger ? i / (each + 1) : larger + (i - inLarger) / each))}"
        }).ToList();
    }
    /// <summary>Quantos módulos a lista já tem; 1 quando ainda não tem nenhum.</summary>
    public static int ModuleCount(IEnumerable<Lesson> lessons) =>
        Math.Max(1, lessons.Where(a => !string.IsNullOrWhiteSpace(a.Modulo)).Select(a => a.Modulo).Distinct().Count());
    /// <summary>Complemento da divisão, como ", de 6 a 7 vídeos cada".</summary>
    public static string PerModuleText(IEnumerable<Lesson> lessons)
    {
        var sizes = lessons.GroupBy(a => a.Modulo).Select(g => g.Count()).ToList();
        if (sizes.Count == 0) return "";
        int low = sizes.Min(), high = sizes.Max();
        return low == high ? $", {(high == 1 ? "1 vídeo" : $"{high} vídeos")} cada" : $", de {low} a {high} vídeos cada";
    }
}
public static class CourseManifestText
{
    /// <summary>Complemento para mensagens de importação, como " (3 links repetidos removidos)".</summary>
    public static string DuplicatesRemoved(CourseManifest manifest) => manifest.UrlsRepetidasRemovidas switch
    {
        0 => "",
        1 => " (1 link repetido removido)",
        var n => $" ({n} links repetidos removidos)"
    };
}
