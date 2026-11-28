using De.Hochstaetter.Fronius.Models.Charging;
using De.Hochstaetter.HomeAutomationClient.Models.Dialogs;
using De.Hochstaetter.HomeAutomationClient.ViewModels.Dialogs;

namespace De.Hochstaetter.HomeAutomationServerTests.UnitTests;

/// <summary>
/// The server settings dialog: what the server sends reaches the boxes - the numbers as the text they are edited
/// as - and what is in the boxes is what goes back, including a row added to a list and a section switched off.
/// What a rule refuses is reported rather than sent, and a switched-off section is not asked to be correct.
/// </summary>
public class ServerSettingsViewModelTests
{
    private static ServerSettings Loaded() => new()
    {
        ServerIpAddress = "::",
        ServerPort = 1502,
        Gen24Connections = [new ServerWebConnection { BaseUrl = "http://inverter", UserName = "customer", Password = "gen24-pw" }],
        ModbusMappings = [new ModbusMappingSettings { ModbusAddress = 3, SerialNumber = "12345", Phase = 2 }],
        Gen24DataCollector = new Gen24CollectorSettings { RefreshRate = TimeSpan.FromSeconds(5), ConfigRefreshRate = TimeSpan.FromMinutes(5), LogDirectory = "/var/log" },
        EnergyData = new EnergyDataServerSettings { PostalCode = "85375", SurchargeCentsPerKiloWattHour = 1.5m, VatRatePercent = 19, PriceRegion = AwattarCountry.Austria },
        SolarWeb = new SolarWebServerSettings { BaseUrl = "https://www.solarweb.com", PvSystemId = "pv-1", RefreshMinutes = 15 },
    };

    private static ServerSettingsDialogViewModel Dialog()
    {
        var dialog = new ServerSettingsDialogViewModel(new DialogParameters());
        dialog.Load(Loaded());
        return dialog;
    }

    [Fact]
    public void What_the_server_sent_reaches_the_boxes()
    {
        var dialog = Dialog();

        Assert.Equal("::", dialog.ServerIpAddress);
        Assert.Equal("1502", dialog.ServerPortText);
        Assert.Single(dialog.Gen24Connections);
        Assert.Equal("gen24-pw", dialog.Gen24Connections[0].Password);
        Assert.Equal("3", dialog.ModbusMappings[0].ModbusAddressText);
        Assert.Equal("2", dialog.ModbusMappings[0].PhaseText);
        Assert.Equal("00:00:05", dialog.RefreshRateText);
        Assert.True(dialog.HasEnergyData);
        Assert.Equal(AwattarCountry.Austria, dialog.SelectedPriceRegion!.Value);
        Assert.True(dialog.HasSolarWeb);
        Assert.False(dialog.HasToshibaHvac);
        Assert.False(dialog.HasIpv4Watchdog);
        Assert.Empty(dialog.CollectErrors());
    }

    [Fact]
    public void What_was_typed_is_what_goes_back()
    {
        var dialog = Dialog();
        dialog.ServerPortText = "502";
        dialog.Gen24Connections[0].Password = "new-pw";
        dialog.RefreshRateText = "00:00:02";
        dialog.WebServerUrlsText = "http://*:8080\nhttps://*:8443";
        dialog.EnergySurchargeText = 2.5m.ToString(System.Globalization.CultureInfo.CurrentCulture);
        dialog.HasSolarWeb = false;

        dialog.AddWattPilotConnectionCommand.Execute(null);
        dialog.SelectedWattPilotConnection!.BaseUrl = "ws://charger";

        var dto = dialog.BuildDto();

        Assert.Equal((ushort)502, dto.ServerPort);
        Assert.Equal("new-pw", Assert.Single(dto.Gen24Connections).Password);
        Assert.Equal(TimeSpan.FromSeconds(2), dto.Gen24DataCollector.RefreshRate);
        Assert.Equal(["http://*:8080", "https://*:8443"], dto.WebServerUrls);
        Assert.Equal(2.5m, dto.EnergyData!.SurchargeCentsPerKiloWattHour);
        Assert.Null(dto.SolarWeb);
        Assert.Equal("ws://charger", Assert.Single(dto.WattPilotConnections).BaseUrl);
    }

    [Fact]
    public void A_row_can_be_removed_again()
    {
        var dialog = Dialog();

        dialog.RemoveGen24ConnectionCommand.Execute(null);

        Assert.Empty(dialog.Gen24Connections);
        Assert.Null(dialog.SelectedGen24Connection);
        Assert.Empty(dialog.BuildDto().Gen24Connections);
    }

    [Fact]
    public void What_the_rules_refuse_is_reported_and_a_switched_off_section_is_not_asked()
    {
        var dialog = Dialog();
        dialog.ServerPortText = "70000";
        dialog.ModbusMappings[0].PhaseText = "9";
        dialog.RefreshRateText = "soon";
        dialog.ServerIpAddress = "not-an-ip";

        // The watchdog is switched off: whatever stands in its hidden fields is not the user's to correct.
        dialog.WatchdogIntervalText = "never";

        var errors = dialog.CollectErrors();

        Assert.Equal(4, errors.Count);
    }

    [Fact]
    public void Undo_puts_back_what_the_server_sent()
    {
        var dialog = Dialog();
        dialog.ServerPortText = "999";
        dialog.Gen24Connections[0].BaseUrl = "http://elsewhere";
        dialog.UndoCommand.Execute(null);

        Assert.Equal("1502", dialog.ServerPortText);
        Assert.Equal("http://inverter", dialog.Gen24Connections[0].BaseUrl);
        Assert.Empty(dialog.CollectErrors());
    }
}
