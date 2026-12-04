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

// TRAIN DATA API, VERSION 1: the subscription service of the "API for train data" proposal, WebSocket text mode with JSON, at
// /api/v1/websocket (see README.md in this folder).
//
// Client to server:
//   { "type": "subscribe", "dataFormat": "json", "periodS": 0.1, "onChange": false, "fields": [ "/trains/player/cars/player speedMpS", ... ] }
//   { "type": "unsubscribe" }
//   { "type": "ping" }
// Server to client:
//   the subscribe message back, exactly as sent, as the marker between old and new data; plus "invalidFields" (indexes) when a field
//   is not a valid single-id item path + property;
//   { "type": "data", "timestamp": "<ms since 1970>", "simulationTimeS": 12345.6, "paused": false, "values": [ ... ] } every periodS,
//   the first one straight after the subscribe reply (with "onChange": true, only when a value changed since the last one sent);
//   { "type": "unsubscribe" }, { "type": "pong", "timestamp": "..." }, { "type": "error", "message": "..." }.
//
// Performance: the fields are parsed once, when the subscription is made. Each period, every distinct item path is built once and
// all of its fields are read from it, on a thread pool thread, without locks, as the other web API handlers read the simulation.
// Nothing runs on the update or render threads, and nothing runs while no client is subscribed. One message is sent at a time
// per client, and the next period starts only after it is sent, so a slow client gets fewer messages instead of a growing queue.

