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

// TRAIN DATA API, VERSION 1: the objects (players, trains, cars, cabs, controls, commands) of the "API for train data" proposal, and how
// an id in a URL finds them. Shared by the REST controller (TrainDataApiController.cs) and the WebSocket subscription service
// (TrainDataSubscriptionModule.cs). See README.md in this folder for the design notes and the open points this demonstration settles.
//
// Every item is built as an ordered dictionary of lower camel case properties, so the REST reply and a subscription field read the same
// names. The values come from the same code as /API/LOCOMOTIVESTATUS (LocomotiveStatus.cs), so the catalog is the same.
// Read-only except Apply*Action, which only hands values to UserInput.WebDeviceState, as /API/CABCONTROLS and /API/COMMANDS do; the
// update thread applies them on its next frame.

using Orts.Formats.Msts;
using Orts.Simulation.Physics;
using Orts.Simulation.RollingStocks;
using ORTS.Common;
using ORTS.Common.Input;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;

namespace Orts.Viewer3D.WebServices.ApiV1
{
    /// <summary>
    /// An id in a URL that does not match anything, or a request that cannot be carried out.
    /// </summary>
    public class TrainDataApiException : Exception
    {
        public TrainDataApiException(string message) : base(message) { }
    }

    /// <summary>
    /// One control of a locomotive cab. The list is fixed and comes from the locomotive itself, not from the cab view (.cvf), so a cab
    /// view that does not draw a control does not hide it.
    /// </summary>
    internal class TrainDataControl
    {
        public string Id;
        public string Name;
        /// <summary>Null when the locomotive does not have this control.</summary>
        public Func<MSTSLocomotive, bool> Exists;
        public Func<MSTSLocomotive, float> Value;
        public Func<MSTSLocomotive, float> Minimum;
        public Func<MSTSLocomotive, float> Maximum;
        public Func<MSTSLocomotive, int?> Notch = loco => null;
        public Func<MSTSLocomotive, string> State = loco => null;
        /// <summary>The /API/CABCONTROLS type the value is sent as, and how the value is converted for it.</summary>
        public CABViewControlTypes CabControlType;
        public Func<float, float> ToCabControlValue = value => value;
    }

    /// <summary>
    /// A cab of a locomotive: "front", and "rear" when the locomotive has a second cab.
    /// </summary>
    internal class TrainDataCab
    {
        public MSTSLocomotive Locomotive;
        public string Id;
        public string Name;
    }

    public static class TrainDataItems
    {
        public const string Prefix = "/api/v1";

        /// <summary>The only local player.</summary>
        public const string LocalPlayerId = "local";

        /// <summary>
        /// Special id (in addition to *, +N and -N): the player's train, the player's locomotive in that train, the cab the player is in,
        /// and the local player. It follows the player through train splits, joins and locomotive changes, so a subscription to
        /// "/trains/player/cars/player velocityMpS" keeps working when the numbered ids change.
        /// </summary>
        public const string PlayerId = "player";

        /// <summary>How long a "pulse" holds a command down. Longer than a frame at low frame rates, so the update thread sees both edges.</summary>
        public const int PulseMilliseconds = 250;

        #region Paths

        public static string PlayerPath(string id) => $"{Prefix}/players/{id}";
        public static string TrainPath(Train train) => $"{Prefix}/trains/{TrainId(train)}";
        public static string CarPath(TrainCar car) => $"{TrainPath(car.Train)}/cars/{CarId(car)}";
        internal static string CabPath(TrainDataCab cab) => $"{CarPath(cab.Locomotive)}/cabs/{cab.Id}";
        internal static string ControlPath(TrainDataCab cab, TrainDataControl control) => $"{CabPath(cab)}/controls/{control.Id}";

        /// <summary>The Open Rails train number. Open Rails keeps it for the part of a split train that keeps the original Train object.</summary>
        public static string TrainId(Train train) => train.Number.ToString();

        /// <summary>The car's unique id in the simulation (UiD).</summary>
        public static string CarId(TrainCar car) => car.UiD.ToString();

        #endregion

        #region Lists (each a copy, so a train coupling or splitting during a request cannot break a loop)

