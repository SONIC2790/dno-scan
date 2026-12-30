using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Markup.Xaml.MarkupExtensions;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using DNO.Scan.Core;

namespace DNO.Scan.App;

public partial class MainWindow
{
    private static Window ToolWindow(string title, Control body)
    {
        var window = new Window
        {
            Title = title, Width = 700, Height = 610, MinWidth = 490, MinHeight = 350,
            WindowStartupLocation = WindowStartupLocation.CenterOwner
        };
        WindowChrome.SetToolContent(window, new ScrollViewer { Content = body, Margin = new Thickness(22) });
        return window;
    }

    private static Button ActionButton(string title, Func<Task> action, TextBlock message)
    {
        var button = new Button { Content = title, Classes = { "small" }, Margin = new Thickness(0,2,6,2) };
        button.Click += async (_,_) =>
        {
            button.IsEnabled = false;
            try { await action(); }
            catch (Exception ex) { message.Text = ex is OperationCanceledException ? "Операция отменена" : ex.Message; }
            finally { button.IsEnabled = true; }
        };
        return button;
    }

    private async Task OpenText()
    {
        if (_busy || _pages.Count == 0) return;
        var query = new TextBox { Watermark = "Что найти на страницах" };
        var body = new TextBox { IsReadOnly = true, AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, Height = 285 };
        var info = new TextBlock { TextWrapping = TextWrapping.Wrap };
        var code = new TextBox { Watermark = "QR-код или штрихкод", IsReadOnly = true };
        var panel = new StackPanel { Spacing = 8 };
        var win = ToolWindow("Текст и коды · DNO.Scan",panel);
        using var cancel = new CancellationTokenSource();
        var token = cancel.Token;
        bool reading = false, closing = false;
        win.Closing += (_,e) => { if (reading) { e.Cancel = true; closing = true; cancel.Cancel(); } };
        int cursor = _current;
        async Task Read(bool search)
        {
            if (reading) return;
            reading = true;
            try
            {
                var needle = query.Text?.Trim() ?? "";
                for (int n=0; n<_pages.Count; n++)
                {
                    int i = search ? (cursor+1+n)%_pages.Count : cursor;
                    info.Text = $"Распознавание · {i+1} / {_pages.Count}";
                    var text = await Task.Run(() => _service.RecognizeAsync(_pages[i],token),token);
                    var value = await Task.Run(() => _service.Barcode(_pages[i]),token);
                    token.ThrowIfCancellationRequested();
                    if (search && !text.Contains(needle,StringComparison.CurrentCultureIgnoreCase) &&
                        !value.Contains(needle,StringComparison.CurrentCultureIgnoreCase)) continue;
                    cursor = i; ShowPage(i);
                    body.Text = text; code.Text = value;
                    var match = text.IndexOf(needle,StringComparison.CurrentCultureIgnoreCase);
                    if (match >= 0 && needle.Length > 0) { body.SelectionStart = match; body.SelectionEnd = match+needle.Length; }
                    info.Text = $"Лист {i+1} · " + ScanService.DocumentName(text,Naming.NumberDate,"номер и дата не найдены");
                    return;
                }
                info.Text = "Совпадений нет";
            }
            finally { reading = false; if (closing) win.Close(); }
        }
        var start = ActionButton("Распознать лист",()=>Read(false),info);
        panel.Children.Add(query);
        panel.Children.Add(new WrapPanel { Children = { start,
            ActionButton("Найти далее",()=>Read(true),info),
            ActionButton("Скопировать текст",async () => await win.Clipboard!.SetTextAsync(body.Text ?? ""),info)
        }});
        panel.Children.Add(info);
        panel.Children.Add(body);
        panel.Children.Add(code);
        panel.Children.Add(new WrapPanel { Children = {
            ActionButton("Имя из текста",() => { NameBox.Text = ScanService.DocumentName(body.Text ?? "",Naming.Text,"Скан"); return Task.CompletedTask; }, info),
            ActionButton("Номер и дата",() => { NameBox.Text = ScanService.DocumentName(body.Text ?? "",Naming.NumberDate,"Скан"); return Task.CompletedTask; },info),
            ActionButton("Имя из кода",() => { NameBox.Text = ScanService.DocumentName(code.Text ?? "",Naming.Text,"Скан"); return Task.CompletedTask; },info)
        }});
        win.Opened += (_,_) => start.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        await win.ShowDialog(this);
    }

    private Control CreateHistoryTab()
    {
        var message = new TextBlock { TextWrapping = TextWrapping.Wrap };
        var box = new TextBox { IsReadOnly = true, AcceptsReturn = true, TextWrapping = TextWrapping.Wrap };
        box[!TextBox.BackgroundProperty] = new DynamicResourceExtension("PanelSurface");
        var panel = new DockPanel { Margin = new Thickness(18) };
        string current = ScanJournal.History;
        Task Load(string path)
        {
            current = path;
            box.Text = File.Exists(path) ? string.Join(Environment.NewLine,File.ReadLines(path).TakeLast(200).Reverse()) : "Пока нет записей";
            return Task.CompletedTask;
        }
        var buttons = new WrapPanel { Margin = new Thickness(0,0,0,8), Children = {
            ActionButton("Последние файлы",()=>Load(ScanJournal.History),message),
            ActionButton("Устройства",()=>Load(ScanJournal.Log),message),
            ActionButton("Очистить журнал",()=> { File.Delete(current); File.Delete(current+".old"); return Load(current); },message)
        }};
        DockPanel.SetDock(buttons, Dock.Top);
        DockPanel.SetDock(message, Dock.Bottom);
        panel.Children.Add(buttons);
        panel.Children.Add(message);
        panel.Children.Add(box);
        panel.AttachedToVisualTree += (_, _) =>
        {
            try { Load(current); }
            catch (Exception ex) { message.Text = ex.Message; }
        };
        return panel;
    }
}
