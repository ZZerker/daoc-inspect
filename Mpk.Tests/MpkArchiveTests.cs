using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Xunit;

namespace Mpk.Tests
{
    public sealed class MpkArchiveTests
    {
        private static readonly byte[] Table = Encoding.ASCII.GetBytes("id,name\r\n1,barrel\r\n");

        private static readonly byte[] Picture = Enumerable.Range(0, 50000).Select(i => (byte)(i * 7)).ToArray();

        private readonly TestArchive source = new TestArchive("csv163.mpk", ("nifs.csv", Table), ("SECTOR.DAT", Picture));

        private MpkArchive Open()
        {
            return MpkArchive.Open(new MemoryStream(this.source.Bytes));
        }

        [Fact]
        public void ReadsNameAndEntries()
        {
            using var archive = this.Open();

            Assert.Equal("csv163.mpk", archive.Name);
            Assert.Equal(new[] { "nifs.csv", "SECTOR.DAT" }, archive.Entries.Select(e => e.Name));
            Assert.Equal((uint)Picture.Length, archive.Entries[1].Size);
            Assert.Equal(1000000000u, archive.Entries[0].Timestamp);
            Assert.Equal(Table, archive.ReadBytes("nifs.csv"));
            Assert.Equal(Picture, archive.ReadBytes(archive.Entries[1]));
        }

        [Fact]
        public void FindIgnoresCaseAndKeepsTheStoredName()
        {
            using var archive = this.Open();

            Assert.Equal("SECTOR.DAT", archive.Find("sector.dat").Name);
            Assert.True(archive.Contains("NIFS.CSV"));
            Assert.Null(archive.Find("nope.csv"));
            Assert.Throws<FileNotFoundException>(() => archive.ReadBytes("nope.csv"));
        }

        [Fact]
        public void DamagedMagicOrDirectoryFailsOpen()
        {
            foreach (var offset in new[] { 0, this.source.DirectoryStart, this.source.DataStart - 1 })
            {
                Assert.Throws<InvalidDataException>(() => MpkArchive.Open(this.source.Damaged(offset)));
            }
        }

        [Fact]
        public void VersionByteIsNotChecked()
        {
            using var archive = MpkArchive.Open(this.source.Damaged(4));

            Assert.Equal(Table, archive.ReadBytes("nifs.csv"));
        }

        [Fact]
        public void DamagedDataFailsOnlyItsOwnEntry()
        {
            using var archive = MpkArchive.Open(this.source.Damaged(this.source.DataStart));

            Assert.Throws<InvalidDataException>(() => archive.ReadBytes("nifs.csv"));
            Assert.Equal(Picture, archive.ReadBytes("SECTOR.DAT"));
        }

        [Fact]
        public void EmptyAndTruncatedStreamsFailOpen()
        {
            Assert.Throws<InvalidDataException>(() => MpkArchive.Open(new MemoryStream()));
            foreach (var length in new[] { 30, this.source.Bytes.Length - 1 })
            {
                Assert.Throws<InvalidDataException>(() => MpkArchive.Open(new MemoryStream(this.source.Bytes[..length])));
            }
        }

        [Fact]
        public void FailedOpenDisposesTheStream()
        {
            var stream = this.source.Damaged(0);

            Assert.Throws<InvalidDataException>(() => MpkArchive.Open(stream));

            Assert.False(stream.CanRead);
        }

        [Fact]
        public void ParallelReadsGetTheirOwnData()
        {
            using var archive = this.Open();

            Parallel.For(0, 200, i => Assert.Equal(i % 2 == 0 ? Table : Picture, archive.ReadBytes(archive.Entries[i % 2])));
        }

        [Fact]
        public void DisposedArchiveThrows()
        {
            var archive = this.Open();
            var entry = archive.Entries[0];
            archive.Dispose();

            Assert.Throws<ObjectDisposedException>(() => archive.ReadBytes(entry));
        }
    }
}
