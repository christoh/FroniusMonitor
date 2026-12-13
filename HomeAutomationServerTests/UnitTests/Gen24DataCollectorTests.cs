using System.Collections;
using System.Collections.Concurrent;
using System.Net;
using System.Reflection;
using System.Threading.Channels;
using De.Hochstaetter.Fronius.Contracts;
using De.Hochstaetter.Fronius.Models.Events;
using De.Hochstaetter.Fronius.Models.Gen24.Commands;
using De.Hochstaetter.Fronius.Models.Gen24;
using De.Hochstaetter.Fronius.Models.Settings;
using De.Hochstaetter.Fronius.Models;
using De.Hochstaetter.HomeAutomationServer.Models.Settings;
using De.Hochstaetter.HomeAutomationServer.Services.DataCollectors;
using De.Hochstaetter.HomeAutomationServer.Services;
using De.Hochstaetter.HomeAutomationServerTests.Logging;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace De.Hochstaetter.HomeAutomationServerTests.UnitTests;

/// <summary>
/// That the collector keeps one entry per inverter for as long as it runs, however many rounds it does.
/// </summary>
/// <remarks>
/// Its two dictionaries of running tasks used to be keyed by <c>WebConnection</c>, which does not compare by
/// value, while the sensor loop puts a fresh clone of the connection in as the key on every round. So a round
/// never replaced the entry of the one before it: each left behind another entry holding a task that had already
/// finished, for as long as the server ran, and <c>StopAsync</c> then waited on every one of them.
///
/// Running the collector is the only way to see the growth at all - there is no round without one - so it is
/// started here for real, against a base address that cannot be turned into a request. Every read then fails at
/// once, offline and without touching a socket, and the loops do nothing but cycle, which is all this needs.
/// A closed port is no good for that: on this machine connecting to one takes the full 30 second timeout of the
/// client and then a retry, so the first round never finishes.
/// </remarks>
public class Gen24DataCollectorTests
{
    /// <summary>Not a URL an <c>HttpClient</c> can be built for, so the very first request throws.</summary>
    private const string Nowhere = "http://";

    private static readonly TimeSpan tick = TimeSpan.FromMilliseconds(50);

    private sealed class FixedOptions<T>(T value) : IOptionsMonitor<T>
    {
        public T CurrentValue => value;
        public T Get(string? name) => value;
        public IDisposable? OnChange(Action<T, string?> listener) => null;
    }

    /// <summary>Takes whatever the collector reports and remembers nothing: none of these reads succeeds anyway.</summary>
    private sealed class SilentControlService : IDataControlService
    {
        // Nothing subscribes and nothing raises it; it is here because the interface asks for it.
        public event EventHandler<DeviceUpdateEventArgs>? DeviceUpdate
        {
            add { }
            remove { }
        }
        public IReadOnlyDictionary<string, ManagedDevice> Entities { get; } = new Dictionary<string, ManagedDevice>();
        public void AddOrUpdate(string id, ManagedDevice entity) { }
        public ValueTask AddOrUpdateAsync(IEnumerable<ManagedDevice> entities, CancellationToken token = default) => ValueTask.CompletedTask;
        public void AddOrUpdate(ManagedDevice entity) { }
        public ValueTask RemoveAsync(IEnumerable<string> ids, CancellationToken token = default) => ValueTask.CompletedTask;
        public void Remove(string id) { }
    }

    private static Gen24DataCollector NewCollector()
    {
        var polling = new DevicePolling();
        polling.Connect("client");
        return new
        (
            new Logger<Gen24DataCollector>(new LoggerFactory([new TestOutputLoggerProvider(LogLevel.Warning)])),
            new FixedOptions<Gen24DataCollectorParameters>(new Gen24DataCollectorParameters
            {
                Connections = [new WebConnection { BaseUrl = Nowhere, UserName = "customer", Password = "secret" }],
                RefreshRate = tick,
                ConfigRefreshRate = tick,
                LogDirectory = Path.GetTempPath(),
            }),
            new SilentControlService(),
            polling
        );
    }

    private static int CountOf(Gen24DataCollector collector, string fieldName) =>
        ((ICollection)typeof(Gen24DataCollector)
            .GetField(fieldName, BindingFlags.NonPublic | BindingFlags.Instance)!
            .GetValue(collector)!).Count;

    [Fact]
    public async Task However_many_rounds_it_does_there_is_one_entry_per_inverter()
    {
        var collector = NewCollector();
        await collector.StartAsync(TestContext.Current.CancellationToken);

        // Long enough for a dozen rounds of both loops. Keyed by the connection, each of them left an entry
        // behind: this ran up to sensors=13 before the key became the inverter.
        await Task.Delay(tick * 12, TestContext.Current.CancellationToken);

        try
        {
            Assert.Equal(1, CountOf(collector, "runningTasks"));
            Assert.Equal(1, CountOf(collector, "configReadRequests"));
        }
        finally
        {
            await collector.StopAsync(TestContext.Current.CancellationToken);
        }
    }

    [Fact]
    public async Task Stopping_leaves_nothing_of_the_run_behind()
    {
        // StartAsync builds new inverters, so anything kept from the run before would never be replaced either.
        var collector = NewCollector();
        await collector.StartAsync(TestContext.Current.CancellationToken);
        await Task.Delay(tick * 2, TestContext.Current.CancellationToken);

        await collector.StopAsync(TestContext.Current.CancellationToken);

        Assert.Equal(0, CountOf(collector, "runningTasks"));
        Assert.Equal(0, CountOf(collector, "configReadRequests"));
    }

