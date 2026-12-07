using De.Hochstaetter.Fronius.Models;
using De.Hochstaetter.Fronius.Models.Charging;

namespace De.Hochstaetter.HomeAutomationClient.ViewModels.Dialogs;

/// <summary>
/// The setup of the server itself: everything in its <c>Settings.xml</c> that is setup, read and written whole
/// through <c>api/Settings</c> - see <see cref="ServerSettings"/> for the two things that are deliberately not in
/// here. One Apply for the whole dialog, where the device dialogs have one per tab: this is one file on the server
/// and one write, so a per-tab Apply would only save a half-edited file.
/// </summary>
/// <remarks>
/// <para>
/// The server takes up what is saved here while it runs: each of its services whose settings changed starts again
/// on them, and everything else carries on untouched. The answer to Apply says how that went. What a service could
/// not start on is listed - it stays stopped until the settings are corrected. What only counts once the server
/// has started again (its listen addresses, to date) is listed too, with the offer to stop the server so that
/// whoever runs it - Docker with <c>restart: always</c>, a service - starts it again; see
/// <see cref="ServerRestart"/>. Where neither is the case, Apply just closes the dialog.
/// </para>
/// <para>
/// Every number is edited as a <see cref="string"/> of this view model's own, filled at load and at Undo and read
/// back at Apply: a text box never binds to a number (see
/// <c>.claude/rules/ViewModelsForInteractionLogic.md</c>). The two polling intervals are <see cref="TimeSpan"/>s
/// on the server and are typed here as seconds, decimals allowed, under the same rules as every other number. They
/// used to be typed as a <see cref="TimeSpan"/>, and a bare "5" reads as five <em>days</em> in that shape.
/// </para>
/// </remarks>
public sealed partial class ServerSettingsDialogViewModel(DialogParameters parameters) : DialogBase<DialogParameters, bool, ServerSettingsDialogView>(parameters)
{
    private readonly IWebClientService webClient = IoC.GetRegistered<IWebClientService>();
    private bool isInitialized;
    private ServerSettings? loaded;

    [ObservableProperty]
    public partial bool IsLoaded { get; set; }

    // The server: the Modbus server it runs, and the web server this dialog came in over.

    [ObservableProperty]
    public partial string ServerIpAddress { get; set; } = string.Empty;

    [ObservableProperty, NotifyDataErrorInfo]
    [MinMaxInt(1, 65535, AllowEmpty = false, PropertyDisplayNameResourceKey = nameof(Loc.ModbusServerPort))]
    public partial string? ServerPortText { get; set; }

    /// <summary>One listen address per line. Empty keeps the host's own default.</summary>
    [ObservableProperty]
    public partial string WebServerUrlsText { get; set; } = string.Empty;

    /// <summary>One trusted proxy - an address or a network - per line.</summary>
    [ObservableProperty]
    public partial string TrustedProxiesText { get; set; } = string.Empty;

    // Authentication.

    [ObservableProperty]
    public partial bool EnableGuestAccount { get; set; }

    [ObservableProperty, NotifyDataErrorInfo]
    [MinMaxInt(1, 525600, AllowEmpty = false, PropertyDisplayNameResourceKey = nameof(Loc.BearerTokenLifetime))]
    public partial string? BearerTokenLifetimeText { get; set; }

    [ObservableProperty]
    public partial bool EnableBasicAuthentication { get; set; }

    [ObservableProperty]
    public partial bool EnableCookieAuthentication { get; set; }

    // The lists. One row type and one editor for all three lists of connections; what a list differs in is the
    // type of row and what a new one starts as.

    public EditableList<WebConnectionItemViewModel> Gen24Connections { get; } = new(() => new WebConnectionItemViewModel { BaseUrl = "http://" });

    public EditableList<WebConnectionItemViewModel> FritzBoxConnections { get; } = new(() => new WebConnectionItemViewModel { BaseUrl = "http://" });

    public EditableList<WebConnectionItemViewModel> WattPilotConnections { get; } = new(() => new WebConnectionItemViewModel { BaseUrl = "ws://" });

    public EditableList<ModbusMappingItemViewModel> ModbusMappings { get; } = new(() => ModbusMappingItemViewModel.From(new ModbusMappingSettings()));

    public EditableList<SunSpecClientItemViewModel> SunSpecClients { get; } = new(() => SunSpecClientItemViewModel.From(new SunSpecClientSettings()));

