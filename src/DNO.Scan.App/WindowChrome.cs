using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Markup.Xaml.MarkupExtensions;
using Avalonia.Media.Imaging;
using Avalonia.Platform;

namespace DNO.Scan.App;

// Общая полоса заголовка для окон приложения: позволяет перетаскивать окно.
// На Windows она сливается с системной рамкой (ExtendClientAreaToDecorationsHint).
// На Linux/X11 так не получается — поверх неё рисуется ещё и системная рамка, получается двойная шапка.
// Поэтому на Linux оставляем только системную рамку, а свою полосу убираем совсем.
internal static class WindowChrome
{
    private static readonly Uri LogoUri = new("avares://DNO.Scan.App/Assets/logo.png");
    private static readonly Lazy<WindowIcon> Icon = new(() =>
    {
        using var stream = AssetLoader.Open(LogoUri);
        return new WindowIcon(stream);
    });
    private static readonly Lazy<Bitmap> Logo = new(() =>
    {
        using var stream = AssetLoader.Open(LogoUri);
        return new Bitmap(stream);
    });

    public static void SetToolContent(Window window, Control content)
    {
        var title = new TextBlock
        {
            Text = window.Title,
            FontSize = 12,
            VerticalAlignment = VerticalAlignment.Center
        };
        title[!TextBlock.ForegroundProperty] = new DynamicResourceExtension("HeaderText");
        var heading = new StackPanel
        {
            Margin = new Thickness(10, 0),
            Orientation = Orientation.Horizontal,
            VerticalAlignment = VerticalAlignment.Center,
            Spacing = 8,
            Children = { new Image { Source = Logo.Value, Width = 22, Height = 22 }, title }
        };
        var bar = new Border { Height = 29, Child = heading };
        bar[!Border.BackgroundProperty] = new DynamicResourceExtension("CaptionSurface");
        DockPanel.SetDock(bar, Dock.Top);
        window.ExtendClientAreaToDecorationsHint = OperatingSystem.IsWindows();
        window.ExtendClientAreaChromeHints = ExtendClientAreaChromeHints.PreferSystemChrome;
        window.ExtendClientAreaTitleBarHeightHint = 29;
        var layout = new DockPanel { Children = { bar, content } };
        layout[!DockPanel.BackgroundProperty] = new DynamicResourceExtension("BaseSurface");
        window.Content = layout;
        Attach(window, bar);
    }

    public static void Attach(Window window, Border bar)
    {
        window.Icon = Icon.Value;
        if (!OperatingSystem.IsWindows())
        {
            window.ExtendClientAreaToDecorationsHint = false;
            bar.IsVisible = false;
            bar.Height = 0;
            return;
        }

        bar.PointerPressed += (_, e) =>
        {
            if (!e.GetCurrentPoint(window).Properties.IsLeftButtonPressed) return;
            if (e.ClickCount == 2)
                window.WindowState = window.WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
            else
                window.BeginMoveDrag(e);
        };
    }
}
