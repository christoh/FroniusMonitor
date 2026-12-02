using De.Hochstaetter.HomeAutomationServer.Services.SolarWeb;

namespace De.Hochstaetter.HomeAutomationServerTests.UnitTests;

/// <summary>
/// Solar.web's <c>GetAnalysisChart</c> answers for the consumers, shaped like what the live service sent for
/// November 2026 on 2026-12-02 and anonymised (ids, device and system names are made up): the device list the
/// consumer ids come from, and the normalisation of the series.
/// </summary>
public sealed class SolarWebConsumersParserTests
{
    private const string PvSystemId = "318e321a-883b-4a82-868a-0fdc784476ad";

    internal const string InverterId = "5d0c7a2e-1f3b-4c8d-9e6a-2b7f4c1d8e90";
    internal const string WallboxId = "a1b2c3d4-e5f6-4a7b-8c9d-0e1f2a3b4c5d";
    internal const string GridMeterId = "0f9e8d7c-6b5a-4f3e-8d2c-1b0a9f8e7d6c";
    internal const string FridgeId = "c0ffee00-1234-4abc-9def-0123456789ab";
    internal const string WasherId = "deadbeef-4321-4cba-8fed-ba9876543210";

    private static readonly DateTime fetched = new(2026, 12, 2, 10, 0, 0, DateTimeKind.Utc);

    /// <summary>The devices as <c>deviceChannels.devices[]</c> lists them: an inverter, the Wattpilot, the grid meter and two sub-meters.</summary>
    private const string Devices = $$"""
        "devices":[
        {"deviceId":"{{InverterId}}","dataSourceId":"pilot-0.0e-000000000000000000_0000000000","displayName":"Example inverter Block 1","isAdditionalAcSource":false,"isActiveDevice":true,"meterLocation":"none","isMeterOrConsumerDevice":false,"isVisible":true},
        {"deviceId":"{{WallboxId}}","dataSourceId":"wattpilot_00000000","displayName":"Wallbox (Garage)","isAdditionalAcSource":false,"isActiveDevice":true,"meterLocation":"none","isMeterOrConsumerDevice":true,"isVisible":true},
        {"deviceId":"{{GridMeterId}}","dataSourceId":"pilot-0.0e-000000000000000000_0000000000","displayName":"Energiezähler (Einspeisepunkt)","isAdditionalAcSource":false,"isActiveDevice":true,"meterLocation":"grid","isMeterOrConsumerDevice":true,"isVisible":true},
        {"deviceId":"{{FridgeId}}","dataSourceId":"pilot-0.0e-000000000000000000_0000000000","displayName":"Energiezähler (Fridge)","isAdditionalAcSource":false,"isActiveDevice":true,"meterLocation":"sub","isMeterOrConsumerDevice":true,"isVisible":true},
        {"deviceId":"{{WasherId}}","dataSourceId":"pilot-0.0e-000000000000000000_0000000000","displayName":"Energiezähler (Washing machine)","isAdditionalAcSource":false,"isActiveDevice":true,"meterLocation":"sub","isMeterOrConsumerDevice":true,"isVisible":true}]
        """;

    /// <summary>interval=month without <c>devices=</c>: Solar.web has no series then, but lists the devices.</summary>
    internal const string MonthWithoutDevices = $$$"""
        {"isPremiumFeature":true,"navOptions":{"canDrillDown":true,"canMoveBackward":true,"canMoveForward":true},"settings":{},"specialView":"error","title":"November 2026","deviceChannels":{"channels":[],{{{Devices}}}},"showBattInfo":false}
        """;

    /// <summary>
    /// interval=month with every consumer's <c>devices=</c> and both channels; the washing machine had nothing that
    /// month and has no series. The Wattpilot's name looks like a sub-meter's wrapper and is its own name all the same.
    /// </summary>
    internal const string Month = $$$"""
        {"isPremiumFeature":true,"navOptions":{"canDrillDown":true,"canMoveBackward":true,"canMoveForward":true},"settings":{"series":[
        {"type":"column","name":"Energie Wattpilot | Wallbox (Garage)","stacking":"normal","data":[[1794182400000,-3.63],[1795910400000,-18.12]],"index":0,"color":"#70AFCD","fillOpacity":0,"yAxis":"kWh","id":"237_aB12cD34eF56gH78iJ0Kl","threshold":0,"tooltip":{"valueSuffix":"kWh","valueDecimals":2},"dashStyle":"solid"},
        {"type":"column","name":"Verbrauch | Energiezähler (Fridge)","stacking":"normal","data":[[1794182400000,-0.72],[1795219200000,-0.98],[1795910400000,-1.36]],"index":0,"color":"#6CBE58","fillOpacity":0,"yAxis":"kWh","id":"99_Zz9Yy8Xx7Ww6Vv5_Uu_Tt","threshold":0,"tooltip":{"valueSuffix":"kWh","valueDecimals":2},"dashStyle":"solid"}],
        "sumValue":"-24,81 kWh","yAxis":[{"title":{"text":"Energie [kWh]"},"id":"kWh"}],"xAxis":{"type":"datetime"}},"specialView":"","title":"November 2026",
        "deviceChannels":{"channels":[{"value":"subenergyload","text":"Verbrauch"},{"value":"wattpilotenergy","text":"Energie Wattpilot"}],{{{Devices}}}},"showBattInfo":false,"sumValue":"-24,81 kWh"}
        """;

