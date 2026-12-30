using System.Threading.Channels;
using NAPS2.Images;
using NAPS2.Images.Skia;
using NAPS2.Images.Transforms;
using NAPS2.Ocr;
using NAPS2.Pdf;
using System.IO.Compression;
using NAPS2.Scan;
using SkiaSharp;

namespace DNO.Scan.Core;

public sealed record ScannerInfo(string Id, string Name);

/// <summary>Одна отсканированная страница. Внутри — объект NAPS2, наружу не виден.</summary>
public sealed class ScannedPage : IDisposable
{
    public string? RotationWarning { get; internal set; }
    internal ProcessedImage Image { get; set; }
    public string? Text { get; internal set; }
    public string? Code { get; internal set; }
    public string? Checkpoint { get; set; }
    public (int Width, int Height) Pixels { get; set; }
    public long Bytes { get; set; }
    public int Dpi { get; set; } = 300;
    public bool BreakBefore { get; set; }
    public ScannedPage Copy() => new(Image.Clone()) { Text = Text, Code = Code, Checkpoint = Checkpoint, Pixels = Pixels, Bytes = Bytes, Dpi = Dpi, BreakBefore = BreakBefore };
    private void Invalidate() => Text = Code = Checkpoint = null;

    internal ScannedPage(ProcessedImage image) => Image = image;

    /// <summary>
    /// Яркость и контрастность в диапазоне −100…100 (как ползунки). NAPS2 работает в диапазоне ±1000:
    /// при яркости −1000 лист чёрный, при +1000 белый, поэтому значения умножаем на 10.
    /// Преобразования добавляются к странице и применяются при показе, сохранении и экспорте.
    /// </summary>
    internal void Adjust(int brightness, int contrast)
    {
        var image = Image;
        if (brightness != 0)
            image = image.WithTransform(new BrightnessTransform(Math.Clamp(brightness, -100, 100) * 10), true);
        if (contrast != 0)
            image = image.WithTransform(new TrueContrastTransform(Math.Clamp(contrast, -100, 100) * 10), true);
        Image = image;
    }

    internal void Replace(ProcessedImage image)
    {
        Invalidate();
        Image.Dispose();
        Image = image;
    }

    internal void Transform(NAPS2.Images.Transforms.Transform transform)
    {
        Invalidate();
        Image = Image.WithTransform(transform, true);
    }

    public void Dispose() => Image.Dispose();
}

/// <summary>Сканирование через NAPS2.Sdk: список сканеров, скан страниц и сохранение.</summary>
public sealed partial class ScanService : IDisposable
{
    private readonly ScanningContext _context;
    private readonly ScanController _controller;
    private readonly string? _workerError;

    public ScanService()
    {
        _context = new ScanningContext(new SkiaImageContext());
        _context.FileStorageManager = FileStorageManager.CreateFolder(Path.Combine(Path.GetTempPath(), "dno-" + Guid.NewGuid().ToString("N")));
        // NAPS2 1.6.1 exposes the queue settings on an internal context property.
        // Keep this compatibility adjustment here until the SDK exposes a public option.
        var queue = typeof(ScanningContext).GetProperty("OcrRequestQueue",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)?.GetValue(_context);
        if (queue != null)
        {
            queue.GetType().GetProperty("WorkerCount")?.SetValue(queue, Math.Clamp(Environment.ProcessorCount, 1, 4));
            queue.GetType().GetProperty("WorkerAddedLatency")?.SetValue(queue, 0);
        }
        _context.OcrEngine = TesseractOcrEngine.Bundled(Path.Combine(AppContext.BaseDirectory, "tessdata"));
        try
        {
            // Рабочий процесс NAPS2.Worker.exe нужен для TWAIN. Без него приложение всё равно должно открыться.
            if (OperatingSystem.IsWindows())
                _context.SetUpWin32Worker();
        }
        catch (Exception ex)
        {
            _workerError = ex.Message;
        }
        _controller = new ScanController(_context);
    }

    private void EnsureDriverAvailable(ScanDriver driver)
    {
        if (driver == ScanDriver.Twain && _workerError != null)
            throw new InvalidOperationException("TWAIN недоступен: рядом с программой нет NAPS2.Worker.exe. " + _workerError);
    }

