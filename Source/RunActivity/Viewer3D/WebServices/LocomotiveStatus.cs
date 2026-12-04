// COPYRIGHT 2026 by the Open Rails project.
//
// This file is part of Open Rails.
//
// Open Rails is free software: you can redistribute it and/or modify
// it under the terms of the GNU General Public License as published by
// the Free Software Foundation, either version 3 of the License, or
// (at your option) any later version.
//
// Open Rails is distributed in the hope that it will be useful,
// but WITHOUT ANY WARRANTY; without even the implied warranty of
// MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.  See the
// GNU General Public License for more details.
//
// You should have received a copy of the GNU General Public License
// along with Open Rails.  If not, see <http://www.gnu.org/licenses/>.

// LOCOMOTIVESTATUS: /API/LOCOMOTIVESTATUS returns, in one reply, every value an external control stand (a hardware cab or another program that
// drives Open Rails through the Web API) reads from the player locomotive and train. It follows the other JSON endpoints: a public struct
// serialized by the web server and filled by an extension of Viewer. The values are read straight from the simulation objects, the same
// ones the cab gauges and the HUD use, so they do not depend on what the cab view (.cvf) draws or on HUD wording.
// Units are fixed: pressure PSI, speed m/s, acceleration m/s/s, distance m, fuel liters, force N, current A, time s, air flow cubic feet per minute.
// A value the locomotive does not have (for example no diesel engine, no VigilanceMonitor, no EOT) is null.
// Read-only: nothing here changes the simulation.

using Orts.Simulation.Physics;
using Orts.Simulation.RollingStocks;
using Orts.Simulation.RollingStocks.SubSystems.Brakes;
using ORTS.Scripting.Api;
using System;
using System.Collections.Generic;
using System.Linq;

namespace Orts.Viewer3D.WebServices
{
    /// <summary>
    /// Contains the status of the player locomotive and train.
    /// </summary>
    public struct LocomotiveStatus
    {
        /// <summary>Version of this reply's layout. Raised only when a field is renamed or removed.</summary>
        public int ApiVersion;
        /// <summary>Simulator clock, seconds since midnight.</summary>
        public double ClockTime;
        /// <summary>True while the simulation is paused.</summary>
        public bool Paused;
        public LocomotiveStatusLocomotive Locomotive;
        public LocomotiveStatusBrakes Brakes;
        public LocomotiveStatusSafety Safety;
        public LocomotiveStatusTrain Train;
    }

    public struct LocomotiveStatusLocomotive
    {
        /// <summary>File name of the player locomotive's .eng file (changes when the player changes locomotive).</summary>
        public string File;
        public string CarId;
        /// <summary>The locomotive's name from the .eng file (Engine ( Name ( ... ) )), often with the road number in it.</summary>
        public string Name;
        /// <summary>Diesel, Electric, Steam or ControlCar.</summary>
        public string Type;
        public float SpeedMpS;
        /// <summary>MaxVelocity from the .eng file, null when the file has none.</summary>
        public float? MaxSpeedMpS;
        public float AccelerationMpSS;
        /// <summary>Forward, Reverse or N.</summary>
        public string Direction;
        /// <summary>Throttle as the THROTTLE_DISPLAY gauge shows it, 0 to 100.</summary>
        public float ThrottlePercent;
        public int ThrottleNotch;
        /// <summary>Dynamic brake 0 to 100, null when the dynamic brake is off.</summary>
        public float? DynamicBrakePercent;
        /// <summary>The dynamic brake controller's own status text (for example "Setup"), null when there is no dynamic brake.</summary>
        public string DynamicBrakeStatus;
        public bool DynamicBrakeActive;
        /// <summary>Load meter current, same formula as the LOAD_METER gauge; negative in dynamic braking. Null when the maximum current is not known.</summary>
        public float? Amps;
        /// <summary>Traction force as a percent of maximum, or dynamic brake force as a negative percent of maximum.</summary>
        public float LoadPercent;
        public float? MaxAmps;
        public float? MaxDynamicBrakeAmps;
        public float TractiveForceN;
        public float DynamicBrakeForceN;
        public bool Horn;
        public bool Bell;
        public bool Sander;
        /// <summary>Sander switched on but not sanding (for example above the sander cut-out speed, or no sand or air).</summary>
        public bool SanderBlocked;
        public bool WheelSlip;
        /// <summary>0 off, 1 dim, 2 bright.</summary>
        public int Headlight;
        public bool Compressor;
        public float? EngineRpm;
        /// <summary>Running, Starting, Stopping or Stopped; null when the locomotive has no diesel engine.</summary>
        public string EngineState;
        public bool? MainPowerOn;
        /// <summary>Open, Closing or Closed; null when the locomotive has no traction cut-off relay.</summary>
        public string TractionCutOffRelay;
        public float? FuelL;
        public float? MaxFuelL;
    }

