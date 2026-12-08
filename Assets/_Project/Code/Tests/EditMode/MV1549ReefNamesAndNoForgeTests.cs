using System.IO;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;
using MaxWorlds.Arena;
using MaxWorlds.Save;
using MaxWorlds.Weapons;

namespace MaxWorlds.Tests.EditMode
{
    /// <summary>
    /// MV-1549 (the one new test): the Reef's data is named for the Reef, FORGE is gone, and a save made
    /// before the rename still loads to the same world/area/levels. Fails on the base commit: the
    /// resources were still <c>Worlds/world3_config</c> and <c>UI/rig_board.world3</c>, and
    /// <c>RigBoard.Fusions</c> still existed. The save JSON below is a verbatim base-commit-format
    /// Reef slot file, so it also pins every persisted key.
    /// </summary>
    public sealed class MV1549ReefNamesAndNoForgeTests
    {
        private const string BaseCommitReefSave =
            "{\"SaveVersion\":2,\"HasData\":true,\"DisplayName\":\"REEF\",\"WorldIndex\":3,\"FurthestWorldIndex\":3," +
            "\"HasRunInProgress\":true,\"CheckpointAreaIndex\":4,\"CheckpointWorldIndex\":3," +
            "\"CheckpointRigNodeIds\":[\"u_dmg\"],\"CheckpointRigNodeLevels\":[2]}";

        private string _dir;

        [SetUp]
        public void SetUp()
        {
            _dir = Path.Combine(Path.GetTempPath(), "ytgame-mv1549-tests");
            if (Directory.Exists(_dir)) Directory.Delete(_dir, recursive: true);
            Directory.CreateDirectory(_dir);
            SaveSystem.DirectoryOverride = _dir;
        }

        [TearDown]
        public void TearDown()
        {
            SaveSystem.ResetForTests();
            if (Directory.Exists(_dir)) Directory.Delete(_dir, recursive: true);
        }

        [Test]
        public void ReefResourcesAreNamedReef_ForgeIsGone_AndABaseCommitReefSaveLoadsUnchanged()
        {
            Assert.IsNotNull(Resources.Load<TextAsset>("Worlds/reef_config"), "Worlds/reef_config must exist");
            Assert.IsNotNull(Resources.Load<TextAsset>("UI/rig_board.reef"), "UI/rig_board.reef must exist");
            Assert.IsNull(Resources.Load<TextAsset>("Worlds/world3_config"), "the old Worlds/world3_config name must be gone");
            Assert.IsNull(Resources.Load<TextAsset>("UI/rig_board.world3"), "the old UI/rig_board.world3 name must be gone");

            Assert.IsEmpty(typeof(RigBoard).GetMember("Fusions", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance),
                "RigBoard must expose no Fusions member");

            File.WriteAllText(Path.Combine(_dir, "save_slot_0.json"), BaseCommitReefSave);
            SaveSlotData data = SaveSystem.Load(0);
            int reef = WorldCatalog.IndexOf(WorldIds.Reef);
            Assert.AreEqual(reef, data.WorldIndex, "the saved world must still resolve to the Reef");
            Assert.AreEqual(reef, data.CheckpointWorldIndex);
            Assert.AreEqual(4, data.CheckpointAreaIndex);
            CollectionAssert.AreEqual(new[] { "u_dmg" }, data.CheckpointRigNodeIds);
            CollectionAssert.AreEqual(new[] { 2 }, data.CheckpointRigNodeLevels);
        }
    }
}
