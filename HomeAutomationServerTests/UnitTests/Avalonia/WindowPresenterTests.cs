using Avalonia.Controls;
using De.Hochstaetter.Fronius;
using De.Hochstaetter.HomeAutomationClient.Contracts;
using De.Hochstaetter.HomeAutomationClient.Controls;
using De.Hochstaetter.HomeAutomationClient.Models.Dialogs;
using De.Hochstaetter.HomeAutomationClient.Services.Presentation;
using De.Hochstaetter.HomeAutomationClient.ViewModels.Dialogs;
using De.Hochstaetter.HomeAutomationClient.Views;
using Microsoft.Extensions.DependencyInjection;

namespace De.Hochstaetter.HomeAutomationServerTests.UnitTests;

/// <summary>
/// What the desktop head does with dialogs and detail pages: a window each, one per device, and the main window
/// left showing the dashboard. See the memory document <c>DialogSystem.Lifecycle</c>.
/// </summary>
[Collection(AvaloniaCollection.Name)]
public sealed class WindowPresenterTests
{
    /// <summary>A size for the test page to have, so that a window sized by its content has a number to be.</summary>
    private const double ContentWidth = 360;

    private const double ContentHeight = 240;

    private static async Task<(WindowPresenter Presenter, Window MainWindow)> StartAsync()
    {
        var presenter = new WindowPresenter();

        HeadlessAvalonia.Reset(services => services
            .AddSingleton<IDialogPresenter>(presenter)
            .AddSingleton<IPagePresenter>(presenter)
            .AddTransient<TestPage>());

        // Something for a new window to belong to and open in front of, as the real main window is.
        var mainWindow = new Window { Title = "main", Width = 400, Height = 300 };
        mainWindow.Show();
        await HeadlessAvalonia.SettleAsync();
        return (presenter, mainWindow);
    }

    private static ChildWindow WindowOf(string title) => HeadlessAvalonia.Windows.OfType<ChildWindow>().Single(window => window.Title == title);

    private static int WindowCount => HeadlessAvalonia.Windows.Count;

    [Fact]
    public Task A_non_modal_dialog_gets_a_window_of_its_own() => HeadlessAvalonia.RunAsync(async () =>
    {
        await StartAsync();

        var dialog = new TestDialog(new DialogParameters { Title = "Settings A", WindowKey = "device-a" });
        var shown = dialog.ShowDialogAsync();
        await HeadlessAvalonia.SettleAsync();

        Assert.Equal(2, WindowCount);
        var window = WindowOf("Settings A");
        Assert.IsType<TestDialogView>(window.HostedContent);
        Assert.Contains("Dialog", window.Classes);
        Assert.False(window.CanResize);
        Assert.False(shown.IsCompleted);

        dialog.Accept();
        await HeadlessAvalonia.SettleAsync();
        Assert.True(await shown);
        Assert.Equal(1, WindowCount);
    });

    [Fact]
    public Task The_busy_text_of_a_dialog_goes_to_its_own_window() => HeadlessAvalonia.RunAsync(async () =>
    {
        await StartAsync();

        var dialog = new TestDialog(new DialogParameters { Title = "Busy", WindowKey = "device-a" });
        var shown = dialog.ShowDialogAsync();
        await HeadlessAvalonia.SettleAsync();

        dialog.SetBusyText("working");
        Assert.Equal("working", WindowOf("Busy").BusyText);
        Assert.Equal("working", dialog.ReadBusyText());

        dialog.SetBusyText(null);
        Assert.Null(WindowOf("Busy").BusyText);

        dialog.Accept();
        await shown;
    });

