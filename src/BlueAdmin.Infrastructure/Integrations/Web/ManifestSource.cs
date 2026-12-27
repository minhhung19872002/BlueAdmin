using System.Net;
using System.Net.Sockets;
using System.Text;
using BlueAdmin.Application.Abstractions;
using BlueAdmin.Application.Integrations.Products;

namespace BlueAdmin.Infrastructure.Integrations.Web;

/// <summary>
/// Reads an add-in manifest from the address an admin gives (docs/11 M-203). That address is not a data owner, so this does not go through
/// IDownstream. It carries no token or cookie, and it reaches public addresses only: see <see cref="CreateHandler"/>.
/// </summary>
public sealed class ManifestSource(IHttpClientFactory http) : IManifestSource
{
    public const string HttpClientName = "addin-manifest";
    public const int MaxBytes = 500_000;

    public async Task<string> ReadAsync(Uri address, CancellationToken ct)
    {
        try
        {
            using var client = http.CreateClient(HttpClientName);
            using var response = await client.GetAsync(address, HttpCompletionOption.ResponseHeadersRead, ct);
            if (!response.IsSuccessStatusCode) throw AppException.Invalid("manifest_url_unreachable", "url");
            await using var body = await response.Content.ReadAsStreamAsync(ct);
            // The length a server states is not trusted: at most one byte over the limit is read. The client's own timeout covers only the headers.
            using var time = CancellationTokenSource.CreateLinkedTokenSource(ct);
            time.CancelAfter(client.Timeout);
            var buffer = new byte[MaxBytes + 1];
            var read = await body.ReadAtLeastAsync(buffer, buffer.Length, throwOnEndOfStream: false, time.Token);
            if (read > MaxBytes) throw new AppException(413, "manifest_too_large", "url");
            using var reader = new StreamReader(new MemoryStream(buffer, 0, read), Encoding.UTF8);
            return await reader.ReadToEndAsync(ct);
        }
        catch (Exception e) when (e is HttpRequestException or IOException || (e is OperationCanceledException && !ct.IsCancellationRequested))
        {
            throw AppException.Invalid("manifest_url_unreachable", "url");
        }
    }

    /// <summary>
    /// The address is checked where the connection is made, after the name is looked up, so neither a name that points inside nor a redirect
    /// can reach this network. No proxy: it would do the lookup itself.
    /// </summary>
    public static SocketsHttpHandler CreateHandler() => new()
    {
        UseProxy = false,
        UseCookies = false,
        MaxAutomaticRedirections = 3,
        ConnectCallback = async (context, ct) =>
        {
            if (context.DnsEndPoint.Port != 443) throw new HttpRequestException("Only port 443 is allowed.");
            var found = await Dns.GetHostAddressesAsync(context.DnsEndPoint.Host, ct);
            if (found.Length == 0 || !found.All(IsPublic)) throw new HttpRequestException("The address is not on the public internet.");
            var socket = new Socket(SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
            try
            {
                await socket.ConnectAsync(found, 443, ct);
                return new NetworkStream(socket, ownsSocket: true);
            }
            catch
            {
                socket.Dispose();
                throw;
            }
        },
    };

    private static readonly IPNetwork[] NotPublic =
    [
        .. new[]
        {
            "0.0.0.0/8", "10.0.0.0/8", "100.64.0.0/10", "127.0.0.0/8", "169.254.0.0/16", "172.16.0.0/12", "192.0.0.0/24", "192.0.2.0/24", "192.88.99.0/24",
            "192.168.0.0/16", "198.18.0.0/15", "198.51.100.0/24", "203.0.113.0/24", "224.0.0.0/3",
            // Inside 2000::/3: Teredo, documentation and 6to4, which can carry a private IPv4 address.
            "2001::/23", "2001:db8::/32", "2002::/16", "3fff::/20",
        }.Select(n => IPNetwork.Parse(n)),
    ];

    private static readonly IPNetwork GlobalV6 = IPNetwork.Parse("2000::/3");

    public static bool IsPublic(IPAddress address)
    {
        if (address.IsIPv4MappedToIPv6) address = address.MapToIPv4();
        if (address.AddressFamily == AddressFamily.InterNetworkV6 && !GlobalV6.Contains(address)) return false;
        return !NotPublic.Any(n => n.Contains(address));
    }
}
