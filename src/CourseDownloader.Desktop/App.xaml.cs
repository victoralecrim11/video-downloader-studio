using System.IO;
using System.Windows;

namespace CourseDownloader.Desktop;

public partial class App : Application
{
    private System.Threading.Mutex? uiMutex;
    private CourseDownloader.Core.SingleInstance? instance;
    /// <summary>O Windows está encerrando a sessão: fechar não pode mandar para o segundo plano.</summary>
    internal static new bool SessionEnding { get; private set; }
    protected override void OnSessionEnding(SessionEndingCancelEventArgs e) { SessionEnding = true; base.OnSessionEnding(e); }
    protected override void OnStartup(StartupEventArgs e)
    {
        if (NativeInbox.IsInvocation(e.Args)) { NativeInbox.Run(Console.OpenStandardInput(), Console.OpenStandardOutput()); Shutdown(0); return; }
        if (e.Args.Contains("--verify-package", StringComparer.Ordinal))
        {
            // Headless packaging check: no downloads or UI interaction.
            try
            {
                EnginePaths.VerifyExternalPackage();
                LicenseNotices.Verify();
                CourseDownloader.Core.DesktopOAuthConfig.VerifyBundle(typeof(App).Assembly);
                Shutdown(0);
            }
            catch (Exception ex)
            {
                System.Diagnostics.Trace.WriteLine(ex);
                if (Environment.GetEnvironmentVariable("COURSE_STUDIO_TEST_LOG") is { Length: > 0 } log) File.WriteAllText(log, ex.ToString());
                Shutdown(1);
            }
            return;
        }
        if (e.Args.Contains("--verify-engines", StringComparer.Ordinal))
        {
            try
            {
                var paths=EnginePaths.Resolve();
                EnginePaths.VerifyExecutable(paths.Downloader,"--version");
                EnginePaths.VerifyExecutable(paths.FFmpeg,"-version");
                Shutdown(0);
            }
            catch(Exception ex)
            {
                if(Environment.GetEnvironmentVariable("COURSE_STUDIO_TEST_LOG") is { Length: > 0 } log)File.WriteAllText(log,ex.Message);
                Shutdown(1);
            }
            return;
        }
        if (e.Args.Contains("--verify-import", StringComparer.Ordinal))
        {
            var file = Path.Combine(Path.GetTempPath(), "course-studio-import-" + Guid.NewGuid().ToString("N") + ".txt");
            try
            {
                File.WriteAllText(file, "Aula 1 | https://example.com/a.m3u8\nAula 2 | https://example.com/b.m3u8");
                var window = new MainWindow { ShowInTaskbar = false, Width = 1250, Height = 800, WindowState = WindowState.Normal };
                MainWindow = window;
                window.Show();
                window.VerifyImportRendering(file);
                Shutdown(0);
            }
            catch (Exception ex)
            {
                System.Diagnostics.Trace.WriteLine(ex);
                if (Environment.GetEnvironmentVariable("COURSE_STUDIO_TEST_LOG") is { Length: > 0 } log) File.WriteAllText(log, ex.ToString());
                Shutdown(1);
            }
            finally { if (File.Exists(file)) File.Delete(file); }
            return;
        }
        uiMutex=new System.Threading.Mutex(true,@"Local\CourseDownloaderStudio.PersistentSession",out var first);
        if(!first&&CourseDownloader.Core.SingleInstance.AskToOpen(CourseDownloader.Core.SingleInstance.ChannelName,TimeSpan.FromSeconds(2))){uiMutex.Dispose();uiMutex=null;Shutdown(0);return;}
        if(!first){MessageBox.Show("O Studio já está aberto. Para baixar em outra pasta ao mesmo tempo, use o botão Nova janela na janela existente.");uiMutex.Dispose();uiMutex=null;Shutdown(0);return;}
        base.OnStartup(e);
        var main=new MainWindow(); MainWindow=main; main.Show(); main.InitializeYouTube(); _=main.WatchUpdatesAsync();
        // O ícone de segundo plano pode estar escondido: abrir de novo traz o Studio de volta.
        instance=CourseDownloader.Core.SingleInstance.Listen(CourseDownloader.Core.SingleInstance.ChannelName,()=>Dispatcher.BeginInvoke(main.ShowAgain));
        main.Closed+=(_,_)=>{instance.Dispose();main.EndBackground();};
    }
    protected override void OnExit(ExitEventArgs e){if(uiMutex!=null){uiMutex.ReleaseMutex();uiMutex.Dispose();}base.OnExit(e);}
}