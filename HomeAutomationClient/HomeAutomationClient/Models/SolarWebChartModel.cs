namespace De.Hochstaetter.HomeAutomationClient.Models;

/// <summary>How a series of a Solar.web chart is drawn. Solar.web's own words for it are Highcharts' series types.</summary>
public enum SolarWebSeriesKind
{
    /// <summary>Highcharts <c>column</c>: one column per category, stacked on the columns of the series before it.</summary>
    StackedColumn,

    /// <summary>Highcharts <c>areaspline</c>: an area over time, stacked on the areas of the series before it.</summary>
    StackedArea,

    /// <summary>Highcharts <c>spline</c>: a line over time, not stacked.</summary>
    Line,
}

/// <summary>
/// One series of a Solar.web chart as the view draws it: in a categorical chart one value per category (a day of
/// the month, a month of the year, a year), in a chart over time one point per instant with <see cref="double.NaN"/>
/// where Solar.web sent none.
/// </summary>
public sealed record SolarWebChartSeries(string Id, string Name, HaColor Color, SolarWebSeriesKind Kind, bool OnRightAxis, IReadOnlyList<double?> Values, IReadOnlyList<ChartPoint> Points)
{
    /// <summary>Solar.web hatches its forecast where everything else is solid; the view draws it translucent for the same reason.</summary>
    public bool IsForecast => SolarWebSeries.IsForecastId(Id);

    /// <summary>
    /// Which column of its category the series stands in: <see cref="SolarWebChartModel.BalanceGroup"/> for the
    /// energy balance, <see cref="SolarWebChartModel.ConsumersGroup"/> for the consumers beside it. Every series of a
    /// chart without consumers is in the balance group.
    /// </summary>
    public int Group { get; init; }
}

/// <summary>One line of the tooltip: a series' name with its colour and its value, or a total without a colour.</summary>
public sealed record SolarWebTooltipRow(string Name, HaColor? Color, string Value);

/// <summary>
/// What the tooltip over the chart says, the way Solar.web's does: the time or the date as its title, one row per
/// series that has a value there, top of the stack first, and for a column the totals under a line - the sum and,
/// in the production view, the share of it that was not fed into the grid. Either <see cref="Category"/> or
/// <see cref="Time"/> says where it belongs, so the view can put its crosshair there.
/// </summary>
public sealed record SolarWebChartTooltip(string Title, IReadOnlyList<SolarWebTooltipRow> Rows, IReadOnlyList<SolarWebTooltipRow> Totals, int? Category, DateTime? Time)
{
    public bool HasTotals => Totals.Count > 0;
}

/// <summary>
/// A Solar.web chart as numbers and captions, worked out by the view model and drawn by the view. Nothing in here
/// knows the charting library: every time is local, the colours are <see cref="HaColor"/>s, and what is stacked on
/// what is decided here. That is what lets the same model be tested without a control.
/// </summary>
/// <remarks>
/// <para>
/// Two shapes, decided by the interval: the day chart is a chart <b>over time</b> - areas and lines over the
/// instants Solar.web sent - and the month, year and overall charts are <b>categorical</b>: one column per day,
/// month or year, stacked. Solar.web stamps those columns at midnight UTC of their date, so they are read as dates
/// and never converted to local time; the day chart's instants are.
/// </para>
/// <para>
/// A percentage series - the state of charge - goes on a right axis from 0 to 100; everything else shares the left
/// axis, whose unit is the one Solar.web gave those series (W, kWh, MWh, EUR). The battery state bubbles are left
/// out: a bubble with a text is a tooltip, and there are none here.
/// </para>
/// </remarks>
public sealed class SolarWebChartModel
{
    /// <summary>
    /// The colours of the series Solar.web is known to send, by id, which win over what Solar.web sends: the developer
    /// wants the two battery series green, direct consumption yellow, the consumption orange and the forecast light
    /// blue (Solar.web draws the consumption in that light blue and hatches the forecast in the production yellow),
    /// decided 2026-09-20; the rest are Solar.web's own. The ids are the same in every language.
    /// </summary>
    private static readonly Dictionary<string, HaColor> knownColors = new(StringComparer.Ordinal)
    {
        ["FromGenToBatt"] = HaColor.FromArgb(255, 0x93, 0xCF, 0x82),
        ["FromBattToConsumer"] = HaColor.FromArgb(255, 0x93, 0xCF, 0x82),
        ["StateOfCharge"] = HaColor.FromArgb(255, 0x3C, 0xAE, 0x2B),
        ["FromGenToConsumer"] = HaColor.FromArgb(255, 0xFA, 0xD9, 0x67),
        ["ToConsumer"] = HaColor.FromArgb(255, 0xFF, 0x8C, 0x00),
        ["FromGenToGrid"] = HaColor.FromArgb(255, 0x99, 0x99, 0x99),
        ["FromGridToConsumer"] = HaColor.FromArgb(255, 0x99, 0x99, 0x99),
        ["FromGen"] = HaColor.FromArgb(255, 0xF7, 0xC0, 0x02),
        ["FromGenToSomewhere"] = HaColor.FromArgb(255, 0xF7, 0xC0, 0x02),
        ["PvForecastTruncated"] = HaColor.FromArgb(255, 0x70, 0xAF, 0xCD),
        ["FromGenToWattPilot"] = HaColor.FromArgb(255, 0xAF, 0x79, 0xB5),
        ["Saving"] = HaColor.FromArgb(255, 0x6C, 0xBE, 0x58),
        ["Income"] = HaColor.FromArgb(255, 0xFA, 0xD9, 0x67),
        ["Expense"] = HaColor.FromArgb(255, 0x99, 0x99, 0x99),
    };

