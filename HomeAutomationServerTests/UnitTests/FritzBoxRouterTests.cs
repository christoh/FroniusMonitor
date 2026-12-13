using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using De.Hochstaetter.FritzBox.Http;
using De.Hochstaetter.FritzBox.Internet;
using De.Hochstaetter.FritzBox.SmartHome;
using De.Hochstaetter.FritzBox.Tr064;
using De.Hochstaetter.Fronius.Models;
using De.Hochstaetter.Fronius.Models.Settings;
using De.Hochstaetter.HomeAutomationServerTests.UnitTests.Fakes;
using static De.Hochstaetter.HomeAutomationServerTests.UnitTests.Fakes.FritzBoxRouterFixtures;

namespace De.Hochstaetter.HomeAutomationServerTests.UnitTests;

/// <summary>
/// The box itself (<see cref="FritzBoxRouter"/>): its name and its public addresses from the UPnP IGD on port 49000
/// (<see cref="IgdClient"/>), what it is from <c>jason_boxinfo.xml</c> (<see cref="FritzBoxHttpClient.GetBoxInfoAsync"/>),
/// and the two put together by <see cref="FritzBoxSmartHomeService.GetRouter"/> - all of it without a login. The
/// addresses are from the ranges reserved for documentation; the shapes of the answers are those of the box in
/// Neufahrn (FRITZ!Box 5690 Pro, FRITZ!OS 8.51), read on 2026-12-13.
/// </summary>
public sealed class FritzBoxRouterTests
{
    private const string ControlPath = "/igdupnp/control/WANIPConn1";

    #region IgdClient

    [Fact]
    public async Task The_name_and_both_public_addresses_come_from_the_IGD_on_port_49000_of_the_box_s_host_over_http()
    {
        var igd = new FakeIgd();
        using var client = new IgdClient(new Uri("https://fritz.box:8443/"), TimeSpan.FromSeconds(5), igd);

        var status = await client.GetInternetStatusAsync(TestContext.Current.CancellationToken);

        Assert.Equal(new Uri("http://fritz.box:49000/"), client.BaseUri);
        Assert.Equal("FB5690-Fiber", status.FriendlyName);
        Assert.Equal(IPAddress.Parse(Ipv4), status.PublicIpv4Address);
        Assert.Equal(IPAddress.Parse(Ipv6), status.PublicIpv6Address);

        Assert.Equal<string>(
        [
            "GET http://fritz.box:49000/igddesc.xml",
            $"POST http://fritz.box:49000{ControlPath} \"{IgdClient.WanIpConnection}#GetExternalIPAddress\"",
            $"POST http://fritz.box:49000{ControlPath} \"{IgdClient.WanIpConnection}#X_AVM_DE_GetExternalIPv6Address\"",
        ], igd.Requests.Select(r => r.Line));
    }

    [Fact]
    public async Task The_actions_go_to_the_control_address_the_description_names()
    {
        var igd = new FakeIgd { Description = FakeIgd.DescriptionOf("FB5690-Fiber", "/upnp/control/wanipconnection1") };
        using var client = new IgdClient(FakeFritzBox.BaseUri, TimeSpan.FromSeconds(5), igd);

        await client.GetInternetStatusAsync(TestContext.Current.CancellationToken);

        Assert.All(igd.Requests.Where(r => r.Method == HttpMethod.Post), r => Assert.Equal("/upnp/control/wanipconnection1", r.Uri.AbsolutePath));
    }

    [Theory]
    [InlineData("", "")]
    [InlineData("0.0.0.0", "::")]
    [InlineData(" ", " ")]
    public async Task An_address_the_connection_does_not_have_is_none(string ipv4, string ipv6)
    {
        var igd = new FakeIgd { Ipv4 = ipv4, Ipv6 = ipv6 };
        using var client = new IgdClient(FakeFritzBox.BaseUri, TimeSpan.FromSeconds(5), igd);

        var status = await client.GetInternetStatusAsync(TestContext.Current.CancellationToken);

        Assert.Null(status.PublicIpv4Address);
        Assert.Null(status.PublicIpv6Address);
        Assert.Equal("FB5690-Fiber", status.FriendlyName);
    }

