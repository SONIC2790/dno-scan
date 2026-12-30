using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using DNO.Scan.Core;

namespace DNO.Scan.App;

public partial class SettingsWindow : Window
{
    private static readonly ScanDriver[] WindowsDrivers = { ScanDriver.Wia, ScanDriver.Twain, ScanDriver.Escl };
    private static readonly ScanDriver[] LinuxDrivers = { ScanDriver.Sane, ScanDriver.Escl };
    private static readonly SourceKind[] Sources = { SourceKind.Glass, SourceKind.Feeder };
    private static readonly string[] SourceLabels = { "Стекло", "Устройство подачи (ADF)" };
    private static readonly string[] SidesLabels = { "1 сторона", "2 стороны" };
    private static readonly string[] PageSizes = PaperFormat.All.Select(f => f.Name).Append("Custom").ToArray();
    private static readonly int[] Dpis = { 100, 200, 300, 600 };
    private static readonly ColorMode[] Colors = { ColorMode.Color, ColorMode.Grayscale, ColorMode.BlackAndWhite };
    private static readonly string[] ColorLabels = { "Цветной", "Оттенки серого", "Чёрно-белый" };
    private static readonly OutputFormat[] Formats = { OutputFormat.Pdf, OutputFormat.Jpg, OutputFormat.Png, OutputFormat.Tiff, OutputFormat.TiffLossless, OutputFormat.Txt, OutputFormat.Docx };
    private static readonly string[] FormatLabels = { "PDF", "JPG", "PNG", "TIFF", "TIFF (Без потери качества)", "TXT · текст", "DOCX · текст" };

    private readonly ScanService _service;
    private readonly List<ScanProfile> _profiles;
    private readonly ScanDriver[] _drivers = OperatingSystem.IsWindows() ? WindowsDrivers : LinuxDrivers;
    private ScanProfile? _current;
    private List<ScannerInfo> _scanners = new();
    private bool _suspend;
    private CancellationTokenSource? _connection;
    private int _searchVersion;

    public SettingsWindow(ScanService service, List<ScanProfile> profiles, int selectedIndex = 0)
    {
        InitializeComponent();
        WindowChrome.Attach(this, TitleBar);
        _service = service;
        _profiles = profiles;

        DriverBox.ItemsSource = _drivers.Select(DriverLabel).ToList();
        SourceBox.ItemsSource = SourceLabels;
        SidesBox.ItemsSource = SidesLabels;
        PageSizeBox.ItemsSource = PaperFormat.All.Select(f => f.ToString()).Append("Свой размер…").ToArray();
        PageSizeBox.SelectionChanged += (_, _) => CustomPaper.IsVisible = PageSizeBox.SelectedIndex == PaperFormat.All.Count;
        DpiBox.ItemsSource = Dpis.Select(d => $"{d} dpi").ToList();
        ColorBox.ItemsSource = ColorLabels;
        OutputFormatBox.ItemsSource = FormatLabels;

        ProfileList.SelectionChanged += (_, _) =>
        {
            if (_suspend) return;
            CommitForm();
            SelectProfile(ProfileList.SelectedIndex);
        };
        AddBtn.Click += (_, _) =>
        {
            CommitForm();
            _profiles.Add(new ScanProfile { Name = "Новый профиль" });
            RefreshList(_profiles.Count - 1);
        };
        CopyBtn.Click += (_, _) =>
        {
            if (_current is null) return;
            CommitForm();
            _profiles.Add(_current.Copy());
            RefreshList(_profiles.Count - 1);
        };
        DelBtn.Click += (_, _) =>
        {
            if (_current is null || _profiles.Count <= 1) return;
            var index = _profiles.IndexOf(_current);
            _profiles.RemoveAt(index);
            _current = null;
            RefreshList(Math.Min(index, _profiles.Count - 1));
        };
        StatusBtn.Click += async (_, _) =>
        {
            var device = _scanners.ElementAtOrDefault(ScannerBox.SelectedIndex);
            if (device == null) { ScannerStatus.Text = "Выберите сканер."; return; }
            var driver = _drivers[DriverBox.SelectedIndex];
            var version = ++_searchVersion;
            SetSearching(true);
            ScannerStatus.Text = "Проверка…";
            try
            {
                var message = await _service.StatusAsync(driver, device.Id);
                if (version == _searchVersion) ScannerStatus.Text = message;
                ScanJournal.Record($"{driver} · {device.Name} · {message}");
            }
            catch (Exception ex) { if (version == _searchVersion) ScannerStatus.Text = ex.Message; }
            finally { if (version == _searchVersion) SetSearching(false); }
        };
        RefreshBtn.Click += async (_, _) => await RefreshScannersAsync();
        ConnectBtn.Click += async (_, _) => await ConnectAsync();
        Closed += (_, _) => CancelSearch();
        ScannerBox.SelectionChanged += (_, _) =>
        {
            var scanner = _scanners.ElementAtOrDefault(ScannerBox.SelectedIndex);
            NetworkAddress.Text = NetworkScanner.IsDirect(scanner?.Id) ? scanner!.Id : "";
        };
        DriverBox.SelectionChanged += (_, _) =>
        {
            if (_suspend) return;
            CancelSearch();
            NetworkAddress.Text = "";
            _scanners = new List<ScannerInfo>();
            SetScannerItems(_scanners, null);
            ScannerStatus.Text = "Драйвер изменён. Нажмите «Обновить», чтобы найти сканеры.";
        };
        ProfileNameBox.TextChanged += (_, _) => UpdatePreview();
        BrightnessSlider.PropertyChanged += (_, e) =>
        {
            if (e.Property == RangeBase.ValueProperty)
                BrightnessValue.Text = Math.Round(BrightnessSlider.Value).ToString();
        };
        ContrastSlider.PropertyChanged += (_, e) =>
        {
            if (e.Property == RangeBase.ValueProperty)
                ContrastValue.Text = Math.Round(ContrastSlider.Value).ToString();
        };
        ProfileNameBox.LostFocus += (_, _) =>
        {
            if (_current is null) return;
            CommitForm();
            RefreshList(_profiles.IndexOf(_current));
        };
        NameTemplateBox.TextChanged += (_, _) => UpdatePreview();
        SaveBtn.Click += (_, _) =>
        {
            CommitForm();
            try { ProfileStore.Save(ProfileStore.DefaultPath, _profiles); }
            catch (Exception ex) { ScannerStatus.Text = ex.Message; return; }
            Close();
        };

        RefreshList(Math.Clamp(selectedIndex, 0, _profiles.Count - 1));
        Opened += async (_, _) =>
        {
            if (!NetworkScanner.IsDirect(_current?.DeviceId)) await RefreshScannersAsync(false);
        };
    }

