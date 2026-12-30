using CourseDownloader.Core;

/// <summary>Acentos no Linux: o Avalonia não pode usar a ponte com o IBus, que engole as teclas de acento.</summary>
static class LinuxInputMethodTests
{
    public static void Run(Action<bool, string> check)
    {
        static bool Enabled(params (string Name, string Value)[] variables) =>
            LinuxInputMethod.Enabled(name => variables.FirstOrDefault(v => v.Name == name).Value);
        check(!Enabled(("GTK_IM_MODULE", "ibus")) && !Enabled(("QT_IM_MODULE", "ibus")) && !Enabled(("XMODIFIERS", "@im=ibus"))
            && !Enabled(("GTK_IM_MODULE", "xim"), ("XMODIFIERS", "@im=ibus")), "IBus não engole as teclas de acento");
        check(Enabled() && Enabled(("XMODIFIERS", "@im=fcitx")) && Enabled(("GTK_IM_MODULE", "fcitx"), ("XMODIFIERS", "@im=ibus")), "Fcitx e sistema sem método de entrada não mudam");
        check(Enabled(("AVALONIA_IM_MODULE", "ibus"), ("XMODIFIERS", "@im=ibus")), "AVALONIA_IM_MODULE continua valendo");
    }
}
