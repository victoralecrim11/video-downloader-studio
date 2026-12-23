using System.Text.Json;

namespace CourseDownloader.Core;

public sealed record SavedRow(Lesson Lesson, string? LocalPath = null);

/// <summary>Tabela da biblioteca guardada entre execuções, inclusive na troca de versão.</summary>
/// <param name="LocalFolder">Pasta de onde a lista foi carregada; nulo quando as aulas vieram de uma importação.</param>
public sealed record SavedTable(string Curso, string? Modulo, string? Formato, string? LocalFolder, List<SavedRow> Rows);

public enum TableLoad { Missing, Loaded, Unreadable }

// Os links podem ter credenciais temporárias e cookies: cada edição entrega a proteção do usuário atual (DPAPI ou cofre do Linux).
public sealed class SavedTableStore(string file, Func<byte[], byte[]> protect, Func<byte[], byte[]> unprotect)
{
    public const string FileName = "library-table.bin";
    public const string UnreadableNotice = "Não foi possível abrir a tabela guardada. O arquivo foi preservado; ele só será substituído se você importar outra lista ou limpar a tabela.";
    public const string SaveFailed = "Não foi possível guardar a tabela. Confira espaço e permissões, ou exporte a lista em JSON antes de fechar.";
    private byte[]? last;
    public bool Exists => File.Exists(file);

    public (TableLoad State, SavedTable? Table) Load()
    {
        if (!File.Exists(file)) return (TableLoad.Missing, null);
        try
        {
            var json = unprotect(File.ReadAllBytes(file));
            var table = JsonSerializer.Deserialize<SavedTable>(json);
            if (table?.Rows is not { Count: > 0 } || table.Rows.Any(r => r?.Lesson is not { Titulo: not null, Url: not null }))
                return (TableLoad.Unreadable, null);
            last = json;
            return (TableLoad.Loaded, table);
        }
        catch (Exception) { return (TableLoad.Unreadable, null); } // a causa varia por cofre; o arquivo fica intacto
    }

    /// <summary>Grava a tabela; uma tabela vazia remove o arquivo, e a próxima abertura volta a procurar os vídeos da pasta.</summary>
    public bool Save(SavedTable table)
    {
        string? temp = null;
        try
        {
            if (table.Rows.Count == 0) { if (File.Exists(file)) File.Delete(file); last = null; return true; }
            var json = JsonSerializer.SerializeToUtf8Bytes(table);
            if (last != null && File.Exists(file) && json.AsSpan().SequenceEqual(last)) return true;
            var bytes = protect(json);
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            temp = file + "." + Guid.NewGuid().ToString("N") + ".tmp";
            var options = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write, Share = FileShare.None };
            if (OperatingSystem.IsLinux()) options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
            using (var stream = new FileStream(temp, options)) { stream.Write(bytes); stream.Flush(true); }
            File.Move(temp, file, true);
            last = json;
            return true;
        }
        catch (Exception) { return false; }
        finally { if (temp != null) try { File.Delete(temp); } catch (IOException) { } catch (UnauthorizedAccessException) { } }
    }
}
