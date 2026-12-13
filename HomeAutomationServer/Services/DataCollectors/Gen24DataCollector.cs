namespace De.Hochstaetter.HomeAutomationServer.Services.DataCollectors;

public sealed class Gen24DataCollector(
    ILogger<Gen24DataCollector> logger,
    IOptionsMonitor<Gen24DataCollectorParameters> options,
    IDataControlService dataControlService,
    DevicePolling polling,
    SettingsChangeTracker? tracker = null
) : IHomeAutomationRunner, IGen24ConfigRefresher, IAsyncDisposable
{
    private readonly List<Task> runningTasks = [];
    internal Func<IGen24Service> CreateService { get; init; } = IoC.Get<IGen24Service>;

    /// <summary>
    /// One per inverter, so that a setting just written can be read back without waiting out
    /// <see cref="Gen24DataCollectorParameters.ConfigRefreshRate"/> - five minutes by default.
    /// </summary>
    /// <remarks>
    /// Keyed by the <see cref="Gen24System"/> and not by its <see cref="WebConnection"/>. The connection is
    /// replaced by a clone on every round of <see cref="Update"/> and <see cref="WebConnection"/> does not
    /// compare by value, so it is not the same key twice; the inverter is created once in
    /// <see cref="StartAsync"/> and lives as long as the collector runs.
    /// </remarks>
    private readonly ConcurrentDictionary<Gen24System, ReadNowRequest> configReadRequests = new();

    /// <summary>
    /// How long an inverter that keeps failing the same way stays out of the log before it is mentioned again.
    /// </summary>
    private static readonly TimeSpan reminderInterval = TimeSpan.FromHours(1);

    /// <summary>What the log calls an inverter.</summary>
    private const string Gen24 = "GEN24 inverter";

    private CancellationTokenSource? tokenSource;
    private SettingsReaction<Gen24DataCollectorParameters>? settingsReaction;
    private DateTime lastLogTime = DateTime.MinValue;
    private Gen24DataCollectorParameters Parameters => options.CurrentValue;
    private IEnumerable<WebConnection> Connections => Parameters.Connections ?? throw new ArgumentNullException(nameof(options), @$"{nameof(options)} are not configured");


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
                logger.LogError(ex, "Could not properly stop {ServiceName}", GetType().Name);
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
                logger.LogError(ex, "Could not properly stop {ServiceName}", GetType().Name);
            }
        }
    }

    public async Task StartAsync(CancellationToken token = default)
    {
        await StopAsync(token).ConfigureAwait(false);

        // The connections and the polling intervals alike: the collector starts again on either, which also cuts
        // short a wait for a config read that was begun on the interval before.
        settingsReaction ??= options.RestartOnChange(this, tracker, logger);
        tokenSource = new CancellationTokenSource();

        foreach (var connection in Connections)
        {
            var gen24Service = CreateService();
            gen24Service.Connection = connection;
            var gen24System = new Gen24System { Service = gen24Service };
            var request = new ReadNowRequest();
            configReadRequests[gen24System] = request;
            if (logger.IsEnabled(LogLevel.Information))
            {
                logger.LogInformation("Adding Gen24 inverter {WebConnection}", connection);
            }

            var sensorFailures = new RepeatedFailure(reminderInterval);
            var configFailures = new RepeatedFailure(reminderInterval);
            runningTasks.Add(polling.RunAsync(async active =>
            {
                // The initial read covers writes received while idle. A write during the read still wakes UpdateConfig.
                await request.WaitAsync(TimeSpan.Zero, active).ConfigureAwait(false);
                using var semaphore = new SemaphoreSlim(1, 1);
                await Task.WhenAll(
                    Update(gen24System, semaphore, sensorFailures, active),
                    UpdateConfig(gen24System, semaphore, request, configFailures, active)
                ).ConfigureAwait(false);
            }, tokenSource.Token));
        }
    }

    /// <inheritdoc />
    public void ReadConfigNow(string deviceId)
    {
        // The id is built from what the configuration itself says, so an inverter that has not been read yet has
        // none. That is the one case where there is nothing to ask for: the first read is already on its way.
        // Through the interface, because Id is a default implementation on it and not a member of the inverter.
        var inverter = configReadRequests.Keys.FirstOrDefault(candidate => ((IHaveUniqueId)candidate).Id == deviceId);

        if (inverter is null || !configReadRequests.TryGetValue(inverter, out var request))
        {
            if (logger.IsEnabled(LogLevel.Debug))
            {
                logger.LogDebug("Asked to read the config of {DeviceId} now, which this collector does not poll", deviceId);
            }

            return;
        }

        if (logger.IsEnabled(LogLevel.Information))
        {
            logger.LogInformation("Config refresh requested after a write to {Entity}", inverter.DisplayName);
        }

        request.Request();
    }

    public async Task StopAsync(CancellationToken token = default)
    {
        if (tokenSource != null)
        {
            await tokenSource.CancelAsync().ConfigureAwait(false);

            try
            {
                await Task.WhenAll(runningTasks).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                // A loop that ended badly has ended all the same. Thrown on, this would skip everything below,
                // and the collector could never be started again - which a change of its settings now asks of
                // it while the server runs.
                if (logger.IsEnabled(LogLevel.Warning))
                {
                    logger.LogWarning(ex, "A polling loop of the Gen24 collector did not end cleanly");
                }
            }
        }

        foreach (var request in configReadRequests.Values)
        {
            request.Dispose();
        }

        configReadRequests.Clear();
        runningTasks.Clear();
        tokenSource?.Dispose();
        tokenSource = null;

        // After the loops have ended, so that none of them publishes its inverter again behind this. An inverter
        // the settings no longer name would otherwise stay behind for every client that connects.
        await dataControlService.RemoveWhereAsync(d => d.Device is Gen24System, token).ConfigureAwait(false);
    }

    private async Task Update(Gen24System gen24System, SemaphoreSlim semaphore, RepeatedFailure failures, CancellationToken token)
    {
        // Cached devices survive an idle period. Always refresh their configuration before the first sensor read.
        var refreshConfig = true;
        while (!token.IsCancellationRequested)
        {
            var start = DateTime.UtcNow;
            try
            {
                if (refreshConfig || gen24System.Config == null)
                {
                    gen24System.Config = await ReadGen24Config(gen24System, semaphore, token).ConfigureAwait(false);
                    refreshConfig = false;
                }

                if (gen24System.Config?.Components is { } components)
                {
                    token.ThrowIfCancellationRequested();
                    var sensors = gen24System.Service.GetFroniusData(components, token);
                    var standby = gen24System.Service.GetInverterStandByStatus(token).AsTask();
                    await Task.WhenAll(sensors, standby).ConfigureAwait(false);
                    token.ThrowIfCancellationRequested();
                    gen24System.Sensors = await sensors.ConfigureAwait(false);
                    gen24System.Sensors.StandByStatus = await standby.ConfigureAwait(false);

                    dataControlService.AddOrUpdate(new ManagedDevice(gen24System, gen24System.Service.Connection, typeof(IGen24Service)));
                    failures.LogRecovery(logger, "read the sensors", Gen24, gen24System.Service.Connection);
                    if (logger.IsEnabled(LogLevel.Debug))
                    {
                        logger.LogDebug("{Entity} sensors updated in {Duration:N0} ms", gen24System.DisplayName, (DateTime.UtcNow - start).TotalMilliseconds);
                    }

                    await RecordHistoryAsync(gen24System).ConfigureAwait(false);
                }
            }
            catch (Exception ex)
            {
                token.ThrowIfCancellationRequested();
                failures.Log(logger, ex, refreshConfig || gen24System.Config == null ? "read the config" : "read the sensors", Gen24, gen24System.Service.Connection);
            }

            var wait = Parameters.RefreshRate - (DateTime.UtcNow - start);
            await Task.Delay(wait > TimeSpan.Zero ? wait : TimeSpan.Zero, token).ConfigureAwait(false);
            gen24System.Service.Connection = gen24System.Service.Connection?.Clone() as WebConnection;
        }
    }

    private async Task RecordHistoryAsync(Gen24System gen24System)
    {
        if (gen24System.Sensors?.PrimaryPowerMeter?.DataTime != null)
        {
            var fileName = Path.Combine(Parameters.LogDirectory, @$"EnergyHistory-{gen24System.Sensors.PrimaryPowerMeter.SerialNumber}.log");

            if (gen24System.Sensors.PrimaryPowerMeter.DataTime - lastLogTime >= TimeSpan.FromMinutes(2) && gen24System.Sensors.PrimaryPowerMeter.DataTime.Value.Minute % 5 == 0)
            {
                var item = new SmartMeterCalibrationHistoryItem
                {
                    CalibrationDate = gen24System.Sensors.PrimaryPowerMeter.DataTime ?? DateTime.UtcNow,
                    EnergyRealConsumed = gen24System.Sensors.PrimaryPowerMeter.EnergyActiveConsumed ?? double.NaN,
                    EnergyRealProduced = gen24System.Sensors.PrimaryPowerMeter.EnergyActiveProduced ?? double.NaN,
                    ConsumedOffset = double.NaN,
                    ProducedOffset = double.NaN,
                };

                List<SmartMeterCalibrationHistoryItem>? history = null;

                var serializer = new XmlSerializer(typeof(List<SmartMeterCalibrationHistoryItem>));

                if (File.Exists(fileName))
                {
                    try
                    {
                        await using var inStream = new FileStream(fileName, FileMode.Open, FileAccess.Read, FileShare.Read);
                        history = (List<SmartMeterCalibrationHistoryItem>?)serializer.Deserialize(inStream);
                    }
                    catch (Exception) { /**/ }
                }

                history ??= [];

                if (history.Count >= 5000)
                {
                    history.RemoveAt(0);
                }

                history.Add(item);

                await using var stream = new FileStream(fileName, FileMode.Create, FileAccess.Write, FileShare.None);
                await using var writer = new XmlTextWriter(stream, Encoding.UTF8);
                writer.Indentation = 4;
                writer.Formatting = Formatting.Indented;
                serializer.Serialize(writer, history.ToList());
                lastLogTime = gen24System.Sensors.PrimaryPowerMeter.DataTime ?? DateTime.UtcNow;
            }
        }
    }

    private async Task UpdateConfig(Gen24System gen24System, SemaphoreSlim semaphore, ReadNowRequest request, RepeatedFailure failures, CancellationToken token)
    {
        while (!token.IsCancellationRequested)
        {
            var wasAskedFor = await request.WaitAsync(Parameters.ConfigRefreshRate, token).ConfigureAwait(false);
            var startTime = DateTime.UtcNow;
            try
            {
                token.ThrowIfCancellationRequested();
                gen24System.Config = await ReadGen24Config(gen24System, semaphore, token).ConfigureAwait(false);
                if (gen24System.Config?.Versions?.SerialNumber != null)
                {
                    dataControlService.AddOrUpdate(new ManagedDevice(gen24System, gen24System.Service.Connection, typeof(IGen24Service)));
                    failures.LogRecovery(logger, "read the config", Gen24, gen24System.Service.Connection);

                    if (logger.IsEnabled(LogLevel.Information))
                    {
                        logger.LogInformation("{Entity} config updated in {Duration:N0} ms{OnRequest}", gen24System.DisplayName,
                            (DateTime.UtcNow - startTime).TotalMilliseconds, wasAskedFor ? " on request" : string.Empty);
                    }
                }
            }
            catch (Exception ex)
            {
                token.ThrowIfCancellationRequested();
                failures.Log(logger, ex, "read the config", Gen24, gen24System.Service.Connection);
            }
        }
    }

    private static async Task<Gen24Config?> ReadGen24Config(Gen24System gen24System, SemaphoreSlim semaphore, CancellationToken token)
    {
        if (!await semaphore.WaitAsync(TimeSpan.FromSeconds(10), token).ConfigureAwait(false))
        {
            return null;
        }

        try
        {
            var versionsToken = (await gen24System.Service.GetFroniusJsonResponse("api/status/version", token: token).ConfigureAwait(false)).Token;
            var componentsToken = (await gen24System.Service.GetFroniusJsonResponse("api/components/", token: token).ConfigureAwait(false)).Token;
            var configToken = (await gen24System.Service.GetFroniusJsonResponse("api/config/", token: token).ConfigureAwait(false)).Token;

#if DEBUG
            // ReSharper disable UnusedVariable
            var configString = configToken.ToString();
            var versionString = versionsToken.ToString();
            var componentsString = componentsToken.ToString();
            // ReSharper restore UnusedVariable
#endif

            var result = Gen24Config.Parse(versionsToken, componentsToken, configToken);
            result.BatterySettings?.SocMinPreserve = (await gen24System.Service.GetSystemPreservation(token).ConfigureAwait(false))?.MinSoc;
            token.ThrowIfCancellationRequested();
            return result;
        }
        finally
        {
            semaphore.Release();
        }
    }
}
