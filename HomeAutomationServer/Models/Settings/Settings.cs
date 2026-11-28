using System.ComponentModel;
using System.Runtime.Serialization;
using System.Text;
using System.Xml;
using System.Xml.Serialization;
using De.Hochstaetter.HomeAutomationServer.Models.Authorization;

namespace De.Hochstaetter.HomeAutomationServer.Models.Settings;

public class Settings
{
    private static readonly Lock settingLock = new();

    //[DefaultValue("0.0.0.0")]
    public string ServerIpAddress { get; set; } = "::";

    //[DefaultValue((ushort)1502)]
    public ushort ServerPort { get; set; } = 1502;

    public List<WebConnection> FritzBoxConnections = [];

    public List<WebConnection> WattPilotConnections = [];

    public List<ModbusMapping> ModbusMappings = [];

    public List<ModbusConnection> SunSpecClients = [];

    public List<WebConnection> Gen24Connections = [];

    /// <summary>
    /// How <see cref="Services.DataCollectors.Gen24DataCollector"/> polls every inverter in <see cref="Gen24Connections"/>:
    /// <see cref="Gen24DataCollectorParameters.RefreshRate"/>, <see cref="Gen24DataCollectorParameters.ConfigRefreshRate"/>
    /// and <see cref="Gen24DataCollectorParameters.LogDirectory"/>. <see cref="Gen24DataCollectorParameters.Connections"/>
    /// is not part of this element - it comes from <see cref="Gen24Connections"/> instead.
    /// </summary>
    public Gen24DataCollectorParameters Gen24DataCollector = new();

    public HashSet<User> Users = [];

    /// <summary>
    /// Whether anyone may log in as the built-in <see cref="User.Guest"/> with the password <c>guest</c> and see
    /// what a <see cref="Roles.Guest"/> sees. No <c>[DefaultValue]</c> on purpose: the element is written to
    /// <c>Settings.xml</c> whatever it says, so that a server's answer to this is in the file rather than implied
    /// by its absence.
    /// </summary>
    public bool EnableGuestAccount { get; set; } = true;

    /// <summary>
    /// The lifetime of a bearer token, and whether Basic and cookie authentication are accepted as well. A file
    /// written before this existed has no such element and gets the defaults: tokens of 30 minutes, and neither of
    /// the other two.
    /// </summary>
    public AuthenticationSettings Authentication { get; set; } = new();

    public WebServerSettings WebServerSettings = new WebServerSettings();

    /// <summary>The Toshiba account, or <see langword="null" /> when the server has no air conditioners to collect.</summary>
    [XmlElement, DefaultValue(null)]
    public ToshibaHvacSettings? ToshibaHvac { get; set; }

    /// <summary>The sources of the price chart, or <see langword="null" /> when the server collects no prices and no weather.</summary>
    [XmlElement, DefaultValue(null)]
    public EnergyDataSettings? EnergyData { get; set; }

    /// <summary>The Fronius Solar.web account and PV system, or <see langword="null" /> when the server serves no Solar.web charts.</summary>
    [XmlElement, DefaultValue(null)]
    public SolarWebSettings? SolarWeb { get; set; }

    /// <summary>The FRITZ!Box whose IPv4 is watched, or <see langword="null" /> when the server watches none.</summary>
    [XmlElement, DefaultValue(null)]
    public Ipv4WatchdogSettings? Ipv4Watchdog { get; set; }

    [XmlIgnore] public static string SettingsFileName { get; set; } = Path.Combine(AppContext.BaseDirectory, "Settings.xml");

    public static Task<Settings> LoadAsync(string? fileName = null, CancellationToken token = default) => Task.Run(() => Load(fileName), token);

    public static Settings Load(string? fileName = null)
    {
        lock (settingLock)
        {
            fileName ??= SettingsFileName;
            using var stream = new FileStream(fileName, FileMode.Open, FileAccess.Read, FileShare.Read);
            var serializer = new XmlSerializer(typeof(Settings));
            return serializer.Deserialize(stream) as Settings ?? throw new SerializationException();
        }
    }

    public Task SaveAsync(string? fileName = null, CancellationToken token = default) => Task.Run(() => Save(fileName), token);

    public void Save(string? fileName = null)
    {
        lock (settingLock)
        {
            fileName ??= SettingsFileName;
            // Every connection, Gen24 and WattPilot included: the settings dialog writes their passwords too, and
            // a checksum that was not updated would read as a password nobody set.
            UpdateChecksum([.. FritzBoxConnections, .. WattPilotConnections, .. Gen24Connections, ToshibaHvac, SolarWeb, Ipv4Watchdog]);
            var serializer = new XmlSerializer(typeof(Settings));
            using var stream = new FileStream(fileName, FileMode.Create, FileAccess.Write, FileShare.None);

            using var writer = XmlWriter.Create(stream, new XmlWriterSettings
            {
                Encoding = Encoding.UTF8,
                Indent = true,
                IndentChars = new string(' ', 3),
                NewLineChars = Environment.NewLine,
                Async = true,
            });

            serializer.Serialize(writer, this);
        }
    }

    /// <inheritdoc cref="BackUp"/>
    public static Task<string?> BackUpAsync(string fallbackDirectory, string? fileName = null, CancellationToken token = default) => Task.Run(() => BackUp(fallbackDirectory, fileName), token);

    /// <summary>
    /// Copies the file as it is on disk to <c>Settings.xml.bak</c>, for the settings dialog of the client to call
    /// before it overwrites the file: a write that leaves the server unable to start, or unreachable - a listen
    /// address nothing forwards to, an https address without a certificate - is then undone by copying the copy back
    /// on the host. Only the dialog calls this. Every other write saves state the server manages itself, and a copy
    /// made by one of those - the save at start included - would replace the last file that was known to run with
    /// one that perhaps never did.
    /// </summary>
    /// <remarks>
    /// The copy goes next to the file where a file may be created there, and into <paramref name="fallbackDirectory"/>
    /// where it may not. In the Docker image that is the rule rather than the exception: only <c>Settings.xml</c>
    /// itself is mounted into <c>/app</c>, which belongs to root, and the server runs as <c>app</c>. The history
    /// folder is the one it may write to, and the one a Docker host mounts, so the copy is on the host there.
    /// </remarks>
    /// <returns>Where the copy went, or <see langword="null"/> when there was no file to copy.</returns>
    /// <exception cref="IOException">Neither place could take the copy.</exception>
    /// <exception cref="UnauthorizedAccessException">Neither place could take the copy.</exception>
    public static string? BackUp(string fallbackDirectory, string? fileName = null)
    {
        lock (settingLock)
        {
            fileName = Path.GetFullPath(fileName ?? SettingsFileName);

            if (!File.Exists(fileName))
            {
                return null;
            }

            var backupName = Path.GetFileName(fileName) + ".bak";
            var nextToFile = Path.Combine(Path.GetDirectoryName(fileName)!, backupName);

            try
            {
                File.Copy(fileName, nextToFile, overwrite: true);
                return nextToFile;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Directory.CreateDirectory(fallbackDirectory);
                var inFallback = Path.Combine(fallbackDirectory, backupName);
                File.Copy(fileName, inFallback, overwrite: true);
                return inFallback;
            }
        }
    }

    private static void UpdateChecksum(params WebConnection?[] connections)
    {
        connections.Where(connection => connection != null).Apply(connection => { connection!.PasswordChecksum = connection.CalculatedChecksum; });
    }
}
