namespace De.Hochstaetter.Fronius.Models.WebApi;

/// <summary>
/// The parts of <see cref="ServerSettings"/> a service of the server runs on, one flag each: what a write of the
/// settings dialog changed, what the running server could not take up, and what it only takes up when it starts
/// again.
/// </summary>
/// <remarks>
/// A part is as big as what restarts together. The polling intervals of the inverters are in
/// <see cref="Gen24"/> with their connections because one collector runs on both, and the mappings are in
/// <see cref="ModbusServer"/> with the address it listens on.
/// </remarks>
[Flags]
public enum ServerSettingsSections
{
    None = 0,

    /// <summary><see cref="ServerSettings.ServerIpAddress"/>, <see cref="ServerSettings.ServerPort"/> and <see cref="ServerSettings.ModbusMappings"/>.</summary>
    ModbusServer = 1 << 0,

    /// <summary><see cref="ServerSettings.FritzBoxConnections"/>.</summary>
    FritzBox = 1 << 1,

    /// <summary><see cref="ServerSettings.WattPilotConnections"/>.</summary>
    WattPilot = 1 << 2,

    /// <summary><see cref="ServerSettings.Gen24Connections"/> and <see cref="ServerSettings.Gen24DataCollector"/>.</summary>
    Gen24 = 1 << 3,

    /// <summary><see cref="ServerSettings.SunSpecClients"/>.</summary>
    SunSpec = 1 << 4,

    /// <summary><see cref="ServerSettings.EnableGuestAccount"/> and <see cref="ServerSettings.Authentication"/>.</summary>
    Authentication = 1 << 5,

    /// <summary><see cref="ServerSettings.WebServerUrls"/>.</summary>
    WebServerUrls = 1 << 6,

    /// <summary><see cref="ServerSettings.TrustedProxies"/>.</summary>
    TrustedProxies = 1 << 7,

    /// <summary><see cref="ServerSettings.ToshibaHvac"/>.</summary>
    ToshibaHvac = 1 << 8,

    /// <summary><see cref="ServerSettings.EnergyData"/>.</summary>
    EnergyData = 1 << 9,

    /// <summary><see cref="ServerSettings.SolarWeb"/>.</summary>
    SolarWeb = 1 << 10,

    /// <summary><see cref="ServerSettings.Ipv4Watchdog"/>.</summary>
    Ipv4Watchdog = 1 << 11,
}

public static class ServerSettingsSectionsExtensions
{
    private static readonly ServerSettingsSections[] single = [.. Enum.GetValues<ServerSettingsSections>().Where(section => section != ServerSettingsSections.None)];

    /// <summary>The flags that are set, one by one, in the order of the enum.</summary>
    public static IEnumerable<ServerSettingsSections> Split(this ServerSettingsSections sections) => single.Where(section => (sections & section) != ServerSettingsSections.None);
}
