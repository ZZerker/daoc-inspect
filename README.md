# DaocInspect

A command line tool that shows what is inside the files of a Dark Age of Camelot client: archives (`.mpk`, `.npk`), models (`.nif`), animations (`.kfa`), textures and zone data. It only reads the game folder and never changes it.

## Download

Get the latest version from the [releases page](https://github.com/ZZerker/daoc-inspect/releases). Nothing has to be installed.

- Windows: `DaocInspect-win-x64.zip`
- Linux: `DaocInspect-linux-x64.tar.gz`

## First steps

```
DaocInspect zones --find camelot
DaocInspect mpk list zones/zones.mpk
DaocInspect nif 06_bbarrel
```

The first command prints:

```
id   name            region type front offx offy folder
0    Camelot Hills   1      0    -     67   59   zones\zone000
26   City of Camelot 10     1    -     1    1    zones\zone026
255  Camelot Hills   3      0    -     46   1    zones\zone255
3 zones, matching "camelot"
```

## Game folder

The tool uses the first of these that is set:

1. `--game <folder>`, the folder with `camelot.exe`
2. `--client eden` or `--client blackthorn`, read from the settings of that launcher
3. the environment variable `DAOC_GAME`
4. the game folder set in [MapCreator](https://github.com/ZZerker/DAoC-MapCreator)
5. the folder from the Eden or Blackthorn launcher, or the usual install folder

## Commands

| Command | What it shows |
|---|---|
| `mpk list <archive>` | the files in an archive with size, date and checksum |
| `mpk cat <archive> <entry> [--hex] [--max N] [--out file]` | a text file from an archive, or a hex dump of a binary one |
| `mpk extract <archive> [pattern] --out <folder>` | writes files from an archive to a folder |
| `mpk find [--name pattern] [--content text] [--under folders]` | searches all archives of the game by file name or content |
| `mpk diff <archive A> <archive B>` | what differs between two archives |
| `mpk diff <archive> --a <game> --b <game>` | the same archive compared between two clients |
| `nif <archive, .nif file or model name> [entry] [--zone N] [--extract-textures folder]` | nodes, textures, materials and vertex colors of a model, or the key frames of an animation |
| `file-info <file or archive> [entry]` | size and pixel format of a PCX, DDS, TGA or BMP picture |
| `csv <archive> <entry> [--col N] [--where text] [--limit N] [--out file]` | rows of a game data table |
| `zones [--find text] [--region N]` | zone ids with name, region and folder |
| `zone-keys <zone id> [--full]` | all settings of one zone |
| `client-diff [--a game] [--b game] [--under folders] [--entries]` | the files that differ between two installs |

Good to know:

- Archive paths may be relative to the game folder. `\` and `/` both work, and upper and lower case do not matter, on Linux too.
- Name patterns take `*` and `?`.
- Every command prints JSON with `--json`.
- Exit codes: 0 is ok, 1 means nothing found or not readable, 2 means a wrong command line.

## Build

Needs the .NET 10 SDK.

```
git clone --recurse-submodules https://github.com/ZZerker/daoc-inspect
cd daoc-inspect
dotnet build DaocInspect.slnx -c Release
dotnet test --solution DaocInspect.slnx -c Release
```

The parts can be used in other .NET programs:

- `Mpk` reads MPK and NPK archives.
- `NifUtil` turns NIF models into triangles with textures and colors.
- `DaocClient` finds the game folder, zone folders and model folders.

NIF files are read with a fork of [niflib.net](https://github.com/ZZerker/niflib.net).

## License

GPL v3 or later, see [LICENSE](LICENSE). `NifUtil` is based on the work of Stefan Schäfer (Merec) for the original MapCreator. niflib.net is by the Dawn of Light team, GPL v2 or later.

This is a fan project. It contains no game files and is not connected to the owners of Dark Age of Camelot.
