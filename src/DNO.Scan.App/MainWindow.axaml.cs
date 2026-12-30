using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using DNO.Scan.Core;

namespace DNO.Scan.App;

public partial class MainWindow : Window
{
    private static readonly OutputFormat[] Formats = { OutputFormat.Pdf, OutputFormat.Jpg, OutputFormat.Png, OutputFormat.Tiff, OutputFormat.TiffLossless, OutputFormat.Txt, OutputFormat.Docx };
    private const double MinZoom = 0.2;
    private const double MaxZoom = 8;
    private const double PreviewMargin = 60; // отступы вокруг страницы в ScrollViewer (по 30 с каждой стороны)

    private readonly ScanService _service = new();
    private readonly List<ScannedPage> _pages = new();
    private readonly List<Bitmap> _previews = new();
    private readonly List<Border> _thumbs = new();
    private List<ScanProfile> _profiles = new();
    private CancellationTokenSource? _cts;
    private bool _busy;
    private bool _closeRequested;
    private bool _loading;
    private int _current;
    private double _zoom = 1; // 1 = «по размеру» (вписать страницу в окно)
    private Point? _cropStart;
    private Rect? _cropRect;

    public MainWindow()
    {
        InitializeComponent();
        WindowChrome.Attach(this, TitleBar);
        FolderBox.Text = AppSettingsStore.Load(AppSettingsStore.DefaultPath).LastFolder
            ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "Сканы");
        FolderBox.LostFocus += (_, _) => RememberFolder();

        ProfileBox.SelectionChanged += (_, _) => { if (!_loading) ApplyProfileToForm(); };
        SettingsBtn.Click += async (_, _) =>
        {
            IAsyncEnumerable<ScannedPage>? remoteScan = null;
            var settings = new SettingsWindow(_service, _profiles, ProfileBox.SelectedIndex);
            settings.SetTabContents(CreateHistoryTab(), CreateNetworkTab(settings, pages => remoteScan = pages));
            await settings.ShowDialog(this);
            ReloadProfiles();
            if (remoteScan != null) await AcquireAsync(remote: remoteScan);
        };
        BrowseBtn.Click += OnBrowse;
        MainBtn.Click += OnScan;
        SaveBtn.Click += async (_, _) => await SaveAndClear();
        ClearBtn.Click += (_, _) => ClearAll();
        CancelBtn.Click += (_, _) => { if (_refill != null) _refill.TrySetResult(false); else _cts?.Cancel(); };

        PrevBtn.Click += (_, _) => ShowPage(_current - 1);
        NextBtn.Click += (_, _) => ShowPage(_current + 1);
        ZoomInBtn.Click += (_, _) => SetZoom(_zoom * 1.25);
        ZoomOutBtn.Click += (_, _) => SetZoom(_zoom / 1.25);
        FitBtn.Click += (_, _) => SetZoom(1);
        DeletePageBtn.Click += (_, _) => DeleteCurrent();
        RotateBtn.Click += (_, _) => EditCurrentPage(rotate: true);
        CropBtn.Click += (_, _) =>
        {
            if (CropOverlay.IsHitTestVisible) { ResetCrop(); Status.Text = ""; return; }
            CropOverlay.IsHitTestVisible = true;
            CropBtn.Content = "Отмена";
            Status.Text = "Выделите область страницы мышью";
        };
        CropOneBtn.Click += async (_, _) => await ApplyCropAsync(false);
        CropAllBtn.Click += async (_, _) => await ApplyCropAsync(true);
        CropOverlay.PointerPressed += (_, e) =>
        {
            if (!CropOverlay.IsHitTestVisible) return;
            _cropStart = e.GetPosition(CropOverlay);
            _cropRect = new Rect(_cropStart.Value, new Size(1, 1));
            CropSelection.IsVisible = true;
            e.Pointer.Capture(CropOverlay);
        };
        CropOverlay.PointerMoved += (_, e) =>
        {
            if (_cropStart is not { } start || !CropOverlay.IsHitTestVisible) return;
            UpdateCropSelection(start, e.GetPosition(CropOverlay));
        };
        CropOverlay.PointerReleased += (_, e) =>
        {
            if (_cropStart is not { } start) return;
            UpdateCropSelection(start, e.GetPosition(CropOverlay));
            _cropStart = null;
            e.Pointer.Capture(null);
            CropActions.IsVisible = _cropRect is not null;
            CropAllBtn.IsVisible = _pages.Count > 1;
        };
        PageScroll.SizeChanged += (_, _) => ApplyZoom();
        // Ctrl + колесо мыши: масштаб превью. Без Ctrl колесо прокручивает страницу как обычно.
        // Туннельная стадия: срабатываем раньше ScrollViewer, иначе он прокручивает страницу до масштабирования.
        PageScroll.AddHandler(InputElement.PointerWheelChangedEvent, (_, e) =>
        {
            if (!e.KeyModifiers.HasFlag(KeyModifiers.Control) || _pages.Count == 0) return;
            SetZoom(e.Delta.Y > 0 ? _zoom * 1.1 : _zoom / 1.1);
            e.Handled = true;
        }, RoutingStrategies.Tunnel);

