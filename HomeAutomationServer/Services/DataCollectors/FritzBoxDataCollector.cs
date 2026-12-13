using System.Text.Json;

namespace De.Hochstaetter.HomeAutomationServer.Services.DataCollectors;

/// <summary>
/// Polls every configured FRITZ!Box for its smart home and publishes the devices to <see cref="IDataControlService"/>:
/// a device when it appears, again only when something about it has changed, and its removal when the box no longer
/// has it. The box itself - its name and its public addresses - is a device of its own (<see cref="FritzBoxRouter"/>),
/// read in a loop of its own.
/// </summary>
/// <remarks>
/// <para>
/// Both loops wait for the first SignalR connection and pause after the last disconnect. While connected,
/// <c>SignalRDispatcher</c> sends published devices to eligible clients and the smart home is polled every
/// <see cref="PolledWebConnectionParameterBase.RefreshRate"/> - two seconds. Publishing every device on every poll
/// sent the same state of a dozen outlets to every client every two seconds. Now the clients only hear of a change,
/// the way they do of an air conditioner; a client that connects is greeted with every device all the same.
/// </para>
/// <para>
/// "Changed" means the device's JSON differs from what was last published, which is exactly what a client would
/// notice. A device that has not changed still takes the values of every poll (<see cref="FritzBoxDevice.CopyFrom"/>),
/// unseen by the clients, because that is what lifts the lock a command puts on it: <c>DevicesController</c> refuses
/// the next command until the device has been read again, and a command that changes nothing - switching on an
/// outlet that is on - would otherwise have locked it for good.
/// </para>
/// <para>
/// The box shows the effect of a command about a second later (FRITZ!OS 8.25, measured 2026-10-24), so a command
/// sent through <see cref="IFritzBoxService.CommandSent"/> has the box read <see cref="CommandEchoDelay"/> after it
/// rather than at the end of the interval.
/// </para>
/// <para>
/// When the connections change while the server runs, the collector starts again: every box is given up, its
/// devices withdrawn, and the boxes the settings name now are polled from scratch.
/// </para>
/// <para>
/// The box itself is read every <see cref="FritzBoxDataCollectorParameters.RouterRefreshRate"/> rather than with the
/// smart home: its addresses change seldom, and what they are read from (<see cref="IFritzBoxService.GetRouter"/>)
/// needs the box's UPnP status information, which a box may have switched off. In a loop of its own, a box that does
/// not tell its addresses loses nothing of its smart home, and the other way round. A box that stops answering stays,
/// marked as not present, so that a client shows it as gone rather than with addresses that may no longer be true.
/// </para>
/// </remarks>
public sealed class FritzBoxDataCollector : IHomeAutomationRunner, IAsyncDisposable
{
    /// <summary>How long an outage of one box stays out of the log before it is mentioned again.</summary>
    private static readonly TimeSpan reminderInterval = TimeSpan.FromHours(1);

    /// <summary>What the log calls a box.</summary>
    private const string FritzBox = "FRITZ!Box";

    /// <summary>What the log says could not be done when the box itself cannot be read.</summary>
    private const string ReadRouter = "read the name and the public addresses";

    private readonly ILogger<FritzBoxDataCollector> logger;
    private readonly IDataControlService dataControlService;
    private readonly IOptionsMonitor<FritzBoxDataCollectorParameters> options;
    private readonly Func<IFritzBoxService> createService;
    private readonly DevicePolling polling;
    private readonly SettingsChangeTracker? tracker;
    private readonly List<Box> boxes = [];
    private CancellationTokenSource? tokenSource;
    private SettingsReaction<FritzBoxDataCollectorParameters>? settingsReaction;

    public FritzBoxDataCollector(ILogger<FritzBoxDataCollector> logger, IDataControlService dataControlService, IOptionsMonitor<FritzBoxDataCollectorParameters> options, DevicePolling polling, SettingsChangeTracker? tracker = null)
        : this(logger, dataControlService, options, IoC.Get<IFritzBoxService>, polling, tracker) { }

    internal FritzBoxDataCollector
    (
        ILogger<FritzBoxDataCollector> logger,
        IDataControlService dataControlService,
        IOptionsMonitor<FritzBoxDataCollectorParameters> options,
        Func<IFritzBoxService> createService,
        DevicePolling polling,
        SettingsChangeTracker? tracker = null
    )
    {
        this.logger = logger;
        this.dataControlService = dataControlService;
        this.options = options;
        this.createService = createService;
        this.polling = polling;
        this.tracker = tracker;
    }

    /// <summary>How long after a command the box is read. Settable for the tests.</summary>
    internal TimeSpan CommandEchoDelay { get; init; } = TimeSpan.FromSeconds(1);

    private FritzBoxDataCollectorParameters Parameters => options.CurrentValue;

