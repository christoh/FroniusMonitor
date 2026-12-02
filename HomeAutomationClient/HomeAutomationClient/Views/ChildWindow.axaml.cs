using Avalonia.Layout;

namespace De.Hochstaetter.HomeAutomationClient.Views;

/// <summary>
/// The window the desktop head puts a dialog or a detail page in. It is the standard window chrome of the
/// operating system plus the two things the dialog frame of <c>MainView</c> also provides: somewhere to put the
/// body, and a busy animation over it - and, where <see cref="ShowsMenuBarAndSwitches"/> asks for them, the menu
/// bar of the app above the body and its display switches below, the same two controls <c>MainView</c> has.
/// </summary>
/// <remarks>
/// <see cref="StyledElement.DataContext"/> is the window itself, so that the bindings in the XAML are compiled
/// ones with no view model in between. Nothing inherits it: every body that goes in here - a dialog view, a
/// detail page - assigns its own <c>DataContext</c> in its constructor, and so do <c>AppMenuBar</c> and
/// <c>DisplaySwitches</c>, which take the <see cref="MainViewModel"/> singleton.
/// </remarks>
public partial class ChildWindow : Window
{
    public static readonly StyledProperty<object?> HostedContentProperty = AvaloniaProperty.Register<ChildWindow, object?>(nameof(HostedContent));

    public static readonly StyledProperty<string?> BusyTextProperty = AvaloniaProperty.Register<ChildWindow, string?>(nameof(BusyText));

    public static readonly StyledProperty<bool> ShowsMenuBarAndSwitchesProperty = AvaloniaProperty.Register<ChildWindow, bool>(nameof(ShowsMenuBarAndSwitches));

    private double contentMaximumWidth = double.PositiveInfinity;

    /// <summary>The minimum height the body declares, while the window is resizable; see <see cref="UpdateMinimumHeight"/>.</summary>
    private double contentMinimumHeight;

    private double contentMaximumHeight = double.PositiveInfinity;

    /// <summary>The explicit size the body declares, while it is lifted off the body - see <see cref="ApplyContentLimits"/>.</summary>
    private double contentWidth = double.NaN;
    private double contentHeight = double.NaN;

    /// <summary>What <see cref="SetInitialSize"/> was asked for, before the body's own size fills in what it left open.</summary>
    private double requestedWidth = double.NaN;
    private double requestedHeight = double.NaN;

    /// <summary>The size the window opens at, the bars included; <see cref="double.NaN"/> where the content decides.</summary>
    private double initialWidth = double.NaN;
    private double initialHeight = double.NaN;

    /// <summary>What the window shows: a dialog body or a detail page.</summary>
    public object? HostedContent
    {
        get => GetValue(HostedContentProperty);
        set => SetValue(HostedContentProperty, value);
    }

    /// <summary>What the busy animation over the content says, or <see langword="null"/> for none.</summary>
    public string? BusyText
    {
        get => GetValue(BusyTextProperty);
        set => SetValue(BusyTextProperty, value);
    }

    /// <summary>
    /// Whether the window shows the menu bar of the app at the top and its display switches at the bottom, as
    /// <c>MainView</c> does. Off by default, and off for every dialog: a message box, a form that configures
    /// something and the two charts have no use for them. <see cref="Services.Presentation.WindowPresenter"/> turns
    /// it on for every page window, and for nothing else.
    /// </summary>
    /// <remarks>
    /// <b>Set it before <see cref="SetInitialSize"/></b>, which measures the bars for the initial height then and
    /// only then: switching the flag afterwards does not redo that height, before the window opens or after.
    /// (Redoing it on the change would not work anyway - the panels' <c>IsVisible</c> binding has not followed the
    /// flag at that moment, and an invisible control measures to zero.) <c>WindowPresenter.Show</c> sets it in the
    /// object initializer. The two controls are built the first time this is true and the window is laid out - or
    /// measured for its initial height - so a window that never asks never builds them. While the window is
    /// resizable, the height they take is added to its minimum height - see <see cref="UpdateMinimumHeight"/>.
    /// </remarks>
    public bool ShowsMenuBarAndSwitches
    {
        get => GetValue(ShowsMenuBarAndSwitchesProperty);
        set => SetValue(ShowsMenuBarAndSwitchesProperty, value);
    }

