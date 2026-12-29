using System;
using System.Globalization;
using System.IO;
using System.Text;

namespace DaocInspect
{
    internal static class Program
    {
        private const string USAGE = """
            DaocInspect: look into DAoC client archives and models.

              mpk list <archive>                         entries with size, packed size, date, CRC
              mpk cat <archive> <entry> [--hex] [--max N] [--out file]
                                                         print a text entry, hex dump for binary ones
              mpk extract <archive> [pattern] --out <folder>
              mpk find [--name pattern] [--content text] [--under zones,frontiers]
                                                         search entry names (and contents) of every archive
              mpk diff <archiveA> <archiveB>             entries only in A, only in B or changed
              mpk diff <relative archive> --a eden --b blackthorn
              nif <archive|.nif|model> [entry] [--zone N] [--extract-textures folder]
                                                         nodes, skip reasons, textures drawn, materials,
                                                         alpha, vertex colors as the renderer sees them;
                                                         keyframe data for a .kfa or an animated .nif
              file-info <file|archive> [entry]           PCX, DDS, TGA, BMP header: size, pixels, format details
              csv <archive> <entry> [--col N] [--where text] [--limit N] [--out file]
                                                         rows of a gamedata table (two header rows, then data);
                                                         --out file saves the rows instead of printing them
              zone-keys <zone id> [--full]               [zoneNNN] section of zones.dat plus every sector.dat key
              zones [--find text] [--region N]           zone id by name: every [zoneNNN] with name, region, folder
              client-diff [--a eden] [--b blackthorn] [--under zones,frontiers,phousing,Tutorial] [--entries]
                                                         files that differ between two installs

            Archive paths may be relative to the game folder (zones\zone244\dat244.mpk); patterns take * and ?.
            Game folder: --game <folder>, --client eden|blackthorn, else the DAOC_GAME environment variable,
            else MapCreator's gamePath setting, else the folder in the Eden or Blackthorn launcher config.
            --json prints JSON for every command. Exit codes: 0 ok, 1 nothing found or unreadable, 2 usage.
            """;

        private static int Main(string[] args)
        {
            CultureInfo.DefaultThreadCurrentCulture = CultureInfo.InvariantCulture;
            CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
            Console.OutputEncoding = Encoding.UTF8;

            try
            {
                var options = Options.Parse(args);
                var command = options.Positional(0);
                if (command == null || options.Has("help") || command is "help" or "-h" or "/?")
                {
                    Console.WriteLine(USAGE);
                    return command == null && !options.Has("help") ? 2 : 0;
                }

                return command.ToLowerInvariant() switch
                {
                    "mpk" => MpkCommands.Run(options),
                    "nif" => NifCommand.Run(options),
                    "file-info" => FileFormatCommand.Run(options),
                    "csv" => CsvCommand.Run(options),
                    "zone-keys" => ZoneKeysCommand.Run(options),
                    "zones" => ZonesCommand.Run(options),
                    "client-diff" => ClientDiff.Run(options),
                    _ => throw new UsageException($"Unknown command \"{command}\"")
                };
            }
            catch (UsageException ex)
            {
                Console.Error.WriteLine(ex.Message);
                Console.Error.WriteLine("DaocInspect --help lists the commands");
                return 2;
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
            {
                Console.Error.WriteLine(ex.Message);
                return 1;
            }
        }
    }
}
