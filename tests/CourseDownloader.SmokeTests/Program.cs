using CourseDownloader.Core;
int count = 0;
void Check(bool ok, string label) { if (!ok) throw new Exception(label); Console.WriteLine("PASS: " + label); count++; }
void Invalid(Action a, string label) { try { a(); } catch (FormatException) { Check(true, label); return; } throw new Exception(label); }
Check(DependencyInstaller.Missing(_=>true).Length==0,"Dependency state derives from current availability");
Check(DependencyInstaller.Missing(_=>false).Length==4,"Missing dependencies detected after new launch");
Check(DependencyInstaller.Missing(n=>!n.StartsWith("ffprobe",StringComparison.Ordinal)).Length==1,"Missing FFprobe resets dependency state");
var moduleFixture=Enumerable.Range(1,6).Select(i=>new Lesson(i,"Aula "+i,"https://example.com/"+i+".mp4")).ToList();
var moduleOne=CourseManifest.AssignModule(moduleFixture,new[]{1,2,3,4},"Módulo",1);
var moduleTwo=CourseManifest.AssignModule(moduleOne,new[]{5,6},"Módulo",2);
Check(moduleTwo.Take(4).All(a=>a.Modulo=="Módulo 1")&&moduleTwo.Skip(4).All(a=>a.Modulo=="Módulo 2"),"Manual modules with unequal group sizes");
Check(CourseManifest.AssignModule(moduleFixture,Enumerable.Range(1,6),"Módulo",1).All(a=>a.Modulo=="Módulo 1"),"All lessons in one module");
Invalid(()=>CourseManifest.AssignModule(moduleFixture,new[]{99},"Módulo",1),"Invalid module selection rejected");
Invalid(()=>CourseManifest.AssignModule(moduleFixture,Array.Empty<int>(),"Módulo",1),"Empty module selection rejected");
var digestFixture="sha256:"+new string('a',64);
const string ffAsset="ffmpeg-master-latest-win64-gpl.zip";
Check(DependencyInstaller.IsTrustedAsset("BtbN/FFmpeg-Builds","https://github.com/FFmpeg-Builds/FFmpeg-Builds/releases/download/latest/"+ffAsset,digestFixture,ffAsset),"FFmpeg canonical upstream accepted");
Check(DependencyInstaller.IsTrustedAsset("BtbN/FFmpeg-Builds","https://github.com/BtbN/FFmpeg-Builds/releases/download/latest/"+ffAsset,digestFixture,ffAsset),"FFmpeg original upstream accepted");
Check(!DependencyInstaller.IsTrustedAsset("BtbN/FFmpeg-Builds","https://github.com/evil/FFmpeg-Builds/releases/download/latest/"+ffAsset,digestFixture,ffAsset),"Unexpected FFmpeg owner rejected");
Check(!DependencyInstaller.IsTrustedAsset("BtbN/FFmpeg-Builds","https://github.com/FFmpeg-Builds/FFmpeg-Builds/releases/download/latest/"+ffAsset,"sha256:"+new string('z',64),ffAsset),"Invalid SHA256 rejected");
Check(!DependencyInstaller.IsTrustedAsset("BtbN/FFmpeg-Builds","https://github.com/FFmpeg-Builds/FFmpeg-Builds/releases/download/latest/"+ffAsset,"",ffAsset),"Missing SHA256 rejected");
var course = CourseManifest.FromText("Introdução | https://example.com/a.m3u8\nVariáveis,https://example.com/b.m3u8\nhttps://example.com/c.m3u8", "Curso");
Check(course.Aulas.Count == 3, "TXT: três aulas");
Check(CourseManifest.FileStem(course.Aulas[0]) == "001 - Introdução", "nome e ordem");
Check(course.Aulas[2].Titulo == "Vídeo 003", "fallback de título");
Check(CourseManifest.SafeName("CON") == "_CON", "nome reservado Windows");
Check(!CourseManifest.SafeName("../x").Contains('/'), "sanitização");
Invalid(() => CourseManifest.FromText("https://example.com/a.m3u8\nhttps://example.com/a.m3u8", "C"), "URL duplicada");
Invalid(() => CourseManifest.FromText("file:///c:/secret.m3u8", "C"), "protocolo inválido");
var dedup = CourseManifest.FromText("Intro | https://example.com/a.m3u8\nhttps://example.com/b.m3u8\nRepetida | https://example.com/a.m3u8\nhttps://example.com/c.m3u8\n\"https://example.com/b.m3u8\"", "C", removeDuplicateUrls: true);
Check(dedup.Aulas.Count == 3 && dedup.UrlsRepetidasRemovidas == 2, "Links repetidos removidos no TXT");
Check(dedup.Aulas.Select(a => a.Ordem).SequenceEqual(new[] { 1, 2, 3 }) && dedup.Aulas[0].Titulo == "Intro", "Ordem renumerada mantendo a primeira ocorrência");
Check(dedup.Aulas[1].Titulo == "Vídeo 002" && dedup.Aulas[2].Titulo == "Vídeo 003" && dedup.Aulas[2].Url.EndsWith("/c.m3u8"), "Título automático acompanha a nova ordem");
var dedupOld = CourseManifest.PreserveMetadata(new("J", null, [new(1, "A", "https://example.com/x.mp4"), new(2, "B", "https://example.com/x.mp4"), new(3, "Aula 003", "https://example.com/z.mp4")]), null, null, removeDuplicateUrls: true);
Check(dedupOld.Aulas[1].Titulo == "Vídeo 002", "Título automático de lista antiga (Aula NNN) também acompanha a nova ordem");
Check(CourseManifestText.DuplicatesRemoved(dedup) == " (2 links repetidos removidos)" && CourseManifestText.DuplicatesRemoved(course) == "", "Mensagem de links repetidos removidos");
var dedupYt = CourseManifest.FromText("https://youtu.be/dQw4w9WgXcQ\nhttps://www.youtube.com/watch?v=dQw4w9WgXcQ", "C", removeDuplicateUrls: true);
Check(dedupYt.Aulas.Count == 1 && dedupYt.UrlsRepetidasRemovidas == 1, "YouTube em formatos diferentes conta como repetido");
var dedupJson = CourseManifest.PreserveMetadata(new("J", null, [new(5, "E", "https://example.com/x.mp4"), new(2, "B", "https://example.com/x.mp4"), new(9, "Z", "https://example.com/z.mp4")]), null, null, removeDuplicateUrls: true);
Check(dedupJson.Aulas.Count == 2 && dedupJson.Aulas[0].Titulo == "B" && dedupJson.Aulas[1].Ordem == 2 && dedupJson.UrlsRepetidasRemovidas == 1, "JSON mantém a primeira pela ordem e renumera");
try { CourseManifest.FromText("https://example.com/a.m3u8\nhttps://example.com/a.m3u8", "C"); throw new Exception("duplicate accepted"); }
catch (FormatException ex) { Check(ex.Message.Contains("Remover links repetidos"), "Aviso de URL repetida indica a opção"); }
var sorted = CourseManifest.Validate(new("Curso", "Módulo", [new(2,"B","https://example.com/b.m3u8"),new(1,"A","https://example.com/a.m3u8")]));
Check(sorted.Aulas[0].Ordem == 1, "ordem explícita");
var temp = Path.Combine(Path.GetTempPath(), "course-test-" + Guid.NewGuid());
Directory.CreateDirectory(temp);
try {
  var csv = Path.Combine(temp, "curso.csv");
  File.WriteAllText(csv, "ordem,titulo,url\n2,\"Aula, B\",https://example.com/b.m3u8\n1,Aula A,https://example.com/a.m3u8");
  Check(CourseManifest.Import(csv).Aulas[1].Titulo == "Aula, B", "CSV com vírgula entre aspas");
  var json = Path.Combine(temp, "curso.json");
  File.WriteAllText(json, System.Text.Json.JsonSerializer.Serialize(sorted));
  Check(CourseManifest.Import(json).Aulas[0].Titulo == "A", "JSON importado");
  var bigTxt = Path.Combine(temp, "banco.txt");
  File.WriteAllLines(bigTxt, Enumerable.Range(1, 60).Select(i => $"Aula {i} | https://cdn.example.com/{(i == 48 ? 12 : i)}/index.m3u8"));
  Invalid(() => CourseManifest.Import(bigTxt, "Banco de Dados"), "Arquivo com URL repetida recusado sem a opção");
  var bigImported = CourseManifest.Import(bigTxt, "Banco de Dados", null, removeDuplicateUrls: true);
  Check(bigImported.Aulas.Count == 59 && bigImported.UrlsRepetidasRemovidas == 1 && bigImported.Aulas[47].Titulo == "Aula 49" && bigImported.Aulas[47].Ordem == 48, "TXT real: aula 48 repetida removida e demais renumeradas");
  var dupCsv = Path.Combine(temp, "dup.csv");
  File.WriteAllText(dupCsv, "ordem,titulo,url\n1,A,https://example.com/a.m3u8\n2,B,https://example.com/a.m3u8\n3,C,https://example.com/c.m3u8");
  var csvDedup = CourseManifest.Import(dupCsv, removeDuplicateUrls: true);
  Check(csvDedup.Aulas.Count == 2 && csvDedup.Aulas[1].Titulo == "C" && csvDedup.Aulas[1].Ordem == 2, "CSV remove link repetido");
} finally { Directory.Delete(temp, true); }
var metaDir = Path.Combine(Path.GetTempPath(), "course-meta-" + Guid.NewGuid());
Directory.CreateDirectory(metaDir);
try {
    var txt = Path.Combine(metaDir, "links.txt");
    File.WriteAllText(txt, "\"https://example.com/a.m3u8?x=a,b\"\nhttps://example.com/b.m3u8");
    var preserved = CourseManifest.Import(txt, "FastAPI", "Modulo 1");
    Check(preserved.Curso == "FastAPI" && preserved.Modulo == "Modulo 1", "TXT preserves course and module");
    Check(preserved.Aulas[0].Url == "https://example.com/a.m3u8?x=a,b", "URL query preserved");
    var json = Path.Combine(metaDir, "import.json");
    File.WriteAllText(json, System.Text.Json.JsonSerializer.Serialize(preserved with { Curso = "Outro", Modulo = "Outro modulo" }));
    Check(CourseManifest.Import(json, "Meu curso", "Meu modulo") is { Curso: "Meu curso", Modulo: "Meu modulo" }, "JSON preserves user metadata");
    Check(CourseManifest.Import(json) is { Curso: "Outro", Modulo: "Outro modulo" }, "JSON fills blank metadata");
    File.WriteAllText(json, System.Text.Json.JsonSerializer.Serialize(preserved with { Curso = "", Modulo = null }));
    Check(CourseManifest.Import(json, "Atual", "Atual modulo") is { Curso: "Atual", Modulo: "Atual modulo" }, "Missing JSON metadata filled");
    List<Lesson> oldTable = [new(1, "Antiga", "https://example.com/antiga.m3u8")];
    var fresh = new CourseManifest("PHP", null, [new(1, "Nova", "https://example.com/nova.m3u8")]);
    Check(TableCleanup.NewList(fresh, "Antigo", "M1", ("Antigo", "M1"), oldTable) is { Curso: "PHP", Modulo: null }, "New list does not take the previous course name");
    Check(TableCleanup.NewList(fresh, " Digitado ", "M2", ("Antigo", "M1"), oldTable) is { Curso: "Digitado", Modulo: "M2" }, "Typed course name wins over the list");
    Check(TableCleanup.NewList(fresh, "Antigo", "M1", ("Antigo", "M1"), fresh.Aulas) is { Curso: "Antigo", Modulo: "M1" }, "Importing the same list again keeps the names");
    var titles = CourseManifest.ApplyTitles(preserved.Aulas.AsEnumerable().Reverse(), "Introducao 00:01:13\nFastAPI 00:15:51");
    Check(titles[0].Ordem == 1 && titles[0].Titulo == "Introducao" && titles[1].Titulo == "FastAPI" && titles[0].Url == preserved.Aulas[0].Url, "Titles matched by order and duration stripped");
    Invalid(() => CourseManifest.ApplyTitles(preserved.Aulas, "Unico"), "Title count mismatch");
    Check(BatchEdit.Count(3, "A\n\nB\n") == "2 títulos para 3 vídeos na tabela. Falta 1 título." && BatchEdit.Count(1, "A\nB\nC", true) == "3 títulos para 1 vídeo selecionado. Sobram 2 títulos."
        && BatchEdit.Count(2, "A\r\nB", true) == "2 títulos para 2 vídeos selecionados. Pronto para aplicar." && BatchEdit.Count(12, null) == "12 vídeos na tabela: escreva 12 títulos."
        && BatchEdit.Count(0, "A").StartsWith("A tabela está vazia") && BatchEdit.Count(0, "A", true).StartsWith("Nenhum vídeo selecionado"), "Batch titles say how many are missing");
    Check(MediaSources.Classify("https://example.com/video.mp4?token=x")==MediaKind.Direct,"Direct MP4 supported");
    Check(MediaSources.Classify("https://example.com/manifest.mpd")==MediaKind.Dash,"DASH supported");
    Check(CourseManifest.FromText("https://example.com/index.html", "C").Aulas.Count == 1, "Page link accepted for yt-dlp");
    var oldFile = Path.Combine(metaDir, CourseManifest.FileStem(preserved.Aulas[0]) + ".mp4");
    var newFile = Path.Combine(metaDir, CourseManifest.FileStem(titles[0]) + ".mp4");
    File.WriteAllText(oldFile, "original");
    File.WriteAllText(newFile, "collision");
    try { LessonFileRenamer.Rename(metaDir, preserved.Aulas, titles); Check(false, "Collision blocked"); }
    catch (IOException) { Check(File.ReadAllText(oldFile) == "original" && File.ReadAllText(newFile) == "collision", "Collision blocked without overwrite"); }
    File.Delete(newFile);
    Check(LessonFileRenamer.Rename(metaDir, preserved.Aulas, titles) == 1 && !File.Exists(oldFile) && File.ReadAllText(newFile) == "original", "Existing MP4 renamed without changing bytes");
} finally { Directory.Delete(metaDir, true); }
var moduleRoot = Path.Combine(Path.GetTempPath(), "course-modules-" + Guid.NewGuid());
Directory.CreateDirectory(moduleRoot);
try {
    var list = CourseManifest.FromText("https://example.com/a.m3u8\nhttps://example.com/b.m3u8\nhttps://example.com/c.m3u8", "Curso") with { Modulo = "Padrao" };
    var per = CourseManifest.ApplyModules(list.Aulas, "Modulo", 1, 1);
    Check(per.Select(a => a.Modulo).SequenceEqual(new[] {"Modulo 1","Modulo 2","Modulo 3"}), "One module per lesson");
    var grouped = CourseManifest.ApplyModules(list.Aulas, "Grupo", 3, 2);
    Check(grouped[0].Modulo == "Grupo 3" && grouped[1].Modulo == "Grupo 3" && grouped[2].Modulo == "Grupo 4", "Grouped modules");
    var whole = Enumerable.Range(1, 161).Select(i => new Lesson(i, $"Vídeo {i}", $"https://example.com/{i}.mp4")).Reverse().ToList();
    var divided = CourseManifest.DivideModules(whole, "Módulo", 1, 24);
    var sizes = divided.GroupBy(a => a.Modulo).Select(m => m.Count()).ToList();
    Check(divided.Select(a => a.Ordem).SequenceEqual(Enumerable.Range(1, 161)) && divided.Select(a => a.Modulo).Distinct().SequenceEqual(Enumerable.Range(1, 24).Select(i => $"Módulo {i}"))
        && sizes.Take(17).All(n => n == 7) && sizes.Skip(17).All(n => n == 6) && CourseManifest.PerModuleText(divided) == ", de 6 a 7 vídeos cada", "Videos divided between modules, in order and without leftovers");
    Check(CourseManifest.DivideModules(list.Aulas, "Parte", 5, 3).Select(a => a.Modulo).SequenceEqual(new[] {"Parte 5","Parte 6","Parte 7"}) && CourseManifest.ModuleCount(divided) == 24 && CourseManifest.ModuleCount(list.Aulas) == 1, "Division starts at the chosen module");
    try { CourseManifest.DivideModules(list.Aulas, "Módulo", 1, 4); Check(false, "More modules than videos"); }
    catch (FormatException ex) { Check(ex.Message.Contains("no máximo 3"), "More modules than videos explained"); }
    Check(list.Destination(moduleRoot, per[0]) == Path.Combine(moduleRoot,"Curso","Modulo 1"), "Individual module destination");
    Check(list.Destination(moduleRoot, list.Aulas[0]) == Path.Combine(moduleRoot,"Curso","Padrao"), "Default module fallback");
    Check(list.Destination(moduleRoot, per[0], true) == Path.Combine(moduleRoot,"Modulo 1"), "Direct course folder");
    var dir = list.Destination(moduleRoot, list.Aulas[0]);
    Directory.CreateDirectory(dir);
    var old = Path.Combine(dir, CourseManifest.FileStem(list.Aulas[0]) + ".mp4");
    File.WriteAllText(old, "test bytes");
    Check(ExistingVideos.Find(moduleRoot,list,list.Aulas[0]) is { Exact: true }, "Exact existing video");
    Check(ExistingVideos.Find(moduleRoot,list,list.Aulas[0] with { Titulo = "Novo" }) is { Exact: false }, "Different title requires confirmation");
    Check(ExistingVideos.Find(moduleRoot,list,per[0]) == null, "No cross-module false match");
    var empty = Path.Combine(dir, CourseManifest.FileStem(list.Aulas[1]) + ".mp4");
    File.WriteAllBytes(empty, []);
    Check(ExistingVideos.Find(moduleRoot,list,list.Aulas[1]) == null && ExistingVideos.Count(dir) == 1, "Empty files not completed");
    File.Delete(empty);
    Check(LessonFileRenamer.Rename(moduleRoot,list,per) == 1 && !File.Exists(old) && ExistingVideos.Find(moduleRoot,list,per[0]) is { Exact: true }, "Move completed video to assigned module");
    var json = Path.Combine(moduleRoot,"modules.json");
    File.WriteAllText(json, System.Text.Json.JsonSerializer.Serialize(list with { Aulas = per }));
    Check(CourseManifest.Import(json).Aulas[1].Modulo == "Modulo 2", "JSON preserves individual modules");
} finally { Directory.Delete(moduleRoot,true); }
var libraryRoot = Path.Combine(Path.GetTempPath(), "course-library-" + Guid.NewGuid());
Directory.CreateDirectory(libraryRoot);
try {
    for (int i = 1; i <= 7; i++) File.WriteAllText(Path.Combine(libraryRoot, $"{i:D3} - Aula {i:D3}.mp4"), $"file {i}");
    File.WriteAllBytes(Path.Combine(libraryRoot, "008 - Vazio.mp4"), []);
    Directory.CreateDirectory(Path.Combine(libraryRoot, ".incompletos"));
    File.WriteAllText(Path.Combine(libraryRoot, ".incompletos", "009 - Parcial.mp4"), "partial");
    var detected=LocalLibrary.Discover(libraryRoot,null,false);
    Check(detected.Direct&&detected.Videos.Count==7,"Selected folder with local MP4s is auto-recognized without a course name");
    var prefs=Path.Combine(libraryRoot,"prefs.json");
    Check(LibraryPreferences.Save(new(libraryRoot,true,"Engenharia de Prompt"),prefs)&&LibraryPreferences.Load(prefs)==new LibraryDestination(libraryRoot,true,"Engenharia de Prompt"),"Destination persists across independent instances");
    var other=Path.Combine(libraryRoot,"unavailable");
    Check(LibraryPreferences.Save(new(other,false,null),prefs)&&LibraryPreferences.Load(prefs)?.Path==other,"Unavailable destination is preserved");
    File.WriteAllText(prefs,"invalid json");
    Check(LibraryPreferences.Load(prefs)==null,"Invalid preferences are ignored safely");
    File.WriteAllText(prefs,"{\"Path\":"+System.Text.Json.JsonSerializer.Serialize(libraryRoot)+",\"Direct\":false,\"Course\":null}");
    Check(LibraryPreferences.Load(prefs)?.RemoveDuplicateUrls==true,"Old preferences default to removing duplicate links");
    Check(LibraryPreferences.Save(new(libraryRoot,false,null,false),prefs)&&LibraryPreferences.Load(prefs)?.RemoveDuplicateUrls==false,"Duplicate link option persists");
    var upper=Path.Combine(libraryRoot,"010 - Upper.MP4");File.WriteAllText(upper,"synthetic");
    Check(LocalLibrary.Read(libraryRoot,true).Count==8,"Case-insensitive MP4 discovery");File.Delete(upper);
    var videos = LocalLibrary.Read(libraryRoot, true);
    Check(videos.Count == 7 && videos[0].Lesson.Ordem == 1 && videos[6].Lesson.Ordem == 7, "Seven local MP4s listed in original order");
    Check(videos.All(v => v.Lesson.Url == ""), "Local videos have no invented URL");
    var local = new CourseManifest("Curso", null, videos.Select(v => v.Lesson).ToList());
    Invalid(() => CourseManifest.Validate(local), "Network validation still rejects missing URLs");
    Check(CourseManifest.Validate(local, allowMissingUrls: true).Aulas.Count == 7, "Organization allows local rows");
    var named = CourseManifest.ApplyTitles(local.Aulas, string.Join("\n", Enumerable.Range(1,7).Select(i => $"Titulo {i}")));
    var sources = videos.ToDictionary(v => v.Lesson.Ordem, v => v.Path);
    Check(LessonFileRenamer.Organize(libraryRoot, local, named, sources, true, true) == 7, "Local title batch uses actual source paths");
    var newPaths = named.ToDictionary(a => a.Ordem, a => Path.Combine(libraryRoot, CourseManifest.FileStem(a)+".mp4"));
    var modules = CourseManifest.ApplyModules(named, "Modulo", 1, 1);
    Check(LessonFileRenamer.Organize(libraryRoot, local with { Aulas = named }, modules, newPaths, true, false) == 7, "Local video module batch moves all seven files");
    Check(LocalLibrary.Read(libraryRoot, true).Count == 7 && File.ReadAllText(Path.Combine(libraryRoot,"Modulo 7","007 - Titulo 7.mp4")) == "file 7", "Reload module folders without losing content");
    // Curso dividido em subpastas, com a numeração recomeçando em cada uma.
    var split=Path.Combine(libraryRoot,"Curso");
    foreach(var name in new[]{"Modulo 10 - Extra/01 - Fim","Modulo 0 - Introdução/01 - Introdução","Modulo 0 - Introdução/02 - Projeto","Modulo 1 - Back End/02 - RBAC","Modulo 1 - Back End/01 - Introdução",
        "Modulo 2 - Front End/Telas/Aula 10","Modulo 2 - Front End/Telas/Aula 2","Modulo 2 - Front End/01 - Next.js","Modulo 2 - Front End/.aulas/09 - Oculta"})
    {var path=Path.Combine(split,name+".mp4");Directory.CreateDirectory(Path.GetDirectoryName(path)!);File.WriteAllText(path,name);}
    var tree=LocalLibrary.Discover(split,"Curso anterior",false,subfolders:true);
    Check(tree.Direct&&tree.Folder==split&&tree.Videos.Select(v=>$"{v.Lesson.Ordem} {v.Lesson.Modulo![..9].Trim()} {v.Lesson.Titulo}").SequenceEqual(["1 Modulo 0 Introdução","2 Modulo 0 Projeto","3 Modulo 1 Introdução","4 Modulo 1 RBAC","5 Modulo 2 Next.js","6 Modulo 2 Aula 2","7 Modulo 2 Aula 10","8 Modulo 10 Fim"]),"Root folder loads every subfolder as a module, in order");
    Check(LocalLibrary.Discover(split,null,false).Videos.Count==0&&LocalLibrary.SubfolderPrompt(split,null,false) is {} ask&&ask.Contains("8 vídeos em 4 subpastas")&&ask.Contains("Modulo 1 - Back End: 2 vídeos")&&LocalLibrary.SubfolderPrompt(split,null,true)==null,"Choosing the root folder asks before loading subfolders");
    var site=new CourseTracks(new TrackCatalog("https://exemplo",DateTimeOffset.Now,[new("Introdução",[new("Introdução")]),new("Back End",[new("Introdução"),new("RBAC")])]),TrackFile.Read(tree.Videos),split);
    foreach(var track in site.Tracks)track.Marcada=true;
    Check(site.Tracks.SelectMany(t=>t.Lessons).All(l=>l.Match==TrackMatch.Found)&&site.Build("C").Aulas.Select(a=>a.Arquivo).SequenceEqual(["Modulo 0 - Introdução/01 - Introdução.mp4","Modulo 1 - Back End/01 - Introdução.mp4","Modulo 1 - Back End/02 - RBAC.mp4"]),"Repeated titles are told apart by the module folder");
} finally { Directory.Delete(libraryRoot,true); }
var mixed = CourseManifest.FromText("Introducao | https://example.com/a.m3u8\nhttps://example.com/b.m3u8?x=1,2 | FastAPI\nhttps://example.com/c.m3u8", "Curso");
Check(mixed.Aulas[0].Titulo == "Introducao" && mixed.Aulas[1].Titulo == "FastAPI" && mixed.Aulas[1].Url == "https://example.com/b.m3u8?x=1,2", "Both title and URL orders supported");
Check(CourseManifest.FileStem(mixed.Aulas[1]) == "002 - FastAPI" && mixed.Aulas[2].Titulo == "Vídeo 003", "Imported titles become ordered filenames");
Check(CourseManifest.FromText("https://example.com/a.webm | Aula", "Curso").Aulas[0].Titulo=="Aula","Reverse direct video URL");
Check(MediaSources.YouTubeUrl("https://youtu.be/abcdefghijk?list=PLtest",false)=="https://www.youtube.com/watch?v=abcdefghijk","Single video canonicalization");
Check(MediaSources.YouTubeUrl("https://www.youtube.com/watch?v=abcdefghijk&list=PLtest",true)=="https://www.youtube.com/playlist?list=PLtest","Playlist canonicalization");
Invalid(()=>MediaSources.YouTubeUrl("https://youtube.com.evil.test/watch?v=abcdefghijk",false),"Reject spoofed host");
Invalid(()=>CourseManifest.FromText("https://www.youtube.com/playlist?list=PLtest","C"),"Playlist requires selective import");
var ytFixture=MediaSources.ParseYouTubeMetadata("""{"title":"Playlist","entries":[{"id":"abcdefghijk","title":"First"},{"id":"lmnopqrstuv","title":"Second"},{"id":"abcdefghijk","title":"Duplicate"},{"id":"12345678901","title":"Private","availability":"private"}]}""",true);
Check(ytFixture.Aulas.Count==2&&ytFixture.Aulas[1].Ordem==2,"Selective playlist metadata filters duplicates and private videos");
// Playlists grandes (ex.: uploads da Lofi Girl, 523 vídeos) não são mais recusadas; acima do limite lista os primeiros.
static string YtId(int i)=>"v"+i.ToString("D10",System.Globalization.CultureInfo.InvariantCulture);
static string YtList(int n)=>"{\"title\":\"Grande\",\"entries\":["+string.Join(",",Enumerable.Range(1,n).Select(i=>$"{{\"id\":\"{YtId(i)}\",\"title\":\"V{i}\"}}"))+"]}";
var yt523=MediaSources.ParseYouTubeMetadata(YtList(523),true);
Check(yt523.Aulas.Count==523&&!yt523.ConsultaLimitada&&MediaSources.InspectSummary(yt523).StartsWith("523 vídeo(s)"),"YouTube playlist with 523 videos is accepted");
var ytOver=MediaSources.ParseYouTubeMetadata(YtList(MediaSources.MaxPlaylistVideos+1),true);
Check(ytOver.Aulas.Count==MediaSources.MaxPlaylistVideos&&ytOver.ConsultaLimitada&&ytOver.Aulas[^1].Url.EndsWith(YtId(MediaSources.MaxPlaylistVideos))
    &&MediaSources.InspectSummary(ytOver).Contains("primeiros "+MediaSources.MaxPlaylistVideos),"Playlist above the limit lists the first videos and warns");
