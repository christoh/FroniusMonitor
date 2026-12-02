using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Headless;
using Avalonia.Markup.Xaml.Styling;
using Avalonia.Themes.Fluent;
using Avalonia.Threading;
using De.Hochstaetter.Fronius;
using De.Hochstaetter.Fronius.Extensions;
using De.Hochstaetter.HomeAutomationClient;
using De.Hochstaetter.HomeAutomationClient.Contracts;
using De.Hochstaetter.HomeAutomationClient.Services;
using De.Hochstaetter.HomeAutomationClient.Services.Presentation;
using De.Hochstaetter.HomeAutomationClient.ViewModels;
using De.Hochstaetter.HomeAutomationClient.Views;
using De.Hochstaetter.HomeAutomationServerTests.UnitTests.Fakes;

namespace De.Hochstaetter.HomeAutomationServerTests.UnitTests;

/// <summary>
/// The application these tests run in: the Fluent theme, because the controls under test use its resources, the
/// client's own loading indicators, because the busy animation of a dialog window is built from them, the style of
/// the detail view gauges, because what that one does is under test itself, and the client's switch template,
/// because the bar tests measure the switches.
/// </summary>
/// <remarks>
/// Not the client's <c>App</c>. That one builds the whole container and puts the main window up, which needs a
/// server to log in to; these tests want an application and nothing else.
/// </remarks>
public sealed class HeadlessTestApplication : Application
{
    public override void Initialize()
    {
        Styles.Add(new FluentTheme());

        // The real style, so that a test reads what the app does and not a copy of it. Its other setters reach
        // for resources this application does not have; a DynamicResource that resolves to nothing simply leaves
        // the property alone, which is what the gauges of these tests want anyway.
        // The real switch template (ToggleButton.OnOff), before DetailViews.axaml as in App.axaml, so that the
        // switches of DisplaySwitches have the size and wrap width they have in the app, not a Fluent toggle's.
        foreach (var style in (string[])["Styles/Buttons.axaml", "Styles/DetailViews.axaml"])
        {
            Styles.Add(new StyleInclude(new Uri("avares://HomeAutomationClient/"))
            {
                Source = new Uri($"avares://HomeAutomationClient/{style}"),
            });
        }

        // The client's own palette, taken from the real App.axaml rather than listed again here. A view that
        // colors itself from code - every detail view does, through InverterBackgroundColor and its like - reads
        // Application.Current.Resources.ThemeDictionaries[variant][key] directly, so the entries have to be on
        // this application's own dictionary and not merely reachable through a merged one. Loading the client's
        // App fills its Resources and touches nothing else: its theme handler never fires, because it never
        // becomes Application.Current.
        var client = new App();
        client.Initialize();

        foreach (var (variant, palette) in client.Resources.ThemeDictionaries)
        {
            // Entry by entry: a ResourceDictionary belongs to one owner, and that one is the client's App.
            var copy = new ResourceDictionary();
            ((ResourceDictionary)palette).Apply(entry => copy.Add(entry.Key, entry.Value));
            Resources.ThemeDictionaries[variant] = copy;
        }

        Resources.MergedDictionaries.Add(new ResourceInclude(new Uri("avares://HomeAutomationClient/"))
        {
            Source = new Uri("avares://HomeAutomationClient/Assets/LoadingIndicators.Avalonia/LoadingIndicators.axaml"),
        });
    }
}

/// <summary>
/// One headless Avalonia session for the whole test run, and the one thread its windows live on.
/// </summary>
/// <remarks>
/// <para>
/// Everything Avalonia does has to happen on that thread, so a test body is handed to <see cref="RunAsync"/>
/// rather than run where xUnit started it. The session is started once and kept: starting one costs a UI thread
/// and a platform, and windows are global to it anyway.
/// </para>
/// <para>
/// <b>These tests must not run in parallel with each other.</b> Windows, the focus and the container are one per
/// session, so two tests at once would see each other's. <see cref="AvaloniaCollection"/> is what serializes them;
/// put every test that touches Avalonia in it.
/// </para>
/// </remarks>
public static class HeadlessAvalonia
{
    /// <summary>
    /// A classic desktop lifetime, which is what makes these tests test the desktop head: the presenter asks it
    /// for the active window to own a new one, and <see cref="Windows"/> is how the tests see what is open.
    /// <c>HeadlessUnitTestSession</c> is not used for that reason - it brings a lifetime of its own that has no
    /// windows at all, so every assertion here would be about something else.
    /// </summary>
    private static readonly ClassicDesktopStyleApplicationLifetime lifetime;

    /// <summary>
    /// Explicit, and not a field initializer: a class with only field initializers is <c>beforefieldinit</c>, so
    /// the runtime may put the initialization off until a static <b>field</b> is read - and <see cref="RunAsync"/>
    /// reads none. Avalonia was never started, the posted work sat in a dispatcher with no loop behind it, and the
    /// run hung with no output at all. A static constructor makes initialization happen before any member is used.
    /// </summary>
    static HeadlessAvalonia()
    {
        lifetime = StartUiThread();
    }

