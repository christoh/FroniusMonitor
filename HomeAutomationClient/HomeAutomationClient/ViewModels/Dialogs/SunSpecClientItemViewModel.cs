namespace De.Hochstaetter.HomeAutomationClient.ViewModels.Dialogs;

/// <summary>
/// One SunSpec device the server polls over Modbus TCP, in the server settings dialog. The numbers are edited as
/// text - a box never binds to a number; see <see cref="ModbusMappingItemViewModel"/>.
/// </summary>
public sealed partial class SunSpecClientItemViewModel : ViewModelBase, IHaveDisplayName
{
    [ObservableProperty, NotifyPropertyChangedFor(nameof(DisplayName))]
    public partial string HostName { get; set; } = string.Empty;

    [ObservableProperty, NotifyDataErrorInfo, NotifyPropertyChangedFor(nameof(DisplayName))]
    [MinMaxInt(1, 65535, AllowEmpty = false, PropertyDisplayNameResourceKey = nameof(Loc.Port))]
    public partial string? PortText { get; set; }

    [ObservableProperty, NotifyDataErrorInfo, NotifyPropertyChangedFor(nameof(DisplayName))]
    [MinMaxInt(0, 255, AllowEmpty = false, PropertyDisplayNameResourceKey = nameof(Loc.ModbusAddress))]
    public partial string? ModbusAddressText { get; set; }

    /// <summary>What the list beside the editor calls this row.</summary>
    public string DisplayName => $"{HostName}:{PortText}/{ModbusAddressText}";

    public override string ToString() => DisplayName;

    public static SunSpecClientItemViewModel From(SunSpecClientSettings client)
    {
        var item = new SunSpecClientItemViewModel
        {
            HostName = client.HostName,
            PortText = NumericText.Of(client.Port),
            ModbusAddressText = NumericText.Of(client.ModbusAddress),
        };

        // Explicitly, because a setter validates only what it actually stores.
        item.ValidateAllProperties();
        return item;
    }

    /// <summary>What was typed, as a client. Only ever called once the rules have passed.</summary>
    public SunSpecClientSettings ToClient() => new()
    {
        HostName = HostName.Trim(),
        Port = (ushort)NumericText.ToInteger(PortText)!.Value,
        ModbusAddress = (byte)NumericText.ToInteger(ModbusAddressText)!.Value,
    };
}
