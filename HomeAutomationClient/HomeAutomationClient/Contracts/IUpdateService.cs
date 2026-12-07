using System.Collections.ObjectModel;
using De.Hochstaetter.Fronius.Models;
using De.Hochstaetter.Fronius.Models.Charging;

namespace De.Hochstaetter.HomeAutomationClient.Contracts;

public interface IUpdateService : IDisposable, IAsyncDisposable, IToshibaHvacCommander
{
    internal event EventHandler<SitePowerFlowUpdatedEventArgs>? SitePowerFlowUpdated;
    
    public ObservableCollection<KeyedGen24System> Inverters { get; }

    public ObservableCollection<IKeyedDevice> AllPowerConsumers { get; }

    public List<KeyedWattPilotUpdate> WattPilotUpdates { get; }

    public Gen24PowerMeter3P? SmartMeter { get; }

    public Gen24Status? MeterStatus { get; }

    public Gen24Config? PrimaryGen24Config { get; }

    public Gen24System? BatteryGen24System { get; }

    public Gen24PowerFlow SitePowerFlow { get; }

    public double SitePvPeakPower { get; }

    public IEnumerable<IKeyedDevice> DetailDevices { get; }

    IEnumerable<IKeyedDevice> DevicesWithSettings { get; }

    public bool ShowInverters { get; }

    public bool ShowPowerConsumers { get; }

    /// <summary>
    /// The price chart data of today and tomorrow as the server last pushed it, or <see langword="null"/> where
    /// the server collects none. Replaced as a whole on every push; <see cref="EnergyChartDataChanged"/> says when.
    /// </summary>
    public EnergyChartData? EnergyChartData { get; }

    /// <summary>True as soon as the server has sent price chart data, which is what makes the menu offer the chart.</summary>
    public bool HasEnergyData { get; }

    /// <summary>Raised on the thread the hub delivers on whenever <see cref="EnergyChartData"/> is replaced.</summary>
    event EventHandler<EnergyChartData>? EnergyChartDataChanged;

    /// <summary>
    /// The firmware of the PV system's components as Solar.web last reported it, or <see langword="null"/> where
    /// the server has no Solar.web account or has not answered yet. Replaced as a whole on every push;
    /// <see cref="SolarWebFirmwareStatusChanged"/> says when.
    /// </summary>
    public SolarWebFirmwareStatus? SolarWebFirmwareStatus { get; }

    /// <summary>True as soon as the server has answered a Solar.web request, which is what makes the menu offer the Solar.web chart.</summary>
    public bool HasSolarWeb { get; }

    /// <summary>Raised on the thread the hub delivers on whenever <see cref="SolarWebFirmwareStatus"/> is replaced.</summary>
    event EventHandler<SolarWebFirmwareStatus>? SolarWebFirmwareStatusChanged;

    /// <summary>
    /// What the server says about itself - above all which saved settings wait for it to start again - or
    /// <see langword="null"/> while there is no connection to it. The server sends it when a connection opens and
    /// whenever it changes, so a server that has restarted clears it by itself. Not sent to a guest.
    /// <see cref="ServerStatusChanged"/> says when it is replaced.
    /// </summary>
    public ServerStatus? ServerStatus { get; }

    /// <summary>Raised on the thread the hub delivers on whenever <see cref="ServerStatus"/> is replaced.</summary>
    event EventHandler<ServerStatus>? ServerStatusChanged;

    /// <summary>
    /// Loads the devices and opens the hub connection. <paramref name="roles"/> are those of the user who just
    /// logged in: a guest is not asked for the power consumers and the price data, which the server would refuse
    /// anyway - see <see cref="RolesExtensions.SeesAllDevices"/>.
    /// </summary>
    public Task StartAsync(Roles roles);

    /// <summary>
    /// The counterpart of <see cref="StartAsync"/>: closes the hub connection and forgets every device, so a
    /// second <see cref="StartAsync"/> - after logging back in, possibly as somebody else - starts from nothing
    /// rather than from what the last session left behind.
    /// </summary>
    public Task StopAsync();

    /// <summary>
    /// Writes a Wattpilot's settings through the server: whatever differs between <paramref name="wanted"/> and
    /// <paramref name="loaded"/> goes to the charger, and the answer says which writes failed or went unconfirmed.
    /// Over the hub, because a Wattpilot write is a conversation on the connection the server holds to it - see
    /// <c>WattPilot.md</c>. Needs the Operator role.
    /// </summary>
    Task<WattPilotWriteResult> SetWattPilotSettings(string deviceId, WattPilot wanted, WattPilot loaded);

    Task RebootWattPilot(string deviceId);
}
