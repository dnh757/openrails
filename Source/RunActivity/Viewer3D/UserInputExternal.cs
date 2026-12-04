// COPYRIGHT 2022 by the Open Rails project.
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

using System;
using System.Collections.Generic;
using Orts.Formats.Msts;
using Orts.Simulation.RollingStocks;
using ORTS.Common;
using ORTS.Common.Input;

namespace Orts.Viewer3D
{
    /// <summary>
    /// Processed external device data sent to UserInput class
    /// </summary>
    public class ExternalDeviceState
    {
        public Dictionary<(CabViewControlType,int), ExternalDeviceCabControl> CabControls;
        public Dictionary<UserCommand, List<ExternalDeviceButton>> Commands;
        // THREAD SAFETY 20261019: Commands is changed by the web server's POST thread (SetCommandState -> RegisterCommand adds a key the first time a command is used) while the updater thread reads it
        // every frame (IsPressed / IsReleased / IsDown / Handled). A plain Dictionary read during an insert or resize can throw inside FindValue - Bill's log: NullReferenceException at
        // Dictionary.FindValue <- ExternalDeviceState.IsPressed <- Viewer.HandleUserInput, which ended the ORTS session twice. Every access to Commands below now takes this lock.
        readonly object commandsLock = new object();
        public ExternalDeviceState()
        {
            Commands = new Dictionary<UserCommand, List<ExternalDeviceButton>>();
            CabControls = new Dictionary<(CabViewControlType,int), ExternalDeviceCabControl>();
        }

        public virtual void Handled()
        {
            lock (commandsLock)
            {
                foreach (var buttonList in Commands.Values)
                {
                    foreach (var button in buttonList)
                    {
                        button.Changed = false;
                    }
                }
            }
            // EXTERNAL-DEVICE FIX 20260921: this used to also clear every CabControls entry's
            // Changed flag here, via its own independent, freshly-re-read pass over
            // CabControls.Values. That re-read raced with WebServer.SetCabControls()'s
            // copy-on-write dictionary swap for a brand-new control type (a swap that can land
            // in this same Update() tick, after MSTSLocomotiveViewer.HandleUserInput() already
            // captured the OLD dictionary reference and so hasn't seen the new entry yet) - if the
            // POST thread finished writing Value/Changed=true on the new control before this
            // method ran, this loop cleared it right back to false having never been seen by
            // HandleUserInput() at all, permanently dropping that control's very first command
            // (confirmed against a control stand's log: Throttle's very first move of the session, Idle ->
            // Notch 1, was silently dropped this way; every later move worked because the
            // dictionary entry already existed by then). Clearing CabControls' Changed flag is now
            // done inline in MSTSLocomotiveViewer.HandleUserInput() instead, immediately after each
            // entry is read, so the same object reference that was just consumed is the only thing
            // that ever clears it - nothing else can intervene in between. Buttons/Commands are
            // unaffected by this change and keep being cleared here as before.
        }
        readonly object cabControlsLock = new object();

        /// <summary>
        /// External control: sets the absolute value of a cab control (THROTTLE, TRAIN_BRAKE, DIRECTION and the like) from an
        /// external source such as the web server. The value is always applied: Changed is forced even when the value equals the
        /// last one posted, because another path (keyboard, commands) may have moved the real control since. A control type seen
        /// for the first time is added with a copy-on-write swap of the dictionary, so the update thread never reads a dictionary
        /// that is being changed. The lock keeps two web requests from swapping at the same time and losing an entry.
        /// </summary>
        public void SetCabControl(CabViewControlType type, int index, float value)
        {
            lock (cabControlsLock)
            {
                var key = (type, index);
                if (!CabControls.TryGetValue(key, out var state))
                {
                    state = new ExternalDeviceCabControl();
                    var controls = new Dictionary<(CabViewControlType, int), ExternalDeviceCabControl>(CabControls);
                    controls[key] = state;
                    CabControls = controls;
                }
                state.Value = value;
                state.Changed = true;
            }
        }

