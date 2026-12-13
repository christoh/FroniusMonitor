using System.Collections.Concurrent;
using De.Hochstaetter.Fronius.Models;
using De.Hochstaetter.Fronius.Models.Events;
using De.Hochstaetter.Fronius.Models.Gen24;
using De.Hochstaetter.HomeAutomationServer.Services;

namespace De.Hochstaetter.HomeAutomationServerTests.UnitTests;

/// <summary>
/// The registry every collector publishes its devices to, read by the hub, the controllers and other collectors
/// while the collectors go on writing.
/// </summary>
/// <remarks>
/// <para>
/// <see cref="IDataControlService.Entities"/> used to be the dictionary that is written to. A reader that enumerated
/// it met whatever a collector did meanwhile, and a device being added ended the enumeration with
/// <c>Collection was modified</c> - for the hub, in the middle of greeting a connection. It is a list that no longer
/// changes now, and these tests read it the way such a reader does: with a change between two of its devices.
/// </para>
/// <para>
/// Whether a device is new was also looked up before the lock that guards the write, so two publications of the same
/// new device could both find it missing. That is the one test here that takes its chances rather than arranging the
/// order: it cannot fail wrongly, only pass although the fault is there.
/// </para>
/// </remarks>
public sealed class DataControlServiceTests
{
    private readonly IDataControlService control = new DataControlService(NullLogger<DataControlService>.Instance);

    private static ManagedDevice Device() => new(new Gen24System(), null, typeof(IGen24Service));

    [Fact]
    public void A_device_added_while_the_list_is_read_does_not_disturb_the_reader()
    {
        control.AddOrUpdate("first", Device());
        control.AddOrUpdate("second", Device());
        var read = new List<string>();

        foreach (var entry in control.Entities)
        {
            read.Add(entry.Key);
            control.AddOrUpdate("third", Device());
        }

        Assert.Equal(["first", "second"], read);
        Assert.Equal(["first", "second", "third"], control.Entities.Keys);
    }

    [Fact]
    public void A_device_removed_while_the_list_is_read_stays_in_the_list_that_was_handed_out()
    {
        control.AddOrUpdate("first", Device());
        control.AddOrUpdate("second", Device());
        var read = new List<string>();

        foreach (var entry in control.Entities)
        {
            read.Add(entry.Key);
            control.Remove("second");
        }

        Assert.Equal(["first", "second"], read);
        Assert.Equal(["first"], control.Entities.Keys);
    }

    [Fact]
    public void Every_reader_gets_the_same_list_until_a_device_changes()
    {
        control.AddOrUpdate("first", Device());
        var handedOut = control.Entities;

        // No copy per reader: the hub and every controller read far more often than the devices change.
        Assert.Same(handedOut, control.Entities);

        control.AddOrUpdate("first", Device());
        var afterAChange = control.Entities;
        Assert.NotSame(handedOut, afterAChange);

        control.Remove("first");
        Assert.NotSame(afterAChange, control.Entities);
    }

    [Fact]
    public void A_list_that_was_handed_out_keeps_the_device_it_was_handed_out_with()
    {
        var before = Device();
        var after = Device();
        control.AddOrUpdate("inverter", before);
        var handedOut = control.Entities;

        control.AddOrUpdate("inverter", after);

        Assert.Same(before, handedOut["inverter"]);
        Assert.Same(after, control.Entities["inverter"]);
    }

    [Fact]
    public void The_devices_stay_in_the_order_in_which_they_were_first_published()
    {
        // Not alphabetical, and with one of them published again: the clients show the devices in this order.
        control.AddOrUpdate("zulu", Device());
        control.AddOrUpdate("alpha", Device());
        control.AddOrUpdate("mike", Device());
        control.AddOrUpdate("zulu", Device());

        Assert.Equal(["zulu", "alpha", "mike"], control.Entities.Keys);
    }

    [Fact]
    public void A_device_is_reported_as_added_once_as_changed_after_that_and_as_deleted_when_it_goes()
    {
        var reported = new List<(string Id, DeviceAction Action)>();
        control.DeviceUpdate += (_, update) => reported.Add((update.Id, update.DeviceAction));

        control.AddOrUpdate("inverter", Device());
        control.AddOrUpdate("inverter", Device());
        control.Remove("inverter");
        control.Remove("inverter");
        control.AddOrUpdate("inverter", Device());

        Assert.Equal
        (
            [("inverter", DeviceAction.Add), ("inverter", DeviceAction.Change), ("inverter", DeviceAction.Delete), ("inverter", DeviceAction.Add)],
            reported
        );
    }

    [Fact]
    public async Task Of_several_publications_of_the_same_new_device_at_once_exactly_one_reports_it_as_added()
    {
        const int publishers = 4;
        const int rounds = 200;
        var added = new ConcurrentDictionary<string, int>();

        control.DeviceUpdate += (_, update) =>
        {
            if (update.DeviceAction == DeviceAction.Add)
            {
                added.AddOrUpdate(update.Id, 1, (_, count) => count + 1);
            }
        };

        for (var round = 0; round < rounds; round++)
        {
            var id = $"device {round}";

            // All of them let go at the same moment, which is what brings them to the lookup together.
            using var start = new Barrier(publishers);

            await Task.WhenAll(Enumerable.Range(0, publishers).Select(_ => Task.Run(() =>
            {
                start.SignalAndWait(TestContext.Current.CancellationToken);
                control.AddOrUpdate(id, Device());
            }, TestContext.Current.CancellationToken)));
        }

        Assert.Equal(rounds, added.Count);
        Assert.All(added, device => Assert.Equal(1, device.Value));
    }
}
