using System.Collections.Generic;
using NifUtil;
using Xunit;

namespace MapCreator.Tests
{
    public sealed class ClientLayoutTests
    {
        private static string Root(params string[] keys)
        {
            var region = new Dictionary<string, string>();
            foreach (var key in keys)
            {
                region[key] = "1";
            }
            return ClientLayout.ZoneRoot(key => region.TryGetValue(key, out var value) ? value : "");
        }

        [Fact]
        public void NoRegionSectionReadsZones()
        {
            Assert.Equal("zones", ClientLayout.ZoneRoot(null));
        }

        [Fact]
        public void PlainRegionReadsZones()
        {
            Assert.Equal("zones", Root());
        }

        [Fact]
        public void FrontierRegionReadsFrontiers()
        {
            Assert.Equal("frontiers\\zones", Root("frontiers"));
        }

        [Fact]
        public void HousingWinsOverFrontiers()
        {
            Assert.Equal("phousing\\zones", Root("frontiers", "phousing"));
        }

        [Fact]
        public void FrontiersWinsOverTutorial()
        {
            Assert.Equal("frontiers\\zones", Root("tutorial", "frontiers"));
        }

        [Fact]
        public void TutorialRegionReadsTutorial()
        {
            Assert.Equal("Tutorial\\zones", Root("tutorial"));
        }
    }
}
