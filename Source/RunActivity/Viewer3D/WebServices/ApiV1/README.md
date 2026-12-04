# Train Data API, Version 1

This folder implements the "API for train data" proposal: versioned URLs under `/api/v1`, collections, items and actions for
players, trains, cars, cabs, controls and commands, and a WebSocket subscription service for continuous updates. It sits beside
the existing, unversioned `/API/...` endpoints, whose replies are unchanged. The API stays at `v1` until it has been released.

Try it: start a session and open `http://<pc>:2150/TrainDataApi/index.html`. That page subscribes to the player's train,
locomotive and cab controls, shows the values live with the message rate, moves the controls, sends commands and shows the reply of any GET.

| File | What it holds |
|---|---|
| `TrainDataItems.cs` | The objects, their properties, how ids are found, the controls and the actions |
| `TrainDataCatalog.cs` | The rest of the catalog: every car, steam, electric, distributed power, signals and route ahead |
| `../WebServerAccess.cs` | Access control: who may change the simulation (see "Access control" below) |
| `TrainDataApiController.cs` | The REST URLs (GET collections and items, POST actions) |
| `TrainDataSubscriptionModule.cs` | The WebSocket subscription service at `/api/v1/websocket` |
| `../Web/TrainDataApi/index.html` | The demonstration page |

## URLs

All replies are JSON. A collection gives `[{ "id", "name" }]`. An item gives an array of full objects, in the order of the ids in
the URL. An action takes an array of objects, one per id in the URL, and replies `[{ "id", "ok", "error" }]`.

| URL | Kind |
|---|---|
| `/api/v1/players`, `/api/v1/players/{ids}` | Collection, item |
| `/api/v1/trains`, `/api/v1/trains/{ids}` | Collection, item |
| `/api/v1/trains/{id}/cars`, `.../cars/{ids}` | Collection, item |
| `/api/v1/trains/{id}/cars/{id}/cabs`, `.../cabs/{ids}` | Collection, item |
| `/api/v1/trains/{id}/cars/{id}/cabs/{id}/controls`, `.../controls/{ids}` | Collection, item; POST = action |
| `/api/v1/commands`, `/api/v1/commands/{ids}` | Collection, item; POST = action |

`{ids}` is one or more comma-separated ids, `*` (all), `+N` (Nth, from 1), `-N` (Nth from the end), or `player` (see below).
An id that matches nothing gives 404 with a message. A bad action body gives 400.

Examples:

```
GET  /api/v1/trains/player/cars/player
GET  /api/v1/trains/player/cars/+1,-1
POST /api/v1/trains/player/cars/player/cabs/player/controls/throttle,train-brake   [{ "value": 0.5 }, { "value": 0 }]
POST /api/v1/commands/ControlHorn                                                    [{ "pressed": true }]
POST /api/v1/commands/ControlBellToggle                                              [{ "pulse": true }]
```

## Objects and properties

Property names are lower camel case with a unit suffix on numbers. Every object has `id` and `name`; trains, cars and cabs also have
`players` (paths of the players in control of them).

- **Player** (`local`): `type` ("local"), `trains`, `train-cars`, `train-car-cabs` (paths).
- **Train** (id = Open Rails train number): `type` (Open Rails train type), `cars` (paths), `speedMpS`, `lengthM`, `carCount`,
  `massKg`, `lastCarSpeedMpS`, `lastCarBrakePipePSI`, `lastCarBrakeCylinderPSI`, `eotState`, `routeName`, `distanceTravelledM`.
  - Distributed power: `distributedPowerUnits`, `distributedPowerMode` ("Traction", "Idle", "Brake"),
    `distributedPowerThrottlePercent`, `distributedPowerDynamicBrakePercent`.
  - Signals and route ahead (as the Track Monitor shows them): `controlMode`, `allowedSpeedMpS`, `projectedSpeedMpS`,
    `gradePercent`, `onPath`, `nextSignalAspect`, `nextSignalDistanceM`, `nextSignalSpeedLimitMpS`, `nextSpeedLimitMpS`,
    `nextSpeedLimitDistanceM`, `nextStationDistanceM`, `nextMilepost`, `nextMilepostDistanceM`, `endOfAuthority`,
    `endOfAuthorityDistanceM`, `nextReversalDistanceM`, `nextWaitingPointDistanceM`, `nextSwitchDistanceM`, `nextTunnelDistanceM`.
    A subscription reads these only for a train whose fields ask for one of them, because they cost more to work out.