    private static Gen24DataCollector WithFakeInverter(DevicePolling polling, IDataControlService control,
        ILoggerFactory loggerFactory, TimeSpan refresh, TimeSpan configRefresh, out Inverter fake)
    {
        var inverter = DispatchProxy.Create<IGen24Service, Inverter>();
        fake = (Inverter)inverter;
        var options = new FixedOptions<Gen24DataCollectorParameters>(new()
        {
            Connections = [new WebConnection { BaseUrl = Nowhere }],
            RefreshRate = refresh,
            ConfigRefreshRate = configRefresh,
        });
        return new Gen24DataCollector(loggerFactory.CreateLogger<Gen24DataCollector>(), options, control, polling)
        {
            CreateService = () => inverter,
        };
    }

    [Fact]
    public async Task First_connection_and_reconnection_refresh_configuration_and_sensors_even_with_long_intervals()
    {
        var polling = new DevicePolling();
        IDataControlService control = new DataControlService(NullLogger<DataControlService>.Instance);
        var published = Channel.CreateUnbounded<string>();
        control.DeviceUpdate += (_, update) => published.Writer.TryWrite(update.Id);
        using var loggerFactory = new LoggerFactory([new TestOutputLoggerProvider(LogLevel.Warning)]);
        await using var collector = WithFakeInverter(polling, control, loggerFactory, TimeSpan.FromHours(1), TimeSpan.FromHours(1), out var fake);

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(10));
        await collector.StartAsync(timeout.Token);
        // A settings reload must stop the old idle worker and leave only its replacement waiting.
        await collector.StartAsync(timeout.Token);
        Assert.Empty(fake.Reads);

        var initialGreeting = control.Entities;
        polling.Connect("first");
        var id = await published.Reader.ReadAsync(timeout.Token);
        Assert.Empty(initialGreeting);
        Assert.True(control.Entities.ContainsKey(id));
        Assert.Equal<string>(Inverter.FullRead, fake.Reads);
        await polling.DisconnectAsync("first");
        collector.ReadConfigNow(id);
        await Task.Delay(tick * 2, timeout.Token);
        Assert.Equal<string>(Inverter.FullRead, fake.Reads);

        polling.Connect("second");
        Assert.Equal(id, await published.Reader.ReadAsync(timeout.Token));
        Assert.Equal<string>(Inverter.FullRead.Concat(Inverter.FullRead), fake.Reads);
        collector.ReadConfigNow(id);
        Assert.Equal(id, await published.Reader.ReadAsync(timeout.Token));
        Assert.Equal<string>(Inverter.FullRead.Concat(Inverter.FullRead).Concat(Inverter.FullRead.Take(4)), fake.Reads);
    }

    [Fact]
    public async Task Sensor_and_config_intervals_repeat_only_while_connected()
    {
        var polling = new DevicePolling();
        IDataControlService control = new DataControlService(NullLogger<DataControlService>.Instance);
        using var loggerFactory = new LoggerFactory([new TestOutputLoggerProvider(LogLevel.Warning)]);
        await using var collector = WithFakeInverter(polling, control, loggerFactory, tick, tick * 2, out var fake);

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(10));
        await collector.StartAsync(timeout.Token);
        await Task.Delay(tick * 3, timeout.Token);
        Assert.Empty(fake.Reads);

        polling.Connect("client");
        while (fake.Reads.Count(read => read == "sensors") < 3 || fake.Reads.Count(read => read == "api/config/") < 2)
        {
            await Task.Delay(tick, timeout.Token);
        }

        await polling.DisconnectAsync("client");
        // Let a read that had already started finish before counting.
        await Task.Delay(tick, timeout.Token);
        var count = fake.Reads.Count;
        await Task.Delay(tick * 4, timeout.Token);
        Assert.Equal(count, fake.Reads.Count);
    }

    public class Inverter : DispatchProxy
    {
        public static readonly string[] FullRead = ["api/status/version", "api/components/", "api/config/", "preservation", "sensors", "standby"];
        public ConcurrentQueue<string> Reads { get; } = new();
        private WebConnection? connection;

        protected override object? Invoke(MethodInfo? method, object?[]? args)
        {
            switch (method?.Name)
            {
                case "get_Connection": return connection;
                case "set_Connection":
                    connection = (WebConnection?)args![0];
                    return null;
                case nameof(IGen24Service.GetFroniusJsonResponse):
                    Reads.Enqueue((string)args![0]!);
                    return ValueTask.FromResult<(JsonNode, HttpStatusCode)>((new JsonObject { ["serialNumber"] = "1234" }, HttpStatusCode.OK));
                case nameof(IGen24Service.GetSystemPreservation):
                    Reads.Enqueue("preservation");
                    return Task.FromResult<Gen24SystemPreservation?>(null);
                case nameof(IGen24Service.GetFroniusData):
                    Reads.Enqueue("sensors");
                    return Task.FromResult(new Gen24Sensors());
                case nameof(IGen24Service.GetInverterStandByStatus):
                    Reads.Enqueue("standby");
                    return ValueTask.FromResult<Gen24StandByStatus?>(null);
                default: throw new NotSupportedException(method?.Name);
            }
        }
    }
}
