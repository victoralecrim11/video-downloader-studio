namespace CourseDownloader.Core;

/// <summary>
/// Com o IBus (padrão no GNOME e no Linux Mint), o Avalonia 11.3 perde as teclas de acento: "´" + "a" não escreve nada.
/// Sem a ponte com o IBus, o próprio X11 compõe os acentos.
/// </summary>
public static class LinuxInputMethod
{
    /// <summary>Falso quando o Avalonia escolheria o IBus. Quem definir AVALONIA_IM_MODULE mantém a própria escolha.</summary>
    public static bool Enabled(Func<string,string?> variable)
    {
        if(!string.IsNullOrEmpty(variable("AVALONIA_IM_MODULE")))return true;
        // Mesma ordem do Avalonia: o primeiro módulo conhecido vale; só sem nenhum deles é que o XMODIFIERS decide.
        foreach(var name in new[]{"GTK_IM_MODULE","QT_IM_MODULE"})
            switch(variable(name))
            {
                case "ibus":return false;
                case "fcitx" or "fcitx5" or "none":return true;
            }
        var modifiers=variable("XMODIFIERS")??"";
        var start=modifiers.IndexOf("@im=",StringComparison.Ordinal);
        return start<0||modifiers[(start+4)..].Split('@')[0]!="ibus";
    }
}
