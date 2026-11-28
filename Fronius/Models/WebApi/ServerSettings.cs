namespace De.Hochstaetter.Fronius.Models.WebApi;

/// <summary>
/// Everything in the server's <c>Settings.xml</c> that is setup, as the settings dialog of the client reads and
/// writes it through <c>api/Settings</c>. Needs the Administrator role on the server, in both directions: the
/// passwords of every connection travel in clear text here, as they do in <see cref="UserAccount"/>.
/// </summary>
/// <remarks>
/// Two things of the file are not in here, and the server keeps what it holds for both when this is written back:
/// the users, which the user management dialog edits through <c>api/Identity/users</c>, and the state the server
/// manages itself - the Toshiba session and the Azure device id it was drawn under. The session only while the
/// Toshiba account stays the same: it is that account's, and with another one written here it is dropped. Writing
/// this back with a section set to <see langword="null"/> removes that section from the file, session included.
/// </remarks>
public class ServerSettings
{
    /// <summary>The address the Modbus server listens on. <c>::</c> is every interface.</summary>
    public string ServerIpAddress { get; set; } = "::";

    /// <summary>The port the Modbus server listens on, inside its container. 1502 by default; see docker-compose.yml.</summary>
    public ushort ServerPort { get; set; } = 1502;

    public List<ServerWebConnection> FritzBoxConnections { get; set; } = [];

    public List<ServerWebConnection> WattPilotConnections { get; set; } = [];

    public List<ServerWebConnection> Gen24Connections { get; set; } = [];

    public List<ModbusMappingSettings> ModbusMappings { get; set; } = [];

    public List<SunSpecClientSettings> SunSpecClients { get; set; } = [];

    public Gen24CollectorSettings Gen24DataCollector { get; set; } = new();

    /// <summary>Whether anyone may log in as the built-in guest with the password <c>guest</c>.</summary>
    public bool EnableGuestAccount { get; set; } = true;

    public ServerAuthenticationSettings Authentication { get; set; } = new();

    /// <summary>The addresses Kestrel listens on, one per entry. Empty keeps the default of the host.</summary>
    public List<string> WebServerUrls { get; set; } = [];

    /// <summary>The reverse proxies whose forwarded headers are believed: single addresses or networks.</summary>
    public List<string> TrustedProxies { get; set; } = [];

    /// <summary>The Toshiba account, or <see langword="null"/> when the server collects no air conditioners.</summary>
    public ToshibaServerSettings? ToshibaHvac { get; set; }

    /// <summary>The sources of the price chart, or <see langword="null"/> when the server collects no prices and no weather.</summary>
    public EnergyDataServerSettings? EnergyData { get; set; }

    /// <summary>The Fronius Solar.web account and PV system, or <see langword="null"/> when the server serves no Solar.web charts.</summary>
    public SolarWebServerSettings? SolarWeb { get; set; }

    /// <summary>The FRITZ!Box whose IPv4 is watched, or <see langword="null"/> when the server watches none.</summary>
    public Ipv4WatchdogServerSettings? Ipv4Watchdog { get; set; }

    /// <summary>
    /// Whether Kestrel can listen on <paramref name="url"/>, one entry of <see cref="WebServerUrls"/>. Here rather
    /// than on either side, because the server refuses what this refuses and the dialog asks it first. More than an
    /// absolute <see cref="Uri"/>: the wildcard hosts a listen address lives on - <c>http://*:8080</c>,
    /// <c>http://+:8080</c> - are no URI at all, so the host is stood in for before the rest of the shape is asked.
    /// </summary>
    public static bool IsListenUrl(string url)
    {
        var candidate = url.Trim().Replace("://*:", "://localhost:").Replace("://+:", "://localhost:");

        if (candidate.EndsWith("://*", StringComparison.Ordinal) || candidate.EndsWith("://+", StringComparison.Ordinal))
        {
            candidate = candidate[..^1] + "localhost";
        }

        return Uri.TryCreate(candidate, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https";
    }
}

/// <summary>One connection of <see cref="ServerSettings"/>: where a device is and how the server logs in to it.</summary>
public class ServerWebConnection
{
    public string BaseUrl { get; set; } = string.Empty;

    public string UserName { get; set; } = string.Empty;

    /// <summary>The password in clear text. The server encrypts it when it writes <c>Settings.xml</c>.</summary>
    public string Password { get; set; } = string.Empty;

    /// <summary>
    /// The SHA-256 fingerprint of the certificate the device has to present when the operating system does not trust
    /// it, in hex, with or without colons. Empty: such a certificate is accepted, with a warning in the log.
    /// </summary>
    public string? CertificateFingerprint { get; set; }
}

/// <summary>Which Modbus address of the server's own Modbus server stands for which meter, by its serial number.</summary>
public class ModbusMappingSettings
{
    public byte ModbusAddress { get; set; }

    public string SerialNumber { get; set; } = string.Empty;

