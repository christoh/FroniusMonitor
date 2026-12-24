using De.Hochstaetter.Fronius.Models.Gen24.Settings;

namespace De.Hochstaetter.HomeAutomationServerTests.UnitTests;

/// <summary>
/// The rules and the switch an inverter keeps together at <c>api/config/timeofuse</c>: what is read, and what is
/// sent for which change.
/// </summary>
/// <remarks>
/// The inverter's own web interface sends the rules and the switch together whichever of the two was changed. What
/// the inverter does with only one of them is not known, so nothing here may ever send one without the other.
/// </remarks>
public class Gen24TimeOfUseSettingsTests
{
    private const string Rule =
        """
        {
          "Active": true,
          "Power": 5000,
          "ScheduleType": "CHARGE_MAX",
          "TimeTable": { "Start": "01:30", "End": "05:45" },
          "Weekdays": { "Mon": true, "Tue": true, "Wed": true, "Thu": true, "Fri": true, "Sat": false, "Sun": false }
        }
        """;

    /// <summary>What an inverter answers that holds one rule. Null for a firmware that does not know the switch.</summary>
    private static JsonNode Reported(bool? softTimeOfUse)
    {
        var token = JsonNode.Parse($$"""{ "timeofuse": [ {{Rule}} ] }""")!;

        if (softTimeOfUse is { } isOn)
        {
            token["softTimeOfUse"] = isOn;
        }

        return token;
    }

    private static Gen24TimeOfUseSettings Inverter(bool? softTimeOfUse) => Gen24TimeOfUseSettings.Parse(Reported(softTimeOfUse));

    private static Gen24TimeOfUseSettings Wanted(bool? allowChargingDuringDerating, int power = 5000)
    {
        var rules = Inverter(null).Rules;
        rules.Single().Power = power;
        return new Gen24TimeOfUseSettings { Rules = rules, AllowChargingDuringDerating = allowChargingDuringDerating };
    }

    private static void AssertSent(JsonObject token, int power, bool? softTimeOfUse)
    {
        Assert.Equal(power, token["timeofuse"]!.AsArray().Single()!["Power"]!.GetValue<int>());
        Assert.Equal(softTimeOfUse, token["softTimeOfUse"]?.GetValue<bool>());
        Assert.Equal(softTimeOfUse.HasValue, token.ContainsKey("softTimeOfUse"));
    }

    [Theory]
    [InlineData(null)] // firmware older than 1.43.7-1
    [InlineData(false)]
    [InlineData(true)]
    public void The_switch_is_read_beside_the_rules(bool? softTimeOfUse)
    {
        var settings = Inverter(softTimeOfUse);

        Assert.Equal(softTimeOfUse, settings.AllowChargingDuringDerating);
        Assert.Equal(5000, settings.Rules.Single().Power);
    }

    [Fact]
    public void An_inverter_without_time_of_use_settings_has_neither()
    {
        var settings = Gen24TimeOfUseSettings.Parse(null);

        Assert.Empty(settings.Rules);
        Assert.Null(settings.AllowChargingDuringDerating);
    }

    [Theory]
    [InlineData(null, null)]
    [InlineData(null, true)] // nobody asked for a change
    [InlineData(true, true)]
    [InlineData(false, false)]
    [InlineData(true, null)] // asked of an inverter that does not know the switch
    public void Nothing_is_sent_where_nothing_would_change(bool? wanted, bool? held)
    {
        Assert.False(Wanted(wanted).GetToken(Inverter(held)).HasValues());
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void The_switch_takes_the_rules_along(bool wanted, bool held)
    {
        AssertSent(Wanted(wanted).GetToken(Inverter(held)), 5000, wanted);
    }

    [Theory]
    [InlineData(null, true, true)] // nobody asked for a change, so the inverter keeps what it has
    [InlineData(null, false, false)]
    [InlineData(false, true, false)]
    [InlineData(null, null, null)] // an inverter that does not report the switch is never sent it
    [InlineData(true, null, null)]
    public void The_rules_take_the_switch_along(bool? wanted, bool? held, bool? sent)
    {
        AssertSent(Wanted(wanted, 3000).GetToken(Inverter(held)), 3000, sent);
    }

    [Fact]
    public void Deleting_the_last_rule_sends_an_empty_list()
    {
        var token = new Gen24TimeOfUseSettings().GetToken(Inverter(true));

        // An empty list is a change like any other and must not be taken for "nothing to send".
        Assert.True(token.HasValues());
        Assert.Empty(token["timeofuse"]!.AsArray());
        Assert.True(token["softTimeOfUse"]!.GetValue<bool>());
    }
}
