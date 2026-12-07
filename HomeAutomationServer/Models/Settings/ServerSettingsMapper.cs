using System.Reflection;
using System.Text.Json;

namespace De.Hochstaetter.HomeAutomationServer.Models.Settings;

/// <summary>
/// Between the <see cref="Settings"/> the server keeps - and serializes to <c>Settings.xml</c> - and the
/// <see cref="ServerSettings"/> the client's settings dialog sends and receives. The one place that knows both
/// shapes, so that a field added to the file is added here once and reaches the dialog and the way back alike.
/// </summary>
/// <remarks>
/// What the dialog does not carry stays as it is when it writes back: the users (the user management dialog owns
/// them) and, while the Toshiba section stays, its Azure device id and - while the account stays the same - its
/// session, which are the server's own state rather than setup. Removing a section removes that state with it.
/// </remarks>
public static class ServerSettingsMapper
{
    public static ServerSettings ToDto(Settings settings)
    {
        return new ServerSettings
        {
            ServerIpAddress = settings.ServerIpAddress,
            ServerPort = settings.ServerPort,
            FritzBoxConnections = [.. settings.FritzBoxConnections.Select(ToDto)],
            WattPilotConnections = [.. settings.WattPilotConnections.Select(ToDto)],
            Gen24Connections = [.. settings.Gen24Connections.Select(ToDto)],
            ModbusMappings = [.. settings.ModbusMappings.Select(mapping => new ModbusMappingSettings { ModbusAddress = mapping.ModbusAddress, SerialNumber = mapping.SerialNumber, Phase = mapping.Phase })],
            SunSpecClients = [.. settings.SunSpecClients.Select(client => new SunSpecClientSettings { HostName = client.HostName, Port = client.Port, ModbusAddress = client.ModbusAddress })],
            Gen24DataCollector = new Gen24CollectorSettings
            {
                RefreshRate = settings.Gen24DataCollector.RefreshRate,
                ConfigRefreshRate = settings.Gen24DataCollector.ConfigRefreshRate,
                LogDirectory = settings.Gen24DataCollector.LogDirectory,
            },
            EnableGuestAccount = settings.EnableGuestAccount,
            Authentication = new ServerAuthenticationSettings
            {
                BearerTokenLifetimeMinutes = settings.Authentication.BearerTokenLifetimeMinutes,
                EnableBasicAuthentication = settings.Authentication.EnableBasicAuthentication,
                EnableCookieAuthentication = settings.Authentication.EnableCookieAuthentication,
            },
            WebServerUrls = [.. settings.WebServerSettings.Urls ?? []],
            TrustedProxies = [.. settings.WebServerSettings.TrustedProxies ?? []],
            ToshibaHvac = settings.ToshibaHvac is { } toshiba
                ? CopyTo(new ToshibaServerSettings { MappingRefreshMinutes = toshiba.MappingRefreshMinutes }, toshiba)
                : null,
            EnergyData = settings.EnergyData is { } energyData
                ? new EnergyDataServerSettings
                {
                    Bearer = energyData.Bearer,
                    PostalCode = energyData.PostalCode,
                    GridOperatorId = energyData.GridOperatorId,
                    SurchargeCentsPerKiloWattHour = energyData.SurchargeCentsPerKiloWattHour,
                    VatRatePercent = energyData.VatRatePercent,
                    PriceRegion = energyData.PriceRegion,
                    DwdStationId = energyData.DwdStationId,
                    TimeZoneId = energyData.TimeZoneId,
                }
                : null,
            SolarWeb = settings.SolarWeb is { } solarWeb
                ? CopyTo(new SolarWebServerSettings { PvSystemId = solarWeb.PvSystemId, RefreshMinutes = solarWeb.RefreshMinutes, TimeZoneId = solarWeb.TimeZoneId }, solarWeb)
                : null,
            Ipv4Watchdog = settings.Ipv4Watchdog is { } watchdog
                ? CopyTo(new Ipv4WatchdogServerSettings
                {
                    PublicAddress = watchdog.PublicAddress,
                    ReferenceAddresses = watchdog.ReferenceAddresses,
                    IntervalSeconds = watchdog.IntervalSeconds,
                    PingCount = watchdog.PingCount,
                    PingTimeoutMilliseconds = watchdog.PingTimeoutMilliseconds,
                    SwitchOnDelaySeconds = watchdog.SwitchOnDelaySeconds,
                    VerifyDelaySeconds = watchdog.VerifyDelaySeconds,
                    MaximumCyclesPerHour = watchdog.MaximumCyclesPerHour,
                    UnreachableWarningMinutes = watchdog.UnreachableWarningMinutes,
                    RequestTimeoutSeconds = watchdog.RequestTimeoutSeconds,
                }, watchdog)
                : null,
        };
    }

