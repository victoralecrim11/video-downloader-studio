using System.Diagnostics;
using CourseDownloader.Core;

/// <summary>MP4 único: aulas temporárias em .aulas, removidas só depois da união conferida.</summary>
internal static class UnitedDownloadsTests
{
    public static async Task RunAsync(Action<bool, string> check)
    {
        var root = Directory.CreateTempSubdirectory("studio-união-").FullName;
        try
        {
            var manifest = new CourseManifest("Curso", null, [new(1, "A", "https://x/1.m3u8", Modulo: "Um"), new(2, "B", "https://x/2.m3u8", Modulo: "Um"), new(3, "C", "https://x/3.m3u8", Modulo: "Dois")]) { SemSubpastas = true };
            var course = Path.Combine(root, "Curso");
            var staging = UnitedDownloads.Folder(manifest, root, false);
            string Name(int order) => CourseManifest.FileStem(manifest.Aulas[order - 1]) + ".mp4";
            string Locate(Lesson a) => ExistingVideos.Locate(root, manifest, a);
            var (one, two) = (Path.Combine(course, ".compilados", "001 - Um.mp4"), Path.Combine(course, ".compilados", "002 - Dois.mp4"));

            check(staging == Path.Combine(course, ".aulas") && UnitedDownloads.Destination(manifest, root, manifest.Aulas[0], false, true) == staging
                && UnitedDownloads.Destination(manifest, root, manifest.Aulas[0], false, false) == manifest.Destination(root, manifest.Aulas[0]), "Aulas da união vão para .aulas; as outras, para a pasta do curso");
            Directory.CreateDirectory(staging);
            foreach (var order in new[] { 1, 2, 3 }) File.WriteAllText(Path.Combine(staging, Name(order)), "aula " + order);
            check(manifest.Aulas.All(a => ExistingVideos.Find(root, manifest, a) is { Exact: true } m && UnitedDownloads.IsTemporary(m.Path)), "Download interrompido encontra as aulas temporárias e não baixa de novo");
            check(LocalLibrary.Read(course, true).Count == 0, "Aulas temporárias não entram na lista de vídeos locais");

            File.WriteAllText(Path.Combine(course, Name(1)), "do usuário");
            check(Locate(manifest.Aulas[0]) == Path.Combine(course, Name(1)), "Vídeo que já estava na pasta tem prioridade sobre o temporário");
            var moved = UnitedDownloads.Release(manifest, root, false);
            check(moved.Count == 2 && File.ReadAllText(Path.Combine(course, Name(1))) == "do usuário" && File.ReadAllText(Path.Combine(course, Name(2))) == "aula 2"
                && File.Exists(Path.Combine(staging, Name(1))), "Voltar para aulas separadas move sem sobrescrever");

            check(UnitedDownloads.FindAny(manifest, root, false).Count == 0 && UnitedDownloads.Pending(manifest, root, false, CompilationMode.PerModule, Locate).Count == 2, "Sem MP4 unido, todos os módulos faltam");
            Directory.CreateDirectory(Path.GetDirectoryName(one)!);
            File.WriteAllText(one, "unido");
            check(UnitedDownloads.Find(manifest, root, false, CompilationMode.PerModule) is { Count: 2 } found && found[1] == one && found[2] == one
                && UnitedDownloads.Pending(manifest, root, false, CompilationMode.PerModule, a => a.Ordem == 3 ? "c.mp4" : throw new IOException("aula já unida")) is [{ Inputs: [{ Path: "c.mp4" }] } pending]
                && pending.Output == two, "Módulo já unido não pede as aulas de novo e mantém a numeração dos outros");
            check(UnitedDownloads.Find(manifest, root, false, CompilationMode.WholeCourse).Count == 0 && UnitedDownloads.FindAny(manifest with { Aulas = [new(1, "A", ""), new(1, "B", "")] }, root, false).Count == 0,
                "MP4 por módulo não vale como MP4 do curso; ordens repetidas não quebram a tabela");
            var file = Path.Combine(root, "preferencias.json");
            check(LibraryPreferences.Save(new(root, false, "Curso", KeepLessons: true), file) && LibraryPreferences.Load(file) is { KeepLessons: true }, "Opção de manter as aulas é guardada");
            File.WriteAllText(file, System.Text.Json.JsonSerializer.Serialize(new { Path = root, Direct = false, Course = "Curso" }));
            check(LibraryPreferences.Load(file) is { KeepLessons: false }, "Preferência antiga usa aulas temporárias");

            if (Environment.GetEnvironmentVariable("COURSE_STUDIO_TEST_FFMPEG") is { Length: > 0 } ffmpeg) await UnionAsync(ffmpeg, Path.Combine(root, "real"), manifest, check);
        }
        finally { Directory.Delete(root, true); }
    }