        internal static List<Train> Trains(Viewer viewer)
        {
            for (var attempt = 0; ; attempt++)
            {
                try
                {
                    return viewer.Simulator.Trains.ToList();
                }
                catch (InvalidOperationException) when (attempt < 3)
                {
                    // The list changed while it was copied: try again.
                }
            }
        }

        internal static List<TrainCar> Cars(Train train)
        {
            for (var attempt = 0; ; attempt++)
            {
                try
                {
                    return train.Cars.ToList();
                }
                catch (InvalidOperationException) when (attempt < 3)
                {
                }
            }
        }

        internal static List<TrainDataCab> Cabs(TrainCar car)
        {
            var cabs = new List<TrainDataCab>();
            if (car is MSTSLocomotive locomotive && locomotive.CabViewList.Count > 0)
            {
                cabs.Add(new TrainDataCab { Locomotive = locomotive, Id = "front", Name = "Front cab" });
                if (locomotive.CabViewList.Count > 1)
                    cabs.Add(new TrainDataCab { Locomotive = locomotive, Id = "rear", Name = "Rear cab" });
            }
            return cabs;
        }

        internal static readonly List<TrainDataControl> AllControls = new List<TrainDataControl>
        {
            new TrainDataControl
            {
                Id = "throttle", Name = "Throttle", CabControlType = CABViewControlTypes.THROTTLE,
                Exists = loco => loco.ThrottleController != null,
                Value = loco => loco.ThrottleController.CurrentValue,
                Minimum = loco => loco.ThrottleController.MinimumValue,
                Maximum = loco => loco.ThrottleController.MaximumValue,
                Notch = loco => loco.ThrottleController.CurrentNotch,
            },
            new TrainDataControl
            {
                Id = "dynamic-brake", Name = "Dynamic brake", CabControlType = CABViewControlTypes.DYNAMIC_BRAKE,
                Exists = loco => loco.DynamicBrakeController != null,
                Value = loco => loco.DynamicBrakeController.CurrentValue,
                Minimum = loco => loco.DynamicBrakeController.MinimumValue,
                Maximum = loco => loco.DynamicBrakeController.MaximumValue,
                Notch = loco => loco.DynamicBrakeController.CurrentNotch,
                State = loco => loco.DynamicBrakeController.GetStatus(),
            },
            new TrainDataControl
            {
                Id = "train-brake", Name = "Train brake", CabControlType = CABViewControlTypes.TRAIN_BRAKE,
                Exists = loco => loco.TrainBrakeController != null && loco.TrainBrakeController.IsValid(),
                Value = loco => loco.TrainBrakeController.CurrentValue,
                Minimum = loco => loco.TrainBrakeController.MinimumValue,
                Maximum = loco => loco.TrainBrakeController.MaximumValue,
                State = loco => loco.TrainBrakeController.GetStatus(),
            },
            new TrainDataControl
            {
                Id = "engine-brake", Name = "Engine brake", CabControlType = CABViewControlTypes.ENGINE_BRAKE,
                Exists = loco => loco.EngineBrakeController != null && loco.EngineBrakeController.IsValid(),
                Value = loco => loco.EngineBrakeController.CurrentValue,
                Minimum = loco => loco.EngineBrakeController.MinimumValue,
                Maximum = loco => loco.EngineBrakeController.MaximumValue,
                State = loco => loco.EngineBrakeController.GetStatus(),
            },
            new TrainDataControl
            {
                // -1 reverse, 0 neutral, 1 forward. A steam locomotive's value is its cutoff, -1 to 1.
                Id = "reverser", Name = "Reverser", CabControlType = CABViewControlTypes.DIRECTION,
                Exists = loco => true,
                Value = loco => loco is MSTSSteamLocomotive ? loco.Train.MUReverserPercent / 100f
                    : loco.Direction == Direction.Forward ? 1 : loco.Direction == Direction.Reverse ? -1 : 0,
                Minimum = loco => -1,
                Maximum = loco => 1,
                State = loco => loco.Direction.ToString(),
            },
            new TrainDataControl
            {
                // 0 off, 1 dim, 2 bright. The value is set directly (the cab control handler steps it as far as needed in one frame).
                Id = "headlight", Name = "Headlight", CabControlType = CABViewControlTypes.FRONT_HLIGHT,
                Exists = loco => true,
                Value = loco => loco.Headlight,
                Minimum = loco => 0,
                Maximum = loco => 2,
                ToCabControlValue = value => (float)Math.Round(value) + 1,     // the FRONT_HLIGHT cab control counts from 1
            },
            new TrainDataControl
            {
                // 0 off, 1 on
                Id = "wipers", Name = "Wipers", CabControlType = CABViewControlTypes.WIPERS,
                Exists = loco => true,
                Value = loco => loco.Wiper ? 1 : 0,
                Minimum = loco => 0,
                Maximum = loco => 1,
            },
            new TrainDataControl
            {
                // The cruise control's selected speed, m/s
                Id = "cruise-control-speed", Name = "Cruise control speed", CabControlType = CABViewControlTypes.ORTS_SELECTED_SPEED_SELECTOR,
                Exists = loco => loco.CruiseControl != null,
                Value = loco => loco.CruiseControl.SelectedSpeedMpS,
                Minimum = loco => 0,
                Maximum = loco => loco.MaxSpeedMpS > 0 && loco.MaxSpeedMpS < 1e3f ? loco.MaxSpeedMpS : 100,
            },
            new TrainDataControl
            {
                Id = "steam-heat", Name = "Steam heat", CabControlType = CABViewControlTypes.STEAM_HEAT,
                Exists = loco => loco.IsSteamHeatFitted,
                Value = loco => loco.SteamHeatController.CurrentValue,
                Minimum = loco => 0,
                Maximum = loco => 1,
            },
            SteamControl("blower", "Blower", CABViewControlTypes.BLOWER, steam => steam.BlowerController.CurrentValue),
            SteamControl("damper", "Damper", CABViewControlTypes.DAMPERS_FRONT, steam => steam.DamperController.CurrentValue),
            SteamControl("firebox-door", "Firebox door", CABViewControlTypes.FIREHOLE, steam => steam.FireboxDoorController.CurrentValue),
            SteamControl("injector1", "Injector 1", CABViewControlTypes.WATER_INJECTOR1, steam => steam.Injector1Controller.CurrentValue),
            SteamControl("injector2", "Injector 2", CABViewControlTypes.WATER_INJECTOR2, steam => steam.Injector2Controller.CurrentValue),
            SteamControl("small-ejector", "Small ejector", CABViewControlTypes.SMALL_EJECTOR, steam => steam.SmallEjectorController.CurrentValue),
            SteamControl("large-ejector", "Large ejector", CABViewControlTypes.ORTS_LARGE_EJECTOR, steam => steam.LargeEjectorController.CurrentValue),
        };

