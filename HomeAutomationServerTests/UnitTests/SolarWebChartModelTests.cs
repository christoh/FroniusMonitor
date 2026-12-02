using System.Globalization;
using Loc = De.Hochstaetter.Fronius.Localization.Resources;
using De.Hochstaetter.HomeAutomationClient.Models;

namespace De.Hochstaetter.HomeAutomationServerTests.UnitTests;

/// <summary>
/// What the client makes of a Solar.web chart: columns per day, month or year stacked in order with the missing
/// values filled, or areas and lines over a day with the state of charge on its own axis; Solar.web's colours where
/// it sent them, and the bubbles left out.
/// </summary>
public sealed class SolarWebChartModelTests
{
    private static readonly DateTime sep1 = new(2026, 9, 1, 0, 0, 0, DateTimeKind.Utc);

    /// <summary>
    /// The start of the day chart of 19 September as Solar.web sends it: local midnight, in UTC. Derived from the
    /// time zone the tests run in rather than written down, because the model cuts the chart to the local day - a
    /// fixed 22:00 UTC is midnight only in Central European Summer Time, and on a machine in UTC it put every point
    /// on the evening before, outside the chart.
    /// </summary>
    private static readonly DateTime sep19Midnight = new DateTime(2026, 9, 19, 0, 0, 0, DateTimeKind.Local).ToUniversalTime();

    [Fact]
    public void A_month_chart_is_categorical_with_one_column_per_day_stacked_in_series_order()
    {
        var chart = new SolarWebChart
        {
            Interval = SolarWebInterval.Month,
            Title = "September 2026",
            SumValue = "1.205,36 kWh",
            Series =
            [
                Series("FromGenToGrid", "column", "kWh", "#999999", (sep1, 57.89), (sep1.AddDays(1), 70.05)),
                Series("FromGenToBatt", "column", "kWh", "#93CF82", (sep1, 8.07)),
                Series("PvForecastTruncated", "column", "kWh", null, (sep1.AddDays(19), 32.69)),
                Series("BattOperatingState", "bubble", "%", "#3CAE2B", (sep1, 73.1)),
            ],
        };

        var model = SolarWebChartModel.Build(chart);

        Assert.True(model.IsCategorical);
        Assert.Equal("September 2026", model.Title);
        Assert.Equal("1.205,36 kWh", model.SumValue);
        Assert.Equal(["1", "2", "20"], model.CategoryLabels);
        Assert.Equal("kWh", model.LeftAxisUnit);
        Assert.False(model.HasRightAxis);

        // The bubbles are not drawn; the three columns stack by Solar.web's known indices - the battery (2) under the
        // grid (1) under the forecast (0) - and get a value for every category.
        Assert.Equal(["FromGenToBatt", "FromGenToGrid", "PvForecastTruncated"], model.Series.Select(s => s.Id));
        Assert.All(model.Series, s => Assert.Equal(SolarWebSeriesKind.StackedColumn, s.Kind));
        Assert.Equal([8.07, null, null], model.Series[0].Values);
        Assert.Equal([57.89, 70.05, null], model.Series[1].Values);
        Assert.Equal([null, null, 32.69], model.Series[2].Values);

        // The known ids have their colours whatever Solar.web sent: grey for the grid, and the forecast light blue
        // although it came with a yellow pattern.
        Assert.Equal(HaColor.FromArgb(255, 0x99, 0x99, 0x99), model.Series[1].Color);
        Assert.Equal(HaColor.FromArgb(255, 0x70, 0xAF, 0xCD), model.Series[2].Color);
        Assert.True(model.Series[2].IsForecast);
        Assert.False(model.Series[1].IsForecast);

        // The axis reaches over the highest stack: the second day's 70.05 stands alone and beats 57.89 + 8.07 on the first.
        Assert.Equal(70.05 * 1.05, model.LeftAxisMaximum, 6);
    }

