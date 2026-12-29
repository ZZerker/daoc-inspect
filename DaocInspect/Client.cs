using System;
using System.IO;
using System.Text.Json;
using System.Text.RegularExpressions;
using DaocClient;

namespace DaocInspect
{
    /// <summary>
    /// Game folder and path resolution shared by the commands
    /// </summary>
    internal static class Client
    {
        private static readonly string SettingsPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MapCreator", "settings.json");

        public static readonly StringComparer PathComparer = OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

        /// <summary>
        /// --game (a folder, or eden / blackthorn), else --client, else DAOC_GAME, else the MapCreator setting, else the first launcher found
        /// </summary>
        public static string Resolve(Options options)
        {
            return Resolve(options.Get("game") ?? options.Get("client") ?? Environment.GetEnvironmentVariable("DAOC_GAME"));
        }

        public static string Resolve(string folderOrClient)
        {
            if (!string.IsNullOrEmpty(folderOrClient))
            {
                if (GameFolderLocator.IsGameFolder(folderOrClient))
                {
                    return Path.TrimEndingDirectorySeparator(Path.GetFullPath(folderOrClient));
                }
                return GameFolderLocator.Find(folderOrClient)
                       ?? throw new UsageException($"\"{folderOrClient}\" is neither a game folder (with camelot.exe) nor eden or blackthorn with a launcher config");
            }

            var configured = ReadSettingsGamePath();
            if (GameFolderLocator.IsGameFolder(configured))
            {
                return Path.TrimEndingDirectorySeparator(Path.GetFullPath(configured));
            }
            return GameFolderLocator.Find() ?? throw new UsageException("No game folder found, pass --game <folder> or --client eden|blackthorn");
        }

        /// <summary>
        /// An existing file as given, else relative to the game folder (zones\zone244\dat244.mpk)
        /// </summary>
        public static string ResolveFile(string path, Options options)
        {
            if (File.Exists(path))
            {
                return Path.GetFullPath(path);
            }
            if (!Path.IsPathRooted(path))
            {
                var inGame = ClientFiles.Resolve(Resolve(options), path);
                if (File.Exists(inGame))
                {
                    return inGame;
                }
            }
            throw new FileNotFoundException($"{path} not found (as given or in the game folder)");
        }

        public static string Relative(string root, string path)
        {
            return path.StartsWith(root, StringComparison.OrdinalIgnoreCase) ? path.Substring(root.Length).TrimStart('\\', '/') : path;
        }

        public static Regex Wildcard(string pattern)
        {
            var expression = "^" + Regex.Escape(pattern).Replace("\\*", ".*").Replace("\\?", ".") + "$";
            return new Regex(expression, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        }

        /// <summary>
        /// Zone id as the client names its folders: 249, zone249 and 0249 all become 249, 9 becomes 009
        /// </summary>
        public static string ZoneId(string zone)
        {
            var digits = Regex.Match(zone ?? "", @"\d+").Value;
            if (digits.Length == 0)
            {
                throw new UsageException($"--zone needs a zone number, not \"{zone}\"");
            }
            return int.Parse(digits).ToString("D3");
        }

        private static string ReadSettingsGamePath()
        {
            if (!File.Exists(SettingsPath))
            {
                return null;
            }
            try
            {
                using var stream = File.OpenRead(SettingsPath);
                using var document = JsonDocument.Parse(stream);
                return document.RootElement.TryGetProperty("gamePath", out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
            }
            catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
            {
                return null;
            }
        }
    }
}
