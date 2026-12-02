---
paths:
  - HomeAutomationServerTests/UnitTests/Avalonia/**
  - HomeAutomationServerTests/HomeAutomationServerTests.csproj
  - HomeAutomationClient/HomeAutomationClient/HomeAutomationClient.csproj
---

# Testing the client's windows and controls (headless Avalonia)

Since 2026-09-15 the presenters, the dialog windows and the zoom are tested with **real windows on the headless
platform**, in `HomeAutomationServerTests/UnitTests/Avalonia`. They were a throwaway console probe before; the
developer asked for them as tests that run with every build.

## How a test is written

```csharp
[Collection(AvaloniaCollection.Name)]
public sealed class SomethingTests
{
    [Fact]
    public Task It_does_the_thing() => HeadlessAvalonia.RunAsync(async () =>
    {
        HeadlessAvalonia.Reset(services => services.AddSingleton<IDialogPresenter>(presenter));
        …
        await HeadlessAvalonia.SettleAsync();
        Assert.Equal(2, HeadlessAvalonia.Windows.Count);
    });
}
```

- **`RunAsync` is not optional.** Everything Avalonia does has to happen on its UI thread, and xUnit starts a test
  on a pool thread. The body goes to the dispatcher and the returned task carries assertion failures back.
- **`SettleAsync` after anything that changes the tree.** Layout, showing and closing are queued work, so an
  assertion straight after the call that caused them reads the state from before.
- **The desktop head is `HeadlessAvalonia.StartDesktopAsync()`** (a `WindowPresenter` behind both presenter contracts, a
  transient `TestPage`, a main window titled "main"; `presenter` and `register` for a test that needs more, as
  `AppMenuBarTests` does for its `MainViewModel`). `HeadlessAvalonia.WindowOf(title)` finds a dialog's or a page's
  window and `HeadlessAvalonia.ShowPageAsync(presenter, title, configure)` opens a `TestPage` in one and settles. Do not
  write a `StartAsync` of your own in a test class - two near-identical ones were merged on 2026-12-02.
- **`Reset` at the start of a test.** The session is one for the whole run, so windows outlive the test that
  opened them; `Reset` closes them and puts a fresh container behind `IoC`. A test that forgets it sees the
  windows of whatever ran before - which is exactly how the smoke test failed once the suite grew.
- **That container is built on `TestInjector.CreateServices()`, never from an empty collection.** `IoC` is one
  for the process and the hosted server tests run beside these. `IdentityController` reads
  `IoC.Get<IAesKeyProvider>()` into a static field the first time a login arrives, and a container without one,
  in place at that moment, leaves every login of the run answering 500. That is how adding the power flow page's
  tests - one second more of Avalonia tests - made fifteen user management tests fail on 2026-09-16, though each
  passed alone and all passed on `dev`. Since the fix the whole suite also passes with `--parallel none`, which
  had 123 failures before: the same container swap had been breaking the Gen24 tests whenever the Avalonia
  collection happened to run first.
- **Every such test belongs to `AvaloniaCollection`**, which is defined with `DisableParallelization`. Windows,
  the focus and the container are global to the session; two tests at once would see each other's.
- **`HeadlessTestApplication` is not the client's `App`, but it borrows from it.** The styles
  `Styles/DetailViews.axaml`, because what that one does - where the gauges of a detail view get `ColorAllTicks`
  from - is under test, so the real file is included rather than a copy, and `Styles/Buttons.axaml` before it (as in
  `App.axaml`, since 2026-12-02), so that the switches of `DisplaySwitches` are the app's `ToggleButton.OnOff` and
  not plain Fluent toggles: the bar tests measure their height and where they wrap, and the real switches are far
  wider - at 640 they already stand in three rows, which is why the bar tests open "wide" at 1600. The other styles of
  `App.axaml` are not included; nothing under test needs them. And the **palette**: `Initialize` loads
  the client's `App` purely to copy its `Resources.ThemeDictionaries` across, entry by entry into a dictionary of
  its own, because a `ResourceDictionary` belongs to one owner. Without it every detail view throws
  `KeyNotFoundException` on the variant, since `ApplicationExtensions.GetResource` reads
  `Application.Current.Resources.ThemeDictionaries[variant][key]` **directly** - a merged dictionary would not be
  seen, and that is also why the palette cannot simply be moved out of `App.axaml` into a file both could include.
  Loading that `App` runs its XAML and nothing else: it never becomes `Application.Current`, so its theme handler
  never fires and it builds no container.

## The two traps, both of which cost a round

- **`HeadlessUnitTestSession` is not used.** It brings a lifetime of its own that has no windows, so
  `IClassicDesktopStyleApplicationLifetime` is null, `WindowPresenter.ActiveWindow` finds nothing and there is no
  list of open windows to assert on - the tests would be about something other than the desktop head. The session
  here is built the way the real head builds one: `AppBuilder.Configure<HeadlessTestApplication>().UseHeadless(…)
  .SetupWithLifetime(new ClassicDesktopStyleApplicationLifetime())`, on a thread of its own that then runs
  `Start`.
- **The class needs an explicit static constructor.** With only field initializers a class is `beforefieldinit`,
  so the runtime may put initialization off until a static **field** is read - and `RunAsync` reads none. Avalonia
  was then never started, the posted work sat in a dispatcher with no loop behind it, and the run hung with no
  output at all. The same section must also never read a static of that class from the new thread while the
  initializer is running, or the two deadlock; everything the thread uses is a local.

## Animations run on real time

`AvaloniaHeadlessPlatform.ForceRenderTimerTick(n)` does **not** move an animation on by `n` frames. The animation
clock reads the real time, and a forced tick only makes it look: 90 ticks in a row, meant as the whole 1.5 s of the
battery's pulse, barely moved the colour: from Gold `#FFD700` to `#FED610` on its way to `#0088B2`. A test that
wants an animation to have run lets real time pass between two ticks - `EnergyStorageControlTests` ticks, waits 300
ms and ticks again - and then asserts a range (somewhere between the start and the end of the key frames), never an
exact value, because how far the animation got depends on the machine. `GaugeDialTests` does not need any of this,
because setting the switch recomputes without the animation.

## The project runs everywhere, and these tests run in the cloud

`HomeAutomationServerTests` targets plain `net11.0` (`net10.0` until 2026-11-16) and references no WPF, so the
whole suite - these headless Avalonia tests included - runs on Linux and in Claude Code on the web. They do: 559
passing in about nine seconds there on 2026-09-16, with no display and nothing installed beyond the SDK; 607 by the
end of that day.

It was not so until that day. The project targeted `net10.0-windows7.0` and referenced `FroniusMonitor`, so
`dotnet test` in the cloud ended in `No frameworks were found` and `Zero tests ran` - and that reads exactly like
a project whose tests cannot be discovered, which is the trap `CLAUDE.md` warns about for a different cause.
`Microsoft.WindowsDesktop.App` exists for Windows only; no package and no egress rule can change it. What fixed
it was moving `SettingsBase` and `RegexRuleAttribute` back to `Fronius` and putting the two system tests that
drive the WPF app's own services into `FroniusMonitorTests` - see [[Fronius.SharedLibraryBoundary]].

**`FroniusMonitorTests` is the Windows-only one**, and it refuses to build off Windows with error `FMT001`
rather than failing obscurely later. `-p:VerifyOnLinux=true` compiles it anyway, without running anything, which
is worth doing from the cloud after moving a type out of `Fronius`: that check caught a missing `global using`
the day the project was written.

That reference brings a build trap of its own: **`<BuildInParallel>false</BuildInParallel>`**, here *and* in
`FroniusMonitor.csproj`. Neither on its own is enough, and this is the project it bites, because it builds the
server, the client and the WPF app side by side. See [[Fronius.SharedLibraryBoundary]] for what races and for
the numbers.

## Internals

`HomeAutomationClient.csproj` has `<InternalsVisibleTo Include="HomeAutomationServerTests" />`, which CLAUDE.md
allows for a test project. It is needed because `IUpdateService` declares an **internal** event, so
`FakeUpdateService` could not be written without it - and a `DispatchProxy` over that interface fails for the same
reason, which is worth knowing before trying one.

## What the tests cover

| Class | What |
|---|---|
| `WindowPresenterTests` | The desktop head: a window per dialog and per device page, reuse and activation, the close box through `AbortAsync`, the modal message box, a logout |
| `AppMenuBarTests` | The menu bar and the switches: in every page window, in no dialog window - both chart dialogs as `MainViewModel` opens them included - and not even built there, bound to the container's `MainViewModel` without starting it, the Settings and Details entries of a page window's menu bound to its commands and carrying the item as header and parameter and the menu padding, the View entries with that padding and the user menu's without (flyout opened, presenter read through the non-public `PopupFlyoutBase.Popup`), the three switches 16 high and centred, a resizable window's minimum height including the bars, the switches wrapping in a narrow window, a page getting the height its `InitialWindowSize` states with the window taller by the bars (wide, narrow with the switches wrapped, and capped to the screen), a window without the bars at exactly its body's size, a minimized main window restored when the pages close for a logout, let go of when the window closes, once each in `MainView` - see [[DialogSystem.Lifecycle]] |
| `MainViewPresenterTests` | Every other head: the dialog frame, nesting, the busy text handover, one page per view type, the menu bar gate - that every gated command says false *and* raises `CanExecuteChanged` |
| `ViewExtensionsTests` | `UseViewModel`: a page gets the container's view model as its data context and starts its `Initialize`; without one in the container, as in the designer, the page stays empty and nothing throws. `FollowApplicationTheme`: called only while loaded, not after the page was swapped out, and once per theme change after it is shown again |
| `DialogViewTests` | Every dialog body of the client derives from `DialogView`, which starts `Initialize` after `DataContextChanged` has been raised, and a body derived from it is still drawn with `UserControl`'s template |
| `AboutViewTests` | The About box in a window: this app above the server with the same lines from one `WebApiInfo` template, and this app alone where the server did not answer |
| `ZoomBoxTests` | Ctrl with the wheel and the keys, the limits, the steps, the scope on a view inside the window, the focused text box |
| `ZoomPinchTests` | Pinch, with its events synthesized, and the hit test that decides whether the fingers reach the recognizer: the empty space of a box is the box, and the real dashboard's box covers its scroll viewer - see [[Zoom]] |
| `PowerFlowViewTests` | The power flow page: its window at the declared size, a card per node and wires between them, a reading that updates a card without rebuilding it, a consumer that appears, a closed page that lets go - see [[PowerFlowPage.Lifecycle]] |
| `InverterDetailsViewTests` | The inverter page with real gauges: the ΔFrequency gauge and the two Δ voltage groups gone while the inverter is not synchronized, a frequency that was never reported counting as not synchronized, the user's switch still having the last word, and the cos(phi) group's `DialShowsAbsoluteValue` and scale - see [[InverterDetailsView.Lifecycle]] |
| `GaugeDialTests` | `Gauge.DialShowsAbsoluteValue` on both kinds of gauge: the needle and the bar at the amount, the value and the printed number with their sign left alone. Setting the switch recomputes without the animation, which is what makes either readable in a test at all |
| `GaugeColoringTests` | "Always fully color gauges" reaching a gauge in a window with no `MainView` above it, which is where the desktop puts a detail page - see [[DialogSystem.Lifecycle]] |
| `SolarWebChartViewTests` | The empty Solar.web plot in dark mode uses `DialogBackground` rather than ScottPlot's white, before a chart has arrived - see [[SolarWeb]] |
| `SolarWebChartViewModelTests` | What the Solar.web dialog asks for: a consumption month loads its consumers as well, the balance is drawn before slow consumers arrive (held back by a `TaskCompletionSource` through the fake's `AnswerAsync`) and joined by them after, a failing consumers request leaves the balance drawn alone (and logged), a day or the production loads one chart. No window: in the collection only because the view model takes its web client - `FakeSolarWebWebClient`, a `DispatchProxy` that answers `GetSolarWebChart` only - from the container `HeadlessAvalonia.Reset` replaces, and it resets again in a `finally` - see [[SolarWeb]] |
| `ChartTextTests` | ScottPlot draws the translations' accented letters as written: the Inter it gets from `InterFontResolver` has a glyph for every non-ASCII character of every culture, and `é` renders unlike `e`, `è`, a missing glyph and the double encoded `Ã©`. Real pixels, although the headless platform draws nothing: ScottPlot renders through Skia itself, and the headless session is only there because the font is an `avares://` asset. Settles that the double encoded strings found on 2026-09-23 are not something the charts need |
| `EnergyStorageControlTests` | The dashboard battery while it charges: the `charging` class above 10 W only, the frame pulsing from the traffic light colour towards the theme's `BatteryBorderCharging` - which only gets there if the `DynamicResource` in the style's key frame is resolved - with the plus pole on the same brush, and both back on the traffic light once charging stops |
| `DeferredBuildingTests` | What the dashboard builds when: a hidden `LazyPanel` builds nothing until it is shown and keeps it when hidden again, `DeferredContent` is built after the layout pass that placed it and comes back after being taken down early, the inverter card builds one of its 25 panels and the next on a switch with the bindings inside the template finding the inverter, and a gauge that is not loaded or not visible takes its value without the animation - see [[Dashboard.Loading]] |
| `HeadlessSmokeTest` | That the session is up at all - look here first when the whole collection fails |

**Not covered, and not coverable here:** real touch input, so the pinch recognizer itself is untested; and how any
of it looks, which only running the app shows - apart from what ScottPlot draws, which `ChartTextTests` compares
pixel by pixel. A test string with a non-ASCII character goes into the source as a `\u` escape, never as the
character itself: an invisible private use character written literally is indistinguishable from nothing.
