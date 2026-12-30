using DNO.Scan.Core;
using System.Net;
using System.Runtime.InteropServices;
using System.Text;

namespace DNO.Scan.App;

internal static class ServerMode
{
    // --serve <имя профиля> <адрес интерфейса> <порт>
    public static async Task StartAsync(string[] args)
    {
        if (args.Length != 4 || !IPAddress.TryParse(args[2], out var address) ||
            address.Equals(IPAddress.Any) || address.Equals(IPAddress.IPv6Any) ||
            !int.TryParse(args[3],out int port) || port is < 1024 or > 65535)
            throw new ArgumentException("Укажите профиль, IP сетевого интерфейса и порт от 1024 до 65535.");
        var profile = ProfileStore.Load(ProfileStore.DefaultPath).Single(p => p.Name == args[1] || p.Id == args[1]);
        if (profile.Driver == ScanDriver.Escl || string.IsNullOrEmpty(profile.DeviceId))
            throw new InvalidOperationException("Серверу требуется профиль с локальным сканером.");
        using var stop = new CancellationTokenSource();
        using var term = OperatingSystem.IsWindows() ? null : PosixSignalRegistration.Create(PosixSignal.SIGTERM,
            context => { context.Cancel = true; stop.Cancel(); });
        Console.CancelKeyPress += (_,e) => { e.Cancel = true; stop.Cancel(); };
        using var service = new ScanService();
        using var server = new ScanServer(address,port);
        Directory.CreateDirectory(ScanJournal.Root);
        string file = Path.Combine(ScanJournal.Root,$"server-{port}.key");
        var options = new FileStreamOptions
        {
            Mode = FileMode.CreateNew, Access = FileAccess.Write, Share = FileShare.Read | FileShare.Delete,
            Options = FileOptions.DeleteOnClose
        };
        if (!OperatingSystem.IsWindows()) options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        using var key = new FileStream(file,options);
        await key.WriteAsync(Encoding.ASCII.GetBytes(server.Pairing));
        key.Flush(true);
        ScanJournal.Record($"Сервер запущен · {address}:{port}");
        try { await server.ServeAsync(ct => ScanServer.Encode(service,profile,ct),profile.Dpi,stop.Token); }
        catch (OperationCanceledException) when (stop.IsCancellationRequested) { }
        finally { ScanJournal.Record($"Сервер остановлен · {address}:{port}"); }
    }
}