        // Клавиша Del удаляет текущий лист. В полях ввода не перехватываем: там Del удаляет символы.
        KeyDown += (_, e) =>
        {
            if (HandleShortcut(e)) { e.Handled = true; return; }
            if (e.Key == Key.Delete && e.Source is not TextBox && _pages.Count > 0 && !_busy)
            {
                DeleteCurrent();
                e.Handled = true;
            }
        };

        Closing += (_, e) =>
        {
            if (!_busy) return;
            e.Cancel = true;
            _closeRequested = true;
            _cts?.Cancel();
        };
        Closed += (_, _) =>
        {
            ReleaseWorkspace();
            _service.Dispose();
        };

        SetupWorkspace();
        ReloadProfiles();
        RefreshUi(null);

        var t = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        t.Tick += (_, _) => Clock.Text = DateTime.Now.ToString("dd.MM.yyyy   HH:mm:ss");
        t.Start();
        Closed += (_,_) => t.Stop();
    }

    private ScanProfile? CurrentProfile
    {
        get
        {
            var i = ProfileBox.SelectedIndex;
            return i >= 0 && i < _profiles.Count ? _profiles[i] : null;
        }
    }

    private void ReloadProfiles()
    {
        var selectedId = CurrentProfile?.Id;
        _profiles = ProfileStore.Load(ProfileStore.DefaultPath);
        try
        {
            if (File.Exists(SharedPath)) _profiles.AddRange(ProfileStore.ReadShared(File.ReadAllText(SharedPath)));
        }
        catch (Exception ex) { ScanJournal.Record("Общие профили · " + ex.Message); }
        _loading = true;
        ProfileBox.ItemsSource = _profiles.Select(p => p.Name).ToList();
        ProfileBox.SelectedIndex = Math.Max(0, _profiles.FindIndex(p => p.Id == selectedId));
        _loading = false;
        FillFavorites();
        ApplyProfileToForm();
    }

    // Выбор профиля: подставляем формат сохранения и имя файла из профиля.
    private void ApplyProfileToForm()
    {
        var profile = CurrentProfile;
        if (profile is null) return;
        FormatBox.SelectedIndex = Math.Max(0, Array.IndexOf(Formats, profile.Format));
        RefreshName();
    }

    private void RefreshName()
    {
        var profile = CurrentProfile;
        if (profile is null) return;
        NameBox.Text = FileNaming.Render(profile.FileNameTemplate, profile.Name, 1, DateTime.Now);
    }

    private async void OnBrowse(object? sender, RoutedEventArgs e)
    {
        var folders = await StorageProvider.OpenFolderPickerAsync(
            new FolderPickerOpenOptions { Title = "Папка для сканов", AllowMultiple = false });
        if (folders.Count > 0 && folders[0].Path.IsFile)
        {
            FolderBox.Text = folders[0].Path.LocalPath;
            RememberFolder();
        }
    }

    // Запоминаем папку, чтобы при следующем запуске открывалась она.
    private void RememberFolder()
    {
        var folder = FolderBox.Text?.Trim();
        if (string.IsNullOrEmpty(folder)) return;
        try
        {
            AppSettingsStore.Save(AppSettingsStore.DefaultPath,
                new AppSettings { LastFolder = folder });
        }
        catch (Exception)
        {
            // Не получилось записать настройки: папка просто не запомнится.
        }
    }

    private OutputFormat CurrentFormat() => Formats[Math.Clamp(FormatBox.SelectedIndex, 0, Formats.Length - 1)];

    // Скан по профилю: страницы добавляются к списку. Со стекла приходит один лист за раз.
    private async void OnScan(object? sender, RoutedEventArgs e) => await AcquireAsync();

    private static string? RotationStatus(IEnumerable<ScannedPage> pages)
    {
        var warning = pages.FirstOrDefault(p => p.RotationWarning != null)?.RotationWarning;
        return warning == null ? null : $"Автоповорот пропущен. {warning}";
    }

    // Сохраняет все страницы в папку и очищает список. При ошибке страницы остаются.
    private async Task SaveAndClear()
    {
        var profile = CurrentProfile;
        if (profile is null || _pages.Count == 0 || _busy) return;

        _busy = true;
        RefreshUi("Сохранение…");
        try
        {
            var baseName = FileNaming.Render(NameBox.Text ?? "", profile.Name, 1, DateTime.Now);
            var pages = _pages.ToList();
            var folder = FolderBox.Text ?? "";
            var format = CurrentFormat();
            var progress = new Progress<string>(message => { if (_busy) Status.Text = message; });
            var files = await Task.Run(() => _service.ExportBatchAsync(pages, folder, baseName, format, profile, progress, default));
            _lastFiles = files;
            foreach (var file in files) ScanJournal.Record(file, true);
            ClearPages();
            RefreshName();
            Finish($"Сохранено файлов: {files.Count} · {RotationStatus(pages) ?? FolderBox.Text}");
        }
        catch (Exception ex)
        {
            Finish("Не удалось сохранить: " + ex.Message);
            if (!_closeRequested) await ShowScanError(ex.Message, "Ошибка сохранения");
        }
    }

    private void Finish(string status)
    {
        _cts?.Dispose();
        _cts = null;
        _busy = false;
        RefreshUi(status);
        if (_closeRequested) Dispatcher.UIThread.Post(Close);
    }

    // Состояние кнопок и панелей по текущему списку страниц.
    private void RefreshUi(string? status)
    {
        bool hasPages = _pages.Count > 0;

        MainBtn.IsEnabled = !_busy;
        ClearBtn.IsVisible = hasPages;
        ClearBtn.IsEnabled = !_busy;
        SaveBtn.IsEnabled = hasPages && !_busy;
        SaveBtn.Classes.Set("ready", SaveBtn.IsEnabled);

        CancelBtn.IsVisible = _cts != null;
        SettingsBtn.IsEnabled = ProfileBox.IsEnabled = !_busy;
        CropActions.IsEnabled = CropBtn.IsEnabled = RotateBtn.IsEnabled = DeletePageBtn.IsEnabled = !_busy;

        RefreshWorkspace(hasPages);
        EmptyText.IsVisible = !hasPages;
        PageScroll.IsVisible = hasPages && !Overview.IsVisible;
        Toolbar.IsVisible = hasPages;

        Status.Text = status ?? $"Готов · Страниц: {_pages.Count}";
    }

    // Миниатюры строятся заново из текущего списка, чтобы номера и выделение всегда были верными.
    private void RebuildThumbs()
    {
        Thumbs.Children.Clear();
        _thumbs.Clear();

        for (int i = 0; i < _previews.Count; i++) AppendThumb(i);
    }

    private void AppendThumb(int index)
    {
        var thumb = new Border
        {
            BorderThickness = new Thickness(2),
            BorderBrush = new SolidColorBrush(Color.Parse("#64748B")),
            Background = Brushes.White,
            Cursor = new Cursor(StandardCursorType.Hand),
            Child = new Image { Source = _previews[index], Stretch = Stretch.Uniform },
        };
        WireThumb(thumb, index);
        _thumbs.Add(thumb);

        Thumbs.Children.Add(new StackPanel
        {
            Spacing = 4,
            Children =
            {
                thumb,
                new TextBlock
                {
                    Text = (index + 1).ToString(),
                    Foreground = new SolidColorBrush(Color.Parse("#64748B")),
                    FontSize = 11,
                    HorizontalAlignment = HorizontalAlignment.Center,
                },
            },
        });
    }

    private Bitmap ToBitmap(ScannedPage page)
    {
        if (page.Checkpoint == null)
            _journal.Capture(page, _service.EncodePng(page));
        using var stream = _journal.Open(page);
        return Bitmap.DecodeToWidth(stream, 340);
    }

    private void ShowPage(int index, bool keepSelection = false)
    {
        if (_pages.Count == 0) return;
        _current = Math.Clamp(index, 0, _pages.Count - 1);
        if (!keepSelection)
        {
            _selection.Clear();
            _selection.Add(_current);
            _anchor = _current;
        }
        using var stream = _journal.Open(_pages[_current]);
        var preview = Bitmap.DecodeToWidth(stream, 1600);
        PageImage.Source = preview;
        _large?.Dispose();
        _large = preview;
        ResetCrop();
        UpdatePageCounter();

        for (int i = 0; i < _thumbs.Count; i++)
        {
            _thumbs[i].BorderBrush = new SolidColorBrush(Color.Parse(_selection.Contains(i) ? "#397BDF" : "#64748B"));
        }

        ApplyZoom();
        ShowDetails();
    }

    private void UpdatePageCounter()
    {
        PageLabel.Text = $"{_current + 1} / {_pages.Count}";
        PrevBtn.IsEnabled = _current > 0;
        NextBtn.IsEnabled = _current < _pages.Count - 1;
    }

    private void ResetCrop()
    {
        CropActions.IsVisible = false;
        _cropStart = null;
        _cropRect = null;
        CropSelection.IsVisible = false;
        CropOverlay.IsHitTestVisible = false;
        CropBtn.Content = "Кадрировать";
    }

    private async Task ApplyCropAsync(bool all)
    {
        if (_busy || _pages.Count == 0 || _cropRect is not { } rect) return;
        int current = _current;
        int[] indices = all ? Enumerable.Range(0, _pages.Count).ToArray() : [current];
        var changes = new List<(int Index, ScannedPage Page, Bitmap Preview)>();
        ResetCrop();
        _busy = true;
        RefreshUi("Кадрирование…");
        try
        {
            foreach (int i in indices)
            {
                Status.Text = $"Кадрирование {changes.Count + 1} из {indices.Length}";
                var page = _pages[i].Copy();
                try
                {
                    var preview = await Task.Run(() =>
                    {
                        _service.Crop(page, rect.Left, rect.Top, rect.Right, rect.Bottom);
                        return ToBitmap(page);
                    });
                    changes.Add((i, page, preview));
                }
                catch { page.Dispose(); throw; }
            }
            RememberEdit();
            foreach (var (i, page, preview) in changes)
            {
                _pages[i].Dispose();
                _previews[i].Dispose();
                _pages[i] = page;
                _previews[i] = preview;
            }
            changes.Clear();
            SyncView(current, true);
            Finish(Status.Text ?? "");
        }
        catch (Exception ex)
        {
            foreach (var change in changes) { change.Page.Dispose(); change.Preview.Dispose(); }
            Finish("Ошибка кадрирования: " + ex.Message);
        }
    }

    private void UpdateCropSelection(Point a, Point b)
    {
        double left = Math.Clamp(Math.Min(a.X, b.X), 0, CropOverlay.Bounds.Width);
        double top = Math.Clamp(Math.Min(a.Y, b.Y), 0, CropOverlay.Bounds.Height);
        double right = Math.Clamp(Math.Max(a.X, b.X), 0, CropOverlay.Bounds.Width);
        double bottom = Math.Clamp(Math.Max(a.Y, b.Y), 0, CropOverlay.Bounds.Height);
        double w = CropOverlay.Bounds.Width, h = CropOverlay.Bounds.Height;
        _cropRect = right - left >= 2 && bottom - top >= 2
            ? new Rect(left / w, top / h, (right - left) / w, (bottom - top) / h) : null;
        Canvas.SetLeft(CropSelection, left);
        Canvas.SetTop(CropSelection, top);
        CropSelection.Width = right - left;
        CropSelection.Height = bottom - top;
    }

    private void EditCurrentPage(bool rotate)
    {
        if (_busy || _pages.Count == 0) return;
        if (Overview.IsVisible) ToggleGrid();
        RememberEdit();
        foreach (var i in Selected()) _service.Rotate(_pages[i]);
        RefreshCurrentPreview();
    }

    private void RefreshCurrentPreview()
    {
        try
        {
            foreach (var i in Selected())
            {
                var old = _previews[i];
                _previews[i] = ToBitmap(_pages[i]);
                old.Dispose();
            }
            SyncView(_current, true);
        }
        catch (Exception ex) { RefreshUi(ex.Message); }
    }

    private void DeleteCurrent()
    {
        if (_busy || _pages.Count == 0) return;
        if (Overview.IsVisible) ToggleGrid();
        RememberEdit();
        foreach (var i in Selected().Reverse()) RemoveAt(i);
        SyncView(_current);
    }

    private void ClearAll()
    {
        if (_busy) return;
        RememberEdit();
        DropPages();
        SyncView(0);
    }

    private void SetZoom(double zoom)
    {
        _zoom = Math.Clamp(zoom, MinZoom, MaxZoom);
        ApplyZoom();
    }

    // Размер картинки: «по размеру» вписывает страницу в окно, дальше масштаб от него.
    private void ApplyZoom()
    {
        if (_pages.Count == 0 || _current >= _previews.Count) return;
        var bmp = _large ?? _previews[_current];
        double pw = bmp.PixelSize.Width;
        double ph = bmp.PixelSize.Height;

        double viewW = PageScroll.Bounds.Width - PreviewMargin;
        double viewH = PageScroll.Bounds.Height - PreviewMargin;
        double fit = (viewW > 0 && viewH > 0) ? Math.Min(viewW / pw, viewH / ph) : 0.5;

        double scale = fit * _zoom;
        PageImage.Width = pw * scale;
        PageImage.Height = ph * scale;
        if (_cropRect is { } rect)
        {
            Canvas.SetLeft(CropSelection, rect.Left * PageImage.Width);
            Canvas.SetTop(CropSelection, rect.Top * PageImage.Height);
            CropSelection.Width = rect.Width * PageImage.Width;
            CropSelection.Height = rect.Height * PageImage.Height;
        }
        ZoomLabel.Text = $"{Math.Round(scale * 100)}%";
    }

    private void ClearPages()
    {
        DropPages();
        Forget(_undo);
        Forget(_redo);
        try { _journal.Clear(); } catch (IOException ex) { ScanJournal.Record(ex.Message); }
        RefreshUi(null);
    }

    private void DropPages()
    {
        PageImage.Source = null;
        _large?.Dispose();
        _large = null;
        _selection.Clear();
        _separator = false;
        Tiles.Children.Clear();
        Overview.IsVisible = false;
        foreach (var p in _pages) p.Dispose();
        foreach (var b in _previews) b.Dispose();
        _pages.Clear();
        _previews.Clear();
        _pages.TrimExcess();
        _previews.TrimExcess();
        RebuildThumbs();
        _current = 0;
        _zoom = 1;
        _cropRect = null;
        _cropStart = null;
        RefreshUi(null);
    }
}


