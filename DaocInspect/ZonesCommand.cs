using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Mpk;
using NifUtil;

namespace DaocInspect
{
    /// <summary>
    /// The way from a zone name to its id: one row per [zoneNNN] section of zones.dat
    /// </summary>
    internal static class ZonesCommand
    {
        public sealed record ZoneRow(int Id, string Name, string Region, string Type, string Frontiers, string OffsetX, string OffsetY, string Folder);

        public sealed record RegionRow(int Id, List<KeyValuePair<string, string>> Keys);

        public static int Run(Options options)
        {
            var game = Client.Resolve(options);
            var sections = ReadZones(game);
            var rows = CollectZones(sections, game, options);
            var regions = CollectRegions(sections, options);
            return Write(options, rows, regions);
        }

        private static List<ZoneKeysCommand.Section> ReadZones(string game)
        {
            var archive = Path.Combine(game, "zones", "zones.mpk");
            if (!File.Exists(archive))
            {
                throw new FileNotFoundException($"{archive} not found");
            }

            byte[] data;
            using (var opened = MpkArchive.Open(archive))
            {
                data = opened.ReadBytes("zones.dat");
            }
            return ZoneKeysCommand.Parse(data);
        }

        private static List<ZoneRow> CollectZones(List<ZoneKeysCommand.Section> sections, string game, Options options)
        {
            var find = options.Get("find");
            var region = options.GetInt("region", -1);
            var regionSections = sections
                .Where(s => s.Name.StartsWith("region", StringComparison.OrdinalIgnoreCase))
                .GroupBy(s => s.Name.ToLowerInvariant())
                .ToDictionary(g => g.Key, g => g.First());
            var rows = new List<ZoneRow>();
            foreach (var section in sections)
            {
                if (!TryZoneId(section.Name, out var id, out var idText))
                {
                    continue;
                }
                var row = new ZoneRow(
                    id,
                    Value(section, "name"),
                    Value(section, "region"),
                    Value(section, "type"),
                    Value(section, "frontiers"),
                    Value(section, "region_offset_x"),
                    Value(section, "region_offset_y"),
                    Folder(game, idText, RegionSection(regionSections, Value(section, "region"))));
                if (region >= 0 && !row.Region.Equals(region.ToString()))
                {
                    continue;
                }
                if (find != null && !Matches(find, row))
                {
                    continue;
                }
                rows.Add(row);
            }
            return rows;
        }

        /// <summary>
        /// "zone000" gives id 0 and the padded "000" the client uses in folder names
        /// </summary>
        private static bool TryZoneId(string name, out int id, out string idText)
        {
            id = 0;
            idText = null;
            if (!name.StartsWith("zone", StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }
            var digits = name["zone".Length..];
            if (!int.TryParse(digits, out id))
            {
                return false;
            }
            idText = digits;
            return true;
        }

        private static ZoneKeysCommand.Section RegionSection(Dictionary<string, ZoneKeysCommand.Section> regionSections, string regionValue)
        {
            if (!int.TryParse(regionValue, out var regionId))
            {
                return null;
            }
            return regionSections.TryGetValue($"region{regionId:D3}", out var section) ? section : null;
        }

        /// <summary>
        /// The client picks the folder from the region section keys only, phousing before frontiers before
        /// tutorial; a zone-section
        /// frontiers key does not count
        /// </summary>
        private static string Folder(string game, string idText, ZoneKeysCommand.Section region)
        {
            var parent = "zones";
            if (region != null && Value(region, "phousing") == "1")
            {
                parent = Path.Combine("phousing", "zones");
            }
            else if (region != null && Value(region, "frontiers") == "1")
            {
                parent = Path.Combine("frontiers", "zones");
            }
            else if (region != null && Value(region, "tutorial") == "1")
            {
                parent = Path.Combine("Tutorial", "zones");
            }
            var relative = Path.Combine(parent, "zone" + idText);
            return Directory.Exists(Path.Combine(game, relative)) ? relative : relative + " (missing)";
        }

        private static bool Matches(string find, ZoneRow row)
        {
            if (row.Name.Contains(find, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
            return int.TryParse(find, out _) && row.Id.ToString().Contains(find, StringComparison.OrdinalIgnoreCase);
        }

        private static string Value(ZoneKeysCommand.Section section, string key)
        {
            foreach (var pair in section.Keys)
            {
                if (pair.Key.Equals(key, StringComparison.OrdinalIgnoreCase))
                {
                    return pair.Value;
                }
            }
            return "-";
        }

        /// <summary>
        /// zones.dat region sections carry no name, so --find matches the region number
        /// </summary>
        private static List<RegionRow> CollectRegions(List<ZoneKeysCommand.Section> sections, Options options)
        {
            var find = options.Get("find");
            var rows = new List<RegionRow>();
            if (find == null)
            {
                return rows;
            }
            foreach (var section in sections)
            {
                if (!section.Name.StartsWith("region", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }
                var digits = section.Name["region".Length..];
                if (!int.TryParse(digits, out var id) || !digits.Contains(find, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }
                rows.Add(new RegionRow(id, section.Keys));
            }
            return rows;
        }

        private static int Write(Options options, List<ZoneRow> rows, List<RegionRow> regions)
        {
            if (options.Json)
            {
                Output.Json(new { Zones = rows, Regions = regions });
                return rows.Count + regions.Count > 0 ? 0 : 1;
            }

            if (rows.Count > 0)
            {
                var nameWidth = Math.Max(4, rows.Max(r => r.Name.Length));
                var regionWidth = Math.Max(6, rows.Max(r => r.Region.Length));
                Console.WriteLine("id".PadRight(4) + " " + "name".PadRight(nameWidth) + " " + "region".PadRight(regionWidth) + " " + "type".PadRight(4) + " " + "front".PadRight(5) + " " + "offx".PadRight(4) + " " + "offy".PadRight(4) + " folder");
                foreach (var row in rows)
                {
                    Console.WriteLine($"{row.Id,-4} {row.Name.PadRight(nameWidth)} {row.Region.PadRight(regionWidth)} {row.Type.PadRight(4)} {row.Frontiers.PadRight(5)} {row.OffsetX.PadRight(4)} {row.OffsetY.PadRight(4)} {row.Folder}");
                }
            }

            foreach (var region in regions)
            {
                Console.WriteLine($"  [region{region.Id:D3}]");
                foreach (var pair in region.Keys)
                {
                    Console.WriteLine($"    {pair.Key} = {pair.Value}");
                }
            }

            var parts = new List<string> { $"{rows.Count} zones" };
            if (regions.Count > 0)
            {
                parts.Add($"{regions.Count} regions");
            }
            var find = options.Get("find");
            if (find != null)
            {
                parts.Add($"matching \"{find}\"");
            }
            Console.WriteLine(string.Join(", ", parts));
            return rows.Count + regions.Count > 0 ? 0 : 1;
        }
    }
}