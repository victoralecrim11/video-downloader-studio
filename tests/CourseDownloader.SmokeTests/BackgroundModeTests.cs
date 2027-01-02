using CourseDownloader.Core;

/// <summary>Segundo plano: textos do ícone e reabertura pelo atalho do programa.</summary>
internal static class BackgroundModeTests
{
    public static async Task Run(Action<bool, string> check)
    {
        check(BackgroundMode.Describe(BackgroundWork.Capture | BackgroundWork.Download | BackgroundWork.Upload) == "capturando vídeos, baixando vídeos e enviando ao YouTube"
            && BackgroundMode.Tip(BackgroundWork.Capture) == "Video Downloader Studio: capturando vídeos"
            && BackgroundMode.Tip(BackgroundWork.None).EndsWith("trabalho terminado", StringComparison.Ordinal), "Background icon describes the running work");
        // O Windows corta a dica do ícone em 127 caracteres.
        check(BackgroundMode.Tip((BackgroundWork)15).Length <= 127, "Background icon tip fits the Windows limit");

        var channel = "studio-test-" + Guid.NewGuid().ToString("N")[..12];
        check(!SingleInstance.AskToOpen(channel, TimeSpan.FromMilliseconds(100)), "Without a running Studio the program opens normally");
        using var asked = new SemaphoreSlim(0);
        var instance = SingleInstance.Listen(channel, () => asked.Release());
        for (var i = 0; i < 2; i++)
            check(SingleInstance.AskToOpen(channel, TimeSpan.FromSeconds(5)) && await asked.WaitAsync(TimeSpan.FromSeconds(5)), "Opening the program again shows the running Studio");
        instance.Dispose();
        await Task.Delay(200);
        check(!SingleInstance.AskToOpen(channel, TimeSpan.FromMilliseconds(100)), "A closed Studio no longer answers");
    }
}