    /// <summary>
    /// Writes <paramref name="dto"/> into <paramref name="settings"/>: into the instance the server was started
    /// with, because that is the one its singletons hold and <see cref="Settings.SaveAsync"/> writes - but never into
    /// a section of it. Every section is a new object, its lists included.
    /// </summary>
    /// <remarks>
    /// The running services hold the sections their options were last built from: the authentication reads
    /// <see cref="Settings.Authentication"/> on every request through <c>UserList</c>, and the Toshiba collector
    /// logs in again with the very <see cref="Settings.ToshibaHvac"/> it was given. A value written into one of those
    /// would take effect at once, field by field, while a request or a login is reading it. Given new objects, a
    /// service keeps what it runs on until <see cref="SettingsChangeTracker"/> tells its options that they have
    /// changed, and then takes up the whole section at once - which is what <c>ServerSettingsService</c> does right
    /// after this.
    /// </remarks>
    /// <exception cref="ServerSettingsRefusedException">A value the server cannot run with. Nothing has been changed then.</exception>
    public static void ApplyTo(Settings settings, ServerSettings dto)
    {
        Validate(dto);

        settings.ServerIpAddress = dto.ServerIpAddress.Trim();
        settings.ServerPort = dto.ServerPort;
        settings.FritzBoxConnections = [.. dto.FritzBoxConnections.Select(FromDto)];
        settings.WattPilotConnections = [.. dto.WattPilotConnections.Select(FromDto)];
        settings.Gen24Connections = [.. dto.Gen24Connections.Select(FromDto)];
        settings.ModbusMappings = [.. dto.ModbusMappings.Select(mapping => new ModbusMapping { ModbusAddress = mapping.ModbusAddress, SerialNumber = mapping.SerialNumber.Trim(), Phase = mapping.Phase })];
        settings.SunSpecClients = [.. dto.SunSpecClients.Select(client => new ModbusConnection { HostName = client.HostName.Trim(), Port = client.Port, ModbusAddress = client.ModbusAddress })];

        settings.Gen24DataCollector = new Gen24DataCollectorParameters
        {
            RefreshRate = dto.Gen24DataCollector.RefreshRate,
            ConfigRefreshRate = dto.Gen24DataCollector.ConfigRefreshRate,
            LogDirectory = dto.Gen24DataCollector.LogDirectory.Trim(),
        };

        settings.EnableGuestAccount = dto.EnableGuestAccount;

        settings.Authentication = new AuthenticationSettings
        {
            BearerTokenLifetimeMinutes = dto.Authentication.BearerTokenLifetimeMinutes,
            EnableBasicAuthentication = dto.Authentication.EnableBasicAuthentication,
            EnableCookieAuthentication = dto.Authentication.EnableCookieAuthentication,
        };

        settings.WebServerSettings = new WebServerSettings
        {
            Urls = dto.WebServerUrls.Where(url => !string.IsNullOrWhiteSpace(url)).Select(url => url.Trim()).ToArray() is { Length: > 0 } urls ? urls : null,
            TrustedProxies = dto.TrustedProxies.Where(proxy => !string.IsNullOrWhiteSpace(proxy)).Select(proxy => proxy.Trim()).ToArray() is { Length: > 0 } proxies ? proxies : null,
        };

        settings.ToshibaHvac = dto.ToshibaHvac is { } toshiba ? FromDto(toshiba, settings.ToshibaHvac) : null;

        settings.EnergyData = dto.EnergyData is { } energyData
            ? new EnergyDataSettings
            {
                Bearer = energyData.Bearer,
                PostalCode = energyData.PostalCode.Trim(),
                GridOperatorId = energyData.GridOperatorId.Trim(),
                SurchargeCentsPerKiloWattHour = energyData.SurchargeCentsPerKiloWattHour,
                VatRatePercent = energyData.VatRatePercent,
                PriceRegion = energyData.PriceRegion,
                DwdStationId = energyData.DwdStationId.Trim(),
                TimeZoneId = energyData.TimeZoneId.Trim(),
            }
            : null;

        settings.SolarWeb = dto.SolarWeb is { } solarWeb ? ApplyTo(new SolarWebSettings(), solarWeb) : null;

        settings.Ipv4Watchdog = dto.Ipv4Watchdog is { } watchdog
            ? ApplyTo(new Ipv4WatchdogSettings
            {
                PublicAddress = watchdog.PublicAddress.Trim(),
                ReferenceAddresses = watchdog.ReferenceAddresses.Trim(),
                IntervalSeconds = watchdog.IntervalSeconds,
                PingCount = watchdog.PingCount,
                PingTimeoutMilliseconds = watchdog.PingTimeoutMilliseconds,
                SwitchOnDelaySeconds = watchdog.SwitchOnDelaySeconds,
                VerifyDelaySeconds = watchdog.VerifyDelaySeconds,
                MaximumCyclesPerHour = watchdog.MaximumCyclesPerHour,
                UnreachableWarningMinutes = watchdog.UnreachableWarningMinutes,
                RequestTimeoutSeconds = watchdog.RequestTimeoutSeconds,
            }, watchdog)
            : null;
    }

