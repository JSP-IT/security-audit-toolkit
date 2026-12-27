using System.Net;
using System.Net.Http.Headers;
using System.Net.Sockets;

namespace SecurityAudit.Webhooks;

/// <summary>The address may not be connected to: it is private, and OUTBOUND_PRIVATE_HOSTS does not name the host.</summary>
public sealed class BlockedAddressException() : Exception("The address is not allowed.");

/// <summary>
/// The way out for addresses that people type in. The address is checked when the connection is made, after the name has been resolved,
/// and the connection goes to the checked address itself, so a name that changes in between gets nowhere. Redirects are
/// never followed, and no proxy or cookies are used. The rules are those of webhook-delivery-kit.
/// </summary>
public sealed class OutboundGate : IDisposable
{
    private static readonly IPNetwork[] NotPublic = [.. new[]
    {
        "0.0.0.0/8", "10.0.0.0/8", "100.64.0.0/10", "127.0.0.0/8", "169.254.0.0/16", "172.16.0.0/12", "192.0.0.0/24", "192.0.2.0/24", "192.88.99.0/24", "192.168.0.0/16",
        "198.18.0.0/15", "198.51.100.0/24", "203.0.113.0/24", "224.0.0.0/4", "240.0.0.0/4", "2001::/23", "2001:db8::/32", "2002::/16", "3fff::/20",
    }.Select(IPNetwork.Parse)];
    private static readonly IPNetwork GlobalV6 = IPNetwork.Parse("2000::/3");

    private readonly string[] privateHosts;
    private readonly HttpClient client;

    public OutboundGate(AppSettings settings)
    {
        privateHosts = settings.PrivateHosts;
        client = new HttpClient(new SocketsHttpHandler
        {
            AllowAutoRedirect = false,
            UseProxy = false,
            UseCookies = false,
            ActivityHeadersPropagator = null,
            MaxResponseHeadersLength = 64,
            PooledConnectionLifetime = TimeSpan.FromMinutes(1),
            ConnectCallback = ConnectAsync,
        })
        { Timeout = Timeout.InfiniteTimeSpan };
        client.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("security-audit-toolkit", AppVersion.Value));
    }

    /// <summary>Whether anyone on the internet can have this address.</summary>
    public static bool IsPublic(IPAddress address)
    {
        var plain = address.IsIPv4MappedToIPv6 ? address.MapToIPv4() : address;
        return (plain.AddressFamily == AddressFamily.InterNetwork || GlobalV6.Contains(plain)) && !NotPublic.Any(n => n.Contains(plain));
    }

    /// <summary>What is wrong in the address before anything is resolved, or null. The connection is checked again.</summary>
    public AppException? Problem(string url, out Uri? address)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out address) || (address.Scheme != Uri.UriSchemeHttps && address.Scheme != Uri.UriSchemeHttp)
            || address.Host.Length == 0 || address.UserInfo.Length > 0 || address.Fragment.Length > 0)
        {
            return AppException.Invalid("url", "This is not a web address.");
        }
        var host = address.IdnHost.Trim('[', ']');
        return IsPrivateHost(host) ? null
            : address.Scheme != Uri.UriSchemeHttps ? AppException.Invalid("url", "The address must begin with https://.")
            : IPAddress.TryParse(host, out var ip) && !IsPublic(ip) ? AppException.Invalid("url", "The server does not allow connections to this address.")
            : null;
    }

    /// <summary>Returns when the headers of the answer are here. The body of the answer is never read.</summary>
    public Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel) =>
        client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancel);

    public void Dispose() => client.Dispose();

    private bool IsPrivateHost(string host) =>
        privateHosts.Any(p => p.StartsWith("*.", StringComparison.Ordinal) ? host.EndsWith(p[1..], StringComparison.OrdinalIgnoreCase) : host.Equals(p, StringComparison.OrdinalIgnoreCase));

    private async ValueTask<Stream> ConnectAsync(SocketsHttpConnectionContext context, CancellationToken cancel)
    {
        var host = context.DnsEndPoint.Host.Trim('[', ']');
        var addresses = await Dns.GetHostAddressesAsync(host, cancel);
        // One private address among public ones is enough to refuse: that is how rebinding looks.
        if (!IsPrivateHost(host) && !addresses.All(IsPublic))
        {
            throw new BlockedAddressException();
        }
        var socket = new Socket(SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
        try
        {
            await socket.ConnectAsync(addresses, context.DnsEndPoint.Port, cancel);
            return new NetworkStream(socket, ownsSocket: true);
        }
        catch
        {
            socket.Dispose();
            throw;
        }
    }
}
