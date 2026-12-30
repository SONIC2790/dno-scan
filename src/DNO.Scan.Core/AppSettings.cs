using System.Text.Json;

namespace DNO.Scan.Core;

/// <summary>Настройки приложения, не привязанные к профилю: например, последняя папка сохранения.</summary>
public sealed class AppSettings
{
    public string? LastFolder { get; set; }
}

/// <summary>Хранит AppSettings в JSON рядом с профилями: %AppData%\DNO.Scan\settings.json.</summary>
public static class AppSettingsStore
{
    public static string DefaultPath =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "DNO.Scan", "settings.json");

    public static AppSettings Load(string path)
    {
        if (!File.Exists(path))
            return new AppSettings();
        try
        {
            return JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(path)) ?? new AppSettings();
        }
        catch (JsonException)
        {
            return new AppSettings();
        }
    }

    public static void Save(string path, AppSettings settings)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, JsonSerializer.Serialize(settings, new JsonSerializerOptions { WriteIndented = true }));
    }
}