    [Fact]
    public void The_series_stack_by_highcharts_index_descending_with_unindexed_ones_left_where_they_were()
    {
        var chart = new SolarWebChart
        {
            Interval = SolarWebInterval.Month,
            Series =
            [
                Indexed(Series("FromGenToBatt", "column", "kWh", null, (sep1, 1)), 2),
                Indexed(Series("FromGenToGrid", "column", "kWh", null, (sep1, 1)), 1),
                Indexed(Series("FromGenToConsumer", "column", "kWh", null, (sep1, 1)), 6),
                Indexed(Series("PvForecastTruncated", "column", "kWh", null, (sep1, 1)), 0),
            ],
        };

        // Direct consumption at the bottom, the forecast on top, as Solar.web draws it.
        Assert.Equal(["FromGenToConsumer", "FromGenToBatt", "FromGenToGrid", "PvForecastTruncated"], SolarWebChartModel.Build(chart).Series.Select(s => s.Id));

        // Without indices - a chart cached before they were kept - the known ids take the indices Solar.web gives them.
        chart.Series.ForEach(s => s.Index = null);
        Assert.Equal(["FromGenToConsumer", "FromGenToBatt", "FromGenToGrid", "PvForecastTruncated"], SolarWebChartModel.Build(chart).Series.Select(s => s.Id));

        // Unknown ids without an index stay where Solar.web listed them, below every known one.
        var unknown = new SolarWebChart { Interval = SolarWebInterval.Month, Series = [Series("B", "column", "kWh", null, (sep1, 1)), Series("A", "column", "kWh", null, (sep1, 1)), Indexed(Series("C", "column", "kWh", null, (sep1, 1)), 0)] };
        Assert.Equal(["C", "B", "A"], SolarWebChartModel.Build(unknown).Series.Select(s => s.Id));
    }

