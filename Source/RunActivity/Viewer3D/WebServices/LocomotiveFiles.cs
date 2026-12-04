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

// LOCOMOTIVEFILES: /API/LOCOMOTIVEFILES returns the player locomotive's .eng file as text, so an external control stand can read details the
// simulation does not publish (VigilanceMonitor block, brake controller, current limits). The .cvf is not returned: a cab view can leave
// controls out, so it is no source of locomotive specifics, and what it does carry, such as the load meter range, Open Rails already copies into the
// locomotive and /API/LOCOMOTIVESTATUS sends). It takes no file name from the caller: it can only return the file of the locomotive being driven.
// Ask it when /API/LOCOMOTIVESTATUS Locomotive.File changes, not every cycle.

using Orts.Simulation.RollingStocks;
using System;
using System.IO;

namespace Orts.Viewer3D.WebServices
{
    /// <summary>
    /// Contains the files of the player locomotive.
    /// </summary>
    public struct LocomotiveFiles
    {
        /// <summary>The .eng file.</summary>
        public LocomotiveFile Eng;
    }

    public struct LocomotiveFile
    {
        /// <summary>Full path of the file.</summary>
        public string Path;
        /// <summary>The whole file as text (MSTS files are usually UTF-16; the byte order mark is honored).</summary>
        public string Text;
        /// <summary>Why Text is missing, when the file could not be read.</summary>
        public string Error;
    }

    public static class LocomotiveFilesExtensions
    {
        /// <summary>
        /// Get the files of the player locomotive.
        /// </summary>
        /// <param name="viewer">The Viewer3D instance.</param>
        public static LocomotiveFiles GetWebLocomotiveFiles(this Viewer viewer)
        {
            var files = new LocomotiveFiles();
            var locomotive = viewer.PlayerLocomotive as MSTSLocomotive;
            if (locomotive == null || string.IsNullOrEmpty(locomotive.WagFilePath))
                return files;
            files.Eng = ReadFile(locomotive.WagFilePath);
            return files;
        }

        static LocomotiveFile ReadFile(string path)
        {
            try
            {
                return new LocomotiveFile { Path = path, Text = File.ReadAllText(path) };
            }
            catch (Exception error)
            {
                return new LocomotiveFile { Path = path, Error = error.Message };
            }
        }
    }
}
