using System.Net.Sockets;
using System.Xml;
using De.Hochstaetter.FritzBox.Tr064;

namespace De.Hochstaetter.FritzBox.Internet;

/// <summary>What the box's UPnP IGD tells about its internet connection.</summary>
/// <param name="FriendlyName">The name the box was given in its web interface, <c>FB5690-Fiber</c>.</param>
/// <param name="PublicIpv4Address">The public IPv4 address, <see langword="null"/> while the connection has none.</param>
/// <param name="PublicIpv6Address">The box's public IPv6 address, <see langword="null"/> while the connection has none.</param>
public sealed record IgdInternetStatus(string? FriendlyName, IPAddress? PublicIpv4Address, IPAddress? PublicIpv6Address);

/// <summary>
/// The box's UPnP Internet Gateway Device (IGD) on port 49000 of its LAN address: its name and the public addresses of
/// its internet connection. It answers without a login, but only while <c>Home Network &gt; Network &gt; Network
/// Settings &gt; Transmit status information over UPnP</c> (<c>Statusinformationen über UPnP übertragen</c>) is on, and
/// only at the box's own address: in its LAN, or through a VPN into it, but not through a reverse proxy.
/// </summary>
/// <remarks>
/// <para>
/// TR-064 tells the IPv4 address as well, but has no action for the IPv6 address; AVM's extension of the IGD has
/// both (<c>X_AVM_DE_GetExternalIPv6Address</c>). Checked against the box in Neufahrn, a FRITZ!Box 5690 Pro with
/// FRITZ!OS 8.51, on 2026-12-13.
/// </para>
/// <para>
/// The address of the WANIPConnection service is taken from the description (<c>igddesc.xml</c>) rather than written
/// down here, and the description is read on every call: it is where the name comes from too, and a box that was
/// renamed shows its new name at the next call.
/// </para>
/// </remarks>
public sealed class IgdClient : IDisposable
{
    /// <summary>The port of the IGD, the same on every box.</summary>
    public const int Port = 49000;

    public const string WanIpConnection = "urn:schemas-upnp-org:service:WANIPConnection:1";

    public const string DescriptionPath = "igddesc.xml";

    private const string GetExternalIpv4Address = "GetExternalIPAddress";
    private const string GetExternalIpv6Address = "X_AVM_DE_GetExternalIPv6Address";

    private readonly HttpClient httpClient;

    /// <param name="boxUri">The box's web interface, as in the connection. Only its host is used.</param>
    /// <param name="timeout">How long a request may take.</param>
    public IgdClient(Uri boxUri, TimeSpan timeout) : this(boxUri, timeout, new SocketsHttpHandler()) { }

    internal IgdClient(Uri boxUri, TimeSpan timeout, HttpMessageHandler handler) => httpClient = new HttpClient(handler) { BaseAddress = GetBaseUri(boxUri), Timeout = timeout };

    /// <summary>Where the IGD is asked: plain http on <see cref="Port"/> of the host of the box's web interface.</summary>
    public Uri BaseUri => httpClient.BaseAddress!;

    /// <summary>The IGD of the box whose web interface is <paramref name="boxUri"/>, whatever scheme and port that has.</summary>
    public static Uri GetBaseUri(Uri boxUri) => new UriBuilder(Uri.UriSchemeHttp, boxUri.Host, Port).Uri;