    /// <summary>
    /// Which part of the settings each property of <see cref="ServerSettings"/> belongs to: the services that run on
    /// that part start again when the property changes. A property added to <see cref="ServerSettings"/> is added
    /// here, or <see cref="ChangedSections"/> has nothing to answer for it - <c>ServerSettingsTests</c> fails then.
    /// </summary>
    internal static readonly IReadOnlyDictionary<string, ServerSettingsSections> SectionOf = new Dictionary<string, ServerSettingsSections>
    {
        [nameof(ServerSettings.ServerIpAddress)] = ServerSettingsSections.ModbusServer,
        [nameof(ServerSettings.ServerPort)] = ServerSettingsSections.ModbusServer,
        [nameof(ServerSettings.ModbusMappings)] = ServerSettingsSections.ModbusServer,
        [nameof(ServerSettings.FritzBoxConnections)] = ServerSettingsSections.FritzBox,
        [nameof(ServerSettings.WattPilotConnections)] = ServerSettingsSections.WattPilot,
        [nameof(ServerSettings.Gen24Connections)] = ServerSettingsSections.Gen24,
        [nameof(ServerSettings.Gen24DataCollector)] = ServerSettingsSections.Gen24,
        [nameof(ServerSettings.SunSpecClients)] = ServerSettingsSections.SunSpec,
        [nameof(ServerSettings.EnableGuestAccount)] = ServerSettingsSections.Authentication,
        [nameof(ServerSettings.Authentication)] = ServerSettingsSections.Authentication,
        [nameof(ServerSettings.WebServerUrls)] = ServerSettingsSections.WebServerUrls,
        [nameof(ServerSettings.TrustedProxies)] = ServerSettingsSections.TrustedProxies,
        [nameof(ServerSettings.ToshibaHvac)] = ServerSettingsSections.ToshibaHvac,
        [nameof(ServerSettings.EnergyData)] = ServerSettingsSections.EnergyData,
        [nameof(ServerSettings.SolarWeb)] = ServerSettingsSections.SolarWeb,
        [nameof(ServerSettings.Ipv4Watchdog)] = ServerSettingsSections.Ipv4Watchdog,
    };

    private static readonly PropertyInfo[] properties = typeof(ServerSettings).GetProperties(BindingFlags.Public | BindingFlags.Instance);

    /// <summary>
    /// The parts in which <paramref name="after"/> says something else than <paramref name="before"/>, by value: the
    /// dialog writes the whole file on every Apply, and only what really differs is worth restarting a service for.
    /// </summary>
    /// <remarks>
    /// Compared as the JSON the two would travel as. <see cref="ServerSettings"/> is nothing but setup - the state
    /// the server keeps in the same file, the Toshiba session above all, is not in it - so a difference here is a
    /// difference somebody asked for.
    /// </remarks>
    public static ServerSettingsSections ChangedSections(ServerSettings before, ServerSettings after) => properties
        .Where(property => JsonSerializer.Serialize(property.GetValue(before), property.PropertyType) != JsonSerializer.Serialize(property.GetValue(after), property.PropertyType))
        .Aggregate(ServerSettingsSections.None, (changed, property) => changed | SectionOf[property.Name]);

