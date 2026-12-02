using Loc = De.Hochstaetter.Fronius.Localization.Resources;
using De.Hochstaetter.HomeAutomationClient.Controls;
using De.Hochstaetter.HomeAutomationClient.Models;
using ScottPlot;
using ScottPlot.Plottables;

namespace De.Hochstaetter.HomeAutomationServerTests.UnitTests;

/// <summary>
/// Where <see cref="SolarWebChartRenderer"/> puts the columns of a categorical chart: one column per category at the
/// category without consumers, two side by side with a gap between them with consumers, and nothing at all for a
/// consumer without values. Only the plottables are looked at; nothing is rendered, so no font and no Avalonia is needed.
/// </summary>
public sealed class SolarWebChartRendererTests
{
    private static readonly DateTime sep1 = new(2026, 9, 1, 0, 0, 0, DateTimeKind.Utc);
    private static readonly EnergyChartPalette palette = new(HaColors.White, HaColor.FromArgb(255, 0x20, 0x20, 0x20));

    [Fact]
    public void With_consumers_the_two_columns_of_a_category_stand_apart_and_an_empty_consumer_draws_nothing()
    {
        var sep2 = sep1.AddDays(1);
        var model = SolarWebChartModel.Build(
            new SolarWebChart { Interval = SolarWebInterval.Month, View = SolarWebView.Consumption, Series = [Column("FromGridToConsumer", (sep1, 10), (sep2, 12))] },
            new SolarWebChart { Interval = SolarWebInterval.Month, View = SolarWebView.Consumers, Series = [Column("fridge", (sep1, 2), (sep2, 3)), Column("washer")] });

        var plot = new Plot();
        SolarWebChartRenderer.Render(plot, model, palette);
        var bars = plot.GetPlottables().OfType<BarPlot>().ToList();

        // The balance, the fridge and "Other": the washing machine has no values and neither bars nor a legend entry.
        Assert.Equal(["FromGridToConsumer", "fridge", Loc.OtherConsumers], bars.Select(b => b.LegendText));

        var balance = bars[0].Bars.ToList();
        var fridge = bars[1].Bars.ToList();
        Assert.Equal([-SolarWebChartRenderer.PairOffset, 1 - SolarWebChartRenderer.PairOffset], balance.Select(b => b.Position));
        Assert.Equal([SolarWebChartRenderer.PairOffset, 1 + SolarWebChartRenderer.PairOffset], fridge.Select(b => b.Position));
        Assert.All(balance.Concat(fridge), b => Assert.Equal(SolarWebChartRenderer.PairColumnWidth, b.Size));

        // A gap between the two columns of a pair, and a wider one to the next pair.
        var gap = fridge[0].Position - fridge[0].Size / 2 - (balance[0].Position + balance[0].Size / 2);
        Assert.True(gap > 0.05, $"gap {gap}");
        Assert.True(balance[1].Position - balance[1].Size / 2 - (fridge[0].Position + fridge[0].Size / 2) > gap);

        // "Other" stands on the fridge, in the right column.
        var other = bars[2].Bars.ToList();
        Assert.Equal(fridge.Select(b => b.Position), other.Select(b => b.Position));
        Assert.Equal([2.0, 3.0], other.Select(b => b.ValueBase));
    }

    [Fact]
    public void Without_consumers_a_category_has_one_column_at_its_centre()
    {
        var model = SolarWebChartModel.Build(new SolarWebChart { Interval = SolarWebInterval.Month, View = SolarWebView.Consumption, Series = [Column("FromGridToConsumer", (sep1, 10))] });

        var plot = new Plot();
        SolarWebChartRenderer.Render(plot, model, palette);

        var bar = Assert.Single(Assert.Single(plot.GetPlottables().OfType<BarPlot>()).Bars);
        Assert.Equal(0, bar.Position);
        Assert.Equal(SolarWebChartRenderer.SingleColumnWidth, bar.Size);
    }

    private static SolarWebSeries Column(string id, params (DateTime Time, double? Value)[] points) => new()
    {
        Id = id,
        Name = id,
        ChartType = "column",
        Unit = "kWh",
        Points = [.. points.Select(p => new SolarWebPoint { TimeUtc = p.Time, Value = p.Value })],
    };
}
