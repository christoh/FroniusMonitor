using System.Net;
using System.Text.Json;
using System.Text.Json.Serialization;
using De.Hochstaetter.Fronius.Models.Settings;
using De.Hochstaetter.HomeAutomationServer.Extensions;
using De.Hochstaetter.HomeAutomationServer.Models.Settings;
using De.Hochstaetter.HomeAutomationServer.Services;
using Microsoft.Extensions.Options;

namespace De.Hochstaetter.HomeAutomationServerTests.UnitTests;

/// <summary>
/// The settings a running server takes up without being started again: which part of the settings a write changed,
/// that only the options built from that part are built anew, that a service on them starts again and says how it
/// went, and that what is left for a restart - the listen addresses - is worked out from the settings themselves.
/// </summary>
[Collection("Settings")]
public sealed class LiveServerSettingsTests : IDisposable
{
    private readonly string settingsFile = Path.Combine(Path.GetTempPath(), $"LiveServerSettingsTests-{Guid.NewGuid():N}.xml");
    private readonly ILoggerFactory loggers = LoggerFactory.Create(builder => builder.AddTestOutput());
    private readonly Settings settings = new() { Gen24Connections = [new WebConnection { BaseUrl = "http://inverter", UserName = "customer", Password = "gen24-pw" }] };
    private readonly IDataControlService controlService = new DataControlService(NullLogger<DataControlService>.Instance);
    private readonly ServiceProvider provider;

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public LiveServerSettingsTests()
    {
        // SaveAsync without a name writes to this static; see ServerSettingsApiTests.
        Settings.SettingsFileName = settingsFile;

        provider = new ServiceCollection()
            .AddSingleton(loggers)
            .AddSingleton(typeof(ILogger<>), typeof(Logger<>))
            .AddSingleton(settings)
            .AddSingleton(controlService)
            .AddSingleton<SettingsChangeTracker>()
            .AddSingleton<ServerSettingsService>()
            .ConfigureFromSettings<ModbusServerServiceParameters>(ServerSettingsSections.ModbusServer, (m, s) => m.EndPoint = new IPEndPoint(IPAddress.Parse(s.ServerIpAddress), s.ServerPort))
            .ConfigureFromSettings<Gen24DataCollectorParameters>(ServerSettingsSections.Gen24, (g, s) => g.Connections = s.Gen24Connections)
            .BuildServiceProvider();
    }

    public void Dispose()
    {
        provider.Dispose();
        loggers.Dispose();
        File.Delete(settingsFile);
        File.Delete(settingsFile + ".bak");
    }

    private SettingsChangeTracker Tracker => provider.GetRequiredService<SettingsChangeTracker>();

    private ServerSettingsService Service => provider.GetRequiredService<ServerSettingsService>();

    private ServerSettings Dto() => ServerSettingsMapper.ToDto(settings);

    [Fact]
    public void Every_property_of_the_settings_belongs_to_a_section()
    {
        // A property nobody has put in a section would be saved and never taken up, with no restart asked for either.
        var properties = typeof(ServerSettings).GetProperties().Select(p => p.Name).ToList();

        Assert.NotEmpty(properties);
        Assert.All(properties, name => Assert.True(ServerSettingsMapper.SectionOf.ContainsKey(name), $"{name} belongs to no section"));
        Assert.All(ServerSettingsMapper.SectionOf.Keys, name => Assert.Contains(name, properties));

        // And every section is one a property is in, or its flag could never be raised.
        Assert.Equal(Enum.GetValues<ServerSettingsSections>().Aggregate((all, section) => all | section), ServerSettingsMapper.SectionOf.Values.Aggregate((all, section) => all | section));
    }

    [Fact]
    public void A_comparison_names_the_sections_that_differ_and_no_others()
    {
        Assert.Equal(ServerSettingsSections.None, ServerSettingsMapper.ChangedSections(Dto(), Dto()));

        var port = Dto();
        port.ServerPort = 502;
        Assert.Equal(ServerSettingsSections.ModbusServer, ServerSettingsMapper.ChangedSections(Dto(), port));

        // A value deep inside a list counts like any other.
        var password = Dto();
        password.Gen24Connections.Single().Password = "another";
        Assert.Equal(ServerSettingsSections.Gen24, ServerSettingsMapper.ChangedSections(Dto(), password));

        var several = Dto();
        several.WebServerUrls.Add("http://*:8080");
        several.TrustedProxies.Add("192.168.44.0/24");
        several.EnableGuestAccount = !several.EnableGuestAccount;
        Assert.Equal(ServerSettingsSections.WebServerUrls | ServerSettingsSections.TrustedProxies | ServerSettingsSections.Authentication, ServerSettingsMapper.ChangedSections(Dto(), several));
    }