    /// <summary>
    /// Highcharts' indices Solar.web gives its series, seen 2026-09-20, for a chart that comes without them - one the
    /// server cached before it kept the index. The highest is at the bottom of the stack: direct consumption, then the
    /// Wattpilot, the battery, the grid, the forecast; in the consumption view direct consumption, the battery, the grid.
    /// </summary>
    private static readonly Dictionary<string, int> knownIndices = new(StringComparer.Ordinal)
    {
        ["FromGenToConsumer"] = 6,
        ["FromGenToWattPilot"] = 4,
        ["FromGenToSomewhere"] = 3,
        ["FromGenToBatt"] = 2,
        ["FromBattToConsumer"] = 1,
        ["FromGenToGrid"] = 1,
        ["FromGridToConsumer"] = 0,
        ["PvForecastTruncated"] = 0,
    };

    /// <summary>For a series that is neither known nor coloured by Solar.web.</summary>
    private static readonly HaColor[] fallbackColors =
    [
        HaColor.FromArgb(255, 0xF7, 0xC0, 0x02), // Solar.web's yellow
        HaColor.FromArgb(255, 0x99, 0x99, 0x99),
        HaColor.FromArgb(255, 0x93, 0xCF, 0x82),
        HaColor.FromArgb(255, 0xAF, 0x79, 0xB5),
        HaColor.FromArgb(255, 0x3C, 0xAE, 0x2B),
        HaColor.FromArgb(255, 0x00, 0xBF, 0xFF),
    ];

    public required string Title { get; init; }

    public required string SumValue { get; init; }

    public bool IsPremiumFeature { get; init; }

    public SolarWebInterval Interval { get; init; }

    public SolarWebView View { get; init; }

    /// <summary>True for a month, a year and the whole history; false for a day, which is drawn over time.</summary>
    public bool IsCategorical { get; init; }

    /// <summary>The tick label of each category, in order: the day of the month, the abbreviated month, the year.</summary>
    public IReadOnlyList<string> CategoryLabels { get; init; } = [];

    /// <summary>The date each category stands for, in the same order: the day, the first of the month, 1 January.</summary>
    public IReadOnlyList<DateOnly> CategoryDates { get; init; } = [];

    /// <summary>Every instant within the day any series has a point at, in order, local time - what the tooltip snaps to.</summary>
    public IReadOnlyList<DateTime> TimePoints { get; init; } = [];

    /// <summary>The span of the time axis of a day chart, local time: the chart's day from midnight to midnight.</summary>
    public DateTime AxisStart { get; init; }

    public DateTime AxisEnd { get; init; }

    public IReadOnlyList<SolarWebChartSeries> Series { get; init; } = [];

