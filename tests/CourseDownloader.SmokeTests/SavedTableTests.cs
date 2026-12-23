using CourseDownloader.Core;

/// <summary>Tabela da biblioteca preservada ao fechar, reabrir e atualizar o Studio.</summary>
static class SavedTableTests
{
    public static void Run(Action<bool, string> check)
    {
        var folder = Directory.CreateTempSubdirectory("studio-table-").FullName;
        try
        {
            static byte[] Flip(byte[] data) => data.Select(b => (byte)(b ^ 0x5A)).ToArray();
            var file = Path.Combine(folder, "estado", SavedTableStore.FileName);
            SavedTableStore Open() => new(file, Flip, Flip);
            check(Open().Load().State == TableLoad.Missing, "No saved table on first launch");
            var table = new SavedTable("Curso", "Padrão", "mkv", null, [
                new(new Lesson(1, "Pendente", "https://example.com/a.m3u8?token=segredo", "10:00", "Módulo 1")
                    { Tipo = "hls", Cabecalhos = new Dictionary<string, string> { ["Referer"] = "https://example.com/" } }),
                new(new Lesson(2, "Local", "", Modulo: "Módulo 2"), Path.Combine(folder, "002 - Local.mp4"))]);
            check(Open().Save(table), "Table saved");
            check(!System.Text.Encoding.UTF8.GetString(File.ReadAllBytes(file)).Contains("segredo"), "Saved table goes through the user protection");
            var (state, loaded) = Open().Load();
            check(state == TableLoad.Loaded && loaded is { Curso: "Curso", Modulo: "Padrão", Formato: "mkv", LocalFolder: null, Rows.Count: 2 } &&
                loaded.Rows[0].Lesson is { Titulo: "Pendente", Url: "https://example.com/a.m3u8?token=segredo", Duracao: "10:00", Modulo: "Módulo 1", Tipo: "hls" } first &&
                first.Cabecalhos!["Referer"] == "https://example.com/" && loaded.Rows[1].LocalPath == table.Rows[1].LocalPath,
                "Reopened table keeps pending lessons, links, modules, headers and local files");
            check(new SavedTableStore(file, _ => throw new IOException(), Flip).Save(table with { Curso = "Outro" }) == false &&
                Open().Load().Table?.Curso == "Curso", "Failed save keeps the previous table");
            check(!Directory.EnumerateFiles(Path.GetDirectoryName(file)!, "*.tmp").Any(), "No temporary table file left");
            check(new SavedTableStore(file, Flip, _ => throw new InvalidOperationException()).Load().State == TableLoad.Unreadable && File.Exists(file), "Locked vault keeps the table file");
            File.WriteAllText(file, "corrompido");
            check(Open().Load().State == TableLoad.Unreadable && File.Exists(file), "Corrupted table does not break startup");
            check(Open().Save(table with { Rows = [] }) && !File.Exists(file), "Cleared table does not come back");
        }
        finally { Directory.Delete(folder, true); }
    }
}
