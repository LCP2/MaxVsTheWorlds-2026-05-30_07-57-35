using NUnit.Framework;
using UnityEngine;
using MaxWorlds.Pickups;

namespace MaxWorlds.Tests.EditMode
{
    /// <summary>MV-1632 - booster pickups must not depend on a world's lighting: the capsule resolves
    /// to an unlit material whose colour is the booster's own colour (so it is identical in Worlds 1-5).</summary>
    public sealed class MV1632BoosterUnlitTests
    {
        [Test]
        public void BoosterCapsuleIsUnlitAndKeepsItsKindColour()
        {
            foreach (BoosterKind kind in System.Enum.GetValues(typeof(BoosterKind)))
            {
                var p = Pickup.Create(PickupKind.Booster);
                try
                {
                    p.SetBooster(kind);
                    var mr = p.transform.Find("Visual").GetComponent<MeshRenderer>();
                    Material m = mr.sharedMaterial;
                    Assert.IsNotNull(m, kind + " capsule has no material");
                    StringAssert.Contains("Unlit", m.shader.name, kind + " capsule must use an unlit shader, got " + m.shader.name);
                    Color want = BoosterState.ColorOf(kind);
                    Color got = m.GetColor("_BaseColor");
                    Assert.That(got.r, Is.EqualTo(want.r).Within(0.004f), kind + " R");
                    Assert.That(got.g, Is.EqualTo(want.g).Within(0.004f), kind + " G");
                    Assert.That(got.b, Is.EqualTo(want.b).Within(0.004f), kind + " B");
                }
                finally { Object.DestroyImmediate(p.gameObject); }
            }
        }
    }
}
