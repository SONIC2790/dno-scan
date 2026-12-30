using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using Avalonia.Styling;
using Avalonia.Threading;
using DNO.Scan.Core;

namespace DNO.Scan.App;

public partial class MainWindow
{
    private ScanJournal _journal = new();
    private readonly SortedSet<int> _selection = new();
    private int _anchor;
    private Bitmap? _large;
    private record Snapshot(List<ScannedPage> Pages, int Index);
    private readonly List<Snapshot> _undo = new(), _redo = new();
    private List<string> _lastFiles = new();
    private TaskCompletionSource<bool>? _refill;
    private readonly string _themeFile = Path.Combine(ScanJournal.Root, "light");
    private WindowState _beforeFull;

    private void SetupWorkspace()
    {
        SetupPageScroll();
        ImportBtn.Click += async (_,_) => await ImportFiles();
        InsertBtn.Click += async (_,_) => await AcquireAsync(insert:true);
        ReplaceBtn.Click += async (_,_) => await AcquireAsync(replace:true);
        ProcessBtn.Click += async (_,_) => await ApplyFilters();
        ContinueBtn.Click += (_,_) => _refill?.TrySetResult(true);
        UndoBtn.Click += (_,_) => Restore(_undo,_redo);
        RedoBtn.Click += (_,_) => Restore(_redo,_undo);
        ThemeBtn.Click += (_,_) => SetLight(Application.Current!.ActualThemeVariant != ThemeVariant.Light);
        SetLight(File.Exists(_themeFile), false);
        FormatBox.SelectionChanged += (_,_) => { if (_pages.Count > 0 && _current < _pages.Count) ShowDetails(); };
        GridBtn.Click += (_,_) => ToggleGrid();
        TextBtn.Click += async (_,_) => await OpenText();
        if (_journal.Pending)
        {
            _busy = true;
            Opened += async (_,_) =>
            {
                try
                {
                    _pages.AddRange(await Task.Run(() => _journal.RestoreAsync(_service)));
                    foreach (var page in _pages) _previews.Add(ToBitmap(page));
                    RebuildThumbs();
                    ShowPage(0);
                    Finish($"Восстановлено страниц: {_pages.Count}");
                }
                catch (Exception ex)
                {
                    DropPages();
                    _journal.Quarantine();
                    _journal.Dispose();
                    _journal = new ScanJournal();
                    Finish("Ошибка восстановления. Копии оставлены для проверки. " + ex.Message);
                }
            };
        }
    }

    private void SetupPageScroll()
    {
        double Range() => PageList.Extent.Height - PageList.Viewport.Height;
        double Travel() => ScrollTrack.Bounds.Height - ScrollKnob.Height;

        void SyncKnob()
        {
            var range = Range();
            ScrollKnob.IsVisible = range > 0 && Travel() > 0;
            if (ScrollKnob.IsVisible)
                Canvas.SetTop(ScrollKnob, Travel() * Math.Clamp(PageList.Offset.Y / range, 0, 1));
        }

        PageList.ScrollChanged += (_, _) => SyncKnob();
        ScrollTrack.SizeChanged += (_, _) => SyncKnob();

        double grabOffset = 0;
        ScrollKnob.PointerPressed += (_, e) =>
        {
            if (!e.GetCurrentPoint(ScrollKnob).Properties.IsLeftButtonPressed) return;
            grabOffset = e.GetPosition(ScrollKnob).Y;
            e.Pointer.Capture(ScrollKnob);
            e.Handled = true;
        };
        ScrollKnob.PointerMoved += (_, e) =>
        {
            if (e.Pointer.Captured != ScrollKnob || Travel() <= 0 || Range() <= 0) return;
            var top = e.GetPosition(ScrollTrack).Y - grabOffset;
            PageList.Offset = new Vector(0, Range() * Math.Clamp(top / Travel(), 0, 1));
            e.Handled = true;
        };
        ScrollKnob.PointerReleased += (_, e) =>
        {
            if (e.Pointer.Captured != ScrollKnob) return;
            e.Pointer.Capture(null);
            e.Handled = true;
        };
    }

    private void SetLight(bool value, bool save = true)
    {
        Application.Current!.RequestedThemeVariant = value ? ThemeVariant.Light : ThemeVariant.Dark;
        SunIcon.IsVisible = !value;
        MoonIcon.IsVisible = value;
        var label = value ? "Включить тёмную тему" : "Включить светлую тему";
        ToolTip.SetTip(ThemeBtn, label);
        Avalonia.Automation.AutomationProperties.SetName(ThemeBtn, label);
        if (!save) return;
        try { if (value) File.WriteAllText(_themeFile,"1"); else File.Delete(_themeFile); }
        catch (Exception ex) { Status.Text = ex.Message; }
    }

