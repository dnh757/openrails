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

// TRAIN DATA API, VERSION 1: the rest of the data catalog, beyond the values in LocomotiveStatus.cs (see README.md in this folder):
// every car, steam locomotives, electric locomotives, distributed power, and the signals and route ahead of a train.
// Read-only. Units are fixed: pressure PSI, speed m/s, distance m, mass kg, volume liters, force N, voltage V, temperature °C.
// A value an object does not have is left out of that object (so a subscription field for it reads null).

using Orts.Simulation.Physics;
using Orts.Simulation.RollingStocks;
using System;
using System.Collections.Generic;
using System.Linq;

namespace Orts.Viewer3D.WebServices.ApiV1
{
    internal static class TrainDataCatalog
    {
        const float LitersPerUKGallon = 4.54609f;
        const float KgPerLb = 0.45359237f;

        /// <summary>
        /// The train properties that need the route ahead (Train.GetTrainInfo), which costs more than the others; a subscription
        /// builds them only when one of them is asked for.
        /// </summary>
        internal static readonly HashSet<string> RouteAheadProperties = new HashSet<string>
        {
            "controlMode", "allowedSpeedMpS", "projectedSpeedMpS", "gradePercent", "onPath",
            "nextSignalAspect", "nextSignalDistanceM", "nextSignalSpeedLimitMpS",
            "nextSpeedLimitMpS", "nextSpeedLimitDistanceM",
            "nextStationDistanceM", "nextMilepost", "nextMilepostDistanceM",
            "endOfAuthority", "endOfAuthorityDistanceM", "nextReversalDistanceM", "nextWaitingPointDistanceM",
            "nextSwitchDistanceM", "nextTunnelDistanceM",
        };

        #region Every car

        internal static void AddCar(Dictionary<string, object> item, TrainCar car, int index)
        {
            item["index"] = index + 1;
            item["mainReservoirPipePSI"] = car.BrakeSystem.BrakeLine2PressurePSI;
            item["brakeSkid"] = car.BrakeSkid;
            item["couplerForceN"] = car.CouplerForceU;
            item["gradePercent"] = car.CurrentElevationPercent;
            item["bearingTemperatureC"] = car.WheelBearingTemperatureDegC;
            item["hotBox"] = car.HotBoxActivated;
            item["tileX"] = car.WorldPosition.TileX;
            item["tileZ"] = car.WorldPosition.TileZ;
            var location = car.WorldPosition.Location;
            item["x"] = location.X;
            item["y"] = location.Y;
            item["z"] = location.Z;
            if (car is MSTSWagon wagon && wagon.Doors != null)
            {
                item["leftDoor"] = wagon.LeftDoor?.State.ToString();
                item["rightDoor"] = wagon.RightDoor?.State.ToString();
            }
            if (car is MSTSWagon withPantographs && withPantographs.Pantographs != null && withPantographs.Pantographs.List.Count > 0)
                item["pantographState"] = withPantographs.Pantographs.State.ToString();
        }

        #endregion

        #region Locomotive types

        internal static void AddLocomotive(Dictionary<string, object> item, MSTSLocomotive locomotive)
        {
            // Distributed power, per locomotive
            item["remoteControlGroup"] = locomotive.RemoteControlGroup == 0 ? "Sync" : locomotive.RemoteControlGroup == 1 ? "Async" : "None";
            item["distributedPowerUnitId"] = locomotive.DPUnitID;
            item["leadLocomotive"] = locomotive.IsLeadLocomotive();
            item["steamHeatPressurePSI"] = locomotive.IsSteamHeatFitted ? locomotive.CurrentSteamHeatPressurePSI : (float?)null;
            item["wipers"] = locomotive.Wiper;
            item["cruiseControlSpeedMpS"] = locomotive.CruiseControl != null ? locomotive.CruiseControl.SelectedSpeedMpS : (float?)null;

            if (locomotive is MSTSSteamLocomotive steam)
                AddSteam(item, steam);
            else if (locomotive is MSTSElectricLocomotive electric)
                AddElectric(item, electric);
        }

        static void AddSteam(Dictionary<string, object> item, MSTSSteamLocomotive steam)
        {
            item["boilerPressurePSI"] = steam.BoilerPressurePSI;
            item["maxBoilerPressurePSI"] = steam.MaxBoilerPressurePSI;
            item["steamChestPressurePSI"] = steam.ExternalSteamChestPressurePSI;
            item["backPressurePSI"] = steam.ExternalBackPressurePSI;
            item["waterGlassLevelFraction"] = steam.ExternalWaterGlassLevelFraction;
            item["cutoffPercent"] = steam.Train.MUReverserPercent;
            item["regulatorPercent"] = steam.ThrottlePercent;
            item["fireMassKg"] = steam.FireMassKG;
            item["fireRatio"] = steam.FireRatio;
            item["firingIsManual"] = steam.ExternalFiringIsManual;
            item["firingRate"] = steam.FiringRateController.CurrentValue;
            item["evaporationKgpS"] = steam.EvaporationLBpS * KgPerLb;
            item["cylinderSteamUsageKgpS"] = steam.CylinderSteamUsageLBpS * KgPerLb;
            item["tenderFuelKg"] = steam.TenderFuelMassKG;
            item["maxTenderFuelKg"] = steam.MaxTenderFuelMassKG;
            item["tenderWaterL"] = steam.CombinedTenderWaterVolumeUKG * LitersPerUKGallon;
            item["maxTenderWaterL"] = steam.MaxTotalCombinedWaterVolumeUKG * LitersPerUKGallon;
            item["injector1On"] = steam.Injector1IsOn;
            item["injector2On"] = steam.Injector2IsOn;
            item["cylinderCocksOpen"] = steam.CylinderCocksAreOpen;
            item["blower"] = steam.BlowerController.CurrentValue;
            item["damper"] = steam.DamperController.CurrentValue;
            item["fireboxDoor"] = steam.FireboxDoorController.CurrentValue;
        }

