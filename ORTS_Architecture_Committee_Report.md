# Open Rails Web API Changes for External Control Stands

Prepared for: Open Rails architecture committee review
Prepared by: Bill Kaufman, with AI-assisted drafting
Version: 57, 2026-12-04 06:37 CST
Branch: `feature/web-external-commands`, compared with Open Rails T1.6.1-610
(commit `a15ea5b`, imported unmodified; the work began on T1.6.1-449)

## Executive summary

This report describes the net changes in the fork compared with Open Rails
T1.6.1-610, the current testing version. Appendix A has the change-by-change
record and evidence.

**Purpose.** An external control stand is a real locomotive cab, or another
program, that drives Open Rails through the Web API Open Rails already has.
To do that reliably it needs three things:

- every command to arrive and be applied;
- every control to be reachable;
- the locomotive's state to be readable in one dependable reply.

**Scope.** The net change is 23 source files (3,063 lines added, 87 removed),
of which 5 new files (1,621 lines) are the version 1 train data API
in section 4.1 and 1 new file (143 lines) is the access control in
section 4.5. It touches only:

- the Web API and the web server that serves it;
- the external-device input path, which the Web API and RailDriver share;
- two thread-safety spots in `Train.cs`;
- four read-only properties on `MSTSSteamLocomotive` that copy values the
  cab gauges already show;
- three new user settings and their place on the Options window's System
  tab (section 4.5).

Nothing else changes: no physics, no keyboard or mouse handling and no
content files (`.eng`, `.cvf`, routes). Code, names and comments use
"External" for this work; no product name appears in the code.

**The changes, in two parts.**

**Part 1: fixes to Open Rails as it is today.** These correct existing
behavior and are needed whether or not anything in Part 2 is adopted. Most
were found while building a control stand on the existing Web API.

1. **Bug fixes (section 1).** Ten defects in code Open Rails ships today:
   - Web API and RailDriver commands lost or only partly applied
     (1.1 to 1.5);
   - a dictionary shared by two threads without a lock (1.6);
   - Web API reads failing, or ending the simulation, while the train or
     signal lists changed (1.7);
   - a reverser command lost while the throttle winds down (1.8);
   - every Web API reply costing the simulation frames: a client polling
     about ten times a second cut the frame rate to a third (1.9);
   - the external path skipping the keyboard's dynamic brake check on the
     reverser (1.10).
2. **Build fixes (section 2).** A fresh copy of the source would not build
   on a PC that had never compiled Open Rails before, because the shader
   compiler's tool manifest was missing. Build output also showed up in git
   as changed files.

**Part 2: new capabilities.**

3. **Input expansion (section 3).** Before, the Web API could work only
   eight control types. Now it can press any command the keyboard has,
   through the same path RailDriver uses. The committee is asked how
   actions added in future should reach the Web API.
4. **Train data API and other new output (section 4).** A working
   implementation of the proposed "API for train data" (4.1): `/api/v1`
   items and actions, and a WebSocket subscription that pushes the chosen
   values at a set period, so a client no longer polls. It has a
   demonstration web page and is offered as a basis for agreeing the
   details of the proposal. Also: `/API/LOCOMOTIVEFILES` (the `.eng` as
   text) and an `EOT` row on `/API/TRAINDRIVINGDISPLAY`. An earlier polled
   approach was dropped because it lowered the frame rate (4.4); with the
   subscription the frame rate held at 95 to 100 on the test PC. Access
   control is included (4.5): only this PC can drive unless the user
   allows other computers in Options.

| Group | Proposed for inclusion | Points for review |
|---|---|---|
| 1. Bug fixes | Yes, on their own | Recommended: keep the retry for the signal list reads (1.7); apply the dynamic brake check to every external device (1.10). |
| 2. Build fixes | Only if still missing | They only affect building from a fresh copy. |
| 3. Input expansion | Yes | Recommended: every `UserCommand`, plus the End-of-Train actions. Question: how future actions reach the Web API. |
| 4. `/api/v1` train data API | Yes, once its details are agreed | Data catalog (now complete for `v1`), update rate, `player` id (4.1). |
| 4. Access control | Yes, before `/API/COMMANDS` and `/api/v1` are released | Changes current behavior: driving from another computer needs the new Options setting (4.5). |
| 4. `/API/LOCOMOTIVEFILES` | Yes | Read-only; returns only the file of the locomotive being driven. |
| 4. `EOT` row on `/API/TRAINDRIVINGDISPLAY` | Yes | The same EOT state the Train Driving window shows. |

---

# Part 1. Fixes to Open Rails as it is today

These changes correct existing behavior. They stand on their own: they are
needed whether or not the new capabilities in Part 2 are adopted.

## 1. Bug fixes

Each of these is a defect in code Open Rails ships today, in the existing
Web API and the external-device input path. They are needed whether or not
the new capabilities in Part 2 are adopted. Most were found while building
a control stand on the existing interfaces. Fixes 1.1 to 1.8 and 1.10 are
on the external-device path, which only the Web API and RailDriver reach.
Fix 1.9 is in the web server itself and helps every Web API client.
Keyboard and mouse input does not pass through any of this code.

### 1.1 A new control's first value of `0.0` was ignored

- **Problem:** an external control is created the first time it is sent.
  Its stored value started at `0.0`, so a first value of `0.0` looked like
  "no change" and was never applied. For example, the first Auto Brake
  Release of a session did nothing.
- **Change:** the stored value starts as `NaN`, which never equals a real
  value (`ExternalDeviceCabControl`, `UserInputExternal.cs`).
- **Effect on existing behavior:** only the first value of a new control behaves
  differently, and only when it was being lost.

### 1.2 A repeated `POST /API/CABCONTROLS` value was ignored

- **Problem:** a value equal to the last one sent was ignored, even when the
  control had since been moved by other means. For example, after Auto
  Brake was moved by `/API/COMMANDS`, a second Release to `0.0` did nothing.
- **Change:** every `POST /API/CABCONTROLS` is applied (`WebServer.cs`,
  `SetCabControls`).
- **Effect on existing behavior:** a POST is a deliberate request for a position.
  Applying a value that is already correct is harmless. RailDriver does not
  use this handler.

### 1.3 Headlight moved only one step per frame

- **Problem:** two headlight steps arriving in the same frame (Off to Bright)
  stopped at Dim.
- **Change:** the headlight case steps until it reaches the requested
  position, at most 25 steps (`MSTSLocomotiveViewer.cs`).
- **Effect on existing behavior:** a single-step change behaves exactly as before.

### 1.4 The first move of a control could be lost

- **Problem:** the web thread adds a new control to the dictionary, then
  sets its value. If `UserInput.Handled()` ran between the two, it cleared
  the change before `HandleUserInput()` had read it. For example, the first
  throttle move of a session was lost.
- **Change:** a control's `Changed` flag is cleared only by the loop that
  applies it (`UserInputExternal.cs`, `MSTSLocomotiveViewer.cs`).
- **Effect on existing behavior:** the flag is cleared at the same point in the frame as
  before; the race window is gone.

### 1.5 Moving a control from an external device did not reset the alerter

- **Problem:** the keyboard resets the alerter when the throttle, a brake,
  the dynamic brake or the reverser is moved. The external-device path
  calls `SetThrottlePercent` and the other absolute setters directly, so it
  never reset the alerter. Only the Alerter button could.
- **Change:** those cases call `AlerterReset` with the same event the
  keyboard uses, only when the control's value actually changed
  (`MSTSLocomotiveViewer.cs`).
- **Effect on existing behavior:** this is the keyboard's own behavior. A device that
  repeats the same value does not keep the alerter quiet.

### 1.6 `ExternalDeviceState.Commands` was used by two threads without a lock

- **Problem:** the web thread writes the dictionary while the Updater
  thread reads it, which caused a NullReferenceException.
- **Change:** a lock around the dictionary (`UserInputExternal.cs`,
  `WebCommand.cs`).
- **Effect on existing behavior:** no behavior change; only the lock is new.

### 1.7 Web API reads of train data failed when the train or signal lists changed

