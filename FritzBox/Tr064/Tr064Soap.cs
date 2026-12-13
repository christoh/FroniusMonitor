namespace De.Hochstaetter.FritzBox.Tr064;

/// <summary>
/// Builds TR-064 SOAP requests and reads the answers - the envelope and its parsing on their own, so that both can be
/// tested without a box, and the HTTP request and response around them, which <see cref="Tr064Client"/> and the box's
/// UPnP IGD (<see cref="Internet.IgdClient"/>) share. The client keeps the sending and the login.
/// </summary>
public static class Tr064Soap
{
    private static readonly XNamespace soapEnvelope = "http://schemas.xmlsoap.org/soap/envelope/";
    private static readonly XNamespace avm = "avm.de";

    /// <summary>
    /// The SOAP envelope for <paramref name="action"/> of <paramref name="serviceType"/>.
    /// </summary>
    /// <param name="secondFactorToken">
    /// The token of a second factor process the action belongs to, sent in the SOAP header, or <see langword="null"/>.
    /// </param>
    public static string CreateRequest(string serviceType, string action, IEnumerable<KeyValuePair<string, string>> arguments, string? secondFactorToken = null)
    {
        XNamespace service = serviceType;

        var header = secondFactorToken == null
            ? null
            : new XElement
            (
                soapEnvelope + "Header",
                new XElement
                (
                    avm + "token",
                    new XAttribute(XNamespace.Xmlns + "avm", avm.NamespaceName),
                    new XAttribute(soapEnvelope + "mustUnderstand", "1"),
                    secondFactorToken
                )
            );

        var envelope = new XElement
        (
            soapEnvelope + "Envelope",
            new XAttribute(XNamespace.Xmlns + "s", soapEnvelope.NamespaceName),
            new XAttribute(soapEnvelope + "encodingStyle", "http://schemas.xmlsoap.org/soap/encoding/"),
            header,
            new XElement
            (
                soapEnvelope + "Body",
                new XElement
                (
                    service + action,
                    new XAttribute(XNamespace.Xmlns + "u", serviceType),
                    arguments.Select(argument => new XElement(argument.Key, argument.Value))
                )
            )
        );

        return """<?xml version="1.0" encoding="utf-8"?>""" + envelope.ToString(SaveOptions.DisableFormatting);
    }

    /// <summary>
    /// The HTTP request that calls <paramref name="action"/> of <paramref name="serviceType"/> at
    /// <paramref name="controlUri"/>. TR-064 (<see cref="Tr064Client"/>) and the box's UPnP IGD
    /// (<see cref="Internet.IgdClient"/>) speak the same SOAP, so both build their requests here.
    /// </summary>
    public static HttpRequestMessage CreateHttpRequest(Uri controlUri, string serviceType, string action, IEnumerable<KeyValuePair<string, string>> arguments, string? secondFactorToken = null)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, controlUri)
        {
            Content = new StringContent(CreateRequest(serviceType, action, arguments, secondFactorToken), Encoding.UTF8, "text/xml"),
        };

        request.Headers.TryAddWithoutValidation("SOAPACTION", $"\"{serviceType}#{action}\"");
        return request;
    }

    /// <summary>
    /// The output arguments of the answer to <paramref name="action"/>, by name, from the HTTP response. A SOAP fault
    /// comes with status 500 and is turned into a <see cref="Tr064Exception"/>; any other error status is thrown as it is.
    /// </summary>
    /// <exception cref="Tr064Exception">The answer is a SOAP fault.</exception>
    /// <exception cref="HttpRequestException">The answer has an error status and is no SOAP fault.</exception>
    public static async Task<IReadOnlyDictionary<string, string>> ReadResponseAsync(HttpResponseMessage response, string action, CancellationToken token)
    {
        var xml = await response.Content.ReadAsStringAsync(token).ConfigureAwait(false);

        if (!response.IsSuccessStatusCode && response.StatusCode != HttpStatusCode.InternalServerError)
        {
            response.EnsureSuccessStatusCode();
        }

        return ParseResponse(xml, action);
    }

    /// <summary>
    /// The output arguments of the answer to <paramref name="action"/>, by name.
    /// </summary>
    /// <exception cref="Tr064Exception">The answer is a SOAP fault.</exception>
    /// <exception cref="InvalidDataException">The answer is neither a fault nor the response to <paramref name="action"/>.</exception>
    public static IReadOnlyDictionary<string, string> ParseResponse(string xml, string action)
    {
        var body = XDocument.Parse(xml).Root?.Element(soapEnvelope + "Body") ?? throw new InvalidDataException($"The answer to {action} has no SOAP body");

        if (body.Element(soapEnvelope + "Fault") is { } fault)
        {
            var upnpError = fault.Descendants().FirstOrDefault(e => e.Name.LocalName == "UPnPError");
            var errorCode = upnpError?.Elements().FirstOrDefault(e => e.Name.LocalName == "errorCode")?.Value;
            var errorDescription = upnpError?.Elements().FirstOrDefault(e => e.Name.LocalName == "errorDescription")?.Value;

            throw new Tr064Exception
            (
                action,
                int.TryParse(errorCode, NumberStyles.Integer, CultureInfo.InvariantCulture, out var code) ? code : -1,
                errorDescription ?? fault.Elements().FirstOrDefault(e => e.Name.LocalName == "faultstring")?.Value
            );
        }

        var response = body.Elements().FirstOrDefault(e => e.Name.LocalName == action + "Response") ??
                       throw new InvalidDataException($"The answer to {action} has no {action}Response");

        return response.Elements().ToDictionary(e => e.Name.LocalName, e => e.Value);
    }

    /// <summary>TR-064 writes booleans as 0 and 1.</summary>
    public static bool ParseBoolean(string value) => value is "1" || value.Equals("true", StringComparison.OrdinalIgnoreCase);

    /// <summary>TR-064 writes booleans as 0 and 1.</summary>
    public static string FormatBoolean(bool value) => value ? "1" : "0";
}