    public ChildWindow()
    {
        InitializeComponent();
        DataContext = this;

        // The bars are built lazily, and the switches wrap into a second row in a narrow window, so their height is
        // only known once they are laid out, and can change with the width. Their size is what the minimum follows,
        // and whether they are shown at all: a hidden panel is not laid out again, so no SizeChanged tells of it.
        // IsVisible rather than ShowsMenuBarAndSwitches, because the window hears of its own property before the
        // panels' binding has followed it.
        foreach (var bar in (Control[])[MenuBarPanel, SwitchesPanel])
        {
            bar.SizeChanged += (_, _) => UpdateMinimumHeight();
            bar.PropertyChanged += (_, change) =>
            {
                if (change.Property == IsVisibleProperty)
                {
                    UpdateMinimumHeight();
                }
            };
        }
    }

    /// <summary>
    /// Whether the user may resize the window. A fixed window is exactly as big as what is on it and follows it
    /// when that changes; a resizable one does the same until the user drags an edge, and from then on that
    /// dimension is the user's.
    /// </summary>
    /// <remarks>
    /// This is <see cref="Models.Dialogs.DialogParameters.IsResizeable"/> and may be switched while the window is
    /// open, which is what the inverter settings dialog does for its event log tab. Turning it on also lifts the
    /// maximum width and height the body declares, and an explicit width and height as well - a dialog states
    /// those for the size it wants to have, not for the size the user may drag it to, and a body with an explicit
    /// size would keep it while the window around it grew. The explicit size becomes the size the window opens at
    /// where <see cref="SetInitialSize"/> asked for nothing, and the body's minimum width becomes the window's; its
    /// minimum height does too, plus the height of the menu bar and the switches where the window shows them
    /// (<see cref="UpdateMinimumHeight"/>). Turning it off puts everything back, so the window shrinks to its content
    /// again.
    /// </remarks>
    public bool IsUserResizable
    {
        get;

        set
        {
            if (field == value)
            {
                return;
            }

            field = value;
            ApplyContentLimits(HostedContent as Layoutable, value);
            CanResize = value;
            ApplyInitialSize();
        }
    }

    /// <summary>
    /// Lifts the maximum width and height the content declares while the window is resizable, and its explicit
    /// width and height with them, and puts them back when it is not. Also run when the content arrives, because
    /// it can arrive after the flag: a dialog may ask for resizing from its <c>Initialize</c>, which runs while
    /// its body is being created.
    /// </summary>
    /// <remarks>
    /// The explicit size has to go for the same reason the maximum does, only more so: a body 1160 wide stays
    /// 1160 wide in a window the user has dragged to 1600, centred, with empty space at both sides - which is
    /// what the two chart dialogs did on the desktop (2026-09-20), because they state their size the way the
    /// dialog frame in <c>MainView</c> wants it, as a <c>Width</c> and a <c>Height</c>. Lifted, the body fills
    /// the window, and the size it declared is what the window opens at (<see cref="ApplyInitialSize"/>). The
    /// body's minimum width becomes the window's while it lasts, and its minimum height plus the bars' height the
    /// window's minimum height, so the user cannot drag the window smaller than what the body can lay out.
    /// </remarks>
    private void ApplyContentLimits(Layoutable? content, bool isResizable)
    {
        if (content is null)
        {
            return;
        }

        if (isResizable)
        {
            (contentMaximumWidth, contentMaximumHeight) = (content.MaxWidth, content.MaxHeight);
            (content.MaxWidth, content.MaxHeight) = (double.PositiveInfinity, double.PositiveInfinity);
            (contentWidth, contentHeight) = (content.Width, content.Height);
            (content.Width, content.Height) = (double.NaN, double.NaN);
            (MinWidth, contentMinimumHeight) = (content.MinWidth, content.MinHeight);
            UpdateMinimumHeight();
            return;
        }

        (content.MaxWidth, content.MaxHeight) = (contentMaximumWidth, contentMaximumHeight);
        (content.Width, content.Height) = (contentWidth, contentHeight);
        (contentWidth, contentHeight) = (double.NaN, double.NaN);
        (MinWidth, contentMinimumHeight) = (0, 0);
        UpdateMinimumHeight();
    }

