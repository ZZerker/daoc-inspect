using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using DaocClient;
using Mpk;

namespace DaocInspect
{
    internal static class MpkCommands
    {
        public sealed record EntryRow(string Name, uint Size, uint CompressedSize, string Timestamp, string Crc);

        public sealed record FindHit(string Archive, string Entry, uint Size, long? Offset);

        public sealed record EntryDiff(string State, string Name, uint? SizeA, uint? SizeB);

        public static int Run(Options options)
        {
            var command = options.Positional(1, "mpk command: list, cat, extract, find or diff");
            return command.ToLowerInvariant() switch
            {
                "list" => List(options),
                "cat" => Cat(options),
                "extract" => Extract(options),
                "find" => Find(options),
                "diff" => Diff(options),
                _ => throw new UsageException($"Unknown mpk command \"{command}\"")
            };
        }

        private static int List(Options options)
        {
            var path = Client.ResolveFile(options.Positional(2, "archive"), options);
            using var archive = MpkArchive.Open(path);
            var rows = archive.Entries.Select(e => new EntryRow(e.Name, e.Size, e.CompressedSize, Output.Timestamp(e.Timestamp), e.Crc.ToString("X8"))).ToList();
            if (options.Json)
            {
                Output.Json(new { Archive = path, archive.Name, Entries = rows });
                return 0;
            }

            Console.WriteLine($"{path} ({archive.Name}), {rows.Count} entries");
            var width = Math.Max(4, rows.Count == 0 ? 0 : rows.Max(r => r.Name.Length));
            foreach (var row in rows)
            {
                Console.WriteLine($"{row.Name.PadRight(width)}  {row.Size,10}  {row.CompressedSize,10}  {row.Timestamp,-16}  {row.Crc}");
            }
            return 0;
        }

        private static int Cat(Options options)
        {
            var path = Client.ResolveFile(options.Positional(2, "archive"), options);
            var entryName = options.Positional(3, "entry name");
            byte[] data;
            using (var archive = MpkArchive.Open(path))
            {
                data = archive.ReadBytes(entryName);
            }

            var outFile = options.Get("out");
            if (outFile != null)
            {
                File.WriteAllBytes(outFile, data);
                Console.Error.WriteLine($"{data.Length} bytes written to {Path.GetFullPath(outFile)}");
                return 0;
            }

            var binary = Output.IsBinary(data);
            if (options.Json)
            {
                Output.Json(new { Archive = path, Entry = entryName, data.Length, Text = binary ? null : Encoding.Latin1.GetString(data), Hex = binary || options.Has("hex") ? Output.Hex(data, options.GetInt("max", 512)) : null });
                return 0;
            }
            if (binary || options.Has("hex"))
            {
                if (binary && !options.Has("hex"))
                {
                    Console.Error.WriteLine($"{entryName} is binary ({data.Length} bytes), showing a hex dump; --out <file> saves it");
                }
                Console.Write(Output.Hex(data, options.GetInt("max", 512)));
                return 0;
            }
            Console.Write(Encoding.Latin1.GetString(data));
            return 0;
        }

        private static int Extract(Options options)
        {
            var path = Client.ResolveFile(options.Positional(2, "archive"), options);
            var pattern = Client.Wildcard(options.Positional(3) ?? "*");
            var outDir = options.Get("out") ?? throw new UsageException("mpk extract needs --out <folder>");
            Directory.CreateDirectory(outDir);

            var written = new List<string>();
            using (var archive = MpkArchive.Open(path))
            {
                foreach (var entry in archive.Entries.Where(e => pattern.IsMatch(e.Name)))
                {
                    var target = Path.GetFullPath(Path.Combine(outDir, ClientFiles.FileName(entry.Name)));
                    File.WriteAllBytes(target, archive.ReadBytes(entry));
                    written.Add(target);
                }
            }

            if (options.Json)
            {
                Output.Json(new { Archive = path, Files = written });
            }
            else
            {
                written.ForEach(Console.WriteLine);
                Console.WriteLine($"{written.Count} entries extracted to {Path.GetFullPath(outDir)}");
            }
            return written.Count > 0 ? 0 : 1;
        }

