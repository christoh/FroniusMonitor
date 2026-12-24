---
paths:
  - HomeAutomationClient/HomeAutomationClient/ViewModels/Dialogs/Gen24SettingsDialogViewModel.cs
  - HomeAutomationClient/HomeAutomationClient/ViewModels/Dialogs/Gen24ModbusViewModel.cs
  - HomeAutomationClient/HomeAutomationClient/ViewModels/Dialogs/Gen24EventLogViewModel.cs
  - HomeAutomationClient/HomeAutomationClient/ViewModels/Dialogs/Gen24SelfConsumptionViewModel.cs
  - HomeAutomationClient/HomeAutomationClient/ViewModels/Dialogs/Gen24ChargingRuleViewModel.cs
  - HomeAutomationClient/HomeAutomationClient/ViewModels/Dialogs/Gen24InverterSettingsViewModel.cs
  - HomeAutomationClient/HomeAutomationClient/ViewModels/Dialogs/Gen24MpptViewModel.cs
  - HomeAutomationClient/HomeAutomationClient/Contracts/ITabHost.cs
  - HomeAutomationClient/HomeAutomationClient/Views/Dialogs/Gen24SettingsDialogView.axaml
  - HomeAutomationClient/HomeAutomationClient/Views/Dialogs/Gen24ModbusView.axaml
  - HomeAutomationClient/HomeAutomationClient/Views/Dialogs/Gen24EventLogView.axaml
  - HomeAutomationClient/HomeAutomationClient/Views/Dialogs/Gen24SelfConsumptionView.axaml
  - HomeAutomationClient/HomeAutomationClient/Views/Dialogs/Gen24InverterSettingsView.axaml
  - HomeAutomationClient/HomeAutomationClient/Views/Dialogs/Gen24MpptView.axaml
  - HomeAutomationClient/HomeAutomationClient/ViewModels/Dialogs/WattPilotSettingsDialogViewModel.cs
  - HomeAutomationClient/HomeAutomationClient/ViewModels/Dialogs/ServerRestart.cs
  - HomeAutomationClient/HomeAutomationClient/ViewModels/Dialogs/WattPilotSettingsViewModel.cs
  - HomeAutomationClient/HomeAutomationClient/ViewModels/Dialogs/NumberField.cs
  - HomeAutomationClient/HomeAutomationClient/Views/Dialogs/WattPilotSettingsDialogView.axaml
  - HomeAutomationClient/HomeAutomationClient/Views/Dialogs/WattPilotSettingsView.axaml
  - HomeAutomationClient/HomeAutomationClient/Controls/NumberSlider.axaml
  - HomeAutomationClient/HomeAutomationClient/Controls/NumberSlider.axaml.cs
  - HomeAutomationClient/HomeAutomationClient/Controls/CompactTextColumn.cs
  - HomeAutomationClient/HomeAutomationClient/Controls/Toast.axaml
  - HomeAutomationClient/HomeAutomationClient/Styles/CompactForms.axaml
  - HomeAutomationClient/HomeAutomationClient/App.axaml
  - HomeAutomationServer/Controllers/Gen24Controller.cs
  - Fronius/Models/Gen24/Settings/**
  - FroniusMonitor/ViewModels/InverterSettingsViewModel.cs
  - HomeAutomationClient/HomeAutomationClient/Contracts/IWebClientService.cs
  - HomeAutomationClient/HomeAutomationClient/ViewModels/Dialogs/ServerSettingsDialogViewModel.cs
  - HomeAutomationClient/HomeAutomationClient/ViewModels/Dialogs/WebConnectionItemViewModel.cs
  - HomeAutomationClient/HomeAutomationClient/ViewModels/Dialogs/ModbusMappingItemViewModel.cs
  - HomeAutomationClient/HomeAutomationClient/ViewModels/Dialogs/SunSpecClientItemViewModel.cs
  - HomeAutomationClient/HomeAutomationClient/Views/Dialogs/ServerSettingsDialogView.axaml
  - HomeAutomationClient/HomeAutomationClient/ViewModels/Dialogs/EditableList.cs
  - HomeAutomationClient/HomeAutomationClient/Controls/EditableListEditor.axaml
  - HomeAutomationClient/HomeAutomationClient/Controls/EditableListEditor.axaml.cs
  - HomeAutomationClient/HomeAutomationClient/Models/SettingsMenuEntry.cs
  - HomeAutomationServer/Controllers/SettingsController.cs
  - HomeAutomationServer/Models/Settings/ServerSettingsMapper.cs
  - HomeAutomationServer/Models/Settings/ServerSettingsRefusedException.cs
  - HomeAutomationServer/Models/Settings/Settings.cs
  - Fronius/Models/WebApi/ServerSettings.cs
  - HomeAutomationServer/Models/Settings/ToshibaHvacSettings.cs
  - HomeAutomationServer/Services/ToshibaHvacSessionStore.cs
---

# Lifecycle contract: the settings dialogs

How a device's settings are read, edited and written. The dialog machinery itself - the queue, nesting, modality,
`DialogBase` - is [[DialogSystem.Lifecycle]]; this is only what settings add on top. The direction rules of the
hub are [[SignalR.MessageDirection]].

These dialogs are ports of the settings views of `FroniusMonitor` (WPF). That app talks to the inverter directly;
here the inverter is only reachable from the server, which changes where the work happens.

## Inverter settings go over https, Wattpilot settings over the hub

A Gen24 setting is a PUT the inverter answers synchronously, so it goes over https through `IWebClientService` and
the controller does the read-modify-write below. A **Wattpilot** setting is a different shape: a conversation on
the WebSocket the server holds open to the charger, one `setValue` per changed key, each answered later by a
response that also reaches every client as a delta. That one goes over the hub - `IUpdateService.SetWattPilotSettings`
to `HomeAutomationHub.SetWattPilotSettings`, role `Operator` on the method - and the whole of it is in
[[WattPilot]]. The direction rule of [[SignalR.MessageDirection]] allows exactly this: a client invokes, the server
answers the caller. Nothing about *inverter* settings belongs in `UpdateService` or in a hub method.

## The server does the read-modify-write

The client PUTs the **whole typed settings object**. The server then reads `api/config/` from the inverter, works
out the delta with the `GetToken` / `GetUpdateToken` the models already carry, and posts only that. How
that JSON is read and written is [[DeviceJson]].

```
client  PUT api/Gen24System/{id}/settings/modbus   { typed Gen24ModbusSettings }
server  read api/config/ -> current settings
        delta = wanted.GetToken(current)
        post api/config/modbus <- delta only
        200 true  = written        200 false = inverter already held it
        IGen24ConfigRefresher.ReadConfigNow(id)
```

**A write that succeeded ends with `ReadConfigNow`.** `Gen24DataCollector` polls the configuration every five
minutes, and everything the clients know about an inverter comes from that poll. Without the call, a setting just
written would not reach any client until the next one, and a dialog reopened in the meantime would show what the
inverter held *before* the change. How that interrupts the poll is [[Gen24Polling]].

Why this way round:

- The delta is against what the inverter **holds right now**, not against what a client saw when its dialog
  opened, so a dialog left open for ten minutes cannot quietly undo somebody else's change.
- No endpoint takes a config path plus a payload of the caller's choosing. Raw JSON never crosses the API.
- `WriteSettings<T>` in `Gen24SystemController` is the one place that does this. A new settings group is a call to
  it with a parse function and a delta function, not a new copy of the procedure.

**The six write endpoints, and the path each of them writes:**

| endpoint | body | inverter path | delta |
|---|---|---|---|
| `settings/modbus` | `Gen24ModbusSettings` | `api/config/modbus` | `wanted.GetToken(current)` |
| `settings/batteries` | `Gen24BatterySettings` | `api/config/batteries` | `GetUpdateToken` |
| `settings/timeOfUse?allowChargingDuringDerating=` | `List<Gen24ChargingRule>` | `api/config/timeofuse` | `wanted.GetToken(current)`: the whole list and the switch, or nothing |
| `settings/common` | `Gen24InverterSettings` | `api/config/common` | `GetUpdateToken` |
| `settings/mppt` | `Gen24Mppt` | `api/config/powerunit` | `wanted.GetToken(current)` |
| `settings/powerLimits` | `Gen24PowerLimitSettings` | `api/config/limit_settings/powerLimits` | `wanted.GetToken(current)` |

The last three are what the inverter settings tab writes, and it is one tab writing three endpoints because the
inverter keeps those three groups in three places. Two things about them are worth knowing:

- **`settings/common` takes the whole `Gen24InverterSettings` and writes three fields of it.** The trackers and
  the power limits hang off properties that carry no `FroniusProprietaryImport`, so `GetUpdateToken` does not
  look at them at all - measured: a delta with everything changed has exactly `systemName`, `timezone` and
  `timesync` in it. It takes the whole object rather than three arguments because that is what the client has.
- **`Gen24Mppt.GetToken` and `Gen24PowerLimitSettings.GetToken` build nested deltas** and leave out any object
  where nothing changed, which is what keeps an unchanged page from writing anything: a tree of empty objects
  would pass `HasValues` and ask the inverter to change nothing. A tracker the inverter does not report is left
  out rather than written from our defaults. The one thing in there that is not a delta is the display mode of
  the soft limit, which says whether it means watts or a percentage - it travels with the soft limit whenever
  the soft limit travels, because a number read in the wrong unit is not a small mistake.
- **Firmware 1.42.9-1 (config API 11) moved the soft limit's watts** from `softLimit.powerLimit` to
  `activePower.exportLimit`, left only `enabled` in `softLimit`, renamed the display mode from
  `displayModeSoftLimit` to `displayModeExportLimit`, and added the PAV,E `protectionLimit`
  (`enabled`, `acPowerInstalled`), which uses the same `exportLimit`. Found 2026-10-19 in the inverter's own web
  app (`main.*.js`, `getPowerLimitCtrl` and the `softLimit` mapper), after both apps showed 0 W. `Gen24PowerLimit`
  still carries the watts in `SoftLimit.PowerLimit` for every firmware; `Parse` takes them from `exportLimit`
  where it exists and sets `HasExportLimit` and `IsProtectionLimitEnabled`, neither of which is ever sent.
  `GetToken` picks the keys from the settings it is given as what the inverter holds (`oldSettings`), not from
  what the client sends, and does not send a zeroed `exportLimit` for a switched off soft limit while the
  protection limit is on - that zero would become the protection's limit. The new firmware also knows a phase
  mode `asymmetricFeedIn`, kept in `ACBRIDGE_MODE_POWER_OUTPUT_U16` of the system config; neither app knows it.
- **Firmware 1.43.7-1 (config API 12, commands API 11) added `softTimeOfUse` beside the rules** in
  `api/config/timeofuse`: on, the battery may be charged with more than a maximum charge rule allows while the
  inverter would otherwise have to reduce its AC power; off, the factory default, the rule always applies.
  `Gen24TimeOfUseSettings` holds the rules and the switch, because they are **always written together**: that is
  what the inverter's own web app of that firmware does whichever of the two was changed, and what the inverter
  makes of only one of them was never tried. (As of 2026-12-24 no write of the switch has been tried on a real
  inverter at all.) An inverter that does not report the switch is never sent it. The switch is an optional query
  parameter and not part of the body, so that a client that only knows the list of rules - an older app, the Home
  Automation connector - goes on working and leaves the switch as the inverter has it.

## Reading: one snapshot for the whole dialog

`GET {id}/settings` returns a `Gen24SettingsSnapshot` - inverter settings (with `Mppt`, `PowerLimitSettings` and
`AcSystemSettings` inside), battery settings, charging rules, `AllowChargingDuringDerating` (null where the firmware
does not know it), Modbus settings, firmware versions, nominal AC power.
The dialog reads it **once** and hands it to the tabs, so the inverter is asked once rather than four times and all
tabs show the same moment in time. It going stale costs nothing, because of the read-modify-write above.

`GET {id}/events` is separate; the event log is not part of the snapshot, and not read when the dialog opens
either - see the event log tab below.

## Roles

Reading a setting needs `User`, writing one needs `Operator` - the role `requestStandBy` already asked for.

**`Roles` is a `[Flags]` enum with no hierarchy.** A user who holds only `Operator` can write settings and gets 403
on the read that has to happen first, so they cannot open the dialog they are allowed to change. Whether the reads
should accept `User,Operator` is still open; see the note at the end.

## It is a dense form, not a touch surface

`Gen24SettingsDialogView` sets `FontSize="12"` and includes `Styles/CompactForms.axaml`, and that is where the
density of every tab comes from - `FontSize` is inherited and the styles reach the whole subtree, so a tab added
later needs nothing. Fluent sizes its controls for a finger: a 32 pixel combo box, a 48 pixel tab header with 24
point type. The settings views of FroniusMonitor are forms of thirty or forty fields, and the two biggest of them
- the energy flow and the inverter settings - are ported. Measured on a Modbus shaped form, the two together take
it from 702 pixels tall to 499.

- **`CompactForms.axaml` is included by the control that wants it, never in `App.axaml`.** The rest of the app is
  meant to keep the Fluent sizes.
- Fields are a `MinHeight` and a `Padding`, so one that needs more room than its text - a wrapping caption, a
  bigger font - still gets it. **Buttons are the exception and keep the 30 pixels WPF gives them**: they are the
  one thing in a dialog that is aimed at rather than read.
- **A button gets its height from its `Padding`, never from a `MinHeight`.** A `MinHeight` leaves the content
  presenter stretched over the spare room and the caption then draws at the top of it, which looks like a button
  whose text is not centred - and is. Measured at 12 point: `MinHeight="30"` with `Padding="10,2"` gives a 24 high
  text block 3 from the top; `Padding="10,7"` alone gives a 14 high one with 8 above and 8 below, and the same 30
  pixels. Padding also lets the button follow the type, so a bigger font or a caption that wraps still centres.
- **A check box goes in a `Viewbox Classes="CheckBox"`.** It cannot be told to be shorter - the Fluent template
  puts `Height="32"` on a grid inside itself, bound to nothing the control exposes, and a style setter loses to a
  value set in a template - so it is scaled instead, from 32 to 22. Two things follow, and both are easy to get
  wrong:
  - **`IsVisible` and `Margin` go on the `Viewbox`.** On the check box, `IsVisible` leaves the Viewbox holding the
    empty row, and a margin is scaled with everything else *and* changes the natural height the scale is worked
    out from.
  - **The check box inside gets `FontSize` 17.5**, which is 12 back again once scaled by 22/32. The two numbers in
    `CompactForms.axaml` belong together; change one and the caption stops matching the rest of the dialog.

  Clicking works on the box and on the caption after scaling - that was checked, not assumed.
- **A check box with a caption gets `Classes="Wrap"` instead of the Viewbox** - the default for every one of them
  now, not only `EXPORTLIMIT.NETWORK_MODE.clusterModeActivated` in the inverter settings tab, which is where this
  started; see further down for why it did not stay narrow. Two things were tried and measured wrong before this:
  - **Removing the Viewbox for every check box in the app**, on the theory that a real `CheckBoxMinHeight`
    resource (it exists, and does work - `20` is the smallest that does not clip the glyph, `22` is what this
    file uses) could replace the Viewbox outright. It cannot: the glyph itself is a fixed 20x20 that no resource
    reaches, so a check box without the Viewbox renders that glyph at its native size, not the roughly 14x14 the
    Viewbox scales it to - every check box and radio button in the dialog looked visibly larger, which is what
    the developer caught and asked to be reverted.
  - **Keeping the Viewbox and giving the check box inside it a `MaxWidth`** pre-scaled by 32/22, so it would wrap
    at the right width once scaled down. Measured, and it made things worse than the original bug: a Viewbox
    scales both dimensions from *one* target, so a wrapped, multi-line child - now much taller than the 32 a
    single line is - forces a much smaller scale to still hit `Height="22"`, shrinking the glyph itself to a few
    pixels instead of the caption.

  `CheckBox.Wrap` in `CompactForms.axaml` keeps the two apart instead of trying to make one Viewbox do both jobs.
  Its `Template` is a `Grid` of two columns: the glyph is still the *same* small `Viewbox.CheckBox`, untouched,
  around a second, undisplayed check box that exists only to draw it, so it is exactly the size it always is
  regardless of how long the caption is or how many lines it wraps to. The caption is a plain `ContentPresenter`
  beside it with `TextBlock.TextWrapping="Wrap"`, which the Viewbox never touches. The outer element is still the
  real `CheckBox` the view binds to - only its `Template` differs - so `Command`, `IsThreeState` and every native
  behaviour keep working; the inner glyph check box and the `ContentPresenter` are `IsHitTestVisible="False"` and
  the inner one is also `Focusable="False"`, so a click or a Tab always lands on the real, outer check box,
  wherever in the row it falls - the `Grid`'s own `Background="Transparent"` is what makes the space under a
  wrapped caption's second line count as "in the row" for hit testing rather than falling through it. Measured
  with the exact caption from the screenshot at the dialog's own column width: the glyph stays 22 high whether the
  caption is one line or wraps to two, and clicking the far corner of the wrapped row, well past the glyph, still
  toggles it.

  A plain `Style Setter` for `MinHeight` on `CheckBox.Wrap` does nothing on its own by itself elsewhere in this
  file, but here it matters for a different reason than the glyph: Fluent's own `MinHeight` of 32 is a property of
  the control and not of its default template, so it survives swapping the `Template` out entirely and still
  floors the row at 32 unless `CheckBox.Wrap` sets `MinHeight="0"` itself - measured, without it the row stayed 32
  even with this custom `Template` in place, whose own content only asks for 22.

  The glyph needs `VerticalAlignment="Top"` on its `Viewbox` as well, and it is easy to think the default is fine
  because a single line check box never shows the problem. `Viewbox.CheckBox` sets an explicit `Height`, so
  `Stretch` cannot size it to a taller row and Avalonia centres it there instead - invisible for one line, because
  there is only the one line to centre against, but for a caption wrapped to two or three the glyph floated
  between them rather than sitting beside the first, which is the second thing the developer's own screenshot
  caught. Measured before the fix: in a row wrapped to three lines the glyph's own centre sat 25 pixels below the
  centre of the first line; with `VerticalAlignment="Top"` on the `Viewbox` it comes down to 3, the same small
  offset a single line check box already had at the time between its 22 pixel glyph and a shorter line of text.

  **That single line offset was its own, separate bug, reported afterwards with a screenshot: "Text too high for
  both Checkboxes and RadioButtons."** The caption `ContentPresenter` had also been given `VerticalAlignment="Top"`
  along with the glyph, on the assumption that it "was already filling the whole row and changed nothing visible" -
  true only for a caption that actually filled the row; for the far more common single line caption it left the
  text sitting against the top of a 22 pixel row instead of centred in it.

  The first attempt changed the `ContentPresenter` from `Top` to `Center`, measured against an isolated
  `CheckBox.Wrap` and a short caption - `Top` put the caption's centre 7.1 pixels above the glyph's, `Center`
  brought it to 3.1 - and confirmed against the real `Gen24SelfConsumptionView`, where 12 of its 14 real `Wrap`
  controls came out exactly 0 pixels off. **This was still wrong, caught by the developer a second time from the
  same screenshot's own wrapped caption ("Mehrere Wechselrichter limitieren..."): "Text still slightly too high
  if it is multi line. Perfect for single line."** `Center` only looks right for a single line caption by
  accident - it centres the caption's *whole* height against the row, which is the same as centring its one line
  when there is only one, but for a caption wrapped to several lines it centres the whole block, pulling the
  *first* line - the one actually beside the glyph - up above where it belongs, and worse the more lines there
  are. Measured on the four-line caption from the screenshot with `Center` still in place: the first line's own
  centre sat 4.25 pixels above the glyph's.

  The actual fix is `VerticalAlignment="Top"` again, this time with a fixed top margin, because a margin does not
  care how many lines follow - it anchors the first line a constant distance below the row's own top, which is
  also where the glyph starts, so one number lines the first line up with the glyph for a caption of any length.
  The margin is 4.5: the glyph's centre is at 11 (a 22 high Viewbox), a 12 point line is 13 high, so 4.5 puts the
  first line's centre at 4.5 + 6.5 = 11 exactly. Found by testing candidates against the real
  `Gen24SelfConsumptionView` (not an isolated test control - see the warning below), with the two-line case
  measured with `TextLayout.TextLines[0].Height` - the *first* line only, not the whole (possibly multi-line) text
  block's own centre, which is what let `Center`'s failure through undetected the first time.

  **The half pixel is deliberate.** 4.5 is exactly where `Center` had put a single line caption - (22 - 13) / 2 -
  and that placement is the one the developer had called "perfect for single line", so it is the known good
  reference, now applied to the first line of any caption. 5 was tried first, because the headless probe at 100%
  reports 4.5 as half a pixel high and 5 as half a pixel low and 5 read as the rounder number; a third screenshot
  ("Now, the text is slightly too low.") settled it the other way. The probe cannot do better than ±0.5 at 100%,
  where the caption's top has to be a whole pixel and a 13 high line cannot centre on 11; on a high DPI screen the
  layout rounds to a fraction of a pixel and 4.5 lands where the arithmetic says. A probe at 100% reporting -0.5
  for every caption is therefore the expected result, not something to tune away.

  **An isolated test control is fine for comparing two settings against each other, but not for the one number
  that decides where a pixel actually lands.** The first attempt at tuning the margin used a `CheckBox.Wrap` built
  by hand outside any real view, the same way the `Top` vs `Center` choice above had been - it suggested 8 pixels
  of margin was the right amount, and 8 was wrong: it measured its own glyph's centre 3.5 pixels lower than the
  same glyph reads inside the real dialog, for a reason not tracked down, which put every real caption 3.5 pixels
  too low once actually checked in `Gen24SelfConsumptionView`. Redone against the real view directly, 4.5 pixels
  is what lines up. `BatteryIsAcCoupled` and `HYB_BACKUP_SYSTEMDEADLOCKPREVENTION` are still the two captions in
  that view long enough to genuinely wrap to two lines at the dialog's own column width, and with the margin fix
  both measure exactly the same as every single line caption in it - no longer a separate, worse case.

  **Judging which caption is "short" by its resource key name is not reliable, which is why this stopped being
  judged caption by caption at all.** `EXPORTLIMIT.failSafeModeEnabled` reads short and was left on the Viewbox
  on that basis at first; what it actually resolves to on the inverter - "Wechselrichterleistung auf 0%
  reduzieren, wenn die Verbindung zum Smart Meter getrennt ist." - is exactly as long as `clusterModeActivated`
  and needed the same `Classes="Wrap"` once that was seen. The key name is not the caption; only the localized
  text the inverter actually sends is, and a probe without a live inverter falls back to the key itself, which is
  shorter and hides this. `HARDLIMIT.enabled` and `SOFTLIMIT.enabled` were checked against the same screenshot and
  do fit on one line - and are `Classes="Wrap"` anyway, along with every other captioned check box and radio
  button in these three views, for the reason given below rather than caption by caption.

  **Neither the glyph nor the font size can vary, by construction and not only by the two captions tried so far** -
  asked for explicitly, and worth being exact about. Measured across five captions - empty, one word, the real
  sentence, an absurd one several times its length, and a single 300 character token with no space in it at all,
  which `TextWrapping="Wrap"` cannot break at a word boundary - crossed with two column widths, a comfortable 340
  and a punishing 80: the glyph `Viewbox` was 22 high and its glyph border 20 wide in all ten, and the caption's
  font size read 12 in all ten, the one size `CheckBox.Wrap` inherits from the dialog because nothing in the
  `Template` sets `FontSize` anywhere. The unbreakable token does not overflow the column or shrink either: with
  no word break available, the text layout breaks it mid-word instead, which is what turned an 80 pixel column
  into a row 785 pixels tall rather than one wider than its column or one with smaller type - proof that nothing
  in this path degrades to shrinking type as a fallback, which is what `Classes="Wrap"` exists to rule out.

  One artifact of measuring this worth knowing so it does not look like a second bug: the glyph check box inside
  `CheckBox.Wrap`'s `Template` is itself a `CheckBox` directly inside a `Viewbox.CheckBox`, so the *unrelated*
  `Viewbox.CheckBox > CheckBox` style - written for the old, still-current single-line technique - matches it too
  and gives it a `FontSize` of 17.5. Harmless, because that check box's `Content` is always null and nothing ever
  renders through it, but a walk of the tree finds *two* `ContentPresenter`s under `CheckBox.Wrap` - that dead one
  inside the glyph, and the caption's own - and asking the wrong one for its `FontSize` reads 17.5 and looks like
  the bug this paragraph rules out. The caption's own `ContentPresenter` is the one with no `Viewbox` among its
  ancestors, and it is the one that answers 12.

  **`Classes="Wrap"` is now the default for every check box and radio button that carries a caption, not an
  opt-in for the ones already known to be long.** It started narrower than that - only `clusterModeActivated` and
  then `failSafeModeEnabled`, once each was individually seen to be too long - but almost every caption in these
  three views is `{l:Config '...'}` or `{l:Ui '...'}`, read from the inverter's own translation at runtime. The
  app does not control that text and cannot assume it stays short: `failSafeModeEnabled` looked short by its
  resource key and was not, and there is no way to know which of the others will do the same in some other
  language or firmware. So every check box and radio button with a caption in `Gen24InverterSettingsView`,
  `Gen24ModbusView` and `Gen24SelfConsumptionView` is `Classes="Wrap"`; only the eight content-less schedule
  glyphs in the last of those - the seven days of a charging rule and the "Active" column beside them, which have
  no caption to get wrong - still use `Viewbox.CheckBox` directly.

  `RadioButton.Wrap` is `CheckBox.Wrap`'s exact counterpart: the same `Template` shape, wrapping the same
  unchanged `Viewbox.RadioButton`, needing the same two fixes - `MinHeight="0"` because Fluent's own default
  survives the `Template` being replaced, and `VerticalAlignment="Top"` on the glyph because it otherwise centres
  against a wrapped block instead of the first line.

  A radio button is more often laid out several to a row than a check box is - `AUTO`/`MANUAL`,
  `SOC_MODE_AUTO`/`SOC_MODE_MANUAL` and the others all sit in a `StackPanel Orientation="Horizontal"` - and that
  is a genuinely different context worth having checked rather than assumed: along its own orientation, a
  horizontal `StackPanel` measures each child with *unbounded* width, because it does not yet know how much room
  one child needs before laying the rest out beside it. A `Grid` with a `"*"` column, which is what
  `RadioButton.Wrap`'s `Template` is, has no obvious meaning against an unbounded constraint. Measured rather than
  guessed: it does not collapse and it does not explode - a `Grid` with a star column, measured with infinite
  width, resolves the star column to its content's own natural single line size, which is exactly the pre-Wrap
  behaviour. So a short caption in one of these rows renders identically to before, side by side with the next
  one at its natural width, and the *only* thing that changes is that it would also wrap correctly if that same
  radio button ever ended up somewhere its width was actually constrained.
- **A secret goes in a `c:PasswordBox`** (`Controls/PasswordBox.cs`): the Wattpilot's WiFi password and its cloud
  API key, and the password of the login dialog, which used to spell the box out inline with a flag and a command
  on its view model. It *is* a `TextBox` with the `TextBox` style key, so everything above about text boxes - the
  22 pixels, the padding, the validation frame and tooltip, `Grid.Form > TextBox` - applies to it unchanged; the
  eye at its right end toggles `TextBox.RevealPassword`, which is state of the control and not of any view model.
  What `CompactForms.axaml` adds is only what keeps the eye inside 22 pixels: a Fluent button has a `MinHeight` of
  32 and a finger's padding, and either would push the box open and leave it taller than the plain box beside it.
  Measured: plain box and password box the same height with and without the compact styles. Two things learnt
  from the first screenshot of it: a **disabled** Fluent button paints `ButtonBackgroundDisabled` on its content
  presenter through a template selector that `Button.TransparentButton`'s own `Background` setter never reaches,
  so the eye of a disabled box sat on a grey square that read as a second icon - `Buttons.axaml` now clears that
  state too (rendered headless with Skia to confirm, before and after). The API key stays **disabled** under the
  danger switch like every other guarded field - the WPF dialog makes it read-only instead, and that was tried
  here and taken back on the developer's screenshot: a read-only box has no dim overlay and is indistinguishable
  from an editable one, so it did not look locked.
- A tab's own margins are its own: 8 around the view, 8 inside a group box, 2 above and below a field. The numbers
  come from the WPF views.
- **The bar under the selected tab is positioned by the tab's height and vertical padding, and by nothing else.**
  `PART_SelectedPipe` is bottom anchored inside the template with its own margin and height, so a style setter
  cannot move it - and it sits *inside* the padding, so bottom padding lifts the bar twice as far as it lifts the
  caption and makes an overlap worse rather than better. That was tried, and measured going backwards. What holds
  is `clearance = (height - vertical padding - line height) / 2 - 4`: at 16 point the line height is 18, so the
  original 28 pixels with a padding of 2 gave **-1** - the caption's line box ran to 23 and the bar began at 22,
  which is what cut the descenders of "Energy flow" - and 30 pixels with no vertical padding gives 2.
- **On a `Slider`, write `Minimum` and `Maximum` before `Value`.** A slider clips whatever it is given to the
  range it has at that moment, and the range it comes with is 0 to 100 - so with `Value` first, the number is
  clipped before the real range arrives and the two way binding then writes the clipped number back over the
  real one. It is silent, and it looks like the settings were read wrongly. Measured on the inverter settings
  tab: a peak power of 19760 W and a soft limit of 19760 W both reached the view model again as **100**, and a
  fixed tracker voltage of 600 V as 100. With the range first, all three survive. This is not only about bound
  ranges - a literal `Maximum="5000"` written after `Value` is set after it too - so the order is the rule for
  every slider, and no slider in these views has `Value` as its first attribute any more.
- **Cancel lines up with Apply, and does not move from tab to tab.** Apply belongs to a tab and Cancel to the
  dialog, so the button row of the dialog has to repeat whatever insets the content of a tab. Two things do: the
  padding the tab control puts around what is in it, which the row takes from the tab control itself
  (`Padding="{Binding #SettingsTabs.Padding}"`) rather than writing 12 out a second time, and the margin of 8 a
  tab view carries, which is the 8 the row already had. Measured at 700 wide: Apply and Cancel both end 20.0 from
  the right on the energy flow, inverter settings and Modbus tabs, and Cancel stays at 20.0 on the event log,
  which has no Apply. The scroll bar of a full tab does not come into it - `AllowAutoHide` floats it
  over the content instead of giving it room, so Apply ends 8.0 from the right of its scroller at one rule and at
  forty alike.

## The shell and its tabs

`Gen24SettingsDialogViewModel` is the `DialogBase`. Each tab is a plain `ViewModelBase` that the shell creates from
the snapshot and exposes as a property, and the view puts one `UserControl` per tab into a `TabControl`.

Three things a tab has to do:

- **Proxy `BusyText` to the shell.** A tab has no busy indicator of its own; the dialog does, through
  `MainViewModel.DialogBusyText`. Overriding `BusyText` to forward to the shell also means the guard in
  `TaskExceptionHandler` clears the indicator the user is actually looking at rather than a property nothing binds.
- **Proxy `ToastText` to the shell** as well, for the same reason: the toast is in the button row of the dialog,
  next to Cancel, because that is the only place with room for a sentence. A tab that keeps its own would have to
  squeeze it into the gap between its switches and its buttons, where the text wraps to four lines and drags the
  row open - measured at 124 px against 334 px.
- **Own its visibility rules.** Every `MultiBinding` to `Visibility` in the WPF views becomes a bindable property
  here - `IsRtuSlave`, `ShowAllowControl`, `ShowRestrictControl`, `ShowAllowedIp`, `ShowCommonSlaveSettings`.
  Avalonia has no `Visibility`, and [[ViewModelsForInteractionLogic]] wants the rule in the view model anyway.
  Those rules read properties of the settings model, so the tab subscribes to its `PropertyChanged` and re-raises.

## Initialize runs once

The body's `OnDataContextChanged` - `DialogView`'s, which every dialog body inherits - starts `Initialize`, and
**it fires again every time the dialog is re-attached** -
which happens whenever a message box has opened and closed over it, an error from a tab for instance. A settings
dialog stays open across that, unlike the login and message boxes that came before it, so `Initialize` guards
itself with a flag set before its first `await`. Without the guard the inverter is read again and the busy overlay
comes back up over a dialog the user is working in.

The guard stays needed where the dialog frame of `MainView` hosts the dialog, because one host presents whichever
dialog is on top. In a window of its own the body is never taken out of the tree, so `Initialize` runs once there -
the guard costs nothing and is what makes the two heads behave alike.

## The title comes from the caller

`DialogQueueItem` copies `Parameters.Title` at show time, so a title worked out after the snapshot arrives never
reaches the screen. `MainViewModel.Settings` builds it from the device's `DisplayName`, which is known at click
time. Do not try to refine it from `Initialize`. (A window follows `Parameters.Title` afterwards, but the dialog
frame does not, so the title still has to be right at show time.)

## What the user sees

Ported from the WPF dialogs deliberately, so the two apps behave alike:

- **Nothing changed:** the tab compares locally, `Settings.GetToken(loadedSettings).HasValues()`, and where nothing
  differs it puts up a **message box** (`Loc.NoSettingsChanged`, `Loc.Warning`, `WarningIcon`) and sends nothing.
  This is why the client registers `IGen24JsonService`: the models reach for it through `IoC` when they build a
  token. The check has to come **after** any derived value - the Modbus `Mode` and `InverterAddress` follow from
  what the user enabled, and they are part of what is compared.
- **Busy while saving:** `string.Format(Loc.SavingSettings, <group>)` - "Saving Modbus settings". A format, because
  every tab wants its own name in it.
- **Saved:** `Loc.SettingsSavedToInverter` in a `Toast` (`Controls/Toast.axaml`), five seconds then a one second
  fade, in the button row of `Gen24SettingsDialogView` rather than in the tab. `Toast.Text` binds two way and the
  control clears it when it has faded, so the same message shown twice appears twice - which is also what clears
  the shell's `ToastText` again. A `DispatcherTimer` rather than the `async void` + `Task.Delay` of the WPF
  original. Its colours are `ToastBackground` and `ToastForeground` from both theme dictionaries, not literals -
  the app is used in light and dark.

The switch for the dangerous group is `ToggleButton Classes="OnOff"`, the switch of this app, not a `ToggleSwitch`.
`Classes="OnOff Labeled"` is the same switch with its `Content` as a caption in front of it. The plain check boxes
of the WPF dialog stay check boxes.

A group box in a dialog has to set `Background="{DynamicResource DialogBackground}"`. The header of
`HeaderedContentControl.GroupBox` covers the piece of border line behind its caption with that brush, and the
default is the surface of the app, which is the wrong colour inside a dialog.

## Validation

The mechanism is [[Validation.Lifecycle]] - rules are attributes on the edited property, the settings report what
is wrong with them through `INotifyDataErrorInfo`, and `Styles/Validation.axaml` paints the frame and the tooltip.
`DisableAvaloniaDataAnnotationValidation` in `App.axaml.cs` must stay commented out for any of it to arrive.

What a settings tab adds:

- **A number is edited as text.** The tab keeps a `string` property per numeric field, because a text box never
  binds to a number - the rule and the reasons are in [[Validation.Lifecycle]]. `CopyFromSettings` fills them,
  `CopyToSettings` writes them back at the top of Apply, once the rules have passed.
- **An empty address is not an error.** Neither Modbus address is required: an inverter that is not a Tauro has no
  string controllers, and one can report no meter address either. An empty field ends up as null, and
  `GetUpdateToken` leaves a null out of the delta altogether - so emptying a box never clears the value on the
  inverter, it only stops the dialog having an opinion about it. A field that really were required would need
  `AllowEmpty = false` **and** the `ValidateAllProperties()` that ends the reset; see [[Validation.Lifecycle]] for
  why the setter alone is not enough.
- **Apply asks the settings and the tab.** `Settings.GetErrors()` covers what the check boxes and combo boxes
  wrote, `GetErrors()` on the tab itself covers the text of the boxes; both validate through the same rules, and
  together they fill the `ItemList` of a `PleaseCorrectErrors` message box. Nothing is sent. No visual tree walk,
  nothing handed over from the code behind.
- **A refused field the user cannot see must not stop them saving.** `RestoreRefusedFieldsThatAreHidden` puts such
  a field back to what the dialog read from the inverter, using the same visibility properties the view binds to -
  `ShowAllowedIp` for the IP address, `ShowCommonSlaveSettings` for the two addresses. Add to it when a tab gains a
  field that can both be refused and be hidden. The WPF dialog reached the same end by walking the visual tree and
  reflecting over the binding to find the property behind the box.
- **Undo is `Reset`**: a fresh clone of the settings the dialog started from, and every text property re-filled
  from it. Unconditional, whatever the boxes hold. A successful Apply runs the same `Reset` after moving
  `loadedSettings` on, so Undo afterwards goes back to what was written - and a `0200` the user typed reads `200`
  once it has been saved.

## While the settings are still being read

The tabs are up from the start - the dialog is **not** gated on `IsLoaded`, or it would open as a bare title bar
with nothing for the busy animation of the frame to sit over. The `TabControl` carries a `MinHeight` for the same
reason. A tab whose content depends on the snapshot stays in place while it is read and is dropped afterwards only
where the inverter has nothing for it: that is what `ShowModbus` is, `!IsLoaded || Modbus is not null`. Gating such
a tab on the payload alone makes it appear a second or two after the dialog opened.

## The energy flow tab writes two things, separately

`Gen24SelfConsumptionViewModel` is the port of `SelfConsumptionOptimizationViewModel`. Two things go from it to
the inverter, and they go one at a time because the inverter takes them that way: the battery settings as a delta
(`PUT {id}/settings/batteries`) and the time of use rules as a whole list (`PUT {id}/settings/timeOfUse`). Either
can be the only one that changed. The settings go first - they are a delta, so a failure there leaves the inverter
as it was, and stopping before the rules keeps the two from being half applied in the other order.

**The check box under the rules, "Allow charging during derating", belongs to the second of the two** (see
`softTimeOfUse` above). It is only there where the snapshot says the firmware knows it. The tab sends it only where
the user moved it, and otherwise sends nothing for it, so the server keeps what the inverter holds at that moment
and a dialog that was open for a while cannot undo somebody else's change. Its caption and tool tip are our own
resources: the inverter has the caption in English and German only. `Gen24TimeOfUseApiTests` drives this tab
through the real web client and controller against a fake inverter.

**Every box is paired with a slider, and that pair is the whole difficulty of this tab.** The box is a `string`
with the rule on it, because the user types into it; the slider is a `double`, because a slider cannot produce a
value out of range. They are two views of one number, so:

- One `Guard` stops them chasing each other. Whichever is written first does the writing, and the change it
  causes in the other is ignored.
- Text a rule refuses moves nothing. A half typed number is not a position, and a slider jumping about while a
  box is being filled in would be worse than one that waits.
- **A load writes both halves explicitly** rather than leaving it to the change handlers. That was the bug the
  tests found first: `CopyFromSettings` set the sliders, the handlers saw the guard closed, and every box came up
  empty - so the whole tab reported "must not be empty" the moment it opened.
- The state of charge pair may not cross, so moving one takes the other along; and because that happens inside
  the guard, the other one's box has to be written by hand there.

Two sign conventions come from the inverter and are worth stating once: it keeps **one signed number** for grid
power (negative means feeding in, which the tab shows as a switch and a positive number), and it keeps the
charging power from the house as a **negative** number, because to the battery that is power flowing the other
way. `CopyToSettings` is where both are put back.

The charging sources are one combo box standing for two flags, because only three of their four combinations mean
anything - the grid without the house is not something the inverter offers. A battery that may be charged from
the grid is charged from the house as well, and the inverter does not always say so, so that is fixed up on the
way in.

The tab is **two columns with the schedule across the foot of them**, which is how the WPF window is laid
out: the groups are short and wide, and stacking all six made the dialog a tall thin ribbon. Measured against
the WPF window at 1050 by 1000, this comes to 1060 by 1000 with the same groups in the same places.

Three things about the density of this tab were measured rather than guessed, and two of them are in
`Styles/CompactForms.axaml` because they are true of any dense form:

- **A text box does not centre its text**, it gives it a line box of its own inside the padding: with a padding
  of `6,1` the number in the box sat 2 pixels above the caption beside it. `Padding="6,0"` with
  `VerticalContentAlignment="Center"` puts them on the same line - measured at exactly the same offset.
- **A radio button cannot be told to be shorter**, for the same reason as a check box: the Fluent template puts a
  fixed height on a grid inside itself, and a value set in a template beats a style setter. Measured at 32
  against the 22 of a check box, so it is scaled in a `Viewbox` with the same numbers - which is what makes the
  two match.
- **A slider is sized by resources, not by styles or a Viewbox.** A Fluent slider comes out 50 pixels tall with a
  20 pixel disc for a thumb, and neither figure takes styling, because both are set inside the template where a
  local value beats a setter. A `Viewbox` is no help either, though it is what saves the check boxes: it measures
  its child unconstrained, and a slider asked for its natural width answers 20 pixels, which the box would then
  stretch twentyfold. What the template does read is a handful of resources, and those can simply be given
  different values - `SliderHorizontalHeight`, `SliderHorizontalThumbWidth`, `SliderHorizontalThumbHeight`,
  `SliderTrackThemeHeight`, `SliderPreContentMargin` and `SliderPostContentMargin`, in `Styles.Resources` of
  `CompactForms.axaml`. Measured: 18 pixels tall with a round 14 pixel thumb, against 50 with a 20 pixel one, and
  the track now starts 3 pixels below the box whose number it sets rather than 19 - a top margin of 2 plus
  the pixel of slack the template leaves. **The thumb is round because
  the two thumb resources are the same number**, and 14 is what the dot of a radio button comes to once its
  `Viewbox` has scaled it, so a slider and a radio button look like they belong to the same form.

The rest, in the order it matters:
The rules are **a row of controls each, not an editable grid**. Every time and every power is a text box with a
rule on it, and a grid cell that has to be clicked into before it becomes one hides both the value and the error
until then. `Gen24ChargingRuleViewModel` is one row. What no single field can see - a rule that ends before it
starts, two rules that contradict each other - is in `Problems()` alongside the field errors, which is what Apply
asks and what the tests ask. The header of the schedule and the rows under it are separate grids, so their
columns are tied together with `SharedSizeGroup` inside a `Grid.IsSharedSizeScope` rather than by giving both the
same numbers and hoping.

Each heading stands over its column the way the column sits under it, and all of it was measured to within 0.1 of
a pixel. Two of them were measured against the wrong thing first, and both are worth knowing:

- **A combo box shows its text 8 pixels in**, which is its padding, and the heading needs the same indent to
  start where the words do. A combo box also has an *empty* text block in its template for the placeholder, at
  the very left edge; lining the heading up against that one says everything is perfect while it plainly is not.
  The visible text is the one with something in it.
- **A check box with no content is still laid out as though it had some.** Fluent gives one a box of 20 and a
  content presenter 8 to the right of it, whatever it is showing, so centring the control leaves the box 4 to the
  left of centre - which is what made the day boxes look wrong under their letters. That 8 is not a resource, the
  way the metrics of a slider are: it is a margin inside the template and nothing styles it. The `NoContent`
  class in `CompactForms.axaml` takes it off the layout with a negative margin instead, which leaves the control
  alone and tells the layout what the box actually occupies. It also took the days column from 140 pixels to 98.

**The days are named once, in the heading**, and the boxes under them carry no letters: seven headings over seven
boxes says the same thing in a fraction of the width - the column measures 126 pixels, 18 to a day, where a box
with its own letter beside it needed a gap inside the pair and a wider one between the pairs to read correctly at
all. Both the heading and the row are a `UniformGrid` of seven, so a letter stands over its box without the two
having to agree on any measurement: measured at 0.1 of a pixel across all seven. Each box keeps the name of its
day as a tool tip, because a box on its own says nothing once the heading has scrolled out of sight - and that
name comes from `CultureInfo.CurrentCulture` through `Misc/WeekdayNames`, not from the resource files: a weekday
is not a term of this application that anybody has to translate, and .NET knows all of them. Measured with no
resource entry anywhere: Montag, glindesdi, and Määntig for `gsw-CH`.

**The culture, not the UI culture.** This one was got wrong once and corrected by the developer, so it is worth
the paragraph. The UI culture is what the resource files follow, and a day name is a word on the screen like any
other, which is the argument that lost: the method that answers it, `GetDayName`, lives on `DateTimeFormat`, next
to the date and number formats, and those follow the region. This repo is worked on a machine that reports a
culture of `gsw-CH` and a UI culture of `en-US`; taking the names from the UI culture there produced English days,
and the report was "I get the weekda in english. I expected gsw." Somebody who has set their region to
Switzerland is asking for Swiss days, whatever language their Windows menus are in. Measured through the view with
the two set apart: region `gsw-CH` with display language `en-US` gives *Määntig, Ziischtig, Mittwuch, Dunschtig,
Friitig, Samschtig, Sunntig*, and region `rm-CH` with display language `de-DE` gives *glindesdi, mardi, mesemna,
gievgia, venderdi, sonda, dumengia*.

The single letters of the heading stay in the resource files, and the framework itself is the argument: its short
names give `D` to `Ziischtig`, which begins with a Z, and `G` to both `glindesdi` and `gievgia`. Which letter to
use when two days collide is a matter of judgement, and the resource files make it deliberately.

The row itself carries **no** tool tip. It used to carry `RuleTooltip`, which says to use the right mouse button
to add and delete rules - true of the WPF grid and its context menu, and nonsense here, where there is an Add
button under the schedule and a cross at the end of every row. The resource stays, because two views of
FroniusMonitor still use it.

That cross at the end of a row is `i:CrossIcon`, a drawn shape, and not the character `✕`. The character was what
the row had first, and it is not in Inter: right on the desktop, an empty box in the browser, which is the only
head with no system font to fall back to. [[PlatformHeads.Lifecycle]] has the rule and the reasoning. Measured
after the change: the button is 28x16 in a row still 32 tall, the same height as the text boxes beside it.

Two pixels either side of every day, in the heading and in the rows alike, keeps each one centred and puts 4
between neighbours - measured at 4.2, the fifth of a pixel being what the Viewbox scaling leaves.

**`ITabHost` is why this tab can be tested.** A tab needs the dialog only for its busy text and its toast; taking
an interface for that instead of `Gen24SettingsDialogViewModel` means a test can build one without `DialogBase`
reaching into the static injector for `MainViewModel` and the whole client behind it.
`HomeAutomationServerTests` references the client project for exactly this, and starts no Avalonia application: a
view model is a plain object and nothing there creates a control. The Modbus tab still takes the dialog itself and
could move over the same way.

## The inverter settings tab writes three things, separately

`Gen24InverterSettingsViewModel`, ported from `InverterSettingsViewModel` of the WPF app. Three groups, and each
of them is its own endpoint: what the system is called and how it keeps time, the string trackers, and the export
limits. `Apply` works out the three deltas with the same functions the server will use again, and sends only the
groups that actually changed - so a changed system name does not rewrite the trackers. It stops at the first
failure, which leaves the groups before it written and nothing half applied inside a group.

**A tracker is a child view model**, `Gen24MpptViewModel`, one per tracker, with one view used twice. An inverter
has one or two of them and both are edited identically; the only difference is that every value is a channel of
its own - `PV_MODE_MPP_01_U16` against `PV_MODE_MPP_02_U16` - so the captions are built from the index and come
from the view model rather than from the localization markup extensions the rest of the tab uses. Those
extensions take a constant, and these keys are not.

- **The captions of a tracker that stand beside a box carry their own colon**, because they cannot go through
  `{l:Config 'key', ':'}`. The ones that label a combo box do not.
- `ShowDynamicPeakManager` and `ShowFixedVoltage` follow the power mode: a tracker that finds its own working
  point has a peak manager, one that is told where to sit has a voltage, and one that is off has neither.
  Measured through the view: two combo boxes and one box in `Auto`, one and two in `Fix`, one and one in `Off`.
- The tracker views are hosted in a `ContentControl` and found by the `ViewLocator`, not written into the view.
  With the view in place and a `DataContext` of null, an inverter with one string would show an empty group box;
  as a `ContentControl` the visibility is a property of the tab, which knows whether the tracker exists.

**The three export limits are one order** - the soft limit at or below the hard one, the hard one at or below the
peak power both are read against - and moving any of them takes whichever of the others is in its way with it.
Refusing the drag would be a worse way to say so. Only what is in the way moves: a limit raised to 7800 under a
peak of 8000 leaves the peak alone.

**What only a technician may change is not shown at all.** The trackers and the export limits are refused by the
inverter under its `customer` login, and the WPF app asked its own connection about that. A client here never
logs in to the inverter, so the server answers for it: `Gen24SettingsSnapshot.IsInverterTechnician`. Offering the
fields and letting the inverter refuse the write is a worse way to find out.

**One deliberate difference from the WPF dialog**, in `CopyToSettings`:

- A limit that is switched off is sent as a zero, and switching export limiting off switches both limits off -
  that part is the same. But **the peak power reference survives it**, where WPF replaces the whole
  `Gen24PowerLimitSettings` with a new one and takes the reference to zero with it. The reference is what the
  inverter's display reads a limit against, not a limit itself, so switching limiting off is no reason to forget
  the size of the system. WPF does this through `Gen24PowerLimitSettings.WithLimitingOff()`, which keeps
  `HasExportLimit` and `IsProtectionLimitEnabled`, so its next write still goes where the inverter wants it.

Since 2026-10-19 the WPF `Apply` builds its power limit delta with `Gen24PowerLimitSettings.GetToken` as well, and
only adds its connected inverters to `exportLimits`. Before that it built its own copy, which sent
`displayModeSoftLimit` unconditionally - so it wrote the power limits on every Apply - and would have needed the
1.42.9-1 keys a second time.

The time zone and the clock are behind the danger switch and are put back when it is switched off again, the same
rule as the energy flow tab: an inverter whose clock is wrong times the charging rules of that tab wrong.

## The event log tab reads itself, when it is looked at

The event log is the one tab that does not come out of the snapshot. `Gen24EventLogViewModel` fetches it through
`GET {id}/events` the first time the tab is actually on screen - `TabItem.IsSelected` is two way bound to
`IsSelected`, and the read fires from its setter - and keeps it from then on. A log of a few hundred entries is its
own request to the inverter, and most visits to this dialog are to change a setting rather than to read it. The
fetch runs through `TaskExceptionHandler`, because nothing awaits it: an escaping exception would take the app
down.

**What an event code means is localized on the client, never by the server.** The description lives in a
translation file on the inverter, so the server would answer in whatever language it happens to run in. The client
has already downloaded those files in its own language, and `IGen24LocalizationService.GetEventDisplayName` is the
lookup; the tab writes the result into `Gen24Event.Message`, which is `[JsonIgnore]`d for exactly this reason.
FroniusMonitor fills the same property from its own `IGen24Service.GetEventDescription`. See [[DeviceJson]] for
what that property used to do and why `GET {id}/events` could never answer while it did it.

`Code` and `Description` are captioned by the inverter's own `EVENTLOG.*` strings through the `{l:Ui '...'}`
markup extension, the way FroniusMonitor captions them; the other four column headings are in the resx.

This is the only view in the client that uses `Avalonia.Controls.DataGrid`. It is a separate package, and its
theme is not part of `FluentTheme`, so `App.axaml` includes
`avares://Avalonia.Controls.DataGrid/Themes/Fluent.xaml` as well. Four things about it are worth keeping, all of
them measured in a headless probe rather than guessed:

- **No `ScrollViewer` around it.** It scrolls and virtualizes itself; wrapped in one it gets unlimited height and
  lays out every row it has. It shows its own scrollbars instead, `Auto` in both directions.
- **`FontSize` has to be said, not inherited.** The DataGrid theme sets it on `DataGridCell`, and a theme value
  beats what the dialog hands down: the cells came out at 15 while the headers, which do inherit, were at 12. The
  `DataGridCell` rule in `Styles/CompactForms.axaml` is where that is fixed, together with the row height - 18
  pixels against the 32 Fluent draws. The grid's density lives there and not in the view, because it is the
  density of the dialog and nothing about it is specific to the event log.
- **The padding of the cell is the whole inset, and `CompactTextColumn` is what makes that true.**
  `DataGridTextColumn` puts `Margin="12,0"` on the `TextBlock` it generates, *inside* the cell padding: measured,
  the text began 20 pixels in while the severity column, whose content the column does not generate, began at 8.
  A style cannot undo it - the margin is a local value on the instance and beats a setter, the same reason the
  check boxes are scaled in a `Viewbox` - so the column type clears it in `GenerateElement`. It carries a
  `FontFeatures` property for the same reason: the base class hands a column's `FontFamily`, `FontSize`, weight
  and style to the text it generates but not the features, and **the two timestamp columns ask for `+tnum`** -
  they are the only place in the grid where digits stand one under another. Measured in Inter at 12 point:
  `11:11:11` measured 51.0 against 65.0 for `00:00:00` in the same column, and with the feature both measure
  67.0. Nothing else in the grid asks for it; see [[PlatformHeads.Lifecycle]] for why it goes on numbers rather
  than on the application. The severity icon is
  14 wide for the same reason: it is the height of a line of 12 point type, so a row with an icon is no taller
  than one without.
- **There is no `AlternatingRowBackground`** the way the WPF grid had. A `DataGridRow:nth-child(2n)` style does it,
  against a faint `AlternatingRowBackground` brush that is in both theme dictionaries.
- **Every column sizes to its content, and not one of them is a star.** `ColumnWidth="Auto"`, no `Width` on any
  column. A star column absorbs whatever width is left over, so the row always comes to exactly the width of the
  grid and the horizontal scrollbar can never appear however long the descriptions are - which is why the
  description column is not one. With all of them on `Auto` a wide log is wider than the dialog and scrolls, at
  `MaxWidth` (1024) as much as below it. The cost is a ragged right edge on a log of short entries, which is what
  the WPF grid did too.

## The Wattpilot dialog is one Apply, and its numbers are `NumberField`s

`WattPilotSettingsDialogViewModel` is the frame, `WattPilotSettingsViewModel` is every tab at once - the port of
the WPF `WattPilotSettingsView`, six tabs, some sixty fields. It differs from the inverter dialog in three ways
that follow from the device (the rest - `ITabHost`, the toast, the density, `Classes="Wrap"`, `Danger` as a class -
is the same):

- **One Apply for all tabs**, in the button row of the *dialog* beside Cancel, with Undo and the danger switch: the
  charger takes settings one key at a time and there is no group for a tab to write on its own. The tab view
  holds only fields.
- **Nothing is read when it opens.** The client already holds the live charger, kept current by the deltas the
  server pushes; the dialog clones it twice, `loaded` and the edited `WattPilot`, and Apply sends **both** over
  the hub so the server writes what differs between them - against what the dialog started from, not against the
  live device, so a value the charger changed by itself meanwhile is not written back. "Nothing changed" is
  `WattPilot.ChangedSettings(loaded).Count == 0`, the same comparison the server makes again.
- **Every number is a `NumberField`**, a class of its own: a box (`Text`, a string with the rule on it) and a
  slider (`Slider`, a double) kept in step by one guard, the pattern the energy flow tab spells out per pair,
  which this dialog could not carry thirty times. The rule is an *instance* of one of the `Fronius/Validators`
  attributes handed to the constructor - the limits differ per field, and an attribute cannot be parameterized
  per instance - so `NumberField` reports through `INotifyDataErrorInfo` itself rather than through
  `ObservableValidator`, whose validation only knows attributes on properties. Same rules, same words; see the
  note in [[Validation.Lifecycle]]. `Controls/NumberSlider.axaml` is the matching control - caption, box, unit and
  slider - and takes the field through a `Field` property rather than as its `DataContext`, so `IsVisible` and
  `IsEnabled` on it still bind against the view model that owns the field. A valid number outside the slider's
  own range (the rule may allow more than the slider offers) pins the slider at its end **and is clamped before
  it is written**, or the slider would coerce and write the clamped value back over what the user typed.
  Ranges that follow another field - the maximum current follows the absolute maximum of the DNO tab, the way the
  WPF sliders were bound to the device's limits - are `Minimum`/`Maximum` set from `FollowLimits`.

Hidden refused fields are restored from a table (`FieldBinding`: the field, how to read it from a `WattPilot`,
when it is visible) that also does the loading, so the list of what is on which tab exists once. The links -
charging log, configuration PDF, the cloud API - go through `IUriLauncher` (Avalonia's `ILauncher` behind
`TopLevel`), never `Process.Start`: the browser head has no process to start and iOS opens links its own way.

**The DNO tab's three groups sit in a `WrapPanel`, not in three star columns.** Its delays carry the longest
captions of the whole dialog, and in an equal third of 1024 they were cut off mid-word (the developer's screenshot).
In a `WrapPanel` every group is exactly as wide as its widest row - measured: a group's desired width is its widest
`NumberSlider` plus the group's padding, and no caption is clipped - and the third group moves to a row of its own
where the three do not fit. The headless probe measures text at roughly twice its real width, so at 1000 pixels it
shows all three stacked; at real metrics they come to about 900 and sit side by side.

The scanned WiFi tab shows the signal as the same `WifiControl` bars the dashboard draws for the charger's own
connection - a `DataGridTemplateColumn` with `SortMemberPath="WifiSignal"`, the dBm as the icon's tooltip, 16x14 so
the row stays 18 pixels - and `CompactTextColumn`s for the rest. Not ported: the WPF row tooltip with the ciphers.

## Never a BindableCollection on the server

`BindableCollection` demands a `SynchronizationContext` and throws `ThreadStateException` without one, and a
request thread has none. Anything the server parses returns plain lists - `Gen24ChargingRule.ParseList` next to the
`Parse` that the WPF app still needs. There is a test for it, because the difference is invisible until it runs off
a UI thread.

## The server's own settings

Since 2026-11-28 the Settings menu also carries the server itself (`SettingsMenuEntry.Server` beside
`SettingsMenuEntry.UserManagement`, one class for both, told apart by instance): everything in the server's
`Settings.xml` that is setup, in one dialog whose Apply is one write because the file is one write.

- **Over https, whole, Administrator in both directions.** `GET`/`PUT api/Settings` carry the whole
  `ServerSettings` (`Fronius/Models/WebApi`), passwords in clear, which is why even the read wants
  `Administrator`. `ServerSettingsMapper` on the server is the one place that knows both shapes; a field added to
  the file is added there once for both directions.
- **Two things are not in it, and a write keeps them:** the users (the user management dialog owns them, through
  `api/Identity/users`) and, while its section stays, the Toshiba Azure device id and session, which are the
  server's state rather than setup. Switching a section off in the dialog removes it from the file, state
  included - that is what the switch means.
- **The Toshiba session is kept only for the account it belongs to** (`ToshibaHvacSettings.IsSameAccountAs`: user
  name and address, neither by case, the address without a trailing slash; a new password is still the same
  account). Until 2026-11-28 it was kept whatever account the dialog wrote, and because the service uses a stored
  session without logging in, and Toshiba's last for months, the server would have shown a new account the old
  one's air conditioners after the restart. The Azure device id stays regardless: it names the installation.
  The same rule guards `ToshibaHvacSessionStore`: the collector starts again on a changed account a moment after
  the write, but a login that was under way is the old account's and may finish in between, so the store does not
  put it into the file (nor a Toshiba section back into it). It asks the collector's `IOptionsMonitor` for that
  connection, whose value is built again only when the collector is told to start again. `ToshibaHvacSessionStoreTests`.
- **Saving takes effect while the server runs (since 2026-12-07); only the listen addresses wait for a restart.**
  The whole mechanism is in [[ServerSettings.LiveReload]]. For the dialog it means: `PUT api/Settings` answers a
  `ServerSettingsWriteResult` (it used to answer `true`) - `Changed`, `RestartRequired` and `Failures`, all in
  `ServerSettingsSections` flags - and Apply acts on it. Failures (a service that could not start on its new
  settings, a Modbus port that is taken) are listed in a message box and **the dialog stays open** so they can be
  corrected; a restart is offered only when `RestartRequired` is not empty, naming the sections; otherwise Apply
  just closes. Client and server have to be updated together: an old client reads the new answer as a failed
  `bool`.
- **The restart question is one method, `ServerRestart.AskAndRestart`**, called by the dialog and by the hint of
  the main view (`MainViewModel.RestartServerCommand`). `ServerRestart.Describe` names the sections by the
  captions of the dialog's tabs and group boxes, so what a message lists can be found again in the dialog.
  `POST api/Settings/restart` answers, then stops the application a second later, and whoever runs it - Docker
  with `restart: always`, a service - starts it on the new file. Where nothing restarts it, the offer is a
  shutdown, and the question says so. Exit code 75: see [[ServerExitCodes.LifeCycle]].
- **`ServerSettingsMapper.ApplyTo` never writes into a section, it replaces it.** The running services hold the
  section objects their options were built with, and a request or a polling round that is under way must see
  either all of the old values or all of the new ones. Until 2026-11-28 the mapper wrote into `Authentication`
  and `ToshibaHvac`, and the server ran on half of each file. Now every section is a new object; the Toshiba one
  takes over the Azure device id of the old one, and its session for the same account. Measured by
  `ServerSettingsTests.A_write_leaves_the_sections_the_running_server_holds_as_they_were`. The options see the
  new objects when `SettingsChangeTracker` has them built again, which is what `ServerSettingsService.WriteAsync`
  does after the save.
- **A write the server refuses changes nothing.** `ServerSettingsMapper.Validate` asks what can be asked without
  starting the server (the Modbus listen address parses, the polling intervals are longer than zero, a mapping's
  phase is 1 to 3, a listen URL is one Kestrel can take - wildcard hosts included, which no `Uri` parses) and the
  controller answers 422, before anything else happens. The dialog asks the same things first, through the rules
  on its text properties plus the address and the listen URLs it reads by hand - the URLs through
  `ServerSettings.IsListenUrl` (`Fronius/Models/WebApi`), the one check both sides call; a switched-off section is
  not asked, because its fields are disabled and an error there could not be corrected. Own errors are collected
  **per property**: a refused field does not always name itself in its validation result, so filtering
  `GetErrors()` by member name let a hidden section's error through - measured by `ServerSettingsViewModelTests`.
  A refusal is a `ServerSettingsRefusedException`: its `Message` is in the language of the request, for the
  dialog, its `LogMessage` the same resource in English, because the log is English whoever asked. The controller
  used to log the localized text.
- **The validation cannot catch everything that locks the server out, so a write keeps the file it replaces.**
  A listen URL the Docker port mapping does not forward, `https` without a certificate, a Modbus address that is
  not the machine's all pass (a Modbus port that is taken is reported by the write itself now, as a failure of
  that section), and after the restart the server is either unreachable or
  dies at start - `restart: always` then restarts it into the same failure, and the dialog can no longer reach it
  to undo the write. So `SettingsController.SetSettings` calls `Settings.BackUpAsync` after the validation and before
  the write: the file on disk is copied to `Settings.xml.bak`, next to it where a file may be created there,
  otherwise into `SqliteStoreBase.HistoryDirectory`. In the Docker image it is always the latter - only
  `Settings.xml` itself is mounted into `/app`, which belongs to root, and the server runs as `app` - and that is
  the folder the Docker host mounts, so the copy lands on the host. The way back is copying it over `Settings.xml`
  on the host. A write that cannot make the copy is answered with 500 and changes nothing. Only this endpoint backs
  up: every other save writes state the server manages itself, and the save at every start would replace the
  last file known to run with one that perhaps never did. A refused write leaves the copy alone (hosted test).
- **The polling intervals are typed as seconds**, decimals allowed, under `MinMaxDouble` like every other number.
  They used to be typed as a `TimeSpan`, and `TimeSpan.Parse("5")` is five *days* - which the server accepted,
  because all it asks is "longer than zero".
- **The five lists are `EditableList<T>`s, shown by one `EditableListEditor`** (`Controls`): the rows, Add and
  Delete, and the selected row in the editor template the view hands it. The control binds through
  `IEditableList`, because markup cannot name a generic type, and shows each row by `DisplayName` through
  `DisplayMemberBinding`. **Without that binding a row keeps the text it arrived with**: Avalonia's default item
  template reads `ToString()` once, when the data context arrives, not when a property of the row changes - a
  connection added as "http://" stayed "http://" however much URL was typed. `EditableListEditorTests` measures
  it headless, and fails without the binding.
- `Settings.Save` now updates the password checksum of **every** connection, Gen24 and WattPilot included. Before
  this dialog nothing wrote their passwords but a text editor, and a checksum left stale reads as a password
  nobody set.

## Still open

- **All four tabs are ported.** What is *not* here from the WPF window is the multiple inverter setup - the list
  of connected inverters, its Add and Refresh, and the `staticControlledDevices` and
  `autodetectedControlledDevices` those wrote. The developer removed it from the WPF view first (commit
  `0d021a8`), so the port never had it. `Gen24ConnectedInverter`, `IGen24Service.GetConnectedDevices` and the
  cluster mode check box that turns the feature on are all still there, so it can come back as a piece of work of
  its own rather than being reconstructed from a deleted view.
- **`ConverterCulture`** has no counterpart in Avalonia's `Binding`, and `ValidationBinding` of the WPF app sets
  it. It does not matter for the fields ported so far - whole numbers and an IP string - but it will for anything
  with a decimal separator.
- **The role lockout** above.
- The busy texts of this dialog are translated into every language the app has; `rm` and `gsw` are worth a native
  reading. See [[Localization]] for how the resource files are kept.
