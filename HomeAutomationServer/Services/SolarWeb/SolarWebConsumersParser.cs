using System.Text.Json;
using System.Text.Json.Nodes;

namespace De.Hochstaetter.HomeAutomationServer.Services.SolarWeb;

/// <summary>
///     Reads the answer of <c>/Chart/GetAnalysisChart</c> (the page "Analyse - Historie") with the channels
///     <c>wattpilotenergy</c> and <c>subenergyload</c>: the consumers Solar.web knows, as the
///     <see cref="SolarWebView.Consumers" /> chart. The Highcharts part is <see cref="SolarWebChartParser" />'s; what
///     is done here is the list of devices to ask for and turning the series into the shape the clients draw.
/// </summary>
/// <remarks>
///     <para>
///         The answer names the system's devices in <c>deviceChannels.devices[]</c>, even where it has no series
///         (<c>specialView: "error"</c>, which is what a month, a year or the whole history answers without
///         <c>devices=</c>). A consumer is a meter or consumer device that is not the meter at the grid: the
///         sub-meters and the Wattpilot. The grid meter would add a computed "everything minus the sub-meters"
///         series, the inverters and batteries have no consumption channel.
///     </para>
///     <para>
///         Normalised: the series id loses its channel prefix (<c>99_</c>, <c>237_</c>, ... - it differs per
///         interval) and keeps the device part, which is stable; the name loses the channel (<c>"Verbrauch | "</c>)
///         and a wrapper like <c>Energiezähler (Kühlschrank)</c>, which is how a sub-meter reports; the values are
///         turned positive (Solar.web sends consumption negative); colour and index go, because Solar.web hands
///         them out by position per request; <c>isPremiumFeature</c>, which Solar.web sets on every analysis answer,
///         is not a lock here and is cleared; the sum loses its minus.
///     </para>
/// </remarks>
public static partial class SolarWebConsumersParser
{
    /// <summary>The ids of the consumer devices in <c>deviceChannels.devices[]</c>, in the order Solar.web lists them.</summary>
    public static IReadOnlyList<string> ConsumerDeviceIds(string json)
    {
        var root = JsonNode.Parse(json) as JsonObject ?? throw new InvalidDataException("Solar.web answered no JSON object");

        if (root["deviceChannels"]?["devices"] is not JsonArray devices)
        {
            return [];
        }

        return devices
            .OfType<JsonObject>()
            .Where(IsConsumer)
            .Select(d => String(d["deviceId"]))
            .OfType<string>()
            .Where(id => id.Length > 0)
            .Distinct(StringComparer.Ordinal)
            .ToList();
    }

    /// <summary>The consumers chart, normalised as the remarks of the class say.</summary>
    public static SolarWebChart Parse(string json, string pvSystemId, SolarWebInterval interval, DateOnly period, DateTime fetchedUtc)
    {
        var chart = SolarWebChartParser.Parse(json, pvSystemId, interval, SolarWebView.Consumers, period, fetchedUtc);
        chart.IsPremiumFeature = false;
        chart.SumValue = chart.SumValue.TrimStart().TrimStart('-');

        foreach (var series in chart.Series)
        {
            series.Id = DeviceId(series.Id);
            series.Name = DeviceName(series.Name);
            series.ChartType = "column";
            series.Color = null;
            series.Index = null;

            foreach (var point in series.Points)
            {
                // No -0: a zero is a zero.
                point.Value = point.Value is { } value and not 0 ? -value : point.Value;
            }
        }

        return chart;
    }

    /// <summary>The part of a series id after the first <c>_</c>: <c>99_92E6P1flk0O0puwV_bl_fA</c> is <c>92E6P1flk0O0puwV_bl_fA</c>.</summary>
    public static string DeviceId(string seriesId)
    {
        var separator = seriesId.IndexOf('_', StringComparison.Ordinal);
        return separator < 0 ? seriesId : seriesId[(separator + 1)..];
    }

    /// <summary>
    ///     The device part of a series name, <c>"&lt;channel&gt; | &lt;device&gt;"</c>, with a wrapper
    ///     <c>&lt;word&gt; (&lt;inner&gt;)</c> that makes up the whole name reduced to its inner text:
    ///     <c>Verbrauch | Energiezähler (Kühlschrank)</c> is <c>Kühlschrank</c>.
    /// </summary>
    public static string DeviceName(string seriesName)
    {
        var separator = seriesName.IndexOf(" | ", StringComparison.Ordinal);
        var device = (separator < 0 ? seriesName : seriesName[(separator + 3)..]).Trim();
        var match = WrapperPattern().Match(device);
        return match.Success ? match.Groups["inner"].Value.Trim() : device;
    }

    private static bool IsConsumer(JsonObject device)
    {
        return device["isMeterOrConsumerDevice"] is JsonValue flag && flag.GetValueKind() == JsonValueKind.True &&
               !string.Equals(String(device["meterLocation"]), "grid", StringComparison.OrdinalIgnoreCase);
    }

    private static string? String(JsonNode? node) => node is JsonValue value && value.GetValueKind() == JsonValueKind.String ? value.GetValue<string>() : null;

    [GeneratedRegex(@"^\w+\s*\((?<inner>[^()]+)\)$")]
    private static partial Regex WrapperPattern();
}