    /// <summary>The phase the meter measures, 1 to 3.</summary>
    public byte Phase { get; set; } = 1;
}

/// <summary>One SunSpec device the server polls over Modbus TCP.</summary>
public class SunSpecClientSettings
{
    public string HostName { get; set; } = string.Empty;

    public ushort Port { get; set; } = 502;

    public byte ModbusAddress { get; set; }
}

/// <summary>How the server polls its inverters.</summary>
public class Gen24CollectorSettings
{
    public TimeSpan RefreshRate { get; set; } = TimeSpan.FromSeconds(5);

    public TimeSpan ConfigRefreshRate { get; set; } = TimeSpan.FromMinutes(5);

    public string LogDirectory { get; set; } = "/var/log";
}

/// <summary>How clients prove who they are: how long a bearer token lives, and the two debugging aids.</summary>
public class ServerAuthenticationSettings
{
    public int BearerTokenLifetimeMinutes { get; set; } = 30;

    public bool EnableBasicAuthentication { get; set; }

    public bool EnableCookieAuthentication { get; set; }
}

/// <summary>The Toshiba account of the server. Its session and Azure device id are the server's own and not in here.</summary>
public class ToshibaServerSettings : ServerWebConnection
{
    /// <summary>How often the device list is read over HTTPS, to make good what the realtime channel lost.</summary>
    public int MappingRefreshMinutes { get; set; } = 30;
}

/// <summary>The sources of the price chart: the Awattar tariff query and the DWD station.</summary>
public class EnergyDataServerSettings
{
    /// <summary>Awattar's bearer token for the tariff query. Empty means the price components are not read.</summary>
    public string Bearer { get; set; } = string.Empty;

    public string PostalCode { get; set; } = string.Empty;

    /// <summary>The grid operator (Netzbetreiber) id of the installation, 13 digits.</summary>
    public string GridOperatorId { get; set; } = string.Empty;

    /// <summary>What Awattar charges for its service, cents per kWh net.</summary>
    public decimal SurchargeCentsPerKiloWattHour { get; set; } = 1.5m;

    /// <summary>The VAT rate that applies to the market price and to the surcharge, in percent.</summary>
    public decimal VatRatePercent { get; set; } = 19;

    public AwattarCountry PriceRegion { get; set; } = AwattarCountry.GermanyLuxembourg;

    /// <summary>The DWD MOSMIX station whose forecast and measurements are shown. Empty means no weather.</summary>
    public string DwdStationId { get; set; } = string.Empty;

    /// <summary>The time zone the polling windows are meant in, as an IANA or Windows id. Empty is the machine's.</summary>
    public string TimeZoneId { get; set; } = string.Empty;
}

/// <summary>The Fronius Solar.web account of the server and the PV system whose history it reads.</summary>
public class SolarWebServerSettings : ServerWebConnection
{
    /// <summary>The PV system, as the GUID in the address of its Solar.web pages.</summary>
    public string PvSystemId { get; set; } = string.Empty;

    /// <summary>How old the chart of a period that is still running may be before Solar.web is asked again.</summary>
    public int RefreshMinutes { get; set; } = 15;

    /// <summary>The time zone of the PV system, as an IANA or Windows id. Empty is the machine's.</summary>
    public string TimeZoneId { get; set; } = string.Empty;
}

/// <summary>
/// The IPv4 watchdog of a FRITZ!Box whose provider sometimes drops IPv4 and keeps IPv6. The connection is to the
/// box's web interface, at an address the server reaches while the box's IPv4 is down.
/// </summary>
public class Ipv4WatchdogServerSettings : ServerWebConnection
{
    /// <summary>The box's public IPv4 address, which is pinged. Without it, or without a user name, nothing is watched.</summary>
    public string PublicAddress { get; set; } = string.Empty;

    /// <summary>Addresses that must answer for an outage to count, separated by spaces.</summary>
    public string ReferenceAddresses { get; set; } = "1.1.1.1 9.9.9.9";

    /// <summary>How often the box's IPv4 is checked.</summary>
    public int IntervalSeconds { get; set; } = 30;

    /// <summary>How many pings a check sends at most. One answer is enough.</summary>
    public int PingCount { get; set; } = 5;

    public int PingTimeoutMilliseconds { get; set; } = 1000;

    /// <summary>How long IPv6 stays off at least before it is switched back on.</summary>
    public int SwitchOnDelaySeconds { get; set; } = 30;

    /// <summary>How long after switching IPv6 back on the result is checked.</summary>
    public int VerifyDelaySeconds { get; set; } = 30;

    /// <summary>At most this many cycles, test cycles included, are started within any hour.</summary>
    public int MaximumCyclesPerHour { get; set; } = 3;

    /// <summary>How long the box may stay unreachable after IPv6 was switched off before the log warns about it.</summary>
    public int UnreachableWarningMinutes { get; set; } = 5;

    /// <summary>How long a request to the box's web interface may take.</summary>
    public int RequestTimeoutSeconds { get; set; } = 10;
}