    [Theory]
    [InlineData("203.0.113.7", AddressFamily.InterNetwork, "203.0.113.7")]
    [InlineData(" 203.0.113.7 ", AddressFamily.InterNetwork, "203.0.113.7")]
    [InlineData("2001:db8::1", AddressFamily.InterNetworkV6, "2001:db8::1")]
    [InlineData("2001:DB8:0:0:0:0:0:1", AddressFamily.InterNetworkV6, "2001:db8::1")]
    [InlineData("2001:db8::1", AddressFamily.InterNetwork, null)]
    [InlineData("203.0.113.7", AddressFamily.InterNetworkV6, null)]
    [InlineData("0.0.0.0", AddressFamily.InterNetwork, null)]
    [InlineData("::", AddressFamily.InterNetworkV6, null)]
    [InlineData("not an address", AddressFamily.InterNetwork, null)]
    [InlineData(null, AddressFamily.InterNetwork, null)]
    public void Only_a_specified_address_of_the_family_asked_for_is_an_address(string? text, AddressFamily family, string? expected)
    {
        Assert.Equal(expected, IgdClient.ParseAddress(text, family)?.ToString());
    }

    [Theory]
    [InlineData(HttpStatusCode.NotFound)]
    [InlineData(HttpStatusCode.Forbidden)]
    public async Task An_IGD_that_does_not_answer_is_reported_with_the_setting_it_needs(HttpStatusCode status)
    {
        var igd = new FakeIgd { DescriptionStatus = status };
        using var client = new IgdClient(FakeFritzBox.BaseUri, TimeSpan.FromSeconds(5), igd);

        var exception = await Assert.ThrowsAsync<HttpRequestException>(() => client.GetInternetStatusAsync(TestContext.Current.CancellationToken));

        Assert.Equal(status, exception.StatusCode);
        Assert.Contains("http://192.168.44.11:49000/", exception.Message, StringComparison.Ordinal);
        Assert.Contains("Transmit status information over UPnP", exception.Message, StringComparison.Ordinal);
        Assert.Single(igd.Requests);
    }

    [Fact]
    public async Task A_description_without_a_WANIPConnection_is_invalid()
    {
        var igd = new FakeIgd { Description = FakeIgd.DescriptionOf("FB5690-Fiber", controlPath: null) };
        using var client = new IgdClient(FakeFritzBox.BaseUri, TimeSpan.FromSeconds(5), igd);

        await Assert.ThrowsAsync<InvalidDataException>(() => client.GetInternetStatusAsync(TestContext.Current.CancellationToken));
        Assert.Single(igd.Requests);
    }