    internal void SetTabContents(Control history, Control network)
    {
        HistoryTab.Content = history;
        NetworkTab.Content = network;
    }

    internal ScanProfile? SelectedProfile
    {
        get
        {
            CommitForm();
            return _current;
        }
    }

    internal ScanProfile AssignNetworkScanner(ScannerInfo scanner)
    {
        var profile = SelectedProfile ?? throw new InvalidOperationException("Выберите профиль.");
        if (profile.Shared)
            throw new InvalidOperationException("Для назначения сканера создайте локальную копию общего профиля.");

        profile.Driver = ScanDriver.Escl;
        profile.DeviceId = scanner.Id;
        profile.DeviceName = scanner.Name;
        LoadForm(profile);
        ProfileStore.Save(ProfileStore.DefaultPath, _profiles);
        return profile;
    }

    internal void ReplaceSharedProfiles(IReadOnlyList<ScanProfile> profiles)
    {
        var selectedId = SelectedProfile?.Id;
        _profiles.RemoveAll(profile => profile.Shared);
        _profiles.AddRange(profiles);
        RefreshList(Math.Max(0, _profiles.FindIndex(profile => profile.Id == selectedId)));
    }

    private static string DriverLabel(ScanDriver d) => d switch
    {
        ScanDriver.Wia => "WIA",
        ScanDriver.Twain => "TWAIN",
        ScanDriver.Sane => "SANE",
        _ => "eSCL · поиск в сети",
    };

    private void RefreshList(int select)
    {
        _suspend = true;
        ProfileList.ItemsSource = null;
        ProfileList.ItemsSource = _profiles.ToList();
        ProfileList.SelectedIndex = select;
        _suspend = false;
        SelectProfile(select);
    }

    private void SelectProfile(int index)
    {
        if (index < 0 || index >= _profiles.Count)
        {
            _current = null;
            return;
        }
        _current = _profiles[index];
        LoadForm(_current);
        DelBtn.IsEnabled = !_current.Shared && _profiles.Count(p => !p.Shared) > 1;
    }

