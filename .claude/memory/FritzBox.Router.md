---
paths:
  - Fronius/Models/FritzBoxRouter.cs
  - FritzBox/Internet/IgdClient.cs
  - FritzBox/Http/FritzBoxInfo.cs
  - HomeAutomationServer/Controllers/FritzBoxRouterController.cs
  - HomeAutomationServer/Models/Settings/FritzBoxDataCollectorParameters.cs
  - HomeAutomationClient/HomeAutomationClient/Controls/FritzBoxRouterControl.axaml
  - HomeAutomationClient/HomeAutomationClient/Controls/FritzBoxRouterControl.axaml.cs
  - HomeAutomationServerTests/UnitTests/FritzBoxRouterTests.cs
  - HomeAutomationServerTests/UnitTests/Avalonia/FritzBoxRouterControlTests.cs
  - HomeAutomationServerTests/UnitTests/Fakes/FritzBoxRouterFixtures.cs
---

# The FRITZ!Box itself as a device

Built on 2026-12-13 at Christoph's request: every configured FRITZ!Box is a device of its own in the HA server and on
the Avalonia dashboard, beside the outlets and lamps it controls ([[FritzBox.SmartHome]]). **It shows only what the box
is, what it is called, and its public IPv4 and IPv6 address** - Christoph's words: "Only show public IPv4/IPv6
address". No firmware, no uptime, no link rates, no IPv6 prefix, although the sources below have all of them.

## No power, no Modbus: decided, not missing

The request also asked for the box's own power in the power flow and as a Modbus meter. **There is no way to read it
in watts**, checked on the box in Neufahrn (FRITZ!Box 5690 Pro, FRITZ!OS 8.51) on 2026-12-13:
- **TR-064**: none of its 39 services has a power value of the box itself; only DSL line levels, fiber transmit
  levels and the smart-home multimeters.
- **REST**: the web interface's energy monitor (`System > Energiemonitor > Energieverbrauch`) reads
  `api/v0/generic/power`. Its answer (with the page's session; opened directly it is 3001 "permission denied") has
  only percentages, as strings: `rate_<part>act` (now) and `rate_<part>cum` (24 h mean) for `sum` (the whole box,
  "Gesamtsystem", 21 %), `system` (the main processor, 67 %), `wlan`, `dsp`, `ab` (analog phones), `usbhost` and
  `lte`. AVM defines 100 % as the maximum consumption with every function on - a figure AVM does not publish (the
  data sheet gives 12.5-13.5 W as the mean).
- An estimate (percent times a maximum wattage set by hand, calibrated once with a FRITZ!Smart Energy 200) was
  offered. **Christoph declined: "In this case we skip power measuring and modbus device completely."**

So `FritzBoxRouter` is deliberately **not** an `IPowerMeter1P`. That keeps it out of the power flow page
(`PowerFlowSnapshot` takes `IPowerMeter1P` with `CanMeasurePower`) and off `ModbusServerService`. Do not offer the
estimate again unless Christoph brings it up.

## Where the data comes from: no login at all

| What | Source | Code |
|---|---|---|
| model (`FRITZ!Box 5690 Pro`), serial number (the LAN MAC) | `jason_boxinfo.xml` on the web interface's address | `FritzBoxHttpClient.GetBoxInfoAsync` → `FritzBoxInfo` |
| name (`FB5690-Fiber`) | `friendlyName` of the root device in `igddesc.xml` | `IgdClient` |
| public IPv4 | IGD `WANIPConnection:1` `GetExternalIPAddress` | `IgdClient` |
| public IPv6 of the box | IGD `WANIPConnection:1` `X_AVM_DE_GetExternalIPv6Address` | `IgdClient` |

- **The UPnP IGD (`IgdClient`, `FritzBox/Internet`) is the only documented way to the IPv6 address**: TR-064's
  `WANIPConnection`/`WANPPPConnection` have `GetExternalIPAddress` for IPv4 but no IPv6 action. It answers without a
  login, on plain http port 49000 of the **host** of the connection's `BaseUrl`, whatever scheme and port that has.
- **It answers only at the box's own address, and only while "Transmit status information over UPnP" is on** (Home Network >
  Network > Network Settings; "Statusinformationen über UPnP übertragen" in a German box). It is on in Neufahrn, and
  the box answered from the Swiss LAN through the boxes' WireGuard tunnel as well (2026-12-13), so a VPN into the LAN
  is enough. A box
  reached through `https://fritzbox.hochstaetter.de` (nginx on AWS) has no IGD there, so the box itself fails while
  its smart home works. The exception message names the setting.
