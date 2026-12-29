using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace DaocClient
{
    /// <summary>
    /// Finds a DAoC client folder (a folder containing camelot.exe)
    /// </summary>
    public static class GameFolderLocator
    {
        public static bool IsGameFolder(string path)
        {
            return !string.IsNullOrEmpty(path) && File.Exists(ClientFiles.Resolve(path, "camelot.exe"));
        }

        public static string Find()
        {
            return FirstGameFolder(EdenCandidates().Concat(BlackthornCandidates()).Concat(CommonCandidates()));
        }

        /// <summary>
        /// The client folder of one launcher: "eden" or "blackthorn"
        /// </summary>
        public static string Find(string client)
        {
            return client?.ToLowerInvariant() switch
            {
                "eden" => FirstGameFolder(EdenCandidates()),
                "blackthorn" or "bt" => FirstGameFolder(BlackthornCandidates()),
                _ => null
            };
        }

        private static string FirstGameFolder(IEnumerable<string> candidates)
        {
            // Launchers may mix separators (C:/Games/Blackthorn DAoC)
            return candidates.Where(path => !string.IsNullOrEmpty(path)).Select(path => Path.TrimEndingDirectorySeparator(Path.GetFullPath(path))).FirstOrDefault(IsGameFolder);
        }

        private static IEnumerable<string> EdenCandidates()
        {
            var config = LauncherConfig("eden-launcher");
            yield return ReadLauncherKey(config, "gameDir");
            if (OperatingSystem.IsWindows())
            {
                yield break;
            }

            yield return InWinePrefix(ReadLauncherKey(config, "winePrefix"));
            var protonPrefix = ReadLauncherKey(config, "protonPrefix");
            yield return InWinePrefix(protonPrefix);
            yield return protonPrefix == null ? null : InWinePrefix(Path.Combine(protonPrefix, "pfx"));
        }

        private static IEnumerable<string> BlackthornCandidates()
        {
            var config = LauncherConfig("bt-launcher");
            yield return ReadLauncherKey(config, "gamePath");
            if (!OperatingSystem.IsWindows())
            {
                yield return InWinePrefix(ReadLauncherKey(config, "uiOptions", "linuxWinePrefix"));
            }
        }

        private static IEnumerable<string> CommonCandidates()
        {
            if (!OperatingSystem.IsWindows())
            {
                yield return InWinePrefix(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".wine"));
                yield break;
            }

            yield return InProgramFiles(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86));
            yield return InProgramFiles(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles));
        }

        private static string InWinePrefix(string prefix)
        {
            return string.IsNullOrEmpty(prefix) ? null : InProgramFiles(Path.Combine(prefix, "drive_c", "Program Files (x86)"));
        }

        private static string InProgramFiles(string programFiles)
        {
            return Path.Combine(programFiles, "Electronic Arts", "Dark Age of Camelot");
        }

        private static string LauncherConfig(string launcher)
        {
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), launcher, "config.json");
        }

        private static string ReadLauncherKey(string configPath, params string[] keys)
        {
            if (!File.Exists(configPath))
            {
                return null;
            }

            try
            {
                using var stream = File.OpenRead(configPath);
                using var document = JsonDocument.Parse(stream);
                var value = document.RootElement;
                foreach (var key in keys)
                {
                    if (value.ValueKind != JsonValueKind.Object || !value.TryGetProperty(key, out value))
                    {
                        return null;
                    }
                }
                return value.ValueKind == JsonValueKind.String ? value.GetString() : null;
            }
            catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
            {
                return null;
            }
        }
    }
}
