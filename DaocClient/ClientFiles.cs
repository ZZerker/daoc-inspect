using System;
using System.IO;
using System.Linq;

namespace DaocClient
{
    /// <summary>
    /// Finds files and folders the way Windows does, on every system: both slashes, any case
    /// </summary>
    public static class ClientFiles
    {
        private static readonly char[] Slashes = { '\\', '/' };

        /// <summary>
        /// Full path below root; a path that does not exist comes back combined as given
        /// </summary>
        public static string Resolve(string root, string relative)
        {
            return OperatingSystem.IsWindows() ? Path.Combine(root, relative) : ResolveIgnoringCase(root, relative);
        }

        /// <summary>
        /// The last part of a path from the game files, which use backslashes
        /// </summary>
        public static string FileName(string path)
        {
            return path.Substring(path.LastIndexOfAny(Slashes) + 1);
        }

        internal static string ResolveIgnoringCase(string root, string relative)
        {
            var parts = relative.Split(Slashes, StringSplitOptions.RemoveEmptyEntries);
            return Find(root, parts, 0) ?? Path.Combine(parts.Prepend(root).ToArray());
        }

        // Installs copied on Linux can hold "Nifs" next to "nifs", so every spelling is followed to the end
        private static string Find(string directory, string[] parts, int index)
        {
            if (index == parts.Length)
            {
                return directory;
            }

            var exact = Path.Combine(directory, parts[index]);
            var isLast = index == parts.Length - 1;
            if (Exists(exact, isLast) && Find(exact, parts, index + 1) is { } found)
            {
                return found;
            }
            if (!Directory.Exists(directory))
            {
                return null;
            }

            return Directory.EnumerateFileSystemEntries(directory)
                .Where(entry => string.Equals(Path.GetFileName(entry), parts[index], StringComparison.OrdinalIgnoreCase) && Exists(entry, isLast))
                .OrderBy(entry => entry, StringComparer.Ordinal)
                .Select(entry => Find(entry, parts, index + 1))
                .FirstOrDefault(match => match != null);
        }

        private static bool Exists(string path, bool mayBeFile)
        {
            return Directory.Exists(path) || (mayBeFile && File.Exists(path));
        }
    }
}
