namespace DNO.Scan.Core;

public enum ScanDriver { Wia, Twain, Sane, Escl }

public enum SourceKind { Glass, Feeder }

public enum SidesMode { One, Two }

public enum ColorMode { Color, Grayscale, BlackAndWhite }

public enum OutputFormat { Pdf, Jpg, Png, Tiff, TiffLossless, Txt, Docx }

/// <summary>Профиль сканирования: какой сканер и с какими настройками сканировать.</summary>
public sealed class ScanProfile
{
    [System.Text.Json.Serialization.JsonIgnore]
    public bool Shared { get; set; }
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = "Новый профиль";
    public ScanDriver Driver { get; set; } = DefaultDriver();
    public string? DeviceId { get; set; }
    public string? DeviceName { get; set; }
    public SourceKind Source { get; set; } = SourceKind.Glass;
    public SidesMode Sides { get; set; } = SidesMode.One;
    public string PageSize { get; set; } = "A4";
    public decimal CustomWidthMm { get; set; } = 210;
    public decimal CustomHeightMm { get; set; } = 297;
    public int Dpi { get; set; } = 300;
    public ColorMode Color { get; set; } = ColorMode.Color;
    public OutputFormat Format { get; set; } = OutputFormat.Pdf;
    public bool Clean { get; set; }
    public bool Holes { get; set; }
    public bool Trim { get; set; }
    public bool AutoSize { get; set; }
    public bool Book { get; set; }
    public bool AutoColor { get; set; }
    public bool SkipBlank { get; set; }
    public bool Favorite { get; set; }
    public Separation Split { get; set; }
    public Naming Naming { get; set; }
    public int BatchSize { get; set; } = 2;
    public bool Continuous { get; set; }
    public int Interval { get; set; } = 5;
    public bool AutoSave { get; set; }
    public bool AutoRotate180 { get; set; } = true;
    public bool AutoRotate90 { get; set; } = true;
    public bool PdfOcr { get; set; } = true;
    /// <summary>Для PDF и TIFF: все страницы в один файл. Выключено — по файлу на страницу.</summary>
    public bool MultiPage { get; set; } = true;
    /// <summary>Яркость, −100…100 (0 — без изменений).</summary>
    public int Brightness { get; set; }
    /// <summary>Контрастность, −100…100 (0 — без изменений).</summary>
    public int Contrast { get; set; }
    public string FileNameTemplate { get; set; } = "Скан_{дата}_{номер}";

    public static ScanDriver DefaultDriver() => OperatingSystem.IsWindows() ? ScanDriver.Wia : ScanDriver.Sane;

    public static List<ScanProfile> Defaults() => new()
    {
        new ScanProfile { Name = "Документы A4, 300 dpi" },
    };

    public ScanProfile Copy()
    {
        var copy = (ScanProfile)MemberwiseClone();
        copy.Shared = false;
        copy.Id = Guid.NewGuid().ToString("N");
        copy.Name = Name + " (копия)";
        return copy;
    }

    public override string ToString() => Name;
}

