using De.Hochstaetter.Fronius.Models;

namespace De.Hochstaetter.HomeAutomationServerTests.UnitTests.Fakes;

/// <summary>
/// The box itself as the tests know it: the box in Neufahrn (FRITZ!Box 5690 Pro) with another serial number, and public
/// addresses from the ranges reserved for documentation, so that no real one ends up in the repository.
/// </summary>
internal static class FritzBoxRouterFixtures
{
    public const string Model = "FRITZ!Box 5690 Pro";
    public const string SerialNumber = "DC15C8000001";
    public const string Name = "FB5690-Fiber";
    public const string Ipv4 = "203.0.113.7";
    public const string Ipv6 = "2001:db8:a035:f734:36e1:a9ff:fe06:8d06";

    /// <summary>The device id of <see cref="Router"/>: manufacturer, model and serial number.</summary>
    public const string RouterId = "AVM;FRITZ!Box_5690_Pro;DC15C8000001";

    /// <summary>A new instance each time, as every read of the box hands out.</summary>
    public static FritzBoxRouter Router(bool isPresent = true, string? ipv4 = Ipv4, string? ipv6 = Ipv6) => new()
    {
        Manufacturer = FritzBoxRouter.AvmManufacturer,
        Model = Model,
        SerialNumber = SerialNumber,
        DisplayName = Name,
        IsPresent = isPresent,
        PublicIpv4Address = ipv4,
        PublicIpv6Address = ipv6,
    };
}