- **Car** (id = the car's unique id in the simulation): `type` ("Wagon", or for a locomotive "Diesel", "Electric", "Steam",
  "ControlCar", "Other"), `file`, `carId`, `cabs` (paths), `lengthM`, `massKg`, `flipped`, `speedMpS`, `brakePipePSI`,
  `brakeCylinderPSI`, `handBrake`, and for every car `index` (position in the train, from 1), `mainReservoirPipePSI`,
  `brakeSkid`, `couplerForceN`, `gradePercent`, `bearingTemperatureC`, `hotBox`, `leftDoor`, `rightDoor`, `pantographState`, and
  its position (`tileX`, `tileZ`, `x`, `y`, `z`, in route coordinates). A locomotive also has every value of
  `/API/LOCOMOTIVESTATUS`:
  - Locomotive: `maxSpeedMpS`, `accelerationMpSS`, `direction`, `throttlePercent`, `throttleNotch`, `dynamicBrakePercent`,
    `dynamicBrakeStatus`, `dynamicBrakeActive`, `amps`, `loadPercent`, `maxAmps`, `maxDynamicBrakeAmps`, `tractiveForceN`,
    `dynamicBrakeForceN`, `horn`, `bell`, `sander`, `sanderBlocked`, `wheelSlip`, `headlight`, `compressor`, `engineRpm`,
    `engineState`, `mainPowerOn`, `tractionCutOffRelay`, `fuelL`, `maxFuelL`.
  - Brakes: `equalizingReservoirPSI`, `mainReservoirPSI`, `mainReservoirMaxPSI`, `flowCfm`, `pressureDisplayUnits`,
    `trainBrakeValue`, `trainBrakeState`, `trainBrakeStatus`, `emergency`, `emergencyPushButton`, `tcsEmergency`,
    `tcsFullService`, `engineBrakeValue`, `bailOff`, `feedValvePSI`, `minReductionPSI`, `fullReductionPSI`,
    `trainBrakeNotches` (list of `{ type, percent, smooth, name }`).
  - Safety: `alerterState`, `alerterSeconds`, `alerterAlarmTimeS`, `alerterDisplay`, `penalty`, `overspeedWarning`, `cabSignal`,
    `speedLimitMpS`.
  - Every locomotive: `remoteControlGroup` ("Sync", "Async", "None"), `distributedPowerUnitId`, `leadLocomotive`,
    `steamHeatPressurePSI`, `wipers`, `cruiseControlSpeedMpS`.
  - Steam: `boilerPressurePSI`, `maxBoilerPressurePSI`, `steamChestPressurePSI`, `backPressurePSI`, `waterGlassLevelFraction`,
    `cutoffPercent`, `regulatorPercent`, `fireMassKg`, `fireRatio`, `firingIsManual`, `firingRate`, `evaporationKgpS`,
    `cylinderSteamUsageKgpS`, `tenderFuelKg`, `maxTenderFuelKg`, `tenderWaterL`, `maxTenderWaterL`, `injector1On`,
    `injector2On`, `cylinderCocksOpen`, `blower`, `damper`, `fireboxDoor`.
  - Electric: `lineVoltageV`, `pantographVoltageV`, `filterVoltageV`, `circuitBreakerState`.
