using CourseDownloader.Core;

/// <summary>O que cada aba aceita ao soltar arquivos arrastados.</summary>
static class DroppedFilesTests
{
    public static void Run(Action<bool, string> check)
    {
        var folder = Directory.CreateTempSubdirectory("studio-dropped-").FullName;
        try
        {
            string Fixture(string name) { var path = Path.Combine(folder, name); File.WriteAllText(path, "x"); return path; }
            string json = Fixture("Microsserviços com Node.JSON"), csv = Fixture("a.csv"), txt = Fixture("a.txt"), mp4 = Fixture("a.mp4"), other = Fixture("a.mp4.exe");
            DropKind Kind(DropPlace place, params string[] paths) => DroppedFiles.Read(paths, place).Kind;
            check(new[] { json, csv, txt }.All(p => Kind(DropPlace.Library, p) == DropKind.List), "Library accepts dropped JSON, CSV and TXT");
            check(DroppedFiles.Read([json], DropPlace.Library).Message.Contains("Microsserviços com Node.JSON"), "Drop hint names the file");
            check(Kind(DropPlace.Library, folder) == DropKind.Folder && Kind(DropPlace.TextEditor, folder) == DropKind.Rejected, "Dropped folder is a destination only in the library");
            check(ReceivedLists.Label(0) == null && ReceivedLists.Label(1) == "Ver lista recebida" && ReceivedLists.Label(3) == "Ver listas recebidas (3)", "Received lists button only has text when a list is waiting");
            check(Kind(DropPlace.TextEditor, txt) == DropKind.List && Kind(DropPlace.TextEditor, json) == DropKind.Rejected, "Editors accept only dropped TXT");
            check(Kind(DropPlace.UploadQueue, mp4, mp4) == DropKind.Videos && Kind(DropPlace.UploadQueue, mp4, txt) == DropKind.Rejected, "Upload queue accepts only dropped MP4");
            check(Kind(DropPlace.Library, json, txt) == DropKind.Rejected && Kind(DropPlace.Library, mp4) == DropKind.Rejected && Kind(DropPlace.Library, other) == DropKind.Rejected
                && Kind(DropPlace.Library, Path.Combine(folder, "sumiu.json")) == DropKind.Rejected && DroppedFiles.Read(null, DropPlace.Library).Kind == DropKind.Rejected,
                "Several lists, other formats and missing files are refused");
        }
        finally { Directory.Delete(folder, true); }
    }
}