    public async Task<string> StatusAsync(ScanDriver driver, string id)
    {
        if (driver == ScanDriver.Escl)
        {
            var uri = NetworkScanner.IsDirect(id) ? id :
                (await FindDevicesAsync(driver, false)).FirstOrDefault(d => d.ID == id)?.ConnectionUri;
            if (uri != null)
            {
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(7));
                var client = new NAPS2.Escl.Client.EsclClient(new Uri(uri)) { CancelToken = timeout.Token };
                var state = await client.GetStatus();
                return $"Сканер: {state.State} · податчик: {state.AdfState}";
            }
        }
        return (await GetScannersAsync(driver)).Any(d => d.Id == id) ? "Устройство доступно" : "Устройство не найдено";
    }

    // Объединяем одновременные запросы из профилей, сетевой вкладки и сканирования.
    private readonly Dictionary<ScanDriver, (Task<ScanDevice[]> Task, long Started)> _searches = new();

    private Task<ScanDevice[]> FindDevicesAsync(ScanDriver driver, bool refresh)
    {
        EnsureDriverAvailable(driver);
        lock (_searches)
        {
            var now = Environment.TickCount64;
            if (_searches.TryGetValue(driver, out var previous) &&
                (!previous.Task.IsCompleted || (!refresh && previous.Task.IsCompletedSuccessfully &&
                 previous.Task.Result.Length > 0 && now - previous.Started < 60_000)))
                return previous.Task;

            var search = Task.Run(async () => (await _controller.GetDeviceList(ToNaps(driver))).ToArray());
            _searches[driver] = (search, now);
            return search;
        }
    }

    public async Task<List<ScannerInfo>> GetScannersAsync(ScanDriver driver, bool refresh = true)
    {
        var devices = await FindDevicesAsync(driver, refresh);
        return devices.Select(d => new ScannerInfo(d.ID, d.Name)).ToList();
    }

    /// <summary>
    /// Скан по настройкам профиля. Со стекла приходит одна страница, из подачи (ADF/дуплекс) — все листы.
    /// </summary>
    public async IAsyncEnumerable<ScannedPage> ScanPagesAsync(ScanProfile profile,
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct)
    {
        var options = await BuildOptionsAsync(profile, profile.Dpi, ct);
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(ct);
        // В очередь кладём задачи в порядке подачи. Медленный поворот первого листа
        // не блокирует получение следующего, но и не меняет порядок страниц.
        var queue = Channel.CreateBounded<Task<ScannedPage>>(Math.Clamp(Environment.ProcessorCount - 1, 1, 3));
        var producer = ReceiveAsync();
        try
        {
            await foreach (var pending in queue.Reader.ReadAllAsync(ct))
            {
                var ready = await pending;
                if (ct.IsCancellationRequested)
                {
                    ready.Dispose();
                    ct.ThrowIfCancellationRequested();
                }
                yield return ready; // С этого момента страницей владеет вызывающий код.
            }
            await producer;
            ct.ThrowIfCancellationRequested();
        }
        finally
        {
            stop.Cancel();
            await producer;
            while (queue.Reader.TryRead(out var pending))
            {
                try { (await pending).Dispose(); }
                catch (Exception) { /* При ошибке PrepareAsync сам освобождает страницу. */ }
            }
        }

        async Task ReceiveAsync()
        {
            try
            {
                await foreach (var image in _controller.Scan(options, stop.Token).ConfigureAwait(false))
                {
                    var page = new ScannedPage(image) { Dpi = profile.Dpi };
                    try
                    {
                        await queue.Writer.WaitToWriteAsync(stop.Token).ConfigureAwait(false);
                        queue.Writer.TryWrite(Task.Run(() => PrepareAsync(page, profile, stop.Token)));
                    }
                    catch
                    {
                        page.Dispose();
                        throw;
                    }
                }
                queue.Writer.Complete();
            }
            catch (Exception ex) { queue.Writer.Complete(ex); }
        }
    }

    private async Task<ScannedPage> PrepareAsync(ScannedPage page, ScanProfile profile, CancellationToken token)
    {
        try
        {
            token.ThrowIfCancellationRequested();
            page.Adjust(profile.Brightness, profile.Contrast);
            if (profile.AutoRotate180 || profile.AutoRotate90)
            {
                try
                {
                    using var rendered = _context.ImageContext.Render(page.Image);
                    var angle = await PageOrientation.DetectAsync(((SkiaImage)rendered).Bitmap, token);
                    if (angle == 180 && profile.AutoRotate180 || angle is 90 or 270 && profile.AutoRotate90)
                        page.Transform(new RotationTransform(angle));
                }
                catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
                catch (Exception ex) { page.RotationWarning = ex.Message; }
            }
            token.ThrowIfCancellationRequested();
            return page;
        }
        catch
        {
            page.Dispose();
            throw;
        }
    }

    public byte[] EncodePng(ScannedPage page)
    {
        using var rendered = _context.ImageContext.Render(page.Image);
        using var stream = new MemoryStream();
        rendered.Save(stream, ImageFileFormat.Png, new ImageSaveOptions());
        return stream.ToArray();
    }

    public void Rotate(ScannedPage page)
    {
        page.Transform(new RotationTransform(90));
    }

    public void Crop(ScannedPage page, double left, double top, double right, double bottom)
    {
        using var bitmap = _context.ImageContext.Render(page.Image);
        int x = Math.Clamp((int)Math.Round(left * bitmap.Width), 0, bitmap.Width - 1);
        int y = Math.Clamp((int)Math.Round(top * bitmap.Height), 0, bitmap.Height - 1);
        int r = Math.Clamp((int)Math.Round(right * bitmap.Width), x + 1, bitmap.Width);
        int b = Math.Clamp((int)Math.Round(bottom * bitmap.Height), y + 1, bitmap.Height);
        page.Transform(new CropTransform(x, bitmap.Width - r, y, bitmap.Height - b, bitmap.Width, bitmap.Height));
    }

    /// <summary>
    /// Сохраняет страницы. PDF и TIFF при multiPage = true пишутся одним файлом (все страницы внутри),
    /// иначе — по файлу на страницу. JPG и PNG всегда по файлу на страницу.
    /// </summary>
    public async Task<List<string>> SaveAsync(IReadOnlyList<ScannedPage> pages, string folder, string baseName,
        OutputFormat format, bool multiPage, bool pdfOcr = true)
    {
        Directory.CreateDirectory(folder);
        var written = new List<string>();

        if (multiPage && format == OutputFormat.Pdf)
        {
            var path = UniquePath(folder, baseName, ".pdf");
            await SaveAtomically(path, temp => ExportPdf(temp, pages, pdfOcr));
            written.Add(path);
            return written;
        }

        if (multiPage && IsTiff(format))
        {
            var path = UniquePath(folder, baseName, ".tif");
            await SaveAtomically(path, temp => { WriteTiff(temp, pages, format == OutputFormat.TiffLossless); return Task.CompletedTask; });
            written.Add(path);
            return written;
        }

        var ext = format switch
        {
            OutputFormat.Pdf => ".pdf",
            OutputFormat.Jpg => ".jpg",
            OutputFormat.Png => ".png",
            _ => ".tif",
        };

        var results = new string[pages.Count];
        await Parallel.ForEachAsync(Enumerable.Range(0, pages.Count), new ParallelOptions
        {
            MaxDegreeOfParallelism = Math.Clamp(Environment.ProcessorCount, 1, 4),
        }, async (i, _) =>
        {
            var name = pages.Count == 1 ? baseName : $"{baseName}_{i + 1:000}";
            var path = UniquePath(folder, name, ext);
            switch (format)
            {
                case OutputFormat.Pdf:
                    await SaveAtomically(path, temp => ExportPdf(temp, new[] { pages[i] }, pdfOcr));
                    break;
                case OutputFormat.Tiff:
                case OutputFormat.TiffLossless:
                    // NAPS2.Images.Skia не умеет писать TIFF, поэтому пишем сами.
                    await SaveAtomically(path, temp => { WriteTiff(temp, new[] { pages[i] }, format == OutputFormat.TiffLossless); return Task.CompletedTask; });
                    break;
                default:
                    await SaveAtomically(path, temp =>
                    {
                        using var rendered = _context.ImageContext.Render(pages[i].Image);
                        rendered.Save(temp, format == OutputFormat.Jpg ? ImageFileFormat.Jpeg : ImageFileFormat.Png,
                            new ImageSaveOptions());
                        return Task.CompletedTask;
                    });
                    break;
            }
            results[i] = path;
        });
        written.AddRange(results);
        return written;
    }

    private async Task ExportPdf(string path, IEnumerable<ScannedPage> pages, bool ocr)
    {
        await new PdfExporter(_context).Export(
            path,
            pages.Select(p => p.Image).ToList(),
            new PdfExportParams(),
            ocr ? new OcrParams("rus+eng", OcrMode.Fast, 0) : OcrParams.Empty,
            default);
    }

    private static async Task SaveAtomically(string path, Func<string, Task> save)
    {
        var temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            await save(temp);
            File.Move(temp, path);
        }
        finally
        {
            try { if (File.Exists(temp)) File.Delete(temp); }
            catch (Exception) { }
        }
    }

    private static bool IsTiff(OutputFormat format) => format is OutputFormat.Tiff or OutputFormat.TiffLossless;

    /// <summary>
    /// Пишет RGB TIFF (8 бит на канал, одна полоса на страницу) из отрендеренных страниц.
    /// compressed = false: без сжатия. compressed = true: Adobe Deflate (сжатие без потерь).
    /// Несколько страниц складываются в один файл: каждая страница — свой IFD, связанные цепочкой.
    /// </summary>
    private void WriteTiff(string path, IReadOnlyList<ScannedPage> pages, bool compressed)
    {
        if (pages.Count == 0) throw new ArgumentException("Нет страниц для сохранения.", nameof(pages));
        const ushort entries = 13;
        const int ifdSize = 2 + entries * 12 + 4;
        using var fs = File.Create(path);
        using var w = new BinaryWriter(fs);
        w.Write((byte)'I'); w.Write((byte)'I');           // порядок байтов: little-endian
        w.Write((ushort)42);
        w.Write(8u);
        long previousNextOffset = 0;

        void Entry(ushort tag, ushort type, uint count, uint value)
        {
            w.Write(tag); w.Write(type); w.Write(count); w.Write(value);
        }

        foreach (var page in pages)
        {
            var ifdOffset = fs.Position;
            if (previousNextOffset != 0)
            {
                fs.Position = previousNextOffset;
                w.Write(checked((uint)ifdOffset));
                fs.Position = ifdOffset;
            }
            using var rendered = _context.ImageContext.Render(page.Image);
            var (width, height, rgb) = ToRgb(((SkiaImage)rendered).Bitmap);
            var dpiX = ToDpi(page.Dpi);
            var dpiY = dpiX;
            var data = compressed ? Deflate(rgb) : rgb;
            long bitsOffset = ifdOffset + ifdSize;
            long xResolutionOffset = bitsOffset + 6;
            long yResolutionOffset = xResolutionOffset + 8;
            long dataOffset = yResolutionOffset + 8;
            previousNextOffset = ifdOffset + 2 + entries * 12;
            w.Write(entries);
            Entry(256, 4, 1, (uint)width);              // ImageWidth
            Entry(257, 4, 1, (uint)height);             // ImageLength
            Entry(258, 3, 3, (uint)bitsOffset);         // BitsPerSample: 8, 8, 8
            Entry(259, 3, 1, compressed ? 8u : 1u);     // Compression: 8 = Adobe Deflate, 1 = нет
            Entry(262, 3, 1, 2);                        // Photometric: RGB
            Entry(273, 4, 1, (uint)dataOffset);         // StripOffsets
            Entry(277, 3, 1, 3);                        // SamplesPerPixel
            Entry(278, 4, 1, (uint)height);             // RowsPerStrip: одна полоса
            Entry(279, 4, 1, (uint)data.Length);        // StripByteCounts
            Entry(282, 5, 1, (uint)xResolutionOffset);  // XResolution
            Entry(283, 5, 1, (uint)yResolutionOffset);  // YResolution
            Entry(284, 3, 1, 1);                        // PlanarConfiguration: чанки
            Entry(296, 3, 1, 2);                        // ResolutionUnit: inch
            w.Write(0u);                        // адрес следующего IFD (0 — последний)

            w.Write((ushort)8); w.Write((ushort)8); w.Write((ushort)8);
            w.Write(dpiX); w.Write(1u);
            w.Write(dpiY); w.Write(1u);
            w.Write(data);
            if (fs.Position % 2 == 1) w.Write((byte)0);
        }
    }

    private static uint ToDpi(float value) => float.IsFinite(value) && value >= 1 && value <= 9600
        ? (uint)Math.Round(value)
        : 300;

    // zlib-поток (RFC 1950): именно так TIFF хранит данные с Adobe Deflate.
    private static byte[] Deflate(byte[] data)
    {
        using var output = new MemoryStream();
        using (var zlib = new ZLibStream(output, CompressionLevel.Fastest, leaveOpen: true))
        {
            zlib.Write(data, 0, data.Length);
        }
        return output.ToArray();
    }

    private static (int Width, int Height, byte[] Rgb) ToRgb(SKBitmap source)
    {
        using var rgbx = source.Copy(SKColorType.Rgb888x);
        int width = rgbx.Width, height = rgbx.Height;
        var src = rgbx.Bytes;

        var rgb = new byte[width * height * 3];
        for (int i = 0, j = 0; i < rgb.Length; i += 3, j += 4)
        {
            rgb[i] = src[j];
            rgb[i + 1] = src[j + 1];
            rgb[i + 2] = src[j + 2];
        }
        return (width, height, rgb);
    }

    private async Task<ScanOptions> BuildOptionsAsync(ScanProfile profile, int dpi, CancellationToken ct)
    {
        if (string.IsNullOrEmpty(profile.DeviceId))
            throw new InvalidOperationException("В профиле не выбран сканер.");

        EnsureDriverAvailable(profile.Driver);
        var driver = ToNaps(profile.Driver);
        var device = profile.Driver == ScanDriver.Escl && NetworkScanner.IsDirect(profile.DeviceId)
            ? new ScanDevice(driver, profile.DeviceId, profile.DeviceName ?? profile.DeviceId)
            : (await FindDevicesAsync(profile.Driver, false).WaitAsync(ct)).FirstOrDefault(d => d.ID == profile.DeviceId)
            ?? throw new InvalidOperationException($"Сканер не найден: {profile.DeviceName ?? profile.DeviceId}. Проверьте, что он включён, и нажмите «Обновить» в настройках.");

        return new ScanOptions
        {
            Driver = driver,
            Device = device,
            PaperSource = profile.Sides == SidesMode.Two ? PaperSource.Duplex
                : profile.Source == SourceKind.Feeder ? PaperSource.Feeder
                : PaperSource.Flatbed,
            Dpi = dpi,
            PageSize = ToPageSize(profile),
            AutoDeskew = true,
            AutoCrop = profile.AutoSize,
            BitDepth = profile.AutoColor ? BitDepth.Color : profile.Color switch
            {
                ColorMode.Grayscale => BitDepth.Grayscale,
                ColorMode.BlackAndWhite => BitDepth.BlackAndWhite,
                _ => BitDepth.Color,
            },
        };
    }

    private static NAPS2.Scan.Driver ToNaps(ScanDriver driver) => driver switch
    {
        ScanDriver.Wia => NAPS2.Scan.Driver.Wia,
        ScanDriver.Twain => NAPS2.Scan.Driver.Twain,
        ScanDriver.Sane => NAPS2.Scan.Driver.Sane,
        _ => NAPS2.Scan.Driver.Escl,
    };

    private static PageSize ToPageSize(ScanProfile profile)
    {
        var format = profile.PageSize == "Custom"
            ? new PaperFormat("Custom", profile.CustomWidthMm, profile.CustomHeightMm)
            : PaperFormat.All.FirstOrDefault(f => f.Name == profile.PageSize);
        return format is { Width: > 0, Height: > 0 }
            ? new PageSize(format.Width / 25.4m, format.Height / 25.4m, PageSizeUnit.Inch)
            : PageSize.A4;
    }

    private static string UniquePath(string folder, string name, string ext)
    {
        var path = Path.Combine(folder, name + ext);
        for (int n = 2; File.Exists(path); n++)
            path = Path.Combine(folder, $"{name} ({n}){ext}");
        return path;
    }

    public void Dispose()
    {
        // Отмена ожидания не останавливает драйвер. Контекст нужен до конца поиска.
        Task[] pending;
        lock (_searches)
            pending = _searches.Values.Select(x => x.Task).Where(t => !t.IsCompleted).ToArray();
        if (pending.Length == 0) _context.Dispose();
        else _ = DisposeAfterSearchAsync(pending);
    }

    private async Task DisposeAfterSearchAsync(Task[] pending)
    {
        try { await Task.WhenAll(pending).ConfigureAwait(false); }
        catch (Exception) { /* Ошибки поиска обрабатывает вызывающее окно. */ }
        finally { _context.Dispose(); }
    }
}




