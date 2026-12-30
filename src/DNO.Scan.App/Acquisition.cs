using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Markup.Xaml.MarkupExtensions;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using DNO.Scan.Core;
using System.Runtime.CompilerServices;

namespace DNO.Scan.App;

public partial class MainWindow
{
    private bool _separator;

    private async Task ImportFiles()
    {
        if (_busy) return;
        try
        {
            var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = "Добавить документы", AllowMultiple = true,
                FileTypeFilter = [new FilePickerFileType("Документы и изображения")
                    { Patterns = ["*.pdf","*.png","*.jpg","*.jpeg","*.tif","*.tiff","*.bmp"] }]
            });
            var paths = files.Select(f => f.TryGetLocalPath()).OfType<string>().ToArray();
            if (paths.Length > 0) await AcquireAsync(paths);
        }
        catch (Exception ex) { Status.Text = ex.Message; }
    }

    private async IAsyncEnumerable<ScannedPage> SourcePages(ScanProfile p, string[]? paths, bool repeat,
        [EnumeratorCancellation] CancellationToken ct)
    {
        if (paths != null)
        {
            foreach (var path in paths)
            {
                await using var cursor = _service.ImportAsync(path,p.Dpi,ct).GetAsyncEnumerator();
                while (await Task.Run(async () => await cursor.MoveNextAsync(), ct)) yield return cursor.Current;
            }
            yield break;
        }
        do
        {
            try
            {
                await using var cursor = _service.ScanPagesAsync(p,ct).GetAsyncEnumerator();
                while (true)
                {
                    bool more;
                    try { more = await cursor.MoveNextAsync(); }
                    catch (Exception ex) when (repeat && (p.Source == SourceKind.Feeder || p.Sides == SidesMode.Two) &&
                        ex.GetType().Name.Contains("FeederEmpty")) { break; }
                    if (!more) break;
                    yield return cursor.Current;
                }
            }
            finally { ContinueBtn.IsVisible = false; }
            if (!repeat) yield break;
            if (p.Source == SourceKind.Feeder || p.Sides == SidesMode.Two)
            {
                _refill = new(TaskCreationOptions.RunContinuationsAsynchronously);
                Status.Text = "Добавьте листы и продолжите или завершите пачку.";
                ContinueBtn.IsVisible = true;
                CancelBtn.Content = "Завершить";
                bool next;
                try { next = await _refill.Task.WaitAsync(ct); }
                finally { ContinueBtn.IsVisible = false; _refill = null; CancelBtn.Content = "Отмена"; }
                if (!next) yield break;
            }
            else
            {
                _refill = new(TaskCreationOptions.RunContinuationsAsynchronously);
                CancelBtn.Content = "Завершить";
                try
                {
                    for (int i = Math.Clamp(p.Interval,1,600); i > 0; i--)
                    {
                        Status.Text = $"Замените лист · следующий скан через {i} с";
                        await Task.WhenAny(Task.Delay(1000,ct),_refill.Task);
                        ct.ThrowIfCancellationRequested();
                        if (_refill.Task.IsCompleted) yield break;
                    }
                }
                finally { _refill = null; CancelBtn.Content = "Отмена"; }
            }
        } while (!ct.IsCancellationRequested);
    }

    private async Task AcquireAsync(string[]? files = null, bool insert = false, bool replace = false,
        IAsyncEnumerable<ScannedPage>? remote = null)
    {
        if (_busy || CurrentProfile is not { } p) return;
        if (Overview.IsVisible) ToggleGrid();
        _busy = true;
        _cts = new();
        var ct = _cts.Token;
        int offset = insert || replace ? _current : _pages.Count;
        int received = 0, skipped = 0;
        bool separator = _separator && !insert && !replace && _pages.Count > 0 && p.Split == Separation.Blank;
        RefreshUi(files == null ? "Сканирование…" : "Импорт…");
        ScanJournal.Record(files == null ? $"Сканирование · {p.Driver} · {p.DeviceName}" : $"Импорт файлов: {files.Length}");
        try
        {
            var source = remote ?? SourcePages(p, files, files == null && p.Continuous && !insert && !replace, ct);
            await foreach (var raw in source.WithCancellation(ct))
            {
                if (remote == null) raw.Dpi = p.Dpi;
                List<ScannedPage> processed;
                try
                {
                    if ((p.SkipBlank || p.Split == Separation.Blank) && await Task.Run(() => _service.IsBlank(raw),ct))
                    {
                        if (p.Split == Separation.Blank) separator = true;
                        skipped++;
                        raw.Dispose();
                        continue;
                    }
                    processed = await Task.Run(() => _service.ProcessAsync(raw,p),ct);
                }
                catch { raw.Dispose(); throw; }
                try
                {
                    while (processed.Count != 0)
                    {
                        var page = processed[0];
                        var index = offset + received;
                        bool follow = received == 0 || _current == index-1;
                        var thumbnail = await Task.Run(() => ToBitmap(page),ct);
                        if (received == 0) RememberEdit();
                        page.BreakBefore = separator || replace && received == 0 && _pages[index].BreakBefore;
                        separator = false;
                        if (replace && received == 0) RemoveAt(index);
                        _pages.Insert(index,page);
                        _previews.Insert(index,thumbnail);
                        processed.RemoveAt(0);
                        received++;
                        if (index == _pages.Count - 1 && !replace) AppendThumb(index);
                        else RebuildThumbs();
                        RefreshUi($"Готово страниц: {received} · пропущено: {skipped}");
                        if (follow)
                        {
                            ShowPage(index);
                            var thumb = _thumbs[index];
                            Dispatcher.UIThread.Post(() => thumb.BringIntoView(), DispatcherPriority.Loaded);
                        }
                        else { UpdatePageCounter(); ShowDetails(); }
                        _journal.Commit(_pages);
                    }
                }
                finally { foreach (var page in processed) page.Dispose(); }
                if (replace) break;
            }
            ct.ThrowIfCancellationRequested();
            _separator = separator;
        }
        catch (OperationCanceledException) { Finish($"Отменено · сохранено в окне: {_pages.Count}"); return; }
        catch (Exception ex)
        {
            ScanJournal.Record($"{ex.GetType().Name} · {ex.Message}");
            var message = ex.GetType().Name switch
            {
                "DevicePaperJamException" => "Замятие бумаги. Устраните его и нажмите «Сканировать» для продолжения.",
                "DeviceFeederEmptyException" => "В податчике нет бумаги. Добавьте листы и продолжите.",
                "DeviceCoverOpenException" => "Закройте крышку сканера.",
                "DeviceCommunicationException" => "Связь со сканером потеряна. Проверьте подключение и продолжите.",
                "NoFeederSupportException" => "Устройство не поддерживает автоподатчик.",
                "NoDuplexSupportException" => "Устройство не поддерживает двустороннее сканирование.",
                "DeviceBusyException" => "Сканер занят.",
                "DeviceOfflineException" => "Сканер не отвечает. Проверьте подключение.",
                _ => ex.Message
            };
            Finish("Ошибка: " + message);
            if (files == null && !_closeRequested) await ShowScanError(message);
            return;
        }
        ScanJournal.Record($"Готово страниц: {received}, пропущено: {skipped}");
        if (received == 0) { Finish(skipped > 0 ? $"Пропущено пустых листов: {skipped}" : "Нет новых страниц"); return; }
        _cts.Dispose(); _cts = null; _busy = false;
        if (p.AutoSave && files == null && !insert && !replace && remote == null)
            await SaveAndClear();
        else Finish(RotationStatus(_pages.Skip(offset).Take(received)) ??
            $"Страниц: {_pages.Count} · добавлено: {received} · пропущено: {skipped}");
    }

    private Task ShowScanError(string message, string heading = "Ошибка сканирования")
    {
        var dialog = new Window
        {
            Title = "DNO.Scan", Width = 450, SizeToContent = SizeToContent.Height,
            CanResize = false, WindowStartupLocation = WindowStartupLocation.CenterOwner,
            ShowInTaskbar = false
        };
        var ok = new Button
        {
            Content = "Понятно", Classes = { "main" }, Width = 118, Height = 38, FontSize = 14,
            HorizontalAlignment = HorizontalAlignment.Right, IsDefault = true, IsCancel = true
        };
        ok.Click += (_, _) => dialog.Close();
        var title = new TextBlock { Text = heading, FontSize = 19,
            FontWeight = FontWeight.SemiBold };
        title[!TextBlock.ForegroundProperty] = new DynamicResourceExtension("DeleteBrush");
        WindowChrome.SetToolContent(dialog, new StackPanel
        {
            Margin = new Thickness(24), Spacing = 16,
            Children =
            {
                title,
                new ScrollViewer { MaxHeight = 250, Content = new TextBlock
                {
                    Text = message, TextWrapping = TextWrapping.Wrap
                } },
                ok
            }
        });
        return dialog.ShowDialog(this);
    }

    private async Task ApplyFilters()
    {
        if (_busy || CurrentProfile is not { } p || _pages.Count == 0) return;
        if (Overview.IsVisible) ToggleGrid();
        RememberEdit();
        _busy = true;
        _cts = new();
        RefreshUi("Обработка выделенных листов…");
        try
        {
            foreach (var i in Selected().Reverse())
            {
                _cts.Token.ThrowIfCancellationRequested();
                if ((p.SkipBlank || p.Split == Separation.Blank) && await Task.Run(() => _service.IsBlank(_pages[i])))
                {
                    if (p.Split == Separation.Blank && i+1 < _pages.Count) _pages[i+1].BreakBefore = true;
                    RemoveAt(i);
                    continue;
                }
                var copy = _pages[i].Copy();
                List<ScannedPage> copies;
                try { copies = await Task.Run(() => _service.ProcessAsync(copy,p)); }
                catch { copy.Dispose(); throw; }
                var previews = new List<Bitmap>();
                try { foreach (var page in copies) previews.Add(await Task.Run(() => ToBitmap(page))); }
                catch { foreach (var b in previews) b.Dispose(); foreach (var page in copies) page.Dispose(); throw; }
                RemoveAt(i);
                _pages.InsertRange(i,copies);
                _previews.InsertRange(i,previews);
            }
            SyncView(_current);
            Finish("Обработка завершена");
        }
        catch (Exception ex)
        {
            Finish(ex.Message);
            Restore(_undo,_redo);
            Status.Text = ex is OperationCanceledException ? "Изменения отменены" : ex.Message;
        }
    }
}