    public async Task StartAsync(CancellationToken token = default)
    {
        await StopAsync(token).ConfigureAwait(false);
        settingsReaction ??= options.RestartOnChange(this, tracker, logger);
        tokenSource = new CancellationTokenSource();

        foreach (var connection in Parameters.Connections ?? throw new InvalidOperationException("No FRITZ!Box connections are configured"))
        {
            var service = createService();
            service.Connection = connection;

            if (logger.IsEnabled(LogLevel.Information))
            {
                logger.LogInformation("Adding Fritz!Box at {Url} with user name {UserName}", connection.BaseUrl, connection.UserName);
            }

            var box = new Box(connection, service);
            box.Task = polling.RunAsync(active => RunAsync(box, active), tokenSource.Token);
            box.RouterTask = polling.RunAsync(active => RunRouterAsync(box, active), tokenSource.Token);
            boxes.Add(box);
        }
    }

    public async Task StopAsync(CancellationToken token = default)
    {
        if (tokenSource != null)
        {
            await tokenSource.CancelAsync().ConfigureAwait(false);
            await Task.WhenAll(boxes.SelectMany(b => new[] { b.Task, b.RouterTask })).ConfigureAwait(false);
        }

        foreach (var box in boxes)
        {
            box.Dispose();
        }

        boxes.Clear();
        await dataControlService.RemoveWhereAsync(d => d.Device is FritzBoxDevice or FritzBoxRouter, token).ConfigureAwait(false);
        tokenSource?.Dispose();
        tokenSource = null;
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
            logger.LogCritical(ex, "Fritz!Box thread did not stop correctly");
        }
    }

    public void Dispose()
    {
        settingsReaction?.Dispose();

        try
        {
            StopAsync().ConfigureAwait(false).GetAwaiter().GetResult();
        }
        catch (Exception ex)
        {
            logger.LogCritical(ex, "Fritz!Box thread did not stop correctly");
        }
    }

    /// <summary>Reads the box, every interval and soon after a command, until the collector is stopped.</summary>
    private async Task RunAsync(Box box, CancellationToken token)
    {
        // The first read already answers any command sent while idle.
        await box.ReadNow.WaitAsync(TimeSpan.Zero, token).ConfigureAwait(false);
        while (!token.IsCancellationRequested)
        {
            var start = DateTime.UtcNow;
            await PollAsync(box, token).ConfigureAwait(false);
            var wait = Parameters.RefreshRate - (DateTime.UtcNow - start);

            if (await box.ReadNow.WaitAsync(wait > TimeSpan.Zero ? wait : TimeSpan.Zero, token).ConfigureAwait(false))
            {
                await Task.Delay(CommandEchoDelay, token).ConfigureAwait(false);
            }
        }
    }

    /// <summary>
    /// One round. Whatever goes wrong in it is logged and ends the round only - a timeout of the box too, which
    /// <see cref="HttpClient"/> reports as a <see cref="TaskCanceledException"/>. Only the collector's own token
    /// being cancelled ends the loop.
    /// </summary>
    private async Task PollAsync(Box box, CancellationToken token)
    {
        var start = DateTime.UtcNow;
        FritzBoxDeviceList list;
        int changed;

        try
        {
            list = await box.Service.GetDevices(token).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            changed = Publish(box, list.Devices);
        }
        catch (Exception ex)
        {
            token.ThrowIfCancellationRequested();
            box.Failures.Log(logger, ex, "read the smart home", FritzBox, box.Connection);
            return;
        }

        box.Failures.LogRecovery(logger, "read the smart home", FritzBox, box.Connection);

        if (logger.IsEnabled(LogLevel.Debug))
        {
            logger.LogDebug("Fritz!Box {WebConnection} read in {Duration:N0} ms, {Changed} of {Count} devices changed", box.Connection, (DateTime.UtcNow - start).TotalMilliseconds, changed, list.Devices.Count);
        }
    }

    /// <summary>Reads the box itself, every <see cref="FritzBoxDataCollectorParameters.RouterRefreshRate"/>, until the collector is stopped.</summary>
    private async Task RunRouterAsync(Box box, CancellationToken token)
    {
        while (!token.IsCancellationRequested)
        {
            var start = DateTime.UtcNow;
            await PollRouterAsync(box, token).ConfigureAwait(false);
            var wait = Parameters.RouterRefreshRate - (DateTime.UtcNow - start);
            await Task.Delay(wait > TimeSpan.Zero ? wait : TimeSpan.Zero, token).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// One read of the box itself. Whatever goes wrong in it - publishing included, as in <see cref="PollAsync"/> - is
    /// logged, marks a box that was published as not present, and ends the round only. An exception that left the loop
    /// would end it for good without a word, and <see cref="StopAsync"/> would throw it again at every restart.
    /// </summary>
    private async Task PollRouterAsync(Box box, CancellationToken token)
    {
        try
        {
            var router = await box.Service.GetRouter(token).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            PublishRouter(box, router);
        }
        catch (Exception ex)
        {
            token.ThrowIfCancellationRequested();
            box.RouterFailures.Log(logger, ex, ReadRouter, FritzBox, box.Connection);
            PublishAbsent(box);
            return;
        }

        box.RouterFailures.LogRecovery(logger, ReadRouter, FritzBox, box.Connection);
    }

    /// <summary>
    /// Publishes a box that was present, once, as not present with the addresses it had. Guarded on its own, because it
    /// runs where a failure has just been dealt with and nothing else would catch a second one.
    /// </summary>
    private void PublishAbsent(Box box)
    {
        if (box.Router is not { Device.IsPresent: true } published)
        {
            return;
        }

        try
        {
            var absent = new FritzBoxRouter();
            absent.CopyFrom(published.Device);
            absent.IsPresent = false;
            PublishRouter(box, absent);
        }
        catch (Exception ex)
        {
            if (logger.IsEnabled(LogLevel.Error))
            {
                logger.LogError(ex, "Could not mark FRITZ!Box {WebConnection} as not present", box.Connection);
            }
        }
    }

    /// <summary>
    /// Publishes the box itself when anything a client would see has changed. A box whose id has changed - another
    /// model name after an update of FRITZ!OS - is withdrawn under the old id first, so that the server does not have it
    /// twice. A client that showed it keeps the old card until it logs in again, as it keeps an outlet the box no longer
    /// lists: <c>SignalRDispatcher</c> does not pass a withdrawal on. That is why <see cref="IFritzBoxService.GetRouter"/>
    /// refuses a box that leaves out its model or serial number rather than publish it under another id.
    /// </summary>
    private void PublishRouter(Box box, FritzBoxRouter router)
    {
        var id = ((IHaveUniqueId)router).Id;
        var json = JsonSerializer.Serialize(router);

        if (box.Router is { } published)
        {
            if (published.Id == id && published.Json == json)
            {
                return;
            }

            if (published.Id != id)
            {
                dataControlService.Remove(published.Id);
            }
        }

        // Remembered once it is out, so that a publication that failed is tried again with the next read.
        dataControlService.AddOrUpdate(id, new ManagedDevice(router, box.Connection, typeof(IFritzBoxService)));
        box.Router = new PublishedRouter(id, json, router);
    }

    /// <summary>Publishes what is new or has changed and withdraws what the box no longer has.</summary>
    /// <returns>How many devices were published.</returns>
    private int Publish(Box box, IEnumerable<FritzBoxDevice> devices)
    {
        var seen = new HashSet<string>();
        var changed = 0;

        foreach (var device in devices)
        {
            var id = ((IHaveUniqueId)device).Id;

            if (!seen.Add(id))
            {
                continue;
            }

            var json = JsonSerializer.Serialize(device);

            if (box.Published.TryGetValue(id, out var publishedJson) && publishedJson == json && dataControlService.Entities.TryGetValue(id, out var managed) && managed.Device is FritzBoxDevice published)
            {
                published.CopyFrom(device);
                continue;
            }

            if (!device.IsPresent && logger.IsEnabled(LogLevel.Information))
            {
                logger.LogInformation("No DECT connection to {DisplayName} ({SerialNumber})", device.DisplayName, ((IHaveUniqueId)device).SerialNumber);
            }

            box.Published[id] = json;
            dataControlService.AddOrUpdate(id, new ManagedDevice(device, box.Connection, typeof(IFritzBoxService)));
            changed++;
        }

        foreach (var vanished in box.Published.Keys.Where(id => !seen.Contains(id)).ToList())
        {
            box.Published.Remove(vanished);
            dataControlService.Remove(vanished);
        }

        return changed;
    }

    /// <summary>The box itself as it was last published, with its JSON, which is what decides whether it has changed.</summary>
    private sealed record PublishedRouter(string Id, string Json, FritzBoxRouter Device);

    /// <summary>One box: its service, what was last published of it, and the request to read it now.</summary>
    private sealed class Box : IDisposable
    {
        public Box(WebConnection connection, IFritzBoxService service)
        {
            Connection = connection;
            Service = service;
            Service.CommandSent += OnCommandSent;
        }

        public WebConnection Connection { get; }
        public IFritzBoxService Service { get; }
        public ReadNowRequest ReadNow { get; } = new();
        public RepeatedFailure Failures { get; } = new(reminderInterval);
        public RepeatedFailure RouterFailures { get; } = new(reminderInterval);

        /// <summary>The box itself as it was last published. Only the router loop of this box touches it.</summary>
        public PublishedRouter? Router { get; set; }

        /// <summary>The JSON last published, by device id. Only the poll loop of this box touches it.</summary>
        public Dictionary<string, string> Published { get; } = [];

        public Task Task { get; set; } = Task.CompletedTask;
        public Task RouterTask { get; set; } = Task.CompletedTask;

        public void Dispose()
        {
            Service.CommandSent -= OnCommandSent;
            ReadNow.Dispose();
            (Service as IDisposable)?.Dispose();
        }

        private void OnCommandSent(object? sender, EventArgs e) => ReadNow.Request();
    }
}
