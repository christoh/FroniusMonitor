namespace De.Hochstaetter.HomeAutomationServer.Models.Settings;

/// <summary>
/// A value of the server settings the server cannot run with, refused by <see cref="ServerSettingsMapper.Validate"/>.
/// <see cref="Exception.Message"/> is in the language of the request, for the dialog that sent it;
/// <see cref="LogMessage"/> says the same in English, because the log is English whoever asked.
/// </summary>
public sealed class ServerSettingsRefusedException(string message, string logMessage) : ArgumentException(message)
{
    public string LogMessage => logMessage;
}