    [Fact]
    public async Task A_description_that_is_not_XML_is_invalid()
    {
        var igd = new FakeIgd { Description = "<html><body>Oops" };
        using var client = new IgdClient(FakeFritzBox.BaseUri, TimeSpan.FromSeconds(5), igd);

        await Assert.ThrowsAsync<InvalidDataException>(() => client.GetInternetStatusAsync(TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task A_UPnP_error_of_one_action_leaves_that_address_out_and_keeps_the_other()
    {
        var igd = new FakeIgd { Ipv6Fault = (401, "Invalid Action") };
        using var client = new IgdClient(FakeFritzBox.BaseUri, TimeSpan.FromSeconds(5), igd);

        var status = await client.GetInternetStatusAsync(TestContext.Current.CancellationToken);

        Assert.Equal(IPAddress.Parse(Ipv4), status.PublicIpv4Address);
        Assert.Null(status.PublicIpv6Address);
        Assert.Equal(Name, status.FriendlyName);
    }

    [Fact]
    public async Task An_IGD_that_does_not_answer_in_time_is_reported_with_the_setting_it_needs()
    {
        var igd = new FakeIgd { DescriptionDelay = TimeSpan.FromSeconds(10) };
        using var client = new IgdClient(FakeFritzBox.BaseUri, TimeSpan.FromMilliseconds(100), igd);

        var exception = await Assert.ThrowsAsync<HttpRequestException>(() => client.GetInternetStatusAsync(TestContext.Current.CancellationToken));

        Assert.Contains("Transmit status information over UPnP", exception.Message, StringComparison.Ordinal);
        Assert.IsAssignableFrom<OperationCanceledException>(exception.InnerException);
    }
    #endregion

    #region jason_boxinfo.xml

    [Fact]
    public async Task The_box_info_names_the_model_the_serial_number_and_the_FRITZ_OS_version_without_a_login()
    {
        var box = new FakeBox();
        using var http = new FritzBoxHttpClient(new FritzBoxHttpClientOptions { BaseUri = FakeFritzBox.BaseUri, Password = "secret" }, null, box);

        var info = await http.GetBoxInfoAsync(TestContext.Current.CancellationToken);

        Assert.Equal(new FritzBoxInfo(Model, SerialNumber, new Version(8, 51)), info);
        Assert.Empty(box.LoginGets);
        Assert.Empty(box.LoginPosts);
    }

    [Fact]
    public async Task What_the_box_info_does_not_say_is_none()
    {
        var box = new FakeBox { BoxInfo = """<j:BoxInfo xmlns:j="http://jason.avm.de/updatecheck/"><j:Version>no version</j:Version><j:Serial> </j:Serial></j:BoxInfo>""" };
        using var http = new FritzBoxHttpClient(new FritzBoxHttpClientOptions { BaseUri = FakeFritzBox.BaseUri, Password = "secret" }, null, box);

        var info = await http.GetBoxInfoAsync(TestContext.Current.CancellationToken);

        Assert.Equal(new FritzBoxInfo(null, null, null), info);
    }

    #endregion

    #region FritzBoxSmartHomeService.GetRouter

    [Fact]
    public async Task GetRouter_puts_the_box_info_and_the_IGD_together_without_a_login()
    {
        var box = new FakeBox();
        var igd = new FakeIgd();
        using var service = CreateService(box, igd);

        var router = await service.GetRouter(TestContext.Current.CancellationToken);

        Assert.Equal(FritzBoxRouter.AvmManufacturer, router.Manufacturer);
        Assert.Equal("FRITZ!Box 5690 Pro", router.Model);
        Assert.Equal(SerialNumber, router.SerialNumber);
        Assert.Equal("FB5690-Fiber", router.DisplayName);
        Assert.True(router.IsPresent);
        Assert.Equal(Ipv4, router.PublicIpv4Address);
        Assert.Equal(Ipv6, router.PublicIpv6Address);
        Assert.Equal(RouterId, ((IHaveUniqueId)router).Id);

        Assert.Empty(box.LoginGets);
        Assert.Empty(box.LoginPosts);
        Assert.Equal([$"GET {FakeFritzBox.BoxInfoPath}"], box.Requests.Select(c => c.Line));
    }

    [Fact]
    public async Task A_box_without_a_name_in_the_IGD_is_called_after_its_model()
    {
        using var service = CreateService(new FakeBox(), new FakeIgd { Description = FakeIgd.DescriptionOf(friendlyName: null, ControlPath) });

        var router = await service.GetRouter(TestContext.Current.CancellationToken);

        Assert.Equal("FRITZ!Box 5690 Pro", router.DisplayName);
    }

    [Fact]
    public async Task A_box_without_a_serial_number_cannot_be_told_apart_and_is_refused()
    {
        var igd = new FakeIgd();
        using var service = CreateService(new FakeBox { BoxInfo = FakeBox.BoxInfoOf(serial: null) }, igd);

        await Assert.ThrowsAsync<InvalidDataException>(() => service.GetRouter(TestContext.Current.CancellationToken));
        Assert.Empty(igd.Requests);
    }

    [Fact]
    public async Task A_box_without_a_model_would_change_its_id_and_is_refused()
    {
        var igd = new FakeIgd();
        using var service = CreateService(new FakeBox { BoxInfo = FakeBox.BoxInfoOf(SerialNumber, model: null) }, igd);

        await Assert.ThrowsAsync<InvalidDataException>(() => service.GetRouter(TestContext.Current.CancellationToken));
        Assert.Empty(igd.Requests);
    }

    [Fact]
    public async Task A_box_without_box_info_is_refused()
    {
        using var service = CreateService(new FakeBox { BoxInfoStatus = HttpStatusCode.NotFound }, new FakeIgd());

        await Assert.ThrowsAsync<InvalidDataException>(() => service.GetRouter(TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task The_IGD_client_is_made_once_per_connection_for_its_host_and_let_go_of_with_it()
    {
        var igds = new List<(Uri BoxUri, FakeIgd Handler)>();
        using var service = new FritzBoxSmartHomeService(NullLoggerFactory.Instance, options => new FritzBoxHttpClient(options, null, new FakeBox()), boxUri =>
        {
            var handler = new FakeIgd();
            igds.Add((boxUri, handler));
            return new IgdClient(boxUri, TimeSpan.FromSeconds(5), handler);
        })
        {
            Connection = Connection("http://192.168.44.11"),
        };

        await service.GetRouter(TestContext.Current.CancellationToken);
        await service.GetRouter(TestContext.Current.CancellationToken);

        var first = Assert.Single(igds);
        Assert.Equal(new Uri("http://192.168.44.11/"), first.BoxUri);
        Assert.Equal(0, first.Handler.Disposals);

        service.Connection = Connection("http://192.168.178.1");
        await service.GetRouter(TestContext.Current.CancellationToken);

        Assert.Equal(2, igds.Count);
        Assert.Equal(new Uri("http://192.168.178.1/"), igds[1].BoxUri);
        Assert.Equal(1, first.Handler.Disposals);

        service.Dispose();

        Assert.Equal(1, igds[1].Handler.Disposals);
    }

    [Fact]
    public async Task The_smart_home_alone_makes_no_IGD_client()
    {
        var made = 0;
        using var service = new FritzBoxSmartHomeService(NullLoggerFactory.Instance, options => new FritzBoxHttpClient(options, null, new FakeBox()), boxUri =>
        {
            made++;
            return new IgdClient(boxUri, TimeSpan.FromSeconds(5), new FakeIgd());
        })
        {
            Connection = Connection(FakeFritzBox.BaseUrl),
        };

        await service.FritzBoxLogin(TestContext.Current.CancellationToken);
        service.Dispose();

        Assert.Equal(0, made);
    }

    #endregion

    #region The model

    [Fact]
    public void CopyFrom_takes_every_value_a_client_sees()
    {
        var source = Router();
        var target = new FritzBoxRouter();
        var announced = new List<string?>();
        target.PropertyChanged += (_, e) => announced.Add(e.PropertyName);

        target.CopyFrom(source);

        // As JSON, because that is what a client gets and what the collector compares: a property added to the model
        // and forgotten in CopyFrom fails here.
        Assert.Equal(JsonSerializer.Serialize(source), JsonSerializer.Serialize(target));

        // One notification for all of them, which is what the dashboard card listens to.
        Assert.Equal([string.Empty], announced);
    }

    [Fact]
    public void The_box_travels_to_a_client_unchanged()
    {
        var router = Router(ipv6: null);

        // What the server's controllers and the client have in common (Program.cs, WebClientService, UpdateService):
        // the web defaults, nulls left out, read-only properties ignored.
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web)
        {
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
            IgnoreReadOnlyProperties = true,
            IgnoreReadOnlyFields = true,
        };

        var received = JsonSerializer.Deserialize<FritzBoxRouter>(JsonSerializer.Serialize(router, options), options)!;

        Assert.Equal(JsonSerializer.Serialize(router), JsonSerializer.Serialize(received));
        Assert.Null(received.PublicIpv6Address);
    }
    #endregion

    private static FritzBoxSmartHomeService CreateService(FakeBox box, FakeIgd igd) => new(NullLoggerFactory.Instance, options => new FritzBoxHttpClient(options, null, box), boxUri => new IgdClient(boxUri, TimeSpan.FromSeconds(5), igd))
    {
        Connection = Connection(FakeFritzBox.BaseUrl),
    };

    private static WebConnection Connection(string baseUrl) => new() { BaseUrl = baseUrl, UserName = "smarthome", Password = "secret" };

    /// <summary>The web interface of the box, as far as it is asked for the box itself: <c>jason_boxinfo.xml</c>.</summary>
    private sealed class FakeBox : FakeFritzBox
    {
        public string BoxInfo { get; init; } = BoxInfoOf(SerialNumber);

        public HttpStatusCode BoxInfoStatus { get; init; } = HttpStatusCode.OK;

        /// <summary>What the box in Neufahrn answers, with another serial number. A <see langword="null"/> leaves its element out.</summary>
        public static string BoxInfoOf(string? serial, string? model = Model) =>
            $"""<j:BoxInfo xmlns:j="http://jason.avm.de/updatecheck/">{Element("Name", model)}<j:HW>279</j:HW><j:Version>279.08.51</j:Version><j:Revision>137971</j:Revision>{Element("Serial", serial)}<j:OEM>avm</j:OEM><j:Lang>de</j:Lang></j:BoxInfo>""";

        private static string Element(string name, string? value) => value == null ? string.Empty : $"<j:{name}>{value}</j:{name}>";

        protected override HttpResponseMessage Answer(FakeFritzBoxCall call, int number) =>
            call.Method == HttpMethod.Get && call.IsBoxInfo
                ? Reply(BoxInfoStatus, BoxInfo, "text/xml")
                : throw new InvalidOperationException($"The fake box knows nothing about {call.Line}");
    }

    /// <summary>
    /// The box's UPnP IGD: its description and the two actions of WANIPConnection that are asked for, in the shapes the
    /// box in Neufahrn answers with. Records every request, with its SOAP action.
    /// </summary>
    private sealed class FakeIgd : HttpMessageHandler
    {
        private readonly Lock gate = new();
        private readonly List<IgdRequest> requests = [];
        private int disposals;

        public string Description { get; init; } = DescriptionOf("FB5690-Fiber", ControlPath);

        public HttpStatusCode DescriptionStatus { get; init; } = HttpStatusCode.OK;

        /// <summary>How long the description takes, for a box that does not answer in time.</summary>
        public TimeSpan DescriptionDelay { get; init; }

        public string Ipv4 { get; init; } = FritzBoxRouterFixtures.Ipv4;

        public string Ipv6 { get; init; } = FritzBoxRouterFixtures.Ipv6;

        /// <summary>A UPnP error the IPv6 action is answered with instead of the address.</summary>
        public (int Code, string Description)? Ipv6Fault { get; init; }

        public int Disposals => Volatile.Read(ref disposals);

        public IReadOnlyList<IgdRequest> Requests
        {
            get
            {
                lock (gate)
                {
                    return [.. requests];
                }
            }
        }

        /// <summary>
        /// The description as the box writes it, shortened: the gateway, its WAN device and that one's connection
        /// device, each with a name of its own, so that a test sees which name is taken. Without a control path the
        /// connection device has no WANIPConnection.
        /// </summary>
        public static string DescriptionOf(string? friendlyName, string? controlPath) => $"""
            <?xml version="1.0"?>
            <root xmlns="urn:schemas-upnp-org:device-1-0">
            <specVersion><major>1</major><minor>0</minor></specVersion>
            <device>
            <deviceType>urn:schemas-upnp-org:device:InternetGatewayDevice:1</deviceType>
            {(friendlyName == null ? string.Empty : $"<friendlyName>{friendlyName}</friendlyName>")}
            <manufacturer>FRITZ! GmbH</manufacturer>
            <modelName>FRITZ!Box 5690 Pro</modelName>
            <serviceList><service><serviceType>urn:schemas-any-com:service:Any:1</serviceType><controlURL>/igdupnp/control/any</controlURL></service></serviceList>
            <deviceList><device>
            <deviceType>urn:schemas-upnp-org:device:WANDevice:1</deviceType>
            <friendlyName>WANDevice - FB5690-Fiber</friendlyName>
            <serviceList><service><serviceType>urn:schemas-upnp-org:service:WANCommonInterfaceConfig:1</serviceType><controlURL>/igdupnp/control/WANCommonIFC1</controlURL></service></serviceList>
            <deviceList><device>
            <deviceType>urn:schemas-upnp-org:device:WANConnectionDevice:1</deviceType>
            <friendlyName>WANConnectionDevice - FB5690-Fiber</friendlyName>
            {(controlPath == null ? string.Empty : $"<serviceList><service><serviceType>{IgdClient.WanIpConnection}</serviceType><serviceId>urn:upnp-org:serviceId:WANIPConn1</serviceId><controlURL>{controlPath}</controlURL></service></serviceList>")}
            </device></deviceList>
            </device></deviceList>
            </device>
            </root>
            """;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var soapAction = request.Headers.TryGetValues("SOAPACTION", out var values) ? string.Join(", ", values) : null;
            var body = request.Content == null ? string.Empty : await request.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);

            lock (gate)
            {
                requests.Add(new IgdRequest(request.Method, request.RequestUri!, soapAction, body));
            }

            if (request.Method == HttpMethod.Get && request.RequestUri!.AbsolutePath == "/" + IgdClient.DescriptionPath)
            {
                if (DescriptionDelay > TimeSpan.Zero)
                {
                    await Task.Delay(DescriptionDelay, cancellationToken).ConfigureAwait(false);
                }

                return Reply(DescriptionStatus, Description);
            }

            if (request.Method != HttpMethod.Post || soapAction == null)
            {
                throw new InvalidOperationException($"The fake IGD knows nothing about {request.Method} {request.RequestUri}");
            }

            return soapAction switch
            {
                $"\"{IgdClient.WanIpConnection}#GetExternalIPAddress\"" => Reply(HttpStatusCode.OK, Response("GetExternalIPAddress", $"<NewExternalIPAddress>{Ipv4}</NewExternalIPAddress>")),
                $"\"{IgdClient.WanIpConnection}#X_AVM_DE_GetExternalIPv6Address\"" when Ipv6Fault is { } fault => Reply(HttpStatusCode.InternalServerError, Fault(fault.Code, fault.Description)),
                $"\"{IgdClient.WanIpConnection}#X_AVM_DE_GetExternalIPv6Address\"" => Reply(HttpStatusCode.OK, Response("X_AVM_DE_GetExternalIPv6Address", $"<NewExternalIPv6Address>{Ipv6}</NewExternalIPv6Address><NewPrefixLength>64</NewPrefixLength><NewValidLifetime>258363</NewValidLifetime><NewPreferedLifetime>171963</NewPreferedLifetime>")),
                _ => throw new InvalidOperationException($"The fake IGD knows no action {soapAction}"),
            };
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                Interlocked.Increment(ref disposals);
            }

            base.Dispose(disposing);
        }

        private static HttpResponseMessage Reply(HttpStatusCode status, string xml) => new(status) { Content = new StringContent(xml, Encoding.UTF8, "text/xml") };

        private static string Response(string action, string arguments) =>
            $"""<?xml version="1.0"?><s:Envelope xmlns:s="http://schemas.xmlsoap.org/soap/envelope/" s:encodingStyle="http://schemas.xmlsoap.org/soap/encoding/"><s:Body><u:{action}Response xmlns:u="{IgdClient.WanIpConnection}">{arguments}</u:{action}Response></s:Body></s:Envelope>""";

        private static string Fault(int code, string description) =>
            $"""<?xml version="1.0"?><s:Envelope xmlns:s="http://schemas.xmlsoap.org/soap/envelope/"><s:Body><s:Fault><faultcode>s:Client</faultcode><faultstring>UPnPError</faultstring><detail><UPnPError xmlns="urn:schemas-upnp-org:control-1-0"><errorCode>{code}</errorCode><errorDescription>{description}</errorDescription></UPnPError></detail></s:Fault></s:Body></s:Envelope>""";
    }

    /// <summary>One request to <see cref="FakeIgd"/>.</summary>
    private sealed record IgdRequest(HttpMethod Method, Uri Uri, string? SoapAction, string Body)
    {
        /// <summary>The method and the address, and the SOAP action of a POST, as in <c>POST http://…/igdupnp/control/WANIPConn1 "urn:…#GetExternalIPAddress"</c>.</summary>
        public string Line => SoapAction == null ? $"{Method} {Uri}" : $"{Method} {Uri} {SoapAction}";
    }
}