    [Fact]
    public Task The_same_dialog_for_the_same_device_activates_the_window_that_is_open() => HeadlessAvalonia.RunAsync(async () =>
    {
        await StartAsync();

        var first = new TestDialog(new DialogParameters { Title = "Settings A", WindowKey = "device-a" });
        var firstShown = first.ShowDialogAsync();
        await HeadlessAvalonia.SettleAsync();

        var again = new TestDialog(new DialogParameters { Title = "Settings A", WindowKey = "device-a" });
        var againShown = again.ShowDialogAsync();
        await HeadlessAvalonia.SettleAsync();

        Assert.Equal(2, WindowCount);
        Assert.True(againShown.IsCompleted);
        Assert.False(await againShown);

        // Another device is another window.
        var other = new TestDialog(new DialogParameters { Title = "Settings B", WindowKey = "device-b" });
        var otherShown = other.ShowDialogAsync();
        await HeadlessAvalonia.SettleAsync();
        Assert.Equal(3, WindowCount);

        first.Accept();
        other.Accept();
        await firstShown;
        await otherShown;
    });

    [Fact]
    public Task Asking_again_for_a_minimized_dialog_brings_its_window_back() => HeadlessAvalonia.RunAsync(async () =>
    {
        await StartAsync();

        var dialog = new TestDialog(new DialogParameters { Title = "Minimized", WindowKey = "device-a" });
        var shown = dialog.ShowDialogAsync();
        await HeadlessAvalonia.SettleAsync();

        var window = WindowOf("Minimized");
        window.WindowState = WindowState.Minimized;
        await HeadlessAvalonia.SettleAsync();

        await new TestDialog(new DialogParameters { Title = "Minimized", WindowKey = "device-a" }).ShowDialogAsync();
        await HeadlessAvalonia.SettleAsync();

        Assert.NotEqual(WindowState.Minimized, window.WindowState);
        Assert.Equal(2, WindowCount);

        dialog.Accept();
        await shown;
    });

    [Fact]
    public Task Closing_the_window_aborts_the_dialog_and_releases_its_caller() => HeadlessAvalonia.RunAsync(async () =>
    {
        await StartAsync();

        var dialog = new TestDialog(new DialogParameters { Title = "Closed", WindowKey = "device-a" });
        var shown = dialog.ShowDialogAsync();
        await HeadlessAvalonia.SettleAsync();

        WindowOf("Closed").Close();
        await HeadlessAvalonia.SettleAsync();

        Assert.Equal(1, dialog.AbortCount);
        Assert.True(shown.IsCompleted);
        Assert.False(await shown);
        Assert.Equal(1, WindowCount);

        // And the device may be opened again once its window is gone.
        var again = new TestDialog(new DialogParameters { Title = "Closed", WindowKey = "device-a" });
        var againShown = again.ShowDialogAsync();
        await HeadlessAvalonia.SettleAsync();
        Assert.Equal(2, WindowCount);

        again.Accept();
        await againShown;
    });

    [Fact]
    public Task A_dialog_without_a_close_box_cannot_be_closed_by_its_chrome() => HeadlessAvalonia.RunAsync(async () =>
    {
        await StartAsync();

        var dialog = new TestDialog(new DialogParameters { Title = "No close box", ShowCloseBox = false, WindowKey = "device-a" });
        var shown = dialog.ShowDialogAsync();
        await HeadlessAvalonia.SettleAsync();

        var window = WindowOf("No close box");
        window.Close();
        await HeadlessAvalonia.SettleAsync();

        Assert.Contains(window, HeadlessAvalonia.Windows);
        Assert.Equal(0, dialog.AbortCount);

        // Its own code still closes it.
        dialog.Accept();
        await HeadlessAvalonia.SettleAsync();
        Assert.DoesNotContain(window, HeadlessAvalonia.Windows);
        await shown;
    });

