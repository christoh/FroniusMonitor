namespace De.Hochstaetter.HomeAutomationServerTests.UnitTests.Fakes;

/// <summary>
/// The chargers of a house that has none, for a hub whose test is about something else: the hub is built with an
/// <see cref="IWattPilotServices"/> whatever it is then asked to do.
/// </summary>
internal sealed class NoWattPilots : IWattPilotServices
{
    public IWattPilotService? Find(string deviceId) => null;
}
