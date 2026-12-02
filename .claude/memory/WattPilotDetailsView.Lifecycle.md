---
paths:
  - HomeAutomationClient/HomeAutomationClient/Views/WattPilotDetailsView.axaml
  - HomeAutomationClient/HomeAutomationClient/Views/WattPilotDetailsView.axaml.cs
  - HomeAutomationClient/HomeAutomationClient/ViewModels/WattPilotDetailsViewModel.cs
---

# Lifecycle contract: WattPilotDetailsView (Avalonia)

Port of the WPF `FroniusMonitor/Views/WattPilotDetailsView.xaml`. 7 gauge groups, 21 gauges, no group switches.
The device itself - its protocol, its model, how updates reach this view - is described in `WattPilot.md`.

## Ownership and lifetimes

View and view model are **transient** (`App.axaml.cs`), like the other detail views. How many there are is the
presenter's business, not the container's: inside `MainView` one page per view type is built and reused, which is
the single instance these views had until 2026-09-15, and on the desktop there is one page, one view model and one
window per device. See [[DialogSystem.Lifecycle]].

## Navigation

`MainViewModel.ShowDetails`, `case WattPilot`. The device from the menu entry is assigned to the view model and
must be set before the view becomes `MainViewContent`; `WattPilot` is declared `null!` and every binding starts
there.

```csharp
case WattPilot wattPilot:
    wattPilotView.ViewModel.WattPilot = wattPilot;
```

**Holding the device is safe here, unlike for the battery and the smart meter.** `UpdateService.OnWattPilotUpdate`
calls `existingDevice.Device.CopyFrom(wattPilot)`, so the same `WattPilot` instance is updated in place and the
bindings keep working. The Gen24 devices behave differently: `Gen24System.CopyFrom` assigns a fresh `Sensors`
object, which is why the battery view holds the inverter and the smart meter view holds nothing at all. Do not
copy this pattern to those views.

## Attach, detach and theme

`this.FollowApplicationTheme(OnThemeChanged)` in the constructor subscribes `Application.Current.ActualThemeVariantChanged`
on `Loaded` and unsubscribes it on `Unloaded` (`Extensions/ViewExtensions.cs`, since 2026-10-24; the page wrote both
handlers itself before). Mandatory pairing: on a page that is kept and shown again a missed unsubscribe re-adds the
handler on every navigation - which is why it is in one place now and pinned by `ViewExtensionsTests`.

`OnThemeChanged` re-notifies the view model's `WattPilot` property, because the gauge background comes from the
`DeviceBackgroundColor` converter, which resolves the theme brushes when it runs rather than through
`DynamicResource`.

## Gauges

Uses the shared `DetailsGauge` template from `Styles/Gauges.axaml`. The template paints
`{TemplateBinding Background}`; this view sets the gauge `Background` in its `WrapPanel` style from the `WattPilot`
itself via `DeviceBackgroundColor` - present gets the running brush, absent the neutral one. That mirrors the
`NullToBrush` of the WPF template, which asked whether the WattPilot service had a device at all.

Two details carried over from the WPF view: the neutral conductor gauges (`N`) deliberately use a different unit,
range and color map than the phases in the same group, and the power group mixes `W` for `N` with `kW` for the
phases.

**`ColorAllTicks` comes from neither this view nor its view model.** The `WrapPanel.GaugeGroups` style in
`Styles/DetailViews.axaml` sets it from the application resource `MainViewModel.ColorAllTicksResourceKey`, which
the switch in `DisplaySwitches` writes. A resource and not a binding up the tree, because on the desktop this page stands
in a window that has no `MainView` above it - see [[DialogSystem.Lifecycle]].

**The cos(phi) gauges read the amount, not the value.** `DialShowsAbsoluteValue` (on `Gauge`, set in the group's
style) puts the needle at `|cos phi|` while the read-out under it keeps the sign, asked for by the developer on
2026-09-19: the sign says which way the reactive power flows, the dial is about how good the power factor is, and
a needle crossing the whole scale when the sign flips reports a change that did not happen. It is read in
`Gauge.SetValue`, where the fraction of the scale is worked out, so both kinds of gauge get it from one place;
`Gauge2Text`, which builds the read-out, never sees it. This group needed nothing else: its scale was already 0
to 1 with `LowIsBad`, which is what the inverter's and the smart meter's were changed to at the same time. What
did change here is a negative reading, which used to sit pinned at the left end and now reads as what it is.

## Known gaps

- The current gauges fall back to 32 A per phase and 96 A in total when
  `MaximumChargingCurrentPossiblePerPhase` / `MaximumChargingCurrentPossible` are null. **These fallbacks are
  invented** - the WPF view had none. Replace them if the real device limits are known.
- The WPF view's menu (settings, reboot, charging log, config PDF) and its multi-part title are not ported.
- The view has no public parameterless constructor, so the build reports `AVLN3001` for it. Expected: the view is
  only ever resolved from the container. Do not add one.
