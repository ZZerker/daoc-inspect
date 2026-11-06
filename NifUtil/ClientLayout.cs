using System.Collections.Generic;
using System.IO;

namespace NifUtil
{
    /// <summary>
    /// Where the client keeps its model archives, shared by the renderer and DaocInspect
    /// </summary>
    public static class ClientLayout
    {
        private static readonly string[] ZoneRoots = { "zones", "frontiers\\zones", "phousing\\zones", "Tutorial\\zones" };

        /// <summary>
        /// Searches all zone roots for the folder that holds datNNN.mpk
        /// </summary>
        public static string FindZoneDirectory(string gamePath, string zoneId)
        {
            foreach (var root in ZoneRoots)
            {
                var directory = Path.Combine(gamePath, root, "zone" + zoneId);
                if (File.Exists(Path.Combine(directory, "dat" + zoneId + ".mpk")))
                {
                    return directory;
                }
            }
            return null;
        }

        /// <summary>
        /// Folders searched for a model's .npk, in the order the renderer uses; zoneDirectory may be null
        /// </summary>
        public static List<string> NifFolders(string gamePath, string zoneDirectory)
        {
            var folders = new List<string> { Path.Combine(gamePath, "Newtowns\\zones\\Nifs") };
            if (!string.IsNullOrEmpty(zoneDirectory))
            {
                folders.Add(Path.Combine(zoneDirectory, "nifs"));
            }
            folders.AddRange(new[]
                             {
                                 Path.Combine(gamePath, "zones\\Nifs"),
                                 Path.Combine(gamePath, "frontiers\\NIFS"),
                                 Path.Combine(gamePath, "phousing\\nifs"),
                                 Path.Combine(gamePath, "Tutorial\\zones\\nifs"),
                                 Path.Combine(gamePath, "pregame"),
                                 Path.Combine(gamePath, "zones\\Dnifs")
                             });
            return folders;
        }
    }
}