    public struct LocomotiveStatusBrakes
    {
        public float BrakePipePSI;
        public float BrakeCylinderPSI;
        public float EqualizingReservoirPSI;
        public float MainReservoirPSI;
        /// <summary>Main reservoir pressure the compressor stops at (.eng).</summary>
        public float MainReservoirMaxPSI;
        /// <summary>Train brake pipe air flow, the HUD's Flow value.</summary>
        public float FlowCfm;
        /// <summary>The pressure unit the locomotive's brake gauges use (PSI, Bar, KPa, InHg, KgfpCm2).</summary>
        public string Units;
        /// <summary>Train brake handle position, 0 to 1 (the TRAIN_BRAKE cab control value).</summary>
        public float? TrainBrakeValue;
        /// <summary>Open Rails ControllerState name of the train brake controller (Release, Running, Lap, Apply, FullServ, Suppression, Emergency, ...).</summary>
        public string TrainBrakeState;
        /// <summary>The train brake status text the HUD starts its Train brake line with.</summary>
        public string TrainBrakeStatus;
        public bool Emergency;
        public bool EmergencyPushButton;
        public bool TcsEmergency;
        public bool TcsFullService;
        public float? EngineBrakeValue;
        public bool BailOff;
        /// <summary>The player locomotive's own hand brake (not the rest of the train), as its Hand Brake indicator shows it.</summary>
        public bool HandBrake;
        public float? FeedValvePSI;
        public float? MinReductionPSI;
        public float? FullReductionPSI;
        /// <summary>The train brake notches in .eng order, null when the controller has none.</summary>
        public List<LocomotiveStatusNotch> TrainBrakeNotches;
    }

    public struct LocomotiveStatusNotch
    {
        /// <summary>Open Rails ControllerState name.</summary>
        public string Type;
        /// <summary>TRAIN_BRAKE percent at which the notch starts, scaled the way MSTSNotchController.SetPercent scales a percent.</summary>
        public float Percent;
        public bool Smooth;
        public string Name;
    }

    public struct LocomotiveStatusSafety
    {
        /// <summary>None (no VigilanceMonitor), Disabled, StandBy, Alarm, Emergency, or Custom (a custom TCS script).</summary>
        public string AlerterState;
        /// <summary>Seconds left before the alerter penalty, null when not counting or with a custom TCS script.</summary>
        public float? AlerterSeconds;
        public float? AlerterAlarmTimeS;
        /// <summary>The ALERTER_DISPLAY cab control value: 0 off, 1 alarm, 2 emergency.</summary>
        public int AlerterDisplay;
        public bool Penalty;
        public bool OverspeedWarning;
        /// <summary>TrackMonitorSignalAspect name (Stop, StopAndProceed, Restricted, Approach_1 ... Clear_2, Permission, None).</summary>
        public string CabSignal;
        public float? SpeedLimitMpS;
    }

    public struct LocomotiveStatusTrain
    {
        public float LengthM;
        public int Cars;
        public float LastCarSpeedMpS;
        public float LastCarBrakePipePSI;
        public float LastCarBrakeCylinderPSI;
        /// <summary>EOT state name (Disarmed, CommTest, Armed, LocalTest, ArmNow, ArmedTwoWay), null when no EOT is mounted.</summary>
        public string EotState;
    }

    public static class LocomotiveStatusExtensions
    {
        /// <summary>
        /// Get the status of the player locomotive and train.
        /// </summary>
        /// <param name="viewer">The Viewer3D instance.</param>
        public static LocomotiveStatus GetWebLocomotiveStatus(this Viewer viewer)
        {
            var status = new LocomotiveStatus
            {
                ApiVersion = 1,
                ClockTime = viewer.Simulator.ClockTime,
                Paused = viewer.Simulator.Paused,
            };
            var locomotive = viewer.PlayerLocomotive as MSTSLocomotive;
            if (locomotive == null)
                return status;
            var train = locomotive.Train;

            status.Locomotive = GetLocomotive(viewer, locomotive);
            status.Brakes = GetBrakes(locomotive, train);
            status.Safety = GetSafety(viewer, locomotive);
            status.Train = GetTrain(locomotive, train);
            return status;
        }