        public void RegisterCommand(UserCommand command, ExternalDeviceButton button)
        {
            lock (commandsLock)
            {
                if (!Commands.ContainsKey(command)) Commands[command] = new List<ExternalDeviceButton>();
                Commands[command].Add(button);
            }
        }

        /// <summary>
        /// A copy of the commands that have been registered so far, safe to enumerate on another thread (used by the /API/COMMANDS GET).
        /// </summary>
        public List<UserCommand> RegisteredCommands()
        {
            lock (commandsLock)
            {
                return new List<UserCommand>(Commands.Keys);
            }
        }

        /// <summary>
        /// External control: sets the pressed/released state of an arbitrary UserCommand
        /// coming from an external source that has no fixed underlying button or key
        /// (e.g. the /API/COMMANDS web endpoint), lazily registering an
        /// ExternalDeviceButton for that command the first time it is used. This works
        /// for any of the ~150 UserCommand values regardless of whether the current
        /// locomotive's CabView (.cvf) file defines a corresponding control - unlike
        /// CabControls, which are only actionable when a matching control is rendered.
        /// </summary>
        public void SetCommandState(UserCommand command, bool isDown)
        {
            lock (commandsLock)
            {
                if (!Commands.TryGetValue(command, out var buttons) || buttons.Count == 0)
                {
                    var button = new ExternalDeviceButton();
                    RegisterCommand(command, button);
                    button.IsDown = isDown;
                }
                else
                {
                    // Only one external (non-hardware) caller is expected to drive a given
                    // command through this path, so the first registered button is reused.
                    buttons[0].IsDown = isDown;
                }
            }
        }

        public bool IsPressed(UserCommand command)
		{
            lock (commandsLock)
            {
                if (Commands.TryGetValue(command, out var buttons))
                {
                    foreach (var button in buttons)
                    {
                        if (button.IsPressed) return true;
                    }
                }
            }
            return false;
		}

		public bool IsReleased(UserCommand command)
		{
            lock (commandsLock)
            {
                if (Commands.TryGetValue(command, out var buttons))
                {
                    foreach (var button in buttons)
                    {
                        if (button.IsReleased) return true;
                    }
                }
            }
            return false;
		}

		public bool IsDown(UserCommand command)
		{
            lock (commandsLock)
            {
                if (Commands.TryGetValue(command, out var buttons))
                {
                    foreach (var button in buttons)
                    {
                        if (button.IsDown) return true;
                    }
                }
            }
            return false;
		}
    }
    public class ExternalDeviceButton
    {
        bool isDown;
        public bool IsDown
        {
            get
            {
                return isDown;
            }
            set
            {
                if (isDown != value)
                {
                    isDown = value;
                    Changed = true;
                }
            }
        }
        public bool IsPressed { get { return IsDown && Changed; } }
        public bool IsReleased { get { return !IsDown && Changed; } }
        public bool Changed;
    }
    public class ExternalDeviceCabControl
    {
        // FIX 20260920: default float value is 0.0, same as a legitimate real value (e.g. Release
        // on TRAIN_BRAKE, or Neutral on DIRECTION). Value's setter below only flips Changed when the
        // incoming value differs from the current one, so the very first POST of exactly 0.0 for a
        // freshly-created control looked like "no change" and was silently dropped - HandleUserInput()
        // in MSTSLocomotiveViewer never saw Changed=true and never applied it. float.NaN can never
        // equal any real value (by IEEE 754 definition, not even itself), so seeding the backing field
        // with it guarantees the first real POST for any control - 0.0 included - is always detected
        // as a change. This is a generic fix at the external-device-input layer, independent of
        // locomotive/CabView content.
        float value = float.NaN;
        public bool Changed;
        public float Value
        {
            get
            {
                return value;
            }
            set
            {
                if (this.value != value)
                {
                    this.value = value;
                    Changed = true;
                }
            }
        }
    }
}