    /// <summary>The unit of the left axis: W, kWh, MWh or EUR, whichever the series have.</summary>
    public string LeftAxisUnit { get; init; } = string.Empty;

    public bool HasRightAxis => Series.Any(s => s.OnRightAxis);

    public bool HasSeries => Series.Count > 0;

    /// <summary>Whether each category has a second column, the consumers', beside the balance.</summary>
    public bool HasConsumers => Series.Any(s => s.Group == ConsumersGroup);

    /// <summary>The top of the left axis: the highest stack, or the highest line, with a little room above it.</summary>
    public double LeftAxisMaximum { get; init; } = 1;

    /// <summary>The column of the energy balance; with consumers the left one of its category.</summary>
    public const int BalanceGroup = 0;

    /// <summary>The column of the consumers, the right one of its category.</summary>
    public const int ConsumersGroup = 1;

    /// <summary>The id of the series that fills the consumers' column up to the balance's: the consumption no consumer measured.</summary>
    public const string OtherId = "OtherConsumers";

    /// <summary>
    /// A pale blue-grey (light steel blue): neutral, but clearly not the balance's grid grey #999999, on the dark
    /// dialog background as on the light one.
    /// </summary>
    private static readonly HaColor otherColor = HaColor.FromArgb(255, 0xB0, 0xC4, 0xDE);

    /// <summary>
    /// The colours of the consumers: ten clearly distinct ones, none of them a colour of the balance in
    /// <see cref="knownColors"/> (no grey, green, yellow, orange, light blue or the Wattpilot's purple), and none so
    /// dark that it disappears on the dark dialog background. Handed out by position, see <see cref="ConsumerColors"/>.
    /// </summary>
    private static readonly HaColor[] consumerColors =
    [
        HaColor.FromArgb(255, 0x1F, 0x77, 0xB4), // blue
        HaColor.FromArgb(255, 0xD6, 0x27, 0x28), // red
        HaColor.FromArgb(255, 0x00, 0x89, 0x7B), // teal
        HaColor.FromArgb(255, 0x8C, 0x56, 0x4B), // brown
        HaColor.FromArgb(255, 0xE3, 0x77, 0xC2), // pink
        HaColor.FromArgb(255, 0x00, 0xBC, 0xD4), // cyan
        HaColor.FromArgb(255, 0xC2, 0x18, 0x5B), // raspberry
        HaColor.FromArgb(255, 0x5C, 0x6B, 0xC0), // indigo
        HaColor.FromArgb(255, 0xFA, 0x80, 0x72), // salmon
        HaColor.FromArgb(255, 0x54, 0x6E, 0x7A), // slate
    ];

    /// <summary>Watt hours per unit of the energy units Solar.web writes on its axis, depending on the size of the numbers.</summary>
    private static readonly Dictionary<string, double> energyFactors = new(StringComparer.Ordinal)
    {
        ["Wh"] = 1,
        ["kWh"] = 1000,
        ["MWh"] = 1_000_000,
    };

    /// <summary>
    /// Builds the model of <paramref name="chart"/>, and with <paramref name="consumers"/> - the
    /// <see cref="SolarWebView.Consumers"/> chart of the same period - a second column beside each column of the
    /// balance: one segment per consumer and <see cref="OtherId"/> for what the consumers do not account for, where
    /// any consumer has a value. A day chart has no consumers, and a consumers chart none of whose series has a value
    /// adds nothing, so the model is then exactly the one of <paramref name="chart"/> alone.
    /// </summary>
    public static SolarWebChartModel Build(SolarWebChart chart, SolarWebChart? consumers = null)
    {
        // Solar.web stacks the series with the highest Highcharts index at the bottom (reversedStacks), so that is the
        // order here, bottom first: direct consumption under the Wattpilot, the battery, the grid, the forecast. A
        // series without an index - a chart cached before the index was kept - takes the index Solar.web is known to
        // give it, and an unknown one stays where Solar.web listed it.
        var drawable = chart.Series.Where(s => Kind(s.ChartType) != null).OrderByDescending(StackIndex).ToList();
        var leftUnit = drawable.Where(s => s.Unit != "%").Select(s => s.Unit).GroupBy(u => u).OrderByDescending(g => g.Count()).Select(g => g.Key).FirstOrDefault() ?? string.Empty;

        if (chart.Interval == SolarWebInterval.Day)
        {
            return BuildOverTime(chart, drawable, leftUnit);
        }

        // The colours over every consumer the server lists, the empty series of the ones without data in the period
        // included, so that a consumer has the same colour in every chart as long as the list of devices is the same.
        var all = consumers?.Series ?? [];
        var colors = ConsumerColors(all.Select(s => s.Id));

        // Only what can be put on the balance's axis: a consumer in a unit that does not convert is left out rather
        // than drawn at a wrong height. Without balance series the consumers bring the unit themselves. An empty
        // series has nothing to convert and stays.
        if (leftUnit.Length == 0)
        {
            leftUnit = all.Where(HasValues).Select(s => s.Unit).FirstOrDefault(u => energyFactors.ContainsKey(u)) ?? string.Empty;
        }

        var meters = all.Where(s => energyFactors.ContainsKey(leftUnit) && (s.Points.Count == 0 || energyFactors.ContainsKey(s.Unit))).ToList();

        // Consumers none of which has a value are no consumers: the chart is the balance alone, exactly as without them.
        if (!meters.Any(HasValues))
        {
            meters = [];
        }

        return BuildCategorical(chart, drawable, leftUnit, meters, colors);
    }

