using De.Hochstaetter.Fronius.Models.ToshibaAc;

namespace De.Hochstaetter.HomeAutomationServer.Services;

/// <summary>
///     The server's <see cref="IToshibaHvacSessionStore" />: the bearer token lives in <see cref="Settings" /> and is
///     written to <c>Settings.xml</c> the moment a login has succeeded, so a restart does not log in again.
/// </summary>
/// <remarks>
///     A session is stored only for the account it was obtained for. The service logs in with the connection the
///     collector was started with, and the settings dialog of the client can have written another account into
///     <see cref="Settings" /> since, or no Toshiba section at all - the server only takes it up when it starts
///     again. Stored then, the old account's session would be used for the new one after that restart, for as long
///     as it lasts, which is months. So it is not stored: the service keeps it in memory until the restart anyway,
///     and the new account logs in afresh after it.
/// </remarks>
public sealed class ToshibaHvacSessionStore(Settings settings, IOptionsMonitor<ToshibaHvacDataCollectorParameters> collectorParameters, ILogger<ToshibaHvacSessionStore> logger) : IToshibaHvacSessionStore
{
    public ToshibaHvacSession? Session => settings.ToshibaHvac?.Session;

    public async Task SaveSessionAsync(ToshibaHvacSession session)
    {
        // The connection the running collector logs in with. Through the monitor the collector reads, because that
        // one built its value when the collector started and has kept it since; a fresh IOptions would build its
        // own, from whatever Settings.ToshibaHvac is by now.
        if (settings.ToshibaHvac is not { } toshiba || !toshiba.IsSameAccountAs(collectorParameters.CurrentValue.Connection))
        {
            if (logger.IsEnabled(LogLevel.Information))
            {
                logger.LogInformation("Did not store the Toshiba HVAC session for consumer {ConsumerId}: {FileName} names another account now, or none", session.ConsumerId, Settings.SettingsFileName);
            }

            return;
        }

        toshiba.Session = session;
        toshiba.SessionTime = DateTime.UtcNow;
        await settings.SaveAsync().ConfigureAwait(false);

        if (logger.IsEnabled(LogLevel.Information))
        {
            logger.LogInformation("Stored the Toshiba HVAC session for consumer {ConsumerId} in {FileName}", session.ConsumerId, Settings.SettingsFileName);
        }
    }
}
