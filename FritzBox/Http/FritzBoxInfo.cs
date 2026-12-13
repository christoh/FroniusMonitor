namespace De.Hochstaetter.FritzBox.Http;

/// <summary>What <c>jason_boxinfo.xml</c> tells about a box, without a login.</summary>
/// <param name="Name">The product, <c>FRITZ!Box 5690 Pro</c>.</param>
/// <param name="SerialNumber">The serial number, which is the MAC address of the box's LAN side.</param>
/// <param name="FritzOsVersion">
/// FRITZ!OS as major and minor: 8.25 from <c>254.08.25</c>. <see langword="null"/> when the version is not of that form.
/// </param>
public sealed record FritzBoxInfo(string? Name, string? SerialNumber, Version? FritzOsVersion);