    private static bool HasValues(SolarWebSeries series) => series.Points.Any(p => p.Value != null);

    private static SolarWebChartModel BuildCategorical(SolarWebChart chart, List<SolarWebSeries> drawable, string leftUnit, List<SolarWebSeries> meters, IReadOnlyDictionary<string, HaColor> colors)
    {
        // The categories are every date any series has a value for, in order; a series without a value for one
        // of them gets a null there, so the columns of the other series still stand at the right place. A date only
        // a consumer has is a category as well, with an empty balance column.
        var categories = drawable.Concat(meters).SelectMany(s => s.Points).Select(p => DateOnly.FromDateTime(p.TimeUtc)).Distinct().Order().ToList();
        var index = categories.Select((c, i) => (c, i)).ToDictionary(x => x.c, x => x.i);

        double?[] ValuesOf(SolarWebSeries s, double factor)
        {
            var values = new double?[categories.Count];

            foreach (var point in s.Points)
            {
                values[index[DateOnly.FromDateTime(point.TimeUtc)]] = point.Value * factor;
            }

            return values;
        }

        var used = new HashSet<HaColor>();
        var series = drawable.Select(s => new SolarWebChartSeries(s.Id, s.Name, Color(s, used), Kind(s.ChartType)!.Value, s.Unit == "%", ValuesOf(s, 1), [])).ToList();

        // What the balance column adds up to: the stacked columns on the left axis without the forecast, which is
        // not consumption. Taken before the consumers join the list.
        var balanceTotals = Enumerable.Range(0, categories.Count).Select(c => StackSum(series.Where(s => !s.IsForecast), c)).ToList();

        if (meters.Count > 0)
        {
            // Bottom first by name, so that the legend reads alphabetically, and "Other" on top: it is the remainder up
            // to the height of the balance, and the metered consumers stand on the axis where they compare from date to date.
            // An empty series - a listed consumer without data in the period - is in the list, but has nothing to draw.
            var consumerSeries = meters
                .OrderBy(s => s.Name, StringComparer.CurrentCultureIgnoreCase)
                .ThenBy(s => s.Id, StringComparer.Ordinal)
                .Select(s => new SolarWebChartSeries(s.Id, s.Name, colors[s.Id], SolarWebSeriesKind.StackedColumn, false, ValuesOf(s, s.Points.Count == 0 ? 1 : energyFactors[s.Unit] / energyFactors[leftUnit]), []) { Group = ConsumersGroup })
                .ToList();

            // Where no consumer has a value - a date before any metering - there is no "Other" either, so the balance
            // stands alone there rather than beside a grey twin of itself.
            var other = Enumerable.Range(0, categories.Count)
                .Select(c => consumerSeries.Any(s => s.Values[c] != null) ? Math.Max(0, balanceTotals[c] - StackSum(consumerSeries, c)) : (double?)null)
                .ToList();
            consumerSeries.Add(new SolarWebChartSeries(OtherId, Loc.OtherConsumers, otherColor, SolarWebSeriesKind.StackedColumn, false, other, []) { Group = ConsumersGroup });
            series.AddRange(consumerSeries);
        }

        // Each column stacks on its own, so the highest of either decides the axis.
        var stackTops = Enumerable.Range(0, categories.Count).SelectMany(c => series.GroupBy(s => s.Group).Select(g => StackSum(g, c))).ToList();
        var lineTops = series.Where(s => s.Kind != SolarWebSeriesKind.StackedColumn && !s.OnRightAxis).SelectMany(s => s.Values).Select(v => v ?? 0);

        return new SolarWebChartModel
        {
            Title = chart.Title,
            SumValue = chart.SumValue,
            IsPremiumFeature = chart.IsPremiumFeature,
            Interval = chart.Interval,
            View = chart.View,
            IsCategorical = true,
            CategoryLabels = categories.Select(c => Label(chart.Interval, c)).ToList(),
            CategoryDates = categories,
            Series = series,
            LeftAxisUnit = leftUnit,
            LeftAxisMaximum = Maximum(stackTops.Concat(lineTops)),
        };
    }

