using System.ComponentModel;
using System.Xml.Serialization;
using De.Hochstaetter.Fronius.Models.ToshibaAc;

namespace De.Hochstaetter.HomeAutomationServer.Models.Settings;

/// <summary>
///     The Toshiba account of this server. One account covers every air conditioner registered with it, which is why
///     this is a single element and not a list like the other devices.
/// </summary>
/// <remarks>
///     <para>
///         The element <em>is</em> the connection: a <see cref="WebConnection" />, so <c>BaseUrl</c>, <c>UserName</c>
///         and the password are its attributes, and
///         the usual password handling applies - write <c>ClearTextPassword="..."</c> once, and the server's save
///         replaces it with the encrypted <c>Password</c> and its checksum.
///     </para>
///     <para>
///         <see cref="AzureDeviceId" /> is drawn at random when the element has none and is written back by the
///         server's save at start-up; from then on it stays, because it names this installation in the commands it
///         sends, and a stable id per installation is the one shape that cannot pile up on Toshiba's side. <see cref="Session" /> is the bearer token of the last login. It lasts for months and is used as long
///         as the service accepts it, so that the account is not logged into again and again - the service does not
///         like that. It is stored in clear text for now.
///     </para>
/// </remarks>
public class ToshibaHvacSettings : WebConnection
{
    public ToshibaHvacSettings()
    {
        BaseUrl = "https://mobileapi.toshibahomeaccontrols.com";
    }

    [XmlIgnore]
    public uint AzureDeviceId { get; set; } = ToshibaHvacAzureDeviceId.CreateRandom();

    [XmlAttribute(nameof(AzureDeviceId))]
    public string AzureDeviceIdString
    {
        get => ToshibaHvacAzureDeviceId.ToString(AzureDeviceId);
        set => AzureDeviceId = ToshibaHvacAzureDeviceId.Parse(value, IoC.TryGetRegistered<ILogger<ToshibaHvacSettings>>());
    }

    /// <summary>How often the device list is read over HTTPS, to make good what the realtime channel lost.</summary>
    [XmlAttribute, DefaultValue(30)]
    public int MappingRefreshMinutes { get; set; } = 30;

    [XmlElement, DefaultValue(null)]
    public ToshibaHvacSession? Session { get; set; }

    /// <summary>When <see cref="Session" /> was obtained, UTC.</summary>
    [XmlAttribute, DefaultValue(typeof(DateTime), "0001-01-01T00:00:00")]
    public DateTime SessionTime { get; set; }

    /// <summary>
    ///     Whether <paramref name="other" /> logs into the same account as this: the same user name at the same
    ///     address, neither told apart by case nor the address by a slash at its end. The password is not asked - a
    ///     new one is still the same account, and the account is what a <see cref="Session" /> belongs to.
    /// </summary>
    /// <remarks>
    ///     A session is only ever kept or stored for the account it was obtained for. The service uses a stored one
    ///     without logging in, and it lasts for months: kept for another account, it would show that account the
    ///     air conditioners of the old one until Toshiba finally rejected it.
    /// </remarks>
    public bool IsSameAccountAs(WebConnection? other) =>
        other != null &&
        string.Equals(UserName.Trim(), other.UserName.Trim(), StringComparison.OrdinalIgnoreCase) &&
        string.Equals(BaseUrl.Trim().TrimEnd('/'), other.BaseUrl.Trim().TrimEnd('/'), StringComparison.OrdinalIgnoreCase);
}
