---
paths:
  - Fronius/Models/SolarWeb/**
  - HomeAutomationServer/Services/SolarWeb/**
  - HomeAutomationServer/Services/DataCollectors/SolarWebService.cs
  - HomeAutomationServer/Contracts/ISolarWebClient.cs
  - HomeAutomationServer/Controllers/SolarWebController.cs
  - HomeAutomationClient/HomeAutomationClient/Models/SolarWebChartModel.cs
  - HomeAutomationClient/HomeAutomationClient/Controls/SolarWebChartRenderer.cs
  - HomeAutomationClient/HomeAutomationClient/ViewModels/Dialogs/SolarWebChartViewModel.cs
  - HomeAutomationClient/HomeAutomationClient/Views/Dialogs/SolarWebChartView.axaml
  - HomeAutomationClient/HomeAutomationClient/Views/Dialogs/SolarWebChartView.axaml.cs
---

# Solar.web: the consumption of each consumer in the consumption chart

Requested 2026-12-02: the Solar.web chart's consumption view shows, besides the energy balance (grid, battery,
direct), the consumption of every consumer Solar.web knows - the sub-meters (the Fritz!Box outlets report to
Solar.web as `Energiezähler (<name>)`) and the Wattpilot - in the month, year and overall charts, not the day.
Each consumer has a colour of its own.

**Layout (developer's choice 2026-12-02, "two columns per date"):** per category two columns side by side. Left
the energy balance as today. Right, the same height: one segment per consumer, plus **"Other"** = the column's
total consumption minus the metered consumers (never below 0), so both columns end at the same height.

## What Solar.web offers (found out with the browser on 2026-12-02)

The page "Analyse - Historie" (`/Chart/AnalysisChart?pvSystemId=...`) reads

```
GET /Chart/GetAnalysisChart?pvSystemId=<guid>&year=Y&month=M&day=D&interval=day|month|year|all
    &channels=wattpilotenergy&channels=subenergyload&devices=<guid>&devices=<guid>...
    &compareView=false&kwhkwpView=false
```

- **`devices=` is required for month, year and all.** Without it Solar.web answers `specialView: "error"` and no
  series. With it, one request is the whole period: month = one column per day, year = per month, all = per year,
  stamped at midnight UTC of the date like `GetChartNew`. (The day interval works without devices: 288
  five-minute kW values per series; not used here.)
- The device ids come from the same answer: `deviceChannels.devices[]` with `deviceId`, `displayName`,
  `meterLocation` (`grid`, `sub`, `none`), `isMeterOrConsumerDevice`. A consumer is
  `isMeterOrConsumerDevice && meterLocation != "grid"` (the sub-meters and the Wattpilot; the grid meter would
  give a computed "total minus sub-meters" series instead). So: one request without `devices` (any interval, it
  answers `deviceChannels` even on `error`) to learn the devices, then the real one.
- Answer: the same Highcharts shape `SolarWebChartParser` reads. Series `type: "column"`, `stacking: "normal"`,
  `id` like `99_92E6P1flk0O0puwV_bl_fA` - the prefix is the channel and **differs per interval** (`99_` month,
  `161_`/`237_` day...), the part after the first `_` is the device and is stable. `name` = `"<channel> | <device>"`
  (`Verbrauch | Energiezähler (Kühlschrank Küche)`, `Energie Wattpilot | Bettina und Christophs Tanke`).
  `yAxis` = unit, **`Wh`, `kWh` or `MWh` depending on the size of the numbers**. Values are **negative**
  (consumption). A series has no point for a date where the device had nothing (sparse). `color` is handed out
  per request by position, so it is **not** stable. `isPremiumFeature` is `true` on every answer, even with
  data - not a lock here. `sumValue` is the negated total (`-171,36 kWh`).
- Measured 2026-12-02: Nov 2026 = Wattpilot 139.45 kWh, the eight sub-meters 88.66 kWh, total consumption of the
  energy balance 467.07 kWh. Overall: Wattpilot from 2022, sub-meters from 2024.

## Server

- `SolarWebView.Consumers` (query value `consumers`): a view of our own, not one of `GetChartNew`'s. No day chart
  (like the Premium views, but it is not Premium): `GetChartAsync(Day, Consumers)` is an `ArgumentException`.
  An extension `HasDayChart()` replaces the `!IsPremium()` checks where "has a day chart" is meant.
- `SolarWebClient.GetChartAsync` reads `Consumers` from `GetAnalysisChart` (two requests as above; the device
  list is kept in memory for a day, read for `interval=month` and today in UTC, and read again before the next
  chart when it is empty, belongs to another PV system, or the chart request was answered `specialView: "error"`
  or could not be read) and normalizes it to the shape the client wants: `Id` = the device GUID, matched by the
  series name's device part to `deviceChannels.devices[].displayName` (a series of no listed device keeps the id
  suffix), `Name` = the device's `displayName` with an `Energiezähler (...)` wrapper stripped for sub-meters only,
  an empty series for every listed device without data, values negated (consumption positive), `Unit` as sent,
  `ChartType` `column`, `Color` null (the client colours by id), `Index` null, `IsPremiumFeature` false, `SumValue`
  without the minus. Everything else (cache, pacing, tick, back-off, completeness via the last day's production day
  chart) is the existing machinery: the tick reads `Consumers` for month, year and all like the other views.
- Both requests go through the gate as one request of the service (`AskAsync`): the service spaces the pairs, and
  the two requests of a pair go out back to back, as the page's own do.
- Tests: parser/normalizer on a recorded, **anonymized** answer (the repo is public: fake GUIDs, generic device
  names), the device filter, the two-step request against the fake client, the tick including the view, the
  controller's 400 for a day.

## Client

- When the consumption view of a month, year or all is shown, the view model also loads the `Consumers` chart of
  the same period (one more `GetSolarWebChart`, same load counter). A failing consumers request must not lose the
  energy balance: draw the balance alone and log.
- `SolarWebChartModel.Build(chart, consumers?)`: the consumer series go into a second **column group** (`Group`
  0 = balance, 1 = consumers), converted from their unit to the balance chart's left-axis unit (Wh/kWh/MWh), and
  ordered by name, "Other" on top (or bottom - whatever reads best; say which). "Other" = balance stack minus
  consumers per category, clamped at 0, `Loc` string "Other" (new resource, every culture file that has the
  others).
- **Colours by consumer id**, stable across views and periods: a fixed palette of distinct colours not used by the
  balance series (grey, green, yellow, orange, purple of the Wattpilot in production), assigned by position in the
  consumers sorted by id (the server sends every listed consumer, an empty series where it had nothing), so a
  consumer keeps its colour as long as the device list does; "Other" a pale blue-grey.
- `SolarWebChartRenderer`: two `Bars` groups per category, side by side (positions `x - 0.21` and `x + 0.21`,
  width 0.36); without consumers exactly today's drawing.
- Tooltip: the column under the pointer (left or right half of the category) - balance rows + total as today,
  or consumer rows + total. The view's code-behind passes the x coordinate; the model decides.
- Tests: model with consumers (unit conversion, "Other", clamping, colours stable, group assignment, tooltip per
  half), and that a chart without consumers is unchanged.

## Done when

Tests green (`HomeAutomationServerTests`), `.claude/memory/SolarWeb.md` updated, this plan's status noted at the
end, branch pushed for the developer to test against the real server.

## Status

Implemented on 2026-12-02 on branch `claude/project-thread-y8wz6e`, the findings of the review included (the device
GUID as the id with an empty series per device without data, colours by sorted id over all of them, the balance
drawn before the consumers, "Other" null before any metering). Tested live by the developer on 2026-12-03 (server
1.42.120 from 8ed1eb5, desktop client: the year 2026 with all nine consumers and "Other") and merged into `dev` and
`master` the same night. Done.
