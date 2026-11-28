using System.Runtime.CompilerServices;
using De.Hochstaetter.Fronius;
using De.Hochstaetter.Fronius.Contracts;
using De.Hochstaetter.Fronius.Services;
using De.Hochstaetter.Fronius.Models.Settings;
using De.Hochstaetter.HomeAutomationClient.Contracts;
using De.Hochstaetter.HomeAutomationClient.Services;

namespace De.Hochstaetter.HomeAutomationServerTests.UnitTests.Fakes;

/// <summary>
/// Sets up the static <see cref="IoC"/> once for the whole assembly, before any test runs.
/// </summary>
/// <remarks>
/// <para>
/// The models of <c>Fronius</c> reach for services through that static injector rather than being given them -
/// <c>Gen24ChargingRule.ParseList</c> wants an <see cref="IGen24JsonService"/>, and the static constructor of
/// <c>WebConnection</c> wants an <see cref="IAesKeyProvider"/> the first time anything touches that type. It is
/// one injector for the process, so a test class that sets up its own takes it away from every other class, and
/// with xUnit running classes in parallel it is not knowable which one wins.
/// </para>
/// <para>
/// That went wrong as soon as a second class needed something: whichever class touched <c>WebConnection</c> first
/// found an injector that had no <see cref="IAesKeyProvider"/> in it, and
/// <c>Cannot dynamically create an instance of type IAesKeyProvider</c> came out of a static constructor, which
/// then stays broken for the rest of the run. So the registrations live here, once, and no test class sets up its
/// own.
/// </para>
/// </remarks>
internal static class TestInjector
{
    [ModuleInitializer]
    internal static void Initialize() => IoC.Update(CreateServices().BuildServiceProvider());

    /// <summary>
    /// The registrations every test in the assembly runs with. A system test that needs more than these adds to
    /// what comes back from here instead of starting from an empty collection, so that everything the other
    /// classes resolve is still there afterwards.
    /// </summary>
    internal static IServiceCollection CreateServices() => new ServiceCollection()
        .AddLogging()
        .AddSingleton<IGen24JsonService, Gen24JsonService>()
        .AddSingleton<IAesKeyProvider, TestAesKeyProvider>()
        // Gen24DataCollector asks the injector for one of these per inverter it polls.
        .AddTransient<IGen24Service, Gen24Service>()
        // A settings tab of the client holds one of these to write with. Nothing here writes, but the field
        // is initialized when the tab is built, so it has to resolve.
        .AddSingleton<IWebClientService, WebClientService>()
        // A dialog view model resolves its presenter when it is built. Its tests fill in its fields and never
        // show it, so the presenter that presents nothing is all they need.
        .AddSingleton<IDialogPresenter, FakeDialogPresenter>()
        // The inverter settings tab asks this for the inverter's own words. With nothing loaded it answers
        // with the key it was given, which is what a test without an inverter wants anyway.
        .AddSingleton<IGen24LocalizationService, Gen24LocalizationService>()
        // AwattarService resolves this in its own constructor, so the system test that builds one cannot put it
        // in place itself. Nothing else in the solution asks the injector for the WPF app's settings.
        .AddSingleton<SettingsBase, TestSettings>()
        // The Solar Web switch, which the house block and the power flow page take. The app's is the main view
        // model; a test that wants to throw it registers its own instance over this one and holds on to it.
        .AddSingleton<IPowerDisplayOptions, FakePowerDisplayOptions>();
}
