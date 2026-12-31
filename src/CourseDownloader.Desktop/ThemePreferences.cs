using System.IO;
using System.Windows;
using System.Windows.Media;

namespace CourseDownloader.Desktop;

internal static class ThemePreferences
{
    private static string PreferencePath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "CourseDownloaderStudio", "theme.txt");

    public static bool Load()
    {
        try { return File.Exists(PreferencePath) && File.ReadAllText(PreferencePath).Trim() == "dark"; }
        catch (IOException) { return false; }
        catch (UnauthorizedAccessException) { return false; }
    }

    public static void Save(bool dark)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(PreferencePath)!);
            File.WriteAllText(PreferencePath, dark ? "dark" : "light");
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    public static void Apply(bool dark)
    {
        // Keep native Fluent for system controls; Studio templates own their rendered palette.
        // Application theme API is marked experimental by WPF in .NET 10.
#pragma warning disable WPF0001
        Application.Current.ThemeMode = dark ? ThemeMode.Dark : ThemeMode.Light;
#pragma warning restore WPF0001
        void Brush(string key, string value)
        {
            var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(value));
            brush.Freeze();
            Application.Current.Resources[key] = brush;
        }
        Brush("StudioBackground", dark ? "#111827" : "#E9EDF2");
        Brush("StudioSurface", dark ? "#1E293B" : "#F2F4F7");
        // O Fluent do WPF pinta de branco fixo (ControlLightColor) o fundo de toda DataGrid desativada, até no tema escuro.
        Application.Current.Resources["ControlLightColor"] = ((SolidColorBrush)Application.Current.Resources["StudioSurface"]).Color;
        Brush("StudioText", dark ? "#F1F5F9" : "#182536");
        Brush("StudioMuted", dark ? "#CBD5E1" : "#475569");
        Brush("StudioBorder", dark ? "#64748B" : "#AAB6C5");
        Brush("StudioFocus", dark ? "#93C5FD" : "#1D4ED8");
        Brush("StudioDisabledSurface", dark ? "#273345" : "#E3E8EE");
        Brush("StudioAlternate", dark ? "#263449" : "#E3E8EE");
        Brush("StudioHeader", dark ? "#0B1220" : "#192337");
        Brush("StudioPrimary", dark ? "#284B8C" : "#D8E4FF");
        Brush("StudioPrimaryText", dark ? "#FFFFFF" : "#172554");
        Brush("StudioActionBlue", "#1D4ED8");
        Brush("StudioActionGreen", "#047857");
        Brush("StudioActionRed", "#B91C1C");
        Brush("StudioActionPurple", "#6D28D9");
        Brush("StudioActionAmber", "#92400E");
    }
}
