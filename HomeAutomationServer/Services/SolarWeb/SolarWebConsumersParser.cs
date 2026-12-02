using System.Text.Json;
using System.Text.Json.Nodes;

namespace De.Hochstaetter.HomeAutomationServer.Services.SolarWeb;

/// <summary>
///     A consumer device as <c>deviceChannels.devices[]</c> of the analysis page lists it: its id (a GUID), the name
///     Solar.web shows for it, and where its meter sits (<c>sub</c>, <c>grid</c>, <c>none</c>).
/// </summary>
public sealed record SolarWebConsumerDevice(string Id, string DisplayName, string MeterLocation)
{
    /// <summary>
    ///     The name the client shows: the display name, and for a sub-meter whose name is a wrapper
    ///     <c>&lt;one word&gt; (&lt;inner&gt;)</c> - <c>Energiezähler (Kühlschrank Küche)</c> is how a sub-meter
    ///     reports - only the inner text. A Wattpilot called <c>Tanke (Garage)</c> keeps its name.
    /// </summary>
    public string Name => SolarWebConsumersParser.DeviceName(DisplayName, MeterLocation);
}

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
///         Normalised: a series is matched to its device by the device part of its name
///         (<c>"&lt;channel&gt; | &lt;device&gt;"</c>, exactly, ordinal) against the devices' display names; its id
///         becomes the device's GUID and its name the device's <see cref="SolarWebConsumerDevice.Name" />. A series
///         that matches no device keeps the part of its id after the first <c>_</c> (the prefix is the channel and
///         differs per interval) and the device part of its name as it is. Every device asked for that has no series
///         - Solar.web sends none for a device without data in the period - gets an empty one, so a client always sees
///         the whole set of consumers. The values are turned positive (Solar.web sends consumption negative); colour
///         and index go, because Solar.web hands them out by position per request; <c>isPremiumFeature</c>, which
///         Solar.web sets on every analysis answer, is not a lock here and is cleared; the sum loses its minus.
///     </para>
/// </remarks>
public static partial class SolarWebConsumersParser
{
    /// <summary>The consumer devices in <c>deviceChannels.devices[]</c>, in the order Solar.web lists them.</summary>
    public static IReadOnlyList<SolarWebConsumerDevice> ConsumerDevices(string json)
    {
        var root = JsonNode.Parse(json) as JsonObject ?? throw new InvalidDataException("Solar.web answered no JSON object");

        if (root["deviceChannels"]?["devices"] is not JsonArray devices)
        {
            return [];
        }

        return devices
            .OfType<JsonObject>()
            .Where(IsConsumer)
            .Select(d => new SolarWebConsumerDevice(String(d["deviceId"]) ?? string.Empty, String(d["displayName"]) ?? string.Empty, String(d["meterLocation"]) ?? string.Empty))
            .Where(d => d.Id.Length > 0)
            .DistinctBy(d => d.Id, StringComparer.Ordinal)
            .ToList();
    }

    /// <summary>
    ///     The consumers chart of the answer to a request for <paramref name="devices" />, normalised as the remarks of
    ///     the class say. An answer with <c>specialView: "error"</c> to a request that names devices is a failure and
    ///     not an empty chart: <see cref="InvalidDataException" />.
    /// </summary>
    public static SolarWebChart Parse(string json, string pvSystemId, SolarWebInterval interval, DateOnly period, DateTime fetchedUtc, IReadOnlyList<SolarWebConsumerDevice> devices)
    {
        if (devices.Count > 0 && IsError(json))
        {
            throw new InvalidDataException($"Solar.web answered specialView \"error\" to the consumers of {interval} {period:yyyy-MM-dd}");
        }

        var chart = SolarWebChartParser.Parse(json, pvSystemId, interval, SolarWebView.Consumers, period, fetchedUtc);
        chart.IsPremiumFeature = false;
        chart.SumValue = chart.SumValue.TrimStart().TrimStart('-');
        var unmatched = devices.ToList();

        foreach (var series in chart.Series)
        {
            var deviceName = DevicePart(series.Name);
            var device = unmatched.FirstOrDefault(d => string.Equals(d.DisplayName, deviceName, StringComparison.Ordinal));

            if (device != null)
            {
                unmatched.Remove(device);
                series.Id = device.Id;
                series.Name = device.Name;
            }
            else
            {
                series.Id = DeviceId(series.Id);
                series.Name = deviceName;
            }

            series.ChartType = "column";
            series.Color = null;
            series.Index = null;

            foreach (var point in series.Points)
            {
                // No -0: a zero is a zero.
                point.Value = point.Value is { } value and not 0 ? -value : point.Value;
            }
        }

        // A device without data in the period has no series at Solar.web; here it has an empty one.
        var unit = chart.Series.Select(s => s.Unit).FirstOrDefault(u => u.Length > 0) ?? "kWh";
        chart.Series.AddRange(unmatched.Select(d => new SolarWebSeries { Id = d.Id, Name = d.Name, Unit = unit, ChartType = "column" }));
        return chart;
    }

    /// <summary>Whether Solar.web answered <c>specialView: "error"</c>: no chart, which is what it says to a month, a year or the whole history without <c>devices=</c>.</summary>
    public static bool IsError(string json)
    {
        var root = JsonNode.Parse(json) as JsonObject ?? throw new InvalidDataException("Solar.web answered no JSON object");
        return string.Equals(String(root["specialView"]), "error", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>The part of a series id after the first <c>_</c>: <c>99_92E6P1flk0O0puwV_bl_fA</c> is <c>92E6P1flk0O0puwV_bl_fA</c>.</summary>
    public static string DeviceId(string seriesId)
    {
        var separator = seriesId.IndexOf('_', StringComparison.Ordinal);
        return separator < 0 ? seriesId : seriesId[(separator + 1)..];
    }

    /// <summary>The device part of a series name, <c>"&lt;channel&gt; | &lt;device&gt;"</c>, trimmed.</summary>
    public static string DevicePart(string seriesName)
    {
        var separator = seriesName.IndexOf(" | ", StringComparison.Ordinal);
        return (separator < 0 ? seriesName : seriesName[(separator + 3)..]).Trim();
    }

    /// <summary>
    ///     The name of a device as the client shows it: for a sub-meter (<paramref name="meterLocation" /> <c>sub</c>)
    ///     whose display name is a wrapper <c>&lt;one word&gt; (&lt;inner&gt;)</c> the inner text, otherwise the
    ///     display name as it is.
    /// </summary>
    public static string DeviceName(string displayName, string meterLocation)
    {
        var name = displayName.Trim();

        if (!string.Equals(meterLocation, "sub", StringComparison.OrdinalIgnoreCase))
        {
            return name;
        }

        var match = WrapperPattern().Match(name);
        return match.Success ? match.Groups["inner"].Value.Trim() : name;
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
