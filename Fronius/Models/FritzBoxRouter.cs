namespace De.Hochstaetter.Fronius.Models;

/// <summary>
/// A FRITZ!Box itself, as opposed to the smart-home devices it controls (<see cref="FritzBoxDevice"/>): what it is
/// called and the public addresses of its internet connection.
/// </summary>
/// <remarks>
/// The box measures no power of its own that could be read in watts - its energy monitor gives percent of a maximum
/// that is nowhere stated - so it is deliberately not an <see cref="IPowerMeter1P"/>: it stays out of the power flow
/// and off the Modbus server.
/// </remarks>
public partial class FritzBoxRouter : BindableBase, IHaveUniqueId, IHaveDisplayName
{
    /// <summary>
    /// The manufacturer every box is published under. The box calls itself "FRITZ! GmbH" since FRITZ!OS 8.x and "AVM"
    /// before; a constant keeps the device id the same across an update, and matches the outlets and lamps.
    /// </summary>
    public const string AvmManufacturer = "AVM";

    [ObservableProperty]
    public partial string? Manufacturer { get; set; }

    /// <summary>The product, <c>FRITZ!Box 5690 Pro</c>.</summary>
    [ObservableProperty]
    public partial string? Model { get; set; }

    /// <summary>The box's serial number, which is the MAC address of its LAN side.</summary>
    [ObservableProperty]
    public partial string? SerialNumber { get; set; }

    /// <summary>The name the box was given in its web interface (<c>Heimnetz &gt; Netzwerk</c>), <c>FB5690-Fiber</c>.</summary>
    [ObservableProperty]
    public partial string DisplayName { get; set; } = string.Empty;

    /// <summary>Whether the box answered the last time it was asked.</summary>
    [ObservableProperty]
    public partial bool IsPresent { get; set; }

    /// <summary>The public IPv4 address of the internet connection, <see langword="null"/> while it has none.</summary>
    [ObservableProperty]
    public partial string? PublicIpv4Address { get; set; }

    /// <summary>The public IPv6 address of the box on the internet connection, <see langword="null"/> while it has none.</summary>
    [ObservableProperty]
    public partial string? PublicIpv6Address { get; set; }

    /// <summary>Takes the values of <paramref name="other"/>, with one notification for all of them.</summary>
    public void CopyFrom(FritzBoxRouter other)
    {
        try
        {
            IsNotifying = false;
            Manufacturer = other.Manufacturer;
            Model = other.Model;
            SerialNumber = other.SerialNumber;
            DisplayName = other.DisplayName;
            IsPresent = other.IsPresent;
            PublicIpv4Address = other.PublicIpv4Address;
            PublicIpv6Address = other.PublicIpv6Address;
        }
        finally
        {
            Refresh(true);
        }
    }

    public override string ToString() => $"{Model}: {DisplayName}";
}
