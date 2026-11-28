namespace De.Hochstaetter.HomeAutomationClient.ViewModels.Dialogs;

/// <summary>
/// One connection in the server settings dialog - an inverter, a FRITZ!Box, a Wattpilot. The three lists of the
/// server's <c>Settings.xml</c> hold the same shape, so they share this one row and the one editor the view has
/// for it, rather than carrying a copy each.
/// </summary>
public sealed partial class WebConnectionItemViewModel : ViewModelBase, IHaveDisplayName
{
    [ObservableProperty, NotifyPropertyChangedFor(nameof(DisplayName))]
    public partial string BaseUrl { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string UserName { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string Password { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string CertificateFingerprint { get; set; } = string.Empty;

    /// <summary>What the list beside the editor calls this row.</summary>
    public string DisplayName => string.IsNullOrWhiteSpace(BaseUrl) ? "…" : BaseUrl;

    public override string ToString() => DisplayName;

    public static WebConnectionItemViewModel From(ServerWebConnection connection) => new()
    {
        BaseUrl = connection.BaseUrl,
        UserName = connection.UserName,
        Password = connection.Password,
        CertificateFingerprint = connection.CertificateFingerprint ?? string.Empty,
    };

    /// <summary>Fills <paramref name="connection"/> from what was typed, and returns it for the subclasses a section carries.</summary>
    public T WriteTo<T>(T connection) where T : ServerWebConnection
    {
        connection.BaseUrl = BaseUrl.Trim();
        connection.UserName = UserName;
        connection.Password = Password;
        connection.CertificateFingerprint = string.IsNullOrWhiteSpace(CertificateFingerprint) ? null : CertificateFingerprint.Trim();
        return connection;
    }

    public ServerWebConnection ToConnection() => WriteTo(new ServerWebConnection());
}
