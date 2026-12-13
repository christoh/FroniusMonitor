using System.Collections;
using System.Reflection;
using System.Threading.Channels;
using De.Hochstaetter.Fronius.Models;
using De.Hochstaetter.Fronius.Models.Events;
using De.Hochstaetter.Fronius.Models.Settings;
using De.Hochstaetter.HomeAutomationServer.Models.Settings;
using De.Hochstaetter.HomeAutomationServer.Services;
using De.Hochstaetter.HomeAutomationServer.Services.DataCollectors;
using De.Hochstaetter.HomeAutomationServerTests.UnitTests.Fakes;
using Microsoft.Extensions.Options;

namespace De.Hochstaetter.HomeAutomationServerTests.UnitTests;

/// <summary>
/// That the collector keeps one entry per inverter for as long as it runs, however many rounds it does, and that a
/// read which times out ends that round only.
/// </summary>
/// <remarks>
/// <para>
/// Its two dictionaries of running tasks used to be keyed by <c>WebConnection</c>, which does not compare by
/// value, while the sensor loop puts a fresh clone of the connection in as the key on every round. So a round
/// never replaced the entry of the one before it: each left behind another entry holding a task that had already
/// finished, for as long as the server ran, and <c>StopAsync</c> then waited on every one of them.
/// </para>
/// <para>
/// Running the collector is the only way to see the growth at all - there is no round without one - so it is
/// started here for real, against a base address that cannot be turned into a request. Every read then fails at
/// once, offline and without touching a socket, and the loops do nothing but cycle, which is all this needs.
/// A closed port is no good for that: on this machine connecting to one takes the full 30 second timeout of the
/// client and then a retry, so the first round never finishes.
/// </para>
/// <para>
/// That timeout is the other thing tested here, and it cannot be waited for: it is two times thirty seconds before
/// <c>DigestAuthHttp</c> gives up. So those tests give the collector a <see cref="FakeGen24Service"/> that fails
/// with what <c>HttpClient</c> reports then - a <see cref="TaskCanceledException"/>, although nobody has stopped
/// anything.
/// </para>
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

    /// <summary>How long a test waits for something that has to happen. Only a test that fails waits this long.</summary>
    private static readonly TimeSpan patience = TimeSpan.FromSeconds(5);

    private static Logger<Gen24DataCollector> NewLogger() => new(new LoggerFactory([new TestOutputLoggerProvider(LogLevel.Warning)]));

    private static FixedOptions<Gen24DataCollectorParameters> NewOptions(string baseUrl, TimeSpan configRefreshRate) => new(new Gen24DataCollectorParameters
    {
        Connections = [new WebConnection { BaseUrl = baseUrl, UserName = "customer", Password = "secret" }],
        RefreshRate = tick,
        ConfigRefreshRate = configRefreshRate,
        LogDirectory = Path.GetTempPath(),
    });

    private static Gen24DataCollector NewCollector() => new(NewLogger(), NewOptions(Nowhere, tick), new SilentControlService());

    /// <summary>
    /// A collector whose one inverter is <paramref name="inverter"/>. It reads the config when it starts and after
    /// that only when it is asked to, so that a test knows which config read it is looking at.
    /// </summary>
    private static Gen24DataCollector NewCollector(FakeGen24Service inverter, IDataControlService control) =>
        new(NewLogger(), NewOptions("http://inverter", TimeSpan.FromHours(1)), control) { CreateService = () => inverter };

    /// <summary>A real control service, and the ids of the devices as they are published to it.</summary>
    private static (IDataControlService Control, ChannelReader<string> Published) NewControlService()
    {
        IDataControlService control = new DataControlService(NullLogger<DataControlService>.Instance);
        var published = Channel.CreateUnbounded<string>();
        control.DeviceUpdate += (_, update) => published.Writer.TryWrite(update.Id);
        return (control, published.Reader);
    }

    /// <summary>What <c>HttpClient</c> throws when the inverter does not answer in time.</summary>
    private static TaskCanceledException HttpTimeout() => new("The request was canceled due to the configured HttpClient.Timeout of 30 seconds elapsing.", new TimeoutException());

    /// <summary>Waits for <paramref name="awaited"/>, and says what did not happen when it does not.</summary>
    private static async Task<T> Expect<T>(Task<T> awaited, string what, CancellationToken timeout)
    {
        try
        {
            return await awaited;
        }
        catch (OperationCanceledException) when (timeout.IsCancellationRequested && !TestContext.Current.CancellationToken.IsCancellationRequested)
        {
            Assert.Fail($"Waited {patience.TotalSeconds:N0} s and {what}");
            throw;
        }
    }

    private static async Task Expect(Task awaited, string what, CancellationToken timeout) =>
        await Expect(Completed(awaited), what, timeout);

    private static async Task<bool> Completed(Task awaited)
    {
        await awaited;
        return true;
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
            Assert.Equal(1, CountOf(collector, "runningSensorTasks"));
            Assert.Equal(1, CountOf(collector, "runningConfigTasks"));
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

        Assert.Equal(0, CountOf(collector, "runningSensorTasks"));
        Assert.Equal(0, CountOf(collector, "runningConfigTasks"));
        Assert.Equal(0, CountOf(collector, "configReadRequests"));
    }

    [Fact]
    public async Task An_inverter_that_timed_out_before_it_was_ever_read_is_read_once_it_answers()
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        timeout.CancelAfter(patience);
        var inverter = new FakeGen24Service();
        inverter.FailNext("api/status/version", HttpTimeout());
        var (control, published) = NewControlService();
        await using var collector = NewCollector(inverter, control);

        await collector.StartAsync(timeout.Token);

        // The timeout used to pass for a stop: the loop went on, but the semaphore that guards the config reads
        // was disposed under it, so every later read of the config failed and the inverter was never published.
        var id = await Expect(published.ReadAsync(timeout.Token).AsTask(), "the inverter was not published", timeout.Token);
        Assert.Single(control.Entities, device => device.Key == id);
    }

    [Fact]
    public async Task A_sensor_read_that_times_out_leaves_the_config_reads_working()
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        timeout.CancelAfter(patience);
        var inverter = new FakeGen24Service();
        var (control, published) = NewControlService();
        await using var collector = NewCollector(inverter, control);
        await collector.StartAsync(timeout.Token);
        var id = await Expect(published.ReadAsync(timeout.Token).AsTask(), "the inverter was not published", timeout.Token);

        inverter.FailNext(FakeGen24Service.Sensors, HttpTimeout());

        // The read that times out is the next one at the latest, and two more after it show two things: that the
        // sensor loop goes on, and that the round which timed out has come to its end - which is where it used to
        // dispose the semaphore of the config reads.
        var sensorReads = inverter.Reads.Count(read => read == FakeGen24Service.Sensors);
        await Expect(inverter.WaitForAsync(FakeGen24Service.Sensors, sensorReads + 3, timeout.Token), "the sensors were not read again after the timeout", timeout.Token);

        var configReads = inverter.Reads.Count(read => read == FakeGen24Service.Config);
        collector.ReadConfigNow(id);

        await Expect(inverter.WaitForAsync(FakeGen24Service.Config, configReads + 1, timeout.Token), "the config was not read when it was asked for after the timeout", timeout.Token);
    }
}
