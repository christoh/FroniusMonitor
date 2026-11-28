using System.Globalization;
using De.Hochstaetter.Fronius.Models.Charging;
using De.Hochstaetter.Fronius.Models.Settings;
using De.Hochstaetter.Fronius.Models.ToshibaAc;
using De.Hochstaetter.HomeAutomationServer.Models;
using De.Hochstaetter.HomeAutomationServer.Models.Authorization;
using De.Hochstaetter.HomeAutomationServer.Models.Settings;

namespace De.Hochstaetter.HomeAutomationServerTests.UnitTests;

/// <summary>
/// The way in and out of the server's <c>Settings.xml</c> for its settings dialog: everything that is setup
/// reaches the dialog and comes back, the two things that are not setup - the users and the Toshiba session -
/// survive a write they are not part of, and a value the server cannot run with changes nothing.
/// </summary>
public sealed class ServerSettingsTests : IDisposable
{
    private readonly string fileName = Path.Combine(Path.GetTempPath(), $"ServerSettingsTests-{Guid.NewGuid():N}.xml");

    public void Dispose() => File.Delete(fileName);

    private static Settings Full() => new()
    {
        ServerIpAddress = "192.168.178.5",
        ServerPort = 502,
        FritzBoxConnections = [new WebConnection { BaseUrl = "https://fritz.box", UserName = "box", Password = "box-pw", CertificateFingerprint = "AB:CD" }],
        WattPilotConnections = [new WebConnection { BaseUrl = "ws://wattpilot", Password = "wp-pw" }],
        Gen24Connections = [new WebConnection { BaseUrl = "http://inverter", UserName = "customer", Password = "gen24-pw" }],
        ModbusMappings = [new ModbusMapping { ModbusAddress = 3, SerialNumber = "12345", Phase = 2 }],
        SunSpecClients = [new ModbusConnection { HostName = "meter", Port = 1502, ModbusAddress = 7 }],
        Gen24DataCollector = new Gen24DataCollectorParameters { RefreshRate = TimeSpan.FromSeconds(2), ConfigRefreshRate = TimeSpan.FromMinutes(9), LogDirectory = "/srv/log" },
        EnableGuestAccount = false,
        Authentication = new AuthenticationSettings { BearerTokenLifetimeMinutes = 45, EnableBasicAuthentication = true },
        WebServerSettings = new WebServerSettings { Urls = ["http://*:8080"], TrustedProxies = ["192.168.44.0/24"] },
        ToshibaHvac = new ToshibaHvacSettings
        {
            UserName = "ac@example.com",
            Password = "ac-pw",
            MappingRefreshMinutes = 12,
            Session = new ToshibaHvacSession { AccessToken = "session-token" },
            SessionTime = new DateTime(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc),
        },
        EnergyData = new EnergyDataSettings
        {
            Bearer = "awattar-bearer",
            PostalCode = "85375",
            GridOperatorId = "9901068000001",
            SurchargeCentsPerKiloWattHour = 2.25m,
            VatRatePercent = 20,
            PriceRegion = AwattarCountry.Austria,
            DwdStationId = "10863",
            TimeZoneId = "Europe/Vienna",
        },
        SolarWeb = new SolarWebSettings { UserName = "you@example.com", Password = "sw-pw", PvSystemId = "pv-1", RefreshMinutes = 7, TimeZoneId = "Europe/Berlin" },
        Ipv4Watchdog = new Ipv4WatchdogSettings { BaseUrl = "http://fritz.box", UserName = "watch", Password = "wd-pw", PublicAddress = "203.0.113.7", IntervalSeconds = 60, PingCount = 3 },
        Users = [TestUsers()],
    };

    private static User TestUsers()
    {
        var user = new User { Username = "admin", Roles = Roles.Administrator };
        user.SetPassword("admin-pw");
        return user;
    }