        /// <summary>A steam locomotive control, 0 to 1 (closed to fully open).</summary>
        static TrainDataControl SteamControl(string id, string name, CABViewControlTypes type, Func<MSTSSteamLocomotive, float> value) => new TrainDataControl
        {
            Id = id, Name = name, CabControlType = type,
            Exists = loco => loco is MSTSSteamLocomotive,
            Value = loco => value((MSTSSteamLocomotive)loco),
            Minimum = loco => 0,
            Maximum = loco => 1,
        };

        internal static List<TrainDataControl> Controls(TrainDataCab cab)
        {
            return AllControls.Where(control => Exists(control, cab.Locomotive)).ToList();
        }

        static bool Exists(TrainDataControl control, MSTSLocomotive locomotive)
        {
            try
            {
                return control.Exists(locomotive);
            }
            catch (Exception)
            {
                return false;
            }
        }

        /// <summary>All user commands (the keyboard commands) and the EOT actions that have no keyboard command.</summary>
        internal static readonly List<string> AllCommands = Enum.GetNames(typeof(UserCommand))
            .Concat(ORTSApiController.EOTActions.Keys)
            .ToList();

        #endregion

        #region Finding objects by id

        /// <summary>
        /// Finds the objects for an "ids" part of a URL: comma-separated ids, each an id, "*", "+N", "-N" or "player".
        /// Throws TrainDataApiException when one of them matches nothing.
        /// </summary>
        internal static List<T> Select<T>(IList<T> items, Func<T, string> idOf, string ids, T player, string what) where T : class
        {
            var result = new List<T>();
            foreach (var part in (ids ?? "").Split(','))
            {
                var token = part.Trim();
                if (token == "*")
                    result.AddRange(items);
                else
                    result.Add(Find(items, idOf, token, player) ?? throw new TrainDataApiException($"No {what} with id \"{token}\""));
            }
            return result;
        }

