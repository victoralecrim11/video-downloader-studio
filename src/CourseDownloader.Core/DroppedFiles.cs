namespace CourseDownloader.Core;

public enum DropKind { Rejected, List, Folder, Videos }

/// <summary>Onde o arquivo foi solto: cada aba aceita o mesmo que os botões dela.</summary>
public enum DropPlace { Library, Inbox, UploadQueue, TextEditor }

/// <summary>O que fazer com arquivos arrastados do gerenciador de arquivos; Message aparece enquanto a pessoa arrasta.</summary>
public sealed record DroppedFiles(DropKind Kind, IReadOnlyList<string> Paths, string Message)
{
    public static DroppedFiles Read(IReadOnlyList<string>? paths, DropPlace place)
    {
        DroppedFiles Reject(string message) => new(DropKind.Rejected, [], message);
        if (paths == null || paths.Count == 0) return Reject("Nenhum arquivo reconhecido.");
        if (place == DropPlace.UploadQueue)
            return paths.All(p => HasExtension(p, ".mp4") && File.Exists(p))
                ? new(DropKind.Videos, paths, paths.Count == 1 ? "Solte para colocar o vídeo na fila" : $"Solte para colocar {paths.Count} vídeos na fila")
                : Reject("Aqui só entram vídeos MP4.");
        if (paths.Count > 1) return Reject("Solte um item por vez.");
        var path = paths[0];
        if (Directory.Exists(path))
            return place == DropPlace.Library
                ? new(DropKind.Folder, paths, "Solte para usar como pasta de destino")
                : Reject("Aqui só entram arquivos, não pastas.");
        string[] accepted = place switch
        {
            DropPlace.TextEditor => [".txt"],
            DropPlace.Inbox => [".json", ".txt"],
            _ => [".txt", ".csv", ".json"]
        };
        if (accepted.Any(e => HasExtension(path, e)) && File.Exists(path))
            return new(DropKind.List, paths, $"Solte para importar {Path.GetFileName(path)}");
        return Reject($"Aqui só entram arquivos {string.Join(", ", accepted.Select(e => e[1..].ToUpperInvariant()))}{(place == DropPlace.Library ? " ou uma pasta" : "")}.");
    }
    private static bool HasExtension(string path, string extension) => Path.GetExtension(path).Equals(extension, StringComparison.OrdinalIgnoreCase);
}