    /// <summary>
    /// Starts the UI thread and waits until Avalonia is up on it.
    /// </summary>
    /// <remarks>
    /// <b>Everything the new thread uses is a local of this method.</b> Reading a static of this class from there
    /// would block it on the class initializer that is running right here, while this thread waits for the new one
    /// to report that it has started - a deadlock that looks exactly like a test run that never produces output.
    /// </remarks>
    private static ClassicDesktopStyleApplicationLifetime StartUiThread()
    {
        var started = new TaskCompletionSource();
        var desktop = new ClassicDesktopStyleApplicationLifetime { ShutdownMode = ShutdownMode.OnExplicitShutdown };

        var uiThread = new Thread(() =>
        {
            try
            {
                AppBuilder.Configure<HeadlessTestApplication>()
                    .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = true })
                    .SetupWithLifetime(desktop);

                started.SetResult();
            }
            catch (Exception ex)
            {
                started.SetException(ex);
                return;
            }

            desktop.Start([]);
        })
        {
            IsBackground = true,
            Name = "Avalonia test UI",
        };

        if (OperatingSystem.IsWindows())
        {
            uiThread.SetApartmentState(ApartmentState.STA);
        }

        uiThread.Start();
        started.Task.GetAwaiter().GetResult();
        return desktop;
    }

    /// <summary>Runs a test body on the UI thread and waits for it, assertion failures included.</summary>
    public static Task RunAsync(Func<Task> body) => Dispatcher.UIThread.InvokeAsync(body);

    /// <summary>
    /// Lets the dispatcher run what the test posted and the windows settle. Layout, showing a window and closing
    /// one are all queued work, so an assertion straight after the call that caused them would read the state
    /// before it happened.
    /// </summary>
    public static async Task SettleAsync()
    {
        for (var round = 0; round < 8; round++)
        {
            await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background).GetTask().ConfigureAwait(true);
            await Task.Delay(1).ConfigureAwait(true);
        }
    }

    /// <summary>
    /// Puts a container behind <see cref="IoC"/> with the presenters and whatever else the test needs, and takes
    /// the windows of the previous test down.
    /// </summary>
    /// <remarks>
    /// On top of <see cref="TestInjector.CreateServices"/>, never from an empty collection: the injector is one
    /// for the process, and the hosted server tests run beside these. <c>IdentityController</c> reaches for the
    /// <c>IAesKeyProvider</c> through it in a static field, and a container without one, in place at the moment
    /// that field is first read, left every login of the run answering 500 - which is how the power flow page's
    /// tests, by taking a second longer, made fifteen user management tests fail on 2026-09-16.
    /// </remarks>
    public static void Reset(Action<IServiceCollection>? register = null)
    {
        foreach (var window in Windows.ToList())
        {
            window.Close();
        }

        var services = TestInjector.CreateServices();
        register?.Invoke(services);
        IoC.Update(services.BuildServiceProvider());
    }

    /// <summary>
    /// The desktop head as the tests of the presenters want it: a <see cref="WindowPresenter"/> behind both
    /// presenter contracts, a transient <see cref="TestPage"/>, and a main window titled "main" for a new window to
    /// belong to and open in front of, as the real main window is.
    /// </summary>
    /// <param name="presenter">The presenter to use, for a test that needs it before the container exists.</param>
    /// <param name="register">Whatever else the test puts into the container.</param>
    public static async Task<(WindowPresenter Presenter, Window MainWindow)> StartDesktopAsync(WindowPresenter? presenter = null, Action<IServiceCollection>? register = null)
    {
        presenter ??= new WindowPresenter();

        Reset(services =>
        {
            services
                .AddSingleton<IDialogPresenter>(presenter)
                .AddSingleton<IPagePresenter>(presenter)
                .AddTransient<TestPage>();

            register?.Invoke(services);
        });

        var mainWindow = new Window { Title = "main", Width = 400, Height = 300 };
        mainWindow.Show();
        await SettleAsync();
        return (presenter, mainWindow);
    }

    /// <summary>
    /// The height <see cref="WindowPresenter"/> caps a page window at on the screen it is on: its share of the working
    /// area, less the height the window's decorations take - which the headless platform reports as none.
    /// </summary>
    public static double PageWindowHeightCap(Window window)
    {
        var screen = window.Screens.ScreenFromWindow(window) ?? window.Screens.Primary ?? window.Screens.All.Single();
        var decorations = window.FrameSize is { } frameSize ? Math.Max(0, frameSize.Height - window.ClientSize.Height) : 0;
        return screen.WorkingArea.Height / screen.Scaling * WindowPresenter.MaximumHeightFractionOfScreen - decorations;
    }

    /// <summary>The window of a dialog or a page that opened with this title; there has to be exactly one.</summary>
    public static ChildWindow WindowOf(string title) => Windows.OfType<ChildWindow>().Single(window => window.Title == title);

    /// <summary>
    /// Opens a <see cref="TestPage"/> for a device in a window of its own, the way <c>MainViewModel</c> opens a detail
    /// page, lets the windows settle and returns the new one - the page is its <see cref="ChildWindow.HostedContent"/>.
    /// </summary>
    public static async Task<ChildWindow> ShowPageAsync(WindowPresenter presenter, string title, Action<TestPage>? configure = null, string deviceKey = "device-a")
    {
        ((IPagePresenter)presenter).Show<TestPage>(deviceKey, title, page => configure?.Invoke(page));
        await SettleAsync();
        return WindowOf(title);
    }

    /// <summary>Every window that is open, which is what most of these tests assert on.</summary>
    public static IReadOnlyList<Window> Windows =>
        Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop ? desktop.Windows : [];

    /// <summary>
    /// A main view model built by hand rather than resolved: nothing on the paths under test reads the update
    /// service, and the fake is there so the field is not null where something does.
    /// </summary>
    public static MainViewModel CreateMainViewModel(IPagePresenter pagePresenter, IDialogPresenter dialogPresenter)
    {
        var webClient = new WebClientService();
        return new MainViewModel(webClient, new Gen24LocalizationService(webClient), new FakeUpdateService(), new FakeUriService(), pagePresenter, dialogPresenter);
    }
}

/// <summary>The collection every Avalonia test belongs to, so that none of them runs beside another.</summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class AvaloniaCollection
{
    public const string Name = "Avalonia";
}