    [Fact]
    public async Task Only_the_options_of_a_changed_section_are_built_again()
    {
        var modbus = provider.GetRequiredService<IOptionsMonitor<ModbusServerServiceParameters>>();
        var gen24 = provider.GetRequiredService<IOptionsMonitor<Gen24DataCollectorParameters>>();
        var modbusChanges = 0;
        var gen24Changes = 0;
        using var modbusSubscription = modbus.OnChange(_ => modbusChanges++);
        using var gen24Subscription = gen24.OnChange(_ => gen24Changes++);
        var gen24Before = gen24.CurrentValue;
        Assert.Equal(1502, modbus.CurrentValue.EndPoint.Port);

        settings.ServerPort = 502;
        var failures = await Tracker.NotifySettingsChangedAsync(ServerSettingsSections.ModbusServer, Token);

        Assert.Empty(failures);
        Assert.Equal(502, modbus.CurrentValue.EndPoint.Port);
        Assert.Equal(1, modbusChanges);
        Assert.Equal(0, gen24Changes);
        Assert.Same(gen24Before, gen24.CurrentValue);

        // And again: the token that told the first change is spent, a new one has to be in its place.
        settings.ServerPort = 503;
        await Tracker.NotifySettingsChangedAsync(ServerSettingsSections.ModbusServer | ServerSettingsSections.Gen24, Token);

        Assert.Equal(503, modbus.CurrentValue.EndPoint.Port);
        Assert.Equal(2, modbusChanges);
        Assert.Equal(1, gen24Changes);
    }

    [Fact]
    public async Task A_service_starts_again_on_its_changed_options_and_the_change_waits_for_it()
    {
        var options = provider.GetRequiredService<IOptionsMonitor<ModbusServerServiceParameters>>();
        using var runner = new Runner(options);
        using var reaction = options.RestartOnChange(runner, Tracker, loggers.CreateLogger<Runner>());

        settings.ServerPort = 502;
        var failures = await Tracker.NotifySettingsChangedAsync(ServerSettingsSections.ModbusServer, Token);

        // Started when the change returns, not some time later, and on the new value.
        Assert.Empty(failures);
        Assert.Equal<int>([502], runner.StartedOn);

        // Another section is none of its business.
        await Tracker.NotifySettingsChangedAsync(ServerSettingsSections.Gen24, Token);
        Assert.Single(runner.StartedOn);
    }

    [Fact]
    public async Task A_service_that_cannot_start_on_its_new_options_is_reported_with_its_section()
    {
        var options = provider.GetRequiredService<IOptionsMonitor<ModbusServerServiceParameters>>();
        using var runner = new Runner(options) { Failure = new InvalidOperationException("The port is taken") };
        using var reaction = options.RestartOnChange(runner, Tracker, NullLogger.Instance);

        settings.ServerPort = 502;
        var failure = Assert.Single(await Tracker.NotifySettingsChangedAsync(ServerSettingsSections.ModbusServer, Token));

        Assert.Equal(ServerSettingsSections.ModbusServer, failure.Section);
        Assert.Equal("The port is taken", failure.Message);

        // The next change is a new attempt, and what it reports is its own outcome only.
        runner.Failure = null;
        settings.ServerPort = 503;
        Assert.Empty(await Tracker.NotifySettingsChangedAsync(ServerSettingsSections.ModbusServer, Token));
        Assert.Equal<int>([503], runner.StartedOn);
    }

    [Fact]
    public async Task A_service_that_takes_too_long_is_reported_and_goes_on_by_itself()
    {
        var tracker = new SettingsChangeTracker { ReactionTimeout = TimeSpan.FromMilliseconds(50) };
        var source = new SettingsChangeTokenSource<ModbusServerServiceParameters>(tracker, ServerSettingsSections.ModbusServer);
        var options = new Monitor<ModbusServerServiceParameters>(source);
        var release = new TaskCompletionSource();
        using var runner = new Runner(options) { Delay = release.Task };
        using var reaction = options.RestartOnChange(runner, tracker, NullLogger.Instance);

        var failure = Assert.Single(await tracker.NotifySettingsChangedAsync(ServerSettingsSections.ModbusServer, Token));

        Assert.Equal(ServerSettingsSections.ModbusServer, failure.Section);
        Assert.NotEmpty(failure.Message);
        Assert.Empty(runner.StartedOn);

        release.SetResult();
        await runner.Started.Task.WaitAsync(TimeSpan.FromSeconds(10), Token);
        Assert.Single(runner.StartedOn);
    }

