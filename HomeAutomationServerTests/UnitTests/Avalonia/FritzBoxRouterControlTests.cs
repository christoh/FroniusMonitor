using System.Collections.ObjectModel;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.VisualTree;
using De.Hochstaetter.Fronius.Models;
using De.Hochstaetter.HomeAutomationClient.Contracts;
using De.Hochstaetter.HomeAutomationClient.Controls;
using De.Hochstaetter.HomeAutomationClient.Models;
using De.Hochstaetter.HomeAutomationClient.Services;
using static De.Hochstaetter.HomeAutomationServerTests.UnitTests.Fakes.FritzBoxRouterFixtures;

namespace De.Hochstaetter.HomeAutomationServerTests.UnitTests;

/// <summary>
/// The dashboard card of a FRITZ!Box itself (<see cref="FritzBoxRouterControl"/>) and how the client keeps the box
/// (<see cref="UpdateService.OnFritzBoxRouterUpdate"/>): the name and the two public addresses, "---" for an address the
/// connection does not have, the frame of a box that stopped answering, and the place of a box among the cards.
/// </summary>
[Collection(AvaloniaCollection.Name)]
public sealed class FritzBoxRouterControlTests
{

    private static async Task<FritzBoxRouterControl> ShowAsync(FritzBoxRouter router)
    {
        HeadlessAvalonia.Reset();

        var control = new FritzBoxRouterControl
        {
            Width = 180,
            OuterRunning = Brushes.Green,
            OuterFault = Brushes.Red,
            Device = router,
        };

        new Window { Width = 400, Height = 400, Content = control }.Show();
        await HeadlessAvalonia.SettleAsync();
        return control;
    }

    /// <summary>What the card writes, line by line, with the break opportunities of an address taken out again.</summary>
    private static string[] Texts(FritzBoxRouterControl control) =>
        [.. control.GetVisualDescendants().OfType<TextBlock>().Select(t => (t.Text ?? string.Empty).Replace("\u200B", string.Empty, StringComparison.Ordinal))];

    private static IBrush? Frame(FritzBoxRouterControl control) => control.GetVisualDescendants().OfType<Border>().Single(b => b.Name == "BackgroundProvider").Background;

    [Fact]
    public Task The_card_shows_what_the_box_is_what_it_is_called_and_both_public_addresses() => HeadlessAvalonia.RunAsync(async () =>
    {
        var control = await ShowAsync(Router());

        Assert.Equal([Model, Name, "IPv4", Ipv4, "IPv6", Ipv6], Texts(control));
        Assert.Same(Brushes.Green, Frame(control));
    });

    [Fact]
    public Task An_address_the_connection_does_not_have_is_shown_as_dashes() => HeadlessAvalonia.RunAsync(async () =>
    {
        var control = await ShowAsync(Router(ipv4: null, ipv6: null));

        Assert.Equal([Model, Name, "IPv4", "---", "IPv6", "---"], Texts(control));
    });

    [Fact]
    public Task The_IPv6_address_wraps_between_two_of_its_groups_and_never_inside_one() => HeadlessAvalonia.RunAsync(async () =>
    {
        var control = await ShowAsync(Router());
        var breakOpportunity = ((char)0x200B).ToString();

        var ipv6 = control.GetVisualDescendants().OfType<TextBlock>().Single(t => t.Text?.StartsWith("2001", StringComparison.Ordinal) == true);
        var text = ipv6.Text!;
        var lines = ipv6.TextLayout.TextLines;

        Assert.Equal(TextWrapping.Wrap, ipv6.TextWrapping);
        Assert.Equal(Ipv6, text.Replace(breakOpportunity, string.Empty, StringComparison.Ordinal));
        Assert.True(lines.Count > 1, $"The address fits the card in {lines.Count} line, which says nothing about where it would wrap");

        // Every line but the last ends with a colon and the break opportunity after it.
        Assert.All(lines.Take(lines.Count - 1), line => Assert.Equal(":" + breakOpportunity, text.Substring(line.FirstTextSourceIndex + line.Length - 2, 2)));
    });
    [Fact]
    public Task A_box_that_stopped_answering_gets_the_fault_frame_and_one_that_answers_again_the_running_one() => HeadlessAvalonia.RunAsync(async () =>
    {
        var router = Router();
        var control = await ShowAsync(router);

        // What the client does with a box the server sends again.
        router.CopyFrom(Router(isPresent: false));
        await HeadlessAvalonia.SettleAsync();

        Assert.Same(Brushes.Red, Frame(control));

        router.CopyFrom(Router(ipv4: "198.51.100.1"));
        await HeadlessAvalonia.SettleAsync();

        Assert.Same(Brushes.Green, Frame(control));
        Assert.Contains("198.51.100.1", Texts(control));
    });

    [Fact]
    public void A_new_box_goes_in_before_the_first_outlet_and_a_known_one_takes_the_new_values_in_place()
    {
        var service = new UpdateService(null!, null!, NullLogger<UpdateService>.Instance);
        var toshiba = new KeyedDevice<string> { Key = "hvac", Device = "an air conditioner" };
        var outlet = new KeyedFritzBoxDevice { Key = "outlet", Device = new FritzBoxDevice { Ain = "08761 0000001" } };
        service.AllPowerConsumers = new ObservableCollection<IKeyedDevice> { toshiba, outlet };

        var first = Router();
        service.OnFritzBoxRouterUpdate("box", first);

        Assert.Equal<object>([toshiba, service.AllPowerConsumers[1], outlet], service.AllPowerConsumers);
        var keyed = Assert.IsType<KeyedFritzBoxRouter>(service.AllPowerConsumers[1]);
        Assert.Equal("box", keyed.Key);
        Assert.Same(first, keyed.Device);

        service.OnFritzBoxRouterUpdate("box", Router(ipv4: null));

        Assert.Equal(3, service.AllPowerConsumers.Count);
        Assert.Same(first, keyed.Device);
        Assert.Null(first.PublicIpv4Address);
    }

    [Fact]
    public void A_box_comes_last_where_there_is_no_outlet()
    {
        var service = new UpdateService(null!, null!, NullLogger<UpdateService>.Instance);
        var toshiba = new KeyedDevice<string> { Key = "hvac", Device = "an air conditioner" };
        service.AllPowerConsumers = new ObservableCollection<IKeyedDevice> { toshiba };

        service.OnFritzBoxRouterUpdate("box", Router());

        Assert.Same(toshiba, service.AllPowerConsumers[0]);
        Assert.IsType<KeyedFritzBoxRouter>(service.AllPowerConsumers[1]);
    }
}