Check(!System.Text.Json.JsonSerializer.Serialize(ytOver).Contains("ConsultaLimitada"),"Limit flag is not saved in exported manifests");
var pageOver=MediaSources.ParsePageMetadata("{\"_type\":\"playlist\",\"title\":\"Canal\",\"entries\":["+string.Join(",",Enumerable.Range(1,MediaSources.MaxPlaylistVideos+1).Select(i=>$"{{\"url\":\"https://vimeo.com/{i}\",\"title\":\"A{i}\"}}"))+"]}","https://vimeo.com/canal",true);
Check(pageOver.Aulas.Count==MediaSources.MaxPlaylistVideos&&pageOver.ConsultaLimitada,"Page playlist above the limit lists the first videos");
var localOnly = new CourseManifest("Curso", null, new List<Lesson> { new(1, "Aula", ""), new(2, "Outra", "invalid") });
Check(CourseManifest.Validate(localOnly, organizeOnly: true).Aulas.Count == 2, "Organization ignores URL validation");
Invalid(() => CourseManifest.Validate(localOnly), "Network still requires valid URLs");
var cleanupRoot = Path.Combine(Path.GetTempPath(), "course-cleanup-" + Guid.NewGuid());
Directory.CreateDirectory(cleanupRoot);
try {
    var a = new Lesson(1, "Aula 1", "https://example.com/a.m3u8");
    var b = new Lesson(2, "Aula 2", "https://example.com/b.m3u8");
    var aw = DownloadWorkspace.Create(cleanupRoot, a);
    var bw = DownloadWorkspace.Create(cleanupRoot, b);
    var parent = Path.Combine(cleanupRoot, ".incompletos");
    Directory.CreateDirectory(Path.Combine(aw, "tmp"));
    File.WriteAllText(Path.Combine(aw, "tmp", "fragment.ts"), "done");
    File.WriteAllText(Path.Combine(bw, "partial.ts"), "pending");
    var final = Path.Combine(cleanupRoot, CourseManifest.FileStem(a) + ".mp4");
    File.WriteAllText(final, "completed video");
    DownloadWorkspace.Complete(cleanupRoot, a);
    Check(!Directory.Exists(aw) && File.ReadAllText(final) == "completed video", "Completed workspace removed without changing MP4");
    Check(Directory.Exists(bw) && File.Exists(Path.Combine(bw, "partial.ts")) && !DownloadWorkspace.Prune(cleanupRoot), "Pending fragments preserved");
    DownloadWorkspace.Complete(cleanupRoot, b);
    Check(!Directory.Exists(parent), "Last completed workspace removes parent");
    Directory.CreateDirectory(Path.Combine(parent, "old", "tmp"));
    Check(DownloadWorkspace.Prune(cleanupRoot) && !Directory.Exists(parent), "Old empty workspace pruned");
    var many = Enumerable.Range(1, 16).Select(i => new Lesson(i, "Parallel", $"https://example.com/{i}.m3u8")).ToArray();
    await Task.WhenAll(many.Select(l => Task.Run(() => {
        var workspace = DownloadWorkspace.Create(cleanupRoot, l);
        File.WriteAllText(Path.Combine(workspace, "temp.ts"), "data");
        DownloadWorkspace.Complete(cleanupRoot, l);
    })));
    Check(!Directory.Exists(parent), "Concurrent completions remove workspace safely");
} finally { Directory.Delete(cleanupRoot, true); }
var compileRoot = Path.Combine(Path.GetTempPath(), "course-compile-" + Guid.NewGuid());
Directory.CreateDirectory(compileRoot);
try {
    var a = new Lesson(1, "Primeira", "", Modulo: "Inicial");
    var b = new Lesson(2, "Segunda", "", Modulo: "Inicial");
    var c = new Lesson(3, "Terceira", "", Modulo: "Avançado");
    var manifest = new CourseManifest("Curso teste", null, [a,b,c]);
    var input = new List<CompilationInput> { new(c,Path.Combine(compileRoot,"c.mp4")),new(b,Path.Combine(compileRoot,"b.mp4")),new(a,Path.Combine(compileRoot,"a.mp4")) };
    Check(VideoCompiler.Plan(manifest,compileRoot,true,CompilationMode.Separate,input).Count == 0, "Separate mode unchanged");
    var grouped = VideoCompiler.Plan(manifest,compileRoot,true,CompilationMode.PerModule,input);
    Check(grouped.Count == 2 && grouped[0].Inputs.Select(i=>i.Lesson.Ordem).SequenceEqual(new[]{1,2}) && grouped[1].Inputs[0].Lesson.Ordem == 3, "Module compilation order");
    // Aulas soltas: o módulo separa os MP4 e a pasta das aulas não muda.
    var flat = new CourseManifest("Curso teste", null, [a with { Modulo = "Fundamentos" }, b with { Modulo = "Fundamentos " }, c with { Modulo = "Comunicação" }]) { SemSubpastas = true };
    var flatInput = flat.Aulas.Select(l => new CompilationInput(l, Path.Combine(compileRoot, l.Ordem + ".mp4"))).ToList();
    var flatJobs = VideoCompiler.Plan(flat, compileRoot, true, CompilationMode.PerModule, flatInput);
    Check(flatJobs.Select(j => Path.GetFileName(j.Output)).SequenceEqual(["001 - Fundamentos.mp4", "002 - Comunicação.mp4"]) && flatJobs[0].Inputs.Count == 2
        && flat.Aulas.All(l => flat.Destination(compileRoot, l, true).TrimEnd(Path.DirectorySeparatorChar) == compileRoot), "Modules split the MP4 per module without subfolders");
    Check(VideoCompiler.Describe(flat, CompilationMode.PerModule) == "2 MP4, um por módulo: Fundamentos (2 vídeos), Comunicação (1 vídeo)", "Union confirmation lists each module");
    var bare = flat with { Aulas = flat.Aulas.Select(l => l with { Modulo = null }).ToList() };
    Check(VideoCompiler.NeedsModules(bare, CompilationMode.PerModule) && !VideoCompiler.NeedsModules(bare, CompilationMode.WholeCourse)
        && !VideoCompiler.NeedsModules(bare with { Modulo = "Único" }, CompilationMode.PerModule) && !VideoCompiler.NeedsModules(flat, CompilationMode.PerModule), "Per-module union asks for modules only when the list has none");
    try { VideoCompiler.Plan(bare, compileRoot, true, CompilationMode.PerModule, flatInput); Check(false, "No whole course under per-module"); } catch (FormatException) { Check(true, "No whole course under per-module"); }
    var levelsRoot = Path.Combine(compileRoot, "niveis");
    CourseJson.Save(flat with { Aulas = flat.Aulas.Select(l => l with { Url = $"https://x/{l.Ordem}.m3u8" }).ToList() }, levelsRoot, true);
    foreach (var l in flat.Aulas) File.WriteAllText(Path.Combine(levelsRoot, CourseManifest.FileStem(l) + ".mp4"), "x");
    Check(LocalLibrary.Read(levelsRoot, true).Select(v => v.Lesson.Modulo).SequenceEqual(["Fundamentos", "Fundamentos", "Comunicação"]), "Videos loaded from the folder recover the modules from the course JSON");
    Directory.Delete(levelsRoot, true);
    var all = VideoCompiler.Plan(manifest,compileRoot,true,CompilationMode.WholeCourse,input).Single();
    Check(all.Inputs.Select(i=>i.Lesson.Ordem).SequenceEqual(new[]{1,2,3}) && Path.GetDirectoryName(all.Output) == Path.Combine(compileRoot,".compilados"), "Course compilation order and isolated output");
    try { await VideoCompiler.CompileAsync("unused",all,720,CancellationToken.None); Check(false,"Missing files blocked"); } catch(IOException) { Check(true,"Missing files blocked"); }
    if (Environment.GetEnvironmentVariable("COURSE_STUDIO_TEST_FFMPEG") is { Length: > 0 } ffmpeg)
    {
        async Task<string> Ffmpeg(params string[] args)
        {
            var info = new System.Diagnostics.ProcessStartInfo(ffmpeg) { UseShellExecute=false,RedirectStandardError=true,RedirectStandardOutput=true,CreateNoWindow=true };
            foreach(var arg in args) info.ArgumentList.Add(arg);
            using var proc = System.Diagnostics.Process.Start(info)!;
            var stdout=proc.StandardOutput.ReadToEndAsync(); var stderr=proc.StandardError.ReadToEndAsync();
            await proc.WaitForExitAsync(); var result=await stdout; var error=await stderr;
            if(proc.ExitCode!=0) throw new IOException(error);
            return result+"\n"+error;
        }
        await Ffmpeg("-v","error","-f","lavfi","-i","color=c=red:s=160x120:r=24:d=1","-f","lavfi","-i","sine=frequency=440:sample_rate=44100:duration=0.4","-c:v","libx264","-c:a","aac",input[2].Path);
        await Ffmpeg("-v","error","-f","lavfi","-i","color=c=blue:s=320x180:r=25:d=1","-c:v","libx264",input[1].Path);
        await Ffmpeg("-v","error","-f","lavfi","-i","color=c=green:s=240x160:r=30:d=1","-f","lavfi","-i","sine=frequency=660:sample_rate=48000:duration=2","-c:v","libx264","-c:a","aac",input[0].Path);
        var hashes = input.Select(i=>Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(i.Path)))).ToArray();
        await VideoCompiler.CompileAsync(ffmpeg,all,720,CancellationToken.None);
        // Decode both streams completely; read the container duration from FFmpeg's
        // input metadata rather than interpreting version-dependent progress timestamps.
        var diagnostic = await Ffmpeg("-hide_banner","-v","info","-i",all.Output,"-map","0:v:0","-map","0:a:0","-progress","pipe:1","-f","null","-");
        var durationLine=diagnostic.Split('\n').FirstOrDefault(l=>l.TrimStart().StartsWith("Duration:",StringComparison.Ordinal))??"";
        var duration=UploadPreflight.ParseDuration(durationLine);
        Console.WriteLine("Compiled fixture: "+durationLine.Trim());
        Check(duration.HasValue&&duration.Value.TotalSeconds>=2.8&&duration.Value.TotalSeconds<=3.3,"Real merged MP4 decodes with expected duration and audio");
        Check(input.Select(i=>Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(i.Path)))).SequenceEqual(hashes),"Original MP4 hashes unchanged");
        try { await VideoCompiler.CompileAsync(ffmpeg,all,720,CancellationToken.None); Check(false,"No overwrite"); } catch(IOException) { Check(true,"No overwrite"); }
        foreach(var job in grouped) await VideoCompiler.CompileAsync(ffmpeg,job,720,CancellationToken.None);
        Check(grouped.All(j=>ExistingVideos.IsUsable(j.Output)),"Real per-module compilation");
        foreach(var job in grouped)
        {
            var info=await Ffmpeg("-hide_banner","-v","info","-i",job.Output,"-map","0:v:0","-map","0:a:0","-f","null","-");
            var moduleDuration=UploadPreflight.ParseDuration(info);
            Check(moduleDuration.HasValue&&Math.Abs(moduleDuration.Value.TotalSeconds-job.Inputs.Count)<0.15,"Per-module duration preserved with short, long or absent audio");
        }
        Check(!Directory.EnumerateDirectories(Path.GetDirectoryName(all.Output)!, ".work-*").Any(),"Compilation workspaces removed");
        Check(LocalLibrary.Read(compileRoot,true).Count == 3,"Compiled videos excluded from local lesson list");
    }
} finally { Directory.Delete(compileRoot,true); }
Check(UploadOutcome.FromRemote("uploaded","processing")==UploadState.Received,"YouTube received is not processed");
Check(UploadOutcome.FromRemote("processed","succeeded")==UploadState.Processed,"YouTube processed");
Check(UploadOutcome.FromRemote("rejected",null)==UploadState.Rejected && UploadOutcome.Explain("length").Contains("Duração"),"YouTube rejection reason");
Check(UploadOutcome.FromRemote("failed","failed")==UploadState.Failed,"YouTube processing failure");
Check(UploadOutcome.IsDefiniteFailure("uploadLimitExceeded")&&!UploadOutcome.ContinueAfterUploadError("uploadLimitExceeded"),"Daily limit stops queue without retry");
Check(UploadOutcome.ContinueAfterUploadError("invalidTitle")&&!UploadOutcome.IsDefiniteFailure(null),"Only known metadata failures continue; uncertain result blocked");
Check(UploadSources.Blocked(true,1,true,true)==null&&UploadSources.Blocked(true,0,true,false) is {} missing&&missing.Contains("monte a fila")&&missing.Contains("público infantil")&&!missing.Contains("conecte o canal"),"Upload lists everything that is missing");
Check(UploadSources.FolderPrompt(0,null).StartsWith("A biblioteca desta janela está vazia.")&&UploadSources.FolderPrompt(2,"/cursos").Contains("Os 2 vídeos")&&UploadSources.FolderPrompt(2,"/cursos").Contains("/cursos"),"Empty library offers a folder");
{
    var rootA=Path.Combine(Path.GetTempPath(),"Curso A");var rootB=Path.Combine(Path.GetTempPath(),"Curso B");
    Check(LocalLibrary.SameFolder(rootA,rootA+Path.DirectorySeparatorChar)&&!LocalLibrary.SameFolder(rootA,rootB)&&!LocalLibrary.SameFolder(rootA,"inválida"),"Same folder ignores the final separator");
    Check(LocalLibrary.LeavesTable(rootA,rootB,false,[true,true])&&LocalLibrary.LeavesTable(rootA,rootB,true,[true,false]),"Downloaded course leaves the table with its folder");
    Check(!LocalLibrary.LeavesTable(rootA,rootB,false,[true,false])&&!LocalLibrary.LeavesTable(null,rootB,false,[true])&&!LocalLibrary.LeavesTable(rootA,rootA,true,[true])&&!LocalLibrary.LeavesTable(rootA,rootB,true,[]),"Pending or just imported lessons stay");
    var movedBase=Directory.CreateTempSubdirectory("studio-renomeada-").FullName;
    try
    {
        string gone=Path.Combine(movedBase,"antiga","curso"),renamed=Path.Combine(movedBase,"nova");Directory.CreateDirectory(renamed);
        File.WriteAllText(Path.Combine(renamed,"001 - Um.mp4"),"x");File.WriteAllText(Path.Combine(renamed,"b.mp4"),"x");
        var list=new CourseManifest("Curso",null,[new(1,"Um","https://exemplo/1"),new(2,"Dois","https://exemplo/2"),new(3,"Três","https://exemplo/3")]);
        Check(MovedFolder.Relocate(gone,renamed,Path.Combine(gone,"b.mp4"))==Path.Combine(renamed,"b.mp4")&&MovedFolder.Relocate(gone,renamed,Path.Combine(gone,"c.mp4"))==Path.Combine(gone,"c.mp4")&&MovedFolder.Relocate(gone,renamed,null)==null,"Renamed folder: linked files follow, missing ones stay as they are");
        Check(MovedFolder.KeepsTable(gone,renamed,list,[null,Path.Combine(gone,"b.mp4"),null],true)&&!MovedFolder.KeepsTable(gone,renamed,list,[null,null,null],true)&&!MovedFolder.KeepsTable(gone,movedBase,list,[null,Path.Combine(gone,"b.mp4"),null],true),"Renamed folder keeps the table only when most videos are there");
        Check(MovedFolder.NearestParent(gone)==movedBase&&MovedFolder.Prompt(gone).Contains(gone),"Renamed folder: the choice opens near the old one");
    }
    finally{Directory.Delete(movedBase,true);}
    Check(LocalLibrary.CourseName(Path.Combine(rootA,".compilados"))=="Curso A"&&LocalLibrary.CourseName(rootB)=="Curso B","Work folder uses the course folder name");
    Check(UploadSources.Leaves(false,Path.Combine(rootA,"1.mp4"),rootB)&&!UploadSources.Leaves(true,Path.Combine(rootA,"1.mp4"),rootB)&&!UploadSources.Leaves(false,Path.Combine(rootB,"M","1.mp4"),rootB),"Only videos from the previous folder leave the upload queue");
}
Check(UploadPreflight.IsLimit("uploadLimitExceeded")&&!UploadPreflight.IsLimit("invalidTitle"),"Upload limit classification");
var now=DateTimeOffset.UtcNow;
Check(UploadPreflight.SuggestedRetry("uploadLimitExceeded",now)==now.AddHours(24)&&UploadPreflight.SuggestedRetry("quotaExceeded",now)==null,"Channel cooldown is an estimate, API quota not guessed");
Check(UploadPreflight.Validate(100,TimeSpan.FromMinutes(15),false)==null&&UploadPreflight.Validate(100,TimeSpan.FromSeconds(901),false)!=null,"15 minute preflight");
Check(UploadPreflight.Validate(100,TimeSpan.FromHours(2),true)==null,"Verified long video allowed");
Check(UploadPreflight.Validate(100,TimeSpan.FromHours(2),false,"allowed")==null&&UploadPreflight.Validate(100,TimeSpan.FromHours(2),true,"longUploadsUnspecified")==null,"YouTube permission replaces the manual option");
Check(UploadPreflight.Validate(100,TimeSpan.FromHours(2),true,"eligible")!.Contains("Verificar canal")&&UploadPreflight.Validate(100,TimeSpan.FromHours(2),true,"disallowed")!=null&&UploadPreflight.Validate(100,TimeSpan.FromMinutes(5),false,"eligible")==null,"Unverified channel blocks only long videos");
Check(UploadOutcome.QueueDone([])=="Fila finalizada. Atualize a situação para acompanhar o processamento."&&UploadOutcome.QueueDone(["Motivo A"]).EndsWith("1 falha: Motivo A")&&UploadOutcome.QueueDone(["Motivo A","Motivo B"]).Contains("2 falhas"),"Queue result shows the failure reason");
Check(UploadPreflight.Validate(256_000_000_001L,TimeSpan.FromMinutes(1),true)!=null&&UploadPreflight.Validate(100,TimeSpan.FromHours(13),true)!=null,"Maximum file size and duration enforced");
Check(UploadPreflight.ParseDuration("  Duration: 00:15:10.25, start: 0.000000")==TimeSpan.FromSeconds(910.25)&&UploadPreflight.ParseDuration("Duration: N/A")==null,"FFmpeg duration parsing");
{
    var fresh=new NewPlaylists(failures=>failures<3?TimeSpan.Zero:null);fresh.Add("new");int calls=0;
    Task<int> Find(string id,int hidden){calls=0;return fresh.RunAsync(id,()=>++calls>hidden?Task.FromResult(calls):throw new KeyNotFoundException(),ex=>ex is KeyNotFoundException,CancellationToken.None);}
    async Task<bool> Missing(string id,int hidden){try{await Find(id,hidden);return false;}catch(KeyNotFoundException){return true;}}
    Check(NewPlaylists.IsRefusal(403)&&!NewPlaylists.IsRefusal(503)&&!NewPlaylists.IsRefusal(408)&&!NewPlaylists.IsRefusal(null),"Only a refusal proves that no playlist was created");
    Check(await Find("new",2)==3,"New playlist is retried until it appears");
    Check(await Missing("new",9)&&calls==4,"New playlist retries are limited");
    Check(await Missing("other",1)&&calls==1,"Other playlists fail at once");
    fresh.Seen("new");Check(!fresh.MayBeHidden("new")&&await Missing("new",1)&&calls==1,"Playlist already seen is gone when missing");
}
Check(UploadOutcome.Explain("playlistNotFound").Contains("Playlist não encontrada")&&!UploadOutcome.ContinueAfterUploadError("playlistNotFound"),"Missing playlist diagnostic");
var reversedPlaylist=new[]{new OrderedPlaylistItem("b","v2","002 - Module 2",0),new OrderedPlaylistItem("a","v1","001 - Module 1",1)};
var orderMoves=PlaylistOrdering.Plan(reversedPlaylist,i=>PlaylistOrdering.Number(i.Title));
Check(orderMoves.Count==1&&orderMoves[0]==new PlaylistMove("b",1),"Reverse playlist corrected");
Check(PlaylistOrdering.Number("010 - Aula")==10&&PlaylistOrdering.Number("Sem número")==null,"Numbered title parsing");
var mixedPlaylist=new[]{new OrderedPlaylistItem("c","3","003 - C",0),new OrderedPlaylistItem("x","x","Unnumbered",1),new OrderedPlaylistItem("b","2","002 - B",2),new OrderedPlaylistItem("y","y","Other",3),new OrderedPlaylistItem("a","1","001 - A",4)};
var moves=PlaylistOrdering.Plan(mixedPlaylist,i=>PlaylistOrdering.Number(i.Title));
var actual=mixedPlaylist.Select(i=>i.Id).ToList();
foreach(var move in moves){actual.Remove(move.Id);actual.Insert(move.Position,move.Id);}
Check(actual.SequenceEqual(new[]{"a","x","b","y","c"})&&moves.All(m=>m.Id!="x"&&m.Id!="y"),"Playlist preserves unrelated positions");
Check(PlaylistOrdering.Plan(mixedPlaylist,i=>null).Count==0,"No numbered entries leaves playlist unchanged");
Check(UploadOutcome.Explain("manualSortRequired").Contains("classificação manual"),"Manual ordering diagnostic");
Check(TableCleanup.LibraryBlocker(true,0)!=null&&TableCleanup.LibraryBlocker(false,2)!=null&&TableCleanup.LibraryBlocker(false,0)==null,"Clear table blocked while downloads run");
Check(TableCleanup.LibraryPrompt(5,2).Contains("nenhum vídeo baixado")&&TableCleanup.LibraryPrompt(5,2).Contains("2 vídeo(s)")&&!TableCleanup.LibraryPrompt(5,0).Contains("Atenção"),"Clear table prompt keeps files");
Check(TableCleanup.QueuePrompt(4,3).Contains("não é publicado de novo")&&TableCleanup.SameFile("/a.mp4",10,5,"/a.mp4",10,5)&&!TableCleanup.SameFile("/a.mp4",10,5,"/a.mp4",11,5)&&!TableCleanup.SameFile("/a.mp4",0,0,"/a.mp4",0,0),"Cleared queue recognizes the same sent file");
var removedVideos=new HashSet<string>{"v1"};
var deletionReconciled=false;
await PlaylistCleanup.DeleteAndReconcileAsync(_=>Task.CompletedTask,()=>deletionReconciled=true,CancellationToken.None);
Check(deletionReconciled,"Confirmed playlist deletion immediately reconciles local view without a second API query");
deletionReconciled=false;
try
{
    await PlaylistCleanup.DeleteAndReconcileAsync(_=>Task.FromException(new IOException("synthetic failure")),()=>deletionReconciled=true,CancellationToken.None);
    throw new InvalidOperationException("Deletion failure accepted");
}
catch(IOException){}
Check(!deletionReconciled,"Failed playlist deletion preserves local view");
Check(PlaylistCleanup.Detaches("pl","v1","pl",removedVideos)&&!PlaylistCleanup.Detaches("pl","v2","pl",removedVideos)&&!PlaylistCleanup.Detaches("other","v1","pl",removedVideos)&&PlaylistCleanup.Detaches("pl",null,"pl",null),"Playlist removal detaches only affected rows");
Check(PlaylistCleanup.DeletePrompt("Curso",3).Contains("não pode ser recuperada")&&PlaylistCleanup.Explain("insufficientPermissions","x").Contains("Renovar permissões")&&PlaylistCleanup.Explain("other","x")=="x","Playlist delete prompt and permission hint");
Check(UpdateInstaller.LinuxTerminals.Contains("/usr/bin/ptyxis")&&UpdateInstaller.TerminalExecFlag("/usr/bin/ptyxis")=="--"&&UpdateInstaller.TerminalExecFlag("/usr/bin/kgx")=="--"&&UpdateInstaller.TerminalExecFlag("/usr/bin/konsole")=="-e"&&UpdateInstaller.TerminalExecFlag("/usr/bin/xfce4-terminal")=="-x","Linux updater opens Konsole, GNOME Terminal, Ptyxis, Console, Xfce or xterm");
Check(UpdateInstaller.LinuxTerminals.Contains("/usr/bin/mate-terminal")&&UpdateInstaller.TerminalExecFlag("/usr/bin/mate-terminal")=="-x"&&UpdateInstaller.LinuxTerminals[^1]=="/usr/bin/x-terminal-emulator"&&UpdateInstaller.TerminalExecFlag("/usr/bin/x-terminal-emulator")=="-e","Linux updater opens MATE Terminal and falls back to the system default terminal");
using(var configStream=new MemoryStream(System.Text.Encoding.UTF8.GetBytes("""{"installed":{"client_id":"test.apps.googleusercontent.com","client_secret":"fake-desktop"}}""")))
    Check(DesktopOAuthConfig.Parse(configStream).ClientId=="test.apps.googleusercontent.com","Desktop OAuth config accepted");
