using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.Themes.Fluent;
using Avalonia.Media;
using Avalonia.Markup.Xaml.Styling;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Primitives;
using System.Reflection;
using Avalonia.Markup.Xaml.MarkupExtensions;

namespace CourseDownloader.AvaloniaDesktop;
internal static class Program
{
    internal static bool VerifyUi;
    internal static Version AppVersion { get; }=Version.Parse(typeof(Program).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>().Single(a=>a.Key=="StudioVersion").Value!);
    [STAThread]
    public static int Main(string[] args)
    {
        if(NativeInbox.IsInvocation(args))
        {
            NativeInbox.Run(Console.OpenStandardInput(),Console.OpenStandardOutput());return 0;
        }
        if(args.Contains("--version",StringComparer.Ordinal)){Console.WriteLine(AppVersion.ToString(3));return 0;}
        if(args.Contains("--verify-package",StringComparer.Ordinal))
        {
            try
            {
                if(!string.IsNullOrEmpty(typeof(Program).Assembly.Location))throw new InvalidDataException("Esperado executável single-file.");
                CourseDownloader.Desktop.LicenseNotices.Verify();
                CourseDownloader.Core.DesktopOAuthConfig.VerifyBundle(typeof(Program).Assembly);
                if(typeof(Program).Assembly.GetName().Version?.ToString(3)!=AppVersion.ToString(3))throw new InvalidDataException("Versão do assembly e versão do Studio divergentes.");
                if(Path.GetFileName(Environment.ProcessPath) is ("CourseDownloaderStudio-linux-x64-single" or "video-downloader-studio-linux-x64-single") && CourseDownloader.Core.ReleaseUpdater.CurrentAsset()!="video-downloader-studio-linux-x64-single")throw new InvalidDataException("Atualizador não reconheceu o formato single-file.");
                Console.WriteLine("PASS: single-file Linux and embedded license notices");return 0;
            }
            catch(Exception ex){Console.Error.WriteLine(ex.Message);return 1;}
        }
        if(args.Contains("--verify-vault",StringComparer.Ordinal))
        {
            try{LinuxSecrets.VerifyVault();return 0;}
            catch(Exception ex){Console.Error.WriteLine(ex.Message);return 1;}
        }
        VerifyUi = args.Contains("--verify-ui");
        // O ícone de segundo plano pode estar escondido: abrir de novo traz o Studio de volta.
        if(!VerifyUi&&CourseDownloader.Core.SingleInstance.AskToOpen(CourseDownloader.Core.SingleInstance.ChannelName,TimeSpan.FromMilliseconds(150)))return 0;
        using var single=new Mutex(true,"CourseDownloaderStudio.Avalonia.UI",out var first);
        if(!first&&!VerifyUi){Console.Error.WriteLine("Studio já está aberto.");return 1;}
        return AppBuilder.Configure<StudioApp>().UsePlatformDetect().LogToTrace()
            .With(new X11PlatformOptions{EnableIme=CourseDownloader.Core.LinuxInputMethod.Enabled(Environment.GetEnvironmentVariable)})
            .StartWithClassicDesktopLifetime(args);
    }
}
public sealed class StudioApp : Application
{
    public override void Initialize()
    {
        var theme=new FluentTheme();
        theme.Palettes[ThemeVariant.Dark]=new ColorPaletteResources
        {
            Accent=Color.Parse("#38BDF8"),RegionColor=Color.Parse("#111827"),
            AltHigh=Color.Parse("#111827"),BaseHigh=Color.Parse("#F1F5F9"),
            ChromeLow=Color.Parse("#1E293B"),ChromeMediumLow=Color.Parse("#202A39"),
            ChromeMedium=Color.Parse("#283548"),ChromeHigh=Color.Parse("#475569"),
            ListLow=Color.Parse("#253246"),ListMedium=Color.Parse("#35465D")
        };
        theme.Palettes[ThemeVariant.Light]=new ColorPaletteResources
        {
            Accent=Color.Parse("#2563EB"),RegionColor=Color.Parse("#E9EDF2"),
            AltHigh=Color.Parse("#F3F5F7"),BaseHigh=Color.Parse("#182536"),
            BaseMediumHigh=Color.Parse("#334155"),BaseMedium=Color.Parse("#475569"),
            ChromeLow=Color.Parse("#E3E8EE"),ChromeMediumLow=Color.Parse("#DCE3EB"),
            ChromeMedium=Color.Parse("#D6DFEA"),ChromeHigh=Color.Parse("#94A3B8"),
            ListLow=Color.Parse("#E2E8F0"),ListMedium=Color.Parse("#CBD5E1")
        };
        Styles.Add(theme);
        Resources.ThemeDictionaries[ThemeVariant.Dark]=new ResourceDictionary
        {
            ["StudioBackground"]=new SolidColorBrush(Color.Parse("#111827")),
            ["StudioSurface"]=new SolidColorBrush(Color.Parse("#1E293B")),
            ["StudioForeground"]=new SolidColorBrush(Color.Parse("#F1F5F9")),
            ["StudioBorder"]=new SolidColorBrush(Color.Parse("#334155")),
            ["StudioTabHover"]=new SolidColorBrush(Color.Parse("#334155")),
            ["StudioTabSelected"]=new SolidColorBrush(Color.Parse("#1D4ED8")),
            ["StudioTabSelectedHover"]=new SolidColorBrush(Color.Parse("#1E40AF")),
            ["TabItemHeaderSelectedPipeFill"]=Brushes.Transparent
        };
        Resources.ThemeDictionaries[ThemeVariant.Light]=new ResourceDictionary
        {
            ["StudioBackground"]=new SolidColorBrush(Color.Parse("#E9EDF2")),
            ["StudioSurface"]=new SolidColorBrush(Color.Parse("#F2F4F7")),
            ["StudioForeground"]=new SolidColorBrush(Color.Parse("#182536")),
            ["StudioBorder"]=new SolidColorBrush(Color.Parse("#AAB6C5")),
            ["StudioTabHover"]=new SolidColorBrush(Color.Parse("#DCE3EB")),
            ["StudioTabSelected"]=new SolidColorBrush(Color.Parse("#1D4ED8")),
            ["StudioTabSelectedHover"]=new SolidColorBrush(Color.Parse("#1E40AF")),
            ["TabItemHeaderSelectedPipeFill"]=Brushes.Transparent
        };
        using(var icon=typeof(StudioApp).Assembly.GetManifestResourceStream("CourseStudio.Icon.png")!)
            Styles.Add(new Style(s=>s.OfType<Window>()){Setters={new Setter(Window.IconProperty,new WindowIcon(icon))}});
        Styles.Add(new Style(s=>s.OfType<Window>()){Setters={new Setter(Window.BackgroundProperty,new DynamicResourceExtension("StudioBackground")),new Setter(Window.ForegroundProperty,new DynamicResourceExtension("StudioForeground"))}});
        Styles.Add(new Style(s=>s.OfType<DataGrid>()){Setters={new Setter(DataGrid.BackgroundProperty,new DynamicResourceExtension("StudioSurface")),new Setter(DataGrid.ForegroundProperty,new DynamicResourceExtension("StudioForeground")),new Setter(DataGrid.BorderBrushProperty,new DynamicResourceExtension("StudioBorder")),new Setter(DataGrid.BorderThicknessProperty,new Thickness(1))}});
        Styles.Add(new StyleInclude(new Uri("avares://CourseDownloaderStudio.Avalonia/"))
        {Source=new Uri("avares://Avalonia.Controls.DataGrid/Themes/Fluent.xaml")});
        Styles.Add(new Style(s=>s.OfType<Expander>()) {Setters={new Setter(Expander.HorizontalAlignmentProperty,HorizontalAlignment.Stretch),new Setter(Expander.HorizontalContentAlignmentProperty,HorizontalAlignment.Stretch)}});
        Styles.Add(new Style(s=>s.OfType<Button>()) {Setters={
            new Setter(Button.MinHeightProperty,38d),new Setter(Button.PaddingProperty,new Thickness(14,8)),
            new Setter(Button.MarginProperty,new Thickness(0,0,10,8)),new Setter(Button.CornerRadiusProperty,new CornerRadius(7)),
            new Setter(Button.VerticalContentAlignmentProperty,VerticalAlignment.Center),new Setter(Button.HorizontalContentAlignmentProperty,HorizontalAlignment.Center)}});
        Styles.Add(new Style(s=>s.OfType<ComboBox>()) {Setters={new Setter(ComboBox.MinHeightProperty,38d),new Setter(ComboBox.CornerRadiusProperty,new CornerRadius(6)),new Setter(ComboBox.ForegroundProperty,new DynamicResourceExtension("StudioForeground")),new Setter(ComboBox.VerticalContentAlignmentProperty,VerticalAlignment.Center)}});
        // A lista do ComboBox abre centralizada por padrão; com itens longos ela ficava deslocada para a esquerda e fora da janela.
        Styles.Add(new Style(s=>s.OfType<ComboBox>().Template().OfType<Popup>().Name("PART_Popup")) {Setters={new Setter(Popup.PlacementProperty,PlacementMode.BottomEdgeAlignedLeft)}});
        Styles.Add(new Style(s=>s.OfType<TextBox>()) {Setters={new Setter(TextBox.MinHeightProperty,38d),new Setter(TextBox.CornerRadiusProperty,new CornerRadius(6)),new Setter(TextBox.ForegroundProperty,new DynamicResourceExtension("StudioForeground"))}});
        Styles.Add(new Style(s=>s.OfType<CheckBox>()) {Setters={
            new Setter(CheckBox.MinHeightProperty,32d),new Setter(CheckBox.PaddingProperty,new Thickness(10,0,0,0)),
            new Setter(CheckBox.MarginProperty,new Thickness(0,2,16,4)),new Setter(CheckBox.CornerRadiusProperty,new CornerRadius(4)),
            new Setter(CheckBox.VerticalAlignmentProperty,VerticalAlignment.Center),new Setter(CheckBox.VerticalContentAlignmentProperty,VerticalAlignment.Center)}});
        Styles.Add(new Style(s=>s.OfType<CheckBox>().Class("table-check")){Setters={new Setter(CheckBox.MarginProperty,new Thickness(0)),new Setter(CheckBox.PaddingProperty,new Thickness(0))}});
        Styles.Add(new Style(s=>s.OfType<TabItem>()){Setters={
            new Setter(TabItem.PaddingProperty,new Thickness(14,8)),new Setter(TabItem.MarginProperty,new Thickness(0,0,8,6)),
            new Setter(TabItem.MinHeightProperty,40d),new Setter(TabItem.FontSizeProperty,14d),
            new Setter(TabItem.FontWeightProperty,FontWeight.SemiBold),new Setter(TabItem.CornerRadiusProperty,new CornerRadius(8)),
            new Setter(TabItem.BackgroundProperty,new DynamicResourceExtension("StudioSurface")),
            new Setter(TabItem.ForegroundProperty,new DynamicResourceExtension("StudioForeground"))}});
        Styles.Add(new Style(s=>s.OfType<TabItem>().Class(":selected")){Setters={new Setter(TabItem.BackgroundProperty,new DynamicResourceExtension("StudioTabSelected")),new Setter(TabItem.ForegroundProperty,Brushes.White)}});
        // Fluent's selected pipe is a real template border, not a text decoration.
        Styles.Add(new Style(s=>s.OfType<TabItem>().Template().OfType<Border>().Name("PART_SelectedPipe")){Setters={new Setter(Border.BackgroundProperty,Brushes.Transparent),new Setter(Border.OpacityProperty,0d)}});
        Styles.Add(new Style(s=>s.OfType<TabItem>().Class(":pointerover").Template().OfType<Border>().Name("PART_LayoutRoot")){Setters={new Setter(Border.BackgroundProperty,new DynamicResourceExtension("StudioTabHover"))}});
        Styles.Add(new Style(s=>s.OfType<TabItem>().Class(":selected").Class(":pointerover").Template().OfType<Border>().Name("PART_LayoutRoot")){Setters={new Setter(Border.BackgroundProperty,new DynamicResourceExtension("StudioTabSelectedHover"))}});
        foreach(var (name,color,hover,pressed) in new[]{("blue","#1D4ED8","#2563EB","#1E40AF"),("green","#047857","#059669","#065F46"),("red","#B91C1C","#DC2626","#991B1B"),("purple","#6D28D9","#7C3AED","#5B21B6"),("amber","#92400E","#B45309","#78350F")})
        {
            Styles.Add(new Style(s=>s.OfType<Button>().Class(name)){Setters={new Setter(Button.BackgroundProperty,new SolidColorBrush(Color.Parse(color))),new Setter(Button.ForegroundProperty,Brushes.White)}});
            Styles.Add(new Style(s=>s.OfType<Button>().Class(name).Class(":pointerover").Template().OfType<ContentPresenter>().Name("PART_ContentPresenter")){Setters={new Setter(ContentPresenter.BackgroundProperty,new SolidColorBrush(Color.Parse(hover))),new Setter(ContentPresenter.ForegroundProperty,Brushes.White)}});
            Styles.Add(new Style(s=>s.OfType<Button>().Class(name).Class(":pressed").Template().OfType<ContentPresenter>().Name("PART_ContentPresenter")){Setters={new Setter(ContentPresenter.BackgroundProperty,new SolidColorBrush(Color.Parse(pressed))),new Setter(ContentPresenter.ForegroundProperty,Brushes.White)}});
        }
        RequestedThemeVariant = ThemeVariant.Dark;
    }
    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var window = new StudioWindow();
            desktop.MainWindow = window;
            if (Program.VerifyUi)
                window.VerifyWhenOpened(() =>
                {
                    try { window.VerifyUi(); desktop.Shutdown(0); }
                    catch (Exception ex) { Console.Error.WriteLine(ex.Message); desktop.Shutdown(1); }
                });
            else
            {
                var instance = CourseDownloader.Core.SingleInstance.Listen(CourseDownloader.Core.SingleInstance.ChannelName, () => Dispatcher.UIThread.Post(window.ShowAgain));
                window.Closed += (_, _) => instance.Dispose();
            }
        }
        base.OnFrameworkInitializationCompleted();
    }
}
