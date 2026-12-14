using NUnit.Framework;
using MaxWorlds.Bosses;

namespace MaxWorlds.Tests.EditMode
{
    /// <summary>MV-1630: Big Bermuda's brood escalates fast enough to be seen before he dies (~40 s kills).</summary>
    public sealed class MV1630SpawnLevelPaceTests
    {
        [Test]
        public void SpawnLevelIs2At10sAnd4At30s_MV1630()
        {
            var b = new BigBermudaBrain();
            const float dt = 0.125f; // exact in binary, so 80 ticks is exactly 10 s
            for (int i = 0; i < 80; i++) b.Tick(dt, 1f);
            Assert.AreEqual(2, b.SpawnLevel, "10 s alive should read spawn level 2");
            for (int i = 0; i < 160; i++) b.Tick(dt, 1f);
            Assert.AreEqual(4, b.SpawnLevel, "30 s alive should read spawn level 4");
        }
    }
}
