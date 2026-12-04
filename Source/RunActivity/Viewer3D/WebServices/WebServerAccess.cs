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

// WEB SERVER ACCESS CONTROL: who may change the simulation through the web server.
// Reading (GET, subscriptions) is open to any address, as before. A request that changes the simulation (POST /API/CABCONTROLS,
// POST /API/COMMANDS, the /api/v1 control and command actions) is accepted from this PC, and from another computer only when the user
// turns on Options > System > "Web server: allow control from other computers". Then the address list (empty = any) and the key
// (HTTP header X-Control-Key; empty = none) also apply. A refused request gets 403 Forbidden with a message that names the setting.

using EmbedIO;
using ORTS.Settings;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;

namespace Orts.Viewer3D.WebServices
{
    public static class WebServerAccess
    {
        /// <summary>The HTTP header that carries the shared key.</summary>
        public const string KeyHeader = "X-Control-Key";

        static HashSet<IPAddress> ThisComputer;
        static readonly object ThisComputerLock = new object();

        /// <summary>
        /// Throws 403 Forbidden when the request may not change the simulation. Call it first in every handler that does.
        /// </summary>
        public static void CheckControl(IHttpContext context, UserSettings settings)
        {
            var error = ControlRefusal(context.Request.RemoteEndPoint?.Address, context.Request.Headers[KeyHeader], settings);
            if (error != null)
                throw HttpException.Forbidden(error);
        }

        /// <summary>Null when the request may change the simulation, else the reason it may not.</summary>
        public static string ControlRefusal(IPAddress address, string key, UserSettings settings)
        {
            if (address == null)
                return "The address of the request is not known.";
            if (IsThisComputer(address))
                return null;
            if (!settings.WebServerAllowRemoteControl)
                return "Control from other computers is off. To allow it, turn on Options > System > \"Web server: allow control from other computers\" on the Open Rails PC.";
            if (!IsAllowedAddress(address, settings.WebServerAllowedAddresses))
                return $"Address {Normalize(address)} is not in Options > System > \"Allowed addresses\" on the Open Rails PC.";
            var expected = settings.WebServerControlKey ?? "";
            if (expected.Length > 0 && !SameKey(expected, key ?? ""))
                return $"The {KeyHeader} header does not match Options > System > \"Key\" on the Open Rails PC.";
            return null;
        }

        /// <summary>Loopback, or one of this PC's own addresses.</summary>
        public static bool IsThisComputer(IPAddress address)
        {
            address = Normalize(address);
            if (IPAddress.IsLoopback(address))
                return true;
            lock (ThisComputerLock)
            {
                if (ThisComputer == null)
                {
                    ThisComputer = new HashSet<IPAddress>();
                    try
                    {
                        foreach (var network in NetworkInterface.GetAllNetworkInterfaces())
                            foreach (var unicast in network.GetIPProperties().UnicastAddresses)
                                ThisComputer.Add(Normalize(unicast.Address));
                    }
                    catch (NetworkInformationException)
                    {
                        // Only loopback counts as this PC
                    }
                }
                return ThisComputer.Contains(address);
            }
        }

        /// <summary>
        /// Comma-separated IP addresses and IPv4 ranges ("192.168.1.20, 192.168.2.0/24"). An empty list allows any address.
        /// </summary>
        public static bool IsAllowedAddress(IPAddress address, string list)
        {
            var entries = (list ?? "").Split(new[] { ',', ';', ' ' }, StringSplitOptions.RemoveEmptyEntries);
            if (entries.Length == 0)
                return true;
            address = Normalize(address);
            foreach (var entry in entries)
            {
                var parts = entry.Split('/');
                if (!IPAddress.TryParse(parts[0], out var allowed))
                    continue;
                allowed = Normalize(allowed);
                if (parts.Length == 1)
                {
                    if (allowed.Equals(address))
                        return true;
                }
                else if (parts.Length == 2 && int.TryParse(parts[1], out var bits) && bits >= 0 && bits <= 32
                    && allowed.AddressFamily == AddressFamily.InterNetwork && address.AddressFamily == AddressFamily.InterNetwork)
                {
                    var mask = bits == 0 ? 0u : uint.MaxValue << (32 - bits);
                    if ((ToUInt(allowed) & mask) == (ToUInt(address) & mask))
                        return true;
                }
            }
            return false;
        }

        static IPAddress Normalize(IPAddress address) => address.IsIPv4MappedToIPv6 ? address.MapToIPv4() : address;

        static uint ToUInt(IPAddress address)
        {
            var bytes = address.GetAddressBytes();
            return (uint)bytes[0] << 24 | (uint)bytes[1] << 16 | (uint)bytes[2] << 8 | bytes[3];
        }

        /// <summary>Compares in constant time, so the time taken does not tell how much of a key was right.</summary>
        static bool SameKey(string expected, string given) =>
            CryptographicOperations.FixedTimeEquals(
                SHA256.HashData(Encoding.UTF8.GetBytes(expected)),
                SHA256.HashData(Encoding.UTF8.GetBytes(given)));
    }
}
