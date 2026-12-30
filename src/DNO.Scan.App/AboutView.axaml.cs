using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Styling;

namespace DNO.Scan.App;

public partial class AboutView : UserControl
{
    private readonly Bitmap _mascotDark;
    private readonly Bitmap _mascotLight;

    public AboutView()
    {
        InitializeComponent();
        var version = typeof(AboutView).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+')[0];
        VersionText.Text = $"Версия {version}";
        var platform = OperatingSystem.IsWindows() ? "Windows" : OperatingSystem.IsLinux() ? "Linux / ROSA" : RuntimeInformation.OSDescription;
        PlatformText.Text = $"{platform} / {RuntimeInformation.ProcessArchitecture}";
        _mascotDark = new Bitmap(AssetLoader.Open(new Uri("avares://DNO.Scan.App/Assets/dno_logo.png")));
        _mascotLight = new Bitmap(AssetLoader.Open(new Uri("avares://DNO.Scan.App/Assets/dno_logo_black.png")));
        ActualThemeVariantChanged += (_, _) => UpdateMascot();
        UpdateMascot();
    }

    private void UpdateMascot() => Mascot.Source = ActualThemeVariant == ThemeVariant.Light ? _mascotLight : _mascotDark;
    private void OpenSite(object? sender, RoutedEventArgs e) => Open("https://dno-it.ru");
    private void OpenLicenses(object? sender, RoutedEventArgs e)
    {
        var path = Path.Combine(AppContext.BaseDirectory, "licenses");
        if (!Directory.Exists(path)) { OpenError.Text = "Каталог лицензий не найден."; return; }
        Open(path);
    }

    private void Open(string target)
    {
        try
        {
            Process.Start(new ProcessStartInfo(target) { UseShellExecute = true });
            OpenError.Text = "";
        }
        catch (Exception ex) { OpenError.Text = "Не удалось открыть: " + ex.Message; }
    }
}
