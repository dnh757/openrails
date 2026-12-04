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

// TRAIN DATA API, VERSION 1: the REST URLs of the "API for train data" proposal, all under /api/v1 (see README.md in this folder).
//   Collection (GET): an array of { id, name }.
//   Item (GET): an array of full objects, in the order of the ids in the URL.
//   Action (POST): an array of changes, in the order of the ids in the URL; the reply is an array of { id, ok, error }.
// An id that matches nothing gives 404 with a message; a bad action body gives 400.

using EmbedIO;
using EmbedIO.Routing;
using EmbedIO.WebApi;
using Newtonsoft.Json.Linq;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace Orts.Viewer3D.WebServices.ApiV1
{
    /// <summary>
    /// The reply for one changed item of an action.
    /// </summary>
    public class TrainDataActionResult
    {
        public string id;
        public bool ok;
        public string error;
    }

    internal class TrainDataApiController : WebApiController
    {
        private readonly Viewer Viewer;

        public TrainDataApiController(Viewer viewer)
        {
            Viewer = viewer;
        }

        /// <summary>Runs a request, turning an id that matches nothing into 404.</summary>
        static T NotFoundOnError<T>(Func<T> request)
        {
            try
            {
                return request();
            }
            catch (TrainDataApiException error)
            {
                throw HttpException.NotFound(error.Message);
            }
        }

        #region /api/v1/players

        [Route(HttpVerbs.Get, "/players")]
        public List<Dictionary<string, object>> Players() =>
            new List<Dictionary<string, object>> { TrainDataItems.Summary(TrainDataItems.LocalPlayerId, "Local player") };

        [Route(HttpVerbs.Get, "/players/{ids}")]
        public List<Dictionary<string, object>> PlayerItems(string ids) => NotFoundOnError(() =>
            TrainDataItems.Select(new List<string> { TrainDataItems.LocalPlayerId }, id => id, ids, TrainDataItems.LocalPlayerId, "player")
                .Select(id => TrainDataItems.PlayerItem(Viewer)).ToList());

        #endregion

        #region /api/v1/trains

        [Route(HttpVerbs.Get, "/trains")]
        public List<Dictionary<string, object>> Trains() =>
            TrainDataItems.Trains(Viewer).Select(train => TrainDataItems.Summary(TrainDataItems.TrainId(train),
                string.IsNullOrEmpty(train.Name) ? $"Train {train.Number}" : train.Name)).ToList();

        [Route(HttpVerbs.Get, "/trains/{ids}")]
        public List<Dictionary<string, object>> TrainItems(string ids) => NotFoundOnError(() =>
            TrainDataItems.Select(TrainDataItems.Trains(Viewer), TrainDataItems.TrainId, ids, Viewer.PlayerTrain, "train")
                .Select(train => TrainDataItems.TrainItem(Viewer, train)).ToList());

        #endregion

        #region /api/v1/trains/{id}/cars

        [Route(HttpVerbs.Get, "/trains/{trainId}/cars")]
        public List<Dictionary<string, object>> Cars(string trainId) => NotFoundOnError(() =>
            TrainDataItems.Cars(TrainDataItems.FindTrain(Viewer, trainId)).Select(car => TrainDataItems.Summary(TrainDataItems.CarId(car),
                car is Orts.Simulation.RollingStocks.MSTSLocomotive loco && !string.IsNullOrEmpty(loco.LocomotiveName)
                    ? loco.LocomotiveName : System.IO.Path.GetFileNameWithoutExtension(car.WagFilePath ?? ""))).ToList());

        [Route(HttpVerbs.Get, "/trains/{trainId}/cars/{ids}")]
        public List<Dictionary<string, object>> CarItems(string trainId, string ids) => NotFoundOnError(() =>
        {
            var train = TrainDataItems.FindTrain(Viewer, trainId);
            return TrainDataItems.Select(TrainDataItems.Cars(train), TrainDataItems.CarId, ids, Viewer.PlayerLocomotive, "car")
                .Select(car => TrainDataItems.CarItem(Viewer, car)).ToList();
        });

        #endregion

        #region /api/v1/trains/{id}/cars/{id}/cabs

        [Route(HttpVerbs.Get, "/trains/{trainId}/cars/{carId}/cabs")]
        public List<Dictionary<string, object>> Cabs(string trainId, string carId) => NotFoundOnError(() =>
        {
            var car = TrainDataItems.FindCar(Viewer, TrainDataItems.FindTrain(Viewer, trainId), carId);
            return TrainDataItems.Cabs(car).Select(cab => TrainDataItems.Summary(cab.Id, cab.Name)).ToList();
        });

        [Route(HttpVerbs.Get, "/trains/{trainId}/cars/{carId}/cabs/{ids}")]
        public List<Dictionary<string, object>> CabItems(string trainId, string carId, string ids) => NotFoundOnError(() =>
        {
            var car = TrainDataItems.FindCar(Viewer, TrainDataItems.FindTrain(Viewer, trainId), carId);
            var cabs = TrainDataItems.Cabs(car);
            return TrainDataItems.Select(cabs, cab => cab.Id, ids, TrainDataItems.PlayerCab(Viewer, cabs), "cab")
                .Select(cab => TrainDataItems.CabItem(Viewer, cab)).ToList();
        });

        #endregion

        #region /api/v1/trains/{id}/cars/{id}/cabs/{id}/controls

        TrainDataCab FindCab(string trainId, string carId, string cabId) =>
            TrainDataItems.FindCab(Viewer, TrainDataItems.FindCar(Viewer, TrainDataItems.FindTrain(Viewer, trainId), carId), cabId);

        static List<TrainDataControl> SelectControls(TrainDataCab cab, string ids) =>
            TrainDataItems.Select(TrainDataItems.Controls(cab), control => control.Id, ids, null, "control");

        [Route(HttpVerbs.Get, "/trains/{trainId}/cars/{carId}/cabs/{cabId}/controls")]
        public List<Dictionary<string, object>> Controls(string trainId, string carId, string cabId) => NotFoundOnError(() =>
            TrainDataItems.Controls(FindCab(trainId, carId, cabId)).Select(control => TrainDataItems.Summary(control.Id, control.Name)).ToList());

        [Route(HttpVerbs.Get, "/trains/{trainId}/cars/{carId}/cabs/{cabId}/controls/{ids}")]
        public List<Dictionary<string, object>> ControlItems(string trainId, string carId, string cabId, string ids) => NotFoundOnError(() =>
        {
            var cab = FindCab(trainId, carId, cabId);
            return SelectControls(cab, ids).Select(control => TrainDataItems.ControlItem(Viewer, cab, control)).ToList();
        });

        /// <summary>
        /// Body: an array with one object per id in the URL, each { "value": number }. For example POST
        /// /api/v1/trains/player/cars/player/cabs/player/controls/throttle,train-brake with [{ "value": 0.5 }, { "value": 0 }].
        /// </summary>
        [Route(HttpVerbs.Post, "/trains/{trainId}/cars/{carId}/cabs/{cabId}/controls/{ids}")]
        public async Task<List<TrainDataActionResult>> ControlActions(string trainId, string carId, string cabId, string ids)
        {
            WebServerAccess.CheckControl(HttpContext, Viewer.Settings);
            var body = await ReadActions();
            var (cab, controls) = NotFoundOnError(() => { var found = FindCab(trainId, carId, cabId); return (found, SelectControls(found, ids)); });
            CheckCount(body, controls.Count);
            var results = new List<TrainDataActionResult>();
            for (var i = 0; i < controls.Count; i++)
            {
                var result = new TrainDataActionResult { id = controls[i].Id };
                try
                {
                    var value = body[i]?["value"];
                    if (value == null || (value.Type != JTokenType.Float && value.Type != JTokenType.Integer))
                        throw new TrainDataApiException("Needs \"value\": number");
                    TrainDataItems.ApplyControlAction(Viewer, cab, controls[i], value.Value<float>());
                    result.ok = true;
                }
                catch (TrainDataApiException error)
                {
                    result.error = error.Message;
                }
                results.Add(result);
            }
            return results;
        }

        #endregion

        #region /api/v1/commands

        [Route(HttpVerbs.Get, "/commands")]
        public List<Dictionary<string, object>> Commands() =>
            TrainDataItems.AllCommands.Select(id => TrainDataItems.CommandItem(id)).Select(item => TrainDataItems.Summary((string)item["id"], (string)item["name"])).ToList();

        [Route(HttpVerbs.Get, "/commands/{ids}")]
        public List<Dictionary<string, object>> CommandItems(string ids) => NotFoundOnError(() =>
            TrainDataItems.Select(TrainDataItems.AllCommands, id => id, ids, null, "command").Select(TrainDataItems.CommandItem).ToList());

        /// <summary>
        /// Body: an array with one object per id in the URL, each { "pressed": true|false } (hold or let go, like a key) or
        /// { "pulse": true } (press and let go). For example POST /api/v1/commands/ControlHorn with [{ "pressed": true }].
        /// </summary>
        [Route(HttpVerbs.Post, "/commands/{ids}")]
        public async Task<List<TrainDataActionResult>> CommandActions(string ids)
        {
            WebServerAccess.CheckControl(HttpContext, Viewer.Settings);
            var body = await ReadActions();
            var commands = NotFoundOnError(() => TrainDataItems.Select(TrainDataItems.AllCommands, id => id, ids, null, "command"));
            CheckCount(body, commands.Count);
            var results = new List<TrainDataActionResult>();
            for (var i = 0; i < commands.Count; i++)
            {
                var result = new TrainDataActionResult { id = commands[i] };
                try
                {
                    var pressed = body[i]?["pressed"];
                    var pulse = body[i]?["pulse"];
                    if (pressed != null && pressed.Type != JTokenType.Boolean || pulse != null && pulse.Type != JTokenType.Boolean)
                        throw new TrainDataApiException("\"pressed\" and \"pulse\" must be true or false");
                    TrainDataItems.ApplyCommandAction(Viewer, commands[i], pressed?.Value<bool>(), pulse?.Value<bool>() == true);
                    result.ok = true;
                }
                catch (TrainDataApiException error)
                {
                    result.error = error.Message;
                }
                results.Add(result);
            }
            return results;
        }

        #endregion

        async Task<List<JObject>> ReadActions()
        {
            try
            {
                var body = await HttpContext.GetRequestDataAsync<List<JObject>>(WebServer.DeserializationCallback<List<JObject>>);
                return body ?? throw HttpException.BadRequest("The body must be a JSON array of objects");
            }
            catch (Newtonsoft.Json.JsonException error)
            {
                throw HttpException.BadRequest("The body must be a JSON array of objects: " + error.Message);
            }
        }

        static void CheckCount(List<JObject> body, int count)
        {
            if (body.Count != count)
                throw HttpException.BadRequest($"The body has {body.Count} objects for {count} ids in the URL");
        }
    }
}