using(var webStream=new MemoryStream(System.Text.Encoding.UTF8.GetBytes("""{"web":{"client_id":"test.apps.googleusercontent.com","client_secret":"fake-web"}}""")))
    try{DesktopOAuthConfig.Parse(webStream);Check(false,"Web OAuth rejected");}catch(FormatException){Check(true,"Web OAuth rejected");}
foreach(var bad in new[]{"123-abc.apps.googleusercontent.com","","{}","[]","""{"installed":{}}""","""{"web":{"client_id":"test.apps.googleusercontent.com","client_secret":"fake-web"}}"""})
{
    using(var bundle=new MemoryStream(System.Text.Encoding.UTF8.GetBytes(bad)))Check(DesktopOAuthConfig.FromBundle(bundle)==null,"Malformed bundled OAuth config is ignored: "+bad);
    // O pacote publicado com o segredo incompleto (v1.1.88) deixava "Conectar com Google" sem funcionar em toda instalação nova.
    using(var bundle=new MemoryStream(System.Text.Encoding.UTF8.GetBytes(bad)))try{DesktopOAuthConfig.VerifyBundle(bundle);Check(false,"Package with a malformed OAuth config accepted");}catch(InvalidDataException ex){Check(!ex.Message.Contains(bad.Length>0?bad:"\0",StringComparison.Ordinal),"Package with a malformed OAuth config is refused");}
}
var updateBytes=System.Text.Encoding.UTF8.GetBytes("synthetic package");
var digest=Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(updateBytes)).ToLowerInvariant();
var assetName="CourseDownloaderStudio-linux-x64.tar.gz";
var releaseJson=System.Text.Json.JsonSerializer.Serialize(new{draft=false,prerelease=false,tag_name="v2.0.0",assets=new[]{new{name=assetName,state="uploaded",browser_download_url=ReleaseUpdater.ReleasesPage+"/download/v2.0.0/"+assetName,digest="sha256:"+digest,size=updateBytes.Length}}});
var update=ReleaseUpdater.ParseRelease(releaseJson,new Version(1,1,0),assetName);
Check(update?.Version==new Version(2,0,0),"New official release selected");
var canonicalAsset=ReleaseUpdater.CanonicalAsset(assetName);
var canonicalJson=releaseJson.Replace(assetName,canonicalAsset);
Check(canonicalAsset=="video-downloader-studio-linux-x64.tar.gz","Canonical release name");
Check(ReleaseUpdater.ParseRelease(canonicalJson,new Version(1,1,0),assetName)?.AssetName==canonicalAsset,"Canonical asset recognized");
Check(ReleaseUpdater.ParseRelease(releaseJson,new Version(1,1,0),canonicalAsset)?.AssetName==assetName,"Legacy asset fallback");
var both=releaseJson[..^2]+","+canonicalJson.Split("[",2)[1];
Check(ReleaseUpdater.ParseRelease(both,new Version(1,1,0),assetName)?.AssetName==canonicalAsset,"Prefer canonical when both names exist");
Check(ReleaseUpdater.CanonicalAsset("CourseDownloaderStudio-unknown.zip")=="CourseDownloaderStudio-unknown.zip","Unknown asset not aliased");
Check(PortableUpdateInstaller.Supported(canonicalAsset)==OperatingSystem.IsLinux(),"Canonical portable installer");
Check(UpdateInstaller.Supported("video-downloader-studio-linux-x64-single")==OperatingSystem.IsLinux(),"Canonical single installer");