- `igddesc.xml` has the shape of TR-064's `tr64desc.xml` and is read with `Tr064Description.Parse`: the root device's
  `friendlyName`, and the control address of `WANIPConnection` from the services of all devices. It is read on every
  call, so a renamed box shows its new name with the next read.
- **One action that fails leaves its address out and keeps the other**: a UPnP error of `GetExternalIPAddress` or of
  AVM's IPv6 action is a `null` address, not a failed read (an older FRITZ!OS without the IPv6 action, a box without
  IPv6). Only the description is a must. A refused connection, an HTTP error or a timeout of the description is an
  `HttpRequestException` that names the UPnP setting.
- A connection without an address of a family answers with an empty text or the unspecified address (`0.0.0.0`,
  `::`); both are `null` (`IgdClient.ParseAddress`). The provider in Neufahrn drops IPv4 now and then while IPv6
  stays, and the card then shows "---" for IPv4.
- The SOAP is TR-064's: `Tr064Soap.CreateHttpRequest` and `ReadResponseAsync` are shared with `Tr064Client`, so a UPnP
  error comes as a `Tr064Exception` here too ([[FritzBox.Usp]]).
- Measured with the real box: the IGD's root `friendlyName` is the box name, the nested devices are called
  "WANDevice - <name>" and "WANConnectionDevice - <name>". The IPv6 action also returns `NewPrefixLength` and two
  lifetimes; `X_AVM_DE_GetIPv6Prefix` gives the delegated prefix (/56 in Neufahrn); neither is used.

`IFritzBoxService.GetRouter` (implemented by `FritzBoxSmartHomeService`) puts the two together. The `IgdClient` is
made lazily per connection (`Box.Igd`, so the WPF app, which never asks, never makes one) and disposed with it.
`Manufacturer` is the constant `FritzBoxRouter.AvmManufacturer` ("AVM"): the IGD says "FRITZ! GmbH" since FRITZ!OS
8.x, and a constant keeps the device id the same across an update and in line with the outlets. **A box without a
model or a serial number is refused** (`InvalidDataException`): the two are the id `AVM;FRITZ!Box_5690_Pro;<serial>`,
and a box that once left one out would appear under another id - which a client keeps until it logs in again (below).

## The server

`FritzBoxDataCollector` reads the box itself in **a second loop per box** (`RunRouterAsync`), every
`FritzBoxDataCollectorParameters.RouterRefreshRate` (10 s; the smart home every 2 s):
- Separate on purpose: the IGD may be switched off, and a box that does not tell its addresses must lose nothing of its
  smart home - and the other way round. Each loop has its own `RepeatedFailure`; the log says "Could not read the name
  and the public addresses of FRITZ!Box <url>" once.
- Published like the outlets: only when its JSON differs from what was last published, as a `ManagedDevice` with the
  connection and `typeof(IFritzBoxService)`. **Publishing is inside the guarded round**, as in the smart-home loop: an
  exception from a `DeviceUpdate` subscriber is a failed read and the loop goes on. Before the review of 2026-12-13
  it was outside, and an exception there would have ended the loop silently and made every later `StopAsync` (and so
  every restart after a settings change) throw it again.
- A box whose id changed (another model name) is withdrawn under the old id. **That reaches the server's list only**:
  `SignalRDispatcher` does not pass a withdrawal on, so a connected client keeps the old card until it logs in again,
  as it keeps an outlet the box no longer lists. Hence the refusal of a box info without model or serial.
- **A box that stops answering stays, marked `IsPresent = false`, with the addresses it had**, published once; one
  that never answered is not published. The client then paints the card's frame as a fault. Marking it absent is
  guarded on its own, because it runs where a failure has just been dealt with.
- **The first SignalR connection triggers a read for every configured box.** The last disconnect pauses
  polling without marking the box absent. There is no per-box switch. While connected, a box reached through
  `https://fritzbox.hochstaetter.de`, or one with the UPnP status information off, is asked every 10 s and logs one
  error, then a reminder once an hour (`RepeatedFailure`). Accepted on 2026-12-13; a switch per connection would need
  the settings dialog.
