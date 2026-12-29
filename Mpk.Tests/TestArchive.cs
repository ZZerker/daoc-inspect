using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.IO.Hashing;
using System.Text;

namespace Mpk.Tests
{
    /// <summary>
    /// Builds a small MPK archive in memory, so the tests need no game files
    /// </summary>
    internal sealed class TestArchive
    {
        private const int HEADER_SIZE = 21;
        private const int ENTRY_RECORD_SIZE = 284;
        private const int ENTRY_NAME_SIZE = 256;

        public byte[] Bytes { get; }

        public int DirectoryStart { get; }

        public int DataStart { get; }

        public TestArchive(string name, params (string Name, byte[] Content)[] files)
        {
            using var directory = new MemoryStream();
            using var data = new MemoryStream();
            foreach (var file in files)
            {
                var compressed = Deflate(file.Content);
                directory.Write(Record(file.Name, file.Content.Length, (int)data.Position, compressed));
                data.Write(compressed);
            }

            var nameBytes = Deflate(Encoding.UTF8.GetBytes(name));
            var directoryBytes = Deflate(directory.ToArray());
            this.DirectoryStart = HEADER_SIZE + nameBytes.Length;
            this.DataStart = this.DirectoryStart + directoryBytes.Length;

            var archive = new List<byte>(Header(directoryBytes, nameBytes.Length, files.Length));
            archive.AddRange(nameBytes);
            archive.AddRange(directoryBytes);
            archive.AddRange(data.ToArray());
            this.Bytes = archive.ToArray();
        }

        public Stream Damaged(int offset)
        {
            var damaged = (byte[])this.Bytes.Clone();
            damaged[offset] ^= 0xFF;
            return new MemoryStream(damaged);
        }

        private static byte[] Header(byte[] directory, int nameSize, int entryCount)
        {
            var header = new byte[HEADER_SIZE];
            Encoding.ASCII.GetBytes("MPAK", header);
            header[4] = 2;
            var fields = header.AsSpan(5);
            BinaryPrimitives.WriteUInt32LittleEndian(fields, Crc32.HashToUInt32(directory));
            BinaryPrimitives.WriteInt32LittleEndian(fields[4..], directory.Length);
            BinaryPrimitives.WriteInt32LittleEndian(fields[8..], nameSize);
            BinaryPrimitives.WriteInt32LittleEndian(fields[12..], entryCount);
            for (var i = 0; i < fields.Length; i++)
            {
                fields[i] ^= (byte)i;
            }
            return header;
        }

        private static byte[] Record(string name, int size, int offset, byte[] compressed)
        {
            var record = new byte[ENTRY_RECORD_SIZE];
            Encoding.UTF8.GetBytes(name, record);
            var fields = record.AsSpan(ENTRY_NAME_SIZE);
            BinaryPrimitives.WriteUInt32LittleEndian(fields, 1000000000);
            BinaryPrimitives.WriteInt32LittleEndian(fields[12..], size);
            BinaryPrimitives.WriteInt32LittleEndian(fields[16..], offset);
            BinaryPrimitives.WriteInt32LittleEndian(fields[20..], compressed.Length);
            BinaryPrimitives.WriteUInt32LittleEndian(fields[24..], Crc32.HashToUInt32(compressed));
            return record;
        }

        private static byte[] Deflate(byte[] content)
        {
            using var output = new MemoryStream();
            using (var zlib = new ZLibStream(output, CompressionLevel.Optimal, leaveOpen: true))
            {
                zlib.Write(content);
            }
            return output.ToArray();
        }
    }
}