    private void LoadForm(ScanProfile p)
    {
        CancelSearch();
        _suspend = true;
        ProfileNameBox.Text = p.Name;
        DriverBox.SelectedIndex = Math.Max(0, Array.IndexOf(_drivers, p.Driver));
        _scanners = string.IsNullOrEmpty(p.DeviceId) ? [] : [new ScannerInfo(p.DeviceId, p.DeviceName ?? p.DeviceId)];
        SetScannerItems(_scanners, p.DeviceId);
        NetworkAddress.Text = NetworkScanner.IsDirect(p.DeviceId) ? p.DeviceId : "";
        ScannerStatus.Text = _scanners.Count == 0 ? "Нажмите «Обновить», чтобы найти сканеры." : "";
        SourceBox.SelectedIndex = Math.Max(0, Array.IndexOf(Sources, p.Source));
        SidesBox.SelectedIndex = p.Sides == SidesMode.Two ? 1 : 0;
        PaperWidth.Value = p.CustomWidthMm;
        PaperHeight.Value = p.CustomHeightMm;
        PageSizeBox.SelectedIndex = Array.IndexOf(PageSizes, p.PageSize) is var index && index >= 0
            ? index : Array.IndexOf(PageSizes, "A4");
        DpiBox.SelectedIndex = Math.Max(0, Array.IndexOf(Dpis, p.Dpi));
        ColorBox.SelectedIndex = Math.Max(0, Array.IndexOf(Colors, p.Color));
        OutputFormatBox.SelectedIndex = Math.Max(0, Array.IndexOf(Formats, p.Format));
        FavoriteBox.IsChecked = p.Favorite;
        SkipBlankBox.IsChecked = p.SkipBlank;
        TrimBox.IsChecked = p.Trim;
        AutoSizeBox.IsChecked = p.AutoSize;
        CleanBox.IsChecked = p.Clean;
        HolesBox.IsChecked = p.Holes;
        AutoColorBox.IsChecked = p.AutoColor;
        BookBox.IsChecked = p.Book;
        ContinuousBox.IsChecked = p.Continuous;
        IntervalBox.Value = p.Interval;
        BatchSizeBox.Value = p.BatchSize;
        SplitBox.SelectedIndex = (int)p.Split;
        NamingBox.SelectedIndex = (int)p.Naming;
        AutoSaveBox.IsChecked = p.AutoSave;
        MultiPageBox.IsChecked = p.MultiPage;
        AutoRotate180Box.IsChecked = p.AutoRotate180;
        AutoRotate90Box.IsChecked = p.AutoRotate90;
        PdfOcrBox.IsChecked = p.PdfOcr;
        BrightnessSlider.Value = p.Brightness;
        ContrastSlider.Value = p.Contrast;
        BrightnessValue.Text = p.Brightness.ToString();
        ContrastValue.Text = p.Contrast.ToString();
        NameTemplateBox.Text = p.FileNameTemplate;
        _suspend = false;
        UpdatePreview();
    }

    // Переносит значения полей в текущий профиль.
    private void CommitForm()
    {
        if (_current is null || _suspend) return;

        _current.Name = string.IsNullOrWhiteSpace(ProfileNameBox.Text) ? "Профиль" : ProfileNameBox.Text.Trim();
        _current.Driver = _drivers[Math.Clamp(DriverBox.SelectedIndex, 0, _drivers.Length - 1)];
        var scanner = _scanners.ElementAtOrDefault(ScannerBox.SelectedIndex);
        _current.DeviceId = scanner?.Id;
        _current.DeviceName = scanner?.Name;
        _current.Source = Sources[Math.Clamp(SourceBox.SelectedIndex, 0, Sources.Length - 1)];
        _current.Sides = SidesBox.SelectedIndex == 1 ? SidesMode.Two : SidesMode.One;
        _current.PageSize = PageSizeBox.SelectedIndex < 0 ? "A4" : PageSizes[PageSizeBox.SelectedIndex];
        _current.CustomWidthMm = PaperWidth.Value ?? 210;
        _current.CustomHeightMm = PaperHeight.Value ?? 297;
        _current.Dpi = Dpis[Math.Clamp(DpiBox.SelectedIndex, 0, Dpis.Length - 1)];
        _current.Color = Colors[Math.Clamp(ColorBox.SelectedIndex, 0, Colors.Length - 1)];
        _current.Format = Formats[Math.Clamp(OutputFormatBox.SelectedIndex, 0, Formats.Length - 1)];
        _current.Favorite = FavoriteBox.IsChecked == true;
        _current.SkipBlank = SkipBlankBox.IsChecked == true;
        _current.Trim = TrimBox.IsChecked == true;
        _current.AutoSize = AutoSizeBox.IsChecked == true;
        _current.Clean = CleanBox.IsChecked == true;
        _current.Holes = HolesBox.IsChecked == true;
        _current.AutoColor = AutoColorBox.IsChecked == true;
        _current.Book = BookBox.IsChecked == true;
        _current.Continuous = ContinuousBox.IsChecked == true;
        _current.Interval = (int)(IntervalBox.Value ?? 5);
        _current.BatchSize = (int)(BatchSizeBox.Value ?? 2);
        _current.Split = (Separation)Math.Max(0, SplitBox.SelectedIndex);
        _current.Naming = (Naming)Math.Max(0, NamingBox.SelectedIndex);
        _current.AutoSave = AutoSaveBox.IsChecked == true;
        _current.MultiPage = MultiPageBox.IsChecked == true;
        _current.AutoRotate180 = AutoRotate180Box.IsChecked == true;
        _current.AutoRotate90 = AutoRotate90Box.IsChecked == true;
        _current.PdfOcr = PdfOcrBox.IsChecked == true;
        _current.Brightness = (int)Math.Round(BrightnessSlider.Value);
        _current.Contrast = (int)Math.Round(ContrastSlider.Value);
        _current.FileNameTemplate = NameTemplateBox.Text ?? "";
    }

