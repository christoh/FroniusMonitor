using De.Hochstaetter.Fronius.Models.EnergyData;
using De.Hochstaetter.HomeAutomationServer.Models.Settings;
using De.Hochstaetter.HomeAutomationServer.Models.SolarWeb;
using De.Hochstaetter.HomeAutomationServer.Services;
using De.Hochstaetter.HomeAutomationServer.Services.DataCollectors;
using De.Hochstaetter.HomeAutomationServerTests.UnitTests.Fakes;

namespace De.Hochstaetter.HomeAutomationServerTests.UnitTests;

/// <summary>
/// Real services taking up their settings while they run: what <see cref="LiveServerSettingsTests"/> proves of the
/// mechanism with a stand-in, here with two services that have something to clean up when they start again - a
/// session that belongs to another account, a login that was given up on, a chart that was published.
/// </summary>
public sealed class LiveServiceSettingsTests
{
    private const string PvSystemId = "318e321a-883b-4a82-868a-0fdc784476ad";

    private static readonly DateTimeOffset noon = new(2026, 9, 20, 10, 0, 0, TimeSpan.Zero);
    private static readonly DateOnly today = new(2026, 9, 20);

    private readonly IDataControlService controlService = new DataControlService(NullLogger<DataControlService>.Instance);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static SolarWebSettings Account(string password) => new() { UserName = "you@example.com", Password = password, PvSystemId = PvSystemId, TimeZoneId = "Europe/Berlin" };

    [Fact]
    public async Task Solar_web_tries_a_rejected_login_again_once_its_settings_change_and_drops_the_session_of_another_account()
    {
        var clock = new SettableTimeProvider(noon);
        var client = new FakeSolarWebClient(clock);

        using var live = new LiveOptions<SolarWebParameters>(ServerSettingsSections.SolarWeb, (w, s) =>
        {
            w.Settings = s.SolarWeb;
            w.RefreshRate = TimeSpan.FromMinutes(15);
            w.MinimumRequestInterval = TimeSpan.Zero;
        });

        live.Settings.SolarWeb = Account("mistyped");
        using var service = new SolarWebService(NullLogger<SolarWebService>.Instance, live.Monitor, client, new InMemorySolarWebHistoryStore(), controlService, clock, live.Tracker);
        await service.StartAsync(Token);

        // Rejected once, and from then on not even asked - which used to hold until the server was restarted.
        client.Refusal = new SolarWebLoginException("rejected");
        await Assert.ThrowsAsync<SolarWebLoginException>(() => service.GetChartAsync(SolarWebInterval.Month, SolarWebView.Production, today, Token));
        client.Refusal = null;
        await Assert.ThrowsAsync<SolarWebLoginException>(() => service.GetChartAsync(SolarWebInterval.Month, SolarWebView.Production, today, Token));
        Assert.Equal(1, client.Requests);

        Assert.Empty(await live.ChangeAsync(s => s.SolarWeb = Account("right"), Token));

        // Another password is another account as far as the session goes, and the login is tried again.
        Assert.Equal(1, client.ForgottenSessions);
        await service.GetChartAsync(SolarWebInterval.Month, SolarWebView.Production, today, Token);
        Assert.Equal(2, client.Requests);

        // The same account with another refresh rate keeps its session.
        Assert.Empty(await live.ChangeAsync(s => s.SolarWeb!.RefreshMinutes = 30, Token));
        Assert.Equal(1, client.ForgottenSessions);
        Assert.True(service.IsEnabled);

        // And without an account there is nothing to serve any more.
        Assert.Empty(await live.ChangeAsync(s => s.SolarWeb = null, Token));
        Assert.False(service.IsEnabled);
        await Assert.ThrowsAsync<InvalidOperationException>(() => service.GetChartAsync(SolarWebInterval.Month, SolarWebView.Production, today, Token));
    }

    [Fact]
    public async Task The_energy_data_collector_starts_when_its_section_appears_and_withdraws_its_chart_when_it_goes()
    {
        // A Sunday in September, 10:00 in Berlin.
        var morning = new DateTimeOffset(2026, 9, 13, 8, 0, 0, TimeSpan.Zero);
        var awattar = new FakeAwattarClient();
        var start = new DateTime(2026, 9, 12, 22, 0, 0, DateTimeKind.Utc);
        awattar.Prices.AddRange(Enumerable.Range(0, 24).Select(i => new EnergyPricePoint { StartTime = start.AddHours(i), EndTime = start.AddHours(i + 1), CentsPerKiloWattHour = 10m, Source = EnergyPriceSource.Awattar }));
        using var live = new LiveOptions<EnergyDataCollectorParameters>(ServerSettingsSections.EnergyData, (e, s) => e.Settings = s.EnergyData);

        await using var collector = new EnergyDataCollector
        (
            NullLogger<EnergyDataCollector>.Instance, live.Monitor, controlService, awattar, new FakeDwdWeatherClient(), new InMemoryEnergyHistoryStore(), new ManualTimeProvider(morning), live.Tracker
        );

        // Started with no section, as on a server that collects no prices: it listens all the same.
        await collector.StartAsync(Token);
        Assert.False(collector.IsEnabled);

        Assert.Empty(await live.ChangeAsync(s => s.EnergyData = new EnergyDataSettings { Bearer = "token", PostalCode = "85375", GridOperatorId = "9901068000001", DwdStationId = "10870", TimeZoneId = "Europe/Berlin" }, Token));

        Assert.True(collector.IsEnabled);
        await collector.TickAsync(Token);
        Assert.Contains(EnergyChartData.DeviceId, controlService.Entities.Keys);

        Assert.Empty(await live.ChangeAsync(s => s.EnergyData = null, Token));

        Assert.False(collector.IsEnabled);
        Assert.DoesNotContain(EnergyChartData.DeviceId, controlService.Entities.Keys);
    }
}