    private static async Task UnionAsync(string ffmpeg, string root, CourseManifest manifest, Action<bool, string> check)
    {
        var course = manifest.CourseDirectory(root);
        var staging = UnitedDownloads.Folder(manifest, root, false);
        Directory.CreateDirectory(staging);
        // A aula 1 já era do usuário; 2 e 3 foram baixadas para a união.
        foreach (var lesson in manifest.Aulas)
        {
            var start = new ProcessStartInfo(ffmpeg) { RedirectStandardError = true };
            foreach (var arg in new[] { "-v", "error", "-f", "lavfi", "-i", "testsrc=s=320x180:r=30:d=4", "-f", "lavfi", "-i", "sine=duration=4", "-c:v", "libx264", "-preset", "ultrafast",
                "-pix_fmt", "yuv420p", "-c:a", "aac", Path.Combine(lesson.Ordem == 1 ? course : staging, CourseManifest.FileStem(lesson) + ".mp4") }) start.ArgumentList.Add(arg);
            using var process = Process.Start(start)!;
            var error = await process.StandardError.ReadToEndAsync();
            await process.WaitForExitAsync();
            if (process.ExitCode != 0) throw new IOException(error);
        }
        var jobs = UnitedDownloads.Pending(manifest, root, false, CompilationMode.PerModule, a => ExistingVideos.Locate(root, manifest, a));
        Task<List<string>?> Remove(int job) => UnitedDownloads.RemoveLessonsAsync(ffmpeg, jobs[job], manifest, root, false);

        check(await Remove(0) == null && File.Exists(jobs[0].Inputs[1].Path), "Sem MP4 unido, nenhuma aula é apagada");
        Directory.CreateDirectory(Path.GetDirectoryName(jobs[0].Output)!);
        File.Copy(jobs[0].Inputs[0].Path, jobs[0].Output);
        check(await Remove(0) == null && File.Exists(jobs[0].Inputs[1].Path), "MP4 unido sem uma das aulas não libera a remoção");
        File.Delete(jobs[0].Output);

        await VideoCompiler.CompileAsync(ffmpeg, jobs[0], 720, CancellationToken.None);
        var whole = File.ReadAllBytes(jobs[0].Output);
        File.WriteAllBytes(jobs[0].Output, whole[..(whole.Length * 3 / 4)]);
        check(await Remove(0) == null && File.Exists(jobs[0].Inputs[1].Path), "MP4 unido truncado não libera a remoção");
        File.WriteAllBytes(jobs[0].Output, whole);
        check(await Remove(0) is [var gone] && gone == jobs[0].Inputs[1].Path && !File.Exists(gone) && File.Exists(jobs[0].Inputs[0].Path), "União conferida apaga só a aula temporária e preserva a do usuário");
        check(File.Exists(jobs[1].Inputs[0].Path), "Aula de outro módulo continua até a união dele");

        await VideoCompiler.CompileAsync(ffmpeg, jobs[1], 720, CancellationToken.None);
        check(await Remove(1) is { Count: 1 } && !Directory.Exists(staging), "Depois da última união, a pasta .aulas some");
        check(UnitedDownloads.Pending(manifest, root, false, CompilationMode.PerModule, _ => throw new IOException()).Count == 0
            && UnitedDownloads.Find(manifest, root, false, CompilationMode.PerModule).Count == 3, "Baixar de novo reconhece o curso já unido");
    }
}