    private void SetSearching(bool active)
    {
        SearchProgress.IsVisible = active;
        RefreshBtn.IsEnabled = StatusBtn.IsEnabled = !active && _connection == null;
    }

    private void CancelSearch()
    {
        _searchVersion++;
        _connection?.Cancel();
        SetSearching(false);
    }

    private async Task ConnectAsync()
    {
        if (_connection != null)
        {
            CancelSearch();
            ScannerStatus.Text = "Подключение отменено.";
            return;
        }
        CancelSearch();
        using var request = new CancellationTokenSource();
        _connection = request;
        ConnectBtn.Content = "Отмена";
        SetSearching(true);
        NetworkAddress.IsReadOnly = true;
        SaveBtn.IsEnabled = RefreshBtn.IsEnabled = ScannerBox.IsEnabled = false;
        ScannerStatus.Text = "Проверка сетевого сканера…";
        try
        {
            var scanner = await NetworkScanner.ConnectAsync(NetworkAddress.Text ?? "", request.Token);
            if (request.IsCancellationRequested) return;
            _suspend = true;
            if (DriverBox.SelectedIndex != Array.IndexOf(_drivers, ScanDriver.Escl))
                _scanners.Clear();
            DriverBox.SelectedIndex = Array.IndexOf(_drivers, ScanDriver.Escl);
            _suspend = false;
            _scanners.RemoveAll(s => s.Id == scanner.Id);
            _scanners.Insert(0, scanner);
            SetScannerItems(_scanners, scanner.Id);
            NetworkAddress.Text = scanner.Id;
            ScannerStatus.Text = "Сканер подключён. Нажмите «Сохранить», чтобы запомнить адрес.";
        }
        catch (Exception ex)
        {
            if (!request.IsCancellationRequested) ScannerStatus.Text = ex.Message;
        }
        finally
        {
            _connection = null;
            ConnectBtn.Content = "Подключить";
            NetworkAddress.IsReadOnly = false;
            SaveBtn.IsEnabled = ScannerBox.IsEnabled = true;
            SetSearching(false);
        }
    }

    private async Task RefreshScannersAsync(bool refresh = true)
    {
        if (_current is null) return;
        var driver = _drivers[Math.Clamp(DriverBox.SelectedIndex, 0, _drivers.Length - 1)];
        var version = ++_searchVersion;
        SetSearching(true);
        ScannerStatus.Text = $"Ищем сканеры · {DriverLabel(driver)}…";
        try
        {
            var found = await _service.GetScannersAsync(driver, refresh);
            if (version != _searchVersion) return;
            var selected = _scanners.ElementAtOrDefault(ScannerBox.SelectedIndex);
            var count = found.Count;
            if (selected != null && found.All(s => s.Id != selected.Id))
                found.Insert(0, selected);
            var preferred = selected ?? found.FirstOrDefault(x => x.Id.Contains("usb", StringComparison.OrdinalIgnoreCase));
            var address = NetworkAddress.Text;
            _scanners = found;
            SetScannerItems(_scanners, preferred?.Id);
            NetworkAddress.Text = address;
            ScannerStatus.Text = NetworkScanner.IsDirect(selected?.Id)
                ? $"Автопоиск: {count}. Для проверки адреса нажмите «Подключить»."
                : count == 0
                ? "Сканеры не найдены. Проверьте, что устройство включено и драйвер установлен."
                : $"Найдено: {count}";
        }
        catch (Exception ex)
        {
            if (version == _searchVersion) ScannerStatus.Text = "Ошибка поиска: " + ex.Message;
        }
        finally { if (version == _searchVersion) SetSearching(false); }
    }

    private void SetScannerItems(List<ScannerInfo> list, string? selectId)
    {
        ScannerBox.ItemsSource = list.Select(s => s.Name).ToList();
        var index = list.FindIndex(s => s.Id == selectId);
        ScannerBox.SelectedIndex = list.Count == 0 ? -1 : Math.Max(0, index);
    }

    private void UpdatePreview()
    {
        NamePreview.Text = "Пример: " + FileNaming.Render(NameTemplateBox.Text ?? "", ProfileNameBox.Text ?? "", 1, DateTime.Now) + ".pdf";
    }
}