    /// <summary>
    /// A dialog that is left standing is a window of the app in its own right, like a page window: not owned by
    /// the window it was opened from, so it neither sits in front of it for good nor goes when that one goes.
    /// Only the application shutting down takes it down, and that cannot be driven from a headless test.
    /// </summary>
    [Fact]
    public Task A_non_modal_dialog_is_not_owned_by_the_window_it_was_opened_from() => HeadlessAvalonia.RunAsync(async () =>
    {
        var (_, mainWindow) = await StartAsync();

        var dialog = new TestDialog(new DialogParameters { Title = "Standing", WindowKey = "device-a" });
        var shown = dialog.ShowDialogAsync();
        await HeadlessAvalonia.SettleAsync();
        var window = WindowOf("Standing");

        Assert.Null(window.Owner);
        Assert.Equal(WindowStartupLocation.CenterScreen, window.WindowStartupLocation);

        mainWindow.Close();
        await HeadlessAvalonia.SettleAsync();

        Assert.DoesNotContain(mainWindow, HeadlessAvalonia.Windows);
        Assert.Contains(window, HeadlessAvalonia.Windows);
        Assert.Equal(0, dialog.AbortCount);
        Assert.False(shown.IsCompleted);

        dialog.Accept();
        await shown;
    });

    /// <summary>
    /// A modal dialog belongs to the window it was opened from. It may refuse its own close box; it may not refuse
    /// that window closing. That veto is also a veto of the application shutdown it is part of - with
    /// <c>ShutdownMode.OnMainWindowClose</c> one open dialog left the process running after its last window had gone.
    /// </summary>
    [Fact]
    public Task Closing_the_owner_window_takes_a_modal_dialog_with_it_and_releases_its_caller() => HeadlessAvalonia.RunAsync(async () =>
    {
        var (_, mainWindow) = await StartAsync();

        var dialog = new TestDialog(new ModalTestDialogParameters { Title = "Owned" });
        var shown = dialog.ShowDialogAsync();
        await HeadlessAvalonia.SettleAsync();
        var window = WindowOf("Owned");
        Assert.Same(mainWindow, window.Owner);

        mainWindow.Close();
        await HeadlessAvalonia.SettleAsync();

        Assert.DoesNotContain(mainWindow, HeadlessAvalonia.Windows);
        Assert.DoesNotContain(window, HeadlessAvalonia.Windows);

        // Through the view model, so whoever awaits ShowDialogAsync is not left waiting for ever.
        Assert.Equal(1, dialog.AbortCount);
        Assert.True(shown.IsCompleted);
        Assert.False(await shown);
    });

    /// <summary>
    /// And the same for a modal dialog whose chrome has no close box: it cannot be dismissed by the user, which is
    /// not the same as being allowed to keep its owner - and the application - alive.
    /// </summary>
    [Fact]
    public Task Closing_the_owner_window_takes_a_modal_dialog_without_a_close_box_too() => HeadlessAvalonia.RunAsync(async () =>
    {
        var (_, mainWindow) = await StartAsync();

        var dialog = new TestDialog(new ModalTestDialogParameters { Title = "Unclosable", ShowCloseBox = false });
        var shown = dialog.ShowDialogAsync();
        await HeadlessAvalonia.SettleAsync();
        var window = WindowOf("Unclosable");

        mainWindow.Close();
        await HeadlessAvalonia.SettleAsync();

        Assert.DoesNotContain(mainWindow, HeadlessAvalonia.Windows);
        Assert.DoesNotContain(window, HeadlessAvalonia.Windows);
        Assert.True(shown.IsCompleted);
        await shown;
    });

    [Fact]
    public Task Turning_resizing_on_frees_the_maximum_the_body_declares() => HeadlessAvalonia.RunAsync(async () =>
    {
        await StartAsync();

        var dialog = new TestDialog(new DialogParameters { Title = "Resizable", WindowKey = "device-a" });
        var shown = dialog.ShowDialogAsync();
        await HeadlessAvalonia.SettleAsync();
        var window = WindowOf("Resizable");

        // This is what the event log tab of the inverter settings dialog does while it is on screen.
        dialog.Parameters.IsResizeable = true;
        await HeadlessAvalonia.SettleAsync();
        Assert.True(window.CanResize);
        Assert.True(double.IsPositiveInfinity(((TestDialogView)window.HostedContent!).MaxWidth));

        dialog.Parameters.IsResizeable = false;
        await HeadlessAvalonia.SettleAsync();
        Assert.False(window.CanResize);
        Assert.Equal(500, ((TestDialogView)window.HostedContent!).MaxWidth);

        dialog.Accept();
        await shown;
    });