- **Problem:** `Train.GetTrainInfo()` and `BuildSectionString` read lists
  that the simulation changes at the same time. When a list changed during
  the read, .NET raised `InvalidOperationException` ("Collection was
  modified; enumeration operation may not execute"). In `GetTrainInfo()`
  the Web API request failed. In `BuildSectionString`, used by HUD page 7,
  it ended the simulation.
- **Change:** `GetTrainInfo()` is retried (up to 3 times) on that
  exception. `BuildSectionString` uses its own copy of `TrainsOccupying()`
  (`Train.cs`).
- **Effect on existing behavior:** when no exception occurs, nothing
  changes. A lock would also work; the retry is recommended because it
  adds no waiting to the simulation thread.

### 1.8 A reverser command arriving while the throttle winds down was lost

On a real locomotive the reverser handle is mechanically locked unless the
throttle is at Idle and the dynamic brake is off. An external control stand
has that physical lock, so its reverser only moves when both handles are
already home. Open Rails has to agree with the stand: otherwise the stand
shows Forward while the simulated locomotive stays in Center, and the train
will not load.

- **Problem:** when the throttle handle reaches Idle, Open Rails'
  `ThrottlePercent` does not drop to 0 at once; it winds down over a moment.
  A reverser command arriving in that moment is refused by `SetDirection`
  (`ThrottlePercent >= 1`), which is correct. But `SetDirection` returned
  nothing, so the external-device path could not tell a refusal from
  success. The command was then dropped for good, because it is only sent
  again when the handle moves again. The client cannot time around this:
  nothing it can read says when the wind-down has finished.
- **Observed:** the stand's reverser in Forward while Open Rails stayed in
  Center for many seconds (once about 24 seconds), until something else
  moved. Client-side timing cannot avoid it, as explained above.
- **Change:** `SetDirection` returns `true` when the locomotive ends up in
  the requested direction and `false` when the throttle check refuses it
  (`MSTSLocomotive.cs`). On `false` the external-device path keeps the
  command and tries again each frame until it is applied, or a new value
  replaces it (`MSTSLocomotiveViewer.cs`).
- **Effect on existing behavior:** the throttle check itself is unchanged. Every other
  caller ignores the return value, as it ignored `void` before. The keyboard
  does not use this path. The only change anyone sees is that a command
  that used to be lost is applied once it is allowed.

### 1.9 Each Web API request cost the simulation frames

- **Problem:** a client polling the Web API about ten times a second (the
  earlier attempt in section 4.4) cut the frame rate from about 75 to the
  low 20s. In another session it fell from over 200 to 30-60. The test PC was an ARM64 laptop
  (Snapdragon X2) running the x64 build of Open Rails under emulation, so
  the effect is larger there than on a typical PC; the cause is the same on
  every PC. A plain `curl` loop with no other program shows the same drop.
- **Cause:** in `WebServer.cs`, `SerializationCallback` made a new
  `JsonSerializerSettings` with a new `XnaFriendlyResolver` for every reply.
  Newtonsoft keeps its contract cache (the reflection over each type it
  writes) inside the resolver, so every request repeated that reflection
  and its allocations. The extra garbage collections pause the Updater and
  Render threads, even though the request itself runs on the web server's
  thread. EmbedIO's console logger also wrote a line for every request,
  although Open Rails has no console.
- **Change:** the settings and resolver are made once, as a static field,
  and the EmbedIO console logger is removed when the server starts
  (`WebServer.cs`).
- **Result:** with the change, the frame rate held while the control stand
  polled.
- **Effect on existing behavior:** the JSON written is exactly the same. Newtonsoft's
  resolver cache is documented as safe to share between threads. Only the
  console logger is removed; Open Rails' own log is unchanged.

### 1.10 The external path skipped the keyboard's dynamic brake check on the reverser

- **Problem:** the keyboard refuses a reverser move while the dynamic brake
  is applied, while the throttle is above Idle, or above 1 m/s
  (`ReverserControlForwards` and `ReverserControlBackwards`). The
  external-device path calls `SetDirection` directly, and `SetDirection`
  checks the throttle only. So a Web API client could move the reverser
  with the dynamic brake applied, which the keyboard (and a real cab) would
  not allow.
- **Change:** for the Web API device, a move into Forward or Reverse is
  refused while the dynamic brake is applied, and retried each frame as in
  4.1 (`MSTSLocomotiveViewer.cs`).
- **A move to Center is never refused.** On a real locomotive, losing
  generator field drops power to the reverser's Forward and Reverse
  contacts, so the reverser goes to Center whatever the handles are doing.
  A control stand sends Center for that reason, and it must always go
  through.
- **Effect on existing behavior:** `SetDirection` and the keyboard path are unchanged. A
  locomotive with no dynamic brake is never affected.
- **Recommendation:** apply the check to every external device, so the
  external path follows the keyboard's dynamic brake rule. Today it applies
  to the Web API device only. The keyboard's speed check (above 1 m/s) is
  not added to the external path.

---

## 2. Build fixes

These change no program code. They only affect building Open Rails from a
fresh copy of the source.

### 2.1 The shaders would not compile on a PC that had never compiled Open Rails before

- **Problem:** on a PC that had never built Open Rails, the
  RunActivity build failed at the post-build step. `PostBuildActions.bat`
  runs `dotnet tool restore` and then `dotnet tool run mgfxc` to compile
  each `.fx` shader. The T1.6.1 source has no dotnet tool
  manifest (`.config/dotnet-tools.json`). So the restore found nothing to
  install, and every shader failed with "Cannot find a tool in the manifest
  file that has a command named 'mgfxc'". The program could not be built
  at all.
- **When it appears:** `dotnet tool run` looks
  for a manifest in the source folder and then in every folder above it.
  A PC that already has a manifest listing `mgfxc` somewhere above the
  source, or a `.config` folder left from an earlier copy, builds without
  error. Only a clean PC with a fresh copy shows the problem.
- **Change:** add `.config/dotnet-tools.json`, which names `dotnet-mgfxc`
  version 3.8.1.303, the same version as the MonoGame package the project
  already uses.
- **Note:** if the current Open Rails source already has this file, no
  change is needed.

### 2.2 Build output showed up as changed files

- **Problem:** Open Rails builds into a `Program` folder at the top
  of the source, and Visual Studio keeps per-developer launch settings in
  `Source/RunActivity/Properties/`. Neither was in `.gitignore`. After every
  build, git listed the whole build output as new files, which hides real
  changes and makes it easy to commit build output by mistake.
- **When it appears:** a global git ignore setting, or a setup that builds
  somewhere else, hides these folders.
- **Change:** two `.gitignore` entries: `/Program/` and
  `Source/RunActivity/Properties/`.
- **Note:** as for 5.1, only needed if the current source does not already
  ignore these folders.

---

# Part 2. New capabilities

These add new ways for an external device to work with Open Rails. They
build on the fixes in Part 1.

## 3. Input expansion: every control reachable from the Web API

**Before:** `/API/CABCONTROLS` drives only eight control types: throttle,
reverser, train brake, dynamic brake, engine brake, headlight, speed
selector and wipers. Any other control works only when the locomotive's cab
view (`.cvf`) happens to draw it. Horn, bell, sanders, pantograph, alerter,
DPU commands and most other controls cannot be reached from outside the
game. Whether they can be reached also changes from one locomotive to the
next.

**After:** the Web API can press and release any `UserCommand` the keyboard
has, whatever the cab view contains. It uses the path RailDriver buttons
already use.

- `UserInput.IsPressed`, `IsReleased` and `IsDown` also check
  `UserInput.WebDeviceState`, the same way they check RailDriver
  (`RDState`) (`UserInput.cs`).
- `ExternalDeviceState.SetCommandState` registers a button for a command
  the first time it is sent (`UserInputExternal.cs`).
- New `GET` and `POST /API/COMMANDS` (`WebServer.cs`, `WebCommand.cs`). The
  POST takes `[{ "Command": "ControlHorn", "Pressed": true }, ...]` and
  returns the names it did not recognize.
- Three End-of-Train actions that have no keyboard command (Comm Test,
  Disarm, Arm Two-Way) are accepted by name. They call the same command
  classes as the mouse.

**Effect on existing behavior:** keyboard, mouse and RailDriver handling is not changed
or reordered. The new checks only take effect for a command a client has
sent. Every command goes through the same handlers as the keyboard, so the
simulation applies its usual rules.

**New controls stay reachable.** The command list is built from the
`UserCommand` enum when Open Rails starts, so a keyboard command a
contributor adds later is reachable from the Web API with no change to the
Web API code. The gap is actions that have no keyboard command, such as the
three End-of-Train actions, which only a window's mouse buttons reach. Today
they are listed by hand.

**Decision needed: how new mouse-only actions reach the Web API.** A
client finds out which commands exist with `GET /api/v1/commands`, as in
the train data API proposal (section 4.1), so discovery is already covered.
What is not covered is how the server fills that list. Keyboard commands
are added automatically from the `UserCommand` list. An action a
contributor adds without a keyboard command, such as a button in a window,
has to be added to the Web API by hand, or it cannot be reached from
outside the game. We ask the committee to decide how this should be
handled.

One possible approach: every user action that changes the simulation is
already created as a `Command` class so the command log can record and
replay it (`Orts.Simulation/Common/Commands.cs`). The Web API could find
these classes automatically when it starts, so a new action is reachable
without a separate Web API change.

**Recommendation:** make every `UserCommand` available to the Web API, as
it is now, and add the End-of-Train actions.

---

## 4. Train data API and other new output

### 4.1 Train data API, version 1

James Ross, an Open Rails architect, proposed an "API for train data": versioned URLs
under `/api/v1` for players, trains, cars, cabs, controls and commands,
and a WebSocket subscription that pushes chosen values at a set period.
This fork has a working implementation of it, so the proposal can be seen
running and its open points discussed against working code. The full
description is in `Source/RunActivity/Viewer3D/WebServices/ApiV1/README.md`.

- **Version:** the API stays at `v1` while it is developed and reviewed,
  including any changes the committee asks for. The version number goes up
  only for a change made after `v1` has been released to the Open Rails
  community.
- **What it does:** GET on collections and items returns JSON; POST on a
  control or command carries out an action and reports per item whether it
  worked. The WebSocket at `/api/v1/websocket` takes a `subscribe` message
  with a list of fields (an item path and a property) and a period, and
  then sends the values in the same order every period.
- **Why a subscription:** a control stand needs the train's state about
  ten times a second. The polled approach tried first (section 4.4) did not
  meet that rate without costing the simulation frames. A subscription
  parses the field list once and then only sends values. Nothing runs
  while no client is subscribed, and a slow client gets fewer messages
  rather than a growing queue.
- **Measured:** with the demonstration page subscribed, the frame rate
  held at 95 to 100 on the test PC (Snapdragon X2, x64 Open Rails under
  emulation). On the same PC, a control stand polling the earlier
  endpoint of section 4.4 about ten times a second, with the web server
  fix of section 1.9, ran at 65 to 75.
- **Data catalog:** the proposal names the URLs but not the properties.
  The implementation offers, split between train, car and control:
  locomotive, brake and safety values (`LocomotiveStatus.cs`); steam
  (boiler, steam chest, water glass, fire, tender, injectors) and electric
  (line and pantograph voltage, circuit breaker) locomotives; distributed
  power for each locomotive and the train; every car (position, brakes,
  coupler force, bearing temperature, doors, pantograph); and the signals
  and route ahead as the Track Monitor shows them (`TrainDataCatalog.cs`).
  Units are fixed (PSI, m/s, m, kg, A, N, V, liters), and a value the
  object does not have is `null`. The catalog can change without changing
  the URL structure.
- **Controls:** throttle, dynamic brake, train brake, engine brake,
  reverser (steam: cutoff), headlight, wipers, cruise control speed, steam
  heat, and on steam locomotives blower, damper, firebox door, injectors 1
  and 2, small and large ejector. Each is listed only when the locomotive
  has it, and each is set from the locomotive, whether or not the cab view
  draws it. Every keyboard command and the End-of-Train actions are
  commands.
- **Choices made for the proposal's open points** (each can be changed):
  a special id `player` that always follows the player's train,
  locomotive and cab (numbered ids change when a train splits or joins); a
  period down to 0.05 s and an `onChange` option, so a short horn or bell
  is not missed; controls taken from the locomotive, not the cab view
  (`.cvf`); commands with `pressed` (hold, like a key) and `pulse` (press
  once); End-of-Train actions as commands; simulation time and pause state
  in every data message; invalid fields reported back by index.
- **Demonstration page:** `http://<pc>:2150/TrainDataApi/index.html`
  (linked from the web server's start page). It subscribes to the player's
  train, locomotive and controls, shows the values live with the message
  rate and simulation time, moves the controls, sends commands and shows
  the reply of any GET.
- **Changes to existing code:** the web server registers the new module
  and controller before `/API`; the code that stores a cab control value
  from `POST /API/CABCONTROLS` moved into
  `ExternalDeviceState.SetCabControl`, with a lock, so both APIs use it;
  the End-of-Train action list became `internal` so `/api/v1` can reuse
  it; the external cab control handler in `MSTSLocomotiveViewer.cs` sets
  the steam and steam heat controls with the same setters the cab view
  uses, instead of only through a drawn cab control. Existing `/API/...` replies are unchanged.
- **Not included:** TCP and TSV (the proposal implements only WebSocket
  and JSON for now), and remote multiplayer players.

### 4.2 `/API/LOCOMOTIVEFILES`

Returns the player locomotive's `.eng` file as text (`LocomotiveFiles.cs`).
A client uses it for details the simulation does not publish, for example
whether the `.eng` has a `VigilanceMonitor` block. Without one, the alerter
never runs.

- It takes no file name from the caller, so it can only return the file of
  the locomotive being driven.
- The `.cvf` is not returned: a cab view can leave controls out, so it is
  no reliable source of locomotive data.
- It is read-only: it can show the `.eng` file but cannot change anything
  in the simulation.
- Use from another computer is not proposed until access control
  (section 4.5) is in place.

### 4.3 `EOT` row on `/API/TRAINDRIVINGDISPLAY`

The End-of-Train device state, as the in-game Train Driving window already
shows. It is sent only when the train has an EOT.

### 4.4 Earlier attempt: polling for the train's state

Before the train data API, a single polled endpoint was tried to read all
the data a control stand needs without parsing the HUD pages. It was
dropped because it lowered the simulator's frame rate.

- **Impact:** a client asking about ten times a second cut the frame rate
  from about 75 to the low 20s on the test PC.
- **Why:** every request built and sent a full reply whether anything had
  changed or not, and the web server's handling of each reply (section
  1.9) allocated memory on every request. The resulting garbage
  collections pause the simulation and render threads.
- **Result:** the subscription model of section 4.1 sends only the values
  a client asks for, at the rate it asks for, with no per-request cost.

### 4.5 Access from other computers

The web server in Open Rails T1.6.1-610 starts with every session and
listens on every network address of the PC (`http://*:2150`), with no
password. Stock Open Rails already accepts `POST /API/CABCONTROLS`, which
moves the throttle, brakes and reverser, so today any computer that can
reach the PC on that port can drive the player's train. Windows shows a
firewall prompt the first time Open Rails listens on the network; if the
user allows it, the port is open to the local network.

`/API/COMMANDS` and the train data API (section 4.1) widen what a remote
client can do, so access control should be settled before they are
released. Implemented (`WebServerAccess.cs`):

- **Reading stays open; control is local by default.** GET requests and
  subscriptions are answered for any address, as now. Requests that change
  the simulation (`POST` to `/API/CABCONTROLS`, `/API/COMMANDS` and the
  `/api/v1` actions) are accepted only from the same PC unless the user
  turns on remote control.
- **A user setting to allow control from other computers,** off by
  default, in the Menu's Options window on the System tab ("Web server:
  allow control from other computers"), with a list of allowed addresses
  (IP addresses and IPv4 ranges; empty allows any) and an optional key
  that the client sends in the `X-Control-Key` header. Saved with the
  other user settings (`WebServerAllowRemoteControl`,
  `WebServerAllowedAddresses`, `WebServerControlKey` in `UserSettings.cs`).
- **A refused request gets `403 Forbidden`** with a message that names the
  setting, so a user knows why a remote control stand cannot drive.
- **Not included:** a setting to turn the web server off or to listen on
  this PC only, and the Switch Panel and Train Car Operations pages, which
  use their own WebSockets. Both are open for the committee.

This affects the existing `POST /API/CABCONTROLS` as well, so it is a
change to current behavior for anyone who drives Open Rails from another
computer today; the setting gives them a way to keep doing so.

**Effect on existing behavior:** sections 4.2 and 4.3 are new and
read-only. Section 4.1 adds new routes and can move the player's controls,
as `/API/CABCONTROLS` and `/API/COMMANDS` already can. No existing reply
or simulation code changes. Section 4.5 changes one thing: a request that
drives Open Rails from another computer is refused until the user turns
on the new setting.

---

## 5. Proposed next steps

The changes will be submitted through the process in Open Rails'
`Docs/Contributing.md`:

1. **One pull request per bug fix or feature,** from a public fork of
   `openrails/openrails`, each on its own branch made from the default
   branch and targeting it. Each change is moved from this fork onto the
   current default branch first. None of the problems fixed here are fixed
   in T1.6.1-610.
2. **Part 1 first.** Each bug fix in section 1 gets a Launchpad bug report
   (https://bugs.launchpad.net/or), linked in its pull request description.
   The build fixes in section 2 are submitted only if the current source
   still needs them.
3. **Each feature in Part 2** (input expansion, section 3; train data API,
   4.1; `/API/LOCOMOTIVEFILES`, 4.2; `EOT` row, 4.3; access control, 4.5)
   gets:
   - a roadmap card on Trello, or a link to the existing card or blueprint
     for the "API for train data" proposal;
   - a discussion in the Elvas Tower "OR General Feedback" forum, open at
     least a week, with its points resolved;
   - a draft pull request, marked ready for review when the discussion is
     complete. It can be approved once the roadmap card is approved.
4. **Order of the features:** access control (4.5) is submitted before, or
   together with, input expansion and the train data API, because both let
   a client drive the train.
5. **Before each pull request is marked ready,** check it against the code
   requirements in `Docs/Contributing.md`: C# 7.3, unit suffixes on every
   measured value, and the multi-threading rules. The fixes in sections
   1.6 and 4.1 use a lock on data shared with the web server thread; they
   will be changed to the copy-and-replace pattern the guide describes if
   the reviewers prefer it.
6. **Performance measurements** for the `/api/v1` subscription, taken with
   the Debug information HUD page on a typical x64 PC, go in the train data
   API pull request, alongside the ARM64 results in sections 4.1 and 4.4.
7. **Documentation:** each feature pull request updates the Web Server
   section of the Open Rails manual for its endpoints and settings.

Our recommendations:

- Make every `UserCommand` available through `/API/COMMANDS`, plus the
  End-of-Train actions (section 3).
- Keep the retry for the signal list reads (section 1.7).
- Apply the dynamic brake check on the reverser to every external device
  (section 1.10).
- Release the train data API with the catalog of section 4.1, which
  covers steam, distributed power, every car, signals, the route and the
  remaining controls.
- Keep control from another PC off by default, with an allow-list and an
  optional shared key, applied to the existing `POST /API/CABCONTROLS` as
  well (section 4.5, implemented).

Decision needed from the committee:

- How should actions that contributors add in future without a keyboard
  command (mouse-only actions) be added to the Web API's command list?
  Section 3 offers one possible approach.

---

# Appendix A: Change history and evidence

This appendix is the original change-by-change record, in commit order,
with the root cause, evidence and regression risk of each change. It
includes steps that were later corrected; sections 1 to 4 above give the
net result.

The issues were found while building a hardware control stand that drives
Open Rails through the Web API; "the control stand" below means that
client. Since 2026-12-01 the code uses neutral "External" names: the
`/API/TRAINDRIVINGDISPLAY` query is `external=true`, the rows are named
`External ...`, and the alerter properties are `ExternalVigilanceState`,
`ExternalVigilancePenaltyInS` and `ExternalVigilanceAlarmTimeS`. The entries
below use those names throughout.

## A1. `55a3abc` — Prototype: route arbitrary UserCommand button state through the web API

**What changed:** `UserInput.WebDeviceState` (an `ExternalDeviceState`,
previously used only for continuous `CabControls`) is now also wired into
`UserInput.IsPressed`/`IsReleased`/`IsDown`, mirroring the existing RailDriver
(`RDState`) check. Adds `ExternalDeviceState.SetCommandState()` to lazily
register and update an `ExternalDeviceButton` per `UserCommand`, and new
`GET`/`POST /API/COMMANDS` endpoints.

**Root cause / motivation:** `/API/CABCONTROLS` only drives a locomotive's
simulation methods for a hardcoded handful of `CabViewControlType`s (THROTTLE,
DIRECTION, TRAIN_BRAKE, DYNAMIC_BRAKE, ENGINE_BRAKE, FRONT_HLIGHT,
ORTS_SELECTED_SPEED_SELECTOR, WIPERS), or for any other control only if it
happens to be rendered from the current locomotive's CabView (`.cvf`). Horn,
sanders, bell, pantograph, DPU commands, and most everything else were
unreachable from outside the game regardless of CVF content — a real
capability gap, not a bug in existing behavior.

**Evidence:** Direct reading of `UserInput.cs`, `UserInputExternal.cs`, and
`MSTSLocomotiveViewer.HandleUserInput()`'s CVF-gated switch; documented in
detail in `External_Control_Notes.md` (added in this same commit), including
the specific alternative considered and rejected (extending
`SwitchesOnPanel`'s hardcoded 40-slot grid) and the test procedure used to
confirm the new endpoints.

**Regression risk:** Additive only — new dictionary, new endpoints, and three
new `if` checks in `IsPressed`/`IsReleased`/`IsDown` that only take effect
when `WebDeviceState` has a registered button for that command (never true
unless something has POSTed to `/API/COMMANDS`). No existing input path
(keyboard, mouse, RailDriver) is touched or reordered.

## A2. `c45e5ba` — Add missing dotnet local-tool manifest for mgfxc

**What changed:** Adds `.config/dotnet-tools.json` pinned to match the
referenced `MonoGame.Framework.WindowsDX 3.8.1.303` package.

**Root cause:** `PostBuildActions.bat` runs `dotnet tool restore` then
`dotnet tool run mgfxc ...` for each `.fx` shader, but the shared source tree
had no tool manifest, so restore found nothing and every shader compile
failed with "Cannot find a tool in the manifest file that has a command
named 'mgfxc'." This is a build-environment prerequisite, unrelated to the
web-commands work — RunActivity did not build at all without it.

**Evidence:** Direct build failure reproduced locally; version pinned to
match the already-referenced MonoGame package version.

**Regression risk:** None — adds a missing build-tooling file; changes no
runtime code.

## A3. `58090ee` — Ignore `/Program` build output directory

**What changed:** `.gitignore` only, to cover the `Program/` folder that
`RunActivity.csproj` and related projects build straight into.

**Root cause / Evidence:** Build output was showing up as untracked/dirty
working-tree noise; not covered by the existing `.gitignore`.

**Regression risk:** None — `.gitignore` has no effect on build or runtime
behavior.

## A4. `8b0837c` — Report unrecognized UserCommand names from POST /API/COMMANDS

**What changed:** `POST /API/COMMANDS` now returns
`{ Unrecognized: string[] }` listing any POSTed `Command` names that did not
parse against the `UserCommand` enum.

**Root cause:** Caught during manual testing: a misspelled `Command` value
was silently ignored, so the POST "succeeded" with no visible indication
anything was wrong — indistinguishable from "posted, but nothing in the game
reacted."

**Evidence:** Direct reproduction (POSTing a bad command name) during
integration testing of commit 1's new endpoint.

**Regression risk:** Purely additive response field; does not change what
commands are accepted or how they are applied. Existing callers that ignore
extra response fields are unaffected.

## A5. `c52d0c9` — Add EOT CommTest/Disarm/ArmTwoWay actions to /API/COMMANDS

**What changed:** Special-cases three End-of-Train device action names
("EOTCommTest", "EOTDisarm", "EOTArmTwoWay") in `SetCommands()`, invoking the
same `EOT*Command` classes the existing mouse handler already uses.

**Root cause:** These three actions have no `UserCommand`/keyboard binding in
the base game at all — they are reachable only by mouse-clicking their
`CabViewControlType` on a rendered cab view, so they were unreachable through
the new generic `/API/COMMANDS` path added in commit 1.

**Evidence:** Reading of the existing mouse-click handler for these controls
and of `Simulator.cs`'s `EOT*Command.Receiver` update-on-locomotive-change
logic, confirming no further wiring was required.

**Regression risk:** Additive — three new recognized action-name strings in
`SetCommands()`; invokes the same command classes the mouse path already
uses, through the same `Receiver` each already keeps current. No existing
path is altered.

## A6. `f2dd758` — Fix external CabControls silently dropping a control's first 0.0 value

**What changed:** `ExternalDeviceCabControl`'s backing field (`UserInputExternal.cs`)
is now seeded with `float.NaN` instead of the implicit `0.0` default.

**Root cause:** `ExternalDeviceCabControl.Value`'s setter only sets
`Changed = true` when the incoming value differs from the current value. A
freshly-created control (created the first time any `CabControl` type is
POSTed) starts with a C# float default of `0.0` — the same value as a
legitimate first Release (Auto Brake) or Neutral (Direction) command. So the
very first POST of `0.0` for a brand-new control looked like "no change from
default," `Changed` was never set, and
`MSTSLocomotiveViewer.HandleUserInput()`'s `if (!kvp.Value.Changed) continue;`
silently skipped applying it. Every later `0.0` POST worked correctly because
by then the field held some other real value, so a return to `0.0` was a
genuine, detectable change.

**Evidence:** Bill reported the control stand's very first Auto Brake Release at fresh
session startup never took effect (ORTS kept showing a minimum brake
application), while every subsequent Release later in the same session
worked with the identical client-side command. Root cause confirmed by
reading `ExternalDeviceCabControl.Value`'s setter and
`WebServer.SetCabControls()`'s control-creation path together.

**Regression risk:** `NaN` never equals any real value, including itself
(IEEE 754), so this only changes behavior for the very first value applied to
a freshly-created control — previously silently dropped when it happened to
equal `0.0`, now correctly applied, matching every other value already
handled correctly. This affects both the Web API and RailDriver, since both
share `ExternalDeviceCabControl`; RailDriver's continuous polling produces a
real (non-default) value on its very first read as well, so this seeding
change does not alter its observed behavior — it only fixes the case that was
broken (a fresh control's first value coinciding with the default `0.0`).

## A7. `5489bcb` — Fix Release silently dropped when it repeats CabControls' cached value

**What changed:** `WebServer.cs`'s `SetCabControls()` (the `/API/CABCONTROLS`
POST handler) now forces `state.Changed = true` unconditionally on every
POST, rather than relying solely on `ExternalDeviceCabControl.Value`'s
equality check.

**Root cause:** Auto Brake's graduated notches are reached entirely through
`/API/COMMANDS`' press-and-hold pulse commands, never touching the
`/API/CABCONTROLS` dictionary. Release and Emergency are the only two states
that POST an absolute `TRAIN_BRAKE` value, and Release always posts the same
value, `0.0`. After the first Release correctly changed the cached value from
its NaN-seeded default (fix 6) to `0.0`, every subsequent Release re-posted
that identical `0.0`, which the cache already held — so `Changed` never fired
again, and `HandleUserInput()` silently skipped re-applying it, even though
the real brake position had since moved away from `0.0` via the separate
commands path.

**Evidence:** Bill reported that after the first Release worked, no further
Release was possible for the rest of the session; confirmed against the control stand's
log showing the brake notch frozen at the last Increase/Decrease pulse
position regardless of how many Release requests followed. Root cause traced
by reading `SetCabControls()` together with the graduated-brake command path.

**Regression risk:** Change is scoped to the Web API's `/API/CABCONTROLS`
POST handler only — RailDriver's own continuous-polling dedup, which still
needs `Value`'s equality check to avoid redundant work every frame, is
unchanged (RailDriver never goes through `SetCabControls()`). A POST to this
endpoint is an explicit, deliberate, infrequent command from an external
controller asserting a desired state; always applying it is the correct
semantics for that call pattern and cannot make a POST "more wrong" than it
already was — worst case for any other value is a redundant re-application of
a value that was already correct, which is harmless (the same code path
these controls already execute every time `Changed` is legitimately true).

## A8. `d4a4049` — Fix FRONT_HLIGHT dropping intermediate steps under external-device control

**What changed:** `MSTSLocomotiveViewer.HandleUserInput()`'s `FRONT_HLIGHT`
case replaced a single `if`/`if` pair (at most one Headlight
increment/decrement per call) with a pair of `while` loops, capped at 25
iterations (`MaxHeadlightSteps`).

**Root cause:** `HandleUserInput()` runs once per game frame and only acts
when `ExternalDeviceCabControl.Changed` is set; `Changed`/`Value` only ever
reflect the *latest* posted value, with no record of intermediate values. An
external device that paces a multi-step change as separate POSTs (e.g.
the control stand's client walking Off→Dim→Bright as two POSTs roughly 75ms apart) can
have two or more POSTs land before the next `HandleUserInput()` call. Because
the old code only ever moved Headlight by one step per call, a queued change
of more than one step silently lost every step past the first, with no later
trigger to catch up. The removed comment's claim that "changing Headlight
more than one step at a time doesn't work for some reason" was this same
symptom being observed without its cause having been previously found.

**Evidence:** Confirmed against the control stand program retest logs
(control stand log `20260921_073607`): every POST the control stand sent was logged as sent, in
the correct order and value, but an Off→Bright change landed only as far as
Dim on the first attempt; a subsequent, more time-spaced identical change
tracked perfectly. This isolates the defect to same-tick POST collisions in
the `CabControls` dictionary rather than a client-side dispatch bug. Root cause
confirmed by reading `HandleUserInput()`'s `FRONT_HLIGHT` case directly.

**Regression risk:** This code path (`external.CabControls`, where
`external` is `UserInput.RDState` or `UserInput.WebDeviceState`) is reached
only by RailDriver and the Web API; ordinary mouse/keyboard input uses a
separate `ChangedValue`-based switch elsewhere in the same file and is
untouched. For any single-step change — the common case for RailDriver's
continuous physical control, and for any device that never posts faster than
one frame apart — each `while` loop executes its body exactly once, identical
to the old `if`/`if` pair; this is a strict generalization of the existing
behavior, not a change for callers who never collide. The only behavioral
difference is that a value more than one step away is now reached in a
single call instead of being silently dropped, which is the documented
intent of the surrounding `CabControls` mechanism (see fixes 6 and 7, which
independently document and fix the same "dictionary caches latest-value-only"
mechanism for other controls). The 25-iteration cap bounds worst-case work
per call and guards against a corrupted or wildly out-of-range value from any
external device; Headlight has 3 defined states today, so the cap is never
reached in normal operation.

## A9. `997d74f` — Fix external CabControls' first-ever command being silently dropped

**What changed:** `ExternalDeviceState.Handled()` (`UserInputExternal.cs`) no
longer clears `CabControls` entries' `Changed` flag itself. That clear moves
into `MSTSLocomotiveViewer.HandleUserInput()`'s `CabControls` loop
(`kvp.Value.Changed = false;`), immediately after each entry's `Value` is
read and applied.

**Root cause:** `WebServer.SetCabControls()` creates a brand-new
`ExternalDeviceCabControl` the first time any given `CabControl` type is
POSTed, and swaps it into `UserInput.WebDeviceState.CabControls` via a
copy-on-write dictionary replacement — needed so the concurrent `foreach` in
`HandleUserInput()` never sees a "collection modified" exception. That swap
happens *before* the new control's `Value`/`Changed` are set, in a separate
statement a moment later on the same HTTP thread. Meanwhile
`Viewer.Update()` calls `HandleUserInput(elapsedTime)` and then, immediately
after, `UserInput.Handled()`, every single frame. `Handled()` used to clear
every `CabControls` entry's `Changed` flag via its own independent, freshly
re-read pass over `CabControls.Values` — so if the HTTP thread finished
writing `Value`/`Changed = true` on the brand-new entry sometime after
`HandleUserInput()` had already iterated the *old* dictionary reference
(correctly missing the brand-new key — it should be picked up next frame)
but before that same frame's `Handled()` call ran, `Handled()` would see the
new entry via its fresh, post-swap read and clear `Changed` right back to
`false` — having never been read by `HandleUserInput()` at all. The command
was then gone for good; nothing else re-sets `Changed` for an unchanged
value. Every *later* move of the same control worked, because by then the
dictionary entry already existed, so the copy-on-write swap (the only way
this window opens) never happened again for that control.

**Evidence:** Bill reported Throttle's very first move of a session (Idle →
Notch 1) never took effect in OpenRails, but resetting to Idle and returning
to Notch 1 immediately afterward worked, and every later move worked too.
Confirmed against control stand log `20260921_104518`: the control stand logged
`Control Input: Throttle | ORTS: 0.125` for the first move (so the control stand did send
it), yet OpenRails' Throttle position never changed until the second
attempt. Root cause confirmed by reading `SetCabControls()`'s
dictionary-swap-then-assign ordering together with `Viewer.Update()`'s
adjacent `HandleUserInput()`/`Handled()` calls and `ExternalDeviceCabControl`
itself.

**Regression risk:** Scoped to `CabControls`' `Changed`-flag lifecycle only,
for both RailDriver and the Web API (both share the same
`ExternalDeviceState`/`HandleUserInput()` path). RailDriver's `CabControls`
dictionary is populated once at startup rather than grown on demand via HTTP
POSTs, so this exact race window was far less reachable for it — but the fix
is uniformly correct either way: every `CabControls` entry's `Changed` flag
is now cleared by, and only by, the same loop that just read its `Value`, so
no dictionary-reference asymmetry can reopen this class of bug for any
future `CabControls` source. `Commands`/buttons (a plain, non-copy-on-write
dictionary, and not implicated in the reported symptom) are unaffected —
`Handled()` still clears those exactly as before, unchanged by this commit.

## A10. `efa5eb0` — Add EOT device state row to /API/TRAINDRIVINGDISPLAY

**What changed:** `TrainDrivingDisplay.cs` (backs `/API/TRAINDRIVINGDISPLAY`)
gains a conditionally-emitted `"EOT"` row — `FirstCol = "EOT"`,
`LastCol = train.EOT.EOTState.ToString()` — guarded by `train.EOT != null`.

**Root cause / motivation:** The control stand's EOTDump control trips its own PCS light
locally but was producing no real emergency brake application in OpenRails
(brake pipe/EQ unchanged). Traced to `EOT.EmergencyBrake()` (the method
behind the `ControlEOTEmergencyBrake` UserCommand the control stand already dispatches
via `/API/COMMANDS`, added in fix 1's follow-ons) being a no-op whenever the
player hasn't mounted a virtual EOT device on the train (`Train.EOT ==
null`), or has mounted one that isn't yet in exactly `EOTstate.ArmedTwoWay`
— both are correct, intentional OpenRails behavior (a rear-end dump needs a
real, ready rear-end device), but the control stand had no way to distinguish "no/unarmed
EOT, command correctly ignored" from "EOT present and it worked."

The native in-game popup, `TrainDrivingWindow.cs`, already has exactly the
needed telemetry — a `Train.EOT != null`-guarded row printing
`EOTState.ToString()` — but it was never wired into the Web API; its
web-exposed twin, `TrainDrivingDisplay.cs`, was simply missing the
equivalent block. The only EOT state otherwise reachable from the Web API is
through `/API/CABCONTROLS`' CVF-gated `ORTS_EOT_STATE_DISPLAY` control,
which needs the current locomotive's `.cvf` to render that specific gauge
(the per-`.eng` dependency this project avoids elsewhere), and even then
can't distinguish "no EOT" from "EOT present but `Disarmed`" (both read back
as a `0` fraction, since `MSTSLocomotive.GetDataOf()`'s EOT routing only
calls into `EOT.GetDataOf()` when a prior, CruiseControl-first read is still
exactly `0`, and `EOTstate.Disarmed` is itself ordinal `0`).

**Evidence:** Direct reading of `EOT.cs` (the `EOTstate` enum — `Disarmed`,
`CommTestOn`, `Armed`, `LocalTestOn`, `ArmNow`, `ArmedTwoWay` — and
`EmergencyBrake(bool)`'s own `if (EOTState == EOTstate.ArmedTwoWay)` guard),
`TrainDrivingWindow.cs`'s existing equivalent block, `TrainDrivingDisplay.cs`
(confirmed no `Train.EOT`/`EOTState` reference existed anywhere in the file
before this change), and `ControlValue.cs`/`MSTSLocomotive.GetDataOf()`'s
CABCONTROLS routing (confirmed the `0`-ambiguity described above).

**Regression risk:** Purely additive — one new conditionally-emitted row,
reusing a field (`EOTState`) and guard pattern (`train.EOT != null`) that
already exist and are already displayed via the equivalent native popup. No
existing row, field, or client parsing an existing `FirstCol` name is
touched. `TRAINDRIVINGDISPLAY` has no fixed row count or ordering contract
— existing rows in this same method are already conditional throughout
(e.g. the `Sander` row immediately above this addition) — so an additional
row is not a breaking change for any existing consumer.

## A11. `0b09d57` — Fix reverser Direction command silently dropped by throttle interlock, with retry

**Note on history:** An earlier version of this exact fix (`288c891`/`dc76975`,
using a slightly different mechanism - see below) was committed and then
reverted (`b195e78`/`fcb0956`) earlier in this project, at Bill's direction,
in favor of solving the symptom entirely on the control stand's side instead: "I would
rather not play with that section of ORTS as they would likely not want to
accept that change, or at least look at my changes as suspect and then never
approve the entire patch." It is reinstated here, in a cleaner form (a real
return value instead of an in-place `continue`), because three subsequent
rounds of a client-only fix (an electrical-interlock latch, later debounced)
could not fully resolve the reported symptom - see Evidence below - and the
reason why is structural: the rejection this fix addresses is genuinely
silent and unobservable from outside OpenRails, no matter how the control stand's own
logic is redesigned. Bill re-requested an ORTS-side fix once this became
clear, specifically so it can go to this committee for review rather than
carry more client-side workarounds for an ORTS-side defect.

**What changed:**
- `MSTSLocomotive.SetDirection(Direction direction)` (`MSTSLocomotive.cs`) is
  now `bool`-returning instead of `void`: `true` if the locomotive ends up in
  the requested direction (already-there counts as success), `false` only
  when rejected because `ThrottlePercent >= 1`. The body that applies a
  direction change is otherwise byte-for-byte unchanged, just moved under two
  separate, named early-return guards instead of one combined `if`.
- `MSTSLocomotiveViewer.HandleUserInput()`'s external-device (Web API/
  RailDriver) `CABViewControlTypes.DIRECTION` case now checks that result. On
  rejection, it leaves the `CabControls` entry's `Changed` flag set (skipping
  the loop's usual `kvp.Value.Changed = false` for that entry only) instead
  of letting the command be dropped, so the identical requested value is
  retried automatically every subsequent frame until it either applies or is
  superseded by a new POST.

**Root cause:** `SetDirection()` has always silently no-oped when
`ThrottlePercent >= 1` - a real, intentional interlock (don't move the
reverser under power) - but gives the caller no way to distinguish "applied"
from "silently rejected." A human at a lever/keyboard at least gets an
audible cue regardless of outcome (`StartReverseIncrease`/
`StartReverseDecrease`'s unconditional `Simulator.Confirmer.Confirm()`
calls), but the external-device path used by the control stand and RailDriver calls
`SetDirection()` directly with zero feedback of any kind. Because
`CabControls`' `Changed` flag is cleared unconditionally right after this
switch (fix 9, `997d74f`) and `ExternalDeviceCabControl.Value` only re-flags
`Changed` on an actual value change, a rejected command was never retried -
it stayed dropped until some unrelated event happened to post a distinct
value again.

`ThrottlePercent` does not reach 0 instantly when an external client commands
Throttle-Idle; it only reaches 0 once `ThrottleController`'s own notch-ramp
finishes easing down over real elapsed time. Any external device that
(correctly) waits for its own local throttle-idle bookkeeping before sending
the reverser-restore command is still racing this ramp from outside, because
OpenRails exposes no live, authoritative "throttle has actually reached
idle" signal that reliably reaches every client - see the open item below.
So a silently-dropped reverser command was reproducible no matter how
carefully an external client timed its retry.

**Evidence:**
- Original finding, control stand log `20260921_154044`: reverser sometimes stayed
  at Center for many seconds (once ~24s) after the control stand re-commanded Forward, and
  sometimes recovered almost immediately - intermittent and, from the control stand's side
  alone, unexplained.
- After Bill's direction to solve this in the control stand instead (an electrical-
  interlock latch on the control stand side, `838cc8f`, later debounced, `bdb5254`),
  three further full test sessions on a confirmed-current control stand build
  (control stand log `20260921_200457`, control stand log `20260921_201643`,
  control stand log `20260921_203913`) all showed the same underlying symptom:
  the control stand's own interlock unlocks and immediately re-sends "Forward" (confirmed
  by `Reverser: Forward Rvr Bits: 1 Raw: 1 ORTS: 1` in the log, logged the
  instant after the control stand's own lock releases), but `/API/TRAINDRIVINGDISPLAY`'s
  `Direction` row never leaves `"N"` for the rest of that GenField-restored
  period - the command is dropped by OpenRails with nothing in the control stand's own
  visibility to explain why, because there is nothing OpenRails exposes that
  could explain why. This is the same silent rejection as the original
  finding, just observed through a different, more elaborate client-side state
  machine that still cannot see or work around it.
- Confirmed by reading `SetDirection()` and
  `MSTSLocomotiveViewer.HandleUserInput()`'s `CABViewControlTypes.DIRECTION`
  case together in this fork (`feature/web-external-commands`), which is what
  the control stand is built and tested against - confirmed directly with Bill.

**Regression risk:** Same analysis as the original `288c891`: scoped to the
non-steam branch of `CABViewControlTypes.DIRECTION` under external-device
control only (RailDriver and the Web API share this path; mouse/keyboard
input uses a separate `ChangedValue`-based switch elsewhere in this file and
is untouched). For the common case where `SetDirection()` succeeds
immediately, behavior is identical to before - `Changed` still clears the
same frame. `SetDirection()`'s new `bool` return is discarded exactly like
the old `void` by every other call site (`StartReverseIncrease`/
`StartReverseDecrease` in the same file, `MSTSDieselLocomotive.cs`,
`MSTSElectricLocomotive.cs`), so none of them can be affected. The only
user-visible change anywhere is that a command previously dropped for good
now retries until it takes effect - which cannot be a regression, since
"dropped for good" was already the least useful possible outcome for an
external client.

**Open item above, closed 2026-09-22:** a later test showed that the
`Throttle`/`Regulator` row on `/API/TRAINDRIVINGDISPLAY` is delivered and
read correctly. `TrainDrivingDisplayList()` was never at fault, and no Open
Rails change is requested for it.

## A12. `fe2a7e9`, corrected by `d53df02` — Add Web-API-only mechanical reverser interlock for Dynamic Brake

**Status: demonstration for committee review, not yet proposed for merge upstream.**

**Correction note:** `fe2a7e9` (as originally committed and first reported to
Bill) applied the Dynamic Brake check to *every* requested direction,
including a request into Center (`Direction.N`). Bill caught this during
review before it was ever hardware-tested: on a real locomotive, GenField
supplies power directly to the Reverser's Forward and Reverse holding
contacts, so losing GenField forces the reverser to Center
**unconditionally**, regardless of Throttle or Dynamic Brake position - a
separate, unconditional, power-loss-driven mechanism from the voluntary-move
mechanical interlock this fix targets. As originally written, `fe2a7e9`
would have incorrectly blocked the control stand's own GenField-driven Center-forcing
command whenever Dynamic Brake happened to be non-zero at that moment,
undermining the reverser-interlock behavior this fork's fixes 8-11 built.
`d53df02` corrects this by exempting `Direction.N` from the check. The
description below reflects the corrected (`d53df02`) behavior.

**What changed:** In `MSTSLocomotiveViewer.HandleUserInput()`'s external-device
loop (`foreach (var external in externalDevices)`, the same loop fix 11
touches), the `CABViewControlTypes.DIRECTION` case now additionally checks,
**only when `external == UserInput.WebDeviceState` and the requested
direction is Forward or Reverse (never Center)**: if the locomotive's
current `Direction` differs from the requested one, and
`Locomotive.DynamicBrakeController?.CurrentValue > 0`, the command is
treated as rejected (`commandRejected = true`) without ever calling
`SetDirection()`. `SetDirection()` itself is completely unchanged.
RailDriver (`external == UserInput.RDState`) and the keyboard/mouse path
(`ReverserControlForwards`/`ReverserControlBackwards`, and the
`ChangedValue`-based switch elsewhere in this file, neither of which ever
executes inside this loop) are both explicitly excluded and receive zero
behavioral change. A request into Center is always let through to
`SetDirection()` regardless of Dynamic Brake position.

**Root cause / motivation:** Per Bill, a real hardware control stand has a
physical mechanical interlock that prevents a *voluntary* reverser move -
engaging Forward or Reverse - unless the throttle *and* the dynamic brake
handle are both at Idle/Off. `SetDirection()`'s existing check
(`ThrottlePercent >= 1`, added in fix 11) already covers the throttle half
for every caller; Dynamic Brake has never been checked by `SetDirection()`
at all, for any caller, keyboard included. Separately, per Bill's later
clarification, GenField loss forces the reverser to Center by removing
power from the Forward/Reverse contacts directly - an unconditional,
different mechanism that must never be blocked by this (or any) interlock,
which is why `Direction.N` requests are exempted. A RailDriver device's
reverser lever has no such mechanical lockout (confirmed by Bill: "This
interlock does not exist on a Raildriver, only real controls"), so this is
intentionally not a change to the shared interlock every external device
relies on - it is additive and specific to the control stand's own web-API path.

**Evidence:** Not yet tested against live hardware/ORTS (see Testing status
below) - this entry documents the demonstration built for that purpose,
following Bill's explicit request: "I suggest you make the necessary
changes to ORTS so we can demonstrate this all works. Then we go to the
committee to ask for it to be applied to the production releases."

**Regression risk:** Low, and narrower in scope than fix 11. The new check
can only ever change behavior for the Web API device specifically
(`external == UserInput.WebDeviceState`), and only for a voluntary
Forward/Reverse engagement; it is unreachable for RailDriver, for the
keyboard/mouse path, for a request into Center, and for any locomotive with
no `DynamicBrakeController` (the null-conditional `?.` makes the check
`false` in that case, matching the exact same null-safety pattern already
used by `ReverserControlForwards`/`ReverserControlBackwards` for this same
field). Reuses the existing `commandRejected`/retry plumbing from fix 11
rather than adding new state, so a blocked command is retried automatically
every frame - identical in shape to the existing throttle-idle rejection,
just gated on a different condition and a different device.

**What is intentionally not included:** This does not add a Dynamic Brake
(or Speed) check to `SetDirection()` itself, and does not touch
`ReverserControlForwards`/`ReverserControlBackwards` (the keyboard path) in
any way - per Bill: "Definitely leave the keystroke handler alone... Only
the web interface." It also does not add any operator-facing warning/buzzer
(`Simulator.Confirmer.Warning`) for this or the existing throttle
rejection - that was raised and discussed separately as a follow-on
question (see the control stand program's own session notes) and intentionally deferred:
wiring a warning to a per-frame retry needs new edge-triggered state to
avoid firing continuously for as long as a command stays blocked, which is
a larger, separate change from this one. It also does not exempt
`Direction.N` from `SetDirection()`'s own `ThrottlePercent >= 1` gate,
even though that gate is arguably also electrically incorrect for a
Center request (per Bill, real hardware forces Center regardless of
Throttle position too, not just Dynamic Brake). This was raised to Bill
as an explicit question rather than changed unilaterally, since
`SetDirection()` is shared by every caller including the keyboard path;
**Bill's decision: leave keyboard/`SetDirection()` behavior exactly as
is.** Per Bill: "For keyboard functions, leave the behavior as is. We
need to focus on the Web interface and real controls. With a Keyboard,
the assumption is they do not have a GenField or any of these controls
so they should assume they are all on and have no affect over keyboard
handling." `SetDirection()` therefore remains untouched, and this is now
considered closed rather than open.

## A13. `ad1128f` — Make ExternalDeviceState.Commands thread-safe

**Status: not yet compiled or retested** (no MSBuild access from the shell it was written in). Found from Bill's crash report, 2026-10-19.

**Symptom:** Open Rails ended the session twice in one control stand test run with `System.NullReferenceException` at `Dictionary.FindValue` <- `TryGetValue` <- `ExternalDeviceState.IsPressed` (`UserInputExternal.cs`) <- `UserInput.IsPressed` <- `Viewer.HandleUserInput` <- `Viewer.Update`.

**Cause:** `ExternalDeviceState.Commands` is a plain `Dictionary`. The web server's POST handler changes it (`SetCommandState` -> `RegisterCommand` inserts a key the first time a command is used, which can resize the dictionary) while the updater thread reads it several times per frame (`IsPressed`, `IsReleased`, `IsDown`, `Handled`). A `Dictionary` is not safe for a read during a write, and a read that lands in the middle of a resize can throw inside `FindValue`. The `CabControls` dictionary already avoids this with a copy-on-write swap; `Commands` had no protection.

**Fix:** every access to `Commands` in `ExternalDeviceState` now takes one private lock, and `/API/COMMANDS` GET (`GetWebCommandValueList`, `WebCommand.cs`) enumerates a copy (`RegisteredCommands()`) instead of the live keys. No behavior change when there is no overlap; the lock is held for a dictionary lookup only.

**Generic:** applies to the Web API device state regardless of locomotive or route.

---

## A14. `4f5a6fc` — Retry Train.GetTrainInfo() when the signal lists change underneath it

**Status: not yet compiled or retested.** Found from Bill's debugger capture, 2026-10-19.

**Symptom:** `System.InvalidOperationException: Collection was modified; enumeration operation may not execute` thrown from `Train.GetTrainInfoManual` (`Train.cs`, first seen at the forward-signal loop, later at the backward-signal loop) <- `Train.GetTrainInfo` <- `TrainDrivingDisplay.TrainDrivingDisplayList` <- `ORTSApiController.TrainDrivingDisplay` (`WebServer.cs`) on an EmbedIO request thread. Visual Studio breaks on it; continuing, Open Rails keeps running.

**Cause:** `GetTrainInfoManual` enumerates `PlayerTrainSignals[n][...]` and `PlayerTrainSpeedposts[n]` (plain `List`s) from the web request thread while the simulation thread rebuilds them. A `List` throws when it is changed during a `foreach`. The in-game Track Monitor and Train Driving windows call the same method from the UI thread and have the same exposure, but are polled less often than a web client.

**Fix:** `GetTrainInfo()` now makes up to three attempts (the old body is unchanged, renamed `GetTrainInfoOnce()`), catching only `InvalidOperationException`; if all three fail it returns an empty `TrainInfo` instead of throwing. A retry nearly always succeeds because the lists change only at the instant the simulation thread updates them. All callers (web and in-game) benefit with no change on their side.

**Generic:** applies to every route and locomotive; only changes behavior in the case that previously threw.

---

## A15. `ee2dec4` — BuildSectionString no longer uses the shared TrainsOccupying() list

**Status: not yet confirmed by a retest.** Found 2026-10-29 from a simulator crash while the Web API was being polled.

**Symptom:** the simulator ended with `System.InvalidOperationException: Collection was modified; enumeration operation may not execute` in the `foreach` over the train list in `TestTrainAhead` (`Train.cs`) on the simulation thread.

**Cause:** `Train.BuildSectionString` (called for the HUD route, `GET /API/HUD/7`, from a web request thread) built its list of occupying trains through the shared `TrackCircuitState.TrainsOccupying()` helper. That helper reuses and clears one list that the simulation thread is also enumerating inside `TestTrainAhead`, so a web request could clear the list in the middle of the simulation thread's `foreach`.

**Fix:** `BuildSectionString` now takes its own private copy, `new List<TrainRouted>(TrainOccupy.Keys)`, inside a `try/catch` for `InvalidOperationException`. It no longer touches the shared list, so the web thread can no longer disturb the simulation thread. Output is unchanged when the two do not overlap; if the copy itself collides with a change to `TrainOccupy`, that one call falls back instead of throwing.

**Generic:** applies to every route and locomotive; only the HUD/string-building path is affected, and only in the case that previously could crash.

---

## A16. `8efee47` — Ignore Visual Studio launch settings

**Status: build tooling only; no runtime effect.**

`.gitignore` now ignores `Source/RunActivity/Properties/` (the per-user Visual Studio launch settings), so a developer's local debug profile does not appear as an untracked change. No source file is touched.

---

## A17. `2df3a08`, corrected by `87b7a68` — External cab controls reset the alerter, as the keyboard does

**Status: bug fix; RailDriver and Web API devices only.**

Moving the throttle, train brake, independent brake, dynamic brake or reverser from the keyboard goes through `StartThrottleIncrease`, `StartTrainBrakeIncrease`, `StartEngineBrakeIncrease`, `StartDynamicBrakeIncrease`, `ReverserControlForwards` and their decrease twins, which all call `AlerterReset(...)`. An external device sets the same controls through the absolute `SetThrottlePercentWithSound`, `SetTrainBrakePercent`, `SetEngineBrakePercent`, `SetDynamicBrakePercentWithSound` and `SetDirection` calls in `MSTSLocomotiveViewer.HandleUserInput`, and none of those reset the alerter. On a hardware control stand (the control stand over `/API/CABCONTROLS`) the alerter could therefore only be reset with the Alerter button (`ControlAlerter`), never by working the controls (found by Bill on 2026-11-10).

Each of those five cases now calls `Locomotive.AlerterReset(...)` with the same `TCSEvent` the keyboard path uses (`ThrottleChanged`, `TrainBrakeChanged`, `EngineBrakeChanged`, `DynamicBrakeChanged`, `ReverserChanged`; the reverser only when the command was applied, not when the interlock rejected it). The reset is made only when the call actually changed the control (the controller value, or `Locomotive.Direction`, differs from before). The first version (`2df3a08`) reset on every pass through a case, but `WebServer.SetCabControls` sets `Changed = true` on every POST, and the control stand re-posts unchanged values (for example the independent brake at 0 about once a second), so the alerter was reset continuously and never fired (found by Bill on 2026-11-10). Comparing old and new values means a device that repeats the same value does not keep the alerter quiet. Keyboard and mouse input never reach this loop and are unchanged.

---

## A18. `f886837` and `8f46ab4` — Read-only External rows on `/API/TRAINDRIVINGDISPLAY?external=true`

**Status: new capability (additive, read-only); only when the request has `external=true`.**

**What changed:** `TrainDrivingDisplay.TrainDrivingDisplayList` takes a new optional `fireRows` argument (default `false`), and the `/API/TRAINDRIVINGDISPLAY` route a new `[QueryField] bool external`. With `external=true` the reply ends with these extra rows (`AddExternalRows`); every number is written with the invariant culture:

| Row | Source |
|---|---|
| `External Engine` | file name of `WagFilePath` (a client re-reads the notches when it changes) |
| `External Brake Notches` | `Type,Percent,Smooth,Name;...` from `TrainBrakeController.Notches`, in `.eng` order; Percent is the TRAIN_BRAKE percent where the notch starts, scaled as `MSTSNotchController.SetPercent` does |
| `External Feed Valve` | `TrainBrakeController.MaxPressurePSI` |
| `External Min Reduction` / `External Full Reduction` | `MinReductionPSI` / `FullServReductionPSI` |
| `External Main Res Max` | `MaxMainResPressurePSI` |
| `External Alerter State` / `Seconds` / `Alarm Time` | VigilanceMonitor state, seconds left before the penalty, alarm time (`Custom` when the engine runs a custom TCS script) |

`8f46ab4` adds three read-only properties to `MSTSTrainControlSystem` (`TrainControlSystem.cs`) for the alerter rows: `ExternalVigilanceState`, `ExternalVigilancePenaltyInS` and `ExternalVigilanceAlarmTimeS`, plus `ScriptedTrainControlSystem.DefaultScript` (the built-in script, or null for a custom one). They only read the existing timers.

**Root cause:** not a defect. A control stand sets its automatic brake handle positions from the engine's real notches and shows the feed valve setting and the alerter countdown. None of these values was available through the Web API.

**Evidence:** The control stand program uses these rows to build its Auto Brake handle table from the engine's notches; confirmed by Bill on 2026-11-19.

**Regression risk:** None. Without `external=true` the reply is byte-for-byte the same, so the browser Train Driving page and the in-game windows are unchanged. The new properties are read-only.

---

## A19. `e843daa`, `a59996c`, `3baa523`, `b23af0c`, `11256aa` — New `/API/LOCOMOTIVESTATUS`: the player locomotive and train in one JSON reply

**Status: experimental; not proposed for inclusion.** Polling it about ten times a second did not meet the performance goal; the train data API (entry 23, report section 4.1) replaces it and uses the same values.

**What changed:** a new route in `ORTSApiController` (`WebServer.cs`), in its own `#region` like the existing ones:

```csharp
[Route(HttpVerbs.Get, "/LOCOMOTIVESTATUS")]
public LocomotiveStatus LocomotiveStatus() => Viewer.GetWebLocomotiveStatus();
```

and a new file `Source/RunActivity/Viewer3D/WebServices/LocomotiveStatus.cs` with the public struct `LocomotiveStatus` and the extension `GetWebLocomotiveStatus(this Viewer)`. This follows the pattern of the existing JSON endpoints (`/API/TRAININFO` → `TrainInfo.cs`, `GetWebTrainInfo`): one upper-case word under `/API`, a public struct DTO in its own file, serialized by the existing Newtonsoft setup. The project is SDK-style, so no project file change is needed.

The reply has `ApiVersion` (1), `ClockTime`, `Paused` and four groups:

- **Locomotive:** file, car id, display name (`.eng` Name), type, speed, maximum speed, acceleration, direction, throttle percent and notch, dynamic brake percent/status/active, amps, load percent, maximum amps, tractive and dynamic brake force, horn, bell, sander (and sander blocked above the sanding speed), wheel slip, headlight, compressor, engine RPM, engine state, main power, traction cut-off relay, fuel and maximum fuel.
- **Brakes:** brake pipe, brake cylinder, equalizing reservoir, main reservoir (and its maximum), air flow, display units, train brake value/state/status, emergency, emergency push button, TCS emergency and full service, engine brake value, bail off, the locomotive's own hand brake, feed valve, minimum and full service reduction, and the train brake notch list.
- **Safety:** alerter state, seconds and alarm time, alerter display, penalty, overspeed warning, cab signal aspect, speed limit.
- **Train:** length, number of cars, last car speed, brake pipe and brake cylinder pressure (null when the locomotive runs alone), EOT state.

Units are fixed (PSI, m/s, m/s², m, liters, N, A, s, cfm) and a value the locomotive does not have (no diesel engine, no VigilanceMonitor, no EOT) is `null`, so a client never has to parse units or wording. Values are read from the same simulation objects, and with the same formulas, as `MSTSLocomotive.GetDataOf` (`LOAD_METER`, `WHEELSLIP`, `ALERTER_DISPLAY`, `THROTTLE_DISPLAY`) uses for the cab gauges.

The follow-up commits: `a59996c` sends no last car values when the locomotive runs alone (as the HUD shows none); `3baa523` makes `HandBrake` the player locomotive's own hand brake, not any car in the train (Bill: the cab indicator shows the locomotive only); `b23af0c` restores `WebServer.cs` line endings (no code change); `11256aa` adds `Locomotive.Name` so a client can show the road number.

**Root cause:** not a defect in Open Rails, but a gap. Until now a control stand had to read the HUD pages (`/API/HUD/0`, `/API/HUD/1`, `/API/HUD/2`) and `/API/TRAINDRIVINGDISPLAY` and parse display text. That text is built for people: its wording, column order, units and abbreviations change between releases, with the player's metric/imperial setting and with the brake system, and some values only appear in some HUD modes. Every such change silently broke the control stand's readings.

**Evidence:** The control stand program now reads this one endpoint about once a second. Bill's control stand log `20261130_104036` shows "Open Rails has /API/LOCOMOTIVESTATUS (version 1)", and the cab values were confirmed on 2026-11-30. The control stand still falls back to the HUD pages when the endpoint answers 404, so it keeps working with stock Open Rails.

**Regression risk:** None for existing users. The endpoint is new; no existing route, DTO or simulation code is changed. It only reads values, on the web server thread, as the existing `/API/TRAININFO` and `/API/HUD` routes already do. `ApiVersion` lets the reply grow later without breaking clients.

---

## A20. `e843daa`, `3baa523` — New `/API/LOCOMOTIVEFILES`: the player locomotive's `.eng` as text

**Status: new capability (additive, read-only). Proposed for the public release.**

**What changed:** a new route `[Route(HttpVerbs.Get, "/LOCOMOTIVEFILES")]` in its own `#region` of `WebServer.cs`, and a new file `LocomotiveFiles.cs` (struct `LocomotiveFiles` with `Eng { Path, Text, Error }`, extension `GetWebLocomotiveFiles(this Viewer)`). It returns the text of the player locomotive's `.eng` file (`WagFilePath`, read with `File.ReadAllText`, which honors the UTF-16 byte order mark of MSTS files). If the file cannot be read, `Error` says why and `Text` is null.

The first version (`e843daa`) also returned the cab view `.cvf` files. `3baa523` removed them: a cab view can leave controls out, so it is no source of locomotive specifics, and what it does carry (such as the load meter range) Open Rails already copies into the locomotive and `/API/LOCOMOTIVESTATUS` sends.

**Root cause:** not a defect. A control stand needs details the simulation does not publish, for example whether the `.eng` has a `VigilanceMonitor` block (without it the alerter never runs, so the control stand warns the operator), and the brake controller and current limits.

**Evidence:** The control stand reads it once when `Locomotive.File` changes, not every cycle, and logs a warning when the `.eng` has no `VigilanceMonitor` block. Tested by Bill 2026-11-30 with PR #77.

**Regression risk:** None. New endpoint, read-only. It takes no file name or path from the caller: it can only return the file of the locomotive being driven, so it cannot be used to read other files on the PC.

---

## A21. `357fe06` — `External Compressor` row on `/API/TRAINDRIVINGDISPLAY?external=true`

**Status: new capability (additive, read-only); only when the request has `external=true`.**

**What changed:** one more row in `TrainDrivingDisplay.AddExternalRows` (entry 18): `External Compressor`, `On` or `Off` from `MSTSLocomotive.CompressorIsOn` (the value the HUD already shows as Compressor). It is written before the brake controller check, so it is always sent.

**Root cause:** not a defect. The control stand's cab display has an Air Comp marker, and the compressor state was not in any Web API reply except as HUD text.

**Evidence:** The control stand uses it on its cab display (merged as fork PR #3 on 2026-11-30). `/API/LOCOMOTIVESTATUS` (entry 19) carries the same value as `Locomotive.Compressor`, so the control stand only needs this row on the older read path.

**Regression risk:** None, same as entry 18: without `external=true` the reply is unchanged.

---

## A22. `25d0198` — Web server: reuse the JSON serializer settings and drop the console logger

**Status: bug fix (performance); every Web API reply.**

**What changed:** `WebServer.cs`. `SerializationCallback` uses one static `JsonSerializerSettings` (indented, `XnaFriendlyResolver`) in place of a new one per reply. `CreateWebServer` unregisters `Swan.Logging.ConsoleLogger` before building the server.

**Root cause:** Newtonsoft caches its contract for each type inside the contract resolver. A new resolver per reply threw the cache away, so each reply repeated the reflection over every type it wrote, with the allocations that go with it. The garbage collections that followed paused the Updater and Render threads. EmbedIO's console logger also formatted and wrote a line per request, with no console to show it.

**Evidence:** on 2026-12-03 Bill measured the frame rate on the test PC (Snapdragon X2, x64 Open Rails under emulation): over 200 with no client, 30-60 with the control stand program polling `/API/LOCOMOTIVESTATUS` about ten times a second. A `curl` loop on the same endpoint with the control stand program closed dropped it from about 75 to the low 20s, which put the cost inside Open Rails. The endpoint's own handler takes no locks and does little work, which pointed at the shared reply path. After the change Bill reported the frame rate held ("Everything worked great"). Merged as fork PR #6.

**Regression risk:** Low. The JSON written is the same. A shared resolver is the use Newtonsoft documents and is thread-safe. Removing the console logger only removes output nobody sees.

---

## A23. `508da14`, `8e66773` — Train data API, version 1 (demonstration): `/api/v1` and WebSocket subscription

**Status: new capability (additive), demonstration for the committee.**

**What changed:** new folder `Source/RunActivity/Viewer3D/WebServices/ApiV1/` with `TrainDataItems.cs` (objects, properties, id lookup, actions), `TrainDataApiController.cs` (REST routes) and `TrainDataSubscriptionModule.cs` (WebSocket at `/api/v1/websocket`), and `README.md`; new page `Web/TrainDataApi/index.html` with a link on the start page. Existing files: `WebServer.cs` registers the module and controller before `/API`; `UserInputExternal.cs` gains `ExternalDeviceState.SetCabControl` (the value store and copy-on-write of `POST /API/CABCONTROLS`, now under a lock, used by both APIs); `LocomotiveStatus.cs` parts and `WebServer.EOTActions` become `internal`; `RunActivity.csproj` lists the new files. `8e66773` shows the simulation time on the demonstration page as HH:MM:SS.

**Root cause:** not a defect. The proposal had no running example, and its open points (data catalog, update rate, following the player, controls, command semantics) are easier to settle against working code.

**Evidence:** built and run by Bill on 2026-12-03 with the demonstration page ("Everything worked great"); the only issue raised was the time format, fixed by `8e66773`. Merged as fork PR #7 on 2026-12-03. Bill asked that the demonstration page be kept for demonstrations.

**Regression risk:** Low. New routes only; `/API/...` replies are unchanged. The `POST /API/CABCONTROLS` path now goes through `SetCabControl`, which does the same steps under a lock. The subscription runs on thread pool threads and only while a client is subscribed.


---

## A24. `17074cc` — Train data API v1: complete catalog, remaining controls, access control

**Status: new capability (additive), with one change to current behavior (access control).**

**What changed:** new `ApiV1/TrainDataCatalog.cs` (every car, steam, electric, distributed power, signals and route ahead) and `WebServerAccess.cs` (access control); `TrainDataItems.cs` lists the new controls and adds the catalog to the train and car items; `TrainDataSubscriptionModule.cs` reads the route-ahead values only for a train whose fields ask for them; `MSTSLocomotiveViewer.cs` sets the steam and steam heat controls from the locomotive; `MSTSSteamLocomotive.cs` gains four read-only properties (water glass level, steam chest pressure, back pressure, manual firing) that copy private values the cab gauges show; `UserSettings.cs` gains `WebServerAllowRemoteControl`, `WebServerAllowedAddresses` and `WebServerControlKey`, shown on the Options window's System tab (`Options.cs`, `Options.Designer.cs`); `POST /API/CABCONTROLS`, `POST /API/COMMANDS` and the `/api/v1` actions call `WebServerAccess.CheckControl` first. The README and the demonstration page (key box, route-ahead values) are updated.

**Root cause:** not a defect. Completes the catalog planned in section 4.1 and the access control proposed in section 4.5.

**Evidence:** built and run by Bill on 2026-12-03 (US Central) on the test PC (Snapdragon X2, x64 Open Rails under emulation): it worked, and with the demonstration page subscribed the frame rate held at 95 to 100. A control stand build that still polled `/API/LOCOMOTIVESTATUS` ran at 65 to 75.

**Regression risk:** Medium for remote users only: a control stand on another computer that drives Open Rails today through `POST /API/CABCONTROLS` is refused until the user turns on the new setting. Low otherwise: read-only additions, and the new control cases only handle cab control types that previously went to the drawn cab control, with the same setters.

---

## Summary table (commit history)

| Commit | Date (UTC) | Type | Files touched | Committee-relevant risk |
|---|---|---|---|---|
| `55a3abc` | 2026-09-17 | New capability (additive) | `UserInput.cs`, `UserInputExternal.cs`, `WebCommand.cs` (new), `WebServer.cs` | Low — additive, gated on new dictionary |
| `c45e5ba` | 2026-09-17 | Build tooling | `.config/dotnet-tools.json` (new) | None — no runtime effect |
| `58090ee` | 2026-09-17 | Build tooling | `.gitignore` | None — no runtime effect |
| `8b0837c` | 2026-09-17 | Diagnostics (additive) | `WebServer.cs` | None — additive response field |
| `c52d0c9` | 2026-09-17 | New capability (additive) | `WebServer.cs` | Low — additive, three new names |
| `f2dd758` | 2026-09-20 | Bug fix | `UserInputExternal.cs` | Low — only changes first-value behavior for fresh controls |
| `5489bcb` | 2026-09-20 | Bug fix | `WebServer.cs` | Low — scoped to Web API POST handler only |
| `d4a4049` | 2026-09-21 | Bug fix | `MSTSLocomotiveViewer.cs` | Low — strict generalization of prior single-step behavior |
| `997d74f` | 2026-09-21 | Bug fix | `UserInputExternal.cs`, `MSTSLocomotiveViewer.cs` | Low — moves an existing clear to a race-free location; no new behavior for callers who never hit the race |
| `efa5eb0` | 2026-09-21 | New capability (additive) | `TrainDrivingDisplay.cs` | None — one new conditional row, mirrors existing native-popup behavior |
| `0b09d57` | 2026-09-22 | Bug fix | `MSTSLocomotive.cs`, `MSTSLocomotiveViewer.cs` | Low — additive return value; retry only replaces a permanent silent drop |
| `fe2a7e9` | 2026-09-22 | New capability (additive, demonstration) | `MSTSLocomotiveViewer.cs` | Low — scoped to the Web API device only; unreachable for RailDriver, keyboard/mouse, or locomotives with no Dynamic Brake controller |
| `d53df02` | 2026-09-22 | Bug fix (corrects `fe2a7e9`) | `MSTSLocomotiveViewer.cs` | Low — narrows an already-low-risk, unmerged demonstration check; exempts Center requests so it can only reduce, never add, blocked cases |
| `ad1128f` | 2026-10-19 | Bug fix | `UserInputExternal.cs`, `WebCommand.cs` | Low — adds a lock around dictionary access that was already used from two threads; no new behavior |
| `4f5a6fc` | 2026-10-19 | Bug fix | `Train.cs` | Low — wraps an existing call in a 3-attempt retry on `InvalidOperationException` only; unchanged when no exception occurs |
| `ee2dec4` | 2026-10-29 | Bug fix | `Train.cs` | Low — replaces use of a shared list with a private copy in one string-building method; try/catch on `InvalidOperationException` only |
| `8efee47` | 2026-10-29 | Build tooling | `.gitignore` | None — no runtime effect |
| `2df3a08`, corrected by `87b7a68` | 2026-11-10 | Bug fix | `MSTSLocomotiveViewer.cs` | Low — external-device path only; adds the alerter reset the keyboard path already makes |
| `f886837`, `8f46ab4` | 2026-11-19 | New capability (additive, read-only) | `TrainDrivingDisplay.cs`, `WebServer.cs`, `TrainControlSystem.cs` | None — rows only with `external=true`; read-only properties |
| `e843daa`, `a59996c`, `3baa523`, `b23af0c`, `11256aa` | 2026-11-30 | New capability (additive, read-only) | `LocomotiveStatus.cs` (new), `LocomotiveFiles.cs` (new), `WebServer.cs` | None — two new GET endpoints; no existing route or simulation code changed |
| `357fe06` | 2026-11-30 | New capability (additive, read-only) | `TrainDrivingDisplay.cs` | None — one more row, only with `external=true` |
| `25d0198` | 2026-12-03 | Bug fix (performance) | `WebServer.cs` | Low — same JSON; one shared serializer settings object; console logger removed |
| `508da14`, `8e66773` | 2026-12-03 | New capability (additive, demonstration) | `ApiV1/*` (new), `Web/TrainDataApi/index.html` (new), `Web/index.html`, `WebServer.cs`, `UserInputExternal.cs`, `LocomotiveStatus.cs`, `RunActivity.csproj` | Low — new routes only; `/API/CABCONTROLS` value store moved into a shared, locked method |
| `17074cc` | 2026-12-04 | New capability (additive) and access control | `ApiV1/*`, `WebServerAccess.cs` (new), `WebServer.cs`, `MSTSLocomotiveViewer.cs`, `MSTSSteamLocomotive.cs`, `UserSettings.cs`, `Options.cs`, `Options.Designer.cs`, `Web/TrainDataApi/index.html` | Medium for remote control stands (need the new setting); low otherwise |

**Net diff vs. `main_OpenRails`:** 9 files changed (`External_Control_Notes.md`,
`UserInput.cs`, `UserInputExternal.cs`, `WebCommand.cs`, `WebServer.cs`,
`MSTSLocomotiveViewer.cs`, `TrainDrivingDisplay.cs`, `MSTSLocomotive.cs`, `Train.cs`),
plus the two build-tooling-only files listed above (`.config/dotnet-tools.json`
and `.gitignore`). Fix 12 and its correction (`d53df02`), fix 14 (`4f5a6fc`),
fix 15 (`ee2dec4`) and fix 16 (`8efee47`) add no new file to this list
(`MSTSLocomotiveViewer.cs`, `Train.cs` and `.gitignore` are already counted).
Entries 18–21 add three more: `TrainControlSystem.cs` and the two new files
`LocomotiveStatus.cs` and `LocomotiveFiles.cs`, for 12 files in all.
Entry 22 adds no new file (`WebServer.cs`). Entry 23 adds the train data API
folder (`TrainDataItems.cs`, `TrainDataApiController.cs`,
`TrainDataSubscriptionModule.cs`, `README.md`), its page
(`Web/TrainDataApi/index.html`), and changes to `Web/index.html` and
`RunActivity.csproj`. Compared with T1.6.1-610 the code changes are 17
source files (2,486 lines added, 87 removed), not counting this report,
the notes and README files and the two build-tooling files.

## What is intentionally *not* included

- Bugs found in the control stand's own program were fixed there and
  needed no Open Rails change; they are out of scope.
- No `.eng`, `.cvf`, or other content-file changes were made anywhere in
  this branch (`/API/LOCOMOTIVEFILES` only reads the `.eng`).
- No `.cvf` is returned by `/API/LOCOMOTIVEFILES`: a cab view can leave
  controls out, so it is no reliable source of locomotive data.
- No write access in the new `/API` endpoints: they are GET only and take
  no parameters. The `/api/v1` demonstration (section 4.1) does take
  control and command actions, as the proposal asks, only for the
  player's locomotive.
- No change to how `/API/...` replies look: the web server fix (section
  1.9) writes the same JSON.
- Every fix above is generic to the Web API / external-device input layer
  and applies uniformly regardless of the loaded locomotive or route.

## Testing status

- Fixes 1–5 (the `/API/COMMANDS` prototype and its follow-ups): manually
  tested against a running OpenRails session as described in
  `External_Control_Notes.md`.
- Fix 6 (`f2dd758`) and fix 7 (`5489bcb`): confirmed by Bill via control stand
  retesting after each fix — the reported Auto Brake Release symptoms did
  not recur.
- Fix 8 (`d4a4049`): confirmed by Bill via control stand retesting after the fix —
  "Headlight works. Call it closed."
- Fix 9 (`997d74f`) and fix 10 (`efa5eb0`): root-caused against
  control stand log `20260921_104518` and direct source reading; not yet
  confirmed by a subsequent retest at the time of this report. This report
  will be updated with that confirmation once available.
- Fix 11 (`0b09d57`): an earlier version of this fix (`288c891`) was
  committed, then reverted (`fcb0956`) at Bill's direction in favor of a
  client-side-only workaround. That workaround (the control stand program's electrical-
  interlock latch, `838cc8f`/`bdb5254`) reduced but did not eliminate the
  symptom across three further retests, root-causing back to this same
  ORTS-side silent rejection - see fix 11's own writeup for the full
  evidence chain. Reinstated in a cleaner form as `0b09d57`; **not yet
  compiled or retested** - no MSBuild/dotnet/Visual Studio access from this
  shell. Needs a full rebuild and a GenField-cycling retest against the control stand
  before this can be considered confirmed, exactly like every other fix in
  this report was confirmed before being marked as such.
- Fix 13 (`ad1128f`): **not yet compiled or retested.** Needs a full rebuild and a control stand run long enough to cross the first use of several commands (headlight, bell, horn) while the cab is drawing; it should no longer end the session with the NullReferenceException above.
- Fix 14 (`4f5a6fc`): **not yet compiled or retested at the time it was written.** Needs a rebuild and a control stand run with the Web API polling `/API/TRAINDRIVINGDISPLAY`; the debugger should no longer break in `GetTrainInfoManual`. The Program DLLs in the working tree were rebuilt on 2026-10-29 (after this commit), but no retest result has been reported back yet, so this stays unconfirmed.
- Fix 15 (`ee2dec4`): **not yet confirmed.** Needs a rebuild and a control stand run with the Web API polling `/API/HUD/7` while the train moves through signals; the simulator should no longer end with an `InvalidOperationException` from the `TestTrainAhead` loop. The working-tree Program DLLs (`Orts.Simulation.dll`, `RunActivity.dll`) are dated 2026-10-29 11:29, after this commit, but no retest result has been reported yet.
- Fix 16 (`8efee47`): no runtime effect; nothing to test beyond confirming `Source/RunActivity/Properties/` no longer shows as untracked.
- Fix 17 (`2df3a08`, corrected by `87b7a68`): **not yet compiled or retested.** `2df3a08` was run once by Bill (control stand log `20261110_171352`): the alerter never fired, because every repeated POST reset it; `87b7a68` fixes that. Needs a rebuild and a control stand run with the Alerter option on: the alerter should fire when the controls are left alone, and moving the throttle, a brake or the reverser should reset it.
- Fix 12 (`fe2a7e9`, corrected by `d53df02`): **not yet compiled or tested** -
  built specifically as a demonstration for Bill to run against the hardware control stand and bring to this committee. Bill caught a logic
  error in `fe2a7e9` during review, before any hardware test (see entry 12's
  Correction note) - `d53df02` fixes it. Needs a full rebuild and a retest
  covering both cases: (1) raise Dynamic Brake, then attempt a voluntary
  Web-API-driven Forward/Reverse move - should stay blocked and retry until
  Dynamic Brake returns to off; (2) raise Dynamic Brake, then let a
  GenField-loss Center request through (or send one directly) - should reach
  Center immediately, unaffected by Dynamic Brake. Needs both to pass before
  either confirmation or a formal request to apply this to production
  releases.
- Fix 18 (`f886837`, `8f46ab4`): confirmed by Bill on 2026-11-19 with the control stand program (Auto Brake positions from the engine's notches, feed valve, alerter countdown).
- Fixes 19–20 (`/API/LOCOMOTIVESTATUS`, `/API/LOCOMOTIVEFILES`): built and run by Bill on 2026-11-30 with the control stand program; control stand log `20261130_104036` shows the control stand reading `/API/LOCOMOTIVESTATUS` version 1. The hand brake (locomotive only) and Road No follow-ups (`3baa523`, `11256aa`) were made after that run and are **not yet retested**.
- Fix 21 (`357fe06`): merged 2026-11-30; not yet retested on its own (the control stand reads the same value from `/API/LOCOMOTIVESTATUS` when that endpoint is there).
- Fix 22 (`25d0198`): built and run by Bill on 2026-12-03 with the control stand program polling; the frame rate held. Formal Debug HUD numbers on a typical x64 PC are still to be taken (section 5).
- Entry 23 (`508da14`, `8e66773`): built and run by Bill on 2026-12-03 with the demonstration page; the HH:MM:SS time format change (`8e66773`) is not yet rechecked. Not yet run with more than one client, or from another PC.
- Entry 24 (`17074cc`): **not yet compiled or run.** Needs a rebuild, then: the new catalog values on a diesel, a steam and an electric locomotive; the steam controls from the demonstration page; and access control: driving from this PC works, driving from another PC gets `403` until the setting is on, and with an address list and key set, only a listed address with the right key can drive.
