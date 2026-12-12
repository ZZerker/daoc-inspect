using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Mpk;

namespace DaocInspect
{
    /// <summary>
    /// Rows of a gamedata table inside an archive; those tables start with a group row and a names row
    /// </summary>
    internal static class CsvCommand
    {
        public static int Run(Options options)
        {
            var path = Client.ResolveFile(options.Positional(1, "archive"), options);
            var entryName = options.Positional(2, "entry name");
            byte[] data;
            using (var archive = MpkArchive.Open(path))
            {
                data = archive.ReadBytes(entryName);
            }

            var lines = Encoding.Latin1.GetString(data).Split('\n').Select(l => l.TrimEnd('\r')).ToList();
            while (lines.Count > 0 && lines[^1].Length == 0)
            {
                lines.RemoveAt(lines.Count - 1);
            }
            if (lines.Count < 2)
            {
                throw new InvalidDataException($"{entryName} has fewer lines than the two header rows the gamedata tables have");
            }

            var column = options.GetInt("col", -1);
            var where = options.Get("where");
            var limit = options.GetInt("limit", 50);
            var outFile = options.Get("out");
            var rows = lines.Skip(2).Where(r => where == null || r.Contains(where, StringComparison.OrdinalIgnoreCase)).ToList();
            var total = lines.Count - 2;
            var shown = rows.Take(limit).Select(r => Pick(r, column)).ToList();

            if (options.Json)
            {
                var payload = new { Archive = path, Entry = entryName, Group = Pick(lines[0], column), Names = Pick(lines[1], column), Total = total, Matched = rows.Count, Shown = shown };
                if (outFile != null)
                {
                    File.WriteAllText(outFile, Output.Serialize(payload));
                    Console.Error.WriteLine($"wrote {shown.Count} rows to {Path.GetFullPath(outFile)}");
                }
                else
                {
                    Output.Json(payload);
                }
                return rows.Count > 0 ? 0 : 1;
            }

            var outLines = new List<string>
            {
                $"{path} > {entryName}",
                "group  " + Pick(lines[0], column),
                "names  " + Pick(lines[1], column)
            };
            outLines.AddRange(shown);
            outLines.Add($"{total:N0} data rows"
                         + (rows.Count == total ? string.Empty : $", {rows.Count:N0} matching \"{where}\"")
                         + (shown.Count < rows.Count ? $", showing the first {limit} (--limit)" : string.Empty));

            if (outFile != null)
            {
                File.WriteAllLines(outFile, outLines);
                Console.Error.WriteLine($"wrote {shown.Count} rows to {Path.GetFullPath(outFile)}");
            }
            else
            {
                outLines.ForEach(Console.WriteLine);
            }
            return rows.Count > 0 ? 0 : 1;
        }

        /// <summary>
        /// The whole row, or its first column plus one more
        /// </summary>
        private static string Pick(string row, int column)
        {
            if (column < 0)
            {
                return row;
            }
            var fields = row.Split(',');
            if (column == 0)
            {
                return fields[0];
            }
            return fields.Length > column ? fields[0] + ", " + fields[column] : fields[0] + $" (no column {column})";
        }
    }
}
