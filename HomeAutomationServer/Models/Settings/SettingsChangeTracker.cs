namespace De.Hochstaetter.HomeAutomationServer.Models.Settings;

/// <summary>
/// Tells the running server that <see cref="Settings"/> has changed, so that nothing has to be started again for
/// it: the options built from the parts that changed are built anew, every <see cref="IOptionsMonitor{TOptions}"/>
/// of them raises <c>OnChange</c>, and the services that run on them start again on the new values.
/// </summary>
/// <remarks>
/// <para>
/// The options are built from <see cref="Settings"/> by <c>ConfigureFromSettings</c> in <c>Program</c>, which also
/// says which <see cref="ServerSettingsSections"/> each of them is built from. Only the options of a part that
/// really changed are told, so writing the whole file back - which is what the settings dialog of the client does
/// on every Apply - restarts nothing but the services whose settings differ.
/// </para>
/// <para>
/// <see cref="NotifySettingsChangedAsync"/> waits for those services, because whoever changed the settings wants to
/// know whether the server could take them up: a Modbus port that is taken, for instance, is an answer for the
/// dialog and not only a line in the log. A service reports what it does through a <see cref="SettingsReaction{TOptions}"/>.
/// </para>
/// </remarks>
public sealed class SettingsChangeTracker(ILogger<SettingsChangeTracker>? logger = null)
{
    private readonly Lock sync = new();
    private readonly List<ISettingsChangeTokenSource> sources = [];
    private readonly List<Reaction> reactions = [];
    private readonly SemaphoreSlim notifyGate = new(1, 1);

    /// <summary>
    /// How long <see cref="NotifySettingsChangedAsync"/> waits for the services to have started again. One that
    /// takes longer - a login to a cloud that does not answer - goes on by itself and is reported as not finished.
    /// </summary>
    public TimeSpan ReactionTimeout { get; init; } = TimeSpan.FromSeconds(30);

    /// <summary>Called by a <see cref="SettingsChangeTokenSource{TOptions}"/> when it is created, which is when its options are first asked for.</summary>
    internal void Register(ISettingsChangeTokenSource source)
    {
        lock (sync)
        {
            sources.Add(source);
        }
    }

    /// <summary>
    /// Called by a <see cref="SettingsReaction{TOptions}"/> from inside <c>OnChange</c>, so while
    /// <see cref="NotifySettingsChangedAsync"/> is telling the options: <paramref name="reaction"/> is what that
    /// call then waits for. It never fails; what went wrong is its result.
    /// </summary>
    internal void Track<TOptions>(string name, Task<Exception?> reaction)
    {
        lock (sync)
        {
            var sections = sources.Where(source => source.OptionsType == typeof(TOptions)).Aggregate(ServerSettingsSections.None, (all, source) => all | source.Sections);
            reactions.Add(new Reaction(name, sections, reaction));
        }
    }

    /// <summary>
    /// Says that the parts <paramref name="changed"/> of <see cref="Settings"/> hold other values now, and waits
    /// for every service that runs on one of them to have started again.
    /// </summary>
    /// <returns>
    /// What could not be taken up, one entry per service that failed or is still at it after
    /// <see cref="ReactionTimeout"/>. Empty where everything runs on the new settings.
    /// </returns>
    public async Task<IReadOnlyList<ServerSettingsFailure>> NotifySettingsChangedAsync(ServerSettingsSections changed, CancellationToken token = default)
    {
        if (changed == ServerSettingsSections.None)
        {
            return [];
        }

        // One notification at a time: the reactions are collected in one list, and two writes at once would wait
        // for each other's services and report each other's failures.
        await notifyGate.WaitAsync(token).ConfigureAwait(false);

        try
        {
            List<ISettingsChangeTokenSource> affected;

            lock (sync)
            {
                reactions.Clear();
                affected = [.. sources.Where(source => (source.Sections & changed) != ServerSettingsSections.None)];
            }

            foreach (var source in affected)
            {
                try
                {
                    // Runs every OnChange listener of these options before it returns, each of which hands its
                    // reaction to Track.
                    source.Fire();
                }
                catch (Exception ex)
                {
                    if (logger?.IsEnabled(LogLevel.Error) == true)
                    {
                        logger.LogError(ex, "A listener of the {Options} options failed when it was told that the settings have changed", source.OptionsType.Name);
                    }
                }
            }

            List<Reaction> started;

            lock (sync)
            {
                started = [.. reactions];
                reactions.Clear();
            }

            try
            {
                await Task.WhenAll(started.Select(reaction => reaction.Task)).WaitAsync(ReactionTimeout, token).ConfigureAwait(false);
            }
            catch (TimeoutException)
            {
                // Reported below, per service that is not done.
            }

            var failures = new List<ServerSettingsFailure>();

            foreach (var reaction in started)
            {
                if (!reaction.Task.IsCompleted)
                {
                    if (logger?.IsEnabled(LogLevel.Warning) == true)
                    {
                        logger.LogWarning("{Service} has not finished taking up its new settings after {Seconds:N0} s; it goes on by itself", reaction.Name, ReactionTimeout.TotalSeconds);
                    }

                    failures.Add(new ServerSettingsFailure { Section = reaction.Sections, Message = string.Format(CultureInfo.CurrentCulture, Loc.ServerSettingsStillBeingApplied, ReactionTimeout.TotalSeconds) });
                }
                else if (reaction.Task.Result is { } exception)
                {
                    failures.Add(new ServerSettingsFailure { Section = reaction.Sections, Message = exception.Message });
                }
            }

            return failures;
        }
        finally
        {
            notifyGate.Release();
        }
    }

    private sealed record Reaction(string Name, ServerSettingsSections Sections, Task<Exception?> Task);
}