    [Fact]
    public void Year_and_overall_charts_label_their_columns_by_month_and_by_year()
    {
        var year = SolarWebChartModel.Build(new SolarWebChart { Interval = SolarWebInterval.Year, Series = [Series("FromGenToGrid", "column", "MWh", null, (new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc), 1), (new DateTime(2026, 9, 1, 0, 0, 0, DateTimeKind.Utc), 2))] });
        var all = SolarWebChartModel.Build(new SolarWebChart { Interval = SolarWebInterval.All, Series = [Series("FromGenToGrid", "column", "MWh", null, (new DateTime(2021, 1, 1, 0, 0, 0, DateTimeKind.Utc), 1), (new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc), 2))] });

        Assert.Equal([CultureInfo.CurrentCulture.DateTimeFormat.GetAbbreviatedMonthName(1), CultureInfo.CurrentCulture.DateTimeFormat.GetAbbreviatedMonthName(9)], year.CategoryLabels);
        Assert.Equal(["2021", "2026"], all.CategoryLabels);
        Assert.Equal("MWh", all.LeftAxisUnit);
    }

    [Fact]
    public void A_day_chart_runs_over_local_time_with_areas_stacked_lines_gapped_and_the_state_of_charge_on_the_right()
    {
        var midnight = sep19Midnight;

        var chart = new SolarWebChart
        {
            Interval = SolarWebInterval.Day,
            Period = new DateOnly(2026, 9, 19),
            Title = "19.09.2026",
            SumValue = "72,78 kWh",
            Series =
            [
                Series("FromGenToBatt", "areaspline", "W", "#93CF82", (midnight, 0), (midnight.AddMinutes(5), 100)),
                Series("FromGenToGrid", "areaspline", "W", "#999999", (midnight, 50), (midnight.AddMinutes(5), 200)),
                Series("ToConsumer", "spline", "W", "#3CAE2B", (midnight, 315), (midnight.AddMinutes(5), null), (midnight.AddMinutes(10), 178)),
                Series("StateOfCharge", "spline", "%", "#3CAE2B", (midnight, 79), (midnight.AddMinutes(10), 73)),
                // Tomorrow's forecast comes with today's chart; it is not seen and does not stretch the axis.
                Series("PvForecastTruncated", "areaspline", "W", null, (midnight.AddDays(1).AddHours(12), 99999)),
            ],
        };

        var model = SolarWebChartModel.Build(chart);

        Assert.False(model.IsCategorical);
        Assert.Equal("W", model.LeftAxisUnit);
        Assert.True(model.HasRightAxis);
        // Exactly the chart's day, in the client's local time, whatever Solar.web sent.
        Assert.Equal(new DateTime(2026, 9, 19, 0, 0, 0, DateTimeKind.Local), model.AxisStart);
        Assert.Equal(DateTimeKind.Local, model.AxisStart.Kind);
        Assert.Equal(new DateTime(2026, 9, 20, 0, 0, 0, DateTimeKind.Local), model.AxisEnd);
        Assert.True(model.Series.Single(s => s.Id == "PvForecastTruncated").IsForecast);

        var consumption = model.Series.Single(s => s.Id == "ToConsumer");
        Assert.Equal(SolarWebSeriesKind.StackedArea, model.Series.Single(s => s.Id == "FromGenToBatt").Kind);
        Assert.Equal(SolarWebSeriesKind.Line, consumption.Kind);
        Assert.False(consumption.OnRightAxis);
        Assert.True(model.Series.Single(s => s.Id == "StateOfCharge").OnRightAxis);

        // The missing value is a gap, not a zero.
        Assert.True(double.IsNaN(consumption.Points[1].Value));
        Assert.Equal(178, consumption.Points[2].Value);

        // The axis reaches over the highest of the stacked areas (100 + 200) and the lines (315): the line wins here.
        Assert.Equal(315 * 1.05, model.LeftAxisMaximum, 6);
    }

    [Fact]
    public void Known_series_keep_their_colours_unknown_ones_take_solar_webs_or_a_fallback_nobody_else_has()
    {
        var chart = new SolarWebChart
        {
            Interval = SolarWebInterval.Day,
            Series =
            [
                // Solar.web draws the consumption light blue; the developer wants it orange.
                Series("ToConsumer", "spline", "W", "#70AFCD", (sep1, 1)),
                Series("StateOfCharge", "spline", "%", "#3CAE2B", (sep1, 1)),
                Series("Unknown1", "spline", "W", "#123456", (sep1, 1)),
                Series("Unknown2", "spline", "W", null, (sep1, 1)),
                Series("Unknown3", "spline", "W", null, (sep1, 1)),
            ],
        };

        var model = SolarWebChartModel.Build(chart);

        Assert.Equal(HaColor.FromArgb(255, 0xFF, 0x8C, 0x00), model.Series[0].Color);
        Assert.Equal(HaColor.FromArgb(255, 0x3C, 0xAE, 0x2B), model.Series[1].Color);
        Assert.Equal(HaColor.FromArgb(255, 0x12, 0x34, 0x56), model.Series[2].Color);
        // The first fallback is Solar.web's yellow, the second its grey; neither is taken by the series above.
        Assert.Equal(HaColor.FromArgb(255, 0xF7, 0xC0, 0x02), model.Series[3].Color);
        Assert.Equal(HaColor.FromArgb(255, 0x99, 0x99, 0x99), model.Series[4].Color);
        Assert.Equal(5, model.Series.Select(s => s.Color).Distinct().Count());
    }

    [Fact]
    public void The_tooltip_of_a_column_lists_the_stack_from_the_top_with_the_total_and_the_self_consumption()
    {
        var sep8 = sep1.AddDays(7);

        var chart = new SolarWebChart
        {
            Interval = SolarWebInterval.Month,
            View = SolarWebView.Production,
            Title = "September 2026",
            Series =
            [
                Indexed(Series("FromGenToGrid", "column", "kWh", null, (sep1, 10), (sep8, 64.22)), 1),
                Indexed(Series("FromGenToBatt", "column", "kWh", null, (sep1, 5), (sep8, 2.80)), 2),
                Indexed(Series("FromGenToWattPilot", "column", "kWh", null, (sep1, 7), (sep8, 0)), 4),
                Indexed(Series("FromGenToConsumer", "column", "kWh", null, (sep1, 3), (sep8, 3.76)), 6),
            ],
        };

        var model = SolarWebChartModel.Build(chart);
        var tooltip = model.TooltipForCategory(1);

        Assert.NotNull(tooltip);
        Assert.Equal(new DateOnly(2026, 9, 8).ToString("d", CultureInfo.CurrentCulture), tooltip.Title);
        Assert.Equal(1, tooltip.Category);
        Assert.Null(tooltip.Time);

        // Top of the stack first, and a series with nothing in the column - the Wattpilot's zero - is left out.
        Assert.Equal(["FromGenToGrid", "FromGenToBatt", "FromGenToConsumer"], tooltip.Rows.Select(r => r.Name));
        Assert.Equal([$"{64.22:N2} kWh", $"{2.80:N2} kWh", $"{3.76:N2} kWh"], tooltip.Rows.Select(r => r.Value));
        Assert.Equal(HaColor.FromArgb(255, 0x99, 0x99, 0x99), tooltip.Rows[0].Color);

        // The totals: 70.78 kWh produced, of which 9 % - everything but the grid - was used at home.
        Assert.True(tooltip.HasTotals);
        Assert.Equal([Loc.Production, Loc.SelfConsumption], tooltip.Totals.Select(t => t.Name));
        Assert.Equal([$"{70.78:N2} kWh", $"{9:N0} %"], tooltip.Totals.Select(t => t.Value));
        Assert.All(tooltip.Totals, t => Assert.Null(t.Color));

        // Off the columns there is nothing to say.
        Assert.Null(model.TooltipForCategory(-1));
        Assert.Null(model.TooltipForCategory(2));
        Assert.Null(model.TooltipForTime(DateTime.Now));

        // The consumption view totals the consumption and has no self-consumption share.
        chart.View = SolarWebView.Consumption;
        var consumption = SolarWebChartModel.Build(chart).TooltipForCategory(0);
        Assert.NotNull(consumption);
        Assert.Equal([Loc.Consumption], consumption.Totals.Select(t => t.Name));
        Assert.Equal($"{25:N2} kWh", consumption.Totals[0].Value);
    }

    [Fact]
    public void The_tooltip_of_a_day_chart_snaps_to_the_nearest_five_minutes_and_writes_watts_as_kilowatts()
    {
        var midnight = sep19Midnight;

        var chart = new SolarWebChart
        {
            Interval = SolarWebInterval.Day,
            View = SolarWebView.Production,
            Period = new DateOnly(2026, 9, 19),
            Title = "19.09.2026",
            Series =
            [
                Series("FromGenToBatt", "areaspline", "W", null, (midnight, 0), (midnight.AddMinutes(5), 100)),
                Series("FromGenToGrid", "areaspline", "W", null, (midnight, 50), (midnight.AddMinutes(5), 200)),
                Series("ToConsumer", "spline", "W", null, (midnight, 320), (midnight.AddMinutes(5), null), (midnight.AddMinutes(10), 178)),
                Series("StateOfCharge", "spline", "%", null, (midnight, 79), (midnight.AddMinutes(10), 73)),
                Series("PvForecastTruncated", "areaspline", "W", null, (midnight.AddDays(1).AddHours(12), 99999)),
            ],
        };

        var model = SolarWebChartModel.Build(chart);
        var start = model.Series.Single(s => s.Id == "FromGenToGrid").Points[0].Time;

        // Tomorrow's forecast point is outside the day and is not an instant to snap to.
        Assert.Equal([start, start.AddMinutes(5), start.AddMinutes(10)], model.TimePoints);

        // Two minutes past midnight snaps to midnight: the stack from the top, then the lines, in Solar.web's units.
        var tooltip = model.TooltipForTime(start.AddMinutes(2));
        Assert.NotNull(tooltip);
        Assert.Equal(start.ToString("t", CultureInfo.CurrentCulture), tooltip.Title);
        Assert.Equal(start, tooltip.Time);
        Assert.Null(tooltip.Category);
        Assert.False(tooltip.HasTotals);
        Assert.Equal(["FromGenToGrid", "FromGenToBatt", "ToConsumer", "StateOfCharge"], tooltip.Rows.Select(r => r.Name));
        Assert.Equal([$"{0.05:N2} kW", $"{0:N2} kW", $"{0.32:N2} kW", $"{79:N0} %"], tooltip.Rows.Select(r => r.Value));

        // Three minutes past snaps to 00:05, where the consumption has a gap and the state of charge no point.
        var next = model.TooltipForTime(start.AddMinutes(3));
        Assert.NotNull(next);
        Assert.Equal(start.AddMinutes(5), next.Time);
        Assert.Equal(["FromGenToGrid", "FromGenToBatt"], next.Rows.Select(r => r.Name));

        // Outside the day there is nothing.
        Assert.Null(model.TooltipForTime(model.AxisEnd));
        Assert.Null(model.TooltipForTime(model.AxisStart.AddMinutes(-1)));
        Assert.Null(model.TooltipForCategory(0));
    }

    [Fact]
    public void An_empty_chart_still_builds()
    {
        var model = SolarWebChartModel.Build(new SolarWebChart { Interval = SolarWebInterval.Month, Title = "Oktober 2026" });

        Assert.True(model.IsCategorical);
        Assert.False(model.HasSeries);
        Assert.Empty(model.CategoryLabels);
        Assert.Equal(1, model.LeftAxisMaximum);
        Assert.Equal(string.Empty, model.LeftAxisUnit);
    }

    [Fact]
    public void Consumers_become_a_second_column_in_the_balance_unit_filled_up_by_other()
    {
        var jan = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var feb = jan.AddMonths(1);
        var mar = jan.AddMonths(2);

        var balance = new SolarWebChart
        {
            Interval = SolarWebInterval.Year,
            View = SolarWebView.Consumption,
            Series =
            [
                Indexed(Series("FromGridToConsumer", "column", "MWh", null, (jan, 0.3), (feb, 0.1)), 0),
                Indexed(Series("FromGenToConsumer", "column", "MWh", null, (jan, 0.2)), 6),
            ],
        };

        // Listed out of order and in units of their own; the fridge has a month the balance lacks.
        var consumers = new SolarWebChart
        {
            Interval = SolarWebInterval.Year,
            View = SolarWebView.Consumers,
            Series =
            [
                Consumer("wallbox", "Garage wallbox", "Wh", (jan, 200_000), (feb, 700_000)),
                Consumer("fridge", "Fridge", "kWh", (jan, 50), (feb, 30), (mar, 10)),
            ],
        };

        var model = SolarWebChartModel.Build(balance, consumers);

        Assert.True(model.HasConsumers);
        Assert.Equal("MWh", model.LeftAxisUnit);
        Assert.Equal(3, model.CategoryDates.Count);

        // The balance first, as without consumers, then the consumers by name and "Other" on top of them.
        Assert.Equal(["FromGenToConsumer", "FromGridToConsumer", "fridge", "wallbox", SolarWebChartModel.OtherId], model.Series.Select(s => s.Id));
        Assert.Equal([0, 0, 1, 1, 1], model.Series.Select(s => s.Group));
        Assert.All(model.Series, s => Assert.Equal(SolarWebSeriesKind.StackedColumn, s.Kind));
        Assert.Equal(Loc.OtherConsumers, model.Series[^1].Name);
        Assert.Equal("Garage wallbox", model.Series[3].Name);

        // Converted to MWh; the balance has nothing for March, the fridge has.
        AssertValues([0.05, 0.03, 0.01], model.Series[2].Values);
        AssertValues([0.2, 0.7, null], model.Series[3].Values);
        AssertValues([0.2, null, null], model.Series[0].Values);
        AssertValues([0.3, 0.1, null], model.Series[1].Values);

        // Other: January 0.5 - 0.25; February 0.1 - 0.73 is below nothing, so 0; March 0 - 0.01, 0 as well.
        AssertValues([0.25, 0, 0], model.Series[4].Values);

        // The axis covers the taller column: February's consumers, 0.73 MWh, over the balance's 0.5 in January.
        Assert.Equal(0.73 * 1.05, model.LeftAxisMaximum, 6);
    }

    [Fact]
    public void Other_leaves_the_forecast_out_of_the_balance()
    {
        var balance = new SolarWebChart
        {
            Interval = SolarWebInterval.Month,
            View = SolarWebView.Consumption,
            Series =
            [
                Indexed(Series("FromGridToConsumer", "column", "kWh", null, (sep1, 10)), 1),
                Indexed(Series("PvForecastTruncated", "column", "kWh", null, (sep1, 30)), 0),
            ],
        };

        var model = SolarWebChartModel.Build(balance, new SolarWebChart { Interval = SolarWebInterval.Month, View = SolarWebView.Consumers, Series = [Consumer("fridge", "Fridge", "kWh", (sep1, 4))] });

        AssertValues([6], model.Series.Single(s => s.Id == SolarWebChartModel.OtherId).Values);
    }

    [Fact]
    public void A_consumer_keeps_its_colour_in_a_period_where_another_one_has_no_data()
    {
        HaColor[] balanceColors =
        [
            HaColor.FromArgb(255, 0x99, 0x99, 0x99), HaColor.FromArgb(255, 0x93, 0xCF, 0x82), HaColor.FromArgb(255, 0x3C, 0xAE, 0x2B),
            HaColor.FromArgb(255, 0xFA, 0xD9, 0x67), HaColor.FromArgb(255, 0xF7, 0xC0, 0x02), HaColor.FromArgb(255, 0xFF, 0x8C, 0x00),
            HaColor.FromArgb(255, 0xAF, 0x79, 0xB5), HaColor.FromArgb(255, 0x70, 0xAF, 0xCD),
        ];

        // A month with data from all three consumers, and the overall chart of a time before the fridge was metered:
        // the server lists the fridge there as an empty series. Ids, names and units differ from one chart to the other
        // in order and size, as they do at Solar.web.
        var month = SolarWebChartModel.Build(
            new SolarWebChart { Interval = SolarWebInterval.Month, View = SolarWebView.Consumption, Series = [Series("FromGridToConsumer", "column", "kWh", null, (sep1, 10))] },
            new SolarWebChart
            {
                Interval = SolarWebInterval.Month,
                View = SolarWebView.Consumers,
                Series = [Consumer("c3", "Wallbox", "kWh", (sep1, 3)), Consumer("a1", "Fridge", "kWh", (sep1, 1)), Consumer("b2", "Freezer", "kWh", (sep1, 2))],
            });
        var all = SolarWebChartModel.Build(
            new SolarWebChart { Interval = SolarWebInterval.All, View = SolarWebView.Consumption, Series = [Series("FromGridToConsumer", "column", "MWh", null, (sep1, 3))] },
            new SolarWebChart
            {
                Interval = SolarWebInterval.All,
                View = SolarWebView.Consumers,
                Series = [Consumer("b2", "Freezer", "kWh", (sep1, 200)), Consumer("c3", "Wallbox", "MWh", (sep1, 1)), Consumer("a1", "Fridge", "MWh")],
            });

        // The ids sorted, each at its position in the palette: the fridge, missing from the overall chart's data, still
        // holds the first colour there, so the others keep theirs.
        foreach (var id in (string[])["b2", "c3"])
        {
            Assert.Equal(month.Series.Single(s => s.Id == id).Color, all.Series.Single(s => s.Id == id).Color);
        }

        Assert.Equal(3, month.Series.Where(s => s.Group == SolarWebChartModel.ConsumersGroup && s.Id != SolarWebChartModel.OtherId).Select(s => s.Color).Distinct().Count());
        Assert.All(month.Series.Where(s => s.Group == SolarWebChartModel.ConsumersGroup), s => Assert.DoesNotContain(s.Color, balanceColors));

        // The empty series is in the model, but has nothing to draw and no tooltip row.
        var fridge = all.Series.Single(s => s.Id == "a1");
        Assert.Equal(SolarWebChartModel.ConsumersGroup, fridge.Group);
        Assert.All(fridge.Values, v => Assert.Null(v));
        Assert.DoesNotContain("Fridge", all.TooltipForCategory(0.3)!.Rows.Select(r => r.Name));

        var other = month.Series.Single(s => s.Id == SolarWebChartModel.OtherId).Color;
        Assert.Equal(other, all.Series.Single(s => s.Id == SolarWebChartModel.OtherId).Color);
        Assert.DoesNotContain(other, balanceColors);
        Assert.DoesNotContain(other, SolarWebChartModel.ConsumerColors(["a1", "b2", "c3", "d4", "e5", "f6", "g7", "h8", "i9", "j10"]).Values);
    }

    [Fact]
    public void The_colours_are_handed_out_by_sorted_id_and_wrap_after_ten()
    {
        string[] ids = ["k", "a", "b", "c", "d", "e", "f", "g", "h", "i", "j"];
        var colors = SolarWebChartModel.ConsumerColors(ids);

        Assert.Equal(colors, SolarWebChartModel.ConsumerColors(ids.AsEnumerable().Reverse()));
        Assert.Equal(10, colors.Values.Distinct().Count());
        Assert.Equal(colors["a"], colors["k"]);
        Assert.NotEqual(colors["a"], colors["b"]);
    }

    [Fact]
    public void Other_is_null_where_no_consumer_has_a_value_and_consumers_without_values_are_no_consumers()
    {
        var sep2 = sep1.AddDays(1);
        var balance = new SolarWebChart
        {
            Interval = SolarWebInterval.Month,
            View = SolarWebView.Consumption,
            Series = [Indexed(Series("FromGridToConsumer", "column", "kWh", null, (sep1, 10), (sep2, 12)), 0)],
        };

        // Before the metering began: the first day has a balance and no consumer value, so no "Other" either.
        var model = SolarWebChartModel.Build(balance, new SolarWebChart
        {
            Interval = SolarWebInterval.Month,
            View = SolarWebView.Consumers,
            Series = [Consumer("fridge", "Fridge", "kWh", (sep2, 2)), Consumer("washer", "Washer", "kWh")],
        });

        Assert.True(model.HasConsumers);
        AssertValues([null, 10], model.Series.Single(s => s.Id == SolarWebChartModel.OtherId).Values);
        var first = model.TooltipForCategory(0.3);
        Assert.Null(first);

        // Every consumer series empty, or with nothing but null values: no consumer group at all.
        foreach (var consumers in (SolarWebSeries[][])[[Consumer("washer", "Washer", "kWh")], [Consumer("fridge", "Fridge", "kWh", (sep1, null))]])
        {
            var alone = SolarWebChartModel.Build(balance, new SolarWebChart { Interval = SolarWebInterval.Month, View = SolarWebView.Consumers, Series = [.. consumers] });
            Assert.False(alone.HasConsumers);
            Assert.Equal(["FromGridToConsumer"], alone.Series.Select(s => s.Id));
        }
    }

    [Fact]
    public void The_tooltip_shows_the_column_under_the_pointer_the_balance_left_and_the_consumers_right()
    {
        var sep2 = sep1.AddDays(1);

        var balance = new SolarWebChart
        {
            Interval = SolarWebInterval.Month,
            View = SolarWebView.Consumption,
            Series =
            [
                Indexed(Series("FromGridToConsumer", "column", "kWh", null, (sep1, 10), (sep2, 12)), 0),
                Indexed(Series("FromGenToConsumer", "column", "kWh", null, (sep1, 5), (sep2, 3)), 6),
            ],
        };

        var consumers = new SolarWebChart
        {
            Interval = SolarWebInterval.Month,
            View = SolarWebView.Consumers,
            Series = [Consumer("fridge", "Fridge", "kWh", (sep1, 1.5), (sep2, 1.25)), Consumer("wallbox", "Garage wallbox", "kWh", (sep1, 0), (sep2, 7))],
        };

        var model = SolarWebChartModel.Build(balance, consumers);

        // The left half of the category, and its very middle, is the balance, exactly as without consumers.
        foreach (var x in (double[])[1, 0.8, 0.55])
        {
            var left = model.TooltipForCategory(x);
            Assert.NotNull(left);
            Assert.Equal(1, left.Category);
            Assert.Equal(["FromGridToConsumer", "FromGenToConsumer"], left.Rows.Select(r => r.Name));
            Assert.Equal([Loc.Consumption], left.Totals.Select(t => t.Name));
            Assert.Equal($"{15:N2} kWh", left.Totals[0].Value);
        }

        // The right half is the consumers': top of the stack first, "Other" included, the total named after the consumption.
        var right = model.TooltipForCategory(1.2);
        Assert.NotNull(right);
        Assert.Equal(1, right.Category);
        Assert.Equal([Loc.OtherConsumers, "Garage wallbox", "Fridge"], right.Rows.Select(r => r.Name));
        Assert.Equal([$"{6.75:N2} kWh", $"{7:N2} kWh", $"{1.25:N2} kWh"], right.Rows.Select(r => r.Value));
        Assert.Equal([Loc.Consumption], right.Totals.Select(t => t.Name));
        Assert.Equal($"{15:N2} kWh", right.Totals[0].Value);

        // A consumer with nothing on the day is left out.
        var first = model.TooltipForCategory(0.3);
        Assert.NotNull(first);
        Assert.Equal([Loc.OtherConsumers, "Fridge"], first.Rows.Select(r => r.Name));

        Assert.Null(model.TooltipForCategory(1.6));
        Assert.Null(model.TooltipForCategory(double.NaN));
    }

    [Fact]
    public void Without_consumers_the_chart_is_the_balance_alone()
    {
        var balance = new SolarWebChart
        {
            Interval = SolarWebInterval.Month,
            View = SolarWebView.Consumption,
            Series = [Indexed(Series("FromGridToConsumer", "column", "kWh", null, (sep1, 10)), 0), Indexed(Series("FromGenToConsumer", "column", "kWh", null, (sep1, 5)), 6)],
        };

        var alone = SolarWebChartModel.Build(balance);

        // A consumers chart without a series, or whose series have no point, adds nothing - not even "Other".
        foreach (var consumers in (SolarWebChart?[])[null, new SolarWebChart { Interval = SolarWebInterval.Month, View = SolarWebView.Consumers }, new SolarWebChart { Interval = SolarWebInterval.Month, View = SolarWebView.Consumers, Series = [Consumer("fridge", "Fridge", "kWh")] }])
        {
            var model = SolarWebChartModel.Build(balance, consumers);
            Assert.False(model.HasConsumers);
            Assert.Equal(alone.Series.Select(s => (s.Id, s.Color, s.Group)), model.Series.Select(s => (s.Id, s.Color, s.Group)));
            Assert.Equal(alone.Series.Select(s => s.Values), model.Series.Select(s => s.Values));
            Assert.Equal(alone.LeftAxisMaximum, model.LeftAxisMaximum);
            Assert.Equal(alone.CategoryDates, model.CategoryDates);
            Assert.Equal(alone.TooltipForCategory(0.3)!.Rows, model.TooltipForCategory(0.3)!.Rows);
        }

        // A day has no consumers: whatever is passed, the day chart stays over time and alone.
        var day = SolarWebChartModel.Build(
            new SolarWebChart { Interval = SolarWebInterval.Day, Period = new DateOnly(2026, 9, 19), Series = [Series("FromGenToGrid", "areaspline", "W", null, (sep19Midnight, 50))] },
            new SolarWebChart { Interval = SolarWebInterval.Day, View = SolarWebView.Consumers, Series = [Consumer("fridge", "Fridge", "kWh", (sep19Midnight, 1))] });
        Assert.False(day.IsCategorical);
        Assert.False(day.HasConsumers);
        Assert.Equal(["FromGenToGrid"], day.Series.Select(s => s.Id));
    }

    private static void AssertValues(double?[] expected, IReadOnlyList<double?> actual)
    {
        Assert.Equal(expected.Length, actual.Count);

        for (var i = 0; i < expected.Length; i++)
        {
            if (expected[i] is { } value)
            {
                Assert.NotNull(actual[i]);
                Assert.Equal(value, actual[i]!.Value, 9);
            }
            else
            {
                Assert.Null(actual[i]);
            }
        }
    }

    /// <summary>A consumer as the server hands it on: a stable id, the device's name, positive values, no colour and no index.</summary>
    private static SolarWebSeries Consumer(string id, string name, string unit, params (DateTime Time, double? Value)[] points)
    {
        var series = Series(id, "column", unit, null, points);
        series.Name = name;
        return series;
    }

    private static SolarWebSeries Indexed(SolarWebSeries series, int index)
    {
        series.Index = index;
        return series;
    }

    private static SolarWebSeries Series(string id, string type, string unit, string? color, params (DateTime Time, double? Value)[] points) => new()
    {
        Id = id,
        Name = id,
        ChartType = type,
        Unit = unit,
        Color = color,
        Points = [.. points.Select(p => new SolarWebPoint { TimeUtc = p.Time, Value = p.Value })],
    };
}
