namespace De.Hochstaetter.HomeAutomationServer.Services.DataCollectors;

/// <summary>
/// Polls every configured SunSpec device over Modbus TCP and publishes it to <see cref="IDataControlService"/> as
/// the inverter or the meter its models say it is.
/// </summary>
/// <remarks>
/// One loop per device, which <see cref="StopAsync"/> waits for and whose devices it withdraws: the collector starts
/// again when the list of devices changes while the server runs, and what the settings no longer name must not go
/// on being polled - or stay behind for every client that connects - beside what they name now.
/// </remarks>
public sealed class SunSpecDataCollector
(
    ILogger<SunSpecDataCollector> logger,
    IDataControlService dataControlService,
    IOptionsMonitor<SunSpecClientParameters> options,
    SettingsChangeTracker? tracker = null
) : IHomeAutomationRunner, IAsyncDisposable
{
    private readonly List<Task> loops = [];
    private CancellationTokenSource? tokenSource;
    private SettingsReaction<SunSpecClientParameters>? settingsReaction;

    private SunSpecClientParameters Parameters => options.CurrentValue;

    public void Dispose()
    {
        settingsReaction?.Dispose();

        try
        {
            StopAsync().GetAwaiter().GetResult();
        }
        catch (Exception ex)
        {
            if (logger.IsEnabled(LogLevel.Error))
            {
                logger.LogError(ex, "Could not stop {ServiceName}", GetType().Name);
            }
        }
    }

    public async ValueTask DisposeAsync()
    {
        settingsReaction?.Dispose();

        try
        {
            await StopAsync().ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            if (logger.IsEnabled(LogLevel.Error))
            {
                logger.LogError(ex, "Could not stop {ServiceName}", GetType().Name);
            }
        }
    }

    public async Task StartAsync(CancellationToken token = default)
    {
        await StopAsync(token).ConfigureAwait(false);
        settingsReaction ??= options.RestartOnChange(this, tracker, logger);
        tokenSource = new();

        foreach (var connection in Parameters.ModbusConnections as IEnumerable<ModbusConnection> ?? [])
        {
            loops.Add(RunAsync(connection, tokenSource.Token));
        }
    }

    public async Task StopAsync(CancellationToken token = default)
    {
        if (tokenSource == null)
        {
            return;
        }

        if (logger.IsEnabled(LogLevel.Information))
        {
            logger.LogInformation("Stopping {ServiceName}", GetType().Name);
        }

        await tokenSource.CancelAsync().ConfigureAwait(false);

        // A loop ends on the token alone and never faults, so this waits for no longer than a read that is under
        // way takes to notice.
        await Task.WhenAll(loops).ConfigureAwait(false);
        loops.Clear();
        tokenSource.Dispose();
        tokenSource = null;

        // After the loops have ended, so that none of them publishes its device again behind this.
        var devices = dataControlService.Entities.Where(e => e.Value.ServiceType == typeof(ISunSpecClient)).Select(e => e.Key).ToList();
        await dataControlService.RemoveAsync(devices, token).ConfigureAwait(false);
    }

    /// <summary>Reads one device, every <see cref="ModbusClientParameters.RefreshRate"/>, until the collector is stopped.</summary>
    private async Task RunAsync(ModbusConnection connection, CancellationToken token)
    {
        // Off the thread of whoever started the collector: connecting to a device that is not there blocks for as
        // long as its timeout, and the devices are connected to side by side.
        await Task.Yield();
        var client = IoC.Get<ISunSpecClient>();

        try
        {
            try
            {
                if (logger.IsEnabled(LogLevel.Information))
                {
                    logger.LogInformation("Connecting to SunSpec device {ModbusConnection}", connection);
                }

                await client.ConnectAsync(connection.HostName, connection.Port, connection.ModbusAddress).ConfigureAwait(false);
            }
            catch (Exception ex) when (!token.IsCancellationRequested)
            {
                if (logger.IsEnabled(LogLevel.Error))
                {
                    logger.LogError(ex, "Could not connect to {ModbusConnection}", connection);
                }
            }

            while (true)
            {
                token.ThrowIfCancellationRequested();
                var start = DateTime.UtcNow;

                try
                {
                    client = await UpdateDevice(connection, client, token).ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    // What the device answered made no device - no common block, say. The next round asks again.
                    if (logger.IsEnabled(LogLevel.Error))
                    {
                        logger.LogError(ex, "Could not update {ModbusConnection}", connection);
                    }
                }

                var wait = Parameters.RefreshRate - (DateTime.UtcNow - start);
                await Task.Delay(wait > TimeSpan.Zero ? wait : TimeSpan.Zero, token).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            if (logger.IsEnabled(LogLevel.Information))
            {
                logger.LogInformation("Updating {ModbusConnection} stopped", connection.DisplayName);
            }
        }
        catch (Exception ex)
        {
            // Nothing awaits a loop but StopAsync, so this is the only place that can say it has ended.
            if (logger.IsEnabled(LogLevel.Critical))
            {
                logger.LogCritical(ex, "Updating {ModbusConnection} ended unexpectedly; it is polled again when the server or the collector starts again", connection.DisplayName);
            }
        }
        finally
        {
            client.Dispose();
        }
    }

    /// <summary>
    /// One round: reads the device and publishes it. A device that does not answer is logged and connected to
    /// again, with a fresh client, for the next round.
    /// </summary>
    /// <returns>The client the next round reads with: <paramref name="client"/>, or the one that replaced it.</returns>
    private async Task<ISunSpecClient> UpdateDevice(ModbusConnection connection, ISunSpecClient client, CancellationToken token)
    {
        var start = DateTime.UtcNow;
        IEnumerable<SunSpecModelBase> group;

        try
        {
            group = await client.GetDataAsync(token).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            client.Dispose();
            client = IoC.Get<ISunSpecClient>();

            if (logger.IsEnabled(LogLevel.Error))
            {
                logger.LogError(ex, "Could not retrieve data from {ModbusConnection}", connection);
            }

            try
            {
                token.ThrowIfCancellationRequested();
                await client.ConnectAsync(connection.HostName, connection.Port, connection.ModbusAddress, TimeSpan.FromSeconds(1.5)).ConfigureAwait(false);
            }
            catch (Exception ex2) when (!token.IsCancellationRequested)
            {
                client.Dispose();
                client = IoC.Get<ISunSpecClient>();

                if (logger.IsEnabled(LogLevel.Error))
                {
                    logger.LogError(ex2, "Could not connect to {ModbusConnection}", connection);
                }
            }

            return client;
        }

        SunSpecGroupBase? device = null;

        if (group.Select(g => g.ModelNumber).Any(modelNumber => modelNumber is >= 101 and <= 104 or >= 111 and <= 114))
        {
            device = new SunSpecInverter(group);
        }
        else if (group.Select(g => g.ModelNumber).Any(modelNumber => modelNumber is >= 201 and <= 204 or >= 211 and <= 214))
        {
            device = new SunSpecMeter(group);
        }
        else if (logger.IsEnabled(LogLevel.Warning))
        {
            logger.LogWarning("Unknown device type received from {ModbusConnection}", connection);
        }

        if (device != null)
        {
            // Not after a stop: StopAsync withdraws the devices once the loops have ended, and this one has not.
            token.ThrowIfCancellationRequested();
            dataControlService.AddOrUpdate(new ManagedDevice(device, connection, typeof(ISunSpecClient)));

            if (logger.IsEnabled(LogLevel.Debug))
            {
                logger.LogDebug("{DeviceType} {DeviceName} updated in {Duration:N0} ms", device.GetType().Name, device, (DateTime.UtcNow - start).TotalMilliseconds);
            }
        }

        return client;
    }
}
