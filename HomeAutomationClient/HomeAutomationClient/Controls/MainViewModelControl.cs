using De.Hochstaetter.HomeAutomationClient.Extensions;

namespace De.Hochstaetter.HomeAutomationClient.Controls;

/// <summary>
/// A control that shows part of the <see cref="MainViewModel"/> singleton and can be put into any window:
/// <see cref="AppMenuBar"/> and <see cref="DisplaySwitches"/>, which sit in <c>MainView</c> and in every desktop
/// window that has the bars. The root of their XAML.
/// </summary>
/// <remarks>
/// The data context is taken here, before the derived constructor's <c>InitializeComponent</c>, which is fine: the
/// XAML of these controls sets no <c>DataContext</c> of its own on the root, so it does not overwrite it. The derived
/// controls keep a public parameterless constructor of their own, which the XAML runtime loader and the previewer
/// need (AVLN3001); this one is protected because nothing ever builds the base itself. See
/// HomeAutomationClient.CodeBehindInjection.
/// </remarks>
public abstract class MainViewModelControl : UserControl
{
    protected MainViewModelControl()
    {
        // Not UseViewModel, which would start a second login for every window: see ShareViewModel.
        this.ShareViewModel<MainViewModel>();
    }
}
