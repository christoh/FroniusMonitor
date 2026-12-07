using Microsoft.Extensions.Primitives;

namespace De.Hochstaetter.HomeAutomationServer.Models.Settings;

/// <summary>What <see cref="SettingsChangeTracker"/> knows of a <see cref="SettingsChangeTokenSource{TOptions}"/>.</summary>
internal interface ISettingsChangeTokenSource
{
    Type OptionsType { get; }

    /// <summary>The parts of <see cref="Settings"/> the options are built from.</summary>
    ServerSettingsSections Sections { get; }

    /// <summary>Has the options built anew and their <c>OnChange</c> listeners called, before it returns.</summary>
    void Fire();
}

/// <summary>
/// What makes an <see cref="IOptionsMonitor{TOptions}"/> of options built from <see cref="Settings"/> notice that
/// they have changed. Without one, the monitor builds its value once and keeps it for as long as the server runs -
/// which is how every setting came to need a restart.
/// </summary>
/// <remarks>
/// Registered by <c>ConfigureFromSettings</c>, once per options type, with the <see cref="ServerSettingsSections"/>
/// those options are built from. The monitor drops its value and raises <c>OnChange</c> when the token it was
/// given is cancelled, and asks for the next one at the same time - so the next one is put in place before the
/// old one is cancelled.
/// </remarks>
public sealed class SettingsChangeTokenSource<TOptions> : IOptionsChangeTokenSource<TOptions>, ISettingsChangeTokenSource
{
    private CancellationTokenSource source = new();

    public SettingsChangeTokenSource(SettingsChangeTracker tracker, ServerSettingsSections sections)
    {
        Sections = sections;
        tracker.Register(this);
    }

    public string Name => Options.DefaultName;

    public Type OptionsType => typeof(TOptions);

    public ServerSettingsSections Sections { get; }

    public IChangeToken GetChangeToken() => new CancellationChangeToken(Volatile.Read(ref source).Token);

    public void Fire()
    {
        using var previous = Interlocked.Exchange(ref source, new CancellationTokenSource());
        previous.Cancel();
    }
}