    /// <summary>
    /// The minimum height of a resizable window: the body's minimum plus whatever the menu bar and the switches take.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The body's minimum alone is not enough where the bars are shown. A window that may get that small leaves the
    /// body less than its minimum, and Avalonia then arranges the body taller than its row and centred on it - the
    /// chart dialogs' bodies, with a minimum of 320, ended up at a negative y over the menu bar, which could no longer
    /// be clicked, in the few hours of 2026-12-02 when they had the bars. Today only page windows have them.
    /// </para>
    /// <para>
    /// Read from what the bars take on screen rather than from a number: they are built only once they are first laid
    /// out, and the switches wrap into a second row in a narrow window. So it runs when either bar changes size, when
    /// either is shown or hidden (<see cref="ShowsMenuBarAndSwitches"/>), and when resizing is switched on or off.
    /// Code behind, not a view model, because it is layout and nothing else. A window that is not resizable has no
    /// minimum, as before: its size is its content's.
    /// </para>
    /// </remarks>
    private void UpdateMinimumHeight()
    {
        MinHeight = IsUserResizable ? contentMinimumHeight + HeightOf(MenuBarPanel) + HeightOf(SwitchesPanel) : 0;

        // A hidden panel is not arranged again, so its bounds are those of the last time it was shown.
        static double HeightOf(Control bar) => bar.IsVisible ? bar.Bounds.Height : 0;
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);