        static void AddElectric(Dictionary<string, object> item, MSTSElectricLocomotive electric)
        {
            var supply = electric.ElectricPowerSupply;
            if (supply == null)
                return;
            item["lineVoltageV"] = supply.LineVoltageV;
            item["pantographVoltageV"] = supply.PantographVoltageV;
            item["filterVoltageV"] = supply.FilterVoltageV;
            item["circuitBreakerState"] = supply.CircuitBreaker?.State.ToString();
        }

        #endregion

        #region Train

        internal static void AddTrain(Dictionary<string, object> item, Viewer viewer, Train train, List<TrainCar> cars, bool routeAhead)
        {
            item["routeName"] = viewer.Simulator.TRK?.Tr_RouteFile?.Name;
            item["distanceTravelledM"] = train.DistanceTravelledM;
            item["massKg"] = cars.Sum(car => car.MassKG);

            // Distributed power, for the whole train
            var remote = cars.OfType<MSTSLocomotive>().Count(locomotive => locomotive.RemoteControlGroup >= 0);
            item["distributedPowerUnits"] = remote;
            item["distributedPowerMode"] = train.DPMode < 0 ? "Brake" : train.DPMode > 0 ? "Traction" : "Idle";
            item["distributedPowerThrottlePercent"] = train.DPThrottlePercent;
            item["distributedPowerDynamicBrakePercent"] = train.DPDynamicBrakePercent >= 0 ? train.DPDynamicBrakePercent : (float?)null;

            if (routeAhead)
            {
                try
                {
                    AddRouteAhead(item, train);
                }
                catch (Exception error) when (error is InvalidOperationException || error is NullReferenceException || error is ArgumentOutOfRangeException)
                {
                    // A train without a path or signal data (for example a static consist): no route ahead values
                }
            }
        }

        /// <summary>
        /// The signals, speed limits and other objects ahead of the train, as the Track Monitor shows them.
        /// </summary>
        static void AddRouteAhead(Dictionary<string, object> item, Train train)
        {
            var info = train.GetTrainInfo();
            item["controlMode"] = info.ControlMode.ToString();
            item["allowedSpeedMpS"] = info.allowedSpeedMpS;
            item["projectedSpeedMpS"] = info.projectedSpeedMpS;
            item["gradePercent"] = info.currentElevationPercent;
            item["onPath"] = info.isOnPath;

            var ahead = info.direction == 1 ? info.ObjectInfoBackward : info.ObjectInfoForward;
            if (ahead == null)
                return;
            Train.TrainObjectItem First(params Train.TrainObjectItem.TRAINOBJECTTYPE[] types) =>
                ahead.Where(entry => types.Contains(entry.ItemType)).OrderBy(entry => entry.DistanceToTrainM).FirstOrDefault();

            var signal = First(Train.TrainObjectItem.TRAINOBJECTTYPE.SIGNAL);
            if (signal != null)
            {
                item["nextSignalAspect"] = signal.SignalState.ToString();
                item["nextSignalDistanceM"] = signal.DistanceToTrainM;
                item["nextSignalSpeedLimitMpS"] = signal.AllowedSpeedMpS > 0 ? signal.AllowedSpeedMpS : (float?)null;
            }
            var speed = First(Train.TrainObjectItem.TRAINOBJECTTYPE.SPEEDPOST, Train.TrainObjectItem.TRAINOBJECTTYPE.SPEED_SIGNAL);
            if (speed != null)
            {
                item["nextSpeedLimitMpS"] = speed.AllowedSpeedMpS > 0 ? speed.AllowedSpeedMpS : (float?)null;
                item["nextSpeedLimitDistanceM"] = speed.DistanceToTrainM;
            }
            var station = First(Train.TrainObjectItem.TRAINOBJECTTYPE.STATION);
            if (station != null)
                item["nextStationDistanceM"] = station.DistanceToTrainM;
            var milepost = First(Train.TrainObjectItem.TRAINOBJECTTYPE.MILEPOST);
            if (milepost != null)
            {
                item["nextMilepost"] = milepost.ThisMile;
                item["nextMilepostDistanceM"] = milepost.DistanceToTrainM;
            }
            var authority = First(Train.TrainObjectItem.TRAINOBJECTTYPE.AUTHORITY);
            if (authority != null)
            {
                item["endOfAuthority"] = authority.AuthorityType.ToString();
                item["endOfAuthorityDistanceM"] = authority.DistanceToTrainM;
            }
            var reversal = First(Train.TrainObjectItem.TRAINOBJECTTYPE.REVERSAL);
            if (reversal != null)
                item["nextReversalDistanceM"] = reversal.DistanceToTrainM;
            var waiting = First(Train.TrainObjectItem.TRAINOBJECTTYPE.WAITING_POINT);
            if (waiting != null)
                item["nextWaitingPointDistanceM"] = waiting.DistanceToTrainM;
            var switchAhead = First(Train.TrainObjectItem.TRAINOBJECTTYPE.FACING_SWITCH, Train.TrainObjectItem.TRAINOBJECTTYPE.TRAILING_SWITCH);
            if (switchAhead != null)
                item["nextSwitchDistanceM"] = switchAhead.DistanceToTrainM;
            var tunnel = First(Train.TrainObjectItem.TRAINOBJECTTYPE.TUNNEL);
            if (tunnel != null)
                item["nextTunnelDistanceM"] = tunnel.DistanceToTrainM;
        }

        #endregion
    }
}
