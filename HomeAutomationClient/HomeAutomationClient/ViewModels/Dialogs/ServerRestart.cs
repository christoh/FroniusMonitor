namespace De.Hochstaetter.HomeAutomationClient.ViewModels.Dialogs;

/// <summary>
/// What the client says and does about a server that has to start again before saved settings count. In one place,
/// because two places ask the same question: the settings dialog right after Apply, and the hint of the main view
/// for as long as the restart is outstanding - which is also what an administrator sees who was not the one who
/// saved.
/// </summary>
public static class ServerRestart
{
    /// <summary>
    /// The sections under the names the settings dialog shows them by, so that what a message lists can be found
    /// again in the dialog.
    /// </summary>
    public static IReadOnlyList<string> Describe(ServerSettingsSections sections) => [.. sections.Split().Select(Caption)];

    private static string Caption(ServerSettingsSections section) => section switch
    {
        ServerSettingsSections.ModbusServer => Loc.ServerSettingsSections_ModbusServer,
        ServerSettingsSections.FritzBox => Loc.FritzBoxHeader,
        ServerSettingsSections.WattPilot => Loc.WattPilotHeader,
        ServerSettingsSections.Gen24 => Loc.Inverters,
        ServerSettingsSections.SunSpec => Loc.SunSpecClients,
        ServerSettingsSections.Authentication => Loc.Authentication,
        ServerSettingsSections.WebServerUrls => Loc.ServerSettingsSections_WebServerUrls,
        ServerSettingsSections.TrustedProxies => Loc.ServerSettingsSections_TrustedProxies,
        ServerSettingsSections.ToshibaHvac => Loc.ToshibaAcHeader,
        ServerSettingsSections.EnergyData => Loc.EnergyData,
        ServerSettingsSections.SolarWeb => Loc.SolarWeb,
        ServerSettingsSections.Ipv4Watchdog => Loc.Ipv4Watchdog,

        // A section a newer server knows and this client does not: its name is still better than nothing.
        _ => section.ToString(),
    };

    /// <summary>
    /// Asks whether the server shall stop now, naming <paramref name="sections"/> as what waits for it, and stops
    /// it on a yes. The caller guards this like any other work the user starts; <paramref name="owner"/> is the
    /// view model whose busy text says that the request is on its way.
    /// </summary>
    /// <returns>True where the server has been told to stop.</returns>
    public static async Task<bool> AskAndRestart(ViewModelBase owner, IWebClientService webClient, ServerSettingsSections sections)
    {
        var answer = await new MessageBox
        {
            Text = Loc.RestartServerQuestion,
            ItemList = Describe(sections),
            Title = Loc.ServerSettings,
            Buttons = [Loc.RestartServer, Loc.Close],
            DefaultButtonIndex = 1,
            Icon = new WarningIcon(),
        }.Show().ConfigureAwait(true);

        if (answer?.Index != 0)
        {
            return false;
        }

        owner.BusyText = Loc.RestartServer;
        var restart = await webClient.RestartServer().ConfigureAwait(true);
        owner.BusyText = null;

        if (restart.Status != HttpStatusCode.OK)
        {
            await ViewModelBase.ShowHttpError(restart).ConfigureAwait(true);
            return false;
        }

        await new MessageBox
        {
            Text = Loc.ServerRestarting,
            Title = Loc.ServerSettings,
            Buttons = [Loc.Ok],
            Icon = new InfoIcon(),
        }.Show().ConfigureAwait(true);

        return true;
    }
}