    [Fact]
    public Task A_dialog_that_asks_for_resizing_up_front_gets_it_before_its_body_exists() => HeadlessAvalonia.RunAsync(async () =>
    {
        await StartAsync();

        var dialog = new TestDialog(new DialogParameters { Title = "Wide", IsResizeable = true, WindowKey = "device-a" });
        var shown = dialog.ShowDialogAsync();
        await HeadlessAvalonia.SettleAsync();

        var window = WindowOf("Wide");
        Assert.True(window.CanResize);
        Assert.True(double.IsPositiveInfinity(((TestDialogView)window.HostedContent!).MaxWidth));

        dialog.Accept();
        await shown;
    });

    /// <summary>
    /// A dialog body may declare the size its window opens at, the way a page does; a body that says nothing
    /// - every other test dialog here - is content sized, which the tests above rely on.
    /// </summary>
    [Fact]
    public Task A_dialog_body_may_declare_the_size_its_window_opens_at() => HeadlessAvalonia.RunAsync(async () =>
    {
        await StartAsync();

        var dialog = new SizedTestDialog(new DialogParameters { Title = "Sized dialog", WindowKey = "device-a", IsResizeable = true });
        var shown = dialog.ShowDialogAsync();
        await HeadlessAvalonia.SettleAsync();

        var window = WindowOf("Sized dialog");
        Assert.Equal(SizedTestDialogView.InitialWidth, window.Width);
        Assert.Equal(SizedTestDialogView.InitialHeight, window.Height);
        Assert.True(window.CanResize);

        await dialog.AbortAsync();
        await shown;
    });

    /// <summary>
    /// The chart dialogs state their size as a Width and a Height, which the dialog frame of MainView wants. In a
    /// resizable window that size is lifted off the body - a body 1160 wide stayed 1160 wide in a window dragged
    /// to 1600 (2026-09-20) - and becomes the size the window opens at, its minimum the window's; switched off, the
    /// body has its size back and the window is content sized again.
    /// </summary>
    [Fact]
    public Task A_resizable_window_lifts_the_explicit_size_off_its_body_and_opens_at_it() => HeadlessAvalonia.RunAsync(async () =>
    {
        await StartAsync();

        var dialog = new FixedSizeTestDialog(new DialogParameters { Title = "Fixed size", WindowKey = "device-a" });
        var shown = dialog.ShowDialogAsync();
        await HeadlessAvalonia.SettleAsync();
        var window = WindowOf("Fixed size");
        var body = (FixedSizeTestDialogView)window.HostedContent!;

        // Not resizable: the body keeps its size and the window is as big as the body, as before.
        Assert.Equal(FixedSizeTestDialogView.DeclaredWidth, body.Width);
        Assert.Equal(SizeToContent.WidthAndHeight, window.SizeToContent);

        dialog.Parameters.IsResizeable = true;
        await HeadlessAvalonia.SettleAsync();
        Assert.True(double.IsNaN(body.Width));
        Assert.True(double.IsNaN(body.Height));
        Assert.Equal(FixedSizeTestDialogView.DeclaredWidth, window.Width);
        Assert.Equal(FixedSizeTestDialogView.DeclaredHeight, window.Height);
        Assert.Equal(FixedSizeTestDialogView.DeclaredMinimumWidth, window.MinWidth);
        // No menu bar and no switches in this window, so the body's minimum height is the window's as it is.
        Assert.Equal(FixedSizeTestDialogView.DeclaredMinimumHeight, window.MinHeight);
        Assert.Equal(SizeToContent.Manual, window.SizeToContent);

        // The body follows the window now, which is the whole point.
        window.Width = 900;
        await HeadlessAvalonia.SettleAsync();
        Assert.Equal(900, body.Bounds.Width);

        dialog.Parameters.IsResizeable = false;
        await HeadlessAvalonia.SettleAsync();
        Assert.Equal(FixedSizeTestDialogView.DeclaredWidth, body.Width);
        Assert.Equal(FixedSizeTestDialogView.DeclaredHeight, body.Height);
        Assert.Equal(0, window.MinWidth);
        Assert.Equal(0, window.MinHeight);
        Assert.Equal(SizeToContent.WidthAndHeight, window.SizeToContent);

        await dialog.AbortAsync();
        await shown;
    });