    /// <summary>The box's name and the public addresses of its internet connection.</summary>
    /// <remarks>
    /// An action the box answers with a UPnP error leaves its address out and the other one in: a box without IPv6, an
    /// older FRITZ!OS without AVM's IPv6 action, or one that refuses while its connection is down, still tells what it
    /// can. Only the description is a must, because without it there is nothing to ask.
    /// </remarks>
    /// <exception cref="HttpRequestException">
    /// The IGD does not answer, which is what a box with the UPnP status information switched off does, or a box that is
    /// not reached through its LAN address.
    /// </exception>
    /// <exception cref="InvalidDataException">The description is not XML or has no WANIPConnection service.</exception>
    public async Task<IgdInternetStatus> GetInternetStatusAsync(CancellationToken token = default)
    {
        var description = await GetDescriptionAsync(token).ConfigureAwait(false);

        var controlUrl = description.Services.FirstOrDefault(service => service.ServiceType.Trim() == WanIpConnection)?.ControlUrl.Trim() is { Length: > 0 } url
            ? new Uri(BaseUri, url)
            : throw new InvalidDataException($"The UPnP description of the box at {BaseUri} has no {WanIpConnection}");

        var ipv4 = await GetAddressAsync(controlUrl, GetExternalIpv4Address, "NewExternalIPAddress", AddressFamily.InterNetwork, token).ConfigureAwait(false);
        var ipv6 = await GetAddressAsync(controlUrl, GetExternalIpv6Address, "NewExternalIPv6Address", AddressFamily.InterNetworkV6, token).ConfigureAwait(false);

        return new IgdInternetStatus(description.FriendlyName?.Trim() is { Length: > 0 } name ? name : null, ipv4, ipv6);
    }

    public void Dispose() => httpClient.Dispose();

    /// <summary>
    /// The address in <paramref name="text"/> if it is one of <paramref name="family"/>, and <see langword="null"/> for
    /// anything else. A connection without an address of a family answers with an empty text, or with the unspecified
    /// address of the family (<c>0.0.0.0</c>, <c>::</c>), which is no address either.
    /// </summary>
    internal static IPAddress? ParseAddress(string? text, AddressFamily family) =>
        IPAddress.TryParse(text?.Trim(), out var address) &&
        address.AddressFamily == family &&
        !address.Equals(IPAddress.Any) &&
        !address.Equals(IPAddress.IPv6Any)
            ? address
            : null;

    /// <summary>
    /// <c>igddesc.xml</c>, which has the shape of TR-064's <c>tr64desc.xml</c> and is read the same way: the root
    /// device's <c>friendlyName</c> is the box's name, and the services of all its devices are listed.
    /// </summary>
    private async Task<Tr064Description> GetDescriptionAsync(CancellationToken token)
    {
        string xml;

        try
        {
            xml = await httpClient.GetStringAsync(DescriptionPath, token).ConfigureAwait(false);
        }
        catch (HttpRequestException ex)
        {
            throw NotAnswering(ex.Message, ex, ex.StatusCode);
        }
        catch (TaskCanceledException ex) when (!token.IsCancellationRequested)
        {
            // HttpClient's timeout. Said like a refused connection, because it has the same causes.
            throw NotAnswering($"no answer within {httpClient.Timeout.TotalSeconds:N0} s", ex, null);
        }

        try
        {
            return Tr064Description.Parse(xml);
        }
        catch (XmlException ex)
        {
            throw new InvalidDataException($"The UPnP description of the box at {BaseUri} is not XML", ex);
        }
    }

    private HttpRequestException NotAnswering(string reason, Exception inner, HttpStatusCode? status) => new
    (
        $"The UPnP interface of the box at {BaseUri} does not answer ({reason}). It answers only at the box's own address (in its LAN or through a VPN), " +
        "and only with 'Transmit status information over UPnP' switched on (Home Network > Network > Network Settings; " +
        "'Statusinformationen über UPnP übertragen' in a German box).",
        inner,
        status
    );

    /// <summary>The address <paramref name="action"/> answers with, and <see langword="null"/> where it answers with a UPnP error.</summary>
    private async Task<IPAddress?> GetAddressAsync(Uri controlUrl, string action, string argument, AddressFamily family, CancellationToken token)
    {
        using var request = Tr064Soap.CreateHttpRequest(controlUrl, WanIpConnection, action, []);
        using var response = await httpClient.SendAsync(request, token).ConfigureAwait(false);

        try
        {
            var arguments = await Tr064Soap.ReadResponseAsync(response, action, token).ConfigureAwait(false);
            return ParseAddress(arguments.GetValueOrDefault(argument), family);
        }
        catch (Tr064Exception)
        {
            return null;
        }
    }
}
