---
paths:
  - Fronius/Models/WebApi/ServerSettingsSections.cs
  - Fronius/Models/WebApi/ServerSettingsWriteResult.cs
  - Fronius/Models/WebApi/ServerStatus.cs
  - HomeAutomationServer/Models/Settings/SettingsChangeTracker.cs
  - HomeAutomationServer/Models/Settings/SettingsChangeTokenSource.cs
  - HomeAutomationServer/Models/Settings/SettingsReaction.cs
  - HomeAutomationServer/Models/Settings/ServerSettingsMapper.cs
  - HomeAutomationServer/Extensions/SettingsOptionsExtensions.cs
  - HomeAutomationServer/Extensions/DataControlServiceExtensions.cs
  - HomeAutomationServer/Services/ServerSettingsService.cs
  - HomeAutomationServer/Controllers/SettingsController.cs
  - HomeAutomationServer/Program.cs
  - HomeAutomationServer/Misc/ReverseProxies.cs
  - HomeAutomationServer/Services/Modbus/ModbusServerService.cs
  - HomeAutomationServer/Services/DataCollectors/**
  - HomeAutomationServer/Services/Ipv4Watchdog/Ipv4WatchdogService.cs
  - HomeAutomationClient/HomeAutomationClient/ViewModels/Dialogs/ServerRestart.cs
  - HomeAutomationClient/HomeAutomationClient/ViewModels/Dialogs/ServerSettingsDialogViewModel.cs
  - HomeAutomationServerTests/UnitTests/LiveServerSettingsTests.cs
  - HomeAutomationServerTests/UnitTests/LiveServiceSettingsTests.cs
  - HomeAutomationServerTests/UnitTests/Fakes/LiveOptions.cs
---

# Server settings that take effect while the server runs

Since 2026-12-07 a write of the client's server settings dialog (`PUT api/Settings`) is in effect when it is
answered. **Only the addresses Kestrel listens on (`WebServerUrls`) still wait for a restart**
(`ServerSettingsService.RestartOnly`). Before that, nearly everything was read once in `Program` and Apply ended
by offering a restart every time. The dialog side is in `SettingsDialogs.Lifecycle.md`.

## How a change travels

1. `ServerSettingsService.WriteAsync` (one write at a time): `ServerSettingsMapper.ApplyTo` puts **new section
   objects** into the one `Settings` singleton, `SaveAsync` writes the file (a save that fails puts the values
   before back and throws: left in memory, the next write would be compared with them, find nothing changed and
   tell nobody), and
   `ServerSettingsMapper.ChangedSections(before, after)` says which `ServerSettingsSections` differ - by value:
   each property of the `ServerSettings` DTO is compared as JSON, and `ServerSettingsMapper.SectionOf` says which
   section a property belongs to. **The dialog writes the whole file on every Apply**, so without this comparison
   every Apply would restart every service.
2. `SettingsChangeTracker.NotifySettingsChangedAsync(changed & ~RestartOnly)` fires the change token of every
   options type built from a changed section. Those are registered in `Program` with
   `ConfigureFromSettings<TOptions>(section, (options, settings) => …)`, which is `AddOptions().Configure` plus a
   `SettingsChangeTokenSource<TOptions>` (`IOptionsChangeTokenSource<TOptions>`). `OptionsMonitor` then builds the
   options again and raises `OnChange`. `Fire` puts the new token in place before it cancels the old one;
   the other way round the monitor would re-register on a token that is already spent.
3. A service that runs on such options subscribes with
   `settingsReaction ??= options.RestartOnChange(this, tracker, logger)` **in its `StartAsync`**, and disposes it
   in `Dispose`. The reaction is `StartAsync` again - every `IHomeAutomationRunner.StartAsync` stops what runs
   first. From the first start and not from the constructor: a service that was never started must not be started
   by a settings change. Until `Dispose` and not until `StopAsync`: a service that found nothing to do in its
   settings is stopped too, and the settings that give it something to do are exactly what it has to hear of -
   so the subscription has to come **before** the "nothing configured" return in `StartAsync`.
4. `SettingsReaction` runs on the thread pool (`OnChange` cannot wait), never throws, and hands its task to
   `SettingsChangeTracker.Track`. The tracker waits for all of them (`ReactionTimeout`, 30 s) and returns a
   `ServerSettingsFailure` per service that failed or is still at it. That is how "the Modbus port is taken"
   reaches the dialog instead of only the log. The write is answered 200 either way - the file is saved. The
   client gives this request 60 s (`WebClientService.ServerSettingsTimeout`) instead of its usual 15: the answer
   has to outlast the 30 s the server waits. `SettingsReaction.Dispose` waits for a reaction that is running (30 s
   at most), so that a start does not finish behind the `StopAsync` of a server that is shutting down.
5. `ServerSettingsService.PublishStatus` puts a `ServerStatus` (pseudo device, id `ServerStatus`, like
   `EnergyChartData`) into `IDataControlService`. `SignalRDispatcher` sends it as the hub message `ServerStatus`
   to the users' group, and `HomeAutomationHub.OnConnectedAsync` replays it to every connection. `Program`
   publishes it at start with nothing waiting, which is what clears the hint of a client that reconnects after
   the restart. It also appears in `GET api/Devices` - like the other pseudo devices.

**Whether a restart is needed is asked of the settings, never remembered:** `RestartRequired` is the difference
between the DTO taken when the service was created (what the server started with) and the settings now,
restricted to `RestartOnly`. An address changed and changed back needs no restart.

## What each consumer does

| Section | Options | Reaction |
| --- | --- | --- |
| `ModbusServer` | `ModbusServerServiceParameters` | Server starts again on the new address; units are re-added with each meter's next update (`units` set, asked instead of `DeviceAction.Add`, because a meter is added to the registry once but the server may have restarted since). |
| `FritzBox`, `WattPilot`, `Gen24`, `SunSpec`, `ToshibaHvac`, `EnergyData`, `SolarWeb`, `Ipv4Watchdog` | the collector's parameters | Collector starts again. `StopAsync` withdraws the devices it published, so what the settings no longer name does not stay behind. |
| `Authentication` | `UserList` | No restart of anything: authentication reads `IOptionsMonitor<UserList>.CurrentValue` per request. `Program` logs the new state. |
| `TrustedProxies` | `WebServerSettings` | `UseReverseProxyHeaders` swaps its `ForwardedHeadersMiddleware` (`ReverseProxy.md`). |
| `WebServerUrls` | - | Restart only. Kestrel could reload endpoints, but changing them under the client that is doing so cuts off the connection the change came in over. |

## Rules that follow

- **Ask for `IOptionsMonitor<T>` and read `CurrentValue` when needed.** An `IOptions<T>`, or a value kept in a
  field, is the first value for good.
- **New options built from `Settings` go through `ConfigureFromSettings`** with their section, and a new property
  of `ServerSettings` goes into `ServerSettingsMapper.SectionOf` -
  `LiveServerSettingsTests.Every_property_of_the_settings_belongs_to_a_section` fails otherwise. A property in no
  section would be saved, never taken up, and no restart asked for either.
- **A runner must survive `StartAsync` on itself at any time**, and its `StopAsync` must leave nothing of the
  last run: devices withdrawn (`IDataControlService.RemoveWhereAsync`, one extension for all collectors),
  per-run caches reset (`EnergyDataCollector`), a session of another account dropped (`SolarWebService` →
  `ISolarWebClient.ForgetSession`). `SunSpecDataCollector` was rewritten for this: one tracked loop per device
  that `StopAsync` awaits.
- **`Timer.DisposeAsync` does not wait for an `async void` callback that is past its first `await`.** A
  `StopAsync` that only disposes the timer lets the old run's callback come back later and publish, log in or
  reconnect with the old settings. Found by review on 2026-12-07 in three runners, each fixed its own way:
  `SolarWebService` cancels the tick through a per-run `CancellationTokenSource` and waits for `tickSemaphore`
  (and resets the login failure and the session behind `requestGate`, so a client's request that is under way
  cannot bring them back); `ToshibaHvacDataCollector` waits for `timerSemaphore`; `WattPilotDataCollector` looks
  the service up before it publishes or reconnects, and again after a connect - a service stopped while it was
  connecting is stopped once more. `EnergyDataCollector` and `Ipv4WatchdogService` already waited for theirs.
- **A loop that faults must not make `StopAsync` throw before it has cleaned up**, or the runner can never start
  again. `Gen24DataCollector.Update` caught `TaskCanceledException` only, while its
  `token.ThrowIfCancellationRequested()` throws the base `OperationCanceledException`; it catches that now, and
  `StopAsync` logs a loop that ended badly instead of passing it on.
- The optional `SettingsChangeTracker? tracker = null` constructor parameter of the collectors is for the tests
  that build them by hand; without it the reaction still runs, only nobody waits for it.
- Tests: `LiveOptions<TOptions>` (Fakes) builds one service's options from a `Settings` the test changes;
  `LiveServiceSettingsTests` uses it with the real Solar.web service and energy collector.

## Known limits

- **`SignalRDispatcher` does not send `DeviceAction.Delete`.** A device whose connection was removed is gone from
  the server, but a connected client keeps showing it until it reconnects or logs in again.
- **A hand-edited `Settings.xml` is not watched.** Only a write through `api/Settings` is taken up; the file is
  still read once at start.
- **A Modbus mapping that was auto-mapped after the dialog loaded is not in what the dialog writes.** The write
  then removes it, sees `ModbusServer` as changed and restarts the Modbus server, which maps the meter again -
  possibly at another address - and drops the Modbus clients connected at that moment. Rare (a meter is
  auto-mapped once, when it first appears), and the mapping was lost by such a write before as well. The way
  out, if it ever matters: keep the mappings in `ApplyTo` whose serial number the DTO does not name.
- A service that fails to start on its new settings **stays stopped** (its `StartAsync` stopped the old run
  first) until the settings are corrected or the server restarts. The dialog says so and stays open.
- `PUT api/Settings` used to answer `true`; it answers `ServerSettingsWriteResult` now, so client and server are
  updated together.
- The flags travel as names (`"modbusServer, webServerUrls"`): both sides use
  `JsonStringEnumConverter(JsonNamingPolicy.CamelCase)`, and
  `LiveServerSettingsTests.The_answer_to_a_write_crosses_the_wire_with_its_flags_as_names` holds the round trip.