    /// <summary>The same for a dialog that is resizable from the start, which is what both chart dialogs are.</summary>
    [Fact]
    public Task A_dialog_resizable_from_the_start_opens_at_the_size_its_body_declares() => HeadlessAvalonia.RunAsync(async () =>
    {
        await StartAsync();

        var dialog = new FixedSizeTestDialog(new DialogParameters { Title = "Fixed size", WindowKey = "device-a", IsResizeable = true });
        var shown = dialog.ShowDialogAsync();
        await HeadlessAvalonia.SettleAsync();
        var window = WindowOf("Fixed size");

        Assert.Equal(FixedSizeTestDialogView.DeclaredWidth, window.Width);
        Assert.Equal(FixedSizeTestDialogView.DeclaredHeight, window.Height);
        Assert.Equal(FixedSizeTestDialogView.DeclaredWidth, ((FixedSizeTestDialogView)window.HostedContent!).Bounds.Width);
        Assert.True(window.CanResize);

        await dialog.AbortAsync();
        await shown;
    });

    [Fact]
    public Task A_message_box_is_modal_and_is_never_folded_into_another_one() => HeadlessAvalonia.RunAsync(async () =>
    {
        await StartAsync();

        var first = new MessageBoxViewModel(new MessageBox { Title = "A question", Text = "Really?", Buttons = ["Yes", "No"] }).ShowDialogAsync();
        var second = new MessageBoxViewModel(new MessageBox { Title = "A question", Text = "Again?" }).ShowDialogAsync();
        await HeadlessAvalonia.SettleAsync();

        Assert.Equal(2, HeadlessAvalonia.Windows.OfType<ChildWindow>().Count(window => window.Title == "A question"));
        Assert.False(first.IsCompleted);

        foreach (var box in HeadlessAvalonia.Windows.OfType<ChildWindow>().Where(window => window.Title == "A question").ToList())
        {
            box.Close();
        }

        await HeadlessAvalonia.SettleAsync();
        Assert.True(first.IsCompleted && second.IsCompleted);
        await first;
        await second;
    });

    [Fact]
    public Task Each_device_gets_a_page_window_and_the_same_device_only_one() => HeadlessAvalonia.RunAsync(async () =>
    {
        var (presenter, _) = await StartAsync();
        var pagePresenter = (IPagePresenter)presenter;

        pagePresenter.Show<TestPage>("device-a", "Inverter A", page => page.DeviceKey = "device-a");
        pagePresenter.Show<TestPage>("device-b", "Inverter B", page => page.DeviceKey = "device-b");
        await HeadlessAvalonia.SettleAsync();
        Assert.Equal(3, WindowCount);

        pagePresenter.Show<TestPage>("device-a", "Inverter A", page => page.DeviceKey = "device-a");
        await HeadlessAvalonia.SettleAsync();
        Assert.Equal(3, WindowCount);

        var window = WindowOf("Inverter A");
        Assert.True(window.CanResize);
        Assert.Equal("device-a", Assert.IsType<TestPage>(window.HostedContent).DeviceKey);
        Assert.DoesNotContain("Dialog", window.Classes);

        // Not exactly on top of each other.
        Assert.NotEqual(WindowOf("Inverter B").Position, window.Position);

        // Closed by its chrome, and the device opens again afterwards.
        window.Close();
        await HeadlessAvalonia.SettleAsync();
        Assert.Equal(2, WindowCount);

        pagePresenter.Show<TestPage>("device-a", "Inverter A", page => page.DeviceKey = "device-a");
        await HeadlessAvalonia.SettleAsync();
        Assert.Equal(3, WindowCount);
    });

