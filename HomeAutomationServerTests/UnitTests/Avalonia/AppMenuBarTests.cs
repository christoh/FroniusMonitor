using System.Reflection;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Controls.Primitives;
using Avalonia.LogicalTree;
using Avalonia.VisualTree;
using De.Hochstaetter.Fronius.Localization;
using De.Hochstaetter.HomeAutomationClient.Contracts;
using De.Hochstaetter.HomeAutomationClient.Controls;
using De.Hochstaetter.HomeAutomationClient.Models.Dialogs;
using De.Hochstaetter.HomeAutomationClient.Services.Presentation;
using De.Hochstaetter.HomeAutomationClient.ViewModels;
using De.Hochstaetter.HomeAutomationClient.ViewModels.Dialogs;
using De.Hochstaetter.HomeAutomationClient.Views;
using Microsoft.Extensions.DependencyInjection;

namespace De.Hochstaetter.HomeAutomationServerTests.UnitTests;

/// <summary>
/// The menu bar and the display switches of the app, which are one control each and sit in <c>MainView</c> and,
/// on the desktop, in every page window and in the dialog windows that ask for them. See the memory document
/// <c>DialogSystem.Lifecycle</c>.
/// </summary>
[Collection(AvaloniaCollection.Name)]
public sealed class AppMenuBarTests
{
    private const double PageWidth = 360;

    private const double PageHeight = 240;

    private static async Task<(WindowPresenter Presenter, MainViewModel MainViewModel)> StartAsync()
    {
        var presenter = new WindowPresenter();
        var mainViewModel = HeadlessAvalonia.CreateMainViewModel(presenter, presenter);

        HeadlessAvalonia.Reset(services => services
            .AddSingleton<IDialogPresenter>(presenter)
            .AddSingleton<IPagePresenter>(presenter)
            .AddSingleton(mainViewModel)
            // The chart dialogs resolve it when they are built.
            .AddSingleton<IUpdateService>(mainViewModel.UpdateService)
            .AddTransient<TestPage>());

        // Logged in, as it is whenever a page or a dialog can be opened from the menu at all; the bars hide
        // themselves before that.
        mainViewModel.IsReady = true;

        var mainWindow = new Window { Title = "main", Width = 400, Height = 300 };
        mainWindow.Show();
        await HeadlessAvalonia.SettleAsync();
        return (presenter, mainViewModel);
    }

    private static ChildWindow WindowOf(string title) => HeadlessAvalonia.Windows.OfType<ChildWindow>().Single(window => window.Title == title);

    private static T? BarOf<T>(Window window) where T : Control => window.GetVisualDescendants().OfType<T>().SingleOrDefault();

    /// <summary>Whether the bar is on screen: the control is effectively visible and so is the panel inside it.</summary>
    private static bool IsShown(UserControl bar) => bar.IsEffectivelyVisible && bar.Content is Control { IsVisible: true } && bar.Bounds.Height > 0;

    private static void ShowPage(WindowPresenter presenter, string title) =>
        // A size on the content, not on the page: an explicit size on the body of a resizable window is lifted
        // off it and becomes the size the whole window opens at (ChildWindow.ApplyContentLimits).
        ((IPagePresenter)presenter).Show<TestPage>("device-a", title, page => page.Content = new Border { Width = PageWidth, Height = PageHeight });

    [Fact]
    public Task A_page_window_has_the_menu_bar_above_its_page_and_the_switches_below() => HeadlessAvalonia.RunAsync(async () =>
    {
        var (presenter, _) = await StartAsync();

        ShowPage(presenter, "Page");
        await HeadlessAvalonia.SettleAsync();

        var window = WindowOf("Page");
        Assert.True(window.ShowsMenuBarAndSwitches);
        var page = Assert.IsType<TestPage>(window.HostedContent);
        var menuBar = Assert.IsType<AppMenuBar>(BarOf<AppMenuBar>(window));
        var switches = Assert.IsType<DisplaySwitches>(BarOf<DisplaySwitches>(window));

        Assert.True(IsShown(menuBar));
        Assert.True(IsShown(switches));

        var pageTop = page.TranslatePoint(new Point(0, 0), window)!.Value.Y;
        var pageBottom = page.TranslatePoint(new Point(0, page.Bounds.Height), window)!.Value.Y;
        Assert.True(menuBar.TranslatePoint(new Point(0, menuBar.Bounds.Height), window)!.Value.Y <= pageTop, "the menu bar should be above the page");
        Assert.True(switches.TranslatePoint(new Point(0, 0), window)!.Value.Y >= pageBottom, "the switches should be below the page");

        // A content-sized window grows by the two bars rather than squeezing the page.
        Assert.Equal(PageHeight, page.Bounds.Height);
        Assert.True(window.Height >= PageHeight + menuBar.Bounds.Height + switches.Bounds.Height - 0.5, $"{window.Height} too small for the page and both bars");
    });