        /// <summary>One id, "+N", "-N" or "player"; null when it matches nothing.</summary>
        internal static T Find<T>(IList<T> items, Func<T, string> idOf, string token, T player) where T : class
        {
            if (string.IsNullOrEmpty(token))
                return null;
            if (token == PlayerId)
                return player != null && items.Contains(player) ? player : null;
            if ((token[0] == '+' || token[0] == '-') && int.TryParse(token.Substring(1), out var n) && n >= 1)
            {
                var index = token[0] == '+' ? n - 1 : items.Count - n;
                return index >= 0 && index < items.Count ? items[index] : null;
            }
            return items.FirstOrDefault(item => idOf(item) == token);
        }

        internal static MSTSLocomotive PlayerLocomotive(Viewer viewer) => viewer.PlayerLocomotive as MSTSLocomotive;

        internal static TrainDataCab PlayerCab(Viewer viewer, IList<TrainDataCab> cabs)
        {
            var locomotive = PlayerLocomotive(viewer);
            if (locomotive == null)
                return null;
            var id = locomotive.UsingRearCab ? "rear" : "front";
            return cabs.FirstOrDefault(cab => cab.Locomotive == locomotive && cab.Id == id);
        }

        internal static Train FindTrain(Viewer viewer, string id) =>
            Find(Trains(viewer), TrainId, id, viewer.PlayerTrain) ?? throw new TrainDataApiException($"No train with id \"{id}\"");

        internal static TrainCar FindCar(Viewer viewer, Train train, string id) =>
            Find(Cars(train), CarId, id, viewer.PlayerLocomotive) ?? throw new TrainDataApiException($"No car with id \"{id}\" in train {TrainId(train)}");

        internal static TrainDataCab FindCab(Viewer viewer, TrainCar car, string id)
        {
            var cabs = Cabs(car);
            return Find(cabs, cab => cab.Id, id, PlayerCab(viewer, cabs)) ?? throw new TrainDataApiException($"No cab with id \"{id}\" in car {CarId(car)}");
        }

        /// <summary>
        /// The item at an item path (with or without the "/api/v1" prefix), for example "/trains/player/cars/player". Each id must be a
        /// single id (no commas, no "*"). Returns null when the path is not an item path or an id matches nothing.
        /// </summary>
        internal static Dictionary<string, object> ItemAtPath(Viewer viewer, string[] segments, bool routeAhead = true)
        {
            try
            {
                if (segments.Length == 2 && segments[0] == "players")
                    return segments[1] == LocalPlayerId || segments[1] == PlayerId || segments[1] == "+1" || segments[1] == "-1" ? PlayerItem(viewer) : null;
                if (segments.Length == 2 && segments[0] == "commands")
                    return AllCommands.Contains(segments[1]) ? CommandItem(segments[1]) : null;
                if (segments.Length < 2 || segments.Length % 2 != 0 || segments[0] != "trains")
                    return null;
                var train = FindTrain(viewer, segments[1]);
                if (segments.Length == 2)
                    return TrainItem(viewer, train, routeAhead);
                if (segments[2] != "cars")
                    return null;
                var car = FindCar(viewer, train, segments[3]);
                if (segments.Length == 4)
                    return CarItem(viewer, car);
                if (segments[4] != "cabs")
                    return null;
                var cab = FindCab(viewer, car, segments[5]);
                if (segments.Length == 6)
                    return CabItem(viewer, cab);
                if (segments.Length != 8 || segments[6] != "controls")
                    return null;
                var control = Controls(cab).FirstOrDefault(c => c.Id == segments[7]);
                return control == null ? null : ControlItem(viewer, cab, control);
            }
            catch (TrainDataApiException)
            {
                return null;
            }
        }

