using NUnit.Framework;
using UnityEngine;
using MaxWorlds.VFX;

namespace MaxWorlds.Tests.EditMode
{
    /// <summary>
    /// MV-1621 (the one new test, Tier 2: resolved bone poses): the locomotion clips sampled on Max himself keep
    /// his feet pointing along the travel frame (MV-1620's Humanoid retarget splayed them outward, and
    /// Combat_Stance did the splits).
    /// </summary>
    public sealed class MV1621MaxFeetForwardTests
    {
        private static Transform FindBone(Transform root, string name)
        {
            foreach (var t in root.GetComponentsInChildren<Transform>(true))
                if (t.name == "mixamorig:" + name) return t;
            return null;
        }

        [Test]
        public void SampledFeetPointForwardAndStanceFeetStayCloseTogether()
        {
            var axes = new GameObject("MV1621-axes").transform;
            try
            {
                MaxModelRig rig = MaxModelRig.Attach(axes);
                Assert.That(rig, Is.Not.Null, "Max_rigged did not load.");
                var all = Resources.LoadAll<AnimationClip>(GestureTable.ClipsResource);
                // the clips' own skeleton (their paths start at mixamorig:Hips), placed exactly as the runtime graph does
                var prefab = Resources.Load<GameObject>("Models/Max/Max_locomotion");
                Assert.That(prefab, Is.Not.Null, "Max_locomotion did not load.");
                GameObject go = Object.Instantiate(prefab, rig.Root, false);
                go.transform.localPosition = rig.Animator.transform.localPosition;
                go.transform.localRotation = rig.Animator.transform.localRotation;
                go.transform.localScale = rig.Animator.transform.localScale;
                Transform footL = FindBone(go.transform, "LeftFoot"), footR = FindBone(go.transform, "RightFoot");
                Transform toeL = FindBone(go.transform, "LeftToeBase"), toeR = FindBone(go.transform, "RightToeBase");
                Assert.That(toeL != null && toeR != null, Is.True, "no ToeBase bones");
                Vector3 fwd = axes.forward;

                foreach (string name in new[] { "Walk_Forward_While_Shooting", "Walk_Left_with_Gun", "Walk_Right_with_Gun" })
                {
                    AnimationClip clip = System.Array.Find(all, c => c != null && c.name == name);
                    Assert.That(clip, Is.Not.Null, name + " missing");
                    Vector3 firstFoot = default; float moved = 0f;
                    foreach (float f in new[] { 0f, 0.25f, 0.5f, 0.75f })
                    {
                        clip.SampleAnimation(go, clip.length * f);
                        if (f == 0f) firstFoot = footL.position; else moved = Mathf.Max(moved, Vector3.Distance(firstFoot, footL.position));
                        foreach (var (foot, toe) in new[] { (footL, toeL), (footR, toeR) })
                        {
                            Vector3 d = toe.position - foot.position; d.y = 0f;
                            Assert.That(Vector3.Angle(d, fwd), Is.LessThanOrEqualTo(25f), $"{name} @{f} {foot.name} heading");
                        }
                    }
                    Assert.That(moved, Is.GreaterThan(0.02f), name + ": the left foot never moved, so the clip does not bind to Max's bones");
                }

                AnimationClip stance = System.Array.Find(all, c => c != null && c.name == "Combat_Stance");
                Assert.That(stance, Is.Not.Null, "Combat_Stance missing");
                foreach (float f in new[] { 0f, 0.5f })
                {
                    stance.SampleAnimation(go, stance.length * f);
                    Vector3 gap = footL.position - footR.position; gap.y = 0f;
                    Assert.That(gap.magnitude, Is.LessThanOrEqualTo(0.45f * rig.Height), $"Combat_Stance @{f} foot gap");
                }
            }
            finally { Object.DestroyImmediate(axes.gameObject); }
        }
    }
}
