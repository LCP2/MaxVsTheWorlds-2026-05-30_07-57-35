using System.Linq;
using NUnit.Framework;
using MaxWorlds.Arena;

namespace MaxWorlds.Tests.EditMode
{
    /// <summary>MV-1660 - ONE test (MV-465 Rule 1), Tier 2 resolved values, on the real City (V18). Loads clean
    /// through WorldMapLoader.TryLoad (MapValidation), a8_rep1 resolves to (81,177), a17/a18/a19/a20 garrisons
    /// are 34/52/31/28, and the world has 101 pylons.</summary>
    public sealed class MV1660CityV18Tests
    {
        [Test]
        public void CityV18_LoadsClean_A8RelayMoved_GarrisonsAndPylonsMatch()
        {
            WorldConfig city = WorldLibrary.Load(WorldLibrary.City);
            Assert.IsNotNull(city);
            Assert.IsTrue(WorldMapLoader.TryLoad(city, out MapData map, out string why), why);

            MapEntity rep = map.entities.Single(e => e != null && e.id == "a8_rep1");
            Assert.AreEqual(81f, rep.x, 0.001f, "a8_rep1 x");
            Assert.AreEqual(177f, rep.z, 0.001f, "a8_rep1 z");

            Assert.AreEqual(34, Garrison(city, 17), "a17 garrison");
            Assert.AreEqual(52, Garrison(city, 18), "a18 garrison");
            Assert.AreEqual(31, Garrison(city, 19), "a19 garrison");
            Assert.AreEqual(28, Garrison(city, 20), "a20 garrison");

            Assert.AreEqual(101, city.areas.Sum(a => a.pylons.Length), "world pylon count");
        }

        private static int Garrison(WorldConfig c, int index) => c.areas.Single(a => a.index == index).garrison.Length;
    }
}
