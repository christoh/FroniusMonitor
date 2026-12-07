namespace De.Hochstaetter.HomeAutomationServer.Extensions;

public static class SettingsOptionsExtensions
{
    /// <summary>
    /// Options that are built from <see cref="Settings"/>, and built again whenever one of <paramref name="sections"/>
    /// changes while the server runs - see <see cref="SettingsChangeTracker"/>. Whoever uses them asks for an
    /// <see cref="IOptionsMonitor{TOptions}"/>, never for an <see cref="IOptions{TOptions}"/>, which would keep the
    /// first value it built.
    /// </summary>
    public static IServiceCollection ConfigureFromSettings<TOptions>(this IServiceCollection services, ServerSettingsSections sections, Action<TOptions, Settings> configure) where TOptions : class
    {
        services.AddOptions<TOptions>().Configure(configure);
        services.AddSingleton<IOptionsChangeTokenSource<TOptions>>(provider => new SettingsChangeTokenSource<TOptions>(provider.GetRequiredService<SettingsChangeTracker>(), sections));
        return services;
    }

    /// <summary>
    /// Starts <paramref name="runner"/> again whenever its options change. <see cref="IHomeAutomationRunner.StartAsync"/>
    /// stops what is running first, so starting is all there is to it. Called from the runner's own
    /// <c>StartAsync</c> the first time it runs, and disposed when the runner is.
    /// </summary>
    public static SettingsReaction<TOptions> RestartOnChange<TOptions>(this IOptionsMonitor<TOptions> options, IHomeAutomationRunner runner, SettingsChangeTracker? tracker, ILogger logger) =>
        new(options, tracker, logger, runner.GetType().Name, () => runner.StartAsync());
}
