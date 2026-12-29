using System;
using System.IO;
using Xunit;

namespace DaocClient.Tests
{
    public sealed class ClientFilesTests : IDisposable
    {
        private readonly string root = Directory.CreateTempSubdirectory("daoc-client-files").FullName;

        public void Dispose()
        {
            Directory.Delete(this.root, true);
        }

        private string AddFile(params string[] parts)
        {
            var file = Path.Combine(this.root, Path.Combine(parts));
            Directory.CreateDirectory(Path.GetDirectoryName(file));
            File.WriteAllText(file, "");
            return file;
        }

        [Theory]
        [InlineData("zones\\zone001\\dat001.mpk")]
        [InlineData("zones/zone001/dat001.mpk")]
        [InlineData("Zones\\ZONE001/DAT001.MPK")]
        public void FindsAFileWithAnySlashAndCase(string relative)
        {
            var file = this.AddFile("zones", "zone001", "dat001.mpk");

            var found = ClientFiles.ResolveIgnoringCase(this.root, relative);

            Assert.True(File.Exists(found));
            Assert.Equal(file, found, StringComparer.OrdinalIgnoreCase);
        }

        [Fact]
        public void MissingFileKeepsTheGivenName()
        {
            Assert.Equal(Path.Combine(this.root, "Zones", "none.mpk"), ClientFiles.ResolveIgnoringCase(this.root, "Zones\\none.mpk"));
        }

        [Fact]
        public void LooksIntoEverySpellingOfAFolder()
        {
            if (OperatingSystem.IsWindows())
            {
                Assert.Skip("Needs a case sensitive file system");
            }
            this.AddFile("zones", "Nifs", "a.npk");
            var file = this.AddFile("zones", "nifs", "b.npk");

            Assert.Equal(file, ClientFiles.ResolveIgnoringCase(this.root, "zones\\Nifs\\B.npk"));
        }

        [Fact]
        public void AFileIsNoFolder()
        {
            this.AddFile("zones");

            Assert.False(File.Exists(ClientFiles.ResolveIgnoringCase(this.root, "zones\\zones.mpk")));
        }

        [Theory]
        [InlineData("textures\\_dm_wall.dds", "_dm_wall.dds")]
        [InlineData("textures/_dm_wall.dds", "_dm_wall.dds")]
        [InlineData("_dm_wall.dds", "_dm_wall.dds")]
        public void FileNameTakesBothSlashes(string path, string expected)
        {
            Assert.Equal(expected, ClientFiles.FileName(path));
        }

        [Fact]
        public void FindsTheZoneFolderInTheFrontiers()
        {
            var file = this.AddFile("frontiers", "zones", "zone163", "dat163.mpk");

            Assert.Equal(Path.GetDirectoryName(file), ClientLayout.FindZoneDirectory(this.root, "163"));
            Assert.Null(ClientLayout.FindZoneDirectory(this.root, "164"));
        }

        [Fact]
        public void AFolderWithCamelotExeIsAGameFolder()
        {
            Assert.False(GameFolderLocator.IsGameFolder(this.root));

            this.AddFile("camelot.exe");

            Assert.True(GameFolderLocator.IsGameFolder(this.root));
        }
    }
}