    // How the inverters are polled, in seconds.

    [ObservableProperty, NotifyDataErrorInfo]
    [MinMaxDouble(0.1, 3600, AllowEmpty = false, PropertyDisplayNameResourceKey = nameof(Loc.PollingIntervalSeconds))]
    public partial string? RefreshRateText { get; set; }

    [ObservableProperty, NotifyDataErrorInfo]
    [MinMaxDouble(1, 86400, AllowEmpty = false, PropertyDisplayNameResourceKey = nameof(Loc.ConfigPollingIntervalSeconds))]
    public partial string? ConfigRefreshRateText { get; set; }

    [ObservableProperty]
    public partial string LogDirectory { get; set; } = string.Empty;

    // Toshiba. The section is in the file or it is not; the switch says which.

    [ObservableProperty]
    public partial bool HasToshibaHvac { get; set; }

    [ObservableProperty]
    public partial WebConnectionItemViewModel ToshibaConnection { get; set; } = new();

    [ObservableProperty, NotifyDataErrorInfo]
    [MinMaxInt(1, 1440, AllowEmpty = false, PropertyDisplayNameResourceKey = nameof(Loc.MappingRefresh))]
    public partial string? ToshibaMappingRefreshText { get; set; }

    // The price chart's sources.

    [ObservableProperty]
    public partial bool HasEnergyData { get; set; }