using EmbedIO.WebSockets;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace Orts.Viewer3D.WebServices.ApiV1
{
    public class TrainDataSubscriptionModule : WebSocketModule
    {
        /// <summary>The shortest period a subscription may ask for (20 messages a second).</summary>
        public const double MinimumPeriodS = 0.05;

        /// <summary>The period when the subscribe message gives none, as in the proposal's example.</summary>
        public const double DefaultPeriodS = 1;

        private readonly Viewer Viewer;
        private readonly ConcurrentDictionary<string, Connection> Connections = new ConcurrentDictionary<string, Connection>();

        private static readonly JsonSerializerSettings Settings = new JsonSerializerSettings { Formatting = Formatting.None };

        class Field
        {
            public string[] Path;          // null when the field is not valid
            public string PathKey;
            public string Property;
        }

        class Connection
        {
            public IWebSocketContext Context;
            public readonly SemaphoreSlim SendLock = new SemaphoreSlim(1, 1);
            public CancellationTokenSource Stop;
            public Task Loop = Task.CompletedTask;
        }

        public TrainDataSubscriptionModule(string url, Viewer viewer) : base(url, true)
        {
            Viewer = viewer;
        }

        protected override Task OnClientConnectedAsync(IWebSocketContext context)
        {
            Connections[context.Id] = new Connection { Context = context };
            return Task.CompletedTask;
        }

        protected override async Task OnClientDisconnectedAsync(IWebSocketContext context)
        {
            if (Connections.TryRemove(context.Id, out var connection))
                await StopLoop(connection);
        }

        protected override async Task OnMessageReceivedAsync(IWebSocketContext context, byte[] buffer, IWebSocketReceiveResult result)
        {
            if (!Connections.TryGetValue(context.Id, out var connection))
                return;
            JObject message;
            try
            {
                message = JObject.Parse(Encoding.GetString(buffer));
            }
            catch (JsonException error)
            {
                await Send(connection, Error("The message is not a JSON object: " + error.Message));
                return;
            }

            switch ((string)message["type"])
            {
                case "subscribe":
                    await Subscribe(connection, message);
                    break;
                case "unsubscribe":
                    await StopLoop(connection);
                    await Send(connection, JsonConvert.SerializeObject(new { type = "unsubscribe" }, Settings));
                    break;
                case "ping":
                    await Send(connection, JsonConvert.SerializeObject(new { type = "pong", timestamp = Timestamp() }, Settings));
                    break;
                default:
                    await Send(connection, Error("Unknown message type; use subscribe, unsubscribe or ping"));
                    break;
            }
        }

        async Task Subscribe(Connection connection, JObject message)
        {
            var dataFormat = (string)message["dataFormat"] ?? "json";
            if (dataFormat != "json")
            {
                await Send(connection, Error("Only dataFormat \"json\" is available"));
                return;
            }
            var periodS = DefaultPeriodS;
            var period = message["periodS"];
            if (period != null)
            {
                if (period.Type != JTokenType.Float && period.Type != JTokenType.Integer)
                {
                    await Send(connection, Error("periodS must be a number"));
                    return;
                }
                periodS = Math.Max(MinimumPeriodS, period.Value<double>());
            }
            var onChange = message["onChange"]?.Type == JTokenType.Boolean && message["onChange"].Value<bool>();
            if (!(message["fields"] is JArray fieldList))
            {
                await Send(connection, Error("fields must be an array of \"<item path> <property>\" strings"));
                return;
            }

            var fields = new List<Field>();
            var invalid = new List<int>();
            foreach (var entry in fieldList)
            {
                var text = entry.Type == JTokenType.String ? ((string)entry).Trim() : "";
                var space = text.LastIndexOf(' ');
                var path = space > 0 ? TrainDataItems.ParseItemPath(text.Substring(0, space)) : null;
                var field = new Field { Path = path, Property = space > 0 ? text.Substring(space + 1) : null };
                field.PathKey = path == null ? null : string.Join("/", path);
                if (path == null)
                    invalid.Add(fields.Count);
                fields.Add(field);
            }

            // The old data stops before the reply goes out, so no old data arrives after the marker
            await StopLoop(connection);
            var reply = (JObject)message.DeepClone();
            if (invalid.Count > 0)
                reply["invalidFields"] = new JArray(invalid);
            await Send(connection, reply.ToString(Formatting.None));

            connection.Stop = new CancellationTokenSource();
            var token = connection.Stop.Token;
            // Items whose fields need the signals and route ahead, which cost more to read, so only these items read them
            var routeAheadPaths = new HashSet<string>(fields.Where(field => field.Path != null && TrainDataCatalog.RouteAheadProperties.Contains(field.Property))
                .Select(field => field.PathKey));
            connection.Loop = Task.Run(() => RunLoop(connection, fields, routeAheadPaths, TimeSpan.FromSeconds(periodS), onChange, token));
        }

        async Task RunLoop(Connection connection, List<Field> fields, HashSet<string> routeAheadPaths, TimeSpan period, bool onChange, CancellationToken token)
        {
            string lastValues = null;
            var errorLogged = false;
            var clock = Stopwatch.StartNew();
            while (!token.IsCancellationRequested)
            {
                var started = clock.Elapsed;
                try
                {
                    var values = JsonConvert.SerializeObject(ReadValues(fields, routeAheadPaths), Settings);
                    if (!onChange || values != lastValues)
                    {
                        lastValues = values;
                        var simulator = Viewer.Simulator;
                        var data = "{\"type\":\"data\",\"timestamp\":\"" + Timestamp()
                            + "\",\"simulationTimeS\":" + simulator.ClockTime.ToString("R", CultureInfo.InvariantCulture)
                            + ",\"paused\":" + (simulator.Paused ? "true" : "false")
                            + ",\"values\":" + values + "}";
                        await Send(connection, data);
                    }
                }
                catch (Exception error) when (!(error is OperationCanceledException))
                {
                    if (!errorLogged)
                    {
                        Trace.TraceWarning("Train data subscription: {0}", error.Message);
                        errorLogged = true;
                    }
                    if (connection.Context.WebSocket.State != System.Net.WebSockets.WebSocketState.Open)
                        return;
                }
                var wait = period - (clock.Elapsed - started);
                try
                {
                    await Task.Delay(wait > TimeSpan.Zero ? wait : TimeSpan.Zero, token);
                }
                catch (OperationCanceledException)
                {
                    return;
                }
            }
        }

        /// <summary>
        /// The value of each field, in field order; null for an invalid field, an item that does not exist (now) or a property it
        /// does not have. Each item is built once, however many of its properties are asked for.
        /// </summary>
        object[] ReadValues(List<Field> fields, HashSet<string> routeAheadPaths)
        {
            var items = new Dictionary<string, Dictionary<string, object>>();
            var values = new object[fields.Count];
            for (var i = 0; i < fields.Count; i++)
            {
                var field = fields[i];
                if (field.Path == null)
                    continue;
                if (!items.TryGetValue(field.PathKey, out var item))
                    items[field.PathKey] = item = TrainDataItems.ItemAtPath(Viewer, field.Path, routeAheadPaths.Contains(field.PathKey));
                if (item != null && item.TryGetValue(field.Property, out var value))
                    values[i] = value;
            }
            return values;
        }

        async Task StopLoop(Connection connection)
        {
            var stop = connection.Stop;
            connection.Stop = null;
            if (stop == null)
                return;
            stop.Cancel();
            try
            {
                await connection.Loop;
            }
            catch (Exception)
            {
                // The loop ends on its own errors; nothing more to do
            }
            stop.Dispose();
        }

        async Task Send(Connection connection, string text)
        {
            await connection.SendLock.WaitAsync();
            try
            {
                await SendAsync(connection.Context, text);
            }
            finally
            {
                connection.SendLock.Release();
            }
        }

        static string Error(string message) => JsonConvert.SerializeObject(new { type = "error", message }, Settings);

        static string Timestamp() => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds().ToString(CultureInfo.InvariantCulture);
    }
}