        /// <summary>Splits an item path into its parts, without the "/api/v1" prefix. Null when it is not a single-id item path.</summary>
        internal static string[] ParseItemPath(string path)
        {
            if (string.IsNullOrWhiteSpace(path))
                return null;
            var trimmed = path.Trim();
            if (trimmed.StartsWith(Prefix + "/", StringComparison.Ordinal))
                trimmed = trimmed.Substring(Prefix.Length);
            var segments = trimmed.Trim('/').Split('/');
            if (segments.Length < 2 || segments.Length % 2 != 0)
                return null;
            for (var i = 1; i < segments.Length; i += 2)
            {
                if (segments[i].Length == 0 || segments[i].Contains(',') || segments[i] == "*")
                    return null;
            }
            return segments;
        }

        #endregion

        #region Items

        internal static Dictionary<string, object> Summary(string id, string name) => new Dictionary<string, object> { ["id"] = id, ["name"] = name };

        internal static Dictionary<string, object> PlayerItem(Viewer viewer)
        {
            var locomotive = PlayerLocomotive(viewer);
            var item = Summary(LocalPlayerId, "Local player");
            item["type"] = "local";
            item["trains"] = locomotive?.Train != null ? new List<string> { TrainPath(locomotive.Train) } : new List<string>();
            item["train-cars"] = locomotive?.Train != null ? new List<string> { CarPath(locomotive) } : new List<string>();
            var cab = locomotive?.Train != null ? PlayerCab(viewer, Cabs(locomotive)) : null;
            item["train-car-cabs"] = cab != null ? new List<string> { CabPath(cab) } : new List<string>();
            return item;
        }

        static List<string> Players(bool isPlayer) => isPlayer ? new List<string> { PlayerPath(LocalPlayerId) } : new List<string>();

        /// <param name="routeAhead">False leaves out the signals and route ahead (TrainDataCatalog.RouteAheadProperties), which cost more.</param>
        internal static Dictionary<string, object> TrainItem(Viewer viewer, Train train, bool routeAhead = true)
        {
            var cars = Cars(train);
            var isPlayerTrain = train == viewer.PlayerTrain;
            var item = Summary(TrainId(train), string.IsNullOrEmpty(train.Name) ? $"Train {train.Number}" : train.Name);
            item["players"] = Players(isPlayerTrain);
            item["type"] = train.TrainType.ToString();
            item["cars"] = cars.Select(CarPath).ToList();
            item["speedMpS"] = Math.Abs(train.SpeedMpS);
            // Length, car count, last car and EOT values, as /API/LOCOMOTIVESTATUS (seen from the player locomotive, or the lead locomotive)
            var locomotive = isPlayerTrain ? PlayerLocomotive(viewer) : train.LeadLocomotive as MSTSLocomotive;
            AddFields(item, LocomotiveStatusExtensions.GetTrain(locomotive, train), TrainRenames);
            // Route, distributed power, and the signals and route ahead
            TrainDataCatalog.AddTrain(item, viewer, train, cars, routeAhead);
            return item;
        }

