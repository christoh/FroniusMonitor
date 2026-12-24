using System.Net;
using System.Text.Json;
using System.Text.Json.Serialization;
using De.Hochstaetter.Fronius;
using De.Hochstaetter.Fronius.Models;
using De.Hochstaetter.Fronius.Models.Gen24;
using De.Hochstaetter.Fronius.Models.Gen24.Settings;
using De.Hochstaetter.Fronius.Models.Settings;
using De.Hochstaetter.Fronius.Services;
using De.Hochstaetter.HomeAutomationClient.Contracts;
using De.Hochstaetter.HomeAutomationClient.Services;
using De.Hochstaetter.HomeAutomationClient.ViewModels.Dialogs;
using De.Hochstaetter.HomeAutomationServer.Controllers;
using De.Hochstaetter.HomeAutomationServer.Extensions;
using De.Hochstaetter.HomeAutomationServer.Models.Authorization;
using De.Hochstaetter.HomeAutomationServer.Models.Settings;
using De.Hochstaetter.HomeAutomationServer.Services;
using De.Hochstaetter.HomeAutomationServerTests.UnitTests.Fakes;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;

// Every call here goes to a loopback host and completes within a few milliseconds; a test that cannot be cancelled
// for that long costs nothing, and the tokens would only bury the assertions.
#pragma warning disable xUnit1051

namespace De.Hochstaetter.HomeAutomationServerTests.UnitTests.Hosted;

/// <summary>
/// The time of use settings from the energy flow tab to the inverter and back: the real tab, the client's own
/// <see cref="WebClientService"/>, a Kestrel host with the real <see cref="Gen24SystemController"/>, and only the
/// inverter is a <see cref="FakeGen24Service"/>.
/// </summary>
/// <remarks>
/// In the "Settings" collection because it puts a container of its own behind <see cref="IoC"/>, which is where the
/// controller finds the inverter and the tab its web client. That collection runs beside nothing else.
/// </remarks>
[Collection("Settings")]
public sealed class Gen24TimeOfUseApiTests : IAsyncLifetime
{
    private const string OperatorName = "operator";

    private sealed class Host : ITabHost
    {
        public string? BusyText { get; set; }

        public string? ToastText { get; set; }
    }

    private sealed class NoRefresher : IGen24ConfigRefresher
    {
        public void ReadConfigNow(string deviceId) { }
    }

    private readonly string settingsFile = Path.Combine(Path.GetTempPath(), $"Gen24TimeOfUseApiTests-{Guid.NewGuid():N}.xml");
    private readonly Settings settings = new() { Users = [TestUsers.Create(OperatorName, Roles.User | Roles.Operator)] };
    private readonly IDataControlService controlService = new DataControlService(NullLogger<DataControlService>.Instance);
    private readonly FakeGen24Service inverter = new();
    private readonly Host tabHost = new();
    private readonly Gen24System gen24System = new() { Config = new Gen24Config { Versions = new Gen24Versions { SerialNumber = "12345678" } } };

    private WebApplication app = null!;
    private WebClientService client = null!;

    private string DeviceId => ((IHaveUniqueId)gen24System).Id;

    public async ValueTask InitializeAsync()
    {
        Settings.SettingsFileName = settingsFile;

        var builder = WebApplication.CreateBuilder();
        builder.Logging.AddTestOutput(LogLevel.Warning);
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Services.AddSingleton(settings);
        builder.Services.AddSingleton<SettingsChangeTracker>();
        builder.Services.AddSingleton(controlService);
        builder.Services.AddSingleton<IGen24JsonService, Gen24JsonService>();
        builder.Services.AddSingleton<IGen24ConfigRefresher, NoRefresher>();
        builder.Services.ConfigureFromSettings<UserList>(ServerSettingsSections.Authentication, (u, s) => u.Users = s.Users);

        builder.Services.AddControllers().AddApplicationPart(typeof(Gen24SystemController).Assembly)
            .AddJsonOptions(o => o.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter(JsonNamingPolicy.CamelCase)));

        builder.Services.AddApiAuthentication();

        app = builder.Build();
        app.MapControllers();
        await app.StartAsync();

        client = new WebClientService();
        client.Initialize(app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single() + "/api/", "test", "1.0");

        IoC.Update(TestInjector.CreateServices().AddSingleton<IGen24Service>(inverter).AddSingleton<IWebClientService>(client).BuildServiceProvider());
        controlService.AddOrUpdate(DeviceId, new ManagedDevice(gen24System, new WebConnection { BaseUrl = "http://inverter" }, typeof(IGen24Service)));

