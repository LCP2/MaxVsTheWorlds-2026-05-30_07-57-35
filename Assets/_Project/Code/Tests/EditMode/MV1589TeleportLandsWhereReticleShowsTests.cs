using System.Reflection;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

using MaxWorlds.Core;
using MaxWorlds.Player;
using MaxWorlds.UI;
using MaxWorlds.Weapons;

namespace MaxWorlds.Tests.EditMode
{
    /// <summary>
    /// MV-1589 (Lee): teleport "often wildly off the mark... way too far" — the reticle previewed the
    /// drag distance but the blink always went the level's full reach. Tier 2 (resolved values): drives
    /// the real press/drag/release entry points at L4 (20 m max) on open floor and asserts the landing
    /// distance AND that it equals the reticle position reported just before release.
    /// </summary>
    public sealed class MV1589TeleportLandsWhereReticleShowsTests
    {
        private static readonly Vector3 RigOrigin = new Vector3(-81344f, 0f, 49802f);

        private static void InvokeAwake(Object component) =>
            component.GetType().GetMethod("Awake", BindingFlags.NonPublic | BindingFlags.Instance)
                .Invoke(component, null);

        private static PointerEventData At(Vector2 pos) => new PointerEventData(EventSystem.current) { position = pos };

        [Test]
        public void BlinkDistanceFollowsDragAndEqualsTheReticle()
        {
            WeaponSystemState.Reset();
            DevTuning.Reset();
            foreach (string id in RigBoard.AllCategoryIds) RigState.UnlockCategory(id);
            // L4's 20 m reach (8 + 4*3) without levelling: base 20, no per-level growth.
            DevTuning.TeleportBaseDistance = 20f;
            DevTuning.TeleportDistancePerLevel = 0f;

            var max = new GameObject("MV-1589 Max", typeof(CharacterController), typeof(PlayerController));
            var cc = max.GetComponent<CharacterController>();
            cc.center = Vector3.up; cc.height = 2f; cc.radius = 0.4f;
            max.transform.position = RigOrigin;
            max.transform.forward = Vector3.forward;
            var abilities = max.GetComponent<PlayerAbilities>() ?? max.AddComponent<PlayerAbilities>();
            InvokeAwake(abilities);
            WeaponSystemState.Acquire(AbilityKind.Teleport);

            var pad = new GameObject("MV-1589 Pad", typeof(RectTransform), typeof(Image));
            var control = pad.AddComponent<TeleportJoystickControl>();
            var knob = new GameObject("MV-1589 Knob", typeof(RectTransform)).GetComponent<RectTransform>();
            control.Init(knob, max.transform, abilities);

            try
            {
                foreach (var (fraction, expected) in new[] { (0.25f, 5f), (1f, 20f) })
                {
                    typeof(PlayerAbilities).GetField("_teleportCooldown", BindingFlags.NonPublic | BindingFlags.Instance)
                        .SetValue(abilities, 0f);
                    max.transform.position = RigOrigin;
                    control.OnPointerDown(At(Vector2.zero));
                    control.OnDrag(At(new Vector2(0f, fraction * AbilityJoystickControlBase.DragRadiusPixels)));
                    Vector3 reticle = control.LandingCirclePosition;
                    control.OnPointerUp(At(Vector2.zero));

                    Vector3 landed = max.transform.position;
                    Assert.That(Vector3.Distance(landed, RigOrigin), Is.EqualTo(expected).Within(0.2f),
                        $"MV-1589: drag fraction {fraction} must blink {expected} m of a 20 m max");
                    Assert.That(Vector2.Distance(new Vector2(landed.x, landed.z), new Vector2(reticle.x, reticle.z)),
                        Is.LessThan(0.1f), $"MV-1589: landing must equal the reticle at fraction {fraction}");
                }
            }
            finally
            {
                Object.DestroyImmediate(pad);
                Object.DestroyImmediate(knob.gameObject);
                Object.DestroyImmediate(max);
                WeaponSystemState.Reset();
                DevTuning.Reset();
            }
        }
    }
}
