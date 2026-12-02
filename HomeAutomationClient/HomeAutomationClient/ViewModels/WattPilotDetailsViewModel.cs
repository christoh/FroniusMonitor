using De.Hochstaetter.Fronius.Models.Charging;

namespace De.Hochstaetter.HomeAutomationClient.ViewModels;

public partial class WattPilotDetailsViewModel(MainViewModel mainViewModel) : GaugePageViewModelBase(mainViewModel)
{
    /// <summary>
    /// The WattPilot to show. Assign it before the view is displayed, like the inverter and battery views.
    /// </summary>
    [ObservableProperty]
    public partial WattPilot WattPilot { get; set; } = null!;
}
