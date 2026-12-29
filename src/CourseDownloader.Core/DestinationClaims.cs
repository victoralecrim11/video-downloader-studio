namespace CourseDownloader.Core;

/// <summary>
/// Pastas em uso por downloads ou compilações de cada janela do Studio. Várias janelas baixam ao mesmo tempo,
/// mas nunca na mesma pasta: os temporários em .incompletos e os nomes finais entrariam em conflito.
/// </summary>
public static class DestinationClaims
{
    private static readonly object Gate = new();
    private static readonly StringComparer Comparer = OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
    private static readonly HashSet<string> InUse = new(Comparer);

    /// <summary>Reserva as pastas das aulas até o Dispose. Lança FormatException se outra janela já usa alguma delas.</summary>
    public static IDisposable Claim(CourseManifest manifest, string root, bool direct) =>
        Claim(manifest.Aulas.Select(a => manifest.Destination(root, a, direct)).Append(manifest.CourseDirectory(root, direct)));

    public static IDisposable Claim(IEnumerable<string> folders)
    {
        var wanted = folders.Select(Normalize).Distinct(Comparer).ToArray();
        lock (Gate)
        {
            Check(wanted);
            InUse.UnionWith(wanted);
        }
        return new Reservation(wanted);
    }

    /// <summary>Impede renomear ou mover arquivos de uma pasta que outra janela está usando.</summary>
    public static void EnsureFree(IEnumerable<string> folders)
    {
        var wanted = folders.Select(Normalize).ToArray();
        lock (Gate) Check(wanted);
    }

    private static void Check(IEnumerable<string> wanted)
    {
        if (wanted.FirstOrDefault(InUse.Contains) is { } busy)
            throw new FormatException($"Outra janela do Studio está usando esta pasta: {busy}. Escolha outra pasta de destino ou aguarde o término.");
    }
    private static string Normalize(string path) => Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));

    private sealed class Reservation(string[] folders) : IDisposable
    {
        private bool released;
        public void Dispose()
        {
            lock (Gate)
            {
                if (released) return;
                released = true;
                InUse.ExceptWith(folders);
            }
        }
    }
}

/// <summary>
/// Envios ao YouTube desta sessão, somando todas as janelas: o mesmo arquivo não é publicado duas vezes
/// quando está na fila de mais de uma.
/// </summary>
public static class UploadClaims
{
    public const string Busy = "Outra janela do Studio está enviando este arquivo.";
    private static readonly object Gate = new();
    private static readonly HashSet<string> Sending = new(StringComparer.Ordinal);
    private static readonly Dictionary<string, string> Sent = new(StringComparer.Ordinal);

    public static string Key(string channel, string path, long length, long lastWriteUtc) =>
        $"{channel}|{(OperatingSystem.IsWindows() ? path.ToUpperInvariant() : path)}|{length}|{lastWriteUtc}";
    /// <summary>false: outra janela está enviando agora (videoId null) ou já enviou (videoId preenchido).</summary>
    public static bool TryStart(string key, out string? videoId)
    {
        lock (Gate) return !Sent.TryGetValue(key, out videoId) && Sending.Add(key);
    }
    public static void Finish(string key, string? videoId)
    {
        lock (Gate) { Sending.Remove(key); if (!string.IsNullOrEmpty(videoId)) Sent[key] = videoId; }
    }
}

/// <summary>Regras das janelas extras, iguais no Windows e no Linux.</summary>
public static class ExtraWindows
{
    public const string ButtonLabel = "Nova janela";
    public const string CaptureRunning = "Há uma captura ou leitura do site em andamento nesta janela. Pare ou aguarde antes de fechar.";
    public const string CloseBlocked = "Há um download, uma captura ou um envio em andamento em outra janela do Studio. Aguarde ou cancele nela antes de continuar.";

    public static string Subtitle(int number) => $"Janela {number} • funciona separada das outras";

    /// <summary>Pasta inicial: a mesma pasta-mãe da janela principal, onde o novo curso ganha uma subpasta própria.</summary>
    public static string InitialRoot(string root, bool direct) =>
        direct && Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(root)) is { Length: > 0 } parent ? parent : root;

    public static string Title(int number, string? root)
    {
        var folder = Path.GetFileName(Path.TrimEndingDirectorySeparator(root?.Trim() ?? ""));
        return $"Janela {number}{(folder.Length == 0 ? "" : " • " + folder)} — Video Downloader Studio";
    }

    /// <summary>Menor número livre a partir de 2 (a principal é a 1).</summary>
    public static int NextNumber(IEnumerable<int> open)
    {
        var used = open.ToHashSet();
        var number = 2;
        while (used.Contains(number)) number++;
        return number;
    }
}