- `StopAsync` waits for both loops and withdraws `FritzBoxDevice` and `FritzBoxRouter` alike.
- `api/FritzBoxRouter` (`FritzBoxRouterController`, role `User`) lists them for the client's first load.
  `DeviceVisibility` does not list the type, so **guests never see a box**: its addresses lead to the house.

## The client

- `UpdateService` loads `GetFritzBoxRouters()` before the outlets and registers the hub method `FritzBoxRouter`. A
  box it knows takes the values with `CopyFrom`; a new one is inserted before the first `KeyedFritzBoxDevice`, so a box
  stands before the outlets and lamps it controls. A server without the endpoint answers 404, and the boxes are
  simply missing. No catch-up after a reconnect: the hub's greeting carries every box ([[UpdateVisibility.Lifecycle]]).
- `KeyedFritzBoxRouter` sits in `AllPowerConsumers` (the list the dashboard's lower part shows, the Toshiba units are
  there too), and `DashboardView` has a `DataTemplate` for it in a `DeferredContent` ([[Dashboard.Loading]]).
- `FritzBoxRouterControl` is laid out like `PowerConsumer`: two title lines (`Viewbox.CardTitle`) and the readout on
  the Lcd ground (`Grid.Lcd`), styles both share in `Styles/Controls.axaml` since this change. The frame is the
  `DeviceControlBase` state colour: running while present, fault otherwise, repainted through
  `DeviceControlBase.FollowDevice`, which `PowerConsumer` uses as well.
- **The IPv6 address does not fit the card in one line.** `WrapAddress` puts a zero-width space after every colon,
  so the address wraps between two groups instead of inside one (`TextWrapping="Wrap"`). The labels "IPv4"/"IPv6"
  are literals: names, the same in every language.
- Rendered and looked at headless with Skia on 2026-12-13, light and dark: two lines for a full IPv6 address, "---"
  for a missing one, the fault frame for an absent box. The outlet card rendered identically before and after moving
  its styles into `Controls.axaml`, apart from the switch's animation, which differs between two renders of the
  same code too.

## Deployed

On 2026-12-13 with `master` b8cea8cc: the server on the Pi logged "Adding new device FB5690-Fiber" right after its
start, with no error of the IGD, and the browser client on amazon2 came up healthy. The images were the publish
workflow's (run 49120350746).

## Tests

- `FritzBoxRouterTests`: `IgdClient` against a fake IGD in the box's own shapes (the requests and the SOAP actions,
  port 49000 over http whatever the connection says, the control address from the description, missing addresses,
  the hint for an IGD that refuses or times out, one failing action), `GetBoxInfoAsync`, `GetRouter` (no login, the
  name falling back to the model, no model or serial refused, one `IgdClient` per connection disposed with it),
  `CopyFrom` against the JSON. `GetRouter` is also in the theory of `FritzBoxSmartHomeServiceTests` for a missing
  connection.
- The box the tests use is one fixture, `Fakes/FritzBoxRouterFixtures` (documentation addresses, never real ones).
- `FritzBoxDataCollectorTests`, region "The box itself": published, unchanged, changed, absent once with its
  addresses, never published without an answer, a changed id, the two loops failing apart in both directions, a
  publication that throws, stopping. The fake hands out rounds of the box itself like rounds of devices
  (`Rounds<T>`); a test that gives none sees no box itself.
- `FritzBoxRouterControlTests` (headless): the texts of the card, "---", the wrap (every line but the last ends at a
  colon, read from the `TextLayout`), the frame following `CopyFrom`, and where `UpdateService` puts a new box
  (`OnFritzBoxRouterUpdate` is internal for it).
- `HubGuestVisibilityTests`: a guest is never sent a box, a user is.
- `FritzBoxSystemTests.The_box_itself_tells_its_name_and_its_public_addresses_without_a_login`: against the real box,
  no password needed; the box's own address only. Passed on 2026-12-13 from the Swiss LAN (192.168.3.x), through the
  boxes' WireGuard tunnel to 192.168.44.11.

## Not done

- No details page and no settings of its own: the card is all there is.
- The box's other IGD facts (connection state, uptime, link rates, traffic, the IPv6 prefix) and the energy monitor's
  percentages are not read.
- The WPF app does not show the box.
