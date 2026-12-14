using System.Reflection;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UI;
using MaxWorlds.Arena;
using MaxWorlds.UI;

namespace MaxWorlds.Tests.EditMode
{
    /// <summary>
    /// MV-1627: map area numbers were hidden behind pipes/cover and clipped at the room's bottom edge
    /// because each label was a child of its own room (an earlier sibling than every marker). Every
    /// index label must now live in the single "Area Labels" layer, which is the LAST child of the
    /// content, and each label's world rect must lie inside its room's rect.
    /// </summary>
    public sealed class MV1627AreaLabelsOnTopTests
    {
        private static readonly BindingFlags NonPublicInstance = BindingFlags.NonPublic | BindingFlags.Instance;
        private GameObject _mapRoot, _pathGo, _screenGo;

        [SetUp]
        public void SetUp() { LogAssert.ignoreFailingMessages = true; Time.timeScale = 1f; }

        [TearDown]
        public void TearDown()
        {
            Time.timeScale = 1f;
            if (_screenGo != null) Object.DestroyImmediate(_screenGo);
            if (_pathGo != null) Object.DestroyImmediate(_pathGo);
            if (_mapRoot != null) Object.DestroyImmediate(_mapRoot);
        }

        private static Rect WorldRect(RectTransform r)
        {
            var c = new Vector3[4];
            r.GetWorldCorners(c);
            return Rect.MinMaxRect(c[0].x, c[0].y, c[2].x, c[2].y);
        }

        [Test]
        public void EveryWorldsIndexLabelsAreInTheLastLayerAndInsideTheirRoom()
        {
            var failures = new System.Collections.Generic.List<string>();
            for (int w = 0; w < WorldCatalog.Count; w++)
            {
                WorldConfig cfg = WorldLibrary.Load(WorldLibrary.KeyForIndex(w));
                Assert.IsNotNull(cfg, $"world {w} failed to load");
                Assert.IsTrue(WorldMapLoader.TryLoad(cfg, out MapData map, out string reason), reason);

                _mapRoot = new GameObject("MV1627 map root");
                MapBuild build = MapRuntime.Build(map, _mapRoot.transform);
                _pathGo = new GameObject("MV1627 path");
                var path = _pathGo.AddComponent<BackyardPath>();
                typeof(BackyardPath).GetField("_map", NonPublicInstance).SetValue(path, map);
                typeof(BackyardPath).GetField("_build", NonPublicInstance).SetValue(path, build);
                _screenGo = new GameObject("MV1627 screen");
                _screenGo.AddComponent<MapScreen>().Open();

                Transform layer = null;
                foreach (Transform t in _screenGo.GetComponentsInChildren<Transform>(true))
                    if (t.name == "Area Labels") layer = t;
                if (layer == null) { failures.Add($"world {w}: no 'Area Labels' layer"); Cleanup(); continue; }
                if (layer.GetSiblingIndex() != layer.parent.childCount - 1)
                    failures.Add($"world {w}: Area Labels is sibling {layer.GetSiblingIndex()} of {layer.parent.childCount}, not last");

                int n = 0;
                foreach (Transform room in layer.parent)
                {
                    if (!room.name.StartsWith("Area ") || room.name == "Area Labels") continue;
                    Transform lbl = layer.Find($"Index Label {room.name}");
                    if (lbl == null) { failures.Add($"world {w}: {room.name} has no index label in the layer"); continue; }
                    n++;
                    Rect rr = WorldRect((RectTransform)room), lr = WorldRect((RectTransform)lbl);
                    const float eps = 0.01f;
                    if (lr.xMin < rr.xMin - eps || lr.yMin < rr.yMin - eps || lr.xMax > rr.xMax + eps || lr.yMax > rr.yMax + eps)
                        failures.Add($"world {w}: {room.name} label {lr} outside room {rr}");
                }
                if (n == 0) failures.Add($"world {w}: no index labels found");
                Cleanup();
            }
            Assert.IsEmpty(failures, string.Join("\n", failures));
        }

        private void Cleanup()
        {
            Object.DestroyImmediate(_screenGo); Object.DestroyImmediate(_pathGo); Object.DestroyImmediate(_mapRoot);
            _screenGo = _pathGo = _mapRoot = null;
        }
    }
}
