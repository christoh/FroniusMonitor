using System.Net;
using System.Text.Json;
using System.Text.Json.Serialization;
using De.Hochstaetter.Fronius.Models.Settings;
using De.Hochstaetter.HomeAutomationClient.Contracts;
using De.Hochstaetter.HomeAutomationClient.Services;
using De.Hochstaetter.HomeAutomationServer;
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
using Microsoft.Extensions.Options;

// Every call here goes to a loopback host and completes within a few milliseconds; a test that cannot be cancelled
// for that long costs nothing, and the tokens would only bury the assertions.
#pragma warning disable xUnit1051

namespace De.Hochstaetter.HomeAutomationServerTests.UnitTests.Hosted;

/// <summary>
/// The server settings endpoints of <see cref="SettingsController"/>, end to end like
/// <see cref="UserManagementTests"/>: a Kestrel host with the real API authentication and the client's own
/// <see cref="WebClientService"/> talking to it, so the JSON shapes, the Administrator check and the write to
/// <c>Settings.xml</c> are proven against each other. Each test has a host of its own, so the one test that has an
/// administrator restart it stops nobody else's.
/// </summary>
[Collection("Settings")]
public sealed class ServerSettingsApiTests : IAsyncLifetime
{
    private const string AdminName = "root";
    private const string MemberName = "bob";

    private readonly string settingsFile = Path.Combine(Path.GetTempPath(), $"ServerSettingsApiTests-{Guid.NewGuid():N}.xml");

    private readonly Settings settings = new()
    {
        Users = [TestUsers.Create(AdminName, Roles.Administrator), TestUsers.Create(MemberName, Roles.User)],
        Gen24Connections = [new WebConnection { BaseUrl = "http://inverter", UserName = "customer", Password = "gen24-pw" }],
    };

    private readonly IDataControlService controlService = new DataControlService(NullLogger<DataControlService>.Instance);
    private WebApplication app = null!;
    private string apiUri = null!;
    private IWebClientService admin = null!;

    public async ValueTask InitializeAsync()
    {
        // SaveAsync without a name writes to this static; the "Settings" collection keeps the classes that point
        // it at their own temp file from deciding each other's, see UserManagementTests.
        Settings.SettingsFileName = settingsFile;

        var builder = WebApplication.CreateBuilder();
        builder.Logging.AddTestOutput(LogLevel.Warning);
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Services.AddSingleton(settings);
        builder.Services.AddSingleton<SettingsChangeTracker>();
        builder.Services.AddSingleton<IDataControlService>(controlService);
        builder.Services.AddSingleton<ServerSettingsService>();

        // Built from the settings the way Program builds them, so that a write reaches whoever listens to them.
        builder.Services.ConfigureFromSettings<UserList>(ServerSettingsSections.Authentication, (u, s) =>
        {
            u.Users = s.Users;
            u.EnableGuestAccount = s.EnableGuestAccount;
            u.Authentication = s.Authentication;
        });

        builder.Services.ConfigureFromSettings<ModbusServerServiceParameters>(ServerSettingsSections.ModbusServer, (m, s) => m.EndPoint = new IPEndPoint(IPAddress.Parse(s.ServerIpAddress), s.ServerPort));

        // The enums as the server sends them, or the flags of the answer would cross as numbers here and as names there.
        builder.Services.AddControllers().AddApplicationPart(typeof(IdentityController).Assembly)
            .AddJsonOptions(o => o.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter(JsonNamingPolicy.CamelCase)));
        builder.Services.AddApiAuthentication();

        app = builder.Build();
        app.MapControllers();
        await app.StartAsync();