        private static int Find(Options options)
        {
            var game = Client.Resolve(options);
            var namePattern = Client.Wildcard(options.Get("name") ?? "*");
            var content = options.Get("content");
            var roots = (options.Get("under") ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Select(sub => ClientFiles.Resolve(game, sub)).DefaultIfEmpty(game).ToList();

            var archives = roots.Where(Directory.Exists)
                .SelectMany(root => Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories))
                .Where(IsArchive).Distinct(Client.PathComparer).ToList();

            var hits = new ConcurrentBag<FindHit>();
            var unreadable = new ConcurrentBag<string>();
            Parallel.ForEach(archives, file =>
            {
                try
                {
                    if (new FileInfo(file).Length == 0)
                    {
                        unreadable.Add(file);
                        return;
                    }
                    using var archive = MpkArchive.Open(file);
                    foreach (var entry in archive.Entries.Where(e => namePattern.IsMatch(e.Name)))
                    {
                        long? offset = null;
                        if (content != null)
                        {
                            offset = Encoding.Latin1.GetString(archive.ReadBytes(entry)).IndexOf(content, StringComparison.OrdinalIgnoreCase);
                            if (offset < 0)
                            {
                                continue;
                            }
                        }
                        hits.Add(new FindHit(Client.Relative(game, file), entry.Name, entry.Size, offset));
                    }
                }
                catch (Exception ex) when (ex is InvalidDataException or IOException)
                {
                    unreadable.Add(file);
                }
            });

            var sorted = hits.OrderBy(h => h.Archive, StringComparer.OrdinalIgnoreCase).ThenBy(h => h.Entry, StringComparer.OrdinalIgnoreCase).ToList();
            if (options.Json)
            {
                Output.Json(new { Game = game, Archives = archives.Count, Unreadable = unreadable.Select(f => Client.Relative(game, f)).OrderBy(f => f), Hits = sorted });
                return sorted.Count > 0 ? 0 : 1;
            }

            foreach (var hit in sorted)
            {
                Console.WriteLine(hit.Offset == null ? $"{hit.Archive}  {hit.Entry}  {hit.Size}" : $"{hit.Archive}  {hit.Entry}  {hit.Size}  at {hit.Offset}");
            }
            Console.WriteLine($"{sorted.Count} hits in {sorted.Select(h => h.Archive).Distinct().Count()} archives, {archives.Count} archives searched in {game}, {unreadable.Count} unreadable or empty");
            return sorted.Count > 0 ? 0 : 1;
        }

        private static int Diff(Options options)
        {
            var first = options.Positional(2, "archive A");
            string pathA, pathB;
            if (options.Get("a") != null || options.Get("b") != null)
            {
                // One relative path, read from two clients
                pathA = ClientFiles.Resolve(Client.Resolve(options.Get("a", "eden")), first);
                pathB = ClientFiles.Resolve(Client.Resolve(options.Get("b", "blackthorn")), first);
            }
            else
            {
                pathA = Client.ResolveFile(first, options);
                pathB = Client.ResolveFile(options.Positional(3, "archive B"), options);
            }

            var diffs = DiffArchives(pathA, pathB);
            var changes = diffs.Where(d => d.State != "same").ToList();
            if (options.Json)
            {
                Output.Json(new { A = pathA, B = pathB, Same = diffs.Count - changes.Count, Changes = changes });
                return 0;
            }

            Console.WriteLine($"A {pathA}");
            Console.WriteLine($"B {pathB}");
            foreach (var diff in changes)
            {
                Console.WriteLine($"{diff.State,-8}  {diff.Name}  {diff.SizeA?.ToString() ?? "-"} -> {diff.SizeB?.ToString() ?? "-"}");
            }
            Console.WriteLine($"{changes.Count} differences, {diffs.Count - changes.Count} entries the same");
            return 0;
        }

        /// <summary>
        /// Entries only in A, only in B, changed or the same, compared by their inflated bytes
        /// </summary>
        public static List<EntryDiff> DiffArchives(string pathA, string pathB)
        {
            using var archiveA = MpkArchive.Open(pathA);
            using var archiveB = MpkArchive.Open(pathB);
            var byName = archiveB.Entries.GroupBy(e => e.Name, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
            var diffs = new List<EntryDiff>();
            foreach (var entryA in archiveA.Entries)
            {
                if (!byName.Remove(entryA.Name, out var entryB))
                {
                    diffs.Add(new EntryDiff("only_a", entryA.Name, entryA.Size, null));
                    continue;
                }
                var same = entryA.Size == entryB.Size
                           && (entryA.Crc == entryB.Crc && entryA.CompressedSize == entryB.CompressedSize
                               || archiveA.ReadBytes(entryA).AsSpan().SequenceEqual(archiveB.ReadBytes(entryB)));
                diffs.Add(new EntryDiff(same ? "same" : "changed", entryA.Name, entryA.Size, entryB.Size));
            }
            diffs.AddRange(byName.Values.Select(entryB => new EntryDiff("only_b", entryB.Name, null, entryB.Size)));
            return diffs;
        }

        public static bool IsArchive(string file)
        {
            var extension = Path.GetExtension(file);
            return extension.Equals(".mpk", StringComparison.OrdinalIgnoreCase) || extension.Equals(".npk", StringComparison.OrdinalIgnoreCase);
        }
    }
}
