---
paths:
  - Fronius/Fronius.csproj
  - Fronius/GlobalUsings.cs
  - Fronius/Models/Settings/**
  - Fronius/Validators/**
  - FroniusMonitor/Contracts/**
  - FroniusMonitor/Services/**
  - FroniusMonitorTests/FroniusMonitorTests.csproj
  - HomeAutomationClient/HomeAutomationClient/Contracts/**
  - HomeAutomationClient/HomeAutomationClient/Validators/**
  - HomeAutomationServerTests/HomeAutomationServerTests.csproj
---

# What belongs in `Fronius` and what does not

`Fronius` is the library the two production heads share: `HomeAutomationServer` and `HomeAutomationClient`. It
was cleared out three times, once per head - of what only `FroniusMonitor` used and of what only the server used
on 2026-09-15, of what only the client used on 2026-09-16 - so the rule below is the state of the code and not an
aspiration. What is left is what **both** heads need: the device models and their JSON, the localization, the
validation rules both use, and the web API contract.

## The rule

**`HomeAutomationClient` *and* `HomeAutomationServer` use it, or it does not belong in `Fronius`.** One head on
its own is not enough: what only the client uses would belong to the client, what only the server uses belongs to
the server, and what only the WPF app uses belongs to the WPF app. A test project using something is no reason to
keep it either.

### The one exception, and why it exists

`SettingsBase` and `RegexRuleAttribute` are the WPF app's alone by that rule, and they live in `Fronius` all the
same. Until 2026-09-16 they were in `FroniusMonitor`, which forced `HomeAutomationServerTests` to reference the
WPF app and target `net10.0-windows7.0` - and a Windows target cannot **run** in Claude Code on the web at all:
`Microsoft.WindowsDesktop.App` is built for Windows only, `dotnet-install.sh` refuses it outright, and no egress
rule changes that. It is not a missing package, it is the operating system. That cost the whole suite - 559 tests
- in every cloud session, for two types. The developer decided on 2026-09-16 that keeping the tests runnable
outweighs the rule here, so both came back, with the three types `SettingsBase` needs in order to compile:
`ElectricityPriceSettings`, `AwattarParameters` and `SettingsEnums`.

This is a named exception, not a softening of the rule. Nothing else moves on this argument.

What moved, and where it went:

| From | To |
|---|---|
| `Contracts/IScoped.cs`, `Contracts/ISmartMeterImportService.cs` | `FroniusMonitor/Contracts` |
| `Models/EnergyDirection.cs` | `FroniusMonitor/Models` |
| `Models/Settings/SettingsBase.cs`, `SettingsEnums.cs`, `ElectricityPriceSettings.cs`, `AwattarParameters.cs` | `FroniusMonitor/Models` on 2026-09-15, **and back to `Fronius/Models/Settings` on 2026-09-16** - see the exception above |
| `Services/BayernWerkImportService.cs`, `AwattarService.cs`, `DataCollectionService.cs` | `FroniusMonitor/Services` |
| `Validators/RegexRuleAttribute.cs` | `FroniusMonitor/Validators` on 2026-09-15, **and back to `Fronius/Validators` on 2026-09-16**. `FroniusMonitor/Validators` is gone with it: it held nothing else, and its `global using` in `FroniusMonitor/GlobalUsings.cs` had to go too, or the WPF app stops compiling |
| the whole SunSpec and Modbus stack: `Models/Modbus/**`, `Contracts/Modbus/**`, `Services/Modbus/**`, `Attributes/ModbusAttribute.cs`, `Extensions/ModbusExtensions.cs`, `Extensions/SunSpecExtensions.cs`, `Models/ModbusMapping.cs`, `Models/Settings/Modbus*.cs`, `SunSpecClientParameters.cs` | the same folders under `HomeAutomationServer` |
| `Services/DataCollectors/**`, `Services/DataControlService.cs`, the DWD half of `Services/EnergyData` and `Models/EnergyData/DwdForecast.cs` | `HomeAutomationServer/Services`, `HomeAutomationServer/Models/EnergyData` |
| the collector parameter classes of `Models/Settings`, `SettingsChangeTracker`, `PolledWebConnectionParameterBase`, `Models/WebApi/WebApiInfo.cs` | `HomeAutomationServer/Models` |
| `Contracts/IDataControlService.cs`, `IGen24ConfigRefresher.cs`, `IHomeAutomationRunner.cs`, `IWattPilotServices.cs`, `IDwdWeatherClient.cs`, `IEnergyDataService.cs`, `IEnergyHistoryStore.cs` | `HomeAutomationServer/Contracts` |
| `Contracts/HomeAutomationClient/**`, `Services/HomeAutomationClient/**`, `Models/HaColor.cs`, `Models/HomeAutomationClient/ApiResult.cs`, `Validators/AbsoluteUriAttribute.cs` | `HomeAutomationClient/HomeAutomationClient` under `Contracts`, `Services`, `Models` and a new `Validators` |
| `Contracts/EnergyData/IAwattarClient.cs`, `Services/EnergyData/AwattarClient.cs`, `Models/Settings/EnergyDataSettings.cs` | `HomeAutomationServer` - see [[EnergyData]] for the one method that had to come off the client first |

Two things came with them. **`ClosedXML`** was in `Fronius` for `BayernWerkImportService` and nothing else, so its
package reference left too - and its transitive `DocumentFormat.OpenXml` had meanwhile been picked up by two stray
`using` directives in `HomeAutomationClient` that the IDE had auto-imported and nothing used, which is what a
package in the wrong project buys you. **`CommunityToolkit.Mvvm`** had to be added to `FroniusMonitor`, because
the moved settings classes are `[ObservableProperty]` partial properties and a package's analyzers do not flow
over a project reference (`PrivateAssets` defaults to `contentfiles;analyzers;build`). Its generator now runs in
the WPF app too; the hand-written `Set(ref field, …)` properties there are untouched.

**`FluentModbus` followed the Modbus stack into `HomeAutomationServer`, and `CommunityToolkit.Mvvm` had to be
added there** for the same reason as in the WPF app. `DeviceId` stays: `Crypto/AesKeyProvider` uses it.

**`Newtonsoft.Json` went the same way on the same day, and left the shipping code altogether.** It was in
`Fronius` for 28 `[JsonProperty]` attributes on the WattPilot models that nothing had read since the conversion to
`System.Text.Json`, a `using` in `WebConnection` that named nothing, and one `JObject` in the WPF app's obfuscated
key provider, which is a `JsonObject` now. The package is a reference of `HomeAutomationServerTests` and of
nothing else, because `JsonExtensionsTests` measures the conversion against it - see [[DeviceJson]].

## What moved in the other direction

The rule cuts both ways. `Fronius/Models/SolarWeb` (`SolarWebChart`, its series and points, the two enums, the firmware
status and `SolarWebVersion`) started in `HomeAutomationServer/Models/SolarWeb` on 2026-09-20 while only the server
used them, and moved into `Fronius` the same day when the Avalonia client began to draw them - the JSON did not
change, the namespace did. `SolarWebPeriod` and the Solar.web exceptions stayed the server's: nothing else needs
them. See [[SolarWeb]].

## Beside `Fronius`: the `FritzBox` project

The FRITZ!Box client is `FritzBox/FritzBox.csproj`: TR-064, USP, the Smart Home REST API, AHA and the UPnP IGD.
The server and the WPF app use it. The Avalonia client does not, so by the rule above it is a project of its own and
not part of `Fronius`. It references `Fronius` for `IFritzBoxService` and the device models (`FritzBoxDevice` and its
parts, and `FritzBoxRouter`, the box itself - see [[FritzBox.Router]]), which stay in `Fronius` because the client
shows the devices.

The old AHA client `Fronius/Services/FritzBoxService.cs` was deleted on 2026-10-24, together with the two strings
that only it used, `NoFritzBoxConnection` and `AccessDenied`. See [[FritzBox.SmartHome]].

## What stays although the WPF app is its only real user

Do not move these without reading why they are here; each is pinned by something that is easy to miss.

| What | Pinned by |
|---|---|
| `IDataCollectionService`, `HomeAutomationSystem`, `SolarDataEventArgs`, `SmartMeterCalibrationHistoryItem` | `Gen24PowerFlow` resolves `IDataCollectionService` through `IoC.TryGet` for its calibration history, and `Gen24DataCollector` writes the history items. Both are the server's. |
| `CultureNotifier` | `Gen24Service.OnCultureChanged` |
| `IHaveToolTip` | `ListItemModel<T>` implements it |
| `IPowerMeter1P`, `ITemperatureSensor` | `IPowerConsumer1P`, `FritzBoxDevice`, `ModbusServerService` |
| `Gen24Sensors`, `Gen24ConnectedInverter` | `IGen24Service` and `Gen24Service` |
| `Ipv4Attribute`, `TimeOfDayAttribute` | the Avalonia client, as `[Ipv4(…)]` and `[TimeOfDay(…)]` - see below |
| `ProblemDetails` | it sits in `Models/HomeAutomationClient` and looks like the client's, but `ValidationRuleAttribute` and the server's controllers use it. The folder name is the misleading part, not the type. |

## How to find out, rather than guess

Whether something is shared is a question about the whole repository, and grep for the type name over
`FroniusMonitor HomeAutomationClient HomeAutomationServer HomeAutomationServerTests FroniusMonitorTests Fronius`
answers it. Four things will mislead you, and three of them did:

- **An attribute is written without its `Attribute` suffix.** `Ipv4Attribute` and `TimeOfDayAttribute` looked
  unused outside the WPF app until the compiler found `[Ipv4(AllowMask = true, AllowList = true)]` in
  `Gen24ModbusSettings` and `[TimeOfDay(…)]` in two client view models. Search for the short name as well - but
  only where it reads as an attribute, or `NotEmptyAttribute` comes back as used by every `Assert.NotEmpty`.
- **Comments count for nothing.** A comment in `BatteryDetailsViewModel` mentions `HomeAutomationSystem` and
  reads exactly like a use of it.
- **An extension method is called by its own name, never by its class's.** `SunSpecExtensions` and
  `JsonExtensions` look like nothing refers to them, because nothing writes `JsonExtensions` anywhere - it is
  `node.AsString()` at 9 call sites. Only the compiler found this one: `SunSpecModelBase` stopped building the
  moment its extensions stayed behind. For a static class, search the **member** names, not the type.
- **A type another `Fronius` file needs stays**, however few consumers it has of its own, so the search has to
  close transitively over `Fronius` itself before anything moves.

**On unreferenced files, trust nothing that was not checked member by member.** An earlier version of this
document called seventeen files dead, and most of `Fronius/Extensions` was on that list purely because the search
had been for type names. The ones with no member referenced anywhere are `ColorControlModes`,
`ToshibaHvacPowerSetting`, `ToshibaHvacStatusDevice`, `MDnsService` (the system test `MDnsTests` talks to Makaretu
directly, not to it) and `NotEmptyAttribute`; `Gen24SolarWebSettings` and `ToshibaDateTimeConverter` are reached
only through `Clone`, `Read` and `Write`, which are too common a name for a search to settle. Nothing was
deleted, because deleting is a separate decision the developer has not been asked for - and reflection and JSON
deserialization would have to be checked first in any case.

## Where `Fronius/Validators` ended up

The family is split two ways since `RegexRuleAttribute` came back on 2026-09-16. `Fronius/Validators` keeps
`ValidationRuleAttribute`, `MinMaxRules`, `NumericText`, `Ipv4Attribute`, `TimeOfDayAttribute`,
`WattPilotFallbackCurrentAttribute`, `RegexRuleAttribute` and the unreferenced `NotEmptyAttribute`;
`AbsoluteUriAttribute` is in `HomeAutomationClient/.../Validators`. The mechanism
itself is unchanged and is described in [[Validation.Lifecycle]]: a rule is declared on the property that is
edited and every head picks it up from there, wherever the attribute class happens to live.

`HaColor` went with them, into `De.Hochstaetter.HomeAutomationClient.Models`. The developer changed
`.claude/rules/ViewModelsForInteractionLogic.md` to name the new namespace and to say the paragraph does not
apply to `FroniusMonitor`, which has no `HaColor` of its own.

## A build failure that is not your code

Since `FroniusMonitorTests` references `FroniusMonitor` - `HomeAutomationServerTests` no longer does - a build of it sometimes dies with a page of
`CS2001: Source file 'FroniusMonitor\obj\Debug\net10.0-windows7.0\...\X.g.cs' could not be found`, blamed on
`FroniusMonitor.csproj`, or with the same thing one step earlier as
`BG1002: File '...\X.baml' cannot be found` from the markup compiler. **Delete `FroniusMonitor/obj/Debug`.**
Nothing is wrong with the source.

Building again is not reliably enough, whatever an earlier version of this paragraph said: on 2026-09-16 it failed
on three consecutive builds of the same unchanged tree and only the deletion cleared it - after which the very
same command was green every time. So the state in `obj` is at least part of it, even though what puts it there
is a race.

WPF compiles XAML that uses a project's own types by building a temporary copy of the project - the random
`FroniusMonitor_xxxxxxxx_wpftmp.csproj` you see in the build output - into the *same* `obj` directory, and the two
tread on each other's generated sources. One run gave `CS1504 ... Specified argument was out of the range of
valid values (Parameter 'length')`, which is a file being read while it is written, so it is a concurrency
problem and not a stale artefact.

**What is not established is the cure.** `<BuildInParallel>false</BuildInParallel>` sits in `FroniusMonitor.csproj`
and in `HomeAutomationServerTests.csproj`. It was put there on the strength of fifteen clean cold builds - and the
fault then turned up anyway, so that evidence did not mean what it looked like. Every repro tried afterwards came
back clean once the code itself compiled: cold builds, a standalone build followed by a consumer, two test
projects alternating, `MSBUILDDISABLENODEREUSE=1`, and a failed build followed by a good one. Leave the property,
do not trust it, and do not spend an afternoon on it as happened on 2026-09-16: delete `obj/Debug` and move on.
