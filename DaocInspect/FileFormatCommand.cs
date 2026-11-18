using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Mpk;

namespace DaocInspect
{
    /// <summary>
    /// What the header of a PCX, DDS, TGA or BMP says, read without extracting the file
    /// </summary>
    internal static class FileFormatCommand
    {
        private const int PCX_HEADER_BYTES = 128;
        private const int PCX_PALETTE_BYTES = 769;

        public sealed record Info(string File, string Entry, string Format, long Size, int Width, int Height, int? BitsPerPixel,
                                  string FourCc, int? MipMaps, int? Planes, string Compression, string ImageType, bool? PaletteTrailer);

        public static int Run(Options options)
        {
            var path = Client.ResolveFile(options.Positional(1, "file or archive"), options);
            var entryName = options.Positional(2);

            byte[] data;
            if (entryName == null)
            {
                data = File.ReadAllBytes(path);
            }
            else
            {
                using var archive = MpkArchive.Open(path);
                data = archive.ReadBytes(entryName);
            }

            var info = Describe(path, entryName, data);
            if (options.Json)
            {
                Output.Json(info);
                return 0;
            }

            Console.WriteLine(entryName == null ? path : path + " > " + entryName);
            Console.WriteLine($"  {info.Format}, {info.Size:N0} bytes, {info.Width} x {info.Height}");
            foreach (var fact in Facts(info))
            {
                Console.WriteLine("  " + fact);
            }
            return 0;
        }

        private static Info Describe(string path, string entryName, byte[] data)
        {
            var name = entryName ?? Path.GetFileName(path);
            if (StartsWith(data, "DDS "))
            {
                return Dds(name, data);
            }
            if (StartsWith(data, "BM"))
            {
                return Bmp(name, data);
            }
            if (IsPcx(data))
            {
                return Pcx(name, data);
            }
            if (IsTga(data))
            {
                return Tga(name, data);
            }
            throw new InvalidDataException($"{name} is none of the supported formats PCX, DDS, TGA, BMP (starts with {BitConverter.ToString(data, 0, Math.Min(data.Length, 8))})");
        }

        private static Info Dds(string name, byte[] data)
        {
            if (data.Length < 128)
            {
                throw new InvalidDataException($"{name} is a DDS smaller than its 128 byte header ({data.Length} bytes)");
            }
            var bits = Word(data, 88);
            return new Info(name, null, "DDS", data.Length, (int)Word(data, 16), (int)Word(data, 12), bits == 0 ? null : (int)bits,
                            FourCc(data, 84), (int)Word(data, 28), null, null, null, null);
        }

        private static Info Bmp(string name, byte[] data)
        {
            if (data.Length < 26)
            {
                throw new InvalidDataException($"{name} is a BMP smaller than its header ({data.Length} bytes)");
            }
            var header = Word(data, 14);
            return new Info(name, null, "BMP", data.Length, (int)Word(data, 18), Math.Abs((int)Word(data, 22)), (int)UShort(data, 28), null, null,
                            (int)UShort(data, 26), header == 12 ? null : BmpCompression(Word(data, 30)), null, null);
        }

        private static Info Pcx(string name, byte[] data)
        {
            return new Info(name, null, "PCX", data.Length, UShort(data, 8) - UShort(data, 4) + 1, UShort(data, 10) - UShort(data, 6) + 1, data[3], null, null,
                            data[74], null, PcxEncoding(data[2]), data.Length >= PCX_PALETTE_BYTES && data[^PCX_PALETTE_BYTES] == 0x0C);
        }

        private static string PcxEncoding(byte code)
        {
            return code == 1 ? "RLE" : code + " (unknown)";
        }

        private static List<string> Facts(Info info)
        {
            var facts = new List<string>();
            if (info.BitsPerPixel != null)
            {
                facts.Add(info.BitsPerPixel + " bpp");
            }
            if (info.Planes != null)
            {
                facts.Add(info.Planes + " planes");
            }
            if (info.FourCc != null)
            {
                facts.Add("four-cc " + info.FourCc);
            }
            if (info.MipMaps != null)
            {
                facts.Add(info.MipMaps + " mips");
            }
            if (info.Compression != null)
            {
                facts.Add("compression " + info.Compression);
            }
            if (info.ImageType != null)
            {
                facts.Add(info.ImageType);
            }
            if (info.PaletteTrailer != null)
            {
                facts.Add(info.PaletteTrailer.Value ? "256-colour palette trails the data" : "no trailing palette");
            }
            return facts;
        }

        private static bool StartsWith(byte[] data, string magic)
        {
            return data.Length >= magic.Length && Encoding.ASCII.GetString(data, 0, magic.Length) == magic;
        }

        /// <summary>
        /// Bytes per line and plane count are left at 0 by the client's PCX files (verified on dat000.mpk > densemap.pcx),
        /// so the window and the header fields alone decide
        /// </summary>
        private static bool IsPcx(byte[] data)
        {
            return data.Length >= PCX_HEADER_BYTES && data[0] == 0x0A && data[1] is 0 or 2 or 3 or 4 or 5 && data[2] <= 5 && data[3] is 1 or 2 or 4 or 8 or 24
                   && UShort(data, 8) >= UShort(data, 4) && UShort(data, 10) >= UShort(data, 6);
        }

        private static bool IsTga(byte[] data)
        {
            return data.Length >= 18 && data[1] <= 1 && data[2] is 1 or 2 or 3 or 9 or 10 or 11 && data[16] is 8 or 15 or 16 or 24 or 32
                   && UShort(data, 12) > 0 && UShort(data, 14) > 0;
        }

        private static string BmpCompression(uint code)
        {
            return code switch
            {
                0 => "BI_RGB (0)",
                1 => "BI_RLE8 (1)",
                2 => "BI_RLE4 (2)",
                3 => "BI_BITFIELDS (3)",
                4 => "BI_JPEG (4)",
                5 => "BI_PNG (5)",
                _ => code + " (unknown)"
            };
        }

        private static string TgaImageType(int code)
        {
            return code switch
            {
                1 => "image type 1 (colormap)",
                2 => "image type 2 (truecolor)",
                3 => "image type 3 (grayscale)",
                9 => "image type 9 (colormap RLE)",
                10 => "image type 10 (truecolor RLE)",
                11 => "image type 11 (grayscale RLE)",
                _ => "image type " + code + " (unknown)"
            };
        }

        private static string FourCc(byte[] data, int offset)
        {
            var text = Encoding.ASCII.GetString(data, offset, 4);
            return text.Any(c => c < 32 || c >= 127) ? null : text;
        }

        private static uint Word(byte[] data, int offset)
        {
            return BitConverter.ToUInt32(data, offset);
        }

        private static int UShort(byte[] data, int offset)
        {
            return BitConverter.ToUInt16(data, offset);
        }

        private static Info Tga(string name, byte[] data)
        {
            return new Info(name, null, "TGA", data.Length, UShort(data, 12), UShort(data, 14), data[16], null, null, null, null,
                            TgaImageType(data[2]), null);
        }
    }
}
