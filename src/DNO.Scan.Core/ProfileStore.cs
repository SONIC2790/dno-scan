using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace DNO.Scan.Core;

/// <summary>Хранит профили в JSON: %AppData%\DNO.Scan на Windows, ~/.config/DNO.Scan на Linux.</summary>
public static class ProfileStore
{
    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping, // кириллица без \u-экранирования
        Converters = { new JsonStringEnumConverter() },
    };

    public static string DefaultPath =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "DNO.Scan", "profiles.json");

    public static List<ScanProfile> Load(string path)
    {
        if (!File.Exists(path))
            return ScanProfile.Defaults();
        try
        {
            var list = JsonSerializer.Deserialize<List<ScanProfile>>(File.ReadAllText(path), Options);
            return list is { Count: > 0 } ? list : ScanProfile.Defaults();
        }
        catch (JsonException)
        {
            // Файл повреждён: сохраняем копию, чтобы не потерять его при следующей записи.
            File.Copy(path, path + ".bak", overwrite: true);
            return ScanProfile.Defaults();
        }
    }

    public static List<ScanProfile> ReadShared(string path)
    {
        var list = JsonSerializer.Deserialize<List<ScanProfile>>(File.ReadAllText(path), Options);
        if (list == null || list.Count == 0 || list.Any(p => p == null || p.Dpi is not (100 or 200 or 300 or 600)
            || !Enum.IsDefined(p.Driver) || !Enum.IsDefined(p.Format) || !Enum.IsDefined(p.Split) || !Enum.IsDefined(p.Naming)))
            throw new InvalidDataException("Проверьте параметры общих профилей.");
        foreach (var p in list) { p.Shared = true; p.Name = "Общий · " + p.Name; p.Id = "shared-" + p.Id; }
        return list;
    }

    public static void Save(string path, IEnumerable<ScanProfile> profiles)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temp = path+"."+Guid.NewGuid().ToString("N")+".tmp";
        try
        {
            File.WriteAllText(temp, JsonSerializer.Serialize(profiles.Where(p => !p.Shared), Options));
            File.Move(temp,path,true);
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }
}
