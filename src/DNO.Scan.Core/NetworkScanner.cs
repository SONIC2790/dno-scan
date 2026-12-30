using System.Net;
using NAPS2.Escl.Client;

namespace DNO.Scan.Core;

public static class NetworkScanner
{
    public static bool IsDirect(string? id) =>
        id is not null && (id.StartsWith("https://", StringComparison.Ordinal) ||
                           id.StartsWith("http://", StringComparison.Ordinal));

    public static async Task<ScannerInfo> ConnectAsync(string address, CancellationToken token)
    {
        var value = address.Trim();
        bool explicitScheme = IsDirect(value.ToLowerInvariant());
        if (!value.StartsWith('[') && IPAddress.TryParse(value, out var ip) && ip.AddressFamily == System.Net.Sockets.AddressFamily.InterNetworkV6)
            value = $"[{ip}]";

        if ((!explicitScheme && value.Contains("://")) || value.Any(char.IsWhiteSpace) || value.Contains('\\') ||
            !Uri.TryCreate(explicitScheme ? value : "http://" + value, UriKind.Absolute, out var uri) ||
            uri.HostNameType is not (UriHostNameType.Dns or UriHostNameType.IPv4 or UriHostNameType.IPv6) ||
            uri.UserInfo != "" || uri.Query != "" || uri.Fragment != "" || uri.Port == 0 ||
            (uri.HostNameType == UriHostNameType.Dns && uri.Host.All(c => char.IsDigit(c) || c == '.')))
            throw new ArgumentException("Введите IP, сетевое имя или адрес eSCL, например scanner.local:8080.");

        var path = uri.AbsolutePath.TrimEnd('/');
        if (path == "") path = "/eSCL";
        var host = value.Split("://").Last().Split('/')[0];
        bool hasPort = host.LastIndexOf(':') > host.LastIndexOf(']');
        (string Scheme, int Port)[] endpoints = explicitScheme ? [(uri.Scheme, uri.Port)]
            : hasPort ? [(uri.Port is 443 or 8443 ? "https" : "http", uri.Port)]
            : [("https", 443), ("http", 80), ("http", 8080), ("https", 8443)];

        foreach (var (scheme, port) in endpoints)
        {
            token.ThrowIfCancellationRequested();
            var endpoint = new UriBuilder(scheme, uri.Host, port, path).Uri;
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
            timeout.CancelAfter(TimeSpan.FromSeconds(4));
            try
            {
                var client = new EsclClient(endpoint) { CancelToken = timeout.Token };
                var caps = await client.GetCapabilities().WaitAsync(timeout.Token);
                if (caps.PlatenCaps == null && caps.AdfSimplexCaps == null && caps.AdfDuplexCaps == null)
                    continue;
                var name = string.IsNullOrWhiteSpace(caps.MakeAndModel) ? "Сканер eSCL" : caps.MakeAndModel;
                return new ScannerInfo(endpoint.AbsoluteUri, $"{name} ({endpoint.Authority})");
            }
            catch (Exception ex) when (ex is HttpRequestException or IOException or
                System.Xml.XmlException or FormatException or InvalidOperationException or OperationCanceledException)
            {
                // На этом порту может быть веб-интерфейс вместо eSCL.
                token.ThrowIfCancellationRequested();
            }
        }
        throw new InvalidOperationException("Сканер eSCL не найден. Проверьте адрес, порт и поддержку AirScan (eSCL).");
    }
}