    [ObservableProperty]
    public partial string EnergyBearer { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string EnergyPostalCode { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string EnergyGridOperatorId { get; set; } = string.Empty;

    [ObservableProperty, NotifyDataErrorInfo]
    [MinMaxDouble(0, 1000, AllowEmpty = false, PropertyDisplayNameResourceKey = nameof(Loc.AwattarSurcharge))]
    public partial string? EnergySurchargeText { get; set; }

    [ObservableProperty, NotifyDataErrorInfo]
    [MinMaxDouble(0, 100, AllowEmpty = false, PropertyDisplayNameResourceKey = nameof(Loc.VatRate))]
    public partial string? EnergyVatText { get; set; }

    public IReadOnlyList<EnumListItemModel<AwattarCountry>> PriceRegions { get; } =
        [.. Enum.GetValues<AwattarCountry>().Select(region => new EnumListItemModel<AwattarCountry> { Value = region })];

    [ObservableProperty]
    public partial EnumListItemModel<AwattarCountry>? SelectedPriceRegion { get; set; }

    [ObservableProperty]
    public partial string EnergyDwdStationId { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string EnergyTimeZoneId { get; set; } = string.Empty;

    // Solar.web.

    [ObservableProperty]
    public partial bool HasSolarWeb { get; set; }

    [ObservableProperty]
    public partial WebConnectionItemViewModel SolarWebConnection { get; set; } = new();

    [ObservableProperty]
    public partial string SolarWebPvSystemId { get; set; } = string.Empty;

    [ObservableProperty, NotifyDataErrorInfo]
    [MinMaxInt(1, 1440, AllowEmpty = false, PropertyDisplayNameResourceKey = nameof(Loc.RefreshMinutes))]
    public partial string? SolarWebRefreshText { get; set; }

    [ObservableProperty]
    public partial string SolarWebTimeZoneId { get; set; } = string.Empty;

    // The IPv4 watchdog.

    [ObservableProperty]
    public partial bool HasIpv4Watchdog { get; set; }

    [ObservableProperty]
    public partial WebConnectionItemViewModel WatchdogConnection { get; set; } = new();

    [ObservableProperty]
    public partial string WatchdogPublicAddress { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string WatchdogReferenceAddresses { get; set; } = string.Empty;

    [ObservableProperty, NotifyDataErrorInfo]
    [MinMaxInt(1, 3600, AllowEmpty = false, PropertyDisplayNameResourceKey = nameof(Loc.IntervalSeconds))]
    public partial string? WatchdogIntervalText { get; set; }

    [ObservableProperty, NotifyDataErrorInfo]
    [MinMaxInt(1, 100, AllowEmpty = false, PropertyDisplayNameResourceKey = nameof(Loc.PingCount))]
    public partial string? WatchdogPingCountText { get; set; }

    [ObservableProperty, NotifyDataErrorInfo]
    [MinMaxInt(1, 60000, AllowEmpty = false, PropertyDisplayNameResourceKey = nameof(Loc.PingTimeout))]
    public partial string? WatchdogPingTimeoutText { get; set; }

    [ObservableProperty, NotifyDataErrorInfo]
    [MinMaxInt(0, 3600, AllowEmpty = false, PropertyDisplayNameResourceKey = nameof(Loc.SwitchOnDelay))]
    public partial string? WatchdogSwitchOnDelayText { get; set; }

    [ObservableProperty, NotifyDataErrorInfo]
    [MinMaxInt(0, 3600, AllowEmpty = false, PropertyDisplayNameResourceKey = nameof(Loc.VerifyDelay))]
    public partial string? WatchdogVerifyDelayText { get; set; }

    [ObservableProperty, NotifyDataErrorInfo]
    [MinMaxInt(1, 100, AllowEmpty = false, PropertyDisplayNameResourceKey = nameof(Loc.MaximumCyclesPerHour))]
    public partial string? WatchdogMaximumCyclesText { get; set; }

    [ObservableProperty, NotifyDataErrorInfo]
    [MinMaxInt(1, 1440, AllowEmpty = false, PropertyDisplayNameResourceKey = nameof(Loc.UnreachableWarning))]
    public partial string? WatchdogUnreachableWarningText { get; set; }

    [ObservableProperty, NotifyDataErrorInfo]
    [MinMaxInt(1, 600, AllowEmpty = false, PropertyDisplayNameResourceKey = nameof(Loc.RequestTimeout))]
    public partial string? WatchdogRequestTimeoutText { get; set; }

    public override Task Initialize() => TaskExceptionHandler(async () =>
    {
        // Initialize runs again whenever a dialog on top of this one closes; the settings are not read again then,
        // or a refused field's own message box would throw away everything typed so far.
        if (isInitialized)
        {
            return;
        }

        isInitialized = true;
        await base.Initialize().ConfigureAwait(true);
        BusyText = Loc.BusyLoadingServerSettings;
        var result = await webClient.GetServerSettings().ConfigureAwait(true);
        BusyText = null;

        if (result.Status != HttpStatusCode.OK || result.Payload is not { } settings)
        {
            await ShowHttpError(result).ConfigureAwait(true);
            Close();
            return;
        }

        Load(settings);
        IsLoaded = true;
    });

    public override Task AbortAsync()
    {
        Result = false;
        Close();
        return Task.CompletedTask;
    }

    [RelayCommand]
    private Task CloseDialog() => AbortAsync();

    /// <summary>Unconditionally back to what the server sent - or to what the last successful Apply saved.</summary>
    [RelayCommand]
    private void Undo()
    {
        if (loaded is { } settings)
        {
            Load(settings);
        }
    }

    [RelayCommand]
    private Task Apply() => TaskExceptionHandler(async () =>
    {
        var errors = CollectErrors();

        if (errors.Count > 0)
        {
            await new MessageBox
            {
                Text = $"{Loc.PleaseCorrectErrors}:",
                ItemList = [.. errors],
                Title = Loc.Error,
                Buttons = [Loc.Ok],
                Icon = new ErrorIcon(),
            }.Show().ConfigureAwait(true);

            return;
        }

        var dto = BuildDto();
        BusyText = string.Format(CultureInfo.CurrentCulture, Loc.SavingSettings, Loc.Server);
        var result = await webClient.SetServerSettings(dto).ConfigureAwait(true);
        BusyText = null;

        if (result.Status != HttpStatusCode.OK)
        {
            await ShowHttpError(result).ConfigureAwait(true);
            return;
        }

        // What was just written is what Undo goes back to from now on.
        loaded = dto;

        if (result.Payload is { } written)
        {
            if (written.Failures.Count > 0)
            {
                await new MessageBox
                {
                    Text = Loc.ServerSettingsNotTakenUp,
                    ItemList = [.. written.Failures.Select(f => $"{string.Join(", ", ServerRestart.Describe(f.Section))}: {f.Message}")],
                    Title = Loc.ServerSettings,
                    Buttons = [Loc.Ok],
                    Icon = new WarningIcon(),
                }.Show().ConfigureAwait(true);
            }

            if (written.RestartRequired != ServerSettingsSections.None)
            {
                await ServerRestart.AskAndRestart(this, webClient, written.RestartRequired).ConfigureAwait(true);
            }

            if (written.Failures.Count > 0)
            {
                // The dialog stays, with what was saved in it: whatever a service could not start on is corrected
                // right here.
                return;
            }
        }

        Result = true;
        Close();
    });

    /// <summary>
    /// Everything the server sent into the fields, and the baseline Undo returns to. The other half is
    /// <see cref="BuildDto"/>.
    /// </summary>
    internal void Load(ServerSettings settings)
    {
        loaded = settings;
        ServerIpAddress = settings.ServerIpAddress;
        ServerPortText = NumericText.Of(settings.ServerPort);
        WebServerUrlsText = LinesOf(settings.WebServerUrls);
        TrustedProxiesText = LinesOf(settings.TrustedProxies);
        EnableGuestAccount = settings.EnableGuestAccount;
        BearerTokenLifetimeText = NumericText.Of(settings.Authentication.BearerTokenLifetimeMinutes);
        EnableBasicAuthentication = settings.Authentication.EnableBasicAuthentication;
        EnableCookieAuthentication = settings.Authentication.EnableCookieAuthentication;

        Gen24Connections.Load(settings.Gen24Connections.Select(WebConnectionItemViewModel.From));
        FritzBoxConnections.Load(settings.FritzBoxConnections.Select(WebConnectionItemViewModel.From));
        WattPilotConnections.Load(settings.WattPilotConnections.Select(WebConnectionItemViewModel.From));
        ModbusMappings.Load(settings.ModbusMappings.Select(ModbusMappingItemViewModel.From));
        SunSpecClients.Load(settings.SunSpecClients.Select(SunSpecClientItemViewModel.From));

        RefreshRateText = NumericText.Of(settings.Gen24DataCollector.RefreshRate.TotalSeconds);
        ConfigRefreshRateText = NumericText.Of(settings.Gen24DataCollector.ConfigRefreshRate.TotalSeconds);
        LogDirectory = settings.Gen24DataCollector.LogDirectory;

        HasToshibaHvac = settings.ToshibaHvac != null;
        ToshibaConnection = settings.ToshibaHvac is { } toshiba ? WebConnectionItemViewModel.From(toshiba) : new WebConnectionItemViewModel { BaseUrl = "https://mobileapi.toshibahomeaccontrols.com" };
        ToshibaMappingRefreshText = NumericText.Of(settings.ToshibaHvac?.MappingRefreshMinutes ?? 30);

        HasEnergyData = settings.EnergyData != null;
        var energy = settings.EnergyData ?? new EnergyDataServerSettings();
        EnergyBearer = energy.Bearer;
        EnergyPostalCode = energy.PostalCode;
        EnergyGridOperatorId = energy.GridOperatorId;
        EnergySurchargeText = energy.SurchargeCentsPerKiloWattHour.ToString(CultureInfo.CurrentCulture);
        EnergyVatText = energy.VatRatePercent.ToString(CultureInfo.CurrentCulture);
        SelectedPriceRegion = PriceRegions.FirstOrDefault(region => region.Value == energy.PriceRegion) ?? PriceRegions.FirstOrDefault();
        EnergyDwdStationId = energy.DwdStationId;
        EnergyTimeZoneId = energy.TimeZoneId;

        HasSolarWeb = settings.SolarWeb != null;
        SolarWebConnection = settings.SolarWeb is { } solarWeb ? WebConnectionItemViewModel.From(solarWeb) : new WebConnectionItemViewModel { BaseUrl = "https://www.solarweb.com" };
        SolarWebPvSystemId = settings.SolarWeb?.PvSystemId ?? string.Empty;
        SolarWebRefreshText = NumericText.Of(settings.SolarWeb?.RefreshMinutes ?? 15);
        SolarWebTimeZoneId = settings.SolarWeb?.TimeZoneId ?? string.Empty;

        HasIpv4Watchdog = settings.Ipv4Watchdog != null;
        var watchdog = settings.Ipv4Watchdog ?? new Ipv4WatchdogServerSettings();
        WatchdogConnection = WebConnectionItemViewModel.From(watchdog);
        WatchdogPublicAddress = watchdog.PublicAddress;
        WatchdogReferenceAddresses = watchdog.ReferenceAddresses;
        WatchdogIntervalText = NumericText.Of(watchdog.IntervalSeconds);
        WatchdogPingCountText = NumericText.Of(watchdog.PingCount);
        WatchdogPingTimeoutText = NumericText.Of(watchdog.PingTimeoutMilliseconds);
        WatchdogSwitchOnDelayText = NumericText.Of(watchdog.SwitchOnDelaySeconds);
        WatchdogVerifyDelayText = NumericText.Of(watchdog.VerifyDelaySeconds);
        WatchdogMaximumCyclesText = NumericText.Of(watchdog.MaximumCyclesPerHour);
        WatchdogUnreachableWarningText = NumericText.Of(watchdog.UnreachableWarningMinutes);
        WatchdogRequestTimeoutText = NumericText.Of(watchdog.RequestTimeoutSeconds);

        // Explicitly, because a setter validates only what it actually stores: writing the same value twice -
        // null over null, at load or after Undo - changes nothing and would leave an old error standing.
        ValidateAllProperties();
    }

    /// <summary>Everything that was typed, as what goes to the server. Only ever called once <see cref="CollectErrors"/> has passed.</summary>
    internal ServerSettings BuildDto()
    {
        return new ServerSettings
        {
            ServerIpAddress = ServerIpAddress.Trim(),
            ServerPort = (ushort)NumericText.ToInteger(ServerPortText)!.Value,
            WebServerUrls = LinesIn(WebServerUrlsText),
            TrustedProxies = LinesIn(TrustedProxiesText),
            EnableGuestAccount = EnableGuestAccount,
            Authentication = new ServerAuthenticationSettings
            {
                BearerTokenLifetimeMinutes = (int)NumericText.ToInteger(BearerTokenLifetimeText)!.Value,
                EnableBasicAuthentication = EnableBasicAuthentication,
                EnableCookieAuthentication = EnableCookieAuthentication,
            },
            Gen24Connections = [.. Gen24Connections.Items.Select(connection => connection.ToConnection())],
            FritzBoxConnections = [.. FritzBoxConnections.Items.Select(connection => connection.ToConnection())],
            WattPilotConnections = [.. WattPilotConnections.Items.Select(connection => connection.ToConnection())],
            ModbusMappings = [.. ModbusMappings.Items.Select(mapping => mapping.ToMapping())],
            SunSpecClients = [.. SunSpecClients.Items.Select(client => client.ToClient())],
            Gen24DataCollector = new Gen24CollectorSettings
            {
                RefreshRate = TimeSpan.FromSeconds(NumericText.ToNumber(RefreshRateText)!.Value),
                ConfigRefreshRate = TimeSpan.FromSeconds(NumericText.ToNumber(ConfigRefreshRateText)!.Value),
                LogDirectory = LogDirectory.Trim(),
            },
            ToshibaHvac = HasToshibaHvac
                ? ToshibaConnection.WriteTo(new ToshibaServerSettings { MappingRefreshMinutes = (int)NumericText.ToInteger(ToshibaMappingRefreshText)!.Value })
                : null,
            EnergyData = HasEnergyData
                ? new EnergyDataServerSettings
                {
                    Bearer = EnergyBearer,
                    PostalCode = EnergyPostalCode.Trim(),
                    GridOperatorId = EnergyGridOperatorId.Trim(),
                    SurchargeCentsPerKiloWattHour = (decimal)NumericText.ToNumber(EnergySurchargeText)!.Value,
                    VatRatePercent = (decimal)NumericText.ToNumber(EnergyVatText)!.Value,
                    PriceRegion = SelectedPriceRegion?.Value ?? AwattarCountry.GermanyLuxembourg,
                    DwdStationId = EnergyDwdStationId.Trim(),
                    TimeZoneId = EnergyTimeZoneId.Trim(),
                }
                : null,
            SolarWeb = HasSolarWeb
                ? SolarWebConnection.WriteTo(new SolarWebServerSettings
                {
                    PvSystemId = SolarWebPvSystemId.Trim(),
                    RefreshMinutes = (int)NumericText.ToInteger(SolarWebRefreshText)!.Value,
                    TimeZoneId = SolarWebTimeZoneId.Trim(),
                })
                : null,
            Ipv4Watchdog = HasIpv4Watchdog
                ? WatchdogConnection.WriteTo(new Ipv4WatchdogServerSettings
                {
                    PublicAddress = WatchdogPublicAddress.Trim(),
                    ReferenceAddresses = WatchdogReferenceAddresses.Trim(),
                    IntervalSeconds = (int)NumericText.ToInteger(WatchdogIntervalText)!.Value,
                    PingCount = (int)NumericText.ToInteger(WatchdogPingCountText)!.Value,
                    PingTimeoutMilliseconds = (int)NumericText.ToInteger(WatchdogPingTimeoutText)!.Value,
                    SwitchOnDelaySeconds = (int)NumericText.ToInteger(WatchdogSwitchOnDelayText)!.Value,
                    VerifyDelaySeconds = (int)NumericText.ToInteger(WatchdogVerifyDelayText)!.Value,
                    MaximumCyclesPerHour = (int)NumericText.ToInteger(WatchdogMaximumCyclesText)!.Value,
                    UnreachableWarningMinutes = (int)NumericText.ToInteger(WatchdogUnreachableWarningText)!.Value,
                    RequestTimeoutSeconds = (int)NumericText.ToInteger(WatchdogRequestTimeoutText)!.Value,
                })
                : null,
        };
    }

    /// <summary>
    /// Everything the user can have got wrong, in the words of the rule that refused it. A switched-off section is
    /// not asked: its fields are disabled, an error there could not be corrected, and the section is being removed
    /// rather than written.
    /// </summary>
    internal IReadOnlyList<string> CollectErrors()
    {
        HashSet<string> ignored = [];

        if (!HasToshibaHvac)
        {
            ignored.Add(nameof(ToshibaMappingRefreshText));
        }

        if (!HasEnergyData)
        {
            ignored.UnionWith([nameof(EnergySurchargeText), nameof(EnergyVatText)]);
        }

        if (!HasSolarWeb)
        {
            ignored.Add(nameof(SolarWebRefreshText));
        }

        if (!HasIpv4Watchdog)
        {
            ignored.UnionWith([
                nameof(WatchdogIntervalText), nameof(WatchdogPingCountText), nameof(WatchdogPingTimeoutText),
                nameof(WatchdogSwitchOnDelayText), nameof(WatchdogVerifyDelayText), nameof(WatchdogMaximumCyclesText),
                nameof(WatchdogUnreachableWarningText), nameof(WatchdogRequestTimeoutText),
            ]);
        }

        // Per property, not GetErrors() as a whole: a refused field does not always name itself in its result,
        // and the ignored ones above have to stay out by the field they belong to.
        string[] ownFields =
        [
            nameof(ServerPortText), nameof(BearerTokenLifetimeText), nameof(RefreshRateText), nameof(ConfigRefreshRateText),
            nameof(ToshibaMappingRefreshText), nameof(EnergySurchargeText), nameof(EnergyVatText), nameof(SolarWebRefreshText),
            nameof(WatchdogIntervalText), nameof(WatchdogPingCountText), nameof(WatchdogPingTimeoutText),
            nameof(WatchdogSwitchOnDelayText), nameof(WatchdogVerifyDelayText), nameof(WatchdogMaximumCyclesText),
            nameof(WatchdogUnreachableWarningText), nameof(WatchdogRequestTimeoutText),
        ];

        List<string> errors =
        [
            .. ownFields.Where(field => !ignored.Contains(field)).SelectMany(GetErrors)
                .Concat(ModbusMappings.Items.SelectMany(mapping => mapping.GetErrors()))
                .Concat(SunSpecClients.Items.SelectMany(client => client.GetErrors()))
                .Select(error => error.ErrorMessage)
                .Where(message => !string.IsNullOrWhiteSpace(message))
                .Select(message => message!)
                .Distinct(),
        ];

        if (!IPAddress.TryParse(ServerIpAddress.Trim(), out _))
        {
            errors.Add(string.Format(CultureInfo.CurrentCulture, Loc.ServerSettingsInvalidIpAddress, ServerIpAddress));
        }

        // The same check the server makes, asked here first so that every error is in the one list.
        errors.AddRange(LinesIn(WebServerUrlsText)
            .Where(url => !ServerSettings.IsListenUrl(url))
            .Select(url => string.Format(CultureInfo.CurrentCulture, Loc.ServerSettingsInvalidUrl, url)));

        return errors;
    }

    private static string LinesOf(IEnumerable<string> lines) => string.Join(Environment.NewLine, lines);

    private static List<string> LinesIn(string text) =>
        [.. text.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)];
}
