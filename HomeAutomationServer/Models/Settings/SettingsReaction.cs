namespace De.Hochstaetter.HomeAutomationServer.Models.Settings;

/// <summary>
/// What a service does when the options it runs on change, which for nearly all of them is to start again:
/// subscribed to <see cref="IOptionsMonitor{TOptions}.OnChange"/> from the first start of the service until it is
/// disposed.
/// </summary>
/// <remarks>
/// <para>
/// From the first start and not from the constructor, because a service that was never started - in a test, or a
/// server that stopped before it got that far - must not be started by a settings change. Until it is disposed
/// and not until it is stopped, because a service that found nothing to do in its settings is stopped as well, and
/// the settings that give it something to do are exactly what it has to hear of.
/// </para>
/// <para>
/// <c>OnChange</c> is called on the thread of whoever changed the settings and cannot wait, so the reaction runs
/// on the thread pool, one at a time. It never throws: a failure is logged and handed to
/// <see cref="SettingsChangeTracker"/>, which is how it reaches the client that wrote the settings.
/// </para>
/// </remarks>
public sealed class SettingsReaction<TOptions> : IDisposable
{
    private static readonly TimeSpan disposeTimeout = TimeSpan.FromSeconds(30);

    private readonly SemaphoreSlim gate = new(1, 1);
    private readonly ILogger logger;
    private readonly string name;
    private readonly Func<Task> react;
    private readonly IDisposable? subscription;
    private volatile bool isDisposed;

    public SettingsReaction(IOptionsMonitor<TOptions> options, SettingsChangeTracker? tracker, ILogger logger, string name, Func<Task> react)
    {
        this.logger = logger;
        this.name = name;
        this.react = react;

        subscription = options.OnChange((_, _) =>
        {
            var reaction = Task.Run(ReactAsync);
            tracker?.Track<TOptions>(name, reaction);
        });
    }

    private async Task<Exception?> ReactAsync()
    {
        try
        {
            await gate.WaitAsync().ConfigureAwait(false);

            try
            {
                if (isDisposed)
                {
                    return null;
                }

                if (logger.IsEnabled(LogLevel.Information))
                {
                    logger.LogInformation("The settings of {Service} have changed, it starts again on the new ones", name);
                }

                await react().ConfigureAwait(false);
                return null;
            }
            finally
            {
                gate.Release();
            }
        }
        catch (Exception ex)
        {
            if (logger.IsEnabled(LogLevel.Error))
            {
                logger.LogError(ex, "{Service} could not take up its new settings", name);
            }

            return ex;
        }
    }

    /// <summary>
    /// The settings are not listened to any more. A reaction that is running is waited for, one that is waiting
    /// does nothing: whoever disposes this is a service about to stop for good, and a start of it that is still
    /// under way would otherwise finish behind that stop and leave a listener or a timer nobody ends.
    /// </summary>
    public void Dispose()
    {
        if (isDisposed)
        {
            return;
        }

        isDisposed = true;
        subscription?.Dispose();

        // Not for ever: a start that hangs must not keep the server from shutting down.
        if (gate.Wait(disposeTimeout))
        {
            gate.Release();
        }
        else if (logger.IsEnabled(LogLevel.Warning))
        {
            logger.LogWarning("{Service} was still taking up changed settings after {Seconds:N0} s when it was stopped", name, disposeTimeout.TotalSeconds);
        }
    }
}
