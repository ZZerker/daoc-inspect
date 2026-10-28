using System;
using System.IO;
using Niflib;

namespace NifUtil.Classes
{
    /// <summary>
    /// Textures stored inside a NIF (NiPixelData) written as DDS files: compressed ones as they are, palette and RGB ones as 32 bit BGRA.
    /// Only the first mip level is kept.
    /// </summary>
    internal static class EmbeddedTexture
    {
        private const uint DDSD_CAPS = 0x1;
        private const uint DDSD_HEIGHT = 0x2;
        private const uint DDSD_WIDTH = 0x4;
        private const uint DDSD_PITCH = 0x8;
        private const uint DDSD_PIXELFORMAT = 0x1000;
        private const uint DDSD_LINEARSIZE = 0x80000;
        private const uint DDPF_ALPHAPIXELS = 0x1;
        private const uint DDPF_FOURCC = 0x4;
        private const uint DDPF_RGB = 0x40;
        private const uint DDSCAPS_TEXTURE = 0x1000;

        /// <summary>
        /// The texture as a DDS file, null for a format it cannot convert
        /// </summary>
        public static byte[] ToDds(ATextureRenderData data)
        {
            if (data is not NiPixelData pixelData || pixelData.MipMaps == null || pixelData.MipMaps.Length == 0 || pixelData.PixelData == null || pixelData.PixelData.Length == 0)
            {
                return null;
            }

            var mip = pixelData.MipMaps[0];
            var width = (int)mip.Width;
            var height = (int)mip.Height;
            var source = pixelData.PixelData[0];
            var offset = (int)mip.Offset;

            // Gamebryo numbers DXT3 5 and DXT5 6, Niflib calls them DXT5 and DXT5_ALT
            switch (pixelData.PixelFormat)
            {
                case ePixelFormat.PX_FMT_DXT1:
                    return Compressed(source, offset, width, height, 8, "DXT1");
                case ePixelFormat.PX_FMT_DXT5:
                    return Compressed(source, offset, width, height, 16, "DXT3");
                case ePixelFormat.PX_FMT_DXT5_ALT:
                    return Compressed(source, offset, width, height, 16, "DXT5");
            }

            var bgra = new byte[width * height * 4];
            for (var i = 0; i < width * height; i++)
            {
                byte r, g, b, a = 255;
                switch (pixelData.PixelFormat)
                {
                    case ePixelFormat.PX_FMT_PAL8 when pixelData.Palette.IsValid() && pixelData.Palette.Object?.Palette != null:
                        var palette = pixelData.Palette.Object.Palette;
                        var index = At(source, offset + i);
                        var color = index < palette.Length ? palette[index] : default;
                        r = ToByte(color.Red);
                        g = ToByte(color.Green);
                        b = ToByte(color.Blue);
                        // The palette's first byte says whether its alpha is used (nif.xml "Has Alpha")
                        a = pixelData.Palette.Object.UnkownByte != 0 ? ToByte(color.Alpha) : (byte)255;
                        break;
                    case ePixelFormat.PX_FMT_RGB8:
                        r = At(source, offset + i * 3);
                        g = At(source, offset + i * 3 + 1);
                        b = At(source, offset + i * 3 + 2);
                        break;
                    case ePixelFormat.PX_FMT_RGBA8:
                        r = At(source, offset + i * 4);
                        g = At(source, offset + i * 4 + 1);
                        b = At(source, offset + i * 4 + 2);
                        a = At(source, offset + i * 4 + 3);
                        break;
                    default:
                        return null;
                }
                bgra[i * 4] = b;
                bgra[i * 4 + 1] = g;
                bgra[i * 4 + 2] = r;
                bgra[i * 4 + 3] = a;
            }

            using var stream = new MemoryStream();
            using var writer = new BinaryWriter(stream);
            WriteHeader(writer, width, height, DDSD_PITCH, (uint)(width * 4), DDPF_RGB | DDPF_ALPHAPIXELS, 0, 32);
            writer.Write(bgra);
            return stream.ToArray();
        }

        private static byte[] Compressed(byte[] source, int offset, int width, int height, int blockBytes, string fourCc)
        {
            var size = Math.Max(1, (width + 3) / 4) * Math.Max(1, (height + 3) / 4) * blockBytes;
            if (offset + size > source.Length)
            {
                return null;
            }

            using var stream = new MemoryStream();
            using var writer = new BinaryWriter(stream);
            WriteHeader(writer, width, height, DDSD_LINEARSIZE, (uint)size, DDPF_FOURCC, BitConverter.ToUInt32(System.Text.Encoding.ASCII.GetBytes(fourCc)), 0);
            writer.Write(source, offset, size);
            return stream.ToArray();
        }

        private static void WriteHeader(BinaryWriter writer, int width, int height, uint sizeFlag, uint pitchOrSize, uint pixelFlags, uint fourCc, uint bitCount)
        {
            writer.Write(System.Text.Encoding.ASCII.GetBytes("DDS "));
            writer.Write(124u);
            writer.Write(DDSD_CAPS | DDSD_HEIGHT | DDSD_WIDTH | DDSD_PIXELFORMAT | sizeFlag);
            writer.Write((uint)height);
            writer.Write((uint)width);
            writer.Write(pitchOrSize);
            writer.Write(0u);
            writer.Write(0u);
            for (var i = 0; i < 11; i++)
            {
                writer.Write(0u);
            }

            writer.Write(32u);
            writer.Write(pixelFlags);
            writer.Write(fourCc);
            writer.Write(bitCount);
            writer.Write(bitCount == 0 ? 0u : 0x00FF0000u);
            writer.Write(bitCount == 0 ? 0u : 0x0000FF00u);
            writer.Write(bitCount == 0 ? 0u : 0x000000FFu);
            writer.Write(bitCount == 0 ? 0u : 0xFF000000u);

            writer.Write(DDSCAPS_TEXTURE);
            for (var i = 0; i < 4; i++)
            {
                writer.Write(0u);
            }
        }

        private static byte At(byte[] source, int index)
        {
            return index < source.Length ? source[index] : (byte)0;
        }

        private static byte ToByte(float value)
        {
            return (byte)Math.Round(Math.Clamp(value, 0f, 1f) * 255);
        }
    }
}
