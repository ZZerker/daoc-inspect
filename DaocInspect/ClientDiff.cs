using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.IO.Hashing;
using System.Linq;
using System.Threading.Tasks;
using DaocClient;

namespace DaocInspect
{
    /// <summary>
    /// Compares two client installs file by file, and with --entries the entries of changed archives
    /// </summary>
    internal static class ClientDiff
    {
        private const string DEFAULT_FOLDERS = "zones,frontiers,phousing,Tutorial";

        public sealed record FileDiff(string Path, string State, long? SizeA, long? SizeB, List<MpkCommands.EntryDiff> Entries, string Error);

        public static int Run(Options options)
        {
            var gameA = Client.Resolve(options.Get("a", "eden"));
            var gameB = Client.Resolve(options.Get("b", "blackthorn"));
            if (Client.PathComparer.Equals(gameA, gameB))
            {
                throw new UsageException($"--a and --b are the same folder: {gameA}");
            }
            var folders = options.Get("under", DEFAULT_FOLDERS).Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            var withEntries = options.Has("entries");

            var filesA = FilesByPath(gameA, folders);
            var filesB = FilesByPath(gameB, folders);
            var paths = new SortedSet<string>(filesA.Keys.Concat(filesB.Keys), StringComparer.OrdinalIgnoreCase);

            var results = new ConcurrentBag<FileDiff>();
            Parallel.ForEach(paths, path => results.Add(Compare(filesA.GetValueOrDefault(path), filesB.GetValueOrDefault(path), path, withEntries)));

            var all = results.OrderBy(r => r.Path, StringComparer.OrdinalIgnoreCase).ToList();
            var differences = all.Where(r => r.State != "same").ToList();
            var counts = all.GroupBy(r => r.State).ToDictionary(g => g.Key, g => g.Count());
            if (options.Json)
            {
                Output.Json(new { A = gameA, B = gameB, Folders = folders, Counts = counts, Files = differences });
                return 0;
            }

            Console.WriteLine($"A {gameA}");
            Console.WriteLine($"B {gameB}");
            foreach (var diff in differences)
            {
                Console.WriteLine($"{diff.State,-8}  {diff.Path}  {diff.SizeA?.ToString() ?? "-"} -> {diff.SizeB?.ToString() ?? "-"}{(diff.Error == null ? "" : "  " + diff.Error)}");
                foreach (var entry in diff.Entries ?? new List<MpkCommands.EntryDiff>())
                {
                    Console.WriteLine($"          {entry.State,-8}  {entry.Name}  {entry.SizeA?.ToString() ?? "-"} -> {entry.SizeB?.ToString() ?? "-"}");
                }
            }
            Console.WriteLine(string.Join(", ", counts.OrderBy(c => c.Key).Select(c => $"{c.Value} {c.Key}")) + $" (in {string.Join(", ", folders)})");
            return 0;
        }

        private static Dictionary<string, FileInfo> FilesByPath(string game, string[] folders)
        {
            var files = new Dictionary<string, FileInfo>(StringComparer.OrdinalIgnoreCase);
            foreach (var folder in folders.Select(f => ClientFiles.Resolve(game, f)).Where(Directory.Exists))
            {
                foreach (var file in Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories))
                {
                    files.TryAdd(Client.Relative(game, file), new FileInfo(file));
                }
            }
            return files;
        }

        private static FileDiff Compare(FileInfo fileA, FileInfo fileB, string path, bool withEntries)
        {
            if (fileB == null)
            {
                return new FileDiff(path, "only_a", fileA.Length, null, null, null);
            }
            if (fileA == null)
            {
                return new FileDiff(path, "only_b", null, fileB.Length, null, null);
            }
            if (fileA.Length == fileB.Length && Hash(fileA) == Hash(fileB))
            {
                return new FileDiff(path, "same", fileA.Length, fileB.Length, null, null);
            }
            if (!withEntries || !MpkCommands.IsArchive(path))
            {
                return new FileDiff(path, "changed", fileA.Length, fileB.Length, null, null);
            }

            try
            {
                var entries = MpkCommands.DiffArchives(fileA.FullName, fileB.FullName).Where(e => e.State != "same").ToList();
                return new FileDiff(path, "changed", fileA.Length, fileB.Length, entries, null);
            }
            catch (Exception ex) when (ex is InvalidDataException or IOException)
            {
                return new FileDiff(path, "changed", fileA.Length, fileB.Length, null, ex.Message);
            }
        }

        private static ulong Hash(FileInfo file)
        {
            using var stream = file.OpenRead();
            var hash = new XxHash64();
            hash.Append(stream);
            return hash.GetCurrentHashAsUInt64();
        }
    }
}
