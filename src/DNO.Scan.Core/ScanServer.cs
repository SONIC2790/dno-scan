using System.Buffers.Binary;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace DNO.Scan.Core;

// Один явно выбранный локальный профиль. Клиент не может менять драйвер или параметры.
public sealed class ScanServer : IDisposable
{
    private readonly TcpListener _listener;
    private readonly X509Certificate2 _cert;
    private readonly byte[] _secret = RandomNumberGenerator.GetBytes(24);
    public string Pairing => _cert.GetCertHashString(HashAlgorithmName.SHA256) + "." + Convert.ToHexString(_secret);
    public int Port => ((IPEndPoint)_listener.LocalEndpoint).Port;

    public ScanServer(IPAddress address, int port)
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var request = new CertificateRequest("CN=DNO.Scan",key,HashAlgorithmName.SHA256);
        using var temporary = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddMinutes(-5), DateTimeOffset.UtcNow.AddDays(365));
        _cert = new X509Certificate2(temporary.Export(X509ContentType.Pfx));
        _listener = new TcpListener(address,port);
        _listener.Start(4);
    }

    public async Task ServeAsync(Func<CancellationToken,IAsyncEnumerable<byte[]>> scan, int dpi, CancellationToken stop)
    {
        while (!stop.IsCancellationRequested)
        {
            using var client = await _listener.AcceptTcpClientAsync(stop);
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(stop);
            timeout.CancelAfter(TimeSpan.FromSeconds(10));
            var token = timeout.Token;
            using var tls = new SslStream(client.GetStream());
            bool authorized = false;
            try
            {
                await tls.AuthenticateAsServerAsync(new SslServerAuthenticationOptions { ServerCertificate = _cert },token);
                var input = new byte[_secret.Length];
                await tls.ReadExactlyAsync(input,token);
                if (!CryptographicOperations.FixedTimeEquals(input,_secret)) continue;
                authorized = true;
                timeout.CancelAfter(TimeSpan.FromMinutes(10));
                await SendInt(tls,dpi,token);
                await foreach (var png in scan(token).WithCancellation(token))
                {
                    await SendInt(tls,png.Length,token);
                    await tls.WriteAsync(png,token);
                }
                await SendInt(tls,0,token);
            }
            catch (Exception ex) when (!stop.IsCancellationRequested)
            {
                if (authorized) ScanJournal.Record("Сервер · " + ex.GetType().Name);
            }
        }
    }

    public static async IAsyncEnumerable<byte[]> Encode(ScanService service, ScanProfile profile,
        [EnumeratorCancellation] CancellationToken ct)
    {
        if (profile.Driver == ScanDriver.Escl) throw new InvalidOperationException("Выберите локальный сканер.");
        await foreach (var page in service.ScanPagesAsync(profile,ct))
            using (page) yield return service.EncodePng(page);
    }

    private static async Task SendInt(Stream s, int value, CancellationToken ct)
    {
        var bytes = new byte[4];
        BinaryPrimitives.WriteInt32BigEndian(bytes,value);
        await s.WriteAsync(bytes,ct);
    }

    private static async Task<int> ReceiveInt(Stream s, CancellationToken ct)
    {
        var bytes = new byte[4];
        await s.ReadExactlyAsync(bytes,ct);
        return BinaryPrimitives.ReadInt32BigEndian(bytes);
    }

    public static async IAsyncEnumerable<ScannedPage> Receive(ScanService service, string host, int port, string pairing,
        [EnumeratorCancellation] CancellationToken ct = default)
    {
        var parts = pairing.Trim().Split('.');
        if (parts.Length != 2 || parts[0].Length != 64 || parts[1].Length != 48)
            throw new ArgumentException("Неверный код доступа DNO.Scan Server.");
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(15));
        using var client = new TcpClient();
        await client.ConnectAsync(host,port,timeout.Token);
        using var tls = new SslStream(client.GetStream(),false,(_,cert,_,_) =>
            cert != null && cert.GetCertHashString(HashAlgorithmName.SHA256) == parts[0]);
        await tls.AuthenticateAsClientAsync(new SslClientAuthenticationOptions { TargetHost = host },timeout.Token);
        await tls.WriteAsync(Convert.FromHexString(parts[1]),timeout.Token);
        int dpi = await ReceiveInt(tls,timeout.Token);
        if (dpi < 50 || dpi > 2400) throw new InvalidDataException("Недопустимое разрешение.");
        while (true)
        {
            timeout.CancelAfter(TimeSpan.FromMinutes(3));
            int length = await ReceiveInt(tls,timeout.Token);
            if (length == 0) yield break;
            if (length < 24 || length > 200_000_000) throw new InvalidDataException("Неверный размер страницы.");
            var png = new byte[length];
            await tls.ReadExactlyAsync(png,timeout.Token);
            var width = BinaryPrimitives.ReadUInt32BigEndian(png.AsSpan(16));
            var height = BinaryPrimitives.ReadUInt32BigEndian(png.AsSpan(20));
            if ((long)width * height is <= 0 or > 120_000_000) throw new InvalidDataException();
            var page = await service.FromPngAsync(png,dpi);
            page.Dpi = dpi;
            yield return page;
        }
    }

    public void Dispose()
    {
        _listener.Stop();
        _cert.Dispose();
        CryptographicOperations.ZeroMemory(_secret);
    }
}