        // The four parts below are also used by the /api/v1 items (WebServices/ApiV1/TrainDataItems.cs) for any locomotive, not only the player's.
        internal static LocomotiveStatusLocomotive GetLocomotive(Viewer viewer, MSTSLocomotive locomotive)
        {
            var playerHosted = locomotive.Train.TrainType == Train.TRAINTYPE.AI_PLAYERHOSTING || locomotive.Train.Autopilot;
            var throttlePercent = playerHosted ? locomotive.ThrottlePercent : locomotive.LocalThrottlePercent;
            var dynamicPercent = playerHosted ? locomotive.DynamicBrakePercent : locomotive.LocalDynamicBrakePercent;
            var data = new LocomotiveStatusLocomotive
            {
                File = System.IO.Path.GetFileName(locomotive.WagFilePath ?? ""),
                CarId = locomotive.CarID,
                Name = locomotive.LocomotiveName,
                Type = locomotive is MSTSDieselLocomotive ? "Diesel" : locomotive is MSTSElectricLocomotive ? "Electric" : locomotive is MSTSSteamLocomotive ? "Steam" : locomotive is MSTSControlTrailerCar ? "ControlCar" : "Other",
                SpeedMpS = Math.Abs(locomotive.WheelSpeedMpS),
                MaxSpeedMpS = locomotive.MaxSpeedMpS > 0 && locomotive.MaxSpeedMpS < 1e3f ? locomotive.MaxSpeedMpS : (float?)null,
                AccelerationMpSS = locomotive.AccelerationMpSS,
                Direction = locomotive.Direction.ToString(),
                ThrottlePercent = throttlePercent,
                ThrottleNotch = locomotive.ThrottleController?.CurrentNotch ?? 0,
                DynamicBrakePercent = dynamicPercent >= 0 ? dynamicPercent : (float?)null,
                DynamicBrakeStatus = locomotive.DynamicBrakeController?.GetStatus(),
                DynamicBrakeActive = locomotive.DynamicBrake,
                TractiveForceN = locomotive.TractionForceN,
                DynamicBrakeForceN = locomotive.DynamicBrakeForceN,
                MaxAmps = locomotive.MaxCurrentA > 0 ? locomotive.MaxCurrentA : (float?)null,
                MaxDynamicBrakeAmps = locomotive.DynamicBrakeMaxCurrentA != 0 ? Math.Abs(locomotive.DynamicBrakeMaxCurrentA) : (float?)null,
                Horn = locomotive.Horn,
                Bell = locomotive.Bell,
                Sander = locomotive.GetSanderOn(),
                Headlight = locomotive.Headlight,
                Compressor = locomotive.CompressorIsOn,
            };
            data.SanderBlocked = data.Sander && !locomotive.GetSandingOn();   // as the Train Driving window: sander on but not sanding
            // Same as the WHEELSLIP cab control
            data.WheelSlip = locomotive.HuDIsWheelSlip;

            // Same formulas as the LOAD_METER cab control, without the gauge's own range
            if (locomotive.DynamicBrake)
            {
                var fraction = locomotive.MaxDynamicBrakeForceN > 0 ? Math.Abs(locomotive.DynamicBrakeForceN) / locomotive.MaxDynamicBrakeForceN : 0;
                data.LoadPercent = -100 * fraction;
                if (data.MaxDynamicBrakeAmps.HasValue)
                    data.Amps = -fraction * data.MaxDynamicBrakeAmps.Value;
            }
            else
            {
                var fraction = locomotive.MaxForceN > 0 ? Math.Abs(locomotive.TractiveForceN) / locomotive.MaxForceN : 0;
                data.LoadPercent = 100 * fraction;
                if (data.MaxAmps.HasValue)
                    data.Amps = fraction * data.MaxAmps.Value;
            }

            data.MainPowerOn = locomotive.LocomotivePowerSupply?.MainPowerSupplyOn;
            if (locomotive is MSTSDieselLocomotive diesel)
            {
                if (diesel.DieselEngines.Count > 0 && diesel.DieselEngines[0] != null)
                {
                    data.EngineRpm = diesel.DieselEngines[0].RealRPM;
                    data.EngineState = diesel.DieselEngines.State.ToString();
                }
                data.TractionCutOffRelay = diesel.DieselPowerSupply?.TractionCutOffRelay?.State.ToString();
                data.FuelL = diesel.DieselLevelL;
                data.MaxFuelL = diesel.MaxDieselLevelL;
            }
            return data;
        }

