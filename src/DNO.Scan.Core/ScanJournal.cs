using System.Text.Json;

namespace DNO.Scan.Core;

public sealed class ScanJournal : IDisposable
{
    public record Entry(string File, int Dpi, bool BreakBefore);
    public static readonly string Root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DNO.Scan");
    public static readonly string History = Path.Combine(Root, "history.txt");
    public static readonly string Log = Path.Combine(Root, "devices.log");
    private readonly string _folder;
    private readonly FileStream _lock;
    private string Manifest => Path.Combine(_folder, "pages.json");

    public ScanJournal(string? root = null)
    {
        var basePath = Path.Combine(root ?? Root, "Sessions");
        Directory.CreateDirectory(basePath);
        foreach (var folder in Directory.GetDirectories(basePath).OrderByDescending(Directory.GetLastWriteTimeUtc))
        {
            if (!File.Exists(Path.Combine(folder, "pages.json"))) continue;
            try
            {
                _lock = File.Open(Path.Combine(folder, "lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
                _folder = folder;
                return;
            }
            catch (IOException) { }
        }
        _folder = Path.Combine(basePath, Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_folder);
        if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(_folder, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        _lock = File.Create(Path.Combine(_folder, "lock"));
    }

    public static void Record(string message, bool history = false)
    {
        try
        {
            Directory.CreateDirectory(Root);
            var file = history ? History : Log;
            if (File.Exists(file) && new FileInfo(file).Length > 512000) File.Move(file, file+".old", true);
            File.AppendAllText(file, $"{DateTime.Now:dd.MM.yyyy HH:mm:ss}   {message}{Environment.NewLine}");
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    public bool Pending => File.Exists(Manifest);
    public FileStream Open(ScannedPage page) => File.OpenRead(Path.Combine(_folder, page.Checkpoint!));
    public long Size(ScannedPage page) => page.Bytes;
    private static void Measure(ScannedPage page, byte[] png)
    {
        page.Bytes = png.Length;
        page.Pixels = (System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(16)),
            System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(20)));
    }

    public void Capture(ScannedPage page, byte[] png)
    {
        if (page.Checkpoint != null) return;
        var id = Guid.NewGuid().ToString("N") + ".png";
        File.WriteAllBytes(Path.Combine(_folder, id), png);
        Measure(page, png);
        page.Checkpoint = id;
    }

    public void Commit(IEnumerable<ScannedPage> pages)
    {
        var entries = pages.Select(p => new Entry(p.Checkpoint ?? throw new IOException("Нет копии листа"),p.Dpi,p.BreakBefore)).ToArray();
        if (entries.Length == 0) { File.Delete(Manifest); return; }
        File.WriteAllText(Manifest+".tmp", JsonSerializer.Serialize(entries));
        File.Move(Manifest+".tmp", Manifest, true);
    }

    public async Task<List<ScannedPage>> RestoreAsync(ScanService service)
    {
        var result = new List<ScannedPage>();
        try
        {
            foreach (var entry in JsonSerializer.Deserialize<Entry[]>(File.ReadAllText(Manifest))!)
            {
                if (Path.GetFileName(entry.File) != entry.File || !entry.File.EndsWith(".png")) throw new InvalidDataException();
                var data = await File.ReadAllBytesAsync(Path.Combine(_folder,entry.File));
                var page = await service.FromPngAsync(data, entry.Dpi);
                Measure(page,data);
                page.Checkpoint = entry.File;
                page.Dpi = entry.Dpi;
                page.BreakBefore = entry.BreakBefore;
                result.Add(page);
            }
            return result;
        }
        catch { foreach (var p in result) p.Dispose(); throw; }
    }

    public void Quarantine() => File.Move(Manifest, Path.Combine(_folder, "unreadable.json"), true);

    public void Clear()
    {
        File.Delete(Manifest);
        foreach (var file in Directory.EnumerateFiles(_folder,"*.png"))
            try { File.Delete(file); } catch (IOException) { }
    }

    public void Dispose()
    {
        _lock.Dispose();
        if (!Pending && !File.Exists(Path.Combine(_folder, "unreadable.json")))
        {
            try { Clear(); File.Delete(Path.Combine(_folder,"lock")); Directory.Delete(_folder); }
            catch (IOException) { }
        }
    }
}