    [Fact]
    public Task A_page_window_opens_at_the_size_the_page_asks_for() => HeadlessAvalonia.RunAsync(async () =>
    {
        var (presenter, _) = await StartAsync();

        ((IPagePresenter)presenter).Show<TestPage>("device-a", "Sized", page =>
        {
            InitialWindowSize.SetWidth(page, 640);
            InitialWindowSize.SetHeight(page, 480);
        });

        await HeadlessAvalonia.SettleAsync();

        var window = WindowOf("Sized");
        Assert.Equal(640, window.Width);
        Assert.Equal(480, window.Height);

        // Initial, not fixed: the window is still the user's to resize.
        Assert.True(window.CanResize);
    });

    [Fact]
    public Task A_page_window_that_fixes_one_dimension_leaves_the_other_to_its_content() => HeadlessAvalonia.RunAsync(async () =>
    {
        var (presenter, _) = await StartAsync();

        ((IPagePresenter)presenter).Show<TestPage>("device-a", "Half sized", page =>
        {
            page.Height = ContentHeight;
            InitialWindowSize.SetWidth(page, 640);
        });

        await HeadlessAvalonia.SettleAsync();

        var window = WindowOf("Half sized");
        Assert.Equal(640, window.Width);
        Assert.Equal(ContentHeight, window.Height);
    });

    /// <summary>
    /// A page that says nothing is sized by its content, which is what every page window did before there was
    /// anything to say. This is the other half of <see cref="A_page_window_opens_at_the_size_the_page_asks_for"/>.
    /// </summary>
    [Fact]
    public Task A_page_window_that_asks_for_nothing_is_sized_by_its_content() => HeadlessAvalonia.RunAsync(async () =>
    {
        var (presenter, _) = await StartAsync();

        ((IPagePresenter)presenter).Show<TestPage>("device-a", "Content sized", page =>
        {
            page.Width = ContentWidth;
            page.Height = ContentHeight;
        });

        await HeadlessAvalonia.SettleAsync();

        var window = WindowOf("Content sized");
        Assert.Equal(ContentWidth, window.Width);
        Assert.Equal(ContentHeight, window.Height);
    });

    /// <summary>
    /// The cap of <c>ChildWindow.LimitToScreen</c> binds an asked-for size as well: a view is allowed to want
    /// more room than the screen has, and the window still has to open on it.
    /// </summary>
    /// <remarks>
    /// Strictly smaller than the screen, not merely no bigger: the presenter caps a page window at a fraction of
    /// the working area, so an assertion of "fits" would also hold if nothing capped it and the platform had
    /// simply refused to make a window larger than the display.
    /// </remarks>
    [Fact]
    public Task A_page_window_is_capped_to_the_screen_however_much_the_page_asks_for() => HeadlessAvalonia.RunAsync(async () =>
    {
        var (presenter, _) = await StartAsync();

        ((IPagePresenter)presenter).Show<TestPage>("device-a", "Oversized", page =>
        {
            InitialWindowSize.SetWidth(page, 100_000);
            InitialWindowSize.SetHeight(page, 100_000);
        });

        await HeadlessAvalonia.SettleAsync();

        var window = WindowOf("Oversized");
        var screen = window.Screens.ScreenFromWindow(window) ?? window.Screens.Primary ?? window.Screens.All.Single();

        Assert.True(window.Width < screen.WorkingArea.Width / screen.Scaling, $"{window.Width} not capped below the screen width");
        Assert.True(window.Height < screen.WorkingArea.Height / screen.Scaling, $"{window.Height} not capped below the screen height");
    });

    /// <summary>
    /// A content-sized dimension keeps following the content after the window is up. The power flow page has no
    /// cards until its view model has heard from the devices, which is after Loaded; measured once, on opening, its
    /// window was the height of its title and legend and nothing else. Handing a dimension over to the user is
    /// Avalonia's, when they drag that edge, and a headless window has nobody to drag it.
    /// </summary>
    [Fact]
    public Task A_content_sized_page_window_follows_content_that_arrives_after_opening() => HeadlessAvalonia.RunAsync(async () =>
    {
        var (presenter, _) = await StartAsync();
        var body = new Border { Width = ContentWidth, Height = ContentHeight };

        ((IPagePresenter)presenter).Show<TestPage>("device-a", "Late", page => page.Content = body);
        await HeadlessAvalonia.SettleAsync();

        var window = WindowOf("Late");
        Assert.Equal(ContentHeight, window.Height);

        body.Height = ContentHeight * 2;
        await HeadlessAvalonia.SettleAsync();

        Assert.Equal(ContentHeight * 2, window.Height);
        Assert.Equal(ContentWidth, window.Width);
    });

