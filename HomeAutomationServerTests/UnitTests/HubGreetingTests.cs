using De.Hochstaetter.Fronius.Models;
using De.Hochstaetter.Fronius.Models.Gen24;
using De.Hochstaetter.HomeAutomationServer.Services;
using De.Hochstaetter.HomeAutomationServerTests.UnitTests.Fakes;

namespace De.Hochstaetter.HomeAutomationServerTests.UnitTests;

/// <summary>
/// What a new connection is greeted with when the devices change while the greeting is under way.
/// </summary>
/// <remarks>
/// <para>
/// <c>HomeAutomationHub.OnConnectedAsync</c> sends the devices one after the other and gives up its thread at every
/// send, and the collectors go on publishing meanwhile. Read from the dictionary they write to, the greeting broke
/// when a device was added in between - <c>Collection was modified</c> - and SignalR closes a connection whose
/// <c>OnConnectedAsync</c> has thrown, telling the client not to try again.
/// </para>
/// <para>
/// A list that does not change takes that away, and on its own it brings a fault of its own: a device replaced or
/// withdrawn during the greeting would be greeted as it was when the greeting began, after the push that carried the
/// newer state. For the devices that are pushed only when they change, the older state would then stay on the client
/// until the next change. So the greeting takes the ids of one list and each device as it is when its turn comes.
/// </para>
/// <para>
/// Against the real hub, with a client that changes the registry when the first device reaches it: nothing else puts
/// a change exactly between two sends. Over a real connection, as in <c>HubGuestVisibilityTests</c>, it would be a
/// matter of luck. The connection has no user, which makes it a guest's, and a guest is greeted with the inverters -
/// so inverters are what these tests publish.
/// </para>
/// </remarks>
public sealed class HubGreetingTests
{
    private readonly IDataControlService control = new DataControlService(NullLogger<DataControlService>.Instance);
    private readonly RecordingHubCallerClients clients = new();
    private readonly List<(string Id, object? Device)> greeted = [];

    private static ManagedDevice Inverter() => new(new Gen24System(), null, typeof(IGen24Service));

    /// <summary>Greets a connection, and has <paramref name="afterTheFirstDevice"/> happen when its first device has arrived.</summary>
    private async Task GreetAsync(Action afterTheFirstDevice)
    {
        clients.Sending = (_, _, arguments) =>
        {
            greeted.Add(((string)arguments[0]!, arguments[1]));

            if (greeted.Count == 1)
            {
                afterTheFirstDevice();
            }
        };

        using var hub = new HomeAutomationHub(control, new NoWattPilots(), new FakeToshibaHvacService(), NullLogger<HomeAutomationHub>.Instance)
        {
            Clients = clients,
            Context = new FakeHubCallerContext("connection"),
        };

        await hub.OnConnectedAsync();
    }

    [Fact]
    public async Task A_device_published_while_the_greeting_is_under_way_does_not_break_it()
    {
        control.AddOrUpdate("first", Inverter());
        control.AddOrUpdate("second", Inverter());

        await GreetAsync(() => control.AddOrUpdate("third", Inverter()));

        // The third is not missing: it reaches the connection as a push of its own, which SignalRDispatcher sends to
        // every connection SignalR knows - and it knows this one before the hub is told of it.
        Assert.Equal(["first", "second"], greeted.Select(device => device.Id));
    }

    [Fact]
    public async Task A_device_replaced_while_the_greeting_is_under_way_is_greeted_as_it_is_now()
    {
        var replacement = Inverter();
        control.AddOrUpdate("first", Inverter());
        control.AddOrUpdate("second", Inverter());

        await GreetAsync(() => control.AddOrUpdate("second", replacement));

        Assert.Same(replacement.Device, greeted.Single(device => device.Id == "second").Device);
    }

    [Fact]
    public async Task A_device_withdrawn_while_the_greeting_is_under_way_is_left_out()
    {
        control.AddOrUpdate("first", Inverter());
        control.AddOrUpdate("second", Inverter());

        await GreetAsync(() => control.Remove("second"));

        Assert.Equal(["first"], greeted.Select(device => device.Id));
    }
}
