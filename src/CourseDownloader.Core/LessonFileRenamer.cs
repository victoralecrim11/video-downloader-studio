namespace CourseDownloader.Core;

public static class LessonFileRenamer
{
    public static int Rename(string directory, IReadOnlyList<Lesson> original, IReadOnlyList<Lesson> renamed)
        => RenameCore(original, renamed, _ => directory, _ => directory);

    public static int Rename(string root, CourseManifest manifest, IReadOnlyList<Lesson> renamed, bool direct = false)
        => RenameCore(manifest.Aulas, renamed, a => manifest.Destination(root, a, direct), a => manifest.Destination(root, a, direct));

    public static int Organize(string root, CourseManifest manifest, IReadOnlyList<Lesson> renamed,
        IReadOnlyDictionary<int, string> localSources, bool direct, bool keepLocalFolder)
    {
        foreach (var path in localSources.Values)
            if (!LocalLibrary.IsInside(root, path)) throw new IOException("Vídeo fora da pasta escolhida. Recarregue a pasta.");
        if (localSources.Values.Distinct(StringComparer.OrdinalIgnoreCase).Count() != localSources.Count)
            throw new IOException("Um arquivo foi associado a mais de uma aula.");
        return RenameCore(manifest.Aulas, renamed, a => manifest.Destination(root, a, direct),
            a => manifest.Destination(root, a, direct), localSources, keepLocalFolder);
    }

    private static int RenameCore(IReadOnlyList<Lesson> original, IReadOnlyList<Lesson> renamed, Func<Lesson, string> fromDirectory, Func<Lesson, string> toDirectory, IReadOnlyDictionary<int, string>? localSources = null, bool keepLocalFolder = false)
    {
        var targets = renamed.ToDictionary(a => a.Ordem);
        if (targets.Count != original.Count || original.Any(a => !targets.ContainsKey(a.Ordem)))
            throw new FormatException("As ordens das aulas não correspondem.");
        var moves = new List<(string From, string To)>();
        foreach (var lesson in original)
        {
            var isLocal = localSources != null && localSources.ContainsKey(lesson.Ordem);
            var from = isLocal ? localSources![lesson.Ordem] : Path.Combine(fromDirectory(lesson), CourseManifest.FileStem(lesson) + ".mp4");
            // Keep the file's own extension (MP4, MKV, MP3...); only the name and folder change.
            var extension = isLocal ? Path.GetExtension(from) : ".mp4";
            var to = Path.Combine(isLocal && keepLocalFolder ? Path.GetDirectoryName(from)! : toDirectory(targets[lesson.Ordem]), CourseManifest.FileStem(targets[lesson.Ordem]) + extension);
            if (isLocal && !ExistingVideos.IsUsable(from)) throw new IOException("Um vídeo local não está mais disponível. Recarregue a pasta.");
            if (string.Equals(from, to, StringComparison.OrdinalIgnoreCase) || !File.Exists(from)) continue;
            if (File.Exists(to) || Directory.Exists(to))
                throw new IOException($"Já existe um destino para a aula {lesson.Ordem}. Nenhum arquivo foi alterado.");
            moves.Add((from, to));
        }
        DestinationClaims.EnsureFree(moves.SelectMany(m => new[] { Path.GetDirectoryName(m.From)!, Path.GetDirectoryName(m.To)! }));
        var moved = new List<(string From, string To)>();
        try
        {
            foreach (var move in moves)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(move.To)!);
                File.Move(move.From, move.To, overwrite: false);
                moved.Add(move);
            }
            return moved.Count;
        }
        catch (IOException ex)
        {
            var failedRollback = 0;
            foreach (var move in moved.AsEnumerable().Reverse())
                try { File.Move(move.To, move.From, overwrite: false); } catch (IOException) { failedRollback++; } catch (UnauthorizedAccessException) { failedRollback++; }
            throw new IOException(failedRollback == 0 ? "Não foi possível renomear; as alterações anteriores foram revertidas." :
                "Não foi possível reverter todos os nomes. Confira os arquivos na pasta antes de tentar novamente.", ex);
        }
        catch (UnauthorizedAccessException ex)
        {
            var failedRollback = 0;
            foreach (var move in moved.AsEnumerable().Reverse())
                try { File.Move(move.To, move.From, overwrite: false); } catch (IOException) { failedRollback++; } catch (UnauthorizedAccessException) { failedRollback++; }
            throw new IOException(failedRollback == 0 ? "Sem permissão para renomear; as alterações anteriores foram revertidas." :
                "Sem permissão para reverter todos os nomes. Confira os arquivos na pasta.", ex);
        }
    }
}