        internal static LocomotiveStatusBrakes GetBrakes(MSTSLocomotive locomotive, Train train)
        {
            var data = new LocomotiveStatusBrakes
            {
                BrakePipePSI = locomotive.BrakeSystem.BrakeLine1PressurePSI,
                BrakeCylinderPSI = locomotive.BrakeSystem.GetCylPressurePSI(),
                EqualizingReservoirPSI = train.EqualReservoirPressurePSIorInHg,
                MainReservoirPSI = locomotive.MainResPressurePSI,
                MainReservoirMaxPSI = locomotive.MaxMainResPressurePSI,
                FlowCfm = train.TotalBrakePipeFlowM3pS * 35.3147f * 60.0f,       // the HUD's Flow (FormatStrings.FormatAirFlow, imperial)
                Units = locomotive.BrakeSystemPressureUnits.TryGetValue(BrakeSystemComponent.BrakePipe, out var unit) ? unit.ToString() : "PSI",
                EngineBrakeValue = locomotive.EngineBrakeController?.CurrentValue,
                BailOff = locomotive.BailOff,
                HandBrake = locomotive.GetTrainHandbrakeStatus(),
            };
            var controller = locomotive.TrainBrakeController;
            if (controller != null && controller.IsValid())
            {
                data.TrainBrakeValue = controller.CurrentValue;
                data.TrainBrakeState = controller.TrainBrakeControllerState.ToString();
                data.TrainBrakeStatus = controller.GetStatus();
                data.Emergency = controller.EmergencyBraking;
                data.EmergencyPushButton = controller.EmergencyBrakingPushButton;
                data.TcsEmergency = controller.TCSEmergencyBraking;
                data.TcsFullService = controller.TCSFullServiceBraking;
                data.FeedValvePSI = controller.MaxPressurePSI;
                data.MinReductionPSI = controller.MinReductionPSI;
                data.FullReductionPSI = controller.FullServReductionPSI;
                // Same as the External Brake Notches row on /API/TRAINDRIVINGDISPLAY?external=true
                var notches = controller.Notches;
                if (notches != null && notches.Count > 0)
                {
                    var last = notches[notches.Count - 1];
                    float scale = last.Type == ControllerState.Emergency ? last.Value : controller.MaximumValue;
                    if (scale <= 0)
                        scale = 1;
                    data.TrainBrakeNotches = notches.Select(notch => new LocomotiveStatusNotch
                    {
                        Type = notch.Type.ToString(),
                        Percent = 100 * notch.Value / scale,
                        Smooth = notch.Smooth,
                        Name = notch.GetName() ?? "",
                    }).ToList();
                }
            }
            return data;
        }

        internal static LocomotiveStatusSafety GetSafety(Viewer viewer, MSTSLocomotive locomotive)
        {
            var data = new LocomotiveStatusSafety();
            var tcs = locomotive.TrainControlSystem;
            if (tcs == null)
                return data;
            data.Penalty = tcs.PenaltyApplication;
            data.OverspeedWarning = tcs.OverspeedWarning;
            data.CabSignal = tcs.CabSignalAspect.ToString();
            data.SpeedLimitMpS = tcs.CurrentSpeedLimitMpS > 0 ? tcs.CurrentSpeedLimitMpS : (float?)null;
            // Same as the ALERTER_DISPLAY cab control
            if (viewer.Simulator.Settings.Alerter)
                data.AlerterDisplay = tcs.VigilanceEmergency ? 2 : tcs.VigilanceAlarm ? 1 : 0;
            var script = tcs.DefaultScript;
            if (script == null)
                data.AlerterState = "Custom";
            else
            {
                data.AlerterState = script.ExternalVigilanceState;
                var seconds = script.ExternalVigilancePenaltyInS;
                data.AlerterSeconds = seconds >= 0 ? seconds : (float?)null;
                data.AlerterAlarmTimeS = data.AlerterState == "None" ? (float?)null : script.ExternalVigilanceAlarmTimeS;
            }
            return data;
        }

        internal static LocomotiveStatusTrain GetTrain(MSTSLocomotive locomotive, Train train)
        {
            var cars = train.Cars.ToList();        // a copy, so a coupling or uncoupling during this request cannot break the loop
            var data = new LocomotiveStatusTrain
            {
                LengthM = train.Length,
                Cars = cars.Count,
                EotState = train.EOT?.EOTState.ToString(),
            };
            // Same last car as the HUD's EOT values (the first car when the player locomotive is last)
            var lastCar = cars.Count > 0 ? cars[cars.Count - 1] : null;
            if (lastCar == locomotive && cars.Count > 0)
                lastCar = cars[0];
            if (lastCar == locomotive)
                lastCar = null;                    // the locomotive alone: no last car values, as the HUD shows none
            if (lastCar != null)
            {
                data.LastCarSpeedMpS = Math.Abs(lastCar.SpeedMpS);
                data.LastCarBrakePipePSI = lastCar.BrakeSystem.BrakeLine1PressurePSI;
                data.LastCarBrakeCylinderPSI = lastCar.BrakeSystem.GetCylPressurePSI();
            }
            return data;
        }
    }
}
