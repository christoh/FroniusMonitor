namespace De.Hochstaetter.HomeAutomationClient.Models;

/// <summary>
/// The entry of the Settings menu that is the server itself rather than a device on it. The menu shows each entry
/// through its <see cref="ToString"/>, and <c>MainViewModel.Settings</c> tells the entries apart by type.
/// </summary>
public sealed class ServerSettingsEntry
{
    public static ServerSettingsEntry Instance { get; } = new();

    private ServerSettingsEntry()
    {
    }

    public override string ToString() => Loc.ServerSettings;
}