    [Fact]
    public void Everything_the_file_holds_reaches_the_dialog_and_comes_back()
    {
        var dto = ServerSettingsMapper.ToDto(Full());

        Assert.Equal("192.168.178.5", dto.ServerIpAddress);
        Assert.Equal((ushort)502, dto.ServerPort);
        Assert.Equal("gen24-pw", Assert.Single(dto.Gen24Connections).Password);
        Assert.Equal("box-pw", Assert.Single(dto.FritzBoxConnections).Password);
        Assert.Equal("AB:CD", Assert.Single(dto.FritzBoxConnections).CertificateFingerprint);
        Assert.Equal("wp-pw", Assert.Single(dto.WattPilotConnections).Password);
        Assert.Equal("12345", Assert.Single(dto.ModbusMappings).SerialNumber);
        Assert.Equal((byte)2, Assert.Single(dto.ModbusMappings).Phase);
        Assert.Equal((ushort)1502, Assert.Single(dto.SunSpecClients).Port);
        Assert.Equal(TimeSpan.FromSeconds(2), dto.Gen24DataCollector.RefreshRate);
        Assert.Equal("/srv/log", dto.Gen24DataCollector.LogDirectory);
        Assert.False(dto.EnableGuestAccount);
        Assert.Equal(45, dto.Authentication.BearerTokenLifetimeMinutes);
        Assert.True(dto.Authentication.EnableBasicAuthentication);
        Assert.Equal(["http://*:8080"], dto.WebServerUrls);
        Assert.Equal(["192.168.44.0/24"], dto.TrustedProxies);
        Assert.Equal(12, dto.ToshibaHvac!.MappingRefreshMinutes);
        Assert.Equal(2.25m, dto.EnergyData!.SurchargeCentsPerKiloWattHour);
        Assert.Equal(AwattarCountry.Austria, dto.EnergyData.PriceRegion);
        Assert.Equal("pv-1", dto.SolarWeb!.PvSystemId);
        Assert.Equal("203.0.113.7", dto.Ipv4Watchdog!.PublicAddress);
        Assert.Equal(3, dto.Ipv4Watchdog.PingCount);

        var back = new Settings();
        ServerSettingsMapper.ApplyTo(back, dto);
        back.Save(fileName);
        var loaded = Settings.Load(fileName);

        Assert.Equal("192.168.178.5", loaded.ServerIpAddress);
        Assert.Equal("gen24-pw", Assert.Single(loaded.Gen24Connections).Password);
        Assert.Equal("box-pw", Assert.Single(loaded.FritzBoxConnections).Password);
        Assert.Equal("wp-pw", Assert.Single(loaded.WattPilotConnections).Password);
        Assert.Equal("ac-pw", loaded.ToshibaHvac!.Password);
        Assert.Equal("sw-pw", loaded.SolarWeb!.Password);
        Assert.Equal("wd-pw", loaded.Ipv4Watchdog!.Password);
        Assert.Equal("12345", Assert.Single(loaded.ModbusMappings).SerialNumber);
        Assert.Equal("meter", Assert.Single(loaded.SunSpecClients).HostName);
        Assert.Equal(["http://*:8080"], loaded.WebServerSettings.Urls ?? []);
        Assert.Equal("10863", loaded.EnergyData!.DwdStationId);

        // The passwords are the file's secrets: saved encrypted, never in the clear.
        var xml = File.ReadAllText(fileName);
        Assert.DoesNotContain("gen24-pw", xml);
        Assert.DoesNotContain("box-pw", xml);
        Assert.DoesNotContain("wp-pw", xml);

        // And each one carries the checksum of the password the dialog set, the Gen24 one included.
        Assert.Equal(loaded.Gen24Connections[0].CalculatedChecksum, loaded.Gen24Connections[0].PasswordChecksum);
    }