    private void ToggleFull()
    {
        if (WindowState == WindowState.FullScreen) WindowState = _beforeFull;
        else { _beforeFull = WindowState; WindowState = WindowState.FullScreen; }
    }

    private void FillFavorites()
    {
        Favorites.Children.Clear();
        foreach (var profile in _profiles.Where(p => p.Favorite))
        {
            var star = new PathIcon
            {
                Width = 16, Height = 16, VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center,
                Data = Geometry.Parse("M12 2 L15 8.5 L22 9.5 L17 14.5 L18 22 L12 18.5 L6 22 L7 14.5 L2 9.5 L9 8.5 Z")
            };
            var button = new Button
            {
                Content = new StackPanel
                {
                    Orientation = Avalonia.Layout.Orientation.Horizontal, Spacing = 6,
                    Children = { star, new TextBlock { Text = profile.Name } }
                },
                Classes = { "small" }, Margin = new Thickness(0,2,4,0)
            };
            button.Click += (_,_) => ProfileBox.SelectedIndex = _profiles.IndexOf(profile);
            Favorites.Children.Add(button);
        }
    }

    private void RefreshWorkspace(bool hasPages)
    {
        Progress.IsVisible = _busy;
        ImportBtn.IsEnabled = Favorites.IsEnabled = !_busy;
        UndoBtn.IsEnabled = !_busy && _undo.Count > 0;
        RedoBtn.IsEnabled = !_busy && _redo.Count > 0;
        GridBtn.IsEnabled = hasPages && !_busy;
        PageTools.IsVisible = hasPages;
        PageTools.IsEnabled = !_busy;
        GridBtn.Content = Overview.IsVisible ? "Страница" : "Обзор";
        if (!hasPages) PageInfo.Text = "";
    }

    private void ToggleGrid()
    {
        if (_busy || _pages.Count == 0) return;
        Overview.IsVisible = !Overview.IsVisible;
        Tiles.Children.Clear();
        if (Overview.IsVisible)
        {
            for (int i=0; i<_pages.Count; i++)
            {
                var index = i;
                var tile = new Button { Margin = new Thickness(5), Content = new StackPanel
                { Children = { new Image { Source = _previews[i], Width = 160, Height = 210 },
                    new TextBlock { Text = $"Лист {i+1}" } } } };
                tile.Click += (_,_) => { ToggleGrid(); ShowPage(index); };
                Tiles.Children.Add(tile);
            }
        }
        RefreshUi(null);
    }

    private bool HandleShortcut(KeyEventArgs e)
    {
        if (e.Key == Key.F11 || e.Key == Key.Escape && WindowState == WindowState.FullScreen)
        { ToggleFull(); return true; }
        if (_busy || e.Source is TextBox || !e.KeyModifiers.HasFlag(KeyModifiers.Control)) return false;
        switch (e.Key)
        {
            case Key.Z: Restore(_undo,_redo); break;
            case Key.Y: Restore(_redo,_undo); break;
            case Key.O: _ = ImportFiles(); break;
            case Key.S: _ = SaveAndClear(); break;
            case Key.F when _pages.Count > 0: _ = OpenText(); break;
            case Key.R: EditCurrentPage(true); break;
            case Key.A when _pages.Count > 0:
                _selection.UnionWith(Enumerable.Range(0,_pages.Count)); ShowPage(_current,true); break;
            default: return false;
        }
        return true;
    }

    private int[] Selected() => _selection.Count == 0 ? [_current] : _selection.ToArray();