    [Fact]
    public async Task A_disposed_reaction_no_longer_starts_its_service()
    {
        var options = provider.GetRequiredService<IOptionsMonitor<ModbusServerServiceParameters>>();
        using var runner = new Runner(options);
        options.RestartOnChange(runner, Tracker, NullLogger.Instance).Dispose();

        settings.ServerPort = 502;
        Assert.Empty(await Tracker.NotifySettingsChangedAsync(ServerSettingsSections.ModbusServer, Token));

        Assert.Empty(runner.StartedOn);
    }

    [Fact]
    public async Task A_write_is_saved_and_taken_up_and_says_what_changed()
    {
        var options = provider.GetRequiredService<IOptionsMonitor<ModbusServerServiceParameters>>();
        using var runner = new Runner(options);
        using var reaction = options.RestartOnChange(runner, Tracker, NullLogger.Instance);
        var service = Service;
        var dto = Dto();
        dto.ServerPort = 502;

        var result = await service.WriteAsync(dto, Token);

        Assert.Equal(ServerSettingsSections.ModbusServer, result.Changed);
        Assert.Equal(ServerSettingsSections.None, result.RestartRequired);
        Assert.Empty(result.Failures);
        Assert.Equal<int>([502], runner.StartedOn);
        Assert.Equal((ushort)502, Settings.Load(settingsFile).ServerPort);

        // The dialog writes the whole file every time; the same values again restart nothing.
        var again = await service.WriteAsync(Dto(), Token);

        Assert.Equal(ServerSettingsSections.None, again.Changed);
        Assert.Single(runner.StartedOn);
    }

    [Fact]
    public async Task Only_the_listen_addresses_wait_for_a_restart_and_only_while_they_differ_from_the_start()
    {
        var service = Service;
        service.PublishStatus();
        Assert.False(Status().IsRestartRequired);

        var dto = Dto();
        dto.WebServerUrls = ["http://*:8080"];
        dto.TrustedProxies = ["192.168.44.0/24"];
        var result = await service.WriteAsync(dto, Token);

        Assert.Equal(ServerSettingsSections.WebServerUrls | ServerSettingsSections.TrustedProxies, result.Changed);
        Assert.Equal(ServerSettingsSections.WebServerUrls, result.RestartRequired);
        Assert.Equal(ServerSettingsSections.WebServerUrls, Status().RestartRequired);

        // Another write that leaves the addresses alone changes nothing about what is waiting.
        dto = Dto();
        dto.ServerPort = 502;
        result = await service.WriteAsync(dto, Token);

        Assert.Equal(ServerSettingsSections.ModbusServer, result.Changed);
        Assert.Equal(ServerSettingsSections.WebServerUrls, result.RestartRequired);

        // Back to what the server was started with: there is nothing left to restart for.
        dto = Dto();
        dto.WebServerUrls = [];
        result = await service.WriteAsync(dto, Token);

        Assert.Equal(ServerSettingsSections.WebServerUrls, result.Changed);
        Assert.Equal(ServerSettingsSections.None, result.RestartRequired);
        Assert.False(Status().IsRestartRequired);
    }

    [Fact]
    public async Task A_refused_write_changes_nothing_and_tells_nobody()
    {
        var options = provider.GetRequiredService<IOptionsMonitor<ModbusServerServiceParameters>>();
        using var runner = new Runner(options);
        using var reaction = options.RestartOnChange(runner, Tracker, NullLogger.Instance);
        var dto = Dto();
        dto.ServerPort = 502;
        dto.ServerIpAddress = "not-an-ip";

        await Assert.ThrowsAsync<ServerSettingsRefusedException>(() => Service.WriteAsync(dto, Token));

        Assert.Equal((ushort)1502, settings.ServerPort);
        Assert.Empty(runner.StartedOn);
        Assert.False(File.Exists(settingsFile));
    }