    [Fact]
    public Task A_dialog_with_default_parameters_has_neither_bar_and_builds_neither() => HeadlessAvalonia.RunAsync(async () =>
    {
        await StartAsync();

        var dialog = new TestDialog(new DialogParameters { Title = "Settings", WindowKey = "device-a" });
        var shown = dialog.ShowDialogAsync();
        await HeadlessAvalonia.SettleAsync();

        var window = WindowOf("Settings");
        Assert.False(window.ShowsMenuBarAndSwitches);
        Assert.Null(BarOf<AppMenuBar>(window));
        Assert.Null(BarOf<DisplaySwitches>(window));

        dialog.Accept();
        await shown;
    });

    [Fact]
    public Task A_message_box_has_neither_bar() => HeadlessAvalonia.RunAsync(async () =>
    {
        await StartAsync();

        var shown = new MessageBoxViewModel(new MessageBox { Title = "A question", Text = "Really?" }).ShowDialogAsync();
        await HeadlessAvalonia.SettleAsync();

        var window = WindowOf("A question");
        Assert.False(window.ShowsMenuBarAndSwitches);
        Assert.Null(BarOf<AppMenuBar>(window));
        Assert.Null(BarOf<DisplaySwitches>(window));

        window.Close();
        await HeadlessAvalonia.SettleAsync();
        await shown;
    });

    [Fact]
    public Task A_dialog_that_asks_for_the_bars_gets_both() => HeadlessAvalonia.RunAsync(async () =>
    {
        await StartAsync();

        var dialog = new TestDialog(new DialogParameters { Title = "Chart", ShowsMenuBarAndSwitches = true });
        var shown = dialog.ShowDialogAsync();
        await HeadlessAvalonia.SettleAsync();

        var window = WindowOf("Chart");
        Assert.True(window.ShowsMenuBarAndSwitches);
        Assert.True(IsShown(Assert.IsType<AppMenuBar>(BarOf<AppMenuBar>(window))));
        Assert.True(IsShown(Assert.IsType<DisplaySwitches>(BarOf<DisplaySwitches>(window))));

        dialog.Accept();
        await shown;
    });

    /// <summary>
    /// The bars in a window take the container's <see cref="MainViewModel"/>, not the window they inherit as their
    /// data context, and creating them does not start it: <see cref="MainViewModel.Initialize"/> is the login, and
    /// it would put the login dialog up, or a message box where that fails.
    /// </summary>
    [Fact]
    public Task The_bars_of_a_window_work_on_the_main_view_model_without_starting_it() => HeadlessAvalonia.RunAsync(async () =>
    {
        var (presenter, mainViewModel) = await StartAsync();

        ShowPage(presenter, "Page");
        await HeadlessAvalonia.SettleAsync();

        var window = WindowOf("Page");
        var menuBar = Assert.IsType<AppMenuBar>(BarOf<AppMenuBar>(window));
        var switches = Assert.IsType<DisplaySwitches>(BarOf<DisplaySwitches>(window));
        Assert.Same(mainViewModel, menuBar.DataContext);
        Assert.Same(mainViewModel, switches.DataContext);

        // Started, it would have put the login dialog up in the main view - or, where building that fails, as it
        // does in this container, a message box saying so. Neither is there: the main window and the page are all.
        Assert.Null(mainViewModel.CurrentDialog);
        Assert.True(mainViewModel.DialogQueue.IsEmpty);
        Assert.Equal(["main", "Page"], HeadlessAvalonia.Windows.Select(window => window.Title));

        var includeInverterPower = switches.GetVisualDescendants().OfType<ToggleButton>().Single(toggle => Equals(toggle.Content, Resources.IncludeInverterPower));
        Assert.False(mainViewModel.IncludeInverterPower);
        includeInverterPower.IsChecked = true;
        Assert.True(mainViewModel.IncludeInverterPower);

        // And the other way round: a change elsewhere - the main window's switch - reaches this one.
        mainViewModel.IncludeInverterPower = false;
        Assert.False(includeInverterPower.IsChecked);
    });