var renamedRelease=releaseJson.Replace(ReleaseUpdater.ReleasesPage,ReleaseUpdater.LegacyReleasesPage);
var renamedUpdate=ReleaseUpdater.ParseRelease(renamedRelease,new Version(1,1,0),assetName);
Check(renamedUpdate?.Version==new Version(2,0,0)&&renamedUpdate.DownloadUrl.AbsoluteUri.StartsWith(ReleaseUpdater.LegacyReleasesPage+"/download/",StringComparison.Ordinal),"Legacy repository URL preserves release discovery");
try{ReleaseUpdater.ParseRelease(renamedRelease.Replace("victoralecrim11/course-downloader-studio","untrusted/course-downloader-studio"),new Version(1,1,0),assetName);Check(false,"Other repository rejected");}catch(IOException){Check(true,"Other repository rejected");}
Check(ReleaseUpdater.ParseRelease(releaseJson,new Version(2,0,0),assetName)==null,"No downgrade or reinstall");
Check(ReleaseUpdater.ParseRelease(releaseJson.Replace("\"prerelease\":false","\"prerelease\":true"),new Version(1,1,0),assetName)==null,"Prerelease ignored");
Check(ReleaseUpdater.ParseRelease(releaseJson,new Version(1,1,0),"another-package")==null,"Incompatible package ignored");
try{ReleaseUpdater.ParseRelease(releaseJson.Replace("github.com","example.com"),new Version(1,1,0),assetName);Check(false,"External release rejected");}catch(IOException){Check(true,"External release rejected");}
try{ReleaseUpdater.ParseRelease(releaseJson.Replace("sha256:","md5:"),new Version(1,1,0),assetName);Check(false,"Missing digest rejected");}catch(IOException){Check(true,"Missing digest rejected");}
var checkVersion=new Version(1,1,1);
async Task<ReleaseCheckResult> CheckReleaseResponse(System.Net.HttpStatusCode status,string body="",bool exhausted=false)
{
    using var client=new System.Net.Http.HttpClient(new SyntheticReleaseHandler(status,body,exhausted));
    return await ReleaseUpdater.CheckAsync(checkVersion,assetName,CancellationToken.None,client);
}
Check((await CheckReleaseResponse(System.Net.HttpStatusCode.NotFound)).State==ReleaseCheckState.NoPublishedRelease,"Release absence is not network failure");
var limited=await CheckReleaseResponse(System.Net.HttpStatusCode.Forbidden,exhausted:true);
Check(limited.State==ReleaseCheckState.RateLimited&&limited.RetryAt>DateTimeOffset.UtcNow,"GitHub rate limit and reset distinguished");
Check((await CheckReleaseResponse(System.Net.HttpStatusCode.TooManyRequests)).State==ReleaseCheckState.RateLimited,"HTTP 429 rate limit recognized");
Check((await CheckReleaseResponse(System.Net.HttpStatusCode.Forbidden)).State==ReleaseCheckState.AccessDenied,"Other forbidden response distinguished");
Check((await CheckReleaseResponse(System.Net.HttpStatusCode.ServiceUnavailable)).State==ReleaseCheckState.ServiceUnavailable,"GitHub service outage distinguished");
Check((await CheckReleaseResponse(System.Net.HttpStatusCode.OK,"invalid-json")).State==ReleaseCheckState.InvalidResponse,"Invalid release metadata rejected");
Check((await CheckReleaseResponse(System.Net.HttpStatusCode.OK,releaseJson)).State==ReleaseCheckState.Available,"Official compatible update discovered");
Check((await CheckReleaseResponse(System.Net.HttpStatusCode.OK,releaseJson.Replace("v2.0.0","v1.1.1"))).State==ReleaseCheckState.NoCompatibleUpdate,"Same version not offered");
await UpdateCheckTests.RunAsync(Check);
var updateDir=Path.Combine(Path.GetTempPath(),"studio-update-test-"+Guid.NewGuid());
Directory.CreateDirectory(updateDir);
try
{
    using var fakeClient=new System.Net.Http.HttpClient(new SyntheticUpdateHandler(updateBytes));
    var downloaded=await ReleaseUpdater.DownloadAsync(update!,updateDir,null,CancellationToken.None,fakeClient);
    Check(File.ReadAllBytes(downloaded).SequenceEqual(updateBytes),"Verified update saved");
    await UpdateInstaller.VerifyFileAsync(update!,downloaded,CancellationToken.None);
    Check(true,"Installer revalidates the downloaded package");
    try{await UpdateInstaller.VerifyFileAsync(update! with{Sha256=new string('0',64)},downloaded,CancellationToken.None);Check(false,"Installer rejects modified package");}
    catch(IOException){Check(true,"Installer rejects modified package");}
    try{await UpdateInstaller.VerifyFileAsync(update! with{Size=updateBytes.Length+1},downloaded,CancellationToken.None);Check(false,"Installer rejects wrong size");}
    catch(IOException){Check(true,"Installer rejects wrong size");}
    Check(!UpdateInstaller.Supported("CourseDownloaderStudio-win-x64-multi.zip")&&!UpdateInstaller.Supported("CourseDownloaderStudio-linux-x64.tar.gz"),"Multi-file portable packages use a separate installer");
    Check(UpdateInstaller.Supported("CourseDownloaderStudio-win-x64-single.exe")==OperatingSystem.IsWindows()&&
        UpdateInstaller.Supported("CourseDownloaderStudio-linux-x64.pkg.tar.zst")==OperatingSystem.IsLinux()&&
        UpdateInstaller.Supported("CourseDownloaderStudio-linux-amd64.deb")==OperatingSystem.IsLinux()&&
        UpdateInstaller.Supported("CourseDownloaderStudio-linux-x64.AppImage")==OperatingSystem.IsLinux()&&
        UpdateInstaller.Supported("CourseDownloaderStudio-linux-x64-single")==OperatingSystem.IsLinux(),"Only supported platform packages can be installed");
    try{await UpdateInstaller.PrepareAsync(update!,downloaded,CancellationToken.None);Check(false,"Unsupported package cannot be staged");}
    catch(IOException){Check(true,"Unsupported package cannot be staged");}

    try{await ReleaseUpdater.DownloadAsync(update!,updateDir,null,CancellationToken.None,fakeClient);Check(false,"No overwrite update");}catch(IOException){Check(true,"No overwrite update");}
    File.Delete(downloaded);
    var renamedFile=await ReleaseUpdater.DownloadAsync(renamedUpdate!,updateDir,null,CancellationToken.None,fakeClient);
    Check(File.ReadAllBytes(renamedFile).SequenceEqual(updateBytes),"Verified download from legacy repository");
    File.Delete(renamedFile);
    try{await ReleaseUpdater.DownloadAsync(update! with{Sha256=new string('0',64)},updateDir,null,CancellationToken.None,fakeClient);Check(false,"Corrupt update refused");}catch(IOException){Check(!Directory.EnumerateFileSystemEntries(updateDir).Any(),"Corrupt update refused and staging cleaned");}
    var stage=await ReleaseUpdater.StageAsync(update!,updateDir,null,CancellationToken.None,fakeClient);
    Check(!stage.Reused&&stage.Path==Path.Combine(updateDir,"CourseDownloaderStudio-v2.0.0",assetName),"Version-specific staging");
    using var offline=new System.Net.Http.HttpClient(new SyntheticUpdateHandler([]));
    var cached=await ReleaseUpdater.StageAsync(update!,updateDir,null,CancellationToken.None,offline);
    Check(cached.Reused&&cached.Path==stage.Path,"Verified cached package reused without network");
    File.WriteAllBytes(stage.Path,[1,2,3]);
    try{await ReleaseUpdater.StageAsync(update!,updateDir,null,CancellationToken.None,fakeClient);Check(false,"Corrupt staged package rejected");}catch(IOException){Check(File.ReadAllBytes(stage.Path).SequenceEqual(new byte[]{1,2,3}),"Corrupt staged package rejected without overwrite");}
    var v3=update! with{Version=new Version(3,0,0),DownloadUrl=new Uri(ReleaseUpdater.ReleasesPage+"/download/v3.0.0/"+assetName)};
    var stage3=await ReleaseUpdater.StageAsync(v3,updateDir,null,CancellationToken.None,fakeClient);
    Check(stage3.Path!=stage.Path&&File.Exists(stage.Path),"Different release does not overwrite earlier package");
    var oldFolder=Path.GetDirectoryName(stage.Path)!;
    var knownOldPackage=Path.Combine(oldFolder,"CourseDownloaderStudio-linux-x64.pkg.tar.zst");
    File.WriteAllBytes(knownOldPackage,[1,2,3]);
    var unrelated=Path.Combine(oldFolder,"keep-me.txt");
    File.WriteAllText(unrelated,"user data");
    ReleaseUpdater.PruneOldCachedPackages(updateDir,new Version(3,0,0,0));
    Check(!File.Exists(knownOldPackage)&&File.Exists(unrelated)&&File.Exists(stage3.Path),"Cleanup removes only obsolete managed installers, not unrelated files or the current version");

}
finally{Directory.Delete(updateDir,true);}
var textListRoot=Directory.CreateTempSubdirectory("studio-text-list-").FullName;
try
{
    var path=Path.Combine(textListRoot,"aulas.TXT");
    var text="Introdução | https://example.com/a.m3u8\nConclusão | https://example.com/b.m3u8";
    File.WriteAllText(path,text,new System.Text.UTF8Encoding(true));
    var loaded=StudioHelp.ReadTextList(path);
    Check(loaded==text&&CourseManifest.FromText(loaded,"Curso").Aulas.Count==2,"TXT editor preserves UTF-8 titles and imports valid lessons");
    try{StudioHelp.ReadTextList(Path.Combine(textListRoot,"aulas.csv"));Check(false,"TXT loader rejects other extensions");}
    catch(FormatException){Check(true,"TXT loader rejects other extensions");}
}
finally{Directory.Delete(textListRoot,true);}
CourseCaptureTests.Run(Check);
CourseTracksTests.Run(Check);
SavedTableTests.Run(Check);
OverallProgressTests.Run(Check);
DroppedFilesTests.Run(Check);
TabShortcutsTests.Run(Check);
await UpdateInstallerTests.RunAsync(Check);
await PortableUpdateTests.RunAsync(Check);
await QueueTests.RunAsync(Check);
await EngineOutputTests.RunAsync(Check);
await OutputFormatTests.RunAsync(Check);
await SpeedTests.RunAsync(Check);
await UploadTransferTests.RunAsync(Check);
ExistingVideosTests.Run(Check);
LessonOrderTests.Run(Check);
WindowFitTests.Run(Check);
await BackgroundModeTests.Run(Check);
await UnitedDownloadsTests.RunAsync(Check);
await LiveStreamTests.RunAsync(Check);
await HeaderProbeTests.RunAsync(Check);
DownloadFailureTests.Run(Check);
await YouTubePaceTests.RunAsync(Check);
FailureReportTests.Run(Check);
LinuxInputMethodTests.Run(Check);
SearchAndPackageTests.Run(Check);
await PageSourceTests.RunAsync(Check);
Console.WriteLine($"{count} testes passaram.");
sealed class SyntheticUpdateHandler(byte[] data):System.Net.Http.HttpMessageHandler
{
    protected override Task<System.Net.Http.HttpResponseMessage> SendAsync(System.Net.Http.HttpRequestMessage request,CancellationToken cancellationToken)
        =>Task.FromResult(new System.Net.Http.HttpResponseMessage(System.Net.HttpStatusCode.OK){Content=new System.Net.Http.ByteArrayContent(data)});
}

sealed class SyntheticReleaseHandler(System.Net.HttpStatusCode status,string body,bool exhausted):System.Net.Http.HttpMessageHandler
{
    protected override Task<System.Net.Http.HttpResponseMessage> SendAsync(System.Net.Http.HttpRequestMessage request,CancellationToken cancellationToken)
    {
        var result=new System.Net.Http.HttpResponseMessage(status){Content=new System.Net.Http.StringContent(body)};
        if(exhausted)
        {
            result.Headers.TryAddWithoutValidation("X-RateLimit-Remaining","0");
            result.Headers.TryAddWithoutValidation("X-RateLimit-Reset",DateTimeOffset.UtcNow.AddMinutes(15).ToUnixTimeSeconds().ToString());
        }
        return Task.FromResult(result);
    }
}
