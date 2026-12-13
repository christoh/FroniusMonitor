namespace De.Hochstaetter.HomeAutomationServer.Models.Settings;

public class FritzBoxDataCollectorParameters : PolledWebConnectionParameterBase
{
    /// <summary>
    /// How often the box itself is read: its name and its public addresses (<see cref="FritzBoxRouter"/>). They change
    /// seldom, so it is read less often than the smart home; an IPv4 address the provider has taken away still shows
    /// as gone within this time. Not a setting: <c>Program.cs</c> builds these parameters, and only the connections
    /// come from <c>Settings.xml</c>.
    /// </summary>
    public TimeSpan RouterRefreshRate { get; set; } = TimeSpan.FromSeconds(10);
}