    /// <summary>The devices of <see cref="Month"/> as the client keeps them from the listing.</summary>
    internal static IReadOnlyList<SolarWebConsumerDevice> MonthDevices => SolarWebConsumersParser.ConsumerDevices(MonthWithoutDevices);

    [Fact]
    public void The_consumers_are_the_meters_and_consumer_devices_that_are_not_at_the_grid()
    {
        // Neither the inverter nor the grid meter: the one has no consumption, the other would add a computed series.
        Assert.Equal([WallboxId, FridgeId, WasherId], SolarWebConsumersParser.ConsumerDevices(MonthWithoutDevices).Select(d => d.Id));
        Assert.Equal([WallboxId, FridgeId, WasherId], SolarWebConsumersParser.ConsumerDevices(Month).Select(d => d.Id));
        Assert.Equal(["Wallbox (Garage)", "Energiezähler (Fridge)", "Energiezähler (Washing machine)"], MonthDevices.Select(d => d.DisplayName));
        Assert.Equal(["none", "sub", "sub"], MonthDevices.Select(d => d.MeterLocation));
        Assert.Empty(SolarWebConsumersParser.ConsumerDevices("""{"settings":{},"specialView":"error"}"""));
        Assert.Empty(SolarWebConsumersParser.ConsumerDevices("""{"deviceChannels":{"channels":[],"devices":[]}}"""));
    }

    [Fact]
    public void A_month_is_normalised_to_positive_columns_keyed_by_the_device_guid_with_an_empty_series_for_a_device_without_data()
    {
        var chart = SolarWebConsumersParser.Parse(Month, PvSystemId, SolarWebInterval.Month, new DateOnly(2026, 11, 1), fetched, MonthDevices);

        Assert.Equal(PvSystemId, chart.PvSystemId);
        Assert.Equal(SolarWebInterval.Month, chart.Interval);
        Assert.Equal(SolarWebView.Consumers, chart.View);
        Assert.Equal(new DateOnly(2026, 11, 1), chart.Period);
        Assert.Equal(fetched, chart.FetchedUtc);
        Assert.Equal("November 2026", chart.Title);

        // Solar.web flags every analysis answer as Premium; that is no lock here. The sum is the consumption, positive.
        Assert.False(chart.IsPremiumFeature);
        Assert.Equal("24,81 kWh", chart.SumValue);

        // The id is the device's GUID, matched by the name; the name is the device's, a sub-meter's without the
        // Energiezähler wrapper, the Wattpilot's as it is. The washing machine, which Solar.web sent no series for,
        // has an empty one in the unit of the others, so the client sees every consumer.
        Assert.Equal([WallboxId, FridgeId, WasherId], chart.Series.Select(s => s.Id));
        Assert.Equal(["Wallbox (Garage)", "Fridge", "Washing machine"], chart.Series.Select(s => s.Name));
        Assert.All(chart.Series, s => Assert.Equal("kWh", s.Unit));
        Assert.All(chart.Series, s => Assert.Equal("column", s.ChartType));
        Assert.All(chart.Series, s => Assert.Null(s.Color));
        Assert.All(chart.Series, s => Assert.Null(s.Index));
        Assert.Empty(chart.Series[2].Points);

        var fridge = chart.Series[1];
        Assert.Equal([0.72, 0.98, 1.36], fridge.Points.Select(p => p.Value));
        Assert.Equal(new DateTime(2026, 11, 9, 0, 0, 0, DateTimeKind.Utc), fridge.Points[0].TimeUtc);
        Assert.Equal([3.63, 18.12], chart.Series[0].Points.Select(p => p.Value));
    }