    /// <summary>What the stacked columns on the left axis among <paramref name="column"/> add up to in <paramref name="category"/>.</summary>
    private static double StackSum(IEnumerable<SolarWebChartSeries> column, int category) =>
        column.Where(s => s.Kind == SolarWebSeriesKind.StackedColumn && !s.OnRightAxis).Sum(s => s.Values[category] ?? 0);

    private static SolarWebChartModel BuildOverTime(SolarWebChart chart, List<SolarWebSeries> drawable, string leftUnit)
    {
        var used = new HashSet<HaColor>();

        var series = drawable
            .Select(s => new SolarWebChartSeries(s.Id, s.Name, Color(s, used), Kind(s.ChartType)!.Value, s.Unit == "%", [],
                s.Points.OrderBy(p => p.TimeUtc).Select(p => new ChartPoint(Local(p.TimeUtc), p.Value ?? double.NaN)).ToList()))
            .ToList();

        // Exactly the chart's day, midnight to midnight, whatever Solar.web sent: today's chart carries the forecast of
        // the next two days as well, and that is looked at by stepping to those days, not by squeezing three days
        // into one chart. The axis is locked to this span, so points beyond it are simply not seen.
        var start = chart.Period.ToDateTime(TimeOnly.MinValue, DateTimeKind.Local);
        var end = start.AddDays(1);

        // The stacked areas add up at every instant; the lines stand on their own. NaN counts as nothing, and so
        // does whatever lies outside the day.
        var stackTops = series
            .Where(s => s.Kind == SolarWebSeriesKind.StackedArea && !s.OnRightAxis)
            .SelectMany(s => s.Points)
            .Where(p => p.Time >= start && p.Time < end)
            .GroupBy(p => p.Time)
            .Select(g => g.Sum(p => double.IsNaN(p.Value) ? 0 : p.Value));
        var lineTops = series.Where(s => s.Kind != SolarWebSeriesKind.StackedArea && !s.OnRightAxis).SelectMany(s => s.Points).Where(p => p.Time >= start && p.Time < end).Select(p => double.IsNaN(p.Value) ? 0 : p.Value);

        return new SolarWebChartModel
        {
            Title = chart.Title,
            SumValue = chart.SumValue,
            IsPremiumFeature = chart.IsPremiumFeature,
            Interval = chart.Interval,
            View = chart.View,
            IsCategorical = false,
            AxisStart = start,
            AxisEnd = end,
            TimePoints = series.SelectMany(s => s.Points).Select(p => p.Time).Where(t => t >= start && t < end).Distinct().Order().ToList(),
            Series = series,
            LeftAxisUnit = leftUnit,
            LeftAxisMaximum = Maximum(stackTops.Concat(lineTops)),
        };
    }

