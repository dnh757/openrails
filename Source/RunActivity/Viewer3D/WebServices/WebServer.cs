// COPYRIGHT 2020 by the Open Rails project.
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
//
// ===========================================================================================
//      Open Rails Web Server
//      Based on an idea by Dan Reynolds (HighAspect) - 2017-12-21
// ===========================================================================================

using EmbedIO;
using EmbedIO.Routing;
using EmbedIO.WebApi;
using Microsoft.Xna.Framework;
using Newtonsoft.Json;
using Newtonsoft.Json.Serialization;
using Orts.Common;
using Orts.Formats.Msts;
using Orts.Simulation.Physics;
using Orts.Viewer3D.RollingStock;
using ORTS.Common;
using ORTS.Common.Input;
using ORTS.Settings;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Orts.Viewer3D.WebServices.SwitchPanel;

namespace Orts.Viewer3D.WebServices
{
    /// <summary>
    /// A static class that contains server creation and helper methods for the
    /// Open Rails web server.
    /// </summary>
    public static class WebServer
    {
        /// <summary>
        /// Create a web server with a single listening address.
        /// </summary>
        /// <param name="url">The URL prefix to listen on.</param>
        /// <param name="path">The root directory to serve static files from.</param>
        /// <returns>The EmbedIO web server instance.</returns>
        public static EmbedIO.WebServer CreateWebServer(string url, string path) => CreateWebServer(new string[] { url }, path);

        /// <summary>
        /// Create a web server with multiple listening addresses.
        /// </summary>
        /// <param name="urls">A list of URL prefixes to listen on.</param>
        /// <param name="path">The root directory to serve static files from.</param>
        /// <returns>The EmbedIO web server instance.</returns>
        public static EmbedIO.WebServer CreateWebServer(IEnumerable<string> urls, string path)
        {
            // Viewer is not yet initialized in the GameState object - wait until it is
            while (Program.Viewer == null)
                Thread.Sleep(1000);

            // Performance: EmbedIO's default console logger writes a line for every request, which costs the
            // simulation frames when an external controller polls the API several times a second. Open Rails
            // has no console, so nothing is lost by removing it.
            try
            {
                Swan.Logging.Logger.UnregisterLogger<Swan.Logging.ConsoleLogger>();
            }
            catch (Exception)
            {
                // Not registered: nothing to remove.
            }

            return new EmbedIO.WebServer(o => o
                    .WithUrlPrefixes(urls))
                .WithModule(new SwitchPanelModule("/switchpanel", Program.Viewer))
                .WithModule(Program.Viewer.TrainCarOperationsWebpage = new TrainCarOperationsWebpage("/traincaroperations", Program.Viewer))
                .WithModule(Program.Viewer.ActivityEventsWebpage = new ActivityEventsWebpage("/activityevents", Program.Viewer))
                // Train data API, version 1 (see WebServices/ApiV1/README.md). Registered before "/API" so that "/api/v1" is never
                // taken by the older, unversioned API module, and the WebSocket before its parent path.
                .WithModule(new ApiV1.TrainDataSubscriptionModule("/api/v1/websocket", Program.Viewer))
                .WithWebApi("/api/v1", SerializationCallback, m => m
                    .WithController(() => new ApiV1.TrainDataApiController(Program.Viewer)))
                .WithWebApi("/API", SerializationCallback, m => m
                    .WithController(() => new ORTSApiController(Program.Viewer)))
                // do not cache when debugging to make changing and testing web files easier
                .WithStaticFolder("/", path, !System.Diagnostics.Debugger.IsAttached);
        }

        /// <remarks>
        /// The Swan serializer used by EmbedIO does not serialize custom classes,
        /// so this callback replaces it with the Newtonsoft serializer.
        /// </remarks>
        /// <remarks>
        /// Performance: the settings, and with them the contract resolver, are made once. Newtonsoft caches the
        /// contracts (reflection over each serialized type) inside the resolver, so a new resolver for every
        /// request repeated that reflection and its allocations on every request, and the extra garbage
        /// collections paused the render and update threads while an external controller was polling.
        /// </remarks>
        private static readonly JsonSerializerSettings SerializerSettings = new JsonSerializerSettings()
        {
            Formatting = Formatting.Indented,
            ContractResolver = new XnaFriendlyResolver()
        };

        private static async Task SerializationCallback(IHttpContext context, object data)
        {
            using (var text = context.OpenResponseText(new UTF8Encoding()))
            {
                await text.WriteAsync(JsonConvert.SerializeObject(data, SerializerSettings));
            }
        }
        
        public static async Task<T> DeserializationCallback<T>(IHttpContext context)
        {
            using (var text = context.OpenRequestText())
            {
                return JsonConvert.DeserializeObject<T>(await text.ReadToEndAsync());
            }
        }

