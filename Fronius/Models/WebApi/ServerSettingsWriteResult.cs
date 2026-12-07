namespace De.Hochstaetter.Fronius.Models.WebApi;

/// <summary>
/// What the server answers to a write of <see cref="ServerSettings"/>: the file is saved, and this is what the
/// running server made of it.
/// </summary>
/// <remarks>
/// The server takes up what it can at once - every service whose part of the settings changed starts again on the
/// new values while the write is answered. What is left is in here: the parts that failed to start again, and the
/// parts no running server can take up at all.
/// </remarks>
public class ServerSettingsWriteResult
{
    /// <summary>The parts this write changed. <see cref="ServerSettingsSections.None"/>: the file said the same already.</summary>
    public ServerSettingsSections Changed { get; set; }

    /// <summary>
    /// The parts that are saved but only count once the server has started again - whatever write saved them, this
    /// one or an earlier one. The same as <see cref="ServerStatus.RestartRequired"/>, which every client is sent.
    /// </summary>
    public ServerSettingsSections RestartRequired { get; set; }

    /// <summary>
    /// The parts the running server could not take up, with the reason: a Modbus port that is taken, for instance.
    /// They are saved all the same, and the service concerned is stopped until they are put right or the server
    /// starts again.
    /// </summary>
    public List<ServerSettingsFailure> Failures { get; set; } = [];
}

/// <summary>One part of the settings the running server could not take up, and why.</summary>
public class ServerSettingsFailure
{
    public ServerSettingsSections Section { get; set; }

    /// <summary>The message of the exception. Not localized: it is whatever the operating system or the device said.</summary>
    public string Message { get; set; } = string.Empty;
}