    [Fact]
    public void A_write_keeps_the_users_and_the_toshiba_session_it_does_not_carry()
    {
        var settings = Full();
        var azureDeviceId = settings.ToshibaHvac!.AzureDeviceId;
        var dto = ServerSettingsMapper.ToDto(settings);

        // Still the same account: a new password, the user name in other case, the address with a slash at its end.
        dto.ToshibaHvac!.Password = "new-ac-pw";
        dto.ToshibaHvac.UserName = "AC@Example.com";
        dto.ToshibaHvac.BaseUrl += "/";

        ServerSettingsMapper.ApplyTo(settings, dto);

        var user = Assert.Single(settings.Users);
        Assert.Equal("admin", user.Username);
        Assert.True(user.Authenticate("admin-pw"));
        Assert.Equal("new-ac-pw", settings.ToshibaHvac!.Password);
        Assert.Equal("session-token", settings.ToshibaHvac.Session!.AccessToken);
        Assert.Equal(azureDeviceId, settings.ToshibaHvac.AzureDeviceId);
        Assert.Equal(new DateTime(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc), settings.ToshibaHvac.SessionTime);
    }

    [Theory]
    [InlineData("other@example.com", null)]
    [InlineData(null, "https://elsewhere.example.com")]
    public void The_session_of_one_toshiba_account_is_not_kept_for_another(string? userName, string? baseUrl)
    {
        // Kept, the server would log the new account in with the old one's token after the restart - no login is
        // made while a stored token works, and it works for months - and show it the old one's air conditioners.
        var settings = Full();
        var azureDeviceId = settings.ToshibaHvac!.AzureDeviceId;
        var dto = ServerSettingsMapper.ToDto(settings);
        dto.ToshibaHvac!.UserName = userName ?? dto.ToshibaHvac.UserName;
        dto.ToshibaHvac.BaseUrl = baseUrl ?? dto.ToshibaHvac.BaseUrl;

        ServerSettingsMapper.ApplyTo(settings, dto);

        Assert.Null(settings.ToshibaHvac!.Session);
        Assert.Equal(default, settings.ToshibaHvac.SessionTime);

        // The device id names this installation, not the account, and stays.
        Assert.Equal(azureDeviceId, settings.ToshibaHvac.AzureDeviceId);
    }

    [Fact]
    public void A_write_leaves_the_sections_the_running_server_holds_as_they_were()
    {
        // The running server holds these very objects - the authentication through UserList, the Toshiba collector
        // its connection - and reads them while it runs. Written into, they would take effect before the restart.
        var settings = Full();
        var authentication = settings.Authentication;
        var toshiba = settings.ToshibaHvac!;
        var webServer = settings.WebServerSettings;
        var collector = settings.Gen24DataCollector;

        var dto = ServerSettingsMapper.ToDto(settings);
        dto.Authentication.EnableBasicAuthentication = false;
        dto.Authentication.BearerTokenLifetimeMinutes = 5;
        dto.ToshibaHvac!.UserName = "other@example.com";
        dto.ToshibaHvac.Password = "other-pw";
        dto.WebServerUrls = ["http://*:9090"];
        dto.Gen24DataCollector.RefreshRate = TimeSpan.FromSeconds(9);

        ServerSettingsMapper.ApplyTo(settings, dto);

        // What the file will say...
        Assert.False(settings.Authentication.EnableBasicAuthentication);
        Assert.Equal(5, settings.Authentication.BearerTokenLifetimeMinutes);
        Assert.Equal("other@example.com", settings.ToshibaHvac!.UserName);
        Assert.Equal(["http://*:9090"], settings.WebServerSettings.Urls!);
        Assert.Equal(TimeSpan.FromSeconds(9), settings.Gen24DataCollector.RefreshRate);

        // ...and what the running server goes on with until it starts again.
        Assert.True(authentication.EnableBasicAuthentication);
        Assert.Equal(45, authentication.BearerTokenLifetimeMinutes);
        Assert.Equal("ac@example.com", toshiba.UserName);
        Assert.Equal("ac-pw", toshiba.Password);
        Assert.Equal(["http://*:8080"], webServer.Urls!);
        Assert.Equal(TimeSpan.FromSeconds(2), collector.RefreshRate);
    }