        internal static Dictionary<string, object> CarItem(Viewer viewer, TrainCar car)
        {
            var isPlayerLocomotive = car == viewer.PlayerLocomotive;
            var locomotive = car as MSTSLocomotive;
            var file = System.IO.Path.GetFileName(car.WagFilePath ?? "");
            var name = !string.IsNullOrEmpty(locomotive?.LocomotiveName) ? locomotive.LocomotiveName : System.IO.Path.GetFileNameWithoutExtension(file);
            var item = Summary(CarId(car), name);
            item["players"] = Players(isPlayerLocomotive);
            item["type"] = locomotive == null ? "Wagon" : null;          // a locomotive's type (Diesel, Electric, Steam, ControlCar, Other) comes below
            item["file"] = file;
            item["carId"] = car.CarID;
            item["cabs"] = Cabs(car).Select(CabPath).ToList();
            item["lengthM"] = car.CarLengthM;
            item["massKg"] = car.MassKG;
            item["flipped"] = car.Flipped;
            item["speedMpS"] = Math.Abs(car.SpeedMpS);
            item["brakePipePSI"] = car.BrakeSystem.BrakeLine1PressurePSI;
            item["brakeCylinderPSI"] = car.BrakeSystem.GetCylPressurePSI();
            item["handBrake"] = car.BrakeSystem.GetHandbrakeStatus();
            TrainDataCatalog.AddCar(item, car, car.Train != null ? Cars(car.Train).IndexOf(car) : -1);
            if (locomotive != null)
            {
                // The whole /API/LOCOMOTIVESTATUS catalog for a locomotive (Locomotive, Brakes and Safety parts)
                AddFields(item, LocomotiveStatusExtensions.GetLocomotive(viewer, locomotive), LocomotiveRenames);
                AddFields(item, LocomotiveStatusExtensions.GetBrakes(locomotive, locomotive.Train), BrakesRenames);
                AddFields(item, LocomotiveStatusExtensions.GetSafety(viewer, locomotive), null);
                // Distributed power, steam, electric and the other locomotive values
                TrainDataCatalog.AddLocomotive(item, locomotive);
            }
            return item;
        }

        internal static Dictionary<string, object> CabItem(Viewer viewer, TrainDataCab cab)
        {
            var isPlayerCab = PlayerCab(viewer, Cabs(cab.Locomotive))?.Id == cab.Id && cab.Locomotive == viewer.PlayerLocomotive;
            var item = Summary(cab.Id, cab.Name);
            item["players"] = Players(isPlayerCab);
            item["active"] = isPlayerCab;
            item["controls"] = Controls(cab).Select(control => ControlPath(cab, control)).ToList();
            return item;
        }

        internal static Dictionary<string, object> ControlItem(Viewer viewer, TrainDataCab cab, TrainDataControl control)
        {
            var locomotive = cab.Locomotive;
            var item = Summary(control.Id, control.Name);
            item["value"] = control.Value(locomotive);
            item["minimumValue"] = control.Minimum(locomotive);
            item["maximumValue"] = control.Maximum(locomotive);
            item["notch"] = control.Notch(locomotive);
            item["state"] = control.State(locomotive);
            // Only the player's locomotive takes control actions (the cab controls are applied by the player locomotive's viewer)
            item["writable"] = locomotive == viewer.PlayerLocomotive;
            return item;
        }

        internal static Dictionary<string, object> CommandItem(string id)
        {
            var isEot = ORTSApiController.EOTActions.ContainsKey(id);
            var item = Summary(id, id);
            if (!isEot && Enum.TryParse<UserCommand>(id, out var command))
            {
                try
                {
                    item["name"] = GetStringAttribute.GetPrettyName(command) ?? id;
                }
                catch (NullReferenceException)
                {
                    // No display name for this command: keep the id
                }
                item["pressed"] = UserInput.WebDeviceState.IsDown(command);
                item["momentary"] = false;
            }
            else
            {
                item["pressed"] = false;
                item["momentary"] = true;      // an EOT action happens once on "pressed": true or "pulse": true
            }
            return item;
        }

        #endregion

        #region Flattening the LocomotiveStatus parts into lower camel case properties

        static readonly Dictionary<string, string> LocomotiveRenames = new Dictionary<string, string>
        {
            // Already given by the car item itself (name = locomotive name, file, carId); Type gives the car's type.
            ["File"] = null, ["CarId"] = null, ["Name"] = null, ["Type"] = "type",
        };

        static readonly Dictionary<string, string> BrakesRenames = new Dictionary<string, string>
        {
            ["Units"] = "pressureDisplayUnits",
        };

        static readonly Dictionary<string, string> TrainRenames = new Dictionary<string, string>
        {
            ["Cars"] = "carCount",             // "cars" is the list of car paths
        };

        static readonly Dictionary<Type, FieldInfo[]> FieldCache = new Dictionary<Type, FieldInfo[]>();

        static FieldInfo[] FieldsOf(Type type)
        {
            lock (FieldCache)
            {
                if (!FieldCache.TryGetValue(type, out var fields))
                    FieldCache[type] = fields = type.GetFields(BindingFlags.Public | BindingFlags.Instance);
                return fields;
            }
        }