    private void WireThumb(Border thumb, int index)
    {
        Point? start = null;
        thumb.PointerPressed += (_,e) =>
        {
            if (!e.GetCurrentPoint(thumb).Properties.IsLeftButtonPressed) return;
            if (Overview.IsVisible) ToggleGrid();
            if (_busy) { ShowPage(index); return; }
            if (e.KeyModifiers.HasFlag(KeyModifiers.Shift))
            {
                _selection.Clear();
                _selection.UnionWith(Enumerable.Range(Math.Min(index,_anchor),Math.Abs(index-_anchor)+1));
                ShowPage(index,true);
            }
            else if (e.KeyModifiers.HasFlag(KeyModifiers.Control))
            {
                if (!_selection.Add(index) && _selection.Count > 1) _selection.Remove(index);
                _anchor = index;
                ShowPage(_selection.Contains(index) ? index : _selection.Min,true);
            }
            else
            {
                if (!_selection.Contains(index)) ShowPage(index);
                start = e.GetPosition(Thumbs);
                e.Pointer.Capture(thumb);
            }
        };
        thumb.PointerMoved += (_,e) =>
        {
            if (start == null || _busy) return;
            var point = e.GetPosition(Thumbs);
            if (Math.Abs(point.Y - start.Value.Y) > 5)
            {
                var target = Target(point.Y);
                Status.Text = $"Переместить к листу {target+1}";
                _thumbs[target].BringIntoView();
            }
        };
        int Target(double y)
        {
            for (var i=0; i<Thumbs.Children.Count; i++)
                if (y < Thumbs.Children[i].Bounds.Bottom) return i;
            return _pages.Count-1;
        }
        thumb.PointerReleased += (_,e) =>
        {
            if (start is not { } origin) return;
            start = null;
            var y = e.GetPosition(Thumbs).Y;
            e.Pointer.Capture(null);
            if (_busy || index >= _pages.Count) return;
            int dest = Target(y);
            if (Math.Abs(y-origin.Y) < 5 || dest == index) { ShowPage(index); return; }
            RememberEdit();
            var chosen = Selected();
            var moving = chosen.Select(i => (_pages[i],_previews[i])).ToList();
            int insert = dest + (dest > index ? 1 : 0);
            insert -= chosen.Count(i=>i<insert);
            foreach (int i in chosen.Reverse()) { _pages.RemoveAt(i); _previews.RemoveAt(i); }
            _pages.InsertRange(insert,moving.Select(t=>t.Item1));
            _previews.InsertRange(insert,moving.Select(t=>t.Item2));
            SyncView(insert);
        };
        thumb.PointerCaptureLost += (_,_) => start = null;
    }

    private void ShowDetails()
    {
        var page = _pages[_current];
        double bytes = _pages.Sum(p => _journal.Size(p));
        double pixels = _pages.Sum(p => (double)p.Pixels.Width*p.Pixels.Height);
        var format = CurrentFormat();
        double estimate = format switch
        {
            OutputFormat.TiffLossless => pixels*3 + _pages.Count*256,
            OutputFormat.Tiff => bytes*1.1,
            OutputFormat.Jpg => Math.Min(pixels*0.25,bytes*0.8+_pages.Count*20000),
            OutputFormat.Pdf => bytes + _pages.Count*4096,
            OutputFormat.Txt or OutputFormat.Docx => _pages.Sum(p => (p.Text?.Length ?? 1600)*1.6),
            _ => bytes
        };
        var px = page.Pixels;
        var dpi = Math.Max(1,page.Dpi);
        PageInfo.Text = $"{px.Width} × {px.Height} · {dpi} dpi · {px.Width*25.4/dpi:0} × {px.Height*25.4/dpi:0} мм\n" +
            $"Выделено: {_selection.Count} · {format.ToString().ToUpperInvariant()} ≈ {Math.Max(.01,estimate/1048576d):0.00} МБ" +
            (page.BreakBefore ? "\nНачало документа" : "");
    }

    private void RememberEdit()
    {
        Forget(_redo);
        Push(_undo);
    }

    private void Push(List<Snapshot> stack)
    {
        stack.Add(new(_pages.Select(p => p.Copy()).ToList(),_current));
        if (stack.Count <= 20) return;
        foreach (var page in stack[0].Pages) page.Dispose();
        stack.RemoveAt(0);
    }

    private static void Forget(List<Snapshot> stack)
    {
        foreach (var item in stack) foreach (var p in item.Pages) p.Dispose();
        stack.Clear();
    }

    private void Restore(List<Snapshot> from, List<Snapshot> to)
    {
        if (_busy || from.Count == 0) return;
        var state = from[^1];
        var thumbs = new List<Bitmap>();
        try { foreach (var page in state.Pages) thumbs.Add(ToBitmap(page)); }
        catch (Exception ex) { foreach (var b in thumbs) b.Dispose(); Status.Text = ex.Message; return; }
        Push(to);
        DropPages();
        _pages.AddRange(state.Pages);
        _previews.AddRange(thumbs);
        from.RemoveAt(from.Count-1);
        SyncView(state.Index);
    }

    private void RemoveAt(int i)
    {
        _pages[i].Dispose(); _pages.RemoveAt(i);
        _previews[i].Dispose(); _previews.RemoveAt(i);
    }

    private void SyncView(int index, bool keep = false)
    {
        if (Overview.IsVisible) ToggleGrid();
        if (_pages.Count == 0) DropPages();
        RebuildThumbs();
        ShowPage(index,keep);
        RefreshUi(null);
        try { _journal.Commit(_pages); }
        catch (Exception ex) { Status.Text = "Не удалось обновить копию: " + ex.Message; }
    }

    private void ReleaseWorkspace()
    {
        DropPages(); Forget(_undo); Forget(_redo);
        _journal.Dispose();
        _server?.Cancel();
    }
}
