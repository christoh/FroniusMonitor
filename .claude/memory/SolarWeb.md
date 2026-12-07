---
paths:
  - HomeAutomationServer/Models/Settings/SolarWebSettings.cs
  - HomeAutomationServer/Models/Settings/SolarWebParameters.cs
  - HomeAutomationServer/Models/SolarWeb/**
  - Fronius/Models/SolarWeb/**
  - HomeAutomationClient/HomeAutomationClient/Models/SolarWebChartModel.cs
  - HomeAutomationClient/HomeAutomationClient/Models/FirmwareUpdateNotice.cs
  - HomeAutomationClient/HomeAutomationClient/Controls/SolarWebChartRenderer.cs
  - HomeAutomationClient/HomeAutomationClient/Controls/ChartTheme.cs
  - HomeAutomationClient/HomeAutomationClient/ViewModels/Dialogs/SolarWebChartViewModel.cs
  - HomeAutomationClient/HomeAutomationClient/Views/Dialogs/SolarWebChartView.axaml
  - HomeAutomationClient/HomeAutomationClient/Views/Dialogs/SolarWebChartView.axaml.cs
  - HomeAutomationClient/HomeAutomationClient/ViewModels/MainViewModel.cs
  - HomeAutomationClient/HomeAutomationClient/Controls/AppMenuBar.axaml
  - HomeAutomationClient/HomeAutomationClient/Contracts/IUpdateService.cs
  - HomeAutomationClient/HomeAutomationClient/Services/UpdateService.cs
  - HomeAutomationClient/HomeAutomationClient/Contracts/IWebClientService.cs
  - HomeAutomationClient/HomeAutomationClient/Services/WebClientService.cs
  - HomeAutomationServerTests/UnitTests/SolarWebChartModelTests.cs
  - HomeAutomationServerTests/UnitTests/SolarWebChartRendererTests.cs
  - HomeAutomationServerTests/UnitTests/Avalonia/SolarWebChartViewTests.cs
  - HomeAutomationServerTests/UnitTests/Avalonia/SolarWebChartViewModelTests.cs
  - HomeAutomationServerTests/UnitTests/Fakes/FakeSolarWebWebClient.cs
  - HomeAutomationServerTests/UnitTests/FirmwareUpdateNoticeTests.cs
  - HomeAutomationServerTests/UnitTests/Fakes/FakeUpdateService.cs
  - HomeAutomationServer/Contracts/ISolarWebClient.cs
  - HomeAutomationServer/Contracts/ISolarWebHistoryStore.cs
  - HomeAutomationServer/Contracts/ISolarWebService.cs
  - HomeAutomationServer/Services/SolarWeb/**
  - HomeAutomationServer/Services/SolarWebHistoryStore.cs
  - HomeAutomationServer/Services/DataCollectors/SolarWebService.cs
  - HomeAutomationServer/Services/SqliteStoreBase.cs
  - HomeAutomationServer/Misc/TimeZones.cs
  - HomeAutomationServer/Controllers/SolarWebController.cs
  - HomeAutomationServer/Models/Settings/Settings.cs
  - HomeAutomationServer/Settings.xml.example
  - HomeAutomationServer/Program.cs
  - HomeAutomationServerTests/UnitTests/SolarWebSettingsTests.cs
  - HomeAutomationServerTests/UnitTests/SolarWebChartParserTests.cs
  - HomeAutomationServerTests/UnitTests/SolarWebConsumersParserTests.cs
  - HomeAutomationServerTests/UnitTests/SolarWebHistoryStoreTests.cs
  - HomeAutomationServerTests/UnitTests/SolarWebFirmwareTests.cs
  - HomeAutomationServerTests/UnitTests/SolarWebServiceTests.cs
  - HomeAutomationServerTests/UnitTests/HtmlFormTests.cs
  - HomeAutomationServerTests/UnitTests/Hosted/SolarWebLoginTests.cs
  - HomeAutomationServerTests/UnitTests/Fakes/FakeSolarWeb.cs
---

# Fronius Solar.web: the history charts and the firmware status

Solar.web (`www.solarweb.com`) is Fronius' portal with the long-term history of an inverter. There is no free API;
the server reads what the portal's own chart page reads, logged in as the user, caches it and serves it to the
Avalonia client, which draws it (both since 2026-09-20). `HomeAutomationClient/Server only` - the WPF app is not
touched. The models both heads share - `SolarWebChart`, `SolarWebSeries` (with Solar.web's `Color`), `SolarWebPoint`,
`SolarWebInterval`, `SolarWebView`, `SolarWebFirmwareStatus`, `SolarWebFirmwareComponent`, `SolarWebVersion` - are
`Fronius/Models/SolarWeb`; `SolarWebPeriod` and the exceptions stay the server's ([[Fronius.SharedLibraryBoundary]]).

## What the chart page does (found out with the browser on 2026-09-20)

`https://www.solarweb.com/Chart/Chart?pvSystemId=<guid>` loads one JSON per click from

```
GET /Chart/GetChartNew?pvSystemId=<guid>&year=2026&month=9&day=20&interval=<i>&view=<v>
```

| Button | `interval` | Points | Unit | Times |
|---|---|---|---|---|
| TAG | `day` | every 5 min, 288 per day; the battery state as one `bubble` with a text | W, % | real UTC instants, the day starts at local midnight (22:00Z in summer) |
| MONAT | `month` | one per day | kWh | midnight **UTC** of the day - a date written as an instant, whatever the zone |
| JAHR | `year` | one per month | kWh / MWh | midnight UTC of the first |
| GESAMT | `all` | one per year | MWh | midnight UTC of 1 January |

| Tab | `view` | Series ids seen |
|---|---|---|
| PRODUKTION | `production` | `FromGenToGrid`, `FromGenToBatt`, `FromGenToConsumer`, `FromGenToWattPilot`, `FromGenToSomewhere`, `PvForecastTruncated` (month), `ToConsumer`, `StateOfCharge`, `BattOperatingState` (day) |
| VERBRAUCH | `consumption` | `FromGridToConsumer`, `FromBattToConsumer`, `FromGenToConsumer`, `FromGen`, `StateOfCharge`, `BattOperatingState` (day) |
| RENTABILITÄT (Premium) | `returnofinvestment` | `Saving` (Ersparnis), `Income` (Ertrag), EUR |
| KOSTEN (Premium) | `expense` | `Saving`, `Expense` (Tatsächliche Kosten), EUR |

**The two Premium views have no day chart**: `interval=day` with either answers `500 - Internal server error`
as HTML, and the page does not offer them under TAG. Nor has our own `Consumers` view (below).
`SolarWebView.HasDayChart()` says which views have one; `SolarWebService` refuses a day of any other with an
`ArgumentException` (400 from the controller) before asking.

The answer is a Highcharts configuration: `settings.series[]` with `id`, `name` (localized by the request's
culture), `type` (`column`, `areaspline`, `spline`, `bubble`), `yAxis` (the unit), `data` as `[ms, value]` or
`[ms, value, "text"]`, plus `isPremiumFeature`, `title` (`19.09.2026`, `September 2026`, `Gesamt`), `sumValue`
(`72,78 kWh`), `navOptions`. `SolarWebChartParser` keeps the series and those fields and drops colours, axes and
tooltips. `SolarWebChartParserTests` holds cut-down recorded answers.

## The consumers: `SolarWebView.Consumers` (added 2026-12-02)

Not a tab of the chart page but the energy of each consumer Solar.web knows - the sub-meters (the Fritz!Box
outlets report as `Energiezähler (<name>)`) and the Wattpilot - read from the page "Analyse - Historie"
(`.claude/plans/SolarWebConsumers-plan.md` has the findings and the client's half):

```
GET /Chart/GetAnalysisChart?pvSystemId=<guid>&year=Y&month=M&day=D&interval=month|year|all
    &channels=wattpilotenergy&channels=subenergyload&devices=<id>&devices=<id>...&compareView=false&kwhkwpView=false
```

- **`devices=` is required** for month, year and all: without it Solar.web answers `specialView: "error"`,
  `settings: {}`, no series - but **lists the devices** in `deviceChannels.devices[]` (`deviceId`, `displayName`,
  `meterLocation` `grid`/`sub`/`none`, `isMeterOrConsumerDevice`). A consumer is
  `isMeterOrConsumerDevice && meterLocation != "grid"` (the grid meter would add a computed "total minus
  sub-meters" series; inverters are not meter devices). The day interval exists at Solar.web (kW, 5 min) but is
  not used: `Consumers` has no day chart, and the client throws `ArgumentException` for it too - the text of that
  refusal is `SolarWebPeriod.ThrowIfNoDayChart`, used by the service, the client and the fake alike.
- **`SolarWebClient`** reads the device list with a request without `devices=` - **always `interval=month` for
  today in UTC**, not for the period asked for (the PV system's own today is not known there, and for a list of
  devices a few hours do not matter) - and keeps it **in memory** (`ConsumerDevices`: PV system id, when, the
  `SolarWebConsumerDevice`s with id, `displayName` and `meterLocation`) for `ConsumerDevicesLifetime` (1 day); it
  is read again after that, for another PV system id, **every time while it is empty** - then the chart is one
  without series and no second request goes out -, and after a chart answer that was `specialView: "error"` or
  could not be read (see below). Both requests are `GetJsonAsync`, so the login works as for every chart. The
  service counts the pair as one request and spaces the pairs, not the two requests of a pair: they go out back
  to back, as the page's own do, the listing at most once a day.
- **`specialView: "error"` to the request with `devices=` is a failure**, not an empty chart:
  `SolarWebConsumersParser.Parse` throws `InvalidDataException`, the client drops its device list, and the
  service does what it does with every `InvalidDataException` - serves the cached chart where there is one, stores
  nothing.
- **`SolarWebConsumersParser`** (next to `SolarWebChartParser`, whose `Parse` does the Highcharts part) lists the
  consumer devices and normalises the answer against them. A series `name` is `"<channel> | <device displayName>"`
  and its id's suffix is **not** the device GUID, so a series is matched by the device part of its name to a
  device's `displayName` (exact, ordinal, each device once): `Id` = the device GUID, `Name` =
  `SolarWebConsumerDevice.Name` - the `displayName`, reduced to `<inner>` **only for a `meterLocation` `sub`
  device** whose name is `<one word> (<inner>)` (`Energiezähler (Kühlschrank)` -> `Kühlschrank`; a Wattpilot
  `Tanke (Garage)` keeps its name - the wrapper rule alone used to mangle such names). A series that matches no
  device keeps the old id (after the first `_`) and the device part of its name as it is. **Every listed consumer
  device without a series gets an empty one** (no points, the unit of the others or `kWh`): Solar.web sends no
  series at all for a device without data in the period, and the client needs the whole set for its colours.
  Further: values negated (Solar.web sends consumption negative; a zero stays `+0`), `Unit` as sent (`Wh`, `kWh`
  or `MWh` by size), `ChartType` `column`, `Color` and `Index` null (Solar.web hands colours out by position per
  request; the client colours by id), `IsPremiumFeature` **false** - Solar.web sets it on every analysis answer,
  data or not, and the tick would otherwise take the view for a locked Premium one and read it once a day only -,
  `SumValue` without the leading minus. A series has no point for a date without consumption (sparse).
  `SolarWebConsumersParserTests` holds an **anonymised** November 2026 answer (the repo is public: made-up GUIDs
  and series ids, generic device names).
- Everything else is the machinery of the other views: cached under `ChartView = Consumers`, the tick reads it
  for this month, this year and the whole history (and the recently ended ones) with the same completeness
  witness, a client is served the cache.

**Solar.web is touchy.** During the exploration it answered `429` to its own telemetry posts and a `503` to one
chart request for no reason of ours. Hence everything below about pacing.

## The login (`SolarWebClient`)

Solar.web is an OpenID Connect client (Microsoft OWIN, `x-client-SKU=ID_NET472`) of a WSO2 Identity Server at
`login.fronius.com`. Without a session:

1. `GET /Chart/GetChartNew…` → 302 `/Account/ExternalLogin?ReturnUrl=…` → 302
   `login.fronius.com/oauth2/authorize?client_id=mf_o9iTAyKemNLQTa6Sp6HYonCIa&response_type=code id_token&response_mode=form_post&scope=openid profile solarweb solweb_browserid_<hash>&state=<opaque>&nonce=…`
   (sets an `OpenIdConnect.nonce.*` cookie on solarweb.com) → 302 `/authenticationendpoint/login.do?…&sessionDataKey=<guid>`.
2. The login page is a plain form, `action="../commonauth"`, POST: `username` (the e-mail; the visible field is
   `usernameUserInput`, the page's script copies it into the hidden `username`), `password`, `sessionDataKey`,
   the hidden `authenticators`, `tenantDomain=carbon.super`, `allLoginParams`, optional `chkRemember`. The
   page's `GET ../logincontext?...` before submitting only asks whether a session exists and is skipped.
3. `/commonauth` → 302 `/oauth2/authorize` → a page whose form auto-posts `code`, `id_token`, `state` to
   `https://www.solarweb.com/Account/ExternalLoginCallback` (`response_mode=form_post`) → sets the Solar.web
   session cookie → 302 to the `ReturnUrl`, which is the chart JSON itself.

`HttpClientHandler` with `AllowAutoRedirect` and a `CookieContainer` does the redirects and cookies; the client
only submits the two forms (`HtmlForm`, a regex form reader - two pages did not justify an HTML parser package).
The `state` and the `solweb_browserid_<hash>` scope differ per round and are never composed. A wrong password
brings the login form back with `authFailure=true`; the client throws `SolarWebLoginException` **after one attempt
and never retries by itself**: Friendly Captcha is loaded on the page and a few rejections bring it up, after which
nothing logs in until a human solves it. The service remembers the failure until its settings change - a write of
the server settings dialog that touches the Solar.web section starts the service again, see
`ServerSettings.LiveReload.md` - or the server is restarted.

One client, one cookie jar per server (singleton). `SolarWebLoginTests` drives the real client against a Kestrel
host that plays Solar.web and the login at once - the chain, the form post, the code post-back, a rejected
password, a 429, a 500.

## Settings.xml

```xml
<SolarWeb BaseUrl="https://www.solarweb.com" UserName="you@example.com" ClearTextPassword="…" PvSystemId="<guid>" RefreshMinutes="15" TimeZoneId="Europe/Berlin" />
```

`SolarWebSettings : WebConnection`, so the password is encrypted on the first save like the Toshiba account's.
`PvSystemId` is the GUID of the system's page address. `IsConfigured` needs a user name and a system id; without
either the service says so once and serves nothing (404 from the controller). `TimeZoneId` says when a day is over;
`Misc/TimeZones.Resolve` is the one resolver, shared with `EnergyDataSettings`. `Program.cs` puts the element into
a fresh default file, like the Toshiba and EnergyData ones.

## The cache: `history/SolarWebHistory.db`

`SolarWebHistoryStore`, a second SQLite file beside `PriceAndWeatherHistory.db`, in the same mounted folder. The
plumbing both files share - connection string, `user_version` upgrade steps, one writer, `WriteAsync`,
`WriteInTransactionAsync`, `ReadAsync` - is `SqliteStoreBase` since 2026-09-20; `EnergyHistoryStore` derives from
it too. Tables (`user_version` 1): `SolarWebChart` (rowid `Id`, unique `PvSystemId, ChartInterval, ChartView,
Period`, `FetchedUtc`, captions), `SolarWebSeries (ChartId, Ordinal)`, `SolarWebPoint (ChartId, Ordinal, TimeMs)`
with `Value REAL NULL, Text TEXT NULL`. Point times are **milliseconds** as Solar.web sends them (the battery
states carry seconds), unlike the seconds of the price history. A chart is replaced as a whole (delete the three
tables' rows, insert again, one transaction) - no `ON DELETE CASCADE`, so it does not depend on the foreign-key
pragma. A chart is also **read** in one SQLite transaction (since 2026-09-22): its row, series and points come
from one snapshot, so a reader sees either the old chart or its replacement, never an old row without the child
rows that the replacement has deleted. `View` and `Interval` are SQL keywords, hence `ChartView`,
`ChartInterval`.

**Period** is the cache key's date: the day, the first of the month, 1 January, `DateOnly.MinValue` for GESAMT
(`SolarWebPeriod.Normalize`). `SolarWebPeriod.EndUtc` is the instant a period was over in the system's zone
(`null` for the whole history), `Previous` the period before it.

## The policy (`SolarWebService`, decided 2026-09-20, polling since the evening of that day)

- **The running periods are polled.** Every `RefreshRate` (`RefreshMinutes`, default 15, floor 1) `TickAsync`
  reads the firmware status, then today (production, consumption), this month, this year and GESAMT (all five
  views: the four of the chart page and `Consumers`; `HasDayChart()` filters the day's), and **the periods that ended less than `FinalAfter` (2 days) ago while their charts are not complete**
  (`PeriodsToRefresh`: yesterday and the day before, the previous month on the 1st and 2nd, the previous year on
  1 and 2 January). **Complete** (`TickPredicateAsync`): a day once **every** measured series - not the forecast,
  not the battery bubbles, not a series without a single value such as a Wattpilot the system does not have -
  has a value in the day's last five minutes, 23:55 local (`SolarWebPeriod.IsDayComplete`; *every* since
  2026-09-22, *any one* before: a chart whose consumption stopped at 23:10 while another series stood at zero
  until midnight must not count as whole); a month or a year once the production day chart of its **last day**
  is complete and the month's or year's chart was fetched after that day chart (Solar.web builds the one from
  the other). The tick reads the days before the months and the years for exactly that reason. Solar.web can be
  **hours behind** the inverter, so a day read after midnight may still stop at 21:xx; it is read every tick
  until 23:55 is there, and the `Solar.web answered ...` log line of a day that is over ends in `, complete` or
  `, not complete yet: the data ends at <local time>` (`DescribeCompleteness`, `SolarWebPeriod.LastValueUtc`),
  so the log shows how far behind Solar.web is. **What has not arrived two days after the end never will** (the
  developer's rule, 2026-09-20 evening, repeated 2026-09-22), so nothing older is touched, complete or not. A
  Premium view the account is locked out of (`IsPremiumFeature`) is tried again only every `LockedViewRetry`
  (1 day). The first tick comes one interval after start, not at start. A refusal (429, 503, maintenance, login)
  ends the tick: the rest would be refused the same way. **Any other failure is that one chart's** (since
  2026-09-22): `TryAsync` logs it with the chart's name and the tick goes on, where before an exception the tick
  did not expect - a store that would not write, an answer the parser did not understand - ended the tick and,
  recurring, left every chart after it in the list unread for good, the day that had just ended among them.
  **The timer is re-armed from the end of each tick** (`NextTickDelay`, `RearmTimer`): after `RefreshRate`, or
  as soon as a back-off is over where that is sooner - a 15-minute back-off from a 429 in the middle of a tick
  used to reach past the next tick, which then started inside the block and did nothing, so one 429 cost two
  intervals. The tick does not backfill: last month, last year and older days are fetched only when a client
  asks.
- **A client is served what is cached, however old** (`IsGoodEnoughForAClient`): a period that is over does not
  change, a running one is as fresh as the last tick. Solar.web is asked only for a chart the cache does not
  have - and for a **forecast day** (a period after today), which no tick refreshes, once the cached one is a
  `RefreshRate` old. Before the polling (until 2026-09-20 afternoon) a running period was refetched on demand
  after `RefreshRate` and a period counted as final a day after its end; the developer wanted neither.
- Solar.web is asked **by the period's first day**, whichever day the client named (`FetchChartAsync`).
- **Day charts are kept 30 days** (`DayRetention`): the purge runs at start and after every day chart written,
  `Today - 30 days` as the cutoff. Months, years and GESAMT are kept for good.
- Requests go out **one at a time** (a semaphore, and the cache is checked again after waiting on it) and at least
  `MinimumRequestInterval` (2 s) apart.
- **429, 503 and the maintenance page** make Solar.web "unavailable": the client throws
  `SolarWebRateLimitException` (429, derived) or `SolarWebUnavailableException` (503, or a 200 HTML page whose text
  says "Maintenance Work" / "Wartungsarbeiten" - Fronius' Sunday maintenance, seen 2026-09-20), each with the
  `Retry-After` where there was one. The service blocks every request until `now + RetryAfter`, or
  `DefaultRateLimitBackoff` (15 min) after a 429 and `UnavailableBackoff` (5 min) otherwise; `UnavailableUntil`
  says until when. The message and the log line name that time **in the PV system's zone** (`SolarWebService.Local`),
  which is what the user reads in the client's error box. While blocked, and on any other failure (500, an unknown HTML page, a timeout), a **cached chart
  is served however stale it is**; only without one does the failure reach the caller. The controller answers 503
  with `Retry-After` for the block, 504 for the client's timeout (90 s), 502 for a login failure or any other
  refusal, 400 for a day chart of a view without one (`HasDayChart()`), 404 without the section.
- **An HTML page that is neither the login form nor the code post-back is never a login failure.** It was, until
  the production test of 2026-09-20 hit the maintenance page and the service refused everything until a restart
  (which was the only way out of a login failure then).
  Now such a page is logged as a warning with `HtmlForm.Summarize` (title plus the text without markup, 400
  characters) and thrown as `InvalidDataException` (transient) or, for the maintenance page, as unavailable. Only
  a rejected password (the login form coming back a second time) and a missing password are login failures.
- `GET api/SolarWeb/{day|month|year|all}/{production|consumption|returnofinvestment|expense|consumers}/{yyyy-MM-dd?}`,
  role User; `day` with `returnofinvestment`, `expense` or `consumers` is a 400. The date defaults to the system's today. Enums bind by name, case does not matter.

`SolarWebServiceTests` pins all of this with a settable clock, a fake client and an in-memory store;
`SolarWebHistoryStoreTests` uses a real SQLite file in the temp folder. `FakeSolarWebClient.Lag` is how far the
fake is behind: a day chart's last point is the last slot once the day has been over for that long, otherwise
`min(now, last slot) - Lag`, so a day that has just ended comes back stopping hours short of midnight the way the
real one does; `FailWhen` makes one particular chart throw while every other one is answered.

**2026-09-22, the day that stayed incomplete.** The client showed 21.09 ending at 23:10 on the morning after,
though the policy above was in place. The code implements the rule against the fake (the tests prove it), and
nothing in the repo shows what a real answer of a lagging day looks like, so the cause could not be pinned from
here. The three changes of that day make the service robust against every way found in which a cached day could
stay stale: a series padded to midnight (every series must be there), a chart that keeps failing (the tick goes
on), a back-off that swallows the next tick (re-armed). What was not changed: a rejected login still blocks
everything until the Solar.web settings change or the server restarts, by decision, and the cache is then served
stale without an error - the log says
`The Solar.web login failed and is not tried again until the Solar.web settings change or the server is restarted`.
**A start on another account drops the session** (`ISolarWebClient.ForgetSession`: the cookies are expired and the
consumer devices forgotten; account = address, user name and password): the client is a singleton with one cookie
jar, and the old account's cookies would go on showing its PV systems. `LiveServiceSettingsTests`.
**`StopAsync` ends the tick that is under way** (per-run `CancellationTokenSource`, then it waits for
`tickSemaphore`): a tick is two dozen requests with the settings it started with, and left running it would log
in again with the old account after the session was dropped, or set the login failure the start has just cleared. When a day stays incomplete
again, read the server log for that line, for `Solar.web is left alone until`, and for the `, not complete yet`
notes, before looking at the code.

**2026-09-24, the running day that looked too low.** The client showed today's production peak below 2400 W while
Solar.web showed about 3200 W. It was not the code: the cached chart had been read at about 15:30 and matched
Solar.web up to 14:48. After that it had only `FromGenToSomewhere` ("Produktion (ohne Zähler)", production not yet
split into grid, battery and consumption), consumption at 0, and values about half of what Solar.web showed later.
**Solar.web consolidates the whole site - every inverter of the home - and the inverters report with different
lags**, so the latest stretch of a running day is the sum of whichever inverters have reported so far, and grows
as the others arrive. The next ticks fix it on their own; the developer wants nothing built for it. A single
"as of" time on the chart was considered and rejected for the same reason: no one instant describes data whose
parts come in at different times. When a running day looks too low at its end, compare it with Solar.web again
after a tick or two before looking for a bug.

## The firmware status (added 2026-09-20)

`GET /Firmware/GetComponentUpdateInfos?pvSystemId=<guid>` is what Solar.web's firmware page loads: `data.UpdateInfos[]`,
Pascal case, one entry per component and data source - a Gen24 that reports through two data loggers is listed
twice. Each has `AvailableUpdate` (`InstalledVersion`, `UpdateVersion`, `ChangelogUrl` - a PDF -,
`NewerVersionAvailable`, `IsUpdateAllowed`, `LastUpdate`), `InfoDescription`, `IsOnline`, `UpdateRecommendationInfo`
(`LatestVersionInstalled`, `Empty`, ...) and `UpdateStatus`. **Not every component has firmware Solar.web manages**:
older inverters and third-party batteries come with both versions `null` and `UpdateRecommendationInfo` `Empty`;
`SolarWebFirmwareComponent.IsManagedBySolarWeb` is false for them and they can never be `IsOutdated`.

**Versions are `System.Version`.** Solar.web writes `1.41.11-1`: major, minor, build, and the revision after a dash
(the developer's instruction of 2026-09-20). `SolarWebVersion.Parse` turns the dash into the fourth dot, so the JSON
to the client carries `1.41.11.1` (System.Text.Json's own `Version` form) and `ToSolarWebString` puts the dash back
for display. A version that does not parse is an `InvalidDataException` - the format is fixed, and a change to it
should be seen, not swallowed.

`SolarWebFirmwareStatus : IHaveUniqueId` travels like `EnergyChartData`: `SolarWebService` publishes it to
`IDataControlService` under `SolarWebFirmwareStatus.DeviceId` **whenever it differs from the one before**
(`SameAs`: the components by value, the time stamp does not count) - so the clients get a `SolarWebFirmwareStatus`
hub message when a firmware becomes outdated and again when it has been installed, a connecting client gets the
current one replayed, and `GET api/SolarWeb/firmware` answers it on request (read again where older than
`RefreshRate`). The service polls it every `RefreshRate` (`TickAsync`, a timer whose first tick is one interval
after start, so a slow login never holds up the server; the first status comes with the first client that asks).
The firmware requests go through the same gate and back-off as the charts (`AskAsync`). Users only, like the price
data: `DeviceVisibility` does not list it for guests.

## The client (added 2026-09-20)

- **The chart dialog**: `SolarWebChartViewModel` / `SolarWebChartView`, opened by `MainViewModel.ShowSolarWebChart`
  from the View menu (entry visible while `IUpdateService.HasSolarWeb`), resizeable like the price chart, the same
  row of choices below the plot: the four views as radio buttons (the two Premium ones disabled for a day, and a
  Premium view switches back to production when the day is chosen), the four intervals, a `DatePicker` with a step
  to either side by a day, a month or a year (disabled for GESAMT), and Solar.web's Premium hint where
  `IsPremiumFeature`. The date runs from 2000 to **two days ahead**: Solar.web forecasts that far, and each of
  those days is a day chart of its own (developer's decision 2026-09-20). Every choice is one `GET api/SolarWeb/...` through `IWebClientService.GetSolarWebChart`; a
  load counter drops the answer to a choice the user has already left behind. The Solar.web calls get 30 s
  (`WebClientService.SolarWebTimeout`) where every other request gets 15 s - the timeout is per request since
  2026-09-20, the `HttpClient` itself has none.
- **`SolarWebChartModel`** is the plain-numbers model (no charting type), built from a `SolarWebChart`: **two
  shapes**. A day is drawn **over time** (**exactly the chart's day, local midnight to midnight**, whatever Solar.web
  sent - today's answer carries two days of forecast, which are looked at by stepping, and points outside the day
  neither show nor stretch the axis; local instants; **stacked bottom-up by Highcharts' `index` descending**, because Solar.web stacks
  with `reversedStacks` - direct consumption (6) at the bottom, then the Wattpilot (4), the battery (2), the grid (1),
  the forecast (0); the parser keeps the index (`SolarWebSeries.Index`, cache schema 3), a series without one - a
  chart cached before that - takes the index Solar.web is known to give its id (`knownIndices`), and an unknown
  id without one stays where Solar.web listed it; `areaspline` stacked as areas, `spline` as lines with
  `NaN` gaps where Solar.web sent `null`, `%` on a right axis 0-100); month, year and GESAMT are **categorical**,
  one column per date stacked in series order, the columns labelled by day of month, abbreviated month or year -
  Solar.web stamps them at midnight UTC and they are read as dates, never converted. Because the day is the
  **client's local** one, a test of a day chart derives its instants from the zone it runs in
  (`SolarWebChartModelTests.sep19Midnight`): a written-down 22:00Z is midnight only in summer time in Central
  Europe, and two tests failed in the UTC cloud container for that reason until 2026-09-23. Bubbles
  (`BattOperatingState`) are not drawn. **Colours**: a fixed palette **by series id** wins (`SolarWebChartModel.knownColors`: the two
  battery series green, `FromGenToConsumer` yellow, `ToConsumer` **orange** although Solar.web draws it light
  blue, `PvForecastTruncated` **light blue** (#70AFCD, Solar.web's consumption blue) although Solar.web hatches
  it yellow - the developer's choices of 2026-09-20; the rest Solar.web's own), then Solar.web's colour where it
  sent one (the parser takes the stroke of the forecast's hatch pattern too), then the first fallback colour no
  other series uses. `IsForecast` (`PvForecast*`) is drawn translucent where Solar.web hatches. Disabled radio
  buttons (the Premium views on a day) are at half opacity through `RadioButton.Wrap:disabled` in
  `Styles/CompactForms.axaml`, because the `Wrap` template lost Fluent's disabled look.
- **The tooltip** (since 2026-09-20 evening, the developer wanted Solar.web's): the view's code-behind takes
  `PointerMoved` on the `AvaPlot`, turns the position into a ScottPlot `Pixel` (times `DisplayScale`), checks it
  against `RenderManager.LastRender.DataRect`, maps it with `Plot.GetCoordinates(pixel, Bottom, Left)` and asks
  the model: `TooltipForCategory(x)` for the columns (the raw position: the model rounds it to the category and,
  with consumers, takes the half the pointer is on), `TooltipForTime(FromOADate(x))` for the day, which
  snaps to the nearest instant of `TimePoints`. The model answers a `SolarWebChartTooltip` (title = date or
  time, rows top of the stack first then the lines, zero columns left out, totals for a column: the view's name
  with the stack's sum and, in production, `SelfConsumption` = 1 - grid/sum; watts written as kW with two
  decimals, `%` without). The view model holds it (`Tooltip`, cleared with `ChartModel`), an Avalonia
  `ContentControl` overlay in the same grid cell binds to it (`FlowCardBackground`/`FlowCardBorder`, not hit
  testable; the rows in tabular figures, `FontFeatures="+tnum"`, the headline not - the developer's request),
  and the code-behind sets its `Margin` beside the pointer, flipping left or up at the edges. A dotted
  `VerticalLine` is the crosshair; `Plot.Reset()` drops it. No touch support yet, the developer's choice.
- **The consumers beside the consumption** (added 2026-12-02, plan `.claude/plans/SolarWebConsumers-plan.md`):
  for `Consumption` and an interval other than `Day` the view model also asks for `SolarWebView.Consumers` of the
  same period - both requests started at once, one load number. **The balance is drawn as soon as it arrives**
  (`Build(chart)`, busy text cleared), and when the consumers arrive the model is built again with them
  (`Build(chart, consumers)`) - only if the load number still matches. `Consumers` is never a radio button. A
  consumers answer that is not 200 is logged as a warning (`ConsumersOf`) and the balance stays drawn alone; only
  the balance's failure shows the HTTP error. A changed handler starts the load through
  `ViewModelBase.HandleTaskExceptions(Load)`, `Load` itself is a `TaskExceptionHandler`. In the model the
  consumers are a **second column group**: `SolarWebChartSeries.Group` (`BalanceGroup` 0, `ConsumersGroup` 1,
  `HasConsumers`), values converted from their unit to the balance's `LeftAxisUnit` (`energyFactors`: Wh, kWh,
  MWh; a consumer with values in another unit is dropped; without balance series the first consumer's unit is the
  axis'), a date only a consumer has becomes a category with an empty balance column. Stack order bottom-up **by
  name** (current culture, ignoring case, then id), so the legend reads alphabetically, and **"Other" on top**
  (`OtherId`, `Loc.OtherConsumers`, a pale blue-grey #B0C4DE - light steel blue, clearly apart from the
  balance's grid grey #999999 on the dark and on the light dialog background): balance total (non-forecast stacked
  left-axis columns, `StackSum`) minus the consumers, clamped at 0, so the right column ends where the left one
  does unless the consumers exceed it - and **null where no consumer has a value** for the category (a date before
  any metering gets no grey twin column and no tooltip row). `LeftAxisMaximum` takes the higher of the two stacks
  (`StackSum` per group). The empty series the server sends for a consumer without data are in the model (all
  values null) but draw nothing and add no legend entry or tooltip row. **A consumers chart none of whose series
  has a value is no consumers**: the model is exactly the one without it; a day ignores consumers. **Colours by
  id** (`ConsumerColors`): ten distinct colours (`consumerColors`: blue, red, teal, brown, pink, cyan, raspberry
  #C2185B, indigo, salmon, slate - none of `knownColors`, none too dark for the dark dialog, the olive of the first
  version gone because it read as a dull cousin of the battery green and the yellows), handed out over **all**
  consumer series of the chart, the empty ones included: the ids sorted ordinal, palette index = position, from the
  start again after ten. Because the server lists every consumer device in every consumers chart, a consumer keeps
  its colour in every view and period as long as the device list is the same; a device that is added or removed
  can move the colours of the ids sorted after it. Tooltip: the left half of a category (and its centre) is the
  balance as before, the right half (`position > category`) the consumers' rows, top first, zero and null values
  left out, total named `Consumption`. The renderer stacks each group on its own bases: with consumers at
  `x - PairOffset` and `x + PairOffset`, each `PairColumnWidth` (0.36) wide; `PairOffset` is half a column (0.18),
  so the two columns of a category **touch** (no margin between them, the developer's request of 2026-12-06; until
  then 0.21, 0.06 apart) and stand 0.28 from the next pair -, otherwise at `x`, `SingleColumnWidth` 0.75 as before;
  the crosshair stays on the category.
  Tests: `SolarWebChartModelTests` (conversion, Other with its clamping and its null, colours by sorted id
  surviving a period where one consumer is an empty series, the wrap after ten, groups, tooltip per half,
  unchanged without consumers or with consumers without values), `SolarWebChartRendererTests` (the plottables of a
  `Plot` nobody renders: the pair's positions and widths, the two columns touching with a wider gap to the next
  pair, no bars and no legend for an empty consumer, one centred column without consumers) and
  `SolarWebChartViewModelTests` (a `DispatchProxy` web client,
  `FakeSolarWebWebClient`, with `AnswerAsync` to hold the consumers back in a `TaskCompletionSource`, behind
  `HeadlessAvalonia.Reset`, which every test calls again in a `finally`). Verified 2026-12-02 by rendering a
  German consumption month headless (30 days, four consumers, one in Wh, one empty) in both themes.
- **`SolarWebChartRenderer`** draws it with ScottPlot: `Bars` with `ValueBase` for the stacks and `NumericManual`
  ticks for the categories, `FillY` between cumulative arrays for the areas, `Scatter` per stretch for the lines.
  **The ranges are locked with axis rules** (`LockedVertical`, `LockedHorizontal`), not only set: the second chart
  of the dialog came up with -10..10 on the left axis on 2026-09-20 although the model's maximum was set, and the
  cause could not be reproduced headless (three renders in a row into one control all kept 0..max, and the
  plottables all sit on the new bottom axis). A rule is applied on every render, so whatever re-scales the live
  control between two drawings loses; the probe shows an explicit `AutoScale()` and a manual -10..10 undone by the
  next render. Interaction is off anyway. The time axis is created before the plottables, as the price chart does.
  What every chart shares with the price chart is `ChartTheme` ([[EnergyData]]). **An empty plot is themed too**
  (since 2026-09-21): `SolarWebChartView.Render` calls `ChartTheme.Apply` when `ChartModel` is still null, and
  again on `Loaded`, so a dark dialog does not sit on ScottPlot's white until the server answers.
  `SolarWebChartViewTests` pins the empty figure to the dark `DialogBackground`. Verified 2026-09-20 by rendering
  headless with Skia (month, day, dark) - the probe is the scratchpad's, not the repo's.
- **The firmware notice**: `UpdateService` reads `GET api/SolarWeb/firmware` at start (not awaited: the server may
  have to log in to Solar.web first) and after every reconnect, and takes the `SolarWebFirmwareStatus` hub message;
  `HasSolarWeb` is "the server answered a Solar.web request" and gates the menu entry. `MainViewModel` listens and
  shows a `MessageBox` - title, text, one line per component (`FirmwareUpdateNotice.Describe`: family, installed
  -> offered), buttons Show changelog / Close - **once per component and offered version** (`FirmwareUpdateNotice`,
  reset on logout), whatever how often the same status arrives. Show changelog opens every distinct `ChangelogUrl`
  through `IUriLauncher`.
- Strings: `SolarWeb` (a name, neutral only), `Production`, `Profitability`, `Costs`, `Day`, `Month`, `Year`,
  `LoadingSolarWebData`, `SolarWebPremiumHint`, `OtherConsumers` ("Other", in `de`, `fr`, `it`, `rm`, `gsw`), `FirmwareUpdateAvailable(Text)`, `ShowChangelog`, in every culture
  file where the word differs (`fr` has no `Production`). Series names come from Solar.web in the server's culture.

## Not done yet

- The dialog runs against the production server from the client (the developer's screenshot of 2026-09-22 is
  the 21.09 production day chart served from the cache). The consumers were verified live on 2026-12-03: the year
  2026 in the desktop client with the Wattpilot, eight sub-meters and "Other" beside the balance.
- The battery state bubbles (`BattOperatingState`) are still not drawn. The tooltip exists since 2026-09-20 (see
  *The tooltip* above) but only shows the series' values; the day chart could show the bubbles as markers whose
  text joins the tooltip near them.
- The live login **works from the production server** (verified 2026-09-20 against `home.hochstaetter.de`: the
  month chart came back with real data, the cached answer in 0.2 s). The same test showed a day chart taking over
  30 s during Fronius' Sunday maintenance, hence the 90 s timeout. The maintenance page's markup and status code
  were not captured - it was gone by the time it was looked for - so it is recognized by its two headings only.
- Nothing warms the cache, so the first request for an old month goes to Solar.web while the client waits. A
  background fill of past months could come later, paced by the same gate.
- Fronius sells a Solar.web Query API (`api.solarweb.com`, access key) - the fallback if the portal changes.
