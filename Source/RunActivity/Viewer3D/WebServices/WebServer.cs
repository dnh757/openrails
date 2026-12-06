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


        #region /API/LOCOMOTIVEFILES
        // The player locomotive's .eng file as text. See LocomotiveFiles.cs.
        [Route(HttpVerbs.Get, "/LOCOMOTIVEFILES")]
        public LocomotiveFiles LocomotiveFiles() => Viewer.GetWebLocomotiveFiles();
        #endregion


        #region /API/TRAINDRIVINGDISPLAY
        [Route(HttpVerbs.Get, "/TRAINDRIVINGDISPLAY")]
        public IEnumerable<TrainDrivingDisplay.ListLabel> TrainDrivingDisplay([QueryField] bool normalText) => Viewer.TrainDrivingDisplayList(normalText);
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
                // Every POST is applied, even when the value equals the last one posted: the control may have been moved since by other means.
                // SetCabControl sets the value and Changed; the /api/v1 control actions use it too.
                dev.SetCabControl(new CabViewControlType(control.TypeName), control.ControlIndex, (float)control.Value);
            }
        }
        #endregion

        #region /API/COMMANDS
        // Presses and releases any UserCommand, whatever the cab view (.cvf) contains, through the same path RailDriver buttons use.
        // /API/CABCONTROLS handles only a few control types plus the controls the current cab view draws.
        //
        // Note: to see the JSON, use "localhost:2150/API/COMMANDS" - Beware: case matters

        [Route(HttpVerbs.Get, "/COMMANDS")]
        public IEnumerable<CommandValue> Commands() => UserInput.WebDeviceState.GetWebCommandValueList();

        // SetCommands() expects a request passing an array of CommandValuePost objects using JSON. For example:
        // [{ "Command": "ControlHorn"  // A UserCommand name - must match the enum exactly.
        //  , "Pressed": true          // true = button down, false = button up.
        //  }
        // ]
        // A press and release is two posts, Pressed=true then Pressed=false, as a physical button reports them.
        // The End-of-Train actions Comm Test, Disarm and Arm Two-Way have no UserCommand (only mouse buttons), so they are accepted by
        // name and run the same Command classes as the mouse (on Pressed=true only). Also used by the /api/v1 commands.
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
                    // Names that are not recognized are returned in the reply instead of being silently ignored.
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
