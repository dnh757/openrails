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
//
// ===========================================================================================
//      External control: generic UserCommand injection over the web API.
//
//      /API/CABCONTROLS is limited to the small set of CabViewControlTypes that
//      MSTSLocomotiveViewer.HandleUserInput() knows how to act on directly, plus
//      whatever controls happen to be rendered from the current locomotive's CabView
//      (.cvf) file. That leaves out most of the ~150 UserCommand actions (horn,
//      sanders, pantograph, DPU commands, etc.) for locomotives whose cab views don't
//      define a matching discrete control.
//
//      UserInput.WebDeviceState (an ExternalDeviceState) already has a general-purpose
//      Commands dictionary and IsPressed/IsReleased/IsDown API - the same mechanism
//      RailDriver hardware buttons use - but nothing populated it and UserInput's own
//      dispatch methods never consulted it. This file adds the missing web-facing
//      read/write surface; UserInput.cs was changed separately to consult it.
// ===========================================================================================

using ORTS.Common.Input;
using System.Collections.Generic;

namespace Orts.Viewer3D.WebServices
{
    /// <summary>
    /// Contains the current pressed/released state of a single UserCommand as seen
    /// by the web-injected external device.
    /// </summary>
    public struct CommandValue
    {
        public string Command;
        public bool IsDown;
    }

    /// <summary>
    /// Contains a posted pressed/released state for a single UserCommand.
    /// </summary>
    public struct CommandValuePost
    {
        public string Command;
        public bool Pressed;
    }

    /// <summary>
    /// Result of a POST to /API/COMMANDS. Command names that did not match a
    /// UserCommand enum member exactly are reported here rather than silently
    /// dropped, so a typo in a caller's request is visible in the response.
    /// </summary>
    public struct CommandsPostResult
    {
        public string[] Unrecognized;
    }

    public static class ExternalDeviceStateExtensions
    {
        /// <summary>
        /// Get the current state of every UserCommand that has been driven at least
        /// once through the web API (i.e. is registered in WebDeviceState.Commands).
        /// </summary>
        public static IList<CommandValue> GetWebCommandValueList(this ExternalDeviceState state)
        {
            var commandValueList = new List<CommandValue>();
            foreach (var command in state.RegisteredCommands())
            {
                commandValueList.Add(new CommandValue
                    { Command = command.ToString()
                    , IsDown = state.IsDown(command)
                    });
            }
            return commandValueList;
        }
    }
}
