using System.Text.RegularExpressions;
using NUnit.Framework;
using UnityEngine;
using MaxWorlds.Weapons;

namespace MaxWorlds.Tests.EditMode
{
    /// <summary>MV-1539: the World 1 secondary is the WATER BOMB in every string a player reads.
    /// Display text only; ids and identifiers keep the Balloon name.</summary>
    public class MV1539WaterBombNameTests
    {
        [Test]
        public void WaterBombIsNamedInCatalogAndRigBoard()
        {
            Assert.AreEqual("WATER BOMB", WeaponCatalog.DisplayName(AbilityKind.WaterBalloon));

            var json = Resources.Load<TextAsset>("UI/rig_board");
            Assert.IsNotNull(json, "rig_board.json must load from Resources/UI");
            foreach (Match m in Regex.Matches(json.text, @"""(label|effect)""\s*:\s*""([^""]*)"""))
                StringAssert.DoesNotContain("balloon", m.Groups[2].Value.ToLowerInvariant(),
                    "rig_board.json " + m.Groups[1].Value + " [" + m.Groups[2].Value + "] must say BOMB, not BALLOON");
        }
    }
}
