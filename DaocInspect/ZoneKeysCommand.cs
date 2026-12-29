using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using DaocClient;
using Mpk;

namespace DaocInspect
{
    /// <summary>
    /// What describes one zone: its [zoneNNN] section in zones.dat and every section of its sector.dat
    /// </summary>
    internal static class ZoneKeysCommand
    {
        private const int VALUE_CUT = 80;

        public sealed record KeyRow(string Key, string Value, bool Cut);

        public sealed record SectionRow(string Name, List<KeyRow> Keys);

        public sealed record FileKeys(string File, string Entry, List<SectionRow> Sections);

        public static int Run(Options options)
        {
            var game = Client.Resolve(options);
            var zoneId = Client.ZoneId(options.Positional(1, "zone id"));
            var full = options.Has("full");

            var files = new List<FileKeys>();

            var zonesArchive = ClientFiles.Resolve(game, Path.Combine("zones", "zones.mpk"));
            if (File.Exists(zonesArchive))
            {
                var wanted = "zone" + zoneId;
                files.Add(new FileKeys(zonesArchive, "zones.dat", Parse(Read(zonesArchive, "zones.dat"))
                    .Where(s => s.Name.Equals(wanted, StringComparison.OrdinalIgnoreCase)).Select(s => Row(s, full)).ToList()));
            }

            var zoneDirectory = ClientLayout.FindZoneDirectory(game, zoneId);
            if (zoneDirectory != null)
            {
                var sectorArchive = ClientFiles.Resolve(zoneDirectory, $"dat{zoneId}.mpk");
                files.Add(new FileKeys(sectorArchive, "sector.dat", Parse(Read(sectorArchive, "sector.dat")).Select(s => Row(s, full)).ToList()));
            }

            var sections = files.SelectMany(f => f.Sections).ToList();
            if (options.Json)
            {
                Output.Json(new { Zone = int.Parse(zoneId), Files = files });
                return sections.Count > 0 ? 0 : 1;
            }

            foreach (var file in files)
            {
                Console.WriteLine($"sections in {file.File} > {file.Entry}: {file.Sections.Count}");
                foreach (var section in file.Sections)
                {
                    Console.WriteLine($"  [{section.Name}]");
                    foreach (var key in section.Keys)
                    {
                        Console.WriteLine($"    {key.Key} = {key.Value}{(key.Cut ? " ..." : string.Empty)}");
                    }
                }
            }
            if (zoneDirectory == null)
            {
                Console.WriteLine($"no dat{zoneId}.mpk found for zone {zoneId} in the zone folders of {game}");
            }
            Console.WriteLine($"sections {sections.Count}, keys {sections.Sum(s => s.Keys.Count)}");
            return sections.Count > 0 ? 0 : 1;
        }

        private static byte[] Read(string archive, string entry)
        {
            using var opened = MpkArchive.Open(archive);
            return opened.ReadBytes(entry);
        }

        /// <summary>
        /// StreamReader, so a byte order mark picks the encoding like MapCreator's MpkWrapper does
        /// </summary>
        private static string DecodeText(byte[] data)
        {
            using var reader = new StreamReader(new MemoryStream(data));
            return reader.ReadToEnd();
        }

        /// <summary>
        /// The ini rules of MapCreator's DatFile.cs:14-45, but keeping the order of sections and keys
        /// </summary>
        internal static List<Section> Parse(byte[] data)
        {
            var sections = new List<Section>();
            Section current = null;
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (var raw in DecodeText(data).Split('\n'))
            {
                var row = raw.Trim();
                if (row.Length == 0 || row.StartsWith(';'))
                {
                    continue;
                }
                if (row.StartsWith('['))
                {
                    current = new Section(row.TrimStart('[').Split(']')[0], new List<KeyValuePair<string, string>>());
                    sections.Add(current);
                    seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    continue;
                }

                var separator = row.IndexOf('=');
                if (current == null || separator <= 0)
                {
                    continue;
                }
                var key = row[..separator].Trim();
                if (!seen.Add(key))
                {
                    continue;
                }
                current.Keys.Add(new KeyValuePair<string, string>(key, row[(separator + 1)..].Trim()));
            }
            return sections;
        }

        private static SectionRow Row(Section section, bool full)
        {
            return new SectionRow(section.Name, section.Keys.Select(k => Cut(k.Key, k.Value, full)).ToList());
        }

        private static KeyRow Cut(string key, string value, bool full)
        {
            var shortened = !full && value.Length > VALUE_CUT;
            return new KeyRow(key, shortened ? value[..VALUE_CUT] : value, shortened);
        }

        internal sealed record Section(string Name, List<KeyValuePair<string, string>> Keys);
    }
}