    [Fact]
    public void A_section_that_is_switched_off_leaves_the_file()
    {
        var settings = Full();
        var dto = ServerSettingsMapper.ToDto(settings);
        dto.ToshibaHvac = null;
        dto.EnergyData = null;
        dto.SolarWeb = null;
        dto.Ipv4Watchdog = null;

        ServerSettingsMapper.ApplyTo(settings, dto);

        Assert.Null(settings.ToshibaHvac);
        Assert.Null(settings.EnergyData);
        Assert.Null(settings.SolarWeb);
        Assert.Null(settings.Ipv4Watchdog);
        Assert.Single(settings.Users);
    }

    [Fact]
    public void Empty_url_lines_are_no_web_server_settings_at_all()
    {
        var settings = Full();
        var dto = ServerSettingsMapper.ToDto(settings);
        dto.WebServerUrls = ["", "  "];
        dto.TrustedProxies = [];

        ServerSettingsMapper.ApplyTo(settings, dto);

        // Null in the file, rather than an empty list: the element is left out and the host keeps its default.
        Assert.Null(settings.WebServerSettings.Urls);
        Assert.Null(settings.WebServerSettings.TrustedProxies);
    }

    [Theory]
    [InlineData("not-an-ip")]
    [InlineData("")]
    public void An_address_the_modbus_server_cannot_listen_on_changes_nothing(string address)
    {
        var settings = Full();
        var dto = ServerSettingsMapper.ToDto(settings);
        dto.ServerIpAddress = address;
        dto.ServerPort = 999;

        Assert.Throws<ServerSettingsRefusedException>(() => ServerSettingsMapper.ApplyTo(settings, dto));
        Assert.Equal("192.168.178.5", settings.ServerIpAddress);
        Assert.Equal((ushort)502, settings.ServerPort);
    }

    [Fact]
    public void A_phase_that_does_not_exist_and_a_useless_url_are_refused_the_same_way()
    {
        var settings = Full();

        var phase = ServerSettingsMapper.ToDto(settings);
        phase.ModbusMappings[0].Phase = 4;
        Assert.Throws<ServerSettingsRefusedException>(() => ServerSettingsMapper.ApplyTo(settings, phase));

        var url = ServerSettingsMapper.ToDto(settings);
        url.WebServerUrls = ["not a url"];
        Assert.Throws<ServerSettingsRefusedException>(() => ServerSettingsMapper.ApplyTo(settings, url));

        var rate = ServerSettingsMapper.ToDto(settings);
        rate.Gen24DataCollector.RefreshRate = TimeSpan.Zero;
        Assert.Throws<ServerSettingsRefusedException>(() => ServerSettingsMapper.ApplyTo(settings, rate));
    }

    [Fact]
    public void A_refusal_speaks_the_language_of_the_request_and_logs_in_english()
    {
        var dto = ServerSettingsMapper.ToDto(Full());
        dto.ServerIpAddress = "not-an-ip";
        var (culture, uiCulture) = (CultureInfo.CurrentCulture, CultureInfo.CurrentUICulture);

        try
        {
            CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture = new CultureInfo("de-DE");
            var refusal = Assert.Throws<ServerSettingsRefusedException>(() => ServerSettingsMapper.Validate(dto));

            Assert.Equal("'not-an-ip' ist keine IP-Adresse, auf der der Modbus-Server lauschen kann", refusal.Message);
            Assert.Equal("'not-an-ip' is not an IP address the Modbus server can listen on", refusal.LogMessage);
        }
        finally
        {
            (CultureInfo.CurrentCulture, CultureInfo.CurrentUICulture) = (culture, uiCulture);
        }
    }
}
