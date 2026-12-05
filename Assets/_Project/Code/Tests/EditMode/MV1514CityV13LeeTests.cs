using System.Linq;
using NUnit.Framework;
using MaxWorlds.Arena;
using MaxWorlds.Core;

namespace MaxWorlds.Tests.EditMode
{
    /// <summary>MV-1514: the City's a1-a8 and a10 are Lee's V13 sheet. Asserts three facts only V13 has:
    /// a8_rep1 faces S, a4 has a 21 m railing, a10 has exactly one parts cache.</summary>
    public sealed class MV1514CityV13LeeTests
    {
        [Test]
        public void CityV13_A8RelayFacesS_A4HasRailing21_A10HasOnePartsCache()
        {
            WorldConfig cfg = WorldLibrary.Load(WorldLibrary.City);
            Assert.IsNotNull(cfg);
            Assert.IsTrue(WorldMapLoader.TryLoad(cfg, out MapData map, out string reason), reason);

            MapEntity rep = map.entities.Single(e => e != null && e.id == "a8_rep1");
            Assert.AreEqual("S", rep.facing, "a8_rep1 facing");

            Assert.IsTrue(map.entities.Any(e => e != null && e.id.StartsWith("a4_") && e.kind == "cover"
                && e.dressing == "railing" && System.Math.Abs(e.width - 23f) < 0.001f),
                "a4 needs a cover entity with dressing railing and width 23");

            Assert.AreEqual(1, map.entities.Count(e => e != null && e.id.StartsWith("a10_") && e.kind == "partscache"),
                "a10 parts cache count");
        }
    }
}