        /// <summary>
        /// This contract resolver fixes JSON serialization for certain XNA classes.
        /// </summary>
        /// <remarks>
        /// Many thanks to <a href="https://stackoverflow.com/a/44238343">Elliott Darfink of Stack Overflow</a>.
        /// </remarks>
        private class XnaFriendlyResolver : DefaultContractResolver
        {
            protected override JsonContract CreateContract(Type objectType)
            {
                if (objectType == typeof(Rectangle) || objectType == typeof(Point))
                    return CreateObjectContract(objectType);
                return base.CreateContract(objectType);
            }
        }
    }

    /// <summary>
    /// An API controller that serves Open Rails data from an attached Viewer.
    /// </summary>
    internal class ORTSApiController : WebApiController
    {
        /// <summary>
        /// The Viewer to serve train data from.
        /// </summary>
        private readonly Viewer Viewer;
        protected WorldLocation cameraLocation = new WorldLocation();

        public ORTSApiController(Viewer viewer)
        {
            Viewer = viewer;
        }

        #region /API/APISAMPLE
        public struct Embedded
        {
            public string Str;
            public int Numb;
        }
        public struct ApiSampleData
        {
            public int intData;
            public string strData;
            public DateTime dateData;
            public Embedded embedded;
            public string[] strArrayData;
        }

        // Call from JavaScript is case-sensitive, with /API prefix, e.g:
        //   hr.open("GET", "/API/APISAMPLE", true);
        [Route(HttpVerbs.Get, "/APISAMPLE")]
        public ApiSampleData ApiSample() => new ApiSampleData()
        {
            intData = 576,
            strData = "Sample String",
            dateData = new DateTime(2018, 1, 1),
            embedded = new Embedded()
            {
                Str = "Embedded String",
                Numb = 123
            },
            strArrayData = new string[5]
            {
                "First member",
                "Second member",
                "Third member",
                "Fourth member",
                "Fifth member"
            }
        };
        #endregion


        #region /API/HUD
        public struct HudApiTable
        {
            public int nRows;
            public int nCols;
            public string[] values;
        }

        public struct HudApiArray
        {
            public int nTables;
            public HudApiTable commonTable;
            public HudApiTable extraTable;
        }

        [Route(HttpVerbs.Get, "/HUD/{pageNo}")]
        // Example URL where pageNo = 3:
        //   "http://localhost:2150/API/HUD/3" returns data in JSON
        // Call from JavaScript is case-sensitive, with /API prefix, e.g:
        //   hr.open("GET", "/API/HUD" + pageNo, true);
        // The name of this method is not significant.
        public HudApiArray ApiHUD(int pageNo)
        {
            var hudApiArray = new HudApiArray()
            {
                nTables = 1,
                commonTable = ApiHUD_ProcessTable(0)
            };

            if (pageNo > 0)
            {
                hudApiArray.nTables = 2;
                hudApiArray.extraTable = ApiHUD_ProcessTable(pageNo);
            }
            return hudApiArray;
        }

        private HudApiTable ApiHUD_ProcessTable(int pageNo)
        {
            Popups.HUDWindow.TableData hudTable = Viewer.HUDWindow.PrepareTable(pageNo);
            int nRows = hudTable.Cells.GetLength(0);
            int nCols = hudTable.Cells.GetLength(1);
            IEnumerable<string> GetValues()
            {
                foreach (int r in Enumerable.Range(0, nRows))
                    foreach (int c in Enumerable.Range(0, nCols))
                        yield return hudTable.Cells[r, c];
            }
            return new HudApiTable()
            {
                nRows = nRows,
                nCols = nCols,
                values = GetValues().ToArray()
            };
        }
        #endregion


        #region /API/TRACKMONITORDISPLAY
        [Route(HttpVerbs.Get, "/TRACKMONITORDISPLAY")]
        public IEnumerable<TrackMonitorDisplay.ListLabel> TrackMonitorDisplayList() => Viewer.TrackMonitorDisplayList();
        #endregion


        #region /API/TRAININFO
        [Route(HttpVerbs.Get, "/TRAININFO")]
        public TrainInfo TrainInfo() => Viewer.GetWebTrainInfo();
        #endregion


        #region /API/LOCOMOTIVESTATUS
        // Every value of the player locomotive and train in one reply, read from the simulation objects (not the HUD or the cab view). See LocomotiveStatus.cs.
        [Route(HttpVerbs.Get, "/LOCOMOTIVESTATUS")]
        public LocomotiveStatus LocomotiveStatus() => Viewer.GetWebLocomotiveStatus();
        #endregion


