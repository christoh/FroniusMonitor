using System.Net;
using De.Hochstaetter.Fronius.Models.Gen24;
using De.Hochstaetter.Fronius.Models.Gen24.Commands;
using De.Hochstaetter.Fronius.Models.Settings;

namespace De.Hochstaetter.HomeAutomationServerTests.UnitTests.Fakes;

/// <summary>
/// An inverter for <c>Gen24DataCollector</c>: it answers the reads the collector makes on its own and writes each of
/// them down, and a test can have the next read of one kind fail the way it wants.
/// </summary>
/// <remarks>
/// <para>
/// Every read gives up its thread before it answers, as a read over HTTP does. That is not decoration: the collector
/// starts the next round of a loop from inside the one before it, and with answers that come back at once that next
/// round runs to its end before the first has finished - an order no inverter ever produces, and one in which a
/// fault in how the rounds hand over to each other does not show.
/// </para>
/// <para>
/// What the collector does not ask for on its own - events, commands, the inverter's texts - is not supported. What
/// is written to it is kept in <see cref="Writes"/> and changes nothing: a test that wants the inverter to hold
/// something says so in <see cref="Configuration"/>.
/// </para>
/// </remarks>
internal sealed class FakeGen24Service : IGen24Service
{
    /// <summary>What the log of <see cref="Reads"/> calls a read of the sensors.</summary>
    public const string Sensors = "sensors";

    /// <summary>The last of the three requests a read of the configuration makes.</summary>
    public const string Config = "api/config/";

    private readonly Lock gate = new();
    private readonly List<string> reads = [];
    private readonly List<(string Path, JsonNode Token)> writes = [];
    private readonly Dictionary<string, Queue<Exception>> failures = [];

    public WebConnection? Connection { get; set; }

    /// <summary>Every read so far, in the order they were made: the request, or <see cref="Sensors"/>.</summary>
    public IReadOnlyList<string> Reads
    {
        get
        {
            lock (gate)
            {
                return [.. reads];
            }
        }
    }

    /// <summary>
    /// What a read is answered with. The serial number is enough for the collector, because that is what gives the
    /// inverter its id.
    /// </summary>
    public JsonObject Configuration { get; set; } = new() { ["serialNumber"] = "12345678" };

    /// <summary>Everything that was written, in the order it came.</summary>
    public IReadOnlyList<(string Path, JsonNode Token)> Writes
    {
        get
        {
            lock (gate)
            {
                return [.. writes];
            }
        }
    }

    /// <summary>Has the next read of <paramref name="read"/> fail with <paramref name="exception"/>, once.</summary>
    public void FailNext(string read, Exception exception)
    {
        lock (gate)
        {
            if (!failures.TryGetValue(read, out var queue))
            {
                failures[read] = queue = new Queue<Exception>();
            }

            queue.Enqueue(exception);
        }
    }

    /// <summary>
    /// Waits until <paramref name="read"/> has been made <paramref name="times"/> times. A read that never comes
    /// ends the wait with the token, so the test fails on a timeout rather than on a guess at how long is enough.
    /// </summary>
    public async Task WaitForAsync(string read, int times, CancellationToken token)
    {
        while (Reads.Count(made => made == read) < times)
        {
            await Task.Delay(TimeSpan.FromMilliseconds(5), token).ConfigureAwait(false);
        }
    }

    public async Task<Gen24Sensors> GetFroniusData(Gen24Components components, CancellationToken token = default)
    {
        await AnswerAsync(Sensors, token).ConfigureAwait(false);
        return new Gen24Sensors();
    }

    public async ValueTask<(JsonNode Token, HttpStatusCode StatusCode)> GetFroniusJsonResponse(string request, JsonNode? jToken = null, IEnumerable<HttpStatusCode>? allowedStatusCodes = null, CancellationToken token = default)
    {
        if (jToken is not null)
        {
            lock (gate)
            {
                writes.Add((request, jToken.DeepClone()));
            }

            return (new JsonObject(), HttpStatusCode.OK);
        }

        await AnswerAsync(request, token).ConfigureAwait(false);
        return (Configuration.DeepClone(), HttpStatusCode.OK);
    }

    public async ValueTask<Gen24StandByStatus?> GetInverterStandByStatus(CancellationToken token = default)
    {
        await AnswerAsync("standby", token).ConfigureAwait(false);
        return null;
    }

    public async Task<Gen24SystemPreservation?> GetSystemPreservation(CancellationToken token = default)
    {
        await AnswerAsync("preservation", token).ConfigureAwait(false);
        return null;
    }

    public ValueTask<T?> SendFroniusCommand<T>(string request, JsonNode? jToken = null, CancellationToken token = default) where T : Gen24NoResultCommand, new() => throw new NotSupportedException();

    public ValueTask<IOrderedEnumerable<Gen24Event>> GetFroniusEvents(CancellationToken token = default) => throw new NotSupportedException();

    public ValueTask<T> ReadGen24Entity<T>(string request, CancellationToken token = default) where T : new() => throw new NotSupportedException();

    public ValueTask<(string JsonString, HttpStatusCode StatusCode)> GetFroniusStringResponse(string request, JsonNode? jToken = null, IEnumerable<HttpStatusCode>? allowedStatusCodes = null, CancellationToken token = default) => throw new NotSupportedException();

    public Task<string> GetConfigString(string path, CancellationToken token = default) => throw new NotSupportedException();

    public Task<string> GetUiString(string path, CancellationToken token = default) => throw new NotSupportedException();

    public Task<string> GetFroniusName<T>(T enumValue, CancellationToken token = default) where T : Enum => throw new NotSupportedException();

    public Task<string> GetChannelString(string category, CancellationToken token = default) => throw new NotSupportedException();

    public Task<string> GetEventDescription(string code, CancellationToken token = default) => throw new NotSupportedException();

    public ValueTask RequestInverterStandBy(bool isStandBy, CancellationToken token = default) => throw new NotSupportedException();

    public Task<IReadOnlyDictionary<Guid, Gen24ConnectedInverter>> GetConnectedDevices(bool doScan) => throw new NotSupportedException();

    /// <summary>Writes the read down, gives up the thread, and then fails if the test asked for that.</summary>
    private async Task AnswerAsync(string read, CancellationToken token)
    {
        Exception? failure = null;

        lock (gate)
        {
            reads.Add(read);

            if (failures.TryGetValue(read, out var queue) && queue.Count > 0)
            {
                failure = queue.Dequeue();
            }
        }

        await Task.Yield();
        token.ThrowIfCancellationRequested();

        if (failure is not null)
        {
            throw failure;
        }
    }
}
