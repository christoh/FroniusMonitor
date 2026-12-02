using System.Reflection;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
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
/// on the desktop, in every page window - and in no dialog window. See the memory document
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

        // Logged in, as it is whenever a page or a dialog can be opened from the menu at all; the bars hide
        // themselves before that.
        mainViewModel.IsReady = true;

        await HeadlessAvalonia.StartDesktopAsync(presenter, services => services
            .AddSingleton(mainViewModel)
            // The chart dialogs resolve it when they are built.
            .AddSingleton<IUpdateService>(mainViewModel.UpdateService));

        return (presenter, mainViewModel);
    }

    private static T? BarOf<T>(Window window) where T : Control => window.GetVisualDescendants().OfType<T>().SingleOrDefault();

    private static AppMenuBar MenuBarOf(Window window) => Assert.IsType<AppMenuBar>(BarOf<AppMenuBar>(window));

    private static DisplaySwitches SwitchesOf(Window window) => Assert.IsType<DisplaySwitches>(BarOf<DisplaySwitches>(window));

    /// <summary>What a dialog window is: no bars, not even asked for, and none built.</summary>
    private static void AssertHasNoBars(ChildWindow window)
    {
        Assert.False(window.ShowsMenuBarAndSwitches);
        Assert.Null(BarOf<AppMenuBar>(window));
        Assert.Null(BarOf<DisplaySwitches>(window));
    }

    /// <summary>Whether the bar is on screen: the control is effectively visible and so is the panel inside it.</summary>
    private static bool IsShown(UserControl bar) => bar.IsEffectivelyVisible && bar.Content is Control { IsVisible: true } && bar.Bounds.Height > 0;

    /// <summary>Opens a page with a body of <see cref="PageWidth"/> by <see cref="PageHeight"/> in its window and returns the window.</summary>
    private static Task<ChildWindow> ShowPageAsync(WindowPresenter presenter, string title, Action<TestPage>? configure = null) =>
        // A size on the content, not on the page: an explicit size on the body of a resizable window is lifted
        // off it and becomes the size the whole window opens at (ChildWindow.ApplyContentLimits).
        HeadlessAvalonia.ShowPageAsync(presenter, title, page =>
        {
            page.Content = new Border { Width = PageWidth, Height = PageHeight };
            configure?.Invoke(page);
        });

    [Fact]
    public Task A_page_window_has_the_menu_bar_above_its_page_and_the_switches_below() => HeadlessAvalonia.RunAsync(async () =>
    {
        var (presenter, _) = await StartAsync();

        var window = await ShowPageAsync(presenter, "Page");
        Assert.True(window.ShowsMenuBarAndSwitches);
        var page = Assert.IsType<TestPage>(window.HostedContent);
        var menuBar = MenuBarOf(window);
        var switches = SwitchesOf(window);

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

        var window = HeadlessAvalonia.WindowOf("Settings");
        AssertHasNoBars(window);

        dialog.Accept();
        await shown;
    });

    [Fact]
    public Task A_message_box_has_neither_bar() => HeadlessAvalonia.RunAsync(async () =>
    {
        await StartAsync();

        var shown = new MessageBoxViewModel(new MessageBox { Title = "A question", Text = "Really?" }).ShowDialogAsync();
        await HeadlessAvalonia.SettleAsync();

        var window = HeadlessAvalonia.WindowOf("A question");
        AssertHasNoBars(window);

        window.Close();
        await HeadlessAvalonia.SettleAsync();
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

        var window = await ShowPageAsync(presenter, "Page");
        var menuBar = MenuBarOf(window);
        var switches = SwitchesOf(window);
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

        var window = await ShowPageAsync(presenter, "Page");
        var menuBar = MenuBarOf(window);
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
    /// A page window is the resizable window with the bars; the page declares a minimum height.
    /// </summary>
    [Fact]
    public Task A_resizable_window_with_the_bars_adds_their_height_to_the_body_minimum() => HeadlessAvalonia.RunAsync(async () =>
    {
        var (presenter, _) = await StartAsync();

        var window = await ShowPageAsync(presenter, "Page", page => page.MinHeight = PageMinimumHeight);
        Assert.True(window.CanResize);
        var body = Assert.IsType<TestPage>(window.HostedContent);
        var menuBar = MenuBarOf(window);
        var switches = SwitchesOf(window);
        Assert.True(menuBar.Bounds.Height > 0);
        Assert.True(switches.Bounds.Height > 0);
        var bars = menuBar.Bounds.Height + switches.Bounds.Height;

        Assert.Equal(PageMinimumHeight + bars, window.MinHeight, 3);

        // At its minimum the body is just as tall as it may be, and below the menu bar, not over it.
        window.Height = window.MinHeight;
        await HeadlessAvalonia.SettleAsync();
        Assert.Equal(PageMinimumHeight, body.Bounds.Height, 3);
        Assert.True(body.TranslatePoint(new Point(0, 0), window)!.Value.Y >= menuBar.TranslatePoint(new Point(0, menuBar.Bounds.Height), window)!.Value.Y - 0.5,
            "the body should start below the menu bar");

        // Not resizable, the window has no minimum, as before; resizable again, the bars count again.
        window.IsUserResizable = false;
        await HeadlessAvalonia.SettleAsync();
        Assert.Equal(0, window.MinHeight);

        window.IsUserResizable = true;
        await HeadlessAvalonia.SettleAsync();
        Assert.Equal(PageMinimumHeight + bars, window.MinHeight, 3);
    });

    /// <summary>More than the page's content, so that the minimum is the page's and not what is on it.</summary>
    private const double PageMinimumHeight = 320;

    /// <summary>A dialog window has no bars, so the body's minimum is the window's, as it always was.</summary>
    [Fact]
    public Task A_resizable_window_without_the_bars_takes_the_body_minimum_as_it_is() => HeadlessAvalonia.RunAsync(async () =>
    {
        await StartAsync();

        var dialog = new FixedSizeTestDialog(new DialogParameters { Title = "Plain", IsResizeable = true });
        var shown = dialog.ShowDialogAsync();
        await HeadlessAvalonia.SettleAsync();

        Assert.Equal(FixedSizeTestDialogView.DeclaredMinimumHeight, HeadlessAvalonia.WindowOf("Plain").MinHeight);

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

        var wide = await SwitchesInWindowAsync(WideWidth);
        var wideBounds = TogglesOf(wide).Select(toggle => BoundsIn(toggle, wide)).ToList();
        Assert.Single(wideBounds.Select(bounds => bounds.Y).Distinct());
        Assert.Equal(16, wideBounds[0].X, 3);
        Assert.Equal(24, wideBounds[1].X - wideBounds[0].Right, 3);
        Assert.Equal(24, wideBounds[2].X - wideBounds[1].Right, 3);

        // Every switch is as tall as the compact form switches of the dialogs and centred in its row.
        Assert.All(TogglesOf(wide), toggle =>
        {
            Assert.Equal(16, toggle.Height);
            Assert.Equal(VerticalAlignment.Center, toggle.VerticalAlignment);
        });

        static IReadOnlyList<ToggleButton> TogglesOf(DisplaySwitches switches) => switches.GetVisualDescendants().OfType<ToggleButton>().ToList();

        static Rect BoundsIn(Visual visual, Visual ancestor) => new(visual.TranslatePoint(new Point(0, 0), ancestor)!.Value, visual.Bounds.Size);
    });

    /// <summary>Narrower than the three switches in one row, in English as in German.</summary>
    private const double NarrowWidth = 300;

    /// <summary>
    /// Wide enough for the three switches in one row. With the app's own switch template (<c>ToggleButton.OnOff</c>
    /// in <c>Styles/Buttons.axaml</c>) they need far more than a plain toggle: at 640 they already open in three rows.
    /// </summary>
    private const double WideWidth = 1600;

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

        var items = await OpenMenuAsync(await ShowPageAsync(presenter, "Page"), Resources.Settings);

        // The server and the user management; the fake update service has no devices with settings.
        Assert.Equal(mainViewModel.SettingsItems.Count, items.Count);
        Assert.Equal(2, items.Count);
        Assert.All(items, item => Assert.Same(mainViewModel.SettingsCommand, item.Command));
        Assert.Equal(mainViewModel.SettingsItems, items.Select(item => item.CommandParameter));
        AssertLooksLikeGeneratedEntries(items, mainViewModel.SettingsItems);
    });

    /// <summary>The same for the Details menu and <c>ShowDetailsCommand</c>.</summary>
    [Fact]
    public Task The_details_menu_of_a_page_window_runs_the_main_view_models_command() => HeadlessAvalonia.RunAsync(async () =>
    {
        var (presenter, mainViewModel) = await StartAsync();
        var device = new TestDevice("device-x");
        ((FakeUpdateService)mainViewModel.UpdateService).DetailDevices = [device];

        var item = Assert.Single(await OpenMenuAsync(await ShowPageAsync(presenter, "Page"), Resources.Details));
        Assert.Same(mainViewModel.ShowDetailsCommand, item.Command);
        Assert.Same(device, item.CommandParameter);
        AssertLooksLikeGeneratedEntries([item], [device]);
    });

    /// <summary>
    /// What the entries the Details and Settings menus generate from their items have in common, whatever the menu
    /// binds the command of: the item itself as the caption and as the command parameter - the caption is the
    /// resource "Unknown" for an item that is <c>null</c> - and the padding of every entry of the bar.
    /// </summary>
    private static void AssertLooksLikeGeneratedEntries(IReadOnlyList<MenuItem> entries, IEnumerable<object> items)
    {
        Assert.Equal(items, entries.Select(entry => entry.Header));
        Assert.Equal(items, entries.Select(entry => entry.CommandParameter));
        Assert.All(entries, entry => Assert.Equal(MenuEntryPadding, entry.Padding));
    }

    /// <summary>The padding of the entries of the Details, Settings and View menus: roomier than Fluent's own.</summary>
    private static readonly Thickness MenuEntryPadding = new(8, 12);

    /// <summary>
    /// The entries of the View menu have the padding of the generated ones - they are written out one by one in the
    /// XAML - and the two entries of the user menu, change password and log out, have none of their own, as
    /// they never had.
    /// </summary>
    [Fact]
    public Task The_view_menu_entries_have_the_menu_padding_and_the_user_menu_entries_have_the_default_one() => HeadlessAvalonia.RunAsync(async () =>
    {
        var (presenter, _) = await StartAsync();

        var window = await ShowPageAsync(presenter, "Page");
        var viewEntries = await OpenMenuAsync(window, Resources.View);
        Assert.Equal(5, viewEntries.Count);
        Assert.All(viewEntries, entry => Assert.Equal(MenuEntryPadding, entry.Padding));

        var menuBar = MenuBarOf(window);
        var userButton = menuBar.GetVisualDescendants().OfType<Button>().Single(button => button.Flyout is MenuFlyout { Placement: PlacementMode.BottomEdgeAlignedRight });
        var userEntries = await OpenFlyoutAsync(userButton);
        Assert.Equal(2, userEntries.Count);
        Assert.All(userEntries, entry => Assert.Equal(UserMenuEntryPadding, entry.Padding));
        Assert.NotEqual(MenuEntryPadding, UserMenuEntryPadding);
    });

    /// <summary>
    /// What a menu entry has of its own under Fluent: none - the room around the caption comes from the theme's
    /// template. Pinned so that a change of ours cannot move it.
    /// </summary>
    private static readonly Thickness UserMenuEntryPadding = new(0);

    private sealed record TestDevice(string Key) : IKeyedDevice
    {
        public object Device => Key;
    }

    /// <summary>Opens the flyout of the menu bar button with that caption and returns the entries it generated.</summary>
    private static Task<IReadOnlyList<MenuItem>> OpenMenuAsync(Window window, string caption)
    {
        var menuBar = MenuBarOf(window);
        return OpenFlyoutAsync(menuBar.GetVisualDescendants().OfType<Button>().Single(button => Equals(button.Content, caption)));
    }

    /// <summary>Opens the flyout of that button and returns the entries it shows.</summary>
    private static async Task<IReadOnlyList<MenuItem>> OpenFlyoutAsync(Button button)
    {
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
    /// The two chart dialogs are opened without the bars, the way <c>MainViewModel</c> opens them: they had them for
    /// a few hours on 2026-12-02 and the user wanted them gone - a dialog window never has the bars. Neither chart has
    /// a server to load from here, which each reports in a message box of its own; the chart's window is up all the
    /// same.
    /// </summary>
    [Theory]
    [InlineData(nameof(MainViewModel.ShowEnergyChartCommand))]
    [InlineData(nameof(MainViewModel.ShowSolarWebChartCommand))]
    public Task The_chart_dialogs_open_without_the_bars(string commandName) => HeadlessAvalonia.RunAsync(async () =>
    {
        var (presenter, mainViewModel) = await StartAsync();

        var (command, title) = commandName == nameof(MainViewModel.ShowEnergyChartCommand)
            ? (mainViewModel.ShowEnergyChartCommand, Resources.ElectricityPrice)
            : (mainViewModel.ShowSolarWebChartCommand, Resources.SolarWeb);

        var shown = command.ExecuteAsync(null);
        await HeadlessAvalonia.SettleAsync();

        var window = HeadlessAvalonia.WindowOf(title);
        AssertHasNoBars(window);

        foreach (var messageBox in HeadlessAvalonia.Windows.OfType<ChildWindow>().Where(child => child != window).ToList())
        {
            messageBox.Close();
        }

        ((IDialogPresenter)presenter).CloseAll();
        await HeadlessAvalonia.SettleAsync();
        await shown;
        Assert.DoesNotContain(window, HeadlessAvalonia.Windows);
    });

    /// <summary>The height the page asks for in <see cref="A_page_gets_the_height_it_asks_for_and_its_window_the_bars_on_top"/>.</summary>
    private const double RequestedPageHeight = 400;

    /// <summary>
    /// <see cref="InitialWindowSize"/> is the size of the page, not of the window: a page window opens taller by
    /// what the menu bar and the switches take, so the page gets the height it was tuned for and shows no scroll bar
    /// it did not show before the bars. At least that height, not exactly: the bars' height is rounded up and one
    /// added for the layout rounding of a scaled screen (<c>ChildWindow.BarsHeightAt</c>), so the page may get up to
    /// two more. Once the window is up its height is the user's: narrowing it
    /// until the switches wrap takes the second row out of the page, not out of the user's choice.
    /// </summary>
    [Fact]
    public Task A_page_gets_the_height_it_asks_for_and_its_window_the_bars_on_top() => HeadlessAvalonia.RunAsync(async () =>
    {
        var (presenter, _) = await StartAsync();

        var (window, page, bars) = await ShowSizedPageAsync(presenter, "Sized", WideWidth, RequestedPageHeight);

        // Not vacuous: one row now, so that narrowing below can wrap them.
        Assert.False(SwitchesHaveWrapped(window), "the switches should open in one row at this width");

        Assert.True(bars > 0);
        AssertPageGetsWhatItAskedFor(window, page, bars);
        Assert.Equal(SizeToContent.Manual, window.SizeToContent);
        var openedHeight = window.Height;

        window.Width = NarrowWidth;
        await HeadlessAvalonia.SettleAsync();

        Assert.True(SwitchesHaveWrapped(window), "the switches should have wrapped at this width");
        Assert.Equal(openedHeight, window.Height);
        Assert.True(page.Bounds.Height < RequestedPageHeight - 0.5, $"{page.Bounds.Height}: the second row of switches should come out of the page");
    });

    /// <summary>
    /// The same in a window so narrow that the switches open in more than one row - the battery page opens 680 wide,
    /// which German does not fit into. What counts is the height of the bars at the width the window opens with.
    /// </summary>
    [Fact]
    public Task A_narrow_page_window_counts_the_switches_in_as_many_rows_as_they_wrap_into() => HeadlessAvalonia.RunAsync(async () =>
    {
        var (presenter, _) = await StartAsync();

        var (window, page, bars) = await ShowSizedPageAsync(presenter, "Narrow", NarrowWidth, RequestedPageHeight);

        Assert.True(SwitchesHaveWrapped(window), "not vacuous: the switches should open wrapped at this width");
        Assert.Equal(NarrowWidth, window.Width);
        AssertPageGetsWhatItAskedFor(window, page, bars);
    });

    /// <summary>
    /// The page has at least <see cref="RequestedPageHeight"/> and at most two more - the rounding up of the bars'
    /// height and the one added to it - and the window is the page plus the bars as laid out.
    /// </summary>
    private static void AssertPageGetsWhatItAskedFor(Window window, Control page, double bars)
    {
        Assert.InRange(page.Bounds.Height, RequestedPageHeight, RequestedPageHeight + 2);
        Assert.Equal(page.Bounds.Height + bars, window.Height, 3);
    }

    /// <summary>
    /// A window without the bars opens at exactly the size its body asks for, as it always did - here a dialog
    /// body, with a <see cref="MainViewModel"/> that would show the bars if the window had them.
    /// </summary>
    [Fact]
    public Task A_window_without_the_bars_opens_at_the_size_its_body_asks_for() => HeadlessAvalonia.RunAsync(async () =>
    {
        await StartAsync();

        var dialog = new SizedTestDialog(new DialogParameters { Title = "Sized dialog", IsResizeable = true });
        var shown = dialog.ShowDialogAsync();
        await HeadlessAvalonia.SettleAsync();

        var window = HeadlessAvalonia.WindowOf("Sized dialog");
        Assert.False(window.ShowsMenuBarAndSwitches);
        Assert.Equal(SizedTestDialogView.InitialWidth, window.Width);
        Assert.Equal(SizedTestDialogView.InitialHeight, window.Height);
        Assert.Equal(SizedTestDialogView.InitialHeight, Assert.IsType<SizedTestDialogView>(window.HostedContent).Bounds.Height, 3);

        await dialog.AbortAsync();
        await shown;
    });

    /// <summary>
    /// The screen still caps the window, bars included: a page that asks for more than the screen has gets a window
    /// exactly as tall as the presenter's cap - the working area, less the window's decorations - and the page gets
    /// what is left of it.
    /// </summary>
    [Fact]
    public Task A_page_window_with_the_bars_is_still_capped_to_the_screen() => HeadlessAvalonia.RunAsync(async () =>
    {
        var (presenter, _) = await StartAsync();

        var (window, page, bars) = await ShowSizedPageAsync(presenter, "Oversized", 640, 100_000);

        var cap = HeadlessAvalonia.PageWindowHeightCap(window);
        Assert.Equal(cap, window.Height, 3);
        Assert.Equal(cap - bars, page.Bounds.Height, 3);
    });

    /// <summary>
    /// Opens a page that asks for this size in its own XAML's way, with nothing on it that has a size of its own, and
    /// returns its window, the page and the height the two bars take on screen.
    /// </summary>
    private static async Task<(ChildWindow Window, TestPage Page, double Bars)> ShowSizedPageAsync(WindowPresenter presenter, string title, double width, double height)
    {
        var window = await HeadlessAvalonia.ShowPageAsync(presenter, title, page =>
        {
            InitialWindowSize.SetWidth(page, width);
            InitialWindowSize.SetHeight(page, height);
        });

        var page = Assert.IsType<TestPage>(window.HostedContent);
        var menuBar = MenuBarOf(window);
        var switches = SwitchesOf(window);
        Assert.True(IsShown(menuBar));
        Assert.True(IsShown(switches));
        return (window, page, menuBar.Bounds.Height + switches.Bounds.Height);
    }

    private static bool SwitchesHaveWrapped(Window window) =>
        SwitchesOf(window).GetVisualDescendants().OfType<ToggleButton>().Select(toggle => toggle.Bounds.Y).Distinct().Count() > 1;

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
            var page = await ShowPageAsync(presenter, "Page");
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
