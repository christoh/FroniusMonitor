namespace De.Hochstaetter.HomeAutomationClient.Models;

/// <summary>
/// An entry of the Settings menu that is not a device: the server itself, and the user management. The menu shows
/// each entry through its <see cref="ToString"/>, and <c>MainViewModel.Settings</c> tells them apart by instance.
/// </summary>
public sealed class SettingsMenuEntry
{
    public static SettingsMenuEntry Server { get; } = new(() => Loc.ServerSettings);

    public static SettingsMenuEntry UserManagement { get; } = new(() => Loc.UserManagement);

    /// <summary>Read each time, not once: the menu text follows the language the user has chosen since.</summary>
    private readonly Func<string> text;

    private SettingsMenuEntry(Func<string> text) => this.text = text;

    public override string ToString() => text();
}
