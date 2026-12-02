using Avalonia;
using Avalonia.Controls;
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
}
