namespace De.Hochstaetter.HomeAutomationClient.ViewModels;

/// <summary>
/// The base of the view models of the pages that show gauges - the dashboard and the four detail pages - which
/// all reach the display settings of the app through the singleton <see cref="ViewModels.MainViewModel"/>.
/// </summary>
/// <remarks>
/// Constructor injection stays with each derived view model, which passes the singleton on: the container resolves
/// the derived type, not this one.
/// </remarks>
public abstract class GaugePageViewModelBase(MainViewModel mainViewModel) : ViewModelBase
{
    /// <summary>
    /// The gauge settings live on the singleton main view model, next to its switch in DisplaySwitches.
    /// </summary>
    public MainViewModel MainViewModel => mainViewModel;
}
