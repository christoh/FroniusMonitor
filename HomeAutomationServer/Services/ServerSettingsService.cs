namespace De.Hochstaetter.HomeAutomationServer.Services;

/// <summary>
/// What a write of the client's settings dialog does to the running server: the file is saved, every service whose
/// part of the settings changed starts again on the new values, and what no running server can take up is
/// remembered as waiting for a restart - which every client is told through <see cref="ServerStatus"/>.
/// </summary>
/// <remarks>
/// <para>
/// Only <see cref="RestartOnly"/> needs the restart. Everything else is built into options that
/// <see cref="SettingsChangeTracker"/> has built anew, and the services listen to their
/// <see cref="IOptionsMonitor{TOptions}"/>.
/// </para>
/// <para>
/// Whether a restart is needed is asked of the settings and not remembered from the writes: it is the difference
/// between what the server was started with and what the file says now. So an address changed and changed back
/// needs no restart, and neither does one that two writes arrived at.
/// </para>
/// </remarks>
public sealed class ServerSettingsService(Settings settings, SettingsChangeTracker tracker, IDataControlService dataControlService, ILogger<ServerSettingsService> logger)
{
    /// <summary>
    /// What is read once, while the host is built, and cannot be given to a running server: the addresses Kestrel
    /// listens on. Changing them under the client that is doing so would also cut off the very connection the
    /// change came in over.
    /// </summary>
    public const ServerSettingsSections RestartOnly = ServerSettingsSections.WebServerUrls;

    /// <summary>What the server was started with. Taken when this is created, which <c>Program</c> sees to before the server takes requests.</summary>
    private readonly ServerSettings started = ServerSettingsMapper.ToDto(settings);

    private readonly SemaphoreSlim writeGate = new(1, 1);

    /// <summary>The parts of the settings that are saved but only count once the server has started again.</summary>
    public ServerSettingsSections RestartRequired => ServerSettingsMapper.ChangedSections(started, ServerSettingsMapper.ToDto(settings)) & RestartOnly;

    /// <summary>
    /// Puts <see cref="ServerStatus"/> where the hub sends it from. At start too, with nothing waiting: a client
    /// that was told a restart is needed and reconnects after it learns from this that it has happened.
    /// </summary>
    public void PublishStatus() => dataControlService.AddOrUpdate(ServerStatus.DeviceId, new ManagedDevice(new ServerStatus { RestartRequired = RestartRequired }, null, typeof(ServerSettingsService)));

    /// <summary>
    /// Writes <paramref name="dto"/> to <see cref="Settings"/> and to the file, and has the running server take up
    /// what it can. Returns when the services concerned have started again, or have failed to.
    /// </summary>
    /// <exception cref="ServerSettingsRefusedException">A value the server cannot run with. Nothing has been changed then.</exception>
    public async Task<ServerSettingsWriteResult> WriteAsync(ServerSettings dto, CancellationToken token = default)
    {
        // One write at a time: two at once would each save half of the other's sections.
        await writeGate.WaitAsync(token).ConfigureAwait(false);

        try
        {
            var before = ServerSettingsMapper.ToDto(settings);
            ServerSettingsMapper.ApplyTo(settings, dto);

            try
            {
                await settings.SaveAsync(token: token).ConfigureAwait(false);
            }
            catch
            {
                // Not written, so not in effect either: nobody has been told, and with the new values left in
                // place the next write would compare against them, find nothing changed and tell nobody again -
                // the services would run on the old settings beside a file that says the new ones.
                ServerSettingsMapper.ApplyTo(settings, before);
                throw;
            }

            var changed = ServerSettingsMapper.ChangedSections(before, ServerSettingsMapper.ToDto(settings));

            // Not with the token of the request: once the file is written, the services have to follow it whether
            // or not the client is still waiting for the answer.
            var failures = await tracker.NotifySettingsChangedAsync(changed & ~RestartOnly, CancellationToken.None).ConfigureAwait(false);
            var result = new ServerSettingsWriteResult { Changed = changed, RestartRequired = RestartRequired, Failures = [.. failures] };

            if (logger.IsEnabled(LogLevel.Information))
            {
                logger.LogInformation
                (
                    "Server settings saved. Changed: {Changed}. Not taken up by the running server: {Failed}. Waiting for a restart: {RestartRequired}",
                    result.Changed, result.Failures.Aggregate(ServerSettingsSections.None, (all, failure) => all | failure.Section), result.RestartRequired
                );
            }

            PublishStatus();
            return result;
        }
        finally
        {
            writeGate.Release();
        }
    }
}