    /// <summary>
    /// A closed window lets go of its content tree, so the bars in it are detached from the singleton they are bound
    /// to and do not keep the window alive. The page itself is still the window's <see cref="ChildWindow.HostedContent"/>.
    /// </summary>
    [Fact]
    public Task A_closed_window_detaches_its_bars() => HeadlessAvalonia.RunAsync(async () =>
    {
        var (presenter, _) = await StartAsync();

        ShowPage(presenter, "Page");
        await HeadlessAvalonia.SettleAsync();

        var window = WindowOf("Page");
        var menuBar = Assert.IsType<AppMenuBar>(BarOf<AppMenuBar>(window));
        Assert.True(menuBar.IsAttachedToVisualTree());

        window.Close();
        await HeadlessAvalonia.SettleAsync();

        Assert.Null(window.Content);
        Assert.False(menuBar.IsAttachedToVisualTree());
        Assert.Null(menuBar.FindLogicalAncestorOfType<Window>());
        Assert.IsType<TestPage>(window.HostedContent);
    });

    /// <summary>
    /// The main view has the same two controls, once each. Built without a <see cref="MainViewModel"/> in the
    /// container, so that nothing logs in: the controls are there whatever they are bound to.
    /// </summary>
    [Fact]
    public Task The_main_view_has_one_menu_bar_and_one_set_of_switches() => HeadlessAvalonia.RunAsync(() =>
    {
        HeadlessAvalonia.Reset();

        var mainView = new MainView();

        Assert.Single(mainView.GetLogicalDescendants().OfType<AppMenuBar>());
        Assert.Single(mainView.GetLogicalDescendants().OfType<DisplaySwitches>());
        return Task.CompletedTask;
    });

    /// <summary>
    /// A resizable window with the bars may get no smaller than the body's minimum plus the two bars. With the body's
    /// minimum alone it could, and the body was then arranged taller than its row, at a negative y, over the menu bar.
    /// </summary>
    [Fact]
    public Task A_resizable_window_with_the_bars_adds_their_height_to_the_body_minimum() => HeadlessAvalonia.RunAsync(async () =>
    {
        await StartAsync();

        // A body with a minimum height and a lifted explicit size, as the two chart dialogs have.
        var dialog = new FixedSizeTestDialog(new DialogParameters { Title = "Chart", IsResizeable = true, ShowsMenuBarAndSwitches = true });
        var shown = dialog.ShowDialogAsync();
        await HeadlessAvalonia.SettleAsync();

        var window = WindowOf("Chart");
        var body = Assert.IsType<FixedSizeTestDialogView>(window.HostedContent);
        var menuBar = Assert.IsType<AppMenuBar>(BarOf<AppMenuBar>(window));
        var switches = Assert.IsType<DisplaySwitches>(BarOf<DisplaySwitches>(window));
        Assert.True(menuBar.Bounds.Height > 0);
        Assert.True(switches.Bounds.Height > 0);
        var bars = menuBar.Bounds.Height + switches.Bounds.Height;

        Assert.Equal(FixedSizeTestDialogView.DeclaredMinimumHeight + bars, window.MinHeight, 3);
        Assert.Equal(FixedSizeTestDialogView.DeclaredMinimumWidth, window.MinWidth);

        // At its minimum the body is just as tall as it may be, and below the menu bar, not over it.
        window.Height = window.MinHeight;
        await HeadlessAvalonia.SettleAsync();
        Assert.Equal(FixedSizeTestDialogView.DeclaredMinimumHeight, body.Bounds.Height, 3);
        Assert.True(body.TranslatePoint(new Point(0, 0), window)!.Value.Y >= menuBar.TranslatePoint(new Point(0, menuBar.Bounds.Height), window)!.Value.Y - 0.5,
            "the body should start below the menu bar");

        // Not resizable, the window has no minimum, as before; resizable again, the bars count again.
        dialog.Parameters.IsResizeable = false;
        await HeadlessAvalonia.SettleAsync();
        Assert.Equal(0, window.MinHeight);

        dialog.Parameters.IsResizeable = true;
        await HeadlessAvalonia.SettleAsync();
        Assert.Equal(FixedSizeTestDialogView.DeclaredMinimumHeight + bars, window.MinHeight, 3);

        await dialog.AbortAsync();
        await shown;
    });

    /// <summary>The same dialog without the bars has the body's minimum as the window's, as it always had.</summary>
    [Fact]
    public Task A_resizable_window_without_the_bars_takes_the_body_minimum_as_it_is() => HeadlessAvalonia.RunAsync(async () =>
    {
        await StartAsync();

        var dialog = new FixedSizeTestDialog(new DialogParameters { Title = "Plain", IsResizeable = true });
        var shown = dialog.ShowDialogAsync();
        await HeadlessAvalonia.SettleAsync();

        Assert.Equal(FixedSizeTestDialogView.DeclaredMinimumHeight, WindowOf("Plain").MinHeight);

        await dialog.AbortAsync();
        await shown;
    });