    [Fact]
    public async Task A_write_that_cannot_be_saved_is_not_in_effect_and_the_same_write_counts_the_next_time()
    {
        var options = provider.GetRequiredService<IOptionsMonitor<ModbusServerServiceParameters>>();
        using var runner = new Runner(options);
        using var reaction = options.RestartOnChange(runner, Tracker, NullLogger.Instance);
        var service = Service;
        var dto = Dto();
        dto.ServerPort = 502;

        // A folder that is not there: the file cannot be created.
        Settings.SettingsFileName = Path.Combine(settingsFile + ".missing", "Settings.xml");
        await Assert.ThrowsAnyAsync<IOException>(() => service.WriteAsync(dto, Token));

        Assert.Equal((ushort)1502, settings.ServerPort);
        Assert.Empty(runner.StartedOn);

        // Left in memory, the refused values would be what this write is compared with, and it would change nothing.
        Settings.SettingsFileName = settingsFile;
        var result = await service.WriteAsync(dto, Token);

        Assert.Equal(ServerSettingsSections.ModbusServer, result.Changed);
        Assert.Equal<int>([502], runner.StartedOn);
    }

    [Fact]
    public void The_answer_to_a_write_crosses_the_wire_with_its_flags_as_names()
    {
        // The options of the server's controllers and of the client's WebClientService, as far as enums go.
        var json = new JsonSerializerOptions(JsonSerializerDefaults.Web) { Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) } };

        var sent = new ServerSettingsWriteResult
        {
            Changed = ServerSettingsSections.ModbusServer | ServerSettingsSections.WebServerUrls | ServerSettingsSections.Ipv4Watchdog,
            RestartRequired = ServerSettingsSections.WebServerUrls,
            Failures = [new ServerSettingsFailure { Section = ServerSettingsSections.ModbusServer, Message = "The port is taken" }],
        };

        var text = JsonSerializer.Serialize(sent, json);
        var received = JsonSerializer.Deserialize<ServerSettingsWriteResult>(text, json)!;

        Assert.Contains("webServerUrls", text);
        Assert.Equal(sent.Changed, received.Changed);
        Assert.Equal(sent.RestartRequired, received.RestartRequired);
        Assert.Equal(ServerSettingsSections.ModbusServer, Assert.Single(received.Failures).Section);

        // Nothing at all is a value too, and the status of the hub is sent the same way.
        var status = JsonSerializer.Deserialize<ServerStatus>(JsonSerializer.Serialize(new ServerStatus(), json), json)!;
        Assert.False(status.IsRestartRequired);
    }

    [Fact]
    public void The_flags_are_taken_apart_in_the_order_of_the_enum()
    {
        Assert.Empty(ServerSettingsSections.None.Split());
        Assert.Equal([ServerSettingsSections.ModbusServer, ServerSettingsSections.WebServerUrls, ServerSettingsSections.Ipv4Watchdog], (ServerSettingsSections.Ipv4Watchdog | ServerSettingsSections.ModbusServer | ServerSettingsSections.WebServerUrls).Split());
    }

    private ServerStatus Status() => Assert.IsType<ServerStatus>(controlService.Entities[ServerStatus.DeviceId].Device);

    /// <summary>A service as the reaction sees it: it starts, on whatever its options say at that moment, or fails to.</summary>
    private sealed class Runner(IOptionsMonitor<ModbusServerServiceParameters> options) : IHomeAutomationRunner
    {
        public List<int> StartedOn { get; } = [];

        public Exception? Failure { get; set; }

        /// <summary>What a start waits for before it does anything, for the service that is slow.</summary>
        public Task Delay { get; init; } = Task.CompletedTask;

        public TaskCompletionSource Started { get; } = new();

        public async Task StartAsync(CancellationToken token = default)
        {
            await Delay.ConfigureAwait(false);

            if (Failure != null)
            {
                throw Failure;
            }

            StartedOn.Add(options.CurrentValue.EndPoint.Port);
            Started.TrySetResult();
        }

        public Task StopAsync(CancellationToken token = default) => Task.CompletedTask;

        public void Dispose() { }
    }

    /// <summary>An options monitor on one change token source and nothing else, for the test that brings its own tracker.</summary>
    private sealed class Monitor<TOptions>(IOptionsChangeTokenSource<TOptions> source) : IOptionsMonitor<TOptions> where TOptions : class, new()
    {
        public TOptions CurrentValue { get; } = new();

        public TOptions Get(string? name) => CurrentValue;

        public IDisposable OnChange(Action<TOptions, string?> listener) => Microsoft.Extensions.Primitives.ChangeToken.OnChange(source.GetChangeToken, () => listener(CurrentValue, null));
    }
}