        if (change.Property == HostedContentProperty && IsUserResizable)
        {
            ApplyContentLimits(change.NewValue as Layoutable, true);
            ApplyInitialSize();
        }
    }

    /// <summary>
    /// Gives the window a size to open at - the size of its body, with the bars on top where it shows them - instead
    /// of the size of what is on it. <see cref="double.NaN"/> for a
    /// dimension leaves that one to the content - or to the explicit size the body declares, while the window is
    /// resizable and that size is lifted off the body - which is what every window did before this existed; the
    /// two are independent, so a fixed width with a content driven height is a valid combination.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The size is the size of the <b>body</b> - the page or the dialog - not of the window. Where
    /// <see cref="ShowsMenuBarAndSwitches"/> is on, the window opens taller by the height the menu bar and the
    /// switches take at the width it opens with - rounded up, plus one, see <see cref="BarsHeightAt"/> - so the body
    /// gets all of the height it asked for (since
    /// 2026-12-02; before, the bars took about 64 out of it and the detail pages opened with a scroll bar they had
    /// been sized not to have). The width is the window's and the body's alike, the bars take none of it. A
    /// dimension left to the content grows by the bars without help, because the bars are part of what the window
    /// is sized to.
    /// </para>
    /// <para>
    /// Call it after <see cref="ShowsMenuBarAndSwitches"/> is set - the bars are measured here, and a later change of
    /// the flag does not redo the height - and after <see cref="LimitToScreen"/> and before the window is shown: the
    /// window's size, the bars included, is cut down to the same maximum, because a view that asks for more than the
    /// screen has would otherwise open with its bottom and its right edge past the edge of it. The body then gets what is left. What
    /// the user does with the window afterwards is untouched.
    /// </para>
    /// </remarks>
    public void SetInitialSize(double width, double height)
    {
        (requestedWidth, requestedHeight) = (width, height);
        ApplyInitialSize();
    }

    /// <summary>
    /// Works the size the window opens at out of what was asked for and what the body declares, and applies it.
    /// Run again whenever either changes: the body's size is lifted when resizing is switched on, which may be
    /// before <see cref="SetInitialSize"/> and its screen limit, and is put back when it is switched off, when
    /// the window goes back to the size of its content.
    /// </summary>
    private void ApplyInitialSize()
    {
        initialWidth = Requested(double.IsNaN(requestedWidth) ? contentWidth : requestedWidth, MaxWidth);
        var bodyHeight = Requested(double.IsNaN(requestedHeight) ? contentHeight : requestedHeight, double.PositiveInfinity);
        initialHeight = double.IsNaN(bodyHeight) ? double.NaN : Math.Min(bodyHeight + BarsHeightAt(double.IsNaN(initialWidth) ? MaxWidth : initialWidth), MaxHeight);

        if (!double.IsNaN(initialWidth))
        {
            Width = initialWidth;
        }

        if (!double.IsNaN(initialHeight))
        {
            Height = initialHeight;
        }

        ApplySizeToContent();

        // Zero, a negative number and an infinity are not sizes. They count as "not asked for" rather than as an
        // error: this is one number in the XAML of a view, and there is nobody to report it to from here.
        static double Requested(double requested, double maximum) => double.IsFinite(requested) && requested > 0 ? Math.Min(requested, maximum) : double.NaN;
    }

    /// <summary>
    /// The height the menu bar and the switches take in a window this wide, or zero where the window does not show
    /// them. Measured, not a number: the menu bar is as tall as its font and theme make it, and the switches wrap
    /// into a second row where the window is too narrow for one - the battery page opens 680 wide, and the German
    /// labels do not fit into that.
    /// </summary>
    /// <param name="width">
    /// The width the window opens with. For a width left to the content this is the window's maximum, which gives
    /// the same rows: the window ends up at least as wide as the switches want to be at that width, and a wrap panel
    /// given at least the width of its widest row breaks its rows where it did when it was measured.
    /// </param>
    /// <remarks>
    /// <para>
    /// <b>Why it is measured here, before the window is shown, and how.</b> The bars are built lazily, by the first
    /// layout pass, so the height they take is not known until then. Three ways to get it were weighed:
    /// </para>
    /// <list type="bullet">
    /// <item>Correcting the height after the first layout, when the bars report their size: the window would open
    /// short and then grow on screen, and a correction that comes late can land on a window the user has already
    /// started to resize.</item>
    /// <item>Letting the window size its height to its content for the first pass, with the body's row pinned to the
    /// requested height: exact, but the window's height would then be content-sized, which Avalonia measures against
    /// the platform's limit for auto-sized windows (the working area) - so a page that lifts the screen cap
    /// (<see cref="InitialWindowSize.LimitHeightToScreenProperty"/>) and asks for a number could no longer get it -
    /// and the pinned row would have to be released again after opening.</item>
    /// <item>Measuring the two panels here, at the width the window will have, and adding that to the explicit
    /// height. This is the one chosen: the height is final before <c>Show</c>, so the window appears at it and
    /// nothing moves, and an explicit height stays an explicit height with every rule above unchanged. Measuring
    /// builds the bars a moment earlier than the layout would have, which costs nothing - a window that shows them
    /// lays them out right after.</item>
    /// </list>
    /// <para>
    /// Measured on the two panels, which are what the window's grid lays out, and with the constraint the grid gives
    /// them - the window's width, any height. <c>Measure</c> itself depends on the panels' <c>IsVisible</c> - an
    /// invisible control measures to zero - so this only works once their binding has followed the flag, which is why
    /// <see cref="ShowsMenuBarAndSwitches"/> has to be set before <see cref="SetInitialSize"/>. The early return on the
    /// flag only saves the measuring where there is nothing to measure.
    /// </para>
    /// <para>
    /// <b>Rounded up, plus one.</b> The window is not attached to a screen yet, so layout rounding works at a scale
    /// of 1.0 here. On a monitor at 125 % or 150 % the bars are laid out again at that scale, and rounding to its
    /// device pixels can make them a fraction of a DIP taller than measured - and a page tuned to fit its height
    /// exactly would be that fraction short and show its scroll bar again. One DIP over the rounded-up height is
    /// more than any such rounding can add; the page gets at most about two DIPs more than it asked for, which
    /// nobody sees.
    /// </para>
    /// </remarks>
    private double BarsHeightAt(double width)
    {
        if (!ShowsMenuBarAndSwitches)
        {
            return 0;
        }

        var available = new Size(width, double.PositiveInfinity);
        MenuBarPanel.Measure(available);
        SwitchesPanel.Measure(available);
        var height = MenuBarPanel.DesiredSize.Height + SwitchesPanel.DesiredSize.Height;
        return height > 0 ? Math.Ceiling(height) + 1 : 0;
    }

    /// <summary>
    /// A dimension the view did not fix follows the content, and keeps following it after the window is up: a page
    /// that fills itself once it is loaded - the power flow page has no cards until its view model has heard from
    /// the devices - would otherwise be measured empty and stay that small. Handing the size over to the user is
    /// Avalonia's: <c>Window.HandleResized</c> drops the auto-sizing of the dimension the user drags, that one
    /// only, so a window the user made wider still grows and shrinks with its content in height.
    /// </summary>
    /// <remarks>
    /// A dimension that <see cref="SetInitialSize"/> fixed is not sized to its content at all. Doing both would
    /// have the content win, and the number the view asked for would silently do nothing.
    /// </remarks>
    private void ApplySizeToContent() => SizeToContent =
        (double.IsNaN(initialWidth), double.IsNaN(initialHeight)) switch
        {
            (true, true) => SizeToContent.WidthAndHeight,
            (true, false) => SizeToContent.Width,
            (false, true) => SizeToContent.Height,
            (false, false) => SizeToContent.Manual,
        };

    protected override void OnOpened(EventArgs e)
    {
        base.OnOpened(e);

        // Lifted once the window is up: it was only there to keep the window from opening bigger than the screen,
        // and left in place it would stop the user maximizing it.
        MaxWidth = double.PositiveInfinity;
        MaxHeight = double.PositiveInfinity;
    }

    /// <summary>
    /// Lets go of the content tree once the window is gone. The menu bar and the switches are bound to the
    /// <see cref="MainViewModel"/> singleton, which outlives every window: its property changes, the
    /// <c>CanExecuteChanged</c> of its commands and the item sources of the flyouts all hold on to what listens to
    /// them. Taking the tree off the closed window detaches the controls, which is where Avalonia unsubscribes
    /// them, so nothing the singleton holds keeps a closed window alive.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Not something Avalonia does by itself: measured headless, a closed window takes its tree off the
    /// <b>visual</b> tree but leaves it in the <b>logical</b> one, under the window - and the logical detach is the
    /// one a <c>Button</c> lets go of its command's <c>CanExecuteChanged</c> in. <c>AppMenuBarTests</c> pins it.
    /// </para>
    /// <para>
    /// Safe because nothing reads the tree after the close: <see cref="Services.Presentation.WindowPresenter"/>
    /// only forgets the window's key in its <c>Closed</c> handler, the dialog presentation is done with the window
    /// once it closes, and <see cref="HostedContent"/> - a property, not the tree - is left as it was. A closed
    /// window is never shown again; every page and dialog gets a new one.
    /// </para>
    /// </remarks>
    protected override void OnClosed(EventArgs e)
    {
        base.OnClosed(e);
        Content = null;
    }

    /// <summary>
    /// Keeps the window from opening bigger than the screen it opens on. The detail page of an inverter is a wall
    /// of gauges and asks for more room than there is; it scrolls, so the cap costs nothing.
    /// </summary>
    /// <param name="widthFraction">How much of the working area's width the window may take at most.</param>
    /// <param name="heightFraction">
    /// How much of the working area's height the window may take at most, or <see langword="null"/> to leave the
    /// height alone, for a page that is sized by its content and would rather take the whole screen than have that
    /// content cut off. The width is capped either way.
    /// </param>
    /// <remarks>
    /// <para>
    /// <see cref="Layoutable.MaxWidth"/> and <see cref="Layoutable.MaxHeight"/> of a window, like its
    /// <c>Width</c> and <c>Height</c>, are the size of its <b>client area</b>; the operating system's title bar and
    /// borders come on top. As far as Avalonia's behaviour shows (not measured here, headless has no decorations):
    /// the Windows backend turns a client size into a window size with the frame added, and caps the size the user
    /// may drag a window to at the maximum plus the frame. A height fraction of 1 on its own would therefore open a
    /// window whose title bar sticks out above the working area once it is centred. So the height the decorations
    /// take is subtracted from the height cap - read as <see cref="TopLevel.FrameSize"/> minus
    /// <see cref="TopLevel.ClientSize"/>, which a platform that knows its frame reports before the window is shown
    /// (Avalonia's own <c>CenterScreen</c> placement reads <c>FrameSize</c> at that moment too). A platform that
    /// does not know it yet reports no frame, and the cap is then the client area alone. The width is not corrected:
    /// borders are a few pixels, and the width cap is below the whole screen anyway.
    /// </para>
    /// </remarks>
    public void LimitToScreen(double widthFraction, double? heightFraction)
    {
        if ((Screens.ScreenFromWindow(this) ?? Screens.Primary ?? Screens.All.FirstOrDefault()) is not { } screen)
        {
            return;
        }

        // The working area is in physical pixels; Width and Height are device independent.
        MaxWidth = screen.WorkingArea.Width / screen.Scaling * widthFraction;

        if (heightFraction is { } fraction)
        {
            var decorationsHeight = FrameSize is { } frameSize ? Math.Max(0, frameSize.Height - ClientSize.Height) : 0;
            MaxHeight = screen.WorkingArea.Height / screen.Scaling * fraction - decorationsHeight;
        }
    }
}
