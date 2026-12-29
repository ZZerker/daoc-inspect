using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace DaocClient
{
    /// <summary>
    /// Where the client keeps its zones and model archives, shared by the renderer and DaocInspect
    /// </summary>
    public static class ClientLayout
    {
        private static readonly string FrontiersZones = Path.Combine("frontiers", "zones");

        private static readonly string HousingZones = Path.Combine("phousing", "zones");

        private static readonly string TutorialZones = Path.Combine("Tutorial", "zones");

        private static readonly string[] ZoneRoots = { "zones", FrontiersZones, HousingZones, TutorialZones };

        private static readonly string[] SharedNifFolders =
        {
            Path.Combine("zones", "Nifs"),
            Path.Combine("frontiers", "NIFS"),
            Path.Combine("phousing", "nifs"),
            Path.Combine("Tutorial", "zones", "nifs"),
            "pregame",
            Path.Combine("zones", "Dnifs")
        };

        /// <summary>
        /// Zone root from the region section keys only, phousing before frontiers before tutorial
        /// </summary>
        public static string ZoneRoot(Func<string, string> regionKey)
        {
            if (regionKey == null)
            {
                return "zones";
            }
            if (regionKey("phousing") == "1")
            {
                return HousingZones;
            }
            if (regionKey("frontiers") == "1")
            {
                return FrontiersZones;
            }
            if (regionKey("tutorial") == "1")
            {
                return TutorialZones;
            }
            return "zones";
        }

        /// <summary>
        /// Searches all zone roots for the folder that holds datNNN.mpk
        /// </summary>
        public static string FindZoneDirectory(string gamePath, string zoneId)
        {
            foreach (var root in ZoneRoots)
            {
                var archive = ClientFiles.Resolve(gamePath, Path.Combine(root, "zone" + zoneId, "dat" + zoneId + ".mpk"));
                if (File.Exists(archive))
                {
                    return Path.GetDirectoryName(archive);
                }
            }
            return null;
        }

        /// <summary>
        /// Folders searched for a model's .npk, in the order the renderer uses; zoneDirectory may be null
        /// </summary>
        public static List<string> NifFolders(string gamePath, string zoneDirectory)
        {
            var folders = new List<string> { ClientFiles.Resolve(gamePath, Path.Combine("Newtowns", "zones", "Nifs")) };
            if (!string.IsNullOrEmpty(zoneDirectory))
            {
                folders.Add(ClientFiles.Resolve(zoneDirectory, "nifs"));
            }
            folders.AddRange(SharedNifFolders.Select(folder => ClientFiles.Resolve(gamePath, folder)));
            return folders;
        }
    }
}
