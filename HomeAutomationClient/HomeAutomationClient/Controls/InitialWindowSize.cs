namespace De.Hochstaetter.HomeAutomationClient.Controls;

/// <summary>
/// The size a detail page wants to have when the window it opens in comes up. It is set on the page's own root, so
/// that the view which knows how much room its content needs is the one that says so:
/// </summary>
/// <remarks>
/// <code>
/// &lt;ContentPage c:InitialWindowSize.Width="1400" c:InitialWindowSize.Height="900" …&gt;
/// </code>
/// <para>
/// <b>Optional and per view.</b> A dimension that is not set is decided by the content, which is what every page
/// window did before this existed and what a view that says nothing still gets. The two are independent: a page
/// may fix its width, because the widest row of gauges is what its width is for, and still be exactly as tall as
/// what is on it.
/// </para>
/// <para>
/// <b>The size of the page, not of the window.</b> A page window has the menu bar of the app above the page and its
/// display switches below it (<see cref="Views.ChildWindow.ShowsMenuBarAndSwitches"/>), and opens taller by the
/// height they take at the width it opens with (rounded up, plus one DIP for the layout rounding of a scaled screen),
/// so the page gets all of the height it states here - the four
/// detail pages state the height their gauges were laid out for, and with the bars taken out of it they opened with
/// a scroll bar (until 2026-12-02). The width is the page's and the window's alike. See
/// <see cref="Views.ChildWindow.SetInitialSize"/>.
/// </para>
/// <para>
/// <b>Initial, not fixed.</b> A page window is the user's to resize from the moment it is up
/// (<see cref="Views.ChildWindow.IsUserResizable"/>), and nothing here is written back or remembered - the next
/// window for that page opens at this size again.
/// </para>
/// <para>
/// <b>The presenter caps the window to the screen</b>, unless the page says otherwise: 90 % of the working area's
/// width, and all of its height less the window's title bar (since 2026-12-02, 90 % before), so a detail page can
/// open without a vertical scroll bar. A window opened at the size the page asks for, bars included, is cut down
/// to it - the page then gets what is left of it - and a dimension the content decides is capped by it as well.
/// <see cref="LimitHeightToScreenProperty"/> set to <c>false</c> lifts that cap on the height alone, for a page
/// whose content must not be cut off. The screen itself still bounds the height: Avalonia measures a
/// content-sized window against the platform's maximum, which is the working area, and Windows refuses a
/// resizable window taller than the screen.
/// </para>
/// <para>
/// Only <see cref="Services.Presentation.WindowPresenter"/> reads it, because it is the only presenter that has a
/// window to size. Inside <c>MainView</c> a page fills the view it is put in, and the property is ignored there
/// rather than being an error: the same view runs on every head.
/// </para>
/// </remarks>
public sealed class InitialWindowSize : AvaloniaObject
{
    private InitialWindowSize() { }

    /// <summary>How wide the page and its window open, or <see cref="double.NaN"/> to let the content decide.</summary>
    public static readonly AttachedProperty<double> WidthProperty =
        AvaloniaProperty.RegisterAttached<InitialWindowSize, Control, double>("Width", double.NaN);

    /// <summary>
    /// How tall the page opens, or <see cref="double.NaN"/> to let the content decide. Its window is taller by the
    /// menu bar and the switches, where it shows them.
    /// </summary>
    public static readonly AttachedProperty<double> HeightProperty =
        AvaloniaProperty.RegisterAttached<InitialWindowSize, Control, double>("Height", double.NaN);

    /// <summary>
    /// Whether the presenter caps the height to the screen's working area. <c>true</c> by default; <c>false</c>
    /// leaves the height to the content and the platform, which still bound a content-sized height by the screen,
    /// and lets an explicit height be as tall as it says.
    /// </summary>
    public static readonly AttachedProperty<bool> LimitHeightToScreenProperty =
        AvaloniaProperty.RegisterAttached<InitialWindowSize, Control, bool>("LimitHeightToScreen", true);

    public static double GetWidth(Control page) => page.GetValue(WidthProperty);

    public static void SetWidth(Control page, double value) => page.SetValue(WidthProperty, value);

    public static double GetHeight(Control page) => page.GetValue(HeightProperty);

    public static void SetHeight(Control page, double value) => page.SetValue(HeightProperty, value);

    public static bool GetLimitHeightToScreen(Control page) => page.GetValue(LimitHeightToScreenProperty);

    public static void SetLimitHeightToScreen(Control page, bool value) => page.SetValue(LimitHeightToScreenProperty, value);
}