    /// <summary>
    /// The switches wrap where the window is too narrow for one row - the German labels are long, and a page window
    /// can be narrow - and are one row with 24 between them where it is wide enough, as they always were.
    /// </summary>
    [Fact]
    public Task The_switches_wrap_in_a_narrow_window_and_stay_one_row_in_a_wide_one() => HeadlessAvalonia.RunAsync(async () =>
    {
        await StartAsync();

        var narrow = await SwitchesInWindowAsync(NarrowWidth);
        var narrowToggles = TogglesOf(narrow);
        Assert.Equal(3, narrowToggles.Count);

        foreach (var toggle in narrowToggles)
        {
            var bounds = BoundsIn(toggle, narrow);
            Assert.True(bounds.X >= 0 && bounds.Right <= narrow.Bounds.Width + 0.5, $"{toggle.Content} at {bounds} is cut off in {narrow.Bounds.Width}");
            Assert.True(bounds.Y >= 0 && bounds.Bottom <= narrow.Bounds.Height + 0.5, $"{toggle.Content} at {bounds} is cut off in {narrow.Bounds.Height}");
        }

        // Not vacuous: at this width they really do not fit into one row.
        Assert.True(narrowToggles.Select(toggle => BoundsIn(toggle, narrow).Y).Distinct().Count() > 1, "the switches should have wrapped");

        var wide = await SwitchesInWindowAsync(1600);
        var wideBounds = TogglesOf(wide).Select(toggle => BoundsIn(toggle, wide)).ToList();
        Assert.Single(wideBounds.Select(bounds => bounds.Y).Distinct());
        Assert.Equal(16, wideBounds[0].X, 3);
        Assert.Equal(24, wideBounds[1].X - wideBounds[0].Right, 3);
        Assert.Equal(24, wideBounds[2].X - wideBounds[1].Right, 3);

        static IReadOnlyList<ToggleButton> TogglesOf(DisplaySwitches switches) => switches.GetVisualDescendants().OfType<ToggleButton>().ToList();

        static Rect BoundsIn(Visual visual, Visual ancestor) => new(visual.TranslatePoint(new Point(0, 0), ancestor)!.Value, visual.Bounds.Size);
    });

    /// <summary>Narrower than the three switches in one row, in English as in German.</summary>
    private const double NarrowWidth = 300;

    private static async Task<DisplaySwitches> SwitchesInWindowAsync(double width)
    {
        var switches = new DisplaySwitches();
        var window = new Window { Title = $"Switches {width}", Width = width, SizeToContent = SizeToContent.Height, Content = switches };
        window.Show();
        await HeadlessAvalonia.SettleAsync();
        return switches;
    }

    /// <summary>
    /// The entries of the Settings menu in a page window run the main view model's <c>SettingsCommand</c>. The
    /// command is found through <c>ElementName=DetailsButton</c> from inside the flyout, so this pins that the name
    /// resolves in the menu bar's own name scope wherever the bar is.
    /// </summary>
    [Fact]
    public Task The_settings_menu_of_a_page_window_runs_the_main_view_models_command() => HeadlessAvalonia.RunAsync(async () =>
    {
        var (presenter, mainViewModel) = await StartAsync();
        mainViewModel.User = new UserInfo { UserName = "admin", Roles = Roles.Administrator };

        ShowPage(presenter, "Page");
        await HeadlessAvalonia.SettleAsync();

        var items = await OpenMenuAsync(WindowOf("Page"), Resources.Settings);

        // The server and the user management; the fake update service has no devices with settings.
        Assert.Equal(mainViewModel.SettingsItems.Count, items.Count);
        Assert.Equal(2, items.Count);
        Assert.All(items, item => Assert.Same(mainViewModel.SettingsCommand, item.Command));
        Assert.Equal(mainViewModel.SettingsItems, items.Select(item => item.CommandParameter));
    });

    /// <summary>The same for the Details menu and <c>ShowDetailsCommand</c>.</summary>
    [Fact]
    public Task The_details_menu_of_a_page_window_runs_the_main_view_models_command() => HeadlessAvalonia.RunAsync(async () =>
    {
        var (presenter, mainViewModel) = await StartAsync();
        var device = new TestDevice("device-x");
        ((FakeUpdateService)mainViewModel.UpdateService).DetailDevices = [device];

        ShowPage(presenter, "Page");
        await HeadlessAvalonia.SettleAsync();

        var item = Assert.Single(await OpenMenuAsync(WindowOf("Page"), Resources.Details));
        Assert.Same(mainViewModel.ShowDetailsCommand, item.Command);
        Assert.Same(device, item.CommandParameter);
    });

