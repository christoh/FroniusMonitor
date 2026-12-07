using Microsoft.AspNetCore.Authentication;

namespace De.Hochstaetter.HomeAutomationServer.Models.Authorization;

/// <summary>
/// What the authentication code works with: the users, the built-in guest and how clients prove who they are.
/// Built from <see cref="Settings"/> and built again when the settings dialog changes the guest account or
/// <see cref="Settings.Authentication"/> while the server runs, so everybody asks for it through an
/// <see cref="Microsoft.Extensions.Options.IOptionsMonitor{TOptions}"/> and takes <c>CurrentValue</c> each time.
/// </summary>
public class UserList : AuthenticationSchemeOptions
{
    /// <summary>
    /// The very <see cref="HashSet{T}"/> the settings own, in every instance of this: the user management adds to
    /// it and removes from it, and a bearer token is the token of one of the <see cref="User"/> objects in it.
    /// </summary>
    public HashSet<User> Users { get; set; } = [];

    /// <summary>
    /// <see cref="Settings.EnableGuestAccount"/>, as the authentication code sees it. Switched off while the server
    /// runs, the built-in guest is not found any more, which ends the sessions it has as well.
    /// </summary>
    public bool EnableGuestAccount { get; set; } = true;

    /// <summary>
    /// <see cref="Settings.Authentication"/>, as the authentication code sees it: the object the settings held
    /// when this was built. A write of the settings dialog puts a new one into the settings and has this built
    /// again, so a request sees either all of the old values or all of the new ones.
    /// </summary>
    public AuthenticationSettings Authentication { get; set; } = new();
}