    /// <summary>
    /// Whether the server can run with <paramref name="dto"/>, as far as that can be told without starting it.
    /// <see cref="ApplyTo(Settings, ServerSettings)"/> asks this itself; the controller asks it first as well, so
    /// that a write that is refused leaves the backup of the last file alone.
    /// </summary>
    /// <exception cref="ServerSettingsRefusedException">A value the server cannot run with.</exception>
    public static void Validate(ServerSettings dto)
    {
        if (!IPAddress.TryParse(dto.ServerIpAddress.Trim(), out _))
        {
            throw Refused(nameof(Loc.ServerSettingsInvalidIpAddress), dto.ServerIpAddress);
        }

        if (dto.Gen24DataCollector.RefreshRate <= TimeSpan.Zero || dto.Gen24DataCollector.ConfigRefreshRate <= TimeSpan.Zero)
        {
            throw Refused(nameof(Loc.ServerSettingsInvalidRefreshRate));
        }

        foreach (var mapping in dto.ModbusMappings.Where(mapping => mapping.Phase is < 1 or > 3))
        {
            throw Refused(nameof(Loc.ServerSettingsInvalidPhase), mapping.SerialNumber, mapping.Phase);
        }

        foreach (var url in dto.WebServerUrls.Where(url => !string.IsNullOrWhiteSpace(url) && !ServerSettings.IsListenUrl(url)))
        {
            throw Refused(nameof(Loc.ServerSettingsInvalidUrl), url);
        }
    }

    /// <summary>
    /// The refusal of a value, in the words of the resource <paramref name="resourceName"/>: in the language of the
    /// request for the dialog that sent it, and in English for the log, which is English whoever asked.
    /// </summary>
    private static ServerSettingsRefusedException Refused(string resourceName, params object?[] args) => new
    (
        string.Format(CultureInfo.CurrentCulture, Loc.ResourceManager.GetString(resourceName, Loc.Culture)!, args),
        string.Format(CultureInfo.InvariantCulture, Loc.ResourceManager.GetString(resourceName, CultureInfo.InvariantCulture)!, args)
    );

    private static ServerWebConnection ToDto(WebConnection connection) => CopyTo(new ServerWebConnection(), connection);

    private static T CopyTo<T>(T dto, WebConnection connection) where T : ServerWebConnection
    {
        dto.BaseUrl = connection.BaseUrl;
        dto.UserName = connection.UserName;
        dto.Password = connection.Password;
        dto.CertificateFingerprint = connection.CertificateFingerprint;
        return dto;
    }

    private static WebConnection FromDto(ServerWebConnection dto) => ApplyTo(new WebConnection(), dto);

    private static T ApplyTo<T>(T connection, ServerWebConnection dto) where T : WebConnection
    {
        connection.BaseUrl = dto.BaseUrl.Trim();
        connection.UserName = dto.UserName;
        connection.Password = dto.Password;
        connection.CertificateFingerprint = string.IsNullOrWhiteSpace(dto.CertificateFingerprint) ? null : dto.CertificateFingerprint.Trim();
        return connection;
    }

    /// <summary>
    /// A new Toshiba section, which takes over the state of <paramref name="previous"/> - not setup, so not in the
    /// dialog - that still applies: the Azure device id always, because it names this installation whatever the
    /// account, and the session only while the account stays the same (see
    /// <see cref="ToshibaHvacSettings.IsSameAccountAs"/>). A new object rather than <paramref name="previous"/>
    /// written into, because the running collector logs in with that one; see <see cref="ApplyTo(Settings, ServerSettings)"/>.
    /// </summary>
    private static ToshibaHvacSettings FromDto(ToshibaServerSettings dto, ToshibaHvacSettings? previous)
    {
        var settings = ApplyTo(new ToshibaHvacSettings { MappingRefreshMinutes = dto.MappingRefreshMinutes }, dto);

        if (previous == null)
        {
            return settings;
        }

        settings.AzureDeviceId = previous.AzureDeviceId;

        if (settings.IsSameAccountAs(previous))
        {
            settings.Session = previous.Session;
            settings.SessionTime = previous.SessionTime;
        }

        return settings;
    }

    private static SolarWebSettings ApplyTo(SolarWebSettings settings, SolarWebServerSettings dto)
    {
        ApplyTo<SolarWebSettings>(settings, dto);
        settings.PvSystemId = dto.PvSystemId.Trim();
        settings.RefreshMinutes = dto.RefreshMinutes;
        settings.TimeZoneId = dto.TimeZoneId.Trim();
        return settings;
    }

}
