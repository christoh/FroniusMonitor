namespace De.Hochstaetter.Fronius.Models.WebApi;

/// <summary>
/// What a client has to know about the server itself. So far one thing: whether settings are saved that the
/// running server cannot take up, so that it has to be started again.
/// </summary>
/// <remarks>
/// It is an <see cref="IHaveUniqueId" /> although it is no device, for the same reason
/// <c>SolarWebFirmwareStatus</c> is: the server publishes it to <c>IDataControlService</c> under
/// <see cref="DeviceId" />, and everything that exists for a device then happens for it - <c>SignalRDispatcher</c>
/// broadcasts it as a <c>ServerStatus</c> hub message whenever it is published, and
/// <c>HomeAutomationHub.OnConnectedAsync</c> replays it to a client that connects. The server publishes it when it
/// starts as well, with nothing pending: a client that reconnects after the restart it was waiting for learns
/// from that message that the restart has happened.
/// </remarks>
public sealed class ServerStatus : IHaveUniqueId
{
    /// <summary>The id the status is published under in <c>IDataControlService</c>.</summary>
    public const string DeviceId = "ServerStatus";

    /// <summary>The parts of <see cref="ServerSettings"/> that are saved but only count once the server has started again.</summary>
    public ServerSettingsSections RestartRequired { get; set; }

    public bool IsRestartRequired => RestartRequired != ServerSettingsSections.None;

    #region IHaveUniqueId

    /// <summary>Always true: the status exists as long as the server does.</summary>
    public bool IsPresent => true;

    public string Manufacturer => "Home Automation Server";

    public string Model => nameof(ServerStatus);

    public string SerialNumber => "current";

    #endregion
}
