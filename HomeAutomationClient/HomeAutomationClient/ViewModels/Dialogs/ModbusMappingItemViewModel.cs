namespace De.Hochstaetter.HomeAutomationClient.ViewModels.Dialogs;

/// <summary>
/// One Modbus mapping in the server settings dialog: which address of the server's own Modbus server stands for
/// which meter. The numbers are edited as text - a box never binds to a number; see the rule about text input in
/// <c>.claude/rules/ViewModelsForInteractionLogic.md</c>.
/// </summary>
public sealed partial class ModbusMappingItemViewModel : ViewModelBase, IHaveDisplayName
{
    [ObservableProperty, NotifyPropertyChangedFor(nameof(DisplayName))]
    public partial string SerialNumber { get; set; } = string.Empty;

    [ObservableProperty, NotifyDataErrorInfo, NotifyPropertyChangedFor(nameof(DisplayName))]
    [MinMaxInt(0, 255, AllowEmpty = false, PropertyDisplayNameResourceKey = nameof(Loc.ModbusAddress))]
    public partial string? ModbusAddressText { get; set; }

    [ObservableProperty, NotifyDataErrorInfo]
    [MinMaxInt(1, 3, AllowEmpty = false, PropertyDisplayNameResourceKey = nameof(Loc.Phase))]
    public partial string? PhaseText { get; set; }

    /// <summary>What the list beside the editor calls this row, the same words the server's model uses.</summary>
    public string DisplayName => $"{SerialNumber} => {ModbusAddressText}";

    public override string ToString() => DisplayName;

    public static ModbusMappingItemViewModel From(ModbusMappingSettings mapping)
    {
        var item = new ModbusMappingItemViewModel
        {
            SerialNumber = mapping.SerialNumber,
            ModbusAddressText = NumericText.Of(mapping.ModbusAddress),
            PhaseText = NumericText.Of(mapping.Phase),
        };

        // Explicitly, because a setter validates only what it actually stores.
        item.ValidateAllProperties();
        return item;
    }

    /// <summary>What was typed, as a mapping. Only ever called once the rules have passed.</summary>
    public ModbusMappingSettings ToMapping() => new()
    {
        SerialNumber = SerialNumber.Trim(),
        ModbusAddress = (byte)NumericText.ToInteger(ModbusAddressText)!.Value,
        Phase = (byte)NumericText.ToInteger(PhaseText)!.Value,
    };
}
