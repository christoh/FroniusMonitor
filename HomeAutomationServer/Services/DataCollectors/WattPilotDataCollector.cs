namespace De.Hochstaetter.HomeAutomationServer.Services.DataCollectors;

public sealed class WattPilotDataCollector(
    ILogger<WattPilotDataCollector> logger,
    IOptionsMonitor<WattPilotParameters> options,
    IDataControlService dataControlService,
    SettingsChangeTracker? tracker = null
) : IHomeAutomationRunner, IWattPilotServices, IAsyncDisposable
{
    private record ServiceState(WebConnection Connection)
    {
        public DateTime LastMessageReceived { get; set; } = DateTime.UtcNow;
    }

    private readonly ConcurrentDictionary<IWattPilotService, ServiceState> services = new ConcurrentDictionary<IWattPilotService, ServiceState>();
    private Timer? timer;
    private SettingsReaction<WattPilotParameters>? settingsReaction;

#pragma warning disable CA1816
    public void Dispose()
    {
        DisposeAsync().AsTask().GetAwaiter().GetResult();
    }

    public async ValueTask DisposeAsync()
    {
        settingsReaction?.Dispose();
        await StopAsync().ConfigureAwait(false);
        GC.SuppressFinalize(this);
    }
#pragma warning restore CA1816

    ~WattPilotDataCollector() => Dispose();

    public async Task StartAsync(CancellationToken token = default)
    {
        await StopAsync(token).ConfigureAwait(false);
        settingsReaction ??= options.RestartOnChange(this, tracker, logger);
        timer = new Timer(TimerElapsed, null, 15000, 15000);

        foreach (var connection in options.CurrentValue.Connections ?? [])
        {
            var service = IoC.Get<IWattPilotService>();
            service.OnUpdate += OnUpdate;
            service.OnLostConnection += OnLostConnection;
            services[service] = new(connection);
            await StartServiceAsync(service).ConfigureAwait(false);
        }
    }

    /// <summary>
    ///     The service whose charger is published under <paramref name="deviceId" /> - the id a client knows it by,
    ///     which is the <see cref="IHaveUniqueId.Id" /> of the <see cref="WattPilot" /> itself.
    /// </summary>
    public IWattPilotService? Find(string deviceId) =>
        services.Keys.FirstOrDefault(service => service.WattPilot is IHaveUniqueId wattPilot && wattPilot.Id == deviceId);

    public async Task StopAsync(CancellationToken token = default)
    {
        if (timer != null)
        {
            await timer.DisposeAsync();
            timer = null;
        }

        // Out of the list before it is stopped: the watchdog and OnLostConnection start whatever is in it again,
        // and StartAsync runs again on other connections when the settings change. Left in, the chargers of the
        // settings before would be connected again beside the ones of the settings now.
        foreach (var service in services.Keys)
        {
            service.OnUpdate -= OnUpdate;
            service.OnLostConnection -= OnLostConnection;
            services.TryRemove(service, out _);
            await service.StopAsync().ConfigureAwait(false);
        }

        // What was published of them, the charger and its update message alike, so that a charger the settings
        // no longer name does not stay behind for every client that connects.
        await dataControlService.RemoveWhereAsync(d => d.Device is WattPilot or WattPilotUpdate, token).ConfigureAwait(false);
    }

    private void OnUpdate(object? sender, WattPilotUpdateEventArgs e)
    {
        if (sender is not IWattPilotService service)
        {
            logger.LogError("Sender must be {Sender}", nameof(IWattPilotService));
            return;
        }

        try
        {
            // A message that was on its way when the collector stopped: publishing it would bring back a charger
            // that has just been withdrawn.
            if (!services.TryGetValue(service, out var state))
            {
                return;
            }

            var jsonMessage = e.JsonObject.ToJsonString();

            if (logger.IsEnabled(LogLevel.Debug))
            {
                logger.LogDebug("Wattpilot '{WattPilot}': {Token}", e.WattPilot.DisplayName, jsonMessage);
            }

            state.LastMessageReceived = DateTime.UtcNow;
            var updateMessage = new WattPilotUpdate(e.WattPilot.SerialNumber ?? string.Empty, jsonMessage);
            dataControlService.AddOrUpdate(((IHaveUniqueId)e.WattPilot).Id, new ManagedDevice(e.WattPilot, state.Connection, typeof(IWattPilotService), true));
            dataControlService.AddOrUpdate(((IHaveUniqueId)updateMessage).Id, new ManagedDevice(updateMessage, state.Connection, typeof(IWattPilotService)));
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Unable to update WattPilot {WattPilot}", service.WattPilot?.DisplayName);
        }
    }

    private async ValueTask StartServiceAsync(IWattPilotService service)
    {
        try
        {
            // Stopped in the meantime: the watchdog and a lost connection may still be on their way here.
            if (!services.TryGetValue(service, out var state))
            {
                return;
            }

            var start = DateTime.UtcNow;
            var connection = state.Connection;

            // The attempt itself counts as activity: the handshake may take up to its own ten second timeout, and
            // the watchdog must not take a connection that is still being set up for one that has gone quiet.
            state.LastMessageReceived = start;
            await service.StartAsync(connection).ConfigureAwait(false);

            if (!services.ContainsKey(service))
            {
                // Stopped while it was connecting: StopAsync found nothing to close then, and the connection that
                // has just come up belongs to a service nobody holds any more.
                await service.StopAsync().ConfigureAwait(false);
                return;
            }

            logger.LogInformation("Connection to WattPilot '{WattPilot}' established in {Duration:N0} ms", service.WattPilot?.DisplayName, (DateTime.UtcNow - start).TotalMilliseconds);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Unable to start WattPilot {WattPilot}", service.WattPilot?.DisplayName);
        }
    }

    private async void OnLostConnection(object? sender, WattPilotServiceStoppedEventArgs e)
    {
        try
        {
            logger.LogWarning("Connection to WattPilot '{WattPilot}' lost", e.WattPilot?.DisplayName);

            if (sender is not IWattPilotService service)
            {
                throw new InvalidCastException($"{nameof(sender)} must be {nameof(IWattPilotService)}");
            }

            await StartServiceAsync(service);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Unable to re-establish connection to '{WattPilot}'", e.WattPilot?.DisplayName);
        }
    }

    /// <summary>
    /// The watchdog: a WebSocket that has gone half open delivers nothing and raises nothing, so a charger that
    /// has said nothing for 15 seconds is taken to be gone and connected again. StartAsync ends a connection it
    /// still has without raising OnLostConnection, so this is one restart and not two.
    /// </summary>
    private async void TimerElapsed(object? state)
    {
        try
        {
            foreach (var service in services.Where(s => DateTime.UtcNow - s.Value.LastMessageReceived > TimeSpan.FromSeconds(15)).Select(s => s.Key))
            {
                if (service.Connection is not null)
                {
                    logger.LogWarning("No message from WattPilot '{WattPilot}' for 15 seconds, reconnecting", service.WattPilot?.DisplayName);
                }

                await StartServiceAsync(service).ConfigureAwait(false);
            }
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Unable to re-establish connection to at least one WattPilot");
        }
    }
}