    /// <summary>
    /// The tooltip of the column at <paramref name="position"/> - the position on the category axis, where category
    /// <c>n</c> is centred on <c>n</c> - or <see langword="null"/> off the columns. The rows are the stacked series
    /// with a value other than zero there, top of the stack first, then the lines; under them the total of the stack,
    /// named after the view, and in the production view the share of it not fed into the grid, which is what
    /// Solar.web calls self-consumption. With consumers the right half of a category is the consumers' column: its
    /// rows are the consumers and "Other", its total the consumption.
    /// </summary>
    public SolarWebChartTooltip? TooltipForCategory(double position)
    {
        var category = (int)Math.Round(position);

        if (!IsCategorical || double.IsNaN(position) || category < 0 || category >= CategoryDates.Count)
        {
            return null;
        }

        var group = HasConsumers && position > category ? ConsumersGroup : BalanceGroup;

        var rows = RowOrder(group)
            .Select(s => (Series: s, Value: s.Values[category]))
            .Where(x => x.Value is { } value && !double.IsNaN(value) && (x.Series.Kind != SolarWebSeriesKind.StackedColumn || value != 0))
            .Select(x => (x.Series, Value: x.Value!.Value))
            .ToList();

        if (rows.Count == 0)
        {
            return null;
        }

        var stacked = rows.Where(x => x.Series.Kind == SolarWebSeriesKind.StackedColumn && !x.Series.OnRightAxis && !x.Series.IsForecast).ToList();
        var total = stacked.Sum(x => x.Value);
        var totals = new List<SolarWebTooltipRow>();

        if (stacked.Count > 0 && total > 0)
        {
            totals.Add(new SolarWebTooltipRow(TotalName(), null, Format(total, LeftAxisUnit)));

            if (View == SolarWebView.Production && stacked.FirstOrDefault(x => x.Series.Id == "FromGenToGrid") is { Series: not null } grid)
            {
                totals.Add(new SolarWebTooltipRow(Loc.SelfConsumption, null, Format((total - grid.Value) / total * 100, "%")));
            }
        }

        var date = CategoryDates[category];

        var title = Interval switch
        {
            SolarWebInterval.Month => date.ToString("d", CultureInfo.CurrentCulture),
            SolarWebInterval.Year => date.ToString("Y", CultureInfo.CurrentCulture),
            _ => date.Year.ToString(CultureInfo.CurrentCulture),
        };

        return new SolarWebChartTooltip(title, rows.Select(x => Row(x.Series, x.Value)).ToList(), totals, category, null);
    }

    /// <summary>
    /// The tooltip at <paramref name="time"/> in a day chart, snapped to the nearest instant any series has a point
    /// at, or <see langword="null"/> outside the day or where nothing has a value. One row per series with a value
    /// there, top of the stack first, then the lines; no totals, as on Solar.web.
    /// </summary>
    public SolarWebChartTooltip? TooltipForTime(DateTime time)
    {
        if (IsCategorical || TimePoints.Count == 0 || time < AxisStart || time >= AxisEnd)
        {
            return null;
        }

        var snapped = Nearest(time);

        var rows = RowOrder(BalanceGroup)
            .Select(s => (Series: s, Point: s.Points.FirstOrDefault(p => p.Time == snapped)))
            .Where(x => x.Point != null && !double.IsNaN(x.Point.Value))
            .Select(x => Row(x.Series, x.Point!.Value))
            .ToList();

        return rows.Count == 0 ? null : new SolarWebChartTooltip(snapped.ToString("t", CultureInfo.CurrentCulture), rows, [], null, snapped);
    }

    /// <summary>A value with its unit the way Solar.web writes it: watts as kilowatts with two decimals, a percentage without any.</summary>
    public static string Format(double value, string unit) => unit switch
    {
        "W" => $"{value / 1000:N2} kW",
        "%" => $"{value:N0} %",
        _ => $"{value:N2} {unit}",
    };

    private SolarWebTooltipRow Row(SolarWebChartSeries series, double value) => new(series.Name, series.Color, Format(value, series.OnRightAxis ? "%" : LeftAxisUnit));

    /// <summary>Solar.web lists the stack from the top down, then the lines, the state of charge on its own axis last; only the column of <paramref name="group"/>.</summary>
    private IEnumerable<SolarWebChartSeries> RowOrder(int group)
    {
        var column = Series.Where(s => s.Group == group).ToList();
        return column.Where(s => s.Kind != SolarWebSeriesKind.Line).Reverse().Concat(column.Where(s => s.Kind == SolarWebSeriesKind.Line).OrderBy(s => s.OnRightAxis));
    }

