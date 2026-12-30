namespace DNO.Scan.Core;

/// <summary>Подстановка переменных в шаблон названия файла: {дата}, {время}, {номер}, {профиль}.</summary>
public static class FileNaming
{
    public static string Render(string template, string profileName, int number, DateTime now)
    {
        var name = (template ?? "")
            .Replace("{дата}", now.ToString("dd.MM.yyyy"))
            .Replace("{время}", now.ToString("HH-mm-ss"))
            .Replace("{номер}", number.ToString("000"))
            .Replace("{профиль}", profileName ?? "");

        foreach (var c in Path.GetInvalidFileNameChars())
            name = name.Replace(c, '_');

        name = name.Trim();
        return name.Length == 0 ? $"Скан_{number:000}" : name;
    }
}
