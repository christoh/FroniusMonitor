using De.Hochstaetter.Fronius.Models.ToshibaAc;

namespace De.Hochstaetter.HomeAutomationServer.Services;

/// <summary>
///     The server's <see cref="IToshibaHvacSessionStore" />: the bearer token lives in <see cref="Settings" /> and is
///     written to <c>Settings.xml</c> the moment a login has succeeded, so a restart does not log in again.
/// </summary>
/// <remarks>
///     A session is stored only for the account it was obtained for. The service logs in with the connection the
///     collector started it with, and the settings dialog of the client can have written another account into
///     <see cref="Settings" /> since, or no Toshiba section at all. The collector starts again on that a moment
///     later, but a login that was under way is the old account's and may finish in between. Stored then, the old
///     account's session would be used for the new one for as long as it lasts, which is months. So it is not
///     stored: the collector is about to log in afresh anyway.
/// </remarks>
public sealed class ToshibaHvacSessionStore(Settings settings, IOptionsMonitor<ToshibaHvacDataCollectorParameters> collectorParameters, ILogger<ToshibaHvacSessionStore> logger) : IToshibaHvacSessionStore
{
    public ToshibaHvacSession? Session => settings.ToshibaHvac?.Session;

    public async Task SaveSessionAsync(ToshibaHvacSession session)
    {
        // The connection the running collector logs in with. Through the monitor the collector reads: its value is
        // built again only once the settings are saved and the collector is told to start again on them, so until
        // then it is the account this session belongs to.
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
