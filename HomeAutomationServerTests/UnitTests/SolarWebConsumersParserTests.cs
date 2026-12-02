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
        {"deviceId":"{{WallboxId}}","dataSourceId":"wattpilot_00000000","displayName":"Garage wallbox","isAdditionalAcSource":false,"isActiveDevice":true,"meterLocation":"none","isMeterOrConsumerDevice":true,"isVisible":true},
        {"deviceId":"{{GridMeterId}}","dataSourceId":"pilot-0.0e-000000000000000000_0000000000","displayName":"Energiezähler (Einspeisepunkt)","isAdditionalAcSource":false,"isActiveDevice":true,"meterLocation":"grid","isMeterOrConsumerDevice":true,"isVisible":true},
        {"deviceId":"{{FridgeId}}","dataSourceId":"pilot-0.0e-000000000000000000_0000000000","displayName":"Energiezähler (Fridge)","isAdditionalAcSource":false,"isActiveDevice":true,"meterLocation":"sub","isMeterOrConsumerDevice":true,"isVisible":true},
        {"deviceId":"{{WasherId}}","dataSourceId":"pilot-0.0e-000000000000000000_0000000000","displayName":"Energiezähler (Washing machine)","isAdditionalAcSource":false,"isActiveDevice":true,"meterLocation":"sub","isMeterOrConsumerDevice":true,"isVisible":true}]
        """;

    /// <summary>interval=month without <c>devices=</c>: Solar.web has no series then, but lists the devices.</summary>
    internal const string MonthWithoutDevices = $$$"""
        {"isPremiumFeature":true,"navOptions":{"canDrillDown":true,"canMoveBackward":true,"canMoveForward":true},"settings":{},"specialView":"error","title":"November 2026","deviceChannels":{"channels":[],{{{Devices}}}},"showBattInfo":false}
        """;

    /// <summary>interval=month with every consumer's <c>devices=</c> and both channels; the washing machine had nothing that month and has no series.</summary>
    internal const string Month = $$$"""
        {"isPremiumFeature":true,"navOptions":{"canDrillDown":true,"canMoveBackward":true,"canMoveForward":true},"settings":{"series":[
        {"type":"column","name":"Energie Wattpilot | Garage wallbox","stacking":"normal","data":[[1794182400000,-3.63],[1795910400000,-18.12]],"index":0,"color":"#70AFCD","fillOpacity":0,"yAxis":"kWh","id":"237_aB12cD34eF56gH78iJ0Kl","threshold":0,"tooltip":{"valueSuffix":"kWh","valueDecimals":2},"dashStyle":"solid"},
        {"type":"column","name":"Verbrauch | Energiezähler (Fridge)","stacking":"normal","data":[[1794182400000,-0.72],[1795219200000,-0.98],[1795910400000,-1.36]],"index":0,"color":"#6CBE58","fillOpacity":0,"yAxis":"kWh","id":"99_Zz9Yy8Xx7Ww6Vv5_Uu_Tt","threshold":0,"tooltip":{"valueSuffix":"kWh","valueDecimals":2},"dashStyle":"solid"}],
        "sumValue":"-24,81 kWh","yAxis":[{"title":{"text":"Energie [kWh]"},"id":"kWh"}],"xAxis":{"type":"datetime"}},"specialView":"","title":"November 2026",
        "deviceChannels":{"channels":[{"value":"subenergyload","text":"Verbrauch"},{"value":"wattpilotenergy","text":"Energie Wattpilot"}],{{{Devices}}}},"showBattInfo":false,"sumValue":"-24,81 kWh"}
        """;

    [Fact]
    public void The_consumers_are_the_meters_and_consumer_devices_that_are_not_at_the_grid()
    {
        // Neither the inverter nor the grid meter: the one has no consumption, the other would add a computed series.
        Assert.Equal([WallboxId, FridgeId, WasherId], SolarWebConsumersParser.ConsumerDeviceIds(MonthWithoutDevices));
        Assert.Equal([WallboxId, FridgeId, WasherId], SolarWebConsumersParser.ConsumerDeviceIds(Month));
        Assert.Empty(SolarWebConsumersParser.ConsumerDeviceIds("""{"settings":{},"specialView":"error"}"""));
        Assert.Empty(SolarWebConsumersParser.ConsumerDeviceIds("""{"deviceChannels":{"channels":[],"devices":[]}}"""));
    }

    [Fact]
    public void A_month_is_normalised_to_positive_columns_named_and_keyed_by_the_device()
    {
        var chart = SolarWebConsumersParser.Parse(Month, PvSystemId, SolarWebInterval.Month, new DateOnly(2026, 11, 1), fetched);

        Assert.Equal(PvSystemId, chart.PvSystemId);
        Assert.Equal(SolarWebInterval.Month, chart.Interval);
        Assert.Equal(SolarWebView.Consumers, chart.View);
        Assert.Equal(new DateOnly(2026, 11, 1), chart.Period);
        Assert.Equal(fetched, chart.FetchedUtc);
        Assert.Equal("November 2026", chart.Title);

        // Solar.web flags every analysis answer as Premium; that is no lock here. The sum is the consumption, positive.
        Assert.False(chart.IsPremiumFeature);
        Assert.Equal("24,81 kWh", chart.SumValue);

        // The id is the device part after the first underscore, which is the same in every interval; the name is the
        // device's, without the channel and without the Energiezähler wrapper.
        Assert.Equal(["aB12cD34eF56gH78iJ0Kl", "Zz9Yy8Xx7Ww6Vv5_Uu_Tt"], chart.Series.Select(s => s.Id));
        Assert.Equal(["Garage wallbox", "Fridge"], chart.Series.Select(s => s.Name));
        Assert.All(chart.Series, s => Assert.Equal("kWh", s.Unit));
        Assert.All(chart.Series, s => Assert.Equal("column", s.ChartType));
        Assert.All(chart.Series, s => Assert.Null(s.Color));
        Assert.All(chart.Series, s => Assert.Null(s.Index));

        var fridge = chart.Series[1];
        Assert.Equal([0.72, 0.98, 1.36], fridge.Points.Select(p => p.Value));
        Assert.Equal(new DateTime(2026, 11, 9, 0, 0, 0, DateTimeKind.Utc), fridge.Points[0].TimeUtc);
        Assert.Equal([3.63, 18.12], chart.Series[0].Points.Select(p => p.Value));
    }

    [Fact]
    public void The_unit_is_kept_as_sent_a_zero_stays_a_zero_and_the_answer_without_devices_has_no_series()
    {
        const string wh = """
            {"isPremiumFeature":true,"settings":{"series":[{"type":"column","name":"Verbrauch | Energiezähler (Fridge)","data":[[1794182400000,0.0],[1795219200000,-980.0],[1795910400000,null]],"yAxis":"Wh","id":"161_Zz9Yy8Xx7Ww6Vv5_Uu_Tt"}],"sumValue":"-980,00 Wh"},"title":"GESAMT","sumValue":"-980,00 Wh"}
            """;

        var chart = SolarWebConsumersParser.Parse(wh, PvSystemId, SolarWebInterval.All, DateOnly.MinValue, fetched);
        var series = Assert.Single(chart.Series);
        Assert.Equal("Wh", series.Unit);
        Assert.Equal("Zz9Yy8Xx7Ww6Vv5_Uu_Tt", series.Id);
        Assert.Equal("980,00 Wh", chart.SumValue);
        Assert.True(double.IsPositive(series.Points[0].Value!.Value) && series.Points[0].Value == 0);
        Assert.Equal(980, series.Points[1].Value);
        Assert.Null(series.Points[2].Value);

        var empty = SolarWebConsumersParser.Parse(MonthWithoutDevices, PvSystemId, SolarWebInterval.Month, new DateOnly(2026, 11, 1), fetched);
        Assert.Empty(empty.Series);
        Assert.False(empty.IsPremiumFeature);
        Assert.Equal(string.Empty, empty.SumValue);
    }

    [Theory]
    [InlineData("Verbrauch | Energiezähler (Kühlschrank Küche)", "Kühlschrank Küche")]
    [InlineData("Energie Wattpilot | Garage wallbox", "Garage wallbox")]
    [InlineData("Consumption | Energy meter (Fridge)", "Energy meter (Fridge)")]
    [InlineData("Consumption | Meter (Fridge)", "Fridge")]
    [InlineData("Verbrauch | Energiezähler (Fridge) extra", "Energiezähler (Fridge) extra")]
    [InlineData("Energiezähler (Fridge)", "Fridge")]
    [InlineData("Garage wallbox", "Garage wallbox")]
    public void The_name_is_the_device_and_a_wrapper_that_is_the_whole_name_is_reduced_to_its_inner_text(string seriesName, string expected)
    {
        Assert.Equal(expected, SolarWebConsumersParser.DeviceName(seriesName));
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