        var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First();
        apiUri = address + "/api/";
        admin = await LoggedIn(AdminName, TestUsers.Password);
    }

    public async ValueTask DisposeAsync()
    {
        admin.Dispose();
        await app.DisposeAsync();
        File.Delete(settingsFile);
        File.Delete(settingsFile + ".bak");
    }

    [Fact]
    public async Task An_administrator_reads_changes_and_persists_the_settings()
    {
        var read = await admin.GetServerSettings();
        Assert.Equal(HttpStatusCode.OK, read.Status);
        var dto = Assert.IsType<ServerSettings>(read.Payload);
        Assert.Equal("gen24-pw", Assert.Single(dto.Gen24Connections).Password);

        dto.ServerPort = 502;
        dto.Gen24Connections.Add(new ServerWebConnection { BaseUrl = "http://inverter2", UserName = "customer", Password = "second-pw" });
        dto.EnableGuestAccount = false;

        Assert.Equal(HttpStatusCode.OK, (await admin.SetServerSettings(dto)).Status);

        var onDisk = Settings.Load(settingsFile);
        Assert.Equal((ushort)502, onDisk.ServerPort);
        Assert.False(onDisk.EnableGuestAccount);
        Assert.Equal(2, onDisk.Gen24Connections.Count);
        Assert.Equal("second-pw", onDisk.Gen24Connections[1].Password);
        Assert.DoesNotContain("second-pw", await File.ReadAllTextAsync(settingsFile, TestContext.Current.CancellationToken));

        // The write carried no users, and the ones the server holds are still there, on disk as in memory.
        Assert.Equal(2, onDisk.Users.Count);
        Assert.True(onDisk.Users.Single(u => u.Username == AdminName).Authenticate(TestUsers.Password));
    }

    [Fact]
    public async Task A_write_answers_what_the_running_server_took_up_and_what_waits_for_a_restart()
    {
        var modbus = app.Services.GetRequiredService<IOptionsMonitor<ModbusServerServiceParameters>>();
        Assert.Equal(1502, modbus.CurrentValue.EndPoint.Port);
        var dto = Assert.IsType<ServerSettings>((await admin.GetServerSettings()).Payload);
        dto.ServerPort = 502;

        var live = await admin.SetServerSettings(dto);

        // In effect when the answer is back: the options the Modbus server runs on say the new port.
        Assert.Equal(HttpStatusCode.OK, live.Status);
        var result = Assert.IsType<ServerSettingsWriteResult>(live.Payload);
        Assert.Equal(ServerSettingsSections.ModbusServer, result.Changed);
        Assert.Equal(ServerSettingsSections.None, result.RestartRequired);
        Assert.Empty(result.Failures);
        Assert.Equal(502, modbus.CurrentValue.EndPoint.Port);

        // The addresses the web server listens on are the one thing that waits, and every client is told so.
        dto.WebServerUrls = ["http://*:8080"];
        dto.EnableGuestAccount = false;
        result = Assert.IsType<ServerSettingsWriteResult>((await admin.SetServerSettings(dto)).Payload);

        Assert.Equal(ServerSettingsSections.WebServerUrls | ServerSettingsSections.Authentication, result.Changed);
        Assert.Equal(ServerSettingsSections.WebServerUrls, result.RestartRequired);
        Assert.False(app.Services.GetRequiredService<IOptionsMonitor<UserList>>().CurrentValue.EnableGuestAccount);
        var status = Assert.IsType<ServerStatus>(controlService.Entities[ServerStatus.DeviceId].Device);
        Assert.Equal(ServerSettingsSections.WebServerUrls, status.RestartRequired);
    }

    [Fact]
    public async Task A_user_without_the_administrator_role_is_refused_everywhere()
    {
        using var member = await LoggedIn(MemberName, TestUsers.Password);

        Assert.Equal(HttpStatusCode.Forbidden, (await member.GetServerSettings()).Status);
        Assert.Equal(HttpStatusCode.Forbidden, (await member.SetServerSettings(new ServerSettings())).Status);
        Assert.Equal(HttpStatusCode.Forbidden, (await member.RestartServer()).Status);
        Assert.Equal((ushort)1502, settings.ServerPort);
    }

    [Fact]
    public async Task A_value_the_server_cannot_run_with_is_refused_and_nothing_is_written()
    {
        var dto = new ServerSettings { ServerIpAddress = "not-an-ip" };

        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await admin.SetServerSettings(dto)).Status);
        Assert.Equal("::", settings.ServerIpAddress);
        Assert.False(File.Exists(settingsFile));
    }

    [Fact]
    public async Task A_write_keeps_the_file_it_replaces_and_a_refused_one_keeps_the_copy_as_it_is()
    {
        var dto = Assert.IsType<ServerSettings>((await admin.GetServerSettings()).Payload);
        dto.ServerPort = 1503;
        Assert.Equal(HttpStatusCode.OK, (await admin.SetServerSettings(dto)).Status);

        // The first write had no file to keep; the second keeps the one the first wrote.
        Assert.False(File.Exists(settingsFile + ".bak"));
        dto.ServerPort = 1504;
        Assert.Equal(HttpStatusCode.OK, (await admin.SetServerSettings(dto)).Status);
        Assert.Equal((ushort)1503, Settings.Load(settingsFile + ".bak").ServerPort);
        Assert.Equal((ushort)1504, Settings.Load(settingsFile).ServerPort);

        // A refused write does not touch the copy: it is still the file before the last write that was made.
        dto.ServerIpAddress = "not-an-ip";
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await admin.SetServerSettings(dto)).Status);
        Assert.Equal((ushort)1503, Settings.Load(settingsFile + ".bak").ServerPort);
    }

    [Fact]
    public async Task An_administrators_restart_stops_the_host_and_asks_whoever_runs_it_to_start_it_again()
    {
        var stopping = new TaskCompletionSource();
        using var registration = app.Lifetime.ApplicationStopping.Register(() => stopping.TrySetResult());

        try
        {
            Assert.Equal(HttpStatusCode.OK, (await admin.RestartServer()).Status);
            await stopping.Task.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);

            // Not 0, which a supervisor that restarts only what failed would take for a server meant to stop.
            Assert.Equal(Program.RestartExitCode, Environment.ExitCode);
        }
        finally
        {
            Environment.ExitCode = 0;
        }
    }

    private async Task<IWebClientService> LoggedIn(string userName, string password)
    {
        var client = new WebClientService();
        client.Initialize(apiUri, "test", "1.0");
        var login = await client.Login(userName, password);
        Assert.Equal(HttpStatusCode.OK, login.Status);
        return client;
    }
}
