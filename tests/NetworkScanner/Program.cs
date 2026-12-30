using DNO.Scan.Core;
using System.Net;
using System.Net.Sockets;
using System.Text;
using SkiaSharp;

var server = new TcpListener(IPAddress.Loopback, 0);
server.Start();
var port = ((IPEndPoint)server.LocalEndpoint).Port;
using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(180));
var token = stop.Token;
byte[] fixture = null;
var firstShown = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
int pageCount = 1;
var mock = Task.Run(async () =>
{
    using var bitmap = new SKBitmap(300, 400);
    bitmap.Erase(SKColors.White);
    using var jpeg = bitmap.Encode(SKEncodedImageFormat.Jpeg, 90);
    int sent = 0;
    while (!token.IsCancellationRequested)
    {
        using var socket = await server.AcceptTcpClientAsync(token);
        using var stream = socket.GetStream();
        using var reader = new StreamReader(stream);
        var request = await reader.ReadLineAsync(token);
        if (request == null) continue;
        int size = 0;
        while (await reader.ReadLineAsync(token) is { Length: > 0 } line)
            if (line.StartsWith("Content-Length:")) size = int.Parse(line.Split(':')[1]);
        if (size > 0) await reader.ReadBlockAsync(new char[size], token);
        var path = request.Split(' ')[1];
        var status = "200 OK";
        var type = "text/xml";
        var body = Encoding.UTF8.GetBytes("""
            <ScannerCapabilities xmlns="http://schemas.hp.com/imaging/escl/2011/05/03" xmlns:p="http://www.pwg.org/schemas/2010/12/sm">
              <p:MakeAndModel>Mock LAN</p:MakeAndModel>
              <Platen><PlatenInputCaps><MaxWidth>2550</MaxWidth><MaxHeight>3508</MaxHeight>
              <SettingProfiles><SettingProfile>
                <ColorModes><ColorMode>RGB24</ColorMode></ColorModes>
                <DocumentFormats><p:DocumentFormat>image/jpeg</p:DocumentFormat></DocumentFormats>
                <SupportedResolutions><DiscreteResolutions><DiscreteResolution>
                <XResolution>300</XResolution><YResolution>300</YResolution>
                </DiscreteResolution></DiscreteResolutions></SupportedResolutions>
              </SettingProfile></SettingProfiles></PlatenInputCaps></Platen>
            </ScannerCapabilities>
            """);
        if (path == "/eSCL/ScanJobs")
        {
            sent = 0;
            status = "201 Created\r\nLocation: /eSCL/ScanJobs/1";
            body = [];
        }
        else if (path == "/eSCL/ScanJobs/1/NextDocument")
        {
            type = "image/jpeg";
            if (sent == 1 && pageCount > 1)
                await firstShown.Task.WaitAsync(TimeSpan.FromSeconds(8), token);
            if (sent >= pageCount) status = "404 Not Found";
            body = sent >= pageCount ? [] : fixture ?? jpeg.ToArray();
            sent++;
        }
        else if (path == "/eSCL/ScannerStatus")
            body = """<ScannerStatus xmlns="http://schemas.hp.com/imaging/escl/2011/05/03"><State xmlns="http://www.pwg.org/schemas/2010/12/sm">Idle</State></ScannerStatus>"""u8.ToArray();
        else if (path != "/eSCL/ScannerCapabilities") body = "<html/>"u8.ToArray();
        await stream.WriteAsync(Encoding.ASCII.GetBytes($"HTTP/1.1 {status}\r\nConnection: close\r\nContent-Type: {type}\r\nContent-Length: {body.Length}\r\n\r\n"), token);
        await stream.WriteAsync(body, token);
    }
});
var file = Path.GetTempFileName();
try
{
    foreach (var invalid in new[] { "", "bad host", "ftp://host", "http://user:pass@host", "localhost:99999" })
    {
        try { await NetworkScanner.ConnectAsync(invalid, token); }
        catch (ArgumentException) { continue; }
        throw new Exception("Accepted invalid address");
    }
    try
    {
        await NetworkScanner.ConnectAsync($"localhost:{port}/web", token);
        throw new Exception("Accepted HTML");
    }
    catch (InvalidOperationException) {}
    using var service = new ScanService();
    foreach (var host in new[] { "127.0.0.1", "localhost" })
    {
        var device = await NetworkScanner.ConnectAsync($"{host}:{port}", token);
        if (device.Id != $"http://{host}:{port}/eSCL" || !device.Name.Contains("Mock LAN"))
            throw new Exception(device.ToString());
        ProfileStore.Save(file, [new ScanProfile { Driver = ScanDriver.Escl, DeviceId = device.Id,
            DeviceName = device.Name, AutoRotate180 = false, AutoRotate90 = false }]);
        using var page = await ScanOne(ProfileStore.Load(file).Single());
    }
    var network = ProfileStore.Load(file).Single();
    async Task<ScannedPage> ScanOne(ScanProfile profile)
    {
        await using var scan = service.ScanPagesAsync(profile, token).GetAsyncEnumerator();
        if (!await scan.MoveNextAsync()) throw new Exception("No page");
        var page = scan.Current;
        if (await scan.MoveNextAsync()) throw new Exception("Unexpected extra page");
        return page;
    }

    pageCount = 3;
    int received = 0;
    await foreach (var ready in service.ScanPagesAsync(network, token))
    {
        using (ready)
        using (var preview = SKBitmap.Decode(service.EncodePng(ready)))
        {
            if (preview.Width != (received == 0 ? 300 : 500)) throw new Exception("Out of order");
            if (++received == 1)
            {
                using var second = new SKBitmap(500, 700);
                second.Erase(SKColors.White);
                using var encoded = second.Encode(SKEncodedImageFormat.Jpeg, 90);
                fixture = encoded.ToArray();
                firstShown.SetResult();
            }
        }
    }
    if (received != pageCount) throw new Exception("Missing pages");
    Console.WriteLine("Live preview before second page: PASS");
    using (var cancel = CancellationTokenSource.CreateLinkedTokenSource(token))
    {
        await using var scan = service.ScanPagesAsync(network, cancel.Token).GetAsyncEnumerator();
        if (!await scan.MoveNextAsync()) throw new Exception("Missing first page");
        using var retained = scan.Current;
        cancel.Cancel();
        try { await scan.MoveNextAsync(); throw new Exception("Cancellation ignored"); }
        catch (OperationCanceledException) { }
        using var preview = SKBitmap.Decode(service.EncodePng(retained));
        if (preview.Width != 500) throw new Exception("Lost first page");
    }
    Console.WriteLine("Cancel and keep first page: PASS");
    pageCount = 1;
    var failures = 0;
    foreach (var (angle, lines, flip, sideways, expected) in new[]
    {
        (90, 7, true, true, 0), (270, 7, true, true, 0), (180, 7, true, true, 0),
        (0, 1, true, true, 0), (90, 1, false, true, 0), (270, 1, false, true, 0),
        (180, 1, true, false, 0), (90, 7, true, false, 90), (180, 7, false, true, 180),
        (270, 7, false, false, 270), (0, 0, true, true, 0), (180, 22, true, true, 0)
    })
    {
        using var image = new SKBitmap(angle % 180 == 0 ? 1200 : 1600, angle % 180 == 0 ? 1600 : 1200);
        using var canvas = new SKCanvas(image);
        canvas.Clear(SKColors.White);
        canvas.Translate(image.Width / 2, image.Height / 2);
        canvas.RotateDegrees(angle);
        using var face = SKTypeface.FromFamilyName(OperatingSystem.IsWindows() ? "Times New Roman" : "DejaVu Serif");
        using var font = new SKFont(face, 42);
        using var paint = new SKPaint { Color = SKColors.Black, IsAntialias = true };
        for (int line = 0; line < lines; line++)
            canvas.DrawText("Заявление о предоставлении документов", -510, -650 + 60 * line, SKTextAlign.Left, font, paint);
        using var data = image.Encode(SKEncodedImageFormat.Jpeg, 95);
        fixture = data.ToArray();
        network.AutoRotate180 = flip;
        network.AutoRotate90 = sideways;
        using var page = await ScanOne(network);
        if (page.RotationWarning != null) throw new Exception(page.RotationWarning);
        var preview = service.EncodePng(page);
        using var result = SKBitmap.Decode(preview);
        if (lines == 1)
        {
            var saved = (await service.SaveAsync([page], Path.GetTempPath(), Guid.NewGuid().ToString("N"),
                OutputFormat.Png, false)).Single();
            try
            {
                using var output = SKBitmap.Decode(saved);
                if (!output.GetPixelSpan().SequenceEqual(result.GetPixelSpan()))
                    throw new Exception("Saved orientation differs from preview");
            }
            finally { File.Delete(saved); }
        }
        long x = 0, y = 0;
        for (int j = 0; j < result.Height; j += 3)
        for (int i = 0; i < result.Width; i += 3)
            if (result.GetPixel(i, j).Red < 100) { x += i - result.Width / 2; y += j - result.Height / 2; }
        int actual = result.Width > result.Height ? (x > 0 ? 90 : 270) : (y > 0 ? 180 : 0);
        Console.WriteLine($"input={angle} lines={lines} expected={expected} actual={actual}");
        if (actual != expected || result.Width != (expected % 180 == 0 ? 1200 : 1600)) failures++;
    }
    if (failures != 0) throw new Exception($"Rotation failures: {failures}");
    await WorkspaceTests.Run(service, fixture, token);
    Console.WriteLine("PASS");
}
finally
{
    File.Delete(file);
    stop.Cancel();
    server.Stop();
    try { await mock; } catch (OperationCanceledException) {}
}