    /// <summary>
    /// A page may lift the presenter's cap on its height: the power flow page is as tall as its cards and opened
    /// with the lowest row cut off under the cap. The width stays capped.
    /// </summary>
    /// <remarks>
    /// Asked for as a number, not left to the content: the headless platform, like Windows, measures a
    /// content-sized window against the screen, and here that limit lies below the presenter's share of the
    /// working area, so a content-sized window could not show the cap gone. An explicit height Avalonia does not
    /// clamp, so it shows exactly what the presenter left in place.
    /// </remarks>
    [Fact]
    public Task A_page_may_be_taller_than_the_presenter_allows_when_it_says_so() => HeadlessAvalonia.RunAsync(async () =>
    {
        var (presenter, _) = await StartAsync();

        ((IPagePresenter)presenter).Show<TestPage>("device-a", "Tall", page =>
        {
            InitialWindowSize.SetWidth(page, 100_000);
            InitialWindowSize.SetHeight(page, 100_000);
            InitialWindowSize.SetLimitHeightToScreen(page, false);
        });

        await HeadlessAvalonia.SettleAsync();

        var window = WindowOf("Tall");
        var screen = window.Screens.ScreenFromWindow(window) ?? window.Screens.Primary ?? window.Screens.All.Single();

        Assert.True(window.Width < screen.WorkingArea.Width / screen.Scaling, $"{window.Width} not capped below the screen width");
        Assert.Equal(100_000, window.Height);
    });

    [Fact]
    public Task The_dashboard_entry_is_hidden_where_pages_open_in_windows() => HeadlessAvalonia.RunAsync(async () =>
    {
        var (presenter, _) = await StartAsync();
        var mainViewModel = HeadlessAvalonia.CreateMainViewModel(presenter, presenter);

        // The entry brings the dashboard back once a page has taken its place, and here nothing ever covers it.
        Assert.False(mainViewModel.ShowDashboardMenu);

        // And the menu bar may open as many dialogs as the user likes, because each gets a window of its own.
        Assert.True(mainViewModel.CanOpenDialog);
        var dialog = new TestDialog(new DialogParameters { Title = "Settings", WindowKey = "device-a" });
        var shown = dialog.ShowDialogAsync();
        await HeadlessAvalonia.SettleAsync();
        Assert.True(mainViewModel.CanOpenDialog);
        Assert.True(mainViewModel.SettingsCommand.CanExecute(null));
        Assert.True(mainViewModel.ShowEnergyChartCommand.CanExecute(null));
        dialog.Accept();
        await shown;
    });

    [Fact]
    public Task A_logout_takes_every_window_down_and_releases_every_caller() => HeadlessAvalonia.RunAsync(async () =>
    {
        var (presenter, _) = await StartAsync();

        var dialog = new TestDialog(new DialogParameters { Title = "Standing", WindowKey = "device-a" });
        var shown = dialog.ShowDialogAsync();
        ((IPagePresenter)presenter).Show<TestPage>("device-a", "Inverter A", page => page.DeviceKey = "device-a");
        await HeadlessAvalonia.SettleAsync();
        Assert.Equal(3, WindowCount);

        ((IPagePresenter)presenter).CloseAll();
        ((IDialogPresenter)presenter).CloseAll();
        await HeadlessAvalonia.SettleAsync();

        Assert.Equal(1, WindowCount);
        Assert.True(shown.IsCompleted);
        Assert.Equal(1, dialog.AbortCount);
        await shown;
    });
}