    private string TotalName() => View switch
    {
        SolarWebView.Production => Loc.Production,
        SolarWebView.Consumption => Loc.Consumption,
        _ => Loc.Total,
    };

    /// <summary>The instant of <see cref="TimePoints"/> nearest to <paramref name="time"/>, by binary search: the first one not before it, or the one before that if nearer.</summary>
    private DateTime Nearest(DateTime time)
    {
        int low = 0, high = TimePoints.Count;

        while (low < high)
        {
            var middle = (low + high) / 2;

            if (TimePoints[middle] < time)
            {
                low = middle + 1;
            }
            else
            {
                high = middle;
            }
        }

        return low == 0 ? TimePoints[0]
            : low == TimePoints.Count ? TimePoints[^1]
            : time - TimePoints[low - 1] <= TimePoints[low] - time ? TimePoints[low - 1] : TimePoints[low];
    }

    /// <summary>What the series stacks by: its own index, else the one Solar.web is known to give the id, else nothing.</summary>
    public static int StackIndex(SolarWebSeries series) => series.Index ?? (knownIndices.TryGetValue(series.Id, out var known) ? known : int.MinValue);

    /// <summary>Highcharts' series type as a way of drawing, or <see langword="null"/> for a type that is not drawn (the bubbles).</summary>
    public static SolarWebSeriesKind? Kind(string chartType) => chartType switch
    {
        "column" => SolarWebSeriesKind.StackedColumn,
        "areaspline" or "area" => SolarWebSeriesKind.StackedArea,
        "spline" or "line" => SolarWebSeriesKind.Line,
        _ => null,
    };

    /// <summary>What a column is called on the axis: the day of the month, the month, or the year.</summary>
    public static string Label(SolarWebInterval interval, DateOnly date) => interval switch
    {
        SolarWebInterval.Month => date.Day.ToString(CultureInfo.CurrentCulture),
        SolarWebInterval.Year => CultureInfo.CurrentCulture.DateTimeFormat.GetAbbreviatedMonthName(date.Month),
        _ => date.Year.ToString(CultureInfo.CurrentCulture),
    };

    /// <summary>
    /// The known colour of the series' id, else Solar.web's colour (<c>#RRGGBB</c>) where it sent one, else the first
    /// fallback colour no series of the chart has taken yet. <paramref name="used"/> collects the colours handed out, so
    /// two unknown series never share one by accident.
    /// </summary>
    public static HaColor Color(SolarWebSeries series, ISet<HaColor> used)
    {
        if (knownColors.TryGetValue(series.Id, out var known))
        {
            used.Add(known);
            return known;
        }

        if (series.Color is { Length: 7 } hex && hex[0] == '#'
            && byte.TryParse(hex.AsSpan(1, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var r)
            && byte.TryParse(hex.AsSpan(3, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var g)
            && byte.TryParse(hex.AsSpan(5, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var b))
        {
            var own = HaColor.FromArgb(255, r, g, b);
            used.Add(own);
            return own;
        }

        var fallback = fallbackColors.FirstOrDefault(c => !used.Contains(c), fallbackColors[used.Count % fallbackColors.Length]);
        used.Add(fallback);
        return fallback;
    }

    /// <summary>
    /// A colour per consumer id: the ids sorted (ordinal), each taking the palette entry at its position, from the
    /// start again after the tenth. The server lists every consumer device in every consumers chart - one without data
    /// in the period as an empty series - so a consumer keeps its colour in every view and period as long as the list
    /// of devices is the same; a device added or removed can move the colours of the ones after it.
    /// </summary>
    public static IReadOnlyDictionary<string, HaColor> ConsumerColors(IEnumerable<string> ids) =>
        ids.Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal)
            .Select((id, i) => (id, Color: consumerColors[i % consumerColors.Length]))
            .ToDictionary(x => x.id, x => x.Color, StringComparer.Ordinal);

    private static double Maximum(IEnumerable<double> values)
    {
        var max = values.DefaultIfEmpty(0).Max();
        return max <= 0 ? 1 : max * 1.05;
    }

    private static DateTime Local(DateTime utc) => DateTime.SpecifyKind(utc, DateTimeKind.Utc).ToLocalTime();
}