        #region /API/LOCOMOTIVEFILES
        // The player locomotive's .eng file as text. See LocomotiveFiles.cs.
        [Route(HttpVerbs.Get, "/LOCOMOTIVEFILES")]
        public LocomotiveFiles LocomotiveFiles() => Viewer.GetWebLocomotiveFiles();
        #endregion


        #region /API/TRAINDRIVINGDISPLAY
        [Route(HttpVerbs.Get, "/TRAINDRIVINGDISPLAY")]
        public IEnumerable<TrainDrivingDisplay.ListLabel> TrainDrivingDisplay([QueryField] bool normalText, [QueryField] bool external) => Viewer.TrainDrivingDisplayList(normalText, external);   // external=true adds the read-only External rows (brake notches, feed valve), see TrainDrivingDisplay.AddExternalRows
        #endregion

        #region /API/TRAINDPUDISPLAY
        [Route(HttpVerbs.Get, "/TRAINDPUDISPLAY")]
        public IEnumerable<TrainDpuDisplay.ListLabel> TrainDpuDisplay([QueryField] bool normalText) => Viewer.TrainDpuDisplayList(normalText);
        #endregion

        #region /API/CABCONTROLS
        // Note: to see the JSON, use "localhost:2150/API/CABCONTROLS" - Beware: case matters
        // Note: to run the webpage, use "localhost:2150/CabControls/index.html" - case doesn't matter
        // or use "localhost:2150/CabControls/"
        // Do not use "localhost:2150/CabControls/"
        // as that will return the webpage, but the path will be "/" not "/CabControls/ and the appropriate scripts will not be loaded.

        [Route(HttpVerbs.Get, "/CABCONTROLS")]
        public IEnumerable<ControlValue> CabControls() => ((MSTSLocomotiveViewer)Viewer.PlayerLocomotiveViewer).GetWebControlValueList();
        #endregion

        #region /API/CABCONTROLS
        // SetCabControls() expects a request passing an array of ControlValuePost objects using JSON.
        // For example:
        // [{ "TypeName": "THROTTLE"    // A CABViewControlTypes name - must be uppercase.
        //  , "ControlIndex": 1         // Index of control type in CVF (optional for most controls)
        //  , "Value": 0.50             // A floating-point value
        //  }
        // ]

        [Route(HttpVerbs.Post, "/CABCONTROLS")]
        public async Task SetCabControls()
        {
            WebServerAccess.CheckControl(HttpContext, Viewer.Settings);     // control from other computers only when the user allows it
            var data = await HttpContext.GetRequestDataAsync<IEnumerable<ControlValuePost>>(WebServer.DeserializationCallback<IEnumerable<ControlValuePost>>);
            var dev = UserInput.WebDeviceState;
            foreach (var control in data)
            {
                // ExternalDeviceState.SetCabControl sets the value and forces Changed (see the note below); the /api/v1 control actions use it too.
                dev.SetCabControl(new CabViewControlType(control.TypeName), control.ControlIndex, (float)control.Value);
                // FIX 20260920: Auto Brake's graduated notches (1st Service, Full Service, etc.)
                // are reached entirely through /API/COMMANDS' ControlTrainBrakeIncrease/Decrease
                // pulses (see MSTSLocomotiveViewer.UserInputCommands), which never touch this
                // CabControls dictionary at all. So once Release (Value=0.0) is posted here once,
                // this ExternalDeviceCabControl's cached value sits at 0.0 indefinitely - nothing
                // else ever POSTs a different value to it while the handle walks the graduated
                // zone via commands instead. The very next time the handle returns to Release and
                // posts the SAME 0.0 again, Value's setter (see ExternalDeviceCabControl.Value in
                // UserInputExternal.cs) sees no numeric change from its stale cached copy and never
                // sets Changed - so HandleUserInput() silently skips re-applying it, even though the
                // locomotive's actual brake position has since moved far from 0 via the commands
                // path. Confirmed against a control stand's own log: the first Release after startup worked,
                // but every subsequent Release attempted from within the graduated Service zone was
                // silently dropped, leaving the train brake notch frozen exactly where the pulses
                // had last left it. A /API/CABCONTROLS POST is an explicit, infrequent, deliberate
                // command from an external controller (unlike RailDriver's own continuous polling
                // loop, which still benefits from the Value setter's own dedup) - the caller is
                // asserting the desired state and expects it applied regardless of whether some
                // other path already moved the real value away from what this dictionary entry
                // last cached, so force Changed here unconditionally rather than relying on the
                // Value setter's equality check (done in ExternalDeviceState.SetCabControl).
            }
        }
        #endregion

        #region /API/COMMANDS
        // External control: generic UserCommand injection, independent of CabView (.cvf)
        // content. Unlike /API/CABCONTROLS (limited to a handful of CabViewControlTypes
        // and whatever discrete controls the current cab happens to render), this
        // accepts ANY UserCommand name (see ORTS.Common.Input.UserCommand) - e.g. horn,
        // sanders, pantograph raise/lower, bell, headlight, DPU commands, etc.
        //
        // Note: to see the JSON, use "localhost:2150/API/COMMANDS" - Beware: case matters

