using De.Hochstaetter.HomeAutomationClient.Extensions;

namespace De.Hochstaetter.HomeAutomationClient.Controls;

public partial class AppMenuBar : UserControl
{
    public AppMenuBar()
    {
        InitializeComponent();

        // Not UseViewModel, which would start a second login for every window: see ShareViewModel.
        this.ShareViewModel<MainViewModel>();
    }
}