        Assert.Equal(HttpStatusCode.OK, (await client.Login(OperatorName, TestUsers.Password)).Status);
    }

    public async ValueTask DisposeAsync()
    {
        // The container every other test runs with.
        TestInjector.Initialize();

        client.Dispose();
        await app.DisposeAsync();
        File.Delete(settingsFile);
    }

    /// <summary>One rule, and the switch where the firmware knows it.</summary>
    private void InverterHolds(bool? softTimeOfUse)
    {
        var timeOfUse = JsonNode.Parse
        (
            """
            {
              "timeofuse": [
                {
                  "Active": true,
                  "Power": 5000,
                  "ScheduleType": "CHARGE_MAX",
                  "TimeTable": { "Start": "01:30", "End": "05:45" },
                  "Weekdays": { "Mon": true, "Tue": true, "Wed": true, "Thu": true, "Fri": true, "Sat": false, "Sun": false }
                }
              ]
            }
            """
        )!;

        if (softTimeOfUse is { } isOn)
        {
            timeOfUse["softTimeOfUse"] = isOn;
        }

        // The Modbus settings are the one other group the server cannot do without when it reads all of them.
        inverter.Configuration = new JsonObject { ["timeofuse"] = timeOfUse, ["modbus"] = new JsonObject { ["modbus"] = new JsonObject() } };
    }

    /// <summary>The tab as the settings dialog builds it, from what the server answers.</summary>
    private async Task<Gen24SelfConsumptionViewModel> OpenTab()
    {
        var snapshot = await client.GetGen24Settings(DeviceId);
        Assert.True(snapshot.Status == HttpStatusCode.OK, snapshot.Detail);

        var batterySettings = new Gen24BatterySettings
        {
            Mode = OptimizationMode.Automatic,
            RequestedGridPower = 0,
            Limits = SocLimits.Override,
            SocMin = 5,
            SocMax = 100,
            ChargeFromAc = false,
            ChargeFromGrid = false,
            BatteryAcChargingMaxPower = 0,
            BackupCriticalSoc = 7,
            BackupReserve = 20,
            SupportSocPercent = 0,
            SupportSocHysteresisJoule = 0,
            SupportSocHysteresisMinimumPercent = 0,
        };

        return new Gen24SelfConsumptionViewModel(tabHost, DeviceId, batterySettings, snapshot.Payload!.ChargingRules, snapshot.Payload.AllowChargingDuringDerating);
    }

    private void AssertWritten(int power, bool? softTimeOfUse)
    {
        var (path, token) = inverter.Writes.Single();
        Assert.Equal("api/config/timeofuse", path);
        Assert.Equal(power, token["timeofuse"]!.AsArray().Single()!["Power"]!.GetValue<int>());
        Assert.Equal(softTimeOfUse, token["softTimeOfUse"]?.GetValue<bool>());
        Assert.NotNull(tabHost.ToastText);
    }

    [Theory]
    [InlineData(null)] // firmware older than 1.43.7-1
    [InlineData(false)]
    [InlineData(true)]
    public async Task The_switch_reaches_the_tab(bool? softTimeOfUse)
    {
        InverterHolds(softTimeOfUse);

        var tab = await OpenTab();

        Assert.Equal(softTimeOfUse is not null, tab.ShowAllowChargingDuringDerating);
        Assert.Equal(softTimeOfUse is true, tab.AllowChargingDuringDerating);
        Assert.Equal("5000", tab.ChargingRules.Single().PowerText);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Moving_only_the_switch_writes_it_with_the_rules(bool held)
    {
        InverterHolds(held);
        var tab = await OpenTab();

        tab.AllowChargingDuringDerating = !held;
        await tab.ApplyCommand.ExecuteAsync(null);

        AssertWritten(5000, !held);

        // What was written is what Undo goes back to from then on.
        tab.UndoCommand.Execute(null);
        Assert.Equal(!held, tab.AllowChargingDuringDerating);
    }

    [Theory]
    [InlineData(null)]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Changing_only_a_rule_keeps_the_switch_as_it_is(bool? held)
    {
        InverterHolds(held);
        var tab = await OpenTab();

        tab.ChargingRules.Single().PowerText = "3000";
        await tab.ApplyCommand.ExecuteAsync(null);

        AssertWritten(3000, held);
    }

    [Fact]
    public async Task A_switch_somebody_else_moved_while_the_dialog_was_open_is_left_alone()
    {
        InverterHolds(false);
        var tab = await OpenTab();
        InverterHolds(true);

        tab.ChargingRules.Single().PowerText = "3000";
        await tab.ApplyCommand.ExecuteAsync(null);

        AssertWritten(3000, true);
    }

    [Fact]
    public async Task Nothing_is_written_where_the_inverter_already_holds_all_of_it()
    {
        InverterHolds(true);
        var rules = Gen24ChargingRule.ParseList(inverter.Configuration["timeofuse"]);

        var result = await client.SetGen24TimeOfUse(DeviceId, rules, true);

        Assert.Equal(HttpStatusCode.OK, result.Status);
        Assert.False(result.Payload);
        Assert.Empty(inverter.Writes);
    }
}
