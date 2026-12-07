using De.Hochstaetter.HomeAutomationServer.Extensions;
using De.Hochstaetter.HomeAutomationServer.Models.Settings;
using Microsoft.Extensions.Options;

namespace De.Hochstaetter.HomeAutomationServerTests.UnitTests.Fakes;

/// <summary>
/// The options of one service built from a <see cref="Settings"/> the test changes, the way the server's
/// <c>Program</c> builds them: <see cref="ChangeAsync"/> is what a write of the settings dialog comes down to for
/// that service. For the tests of a real service taking up its settings while it runs.
/// </summary>
internal sealed class LiveOptions<TOptions> : IDisposable where TOptions : class
{
    private readonly ServerSettingsSections section;
    private readonly ServiceProvider provider;

    public LiveOptions(ServerSettingsSections section, Action<TOptions, Settings> configure)
    {
        this.section = section;

        provider = new ServiceCollection()
            .AddSingleton(Settings)
            .AddSingleton<SettingsChangeTracker>()
            .ConfigureFromSettings(section, configure)
            .BuildServiceProvider();
    }

    public Settings Settings { get; } = new();

    public SettingsChangeTracker Tracker => provider.GetRequiredService<SettingsChangeTracker>();

    public IOptionsMonitor<TOptions> Monitor => provider.GetRequiredService<IOptionsMonitor<TOptions>>();

    /// <summary>Changes the settings and tells the running services. Returns what they could not take up, when they are done.</summary>
    public Task<IReadOnlyList<ServerSettingsFailure>> ChangeAsync(Action<Settings> change, CancellationToken token)
    {
        change(Settings);
        return Tracker.NotifySettingsChangedAsync(section, token);
    }

    public void Dispose() => provider.Dispose();
}