        [Route(HttpVerbs.Get, "/COMMANDS")]
        public IEnumerable<CommandValue> Commands() => UserInput.WebDeviceState.GetWebCommandValueList();

        // SetCommands() expects a request passing an array of CommandValuePost objects
        // using JSON. For example:
        // [{ "Command": "ControlHornToggle"  // A UserCommand name - must match the enum exactly.
        //  , "Pressed": true                 // true = button down, false = button up.
        //  }
        // ]
        // A press-and-release (e.g. toggling the horn) is two calls: Pressed=true then
        // Pressed=false, mirroring how a physical button reports edge transitions.
        //
        // A small number of "Command" values are NOT UserCommand enum members. These are
        // EOT (End of Train device) actions - CommTest/Disarm/ArmTwoWay - which in the base
        // game are only reachable by mouse-clicking their CabViewControlType on a rendered
        // cab view (see MSTSLocomotiveViewer's cabview mouse-click handler). There is no
        // UserCommand/keyboard binding for them at all. Rather than plumb a whole new
        // UserCommand + keybinding through ORTS.Settings/InputSettings just to reuse the
        // generic path above, we special-case their three action names here and invoke the
        // same Command classes (EOTCommTestCommand/EOTDisarmCommand/EOTArmTwoWayCommand)
        // the mouse handler already uses. Their static Receiver is kept up to date whenever
        // the player locomotive changes (see Simulator.cs), exactly like every other
        // Command class used elsewhere in this file, so simply constructing one here (on
        // Pressed=true; these are momentary button actions, so Pressed=false is a no-op)
        // triggers the action with no further wiring required.
        // Also used by the /api/v1 commands (WebServices/ApiV1/TrainDataItems.cs).
        internal static readonly Dictionary<string, Action<Viewer>> EOTActions = new Dictionary<string, Action<Viewer>>
        {
            { "EOTCommTest",  (viewer) => new EOTCommTestCommand(viewer.Log) },
            { "EOTDisarm",    (viewer) => new EOTDisarmCommand(viewer.Log) },
            { "EOTArmTwoWay", (viewer) => new EOTArmTwoWayCommand(viewer.Log) },
        };

        [Route(HttpVerbs.Post, "/COMMANDS")]
        public async Task<CommandsPostResult> SetCommands()
        {
            WebServerAccess.CheckControl(HttpContext, Viewer.Settings);     // control from other computers only when the user allows it
            var data = await HttpContext.GetRequestDataAsync<IEnumerable<CommandValuePost>>(WebServer.DeserializationCallback<IEnumerable<CommandValuePost>>);
            var dev = UserInput.WebDeviceState;
            var unrecognized = new List<string>();
            foreach (var command in data)
            {
                if (EOTActions.TryGetValue(command.Command, out var eotAction))
                {
                    // Momentary action - only fire on the down edge, ignore the release.
                    if (command.Pressed)
                    {
                        eotAction(Viewer);
                    }
                }
                else if (Enum.TryParse<UserCommand>(command.Command, out var userCommand))
                {
                    dev.SetCommandState(userCommand, command.Pressed);
                }
                else
                {
                    // Surface bad/misspelled UserCommand names in the response instead
                    // of silently dropping them - a typo should not look identical to
                    // "posted fine, nothing happened."
                    unrecognized.Add(command.Command);
                }
            }
            return new CommandsPostResult { Unrecognized = unrecognized.ToArray() };
        }
        #endregion

        #region /API/TIME
        [Route(HttpVerbs.Get, "/TIME")]
        public double Time() => Viewer.Simulator.ClockTime;
        #endregion

        #region /API/MAP/INIT
        [Route(HttpVerbs.Get, "/MAP/INIT")]
        public InfoApiMap InfoApiMap() => GetApiMapInfo(Viewer);
        #endregion

        public static InfoApiMap GetApiMapInfo(Viewer viewer)
        {
            InfoApiMap infoApiMap = new InfoApiMap(
                viewer.PlayerLocomotive.PowerSupply.GetType().Name);

            viewer.Simulator.TDB.TrackDB.AddTrNodesToPointsOnApiMap(infoApiMap);

            viewer.Simulator.TDB.TrackDB.AddTrItemsToPointsOnApiMap(infoApiMap);

            return infoApiMap;
        }

        #region /API/MAP
        [Route(HttpVerbs.Get, "/MAP")]
        public LatLonDirection LatLonDirection() => Viewer.Simulator.PlayerLocomotive.GetLatLonDirection();
        #endregion
    }
}