    [Fact]
    public void The_unit_is_kept_as_sent_a_zero_stays_a_zero_and_a_series_of_no_listed_device_keeps_its_suffix()
    {
        const string wh = """
            {"isPremiumFeature":true,"settings":{"series":[{"type":"column","name":"Verbrauch | Energiezähler (Fridge)","data":[[1794182400000,0.0],[1795219200000,-980.0],[1795910400000,null]],"yAxis":"Wh","id":"161_Zz9Yy8Xx7Ww6Vv5_Uu_Tt"},
            {"type":"column","name":"Verbrauch | Energiezähler (Freezer)","data":[[1794182400000,-5.0]],"yAxis":"Wh","id":"161_Qq1Rr2Ss3"}],"sumValue":"-985,00 Wh"},"title":"GESAMT","sumValue":"-985,00 Wh"}
            """;

        SolarWebConsumerDevice[] fridgeOnly = [new(FridgeId, "Energiezähler (Fridge)", "sub")];
        var chart = SolarWebConsumersParser.Parse(wh, PvSystemId, SolarWebInterval.All, DateOnly.MinValue, fetched, fridgeOnly);
        Assert.Equal(2, chart.Series.Count);
        var series = chart.Series[0];
        Assert.Equal("Wh", series.Unit);
        Assert.Equal(FridgeId, series.Id);
        Assert.Equal("985,00 Wh", chart.SumValue);
        Assert.True(double.IsPositive(series.Points[0].Value!.Value) && series.Points[0].Value == 0);
        Assert.Equal(980, series.Points[1].Value);
        Assert.Null(series.Points[2].Value);

        // Not one of the devices asked for: the old id, the part after the channel, and the name as Solar.web wrote it.
        Assert.Equal("Qq1Rr2Ss3", chart.Series[1].Id);
        Assert.Equal("Energiezähler (Freezer)", chart.Series[1].Name);
    }

    [Fact]
    public void An_error_to_a_request_with_devices_is_a_failure_and_the_listing_without_devices_has_no_series()
    {
        Assert.Throws<InvalidDataException>(() => SolarWebConsumersParser.Parse(MonthWithoutDevices, PvSystemId, SolarWebInterval.Month, new DateOnly(2026, 11, 1), fetched, MonthDevices));

        var empty = SolarWebConsumersParser.Parse(MonthWithoutDevices, PvSystemId, SolarWebInterval.Month, new DateOnly(2026, 11, 1), fetched, []);
        Assert.Empty(empty.Series);
        Assert.False(empty.IsPremiumFeature);
        Assert.Equal(string.Empty, empty.SumValue);
    }

    [Theory]
    [InlineData("Energiezähler (Kühlschrank Küche)", "sub", "Kühlschrank Küche")]
    [InlineData("Energy meter (Fridge)", "sub", "Energy meter (Fridge)")]
    [InlineData("Meter (Fridge)", "sub", "Fridge")]
    [InlineData("Energiezähler (Fridge) extra", "sub", "Energiezähler (Fridge) extra")]
    [InlineData("Tanke (Garage)", "none", "Tanke (Garage)")]
    [InlineData("The family car charger", "none", "The family car charger")]
    [InlineData(" Garage wallbox ", "none", "Garage wallbox")]
    public void Only_a_sub_meter_whose_name_is_a_one_word_wrapper_is_reduced_to_its_inner_text(string displayName, string meterLocation, string expected)
    {
        Assert.Equal(expected, SolarWebConsumersParser.DeviceName(displayName, meterLocation));
    }

    [Theory]
    [InlineData("Verbrauch | Energiezähler (Kühlschrank Küche)", "Energiezähler (Kühlschrank Küche)")]
    [InlineData("Energie Wattpilot | Garage wallbox", "Garage wallbox")]
    [InlineData("Garage wallbox", "Garage wallbox")]
    public void The_device_part_of_a_series_name_is_what_follows_the_channel(string seriesName, string expected)
    {
        Assert.Equal(expected, SolarWebConsumersParser.DevicePart(seriesName));
    }

    [Theory]
    [InlineData("99_92E6P1flk0O0puwV_bl_fA", "92E6P1flk0O0puwV_bl_fA")]
    [InlineData("237_92E6P1flk0O0puwV_bl_fA", "92E6P1flk0O0puwV_bl_fA")]
    [InlineData("NoPrefix", "NoPrefix")]
    public void The_id_is_the_part_after_the_first_underscore(string seriesId, string expected)
    {
        Assert.Equal(expected, SolarWebConsumersParser.DeviceId(seriesId));
    }
}