- **Cab** (`front`, and `rear` when the locomotive has a second cab): `active`, `controls` (paths).
- **Control**: `value`, `minimumValue`, `maximumValue`, `notch`, `state`, `writable`. Action body: `{ "value": number }`.
  Controls: `throttle`, `dynamic-brake`, `train-brake`, `engine-brake`, `reverser` (-1, 0, 1; a steam locomotive's cutoff -1 to 1),
  `headlight` (0 off, 1 dim, 2 bright), `wipers` (0, 1), `cruise-control-speed` (m/s), `steam-heat`, and on a steam locomotive
  `blower`, `damper`, `firebox-door`, `injector1`, `injector2`, `small-ejector`, `large-ejector` (0 to 1). A control is listed
  only when the locomotive has it. The steam controls are set from the locomotive, so they work whether or not the cab view draws them.
- **Command** (every keyboard command, by its name, plus `EOTCommTest`, `EOTDisarm`, `EOTArmTwoWay`): `pressed`, `momentary`.
  Action body: `{ "pressed": true|false }` (hold or let go, like a key) or `{ "pulse": true }` (press, let go 250 ms later).

Units are fixed: pressure PSI, speed m/s, distance m, mass kg, force N, current A, voltage V, fuel and water liters, air flow
cubic feet per minute, time s, temperature °C.
A value the object does not have is `null`.

## Subscription service

WebSocket, text messages, JSON, at `/api/v1/websocket`.

```
-> { "type": "subscribe", "dataFormat": "json", "periodS": 0.1, "onChange": false,
     "fields": [ "/trains/player speedMpS", "/trains/player/cars/player brakePipePSI",
                 "/trains/player/cars/player/cabs/player/controls/throttle value" ] }
<- the same message back (marks where the new data starts)
<- { "type": "data", "timestamp": "1720731873798", "simulationTimeS": 30245.2, "paused": false, "values": [ 12.4, 90, 0.5 ] }
   ... every periodS
-> { "type": "unsubscribe" }          <- { "type": "unsubscribe" }
-> { "type": "ping" }                 <- { "type": "pong", "timestamp": "..." }
                                      <- { "type": "error", "message": "..." } for a message it cannot use
```

A field is an item path (with or without `/api/v1`) with single ids (special ids allowed), a space, and a property name. Each value
is in the same position as its field; an unknown, invalid or unavailable value is `null`. A new subscribe message replaces the old
subscription on that connection.

## Access control

Reading (GET and subscriptions) is answered for any address, as before. A request that changes the simulation (POST to
`/API/CABCONTROLS`, `/API/COMMANDS` and the `/api/v1` control and command actions) is accepted from this PC only, unless the user
turns on Options > System > "Web server: allow control from other computers". Then:

- **Allowed addresses**: IP addresses and IPv4 ranges, comma-separated (`192.168.1.20, 192.168.2.0/24`). Empty: any computer.
- **Key**: if set, the other computer must send it in the `X-Control-Key` HTTP header. Empty: no key.

A refused request gets `403 Forbidden` with a message that names the setting. This also applies to the existing
`POST /API/CABCONTROLS`, so a control stand on another computer needs the setting turned on.
Settings: `WebServerAllowRemoteControl`, `WebServerAllowedAddresses`, `WebServerControlKey` (`UserSettings.cs`).

## How the open points of the proposal are settled

These choices can be changed when the details are agreed.

1. **Data catalog.** The proposal names the URLs but not the properties. The catalog above covers the locomotive, brakes,
   safety systems, steam and electric locomotives, distributed power, every car, and the signals and route ahead, split between
   train, car and control, with lower camel case names. It can be changed without changing the URL structure.
2. **Update rate.** `periodS` may be a fraction, down to 0.05 s (20 messages a second); the default is 1 s, as in the proposal's
   example. `"onChange": true` (an addition) sends a data message only when a value has changed, so a short horn or bell is not
   missed at a slow period and nothing is sent while nothing changes.
3. **Following the player.** Subscription fields can only use single ids and cannot follow links, and numbered ids change when a
   train splits or joins or the player changes locomotive or end. The added special id `player` means the player's train, the
   player's locomotive in it, the cab the player is in, and the local player. It is looked up again for every message, so
   `/trains/player/cars/player speedMpS` always follows the player.
4. **Controls do not depend on the cab view.** The control list comes from the locomotive (its throttle, brake controllers,
   reverser and headlight), not from the cab view (.cvf) file, so a cab view that does not draw a control does not hide it.
5. **Commands.** `pressed` holds a command down or lets it go, like a key; `pulse` presses it once. EOT actions, which have no
   keyboard command, are commands too. Each action reports per item whether it was carried out and why not.
6. **Actions always apply.** A control action is applied even when its value equals the last one sent, because another path
   (keyboard, commands) may have moved the control since. The headlight is set to the value given in one step.
7. **Which locomotive can be controlled.** Only the player's locomotive takes control actions (`writable` shows it); other cars are
   read-only.
8. **Time.** Each data message also carries `simulationTimeS` and `paused`. `timestamp` stays a string of milliseconds, as in the
   proposal.
9. **Errors.** An invalid field is reported in the subscribe reply as `invalidFields` (indexes), in addition to its `null` values,
   so a typo is visible. Unknown messages get an `error` message.
10. **Cost on the simulation.** Fields are parsed once, at subscribe time. Each period, every distinct item is built once on a
    thread pool thread and read without locks, as the other web handlers read the simulation; nothing runs on the update or
    render threads, and nothing runs while no client is subscribed. One message is sent at a time per client and the next period
    starts only when it is sent, so a slow client gets fewer messages instead of a growing queue.
11. **Ids.** The proposal says ids are letters and digits, but its own examples use `train-brake`. The implementation follows the
    examples for control ids (`train-brake`, `dynamic-brake`, `engine-brake`) and uses digits for trains and cars. Train ids are
    Open Rails train numbers: the part of a split train that keeps the original train keeps its number, which differs from the
    proposal (both parts would get new ids). Changing this needs a train generation counter.
12. **Property names in links.** `train-cars` and `train-car-cabs` keep the proposal's names, although other properties are camel
    case.

## Not included

- TCP and TSV (the proposal implements only WebSocket and JSON for now).
- Remote (multiplayer) players: only the local player is listed.
- The Switch Panel and Train Car Operations web pages use their own WebSockets and are not covered by the access setting.
- How actions added in future without a keyboard command reach the command list (a decision for the committee).
- Static data (the .eng file) stays on `/API/LOCOMOTIVEFILES`.