        static void AddFields(Dictionary<string, object> item, object part, Dictionary<string, string> renames)
        {
            foreach (var field in FieldsOf(part.GetType()))
            {
                string name;
                if (renames != null && renames.TryGetValue(field.Name, out var renamed))
                {
                    if (renamed == null)
                        continue;
                    name = renamed;
                }
                else
                    name = CamelCase(field.Name);
                item[name] = Convert(field.GetValue(part));
            }
        }

        /// <summary>Nested structures (the brake notch list) become lists of lower camel case objects too.</summary>
        static object Convert(object value)
        {
            if (value is System.Collections.IEnumerable list && !(value is string))
            {
                var converted = new List<object>();
                foreach (var entry in list)
                {
                    if (entry != null && entry.GetType().IsValueType && !entry.GetType().IsPrimitive && !entry.GetType().IsEnum)
                    {
                        var nested = new Dictionary<string, object>();
                        AddFields(nested, entry, null);
                        converted.Add(nested);
                    }
                    else
                        converted.Add(entry);
                }
                return converted;
            }
            return value;
        }

        /// <summary>"BrakePipePSI" to "brakePipePSI"; a leading acronym is lowered as a word ("EOTState" would be "eotState").</summary>
        internal static string CamelCase(string name)
        {
            if (string.IsNullOrEmpty(name) || char.IsLower(name[0]))
                return name;
            var upper = 0;
            while (upper < name.Length && char.IsUpper(name[upper]))
                upper++;
            if (upper <= 1 || upper == name.Length)
                return name.Length == upper ? name.ToLowerInvariant() : char.ToLowerInvariant(name[0]) + name.Substring(1);
            // "EOTState": lower all but the last capital, which starts the next word
            return name.Substring(0, upper - 1).ToLowerInvariant() + name.Substring(upper - 1);
        }

        #endregion

        #region Actions

        /// <summary>
        /// Sets one control. The body is { "value": number }. Only the player's locomotive can be controlled.
        /// </summary>
        internal static void ApplyControlAction(Viewer viewer, TrainDataCab cab, TrainDataControl control, float value)
        {
            if (cab.Locomotive != viewer.PlayerLocomotive)
                throw new TrainDataApiException($"Control \"{control.Id}\" is not on the player's locomotive");
            var minimum = control.Minimum(cab.Locomotive);
            var maximum = control.Maximum(cab.Locomotive);
            if (float.IsNaN(value) || value < minimum - 1e-3f || value > maximum + 1e-3f)
                throw new TrainDataApiException($"Value {value} is outside {minimum} to {maximum} for control \"{control.Id}\"");
            UserInput.WebDeviceState.SetCabControl(new CabViewControlType(control.CabControlType), 0, control.ToCabControlValue(value));
        }

        /// <summary>
        /// Presses or releases one command. "pressed": true/false holds it down or lets it go (like a key); "pulse": true presses it
        /// and lets it go PulseMilliseconds later. An EOT action happens on "pressed": true or "pulse": true.
        /// </summary>
        internal static void ApplyCommandAction(Viewer viewer, string id, bool? pressed, bool pulse)
        {
            if (ORTSApiController.EOTActions.TryGetValue(id, out var eotAction))
            {
                if (pulse || pressed == true)
                    eotAction(viewer);
                return;
            }
            if (!AllCommands.Contains(id) || !Enum.TryParse<UserCommand>(id, out var command))
                throw new TrainDataApiException($"No command with id \"{id}\"");
            if (pulse)
            {
                UserInput.WebDeviceState.SetCommandState(command, true);
                _ = Task.Delay(PulseMilliseconds).ContinueWith(_ => UserInput.WebDeviceState.SetCommandState(command, false), TaskScheduler.Default);
            }
            else if (pressed.HasValue)
                UserInput.WebDeviceState.SetCommandState(command, pressed.Value);
            else
                throw new TrainDataApiException($"Command \"{id}\" needs \"pressed\" or \"pulse\"");
        }

        #endregion
    }
}