    private sealed record TestDevice(string Key) : IKeyedDevice
    {
        public object Device => Key;
    }

    /// <summary>Opens the flyout of the menu bar button with that caption and returns the entries it generated.</summary>
    private static async Task<IReadOnlyList<MenuItem>> OpenMenuAsync(Window window, string caption)
    {
        var menuBar = Assert.IsType<AppMenuBar>(BarOf<AppMenuBar>(window));
        var button = menuBar.GetVisualDescendants().OfType<Button>().Single(button => Equals(button.Content, caption));
        var flyout = Assert.IsType<MenuFlyout>(button.Flyout);
        flyout.ShowAt(button);
        await HeadlessAvalonia.SettleAsync();

        // The popup is not public, and its content lives in a top level of its own that no window lists.
        var popup = Assert.IsType<Popup>(typeof(PopupFlyoutBase).GetProperty("Popup", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)?.GetValue(flyout));
        var presenter = Assert.IsType<MenuFlyoutPresenter>(popup.Child);
        var items = presenter.GetRealizedContainers().OfType<MenuItem>().ToList();

        flyout.Hide();
        await HeadlessAvalonia.SettleAsync();
        return items;
    }

    /// <summary>
    /// The two chart dialogs are opened with the bars, the way <c>MainViewModel</c> opens them and not merely the way
    /// a test asks for them. Neither has a server to load from here, which each reports in a message box of its own;
    /// the chart's window is up all the same.
    /// </summary>
    [Theory]
    [InlineData(nameof(MainViewModel.ShowEnergyChartCommand))]
    [InlineData(nameof(MainViewModel.ShowSolarWebChartCommand))]
    public Task The_chart_dialogs_open_with_the_bars(string commandName) => HeadlessAvalonia.RunAsync(async () =>
    {
        var (presenter, mainViewModel) = await StartAsync();

        var (command, title) = commandName == nameof(MainViewModel.ShowEnergyChartCommand)
            ? (mainViewModel.ShowEnergyChartCommand, Resources.ElectricityPrice)
            : (mainViewModel.ShowSolarWebChartCommand, Resources.SolarWeb);

        var shown = command.ExecuteAsync(null);
        await HeadlessAvalonia.SettleAsync();

        var window = WindowOf(title);
        Assert.True(window.ShowsMenuBarAndSwitches);
        Assert.True(IsShown(Assert.IsType<AppMenuBar>(BarOf<AppMenuBar>(window))));
        Assert.True(IsShown(Assert.IsType<DisplaySwitches>(BarOf<DisplaySwitches>(window))));

        foreach (var messageBox in HeadlessAvalonia.Windows.OfType<ChildWindow>().Where(child => child != window).ToList())
        {
            messageBox.Close();
        }

        ((IDialogPresenter)presenter).CloseAll();
        await HeadlessAvalonia.SettleAsync();
        await shown;
        Assert.DoesNotContain(window, HeadlessAvalonia.Windows);
    });

    /// <summary>
    /// A logout closes the page windows and brings the main window to the front, restored if it was minimized: the
    /// logout may have been started from a page window that is gone now, and the login is in the main window.
    /// Through <see cref="IPagePresenter.CloseAll"/>, which is what <c>MainViewModel.Logout</c> calls.
    /// </summary>
    [Fact]
    public Task Closing_the_pages_for_a_logout_brings_the_main_window_back() => HeadlessAvalonia.RunAsync(async () =>
    {
        var (presenter, _) = await StartAsync();
        var mainWindow = HeadlessAvalonia.Windows.Single(window => window.Title == "main");
        var desktop = (IClassicDesktopStyleApplicationLifetime)Application.Current!.ApplicationLifetime!;
        desktop.MainWindow = mainWindow;

        try
        {
            ShowPage(presenter, "Page");
            await HeadlessAvalonia.SettleAsync();
            var page = WindowOf("Page");
            mainWindow.WindowState = WindowState.Minimized;
            await HeadlessAvalonia.SettleAsync();

            ((IPagePresenter)presenter).CloseAll();
            await HeadlessAvalonia.SettleAsync();

            Assert.DoesNotContain(page, HeadlessAvalonia.Windows);
            // Restored is what can be seen headless. Activated cannot: the headless platform reports every window that
            // was ever activated as active, a page activated over the main window included.
            Assert.NotEqual(WindowState.Minimized, mainWindow.WindowState);
        }
        finally
        {
            desktop.MainWindow = null;
        }
    });
}
