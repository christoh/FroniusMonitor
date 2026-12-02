using De.Hochstaetter.HomeAutomationClient.Extensions;

namespace De.Hochstaetter.HomeAutomationClient.Controls;

public partial class DisplaySwitches : UserControl
{
    public DisplaySwitches()
    {
        InitializeComponent();

        // Not UseViewModel, which would start a second login for every window: see ShareViewModel.
        this.ShareViewModel<MainViewModel>();
    }
}
