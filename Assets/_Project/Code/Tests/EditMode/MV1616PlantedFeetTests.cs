using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using MaxWorlds.VFX;

namespace MaxWorlds.Tests.EditMode
{
    /// <summary>
    /// MV-1616 (the one new test): Max's feet plant. Tier 2 - every number is a bone position the engine
    /// resolved after <see cref="MaxModelRig.Pose"/>. The gait is advanced at the stride frequency a
    /// ground speed implies (speed / (2 x leg length x 0.6)); a foot is "planted" while it is travelling
    /// backwards relative to the body, and over each such stance its world-space horizontal drift
    /// (body-relative foot position plus the ground the body has covered) must stay under 5 cm at 0.3,
    /// 0.6 and 1.0 of max speed. The legs are also no longer than the pre-MV-1608 body's hip-joint
    /// height to total height ratio (0.74 / 1.955).
    ///
    /// Fail-first on e558340: the stance drift is ~0.4 m there (a
    /// fixed 1.75 Hz sinusoidal swing is not tied to ground speed).
    /// </summary>
    public sealed class MV1616PlantedFeetTests
    {
        private const float MaxSpeed = 2.42f;      // PlayerController's authored walk speed, m/s
        private const float LegacyHipRatio = 0.74f / 1.955f;

        [Test]
        public void FeetStayPlantedDuringStanceAtThreeSpeedsAndTheLegsAreNoLongerThanTheOldBodys()
        {
            var axes = new GameObject("MV1616-axes").transform;
            try
            {
                MaxModelRig rig = MaxModelRig.Attach(axes);
                Assert.That(rig, Is.Not.Null, "Resources/Models/Max/Max_rigged did not load.");

                var rest = new MaxModelRig.Inputs { Speed01 = 0f, GaitPhase01 = 0f, HandTargetL = rig.HandL.position, HandTargetR = rig.HandR.position };
                rig.Pose(rest, -1f);

                float hipHeight = axes.InverseTransformPoint(rig.UpLegL.position).y;
                float reach = Vector3.Distance(axes.InverseTransformPoint(rig.UpLegL.position), axes.InverseTransformPoint(rig.FootL.position));
                float strideLength = 2f * reach * 0.6f;
                Assert.That(hipHeight / rig.Height, Is.LessThanOrEqualTo(LegacyHipRatio + 0.01f),
                    "hip-joint height / height: Max's legs are longer than the pre-MV-1608 body's");

                foreach (float s in new[] { 0.3f, 0.6f, 1f })
                {
                    float v = s * MaxSpeed;
                    float f = v / strideLength;
                    const float dt = 1f / 120f;
                    float duration = 2f / f;
                    var stances = new List<List<float[]>>[2] { new List<List<float[]>>(), new List<List<float[]>>() };
                    var prevZ = new float[2];
                    List<float[]>[] open = new List<float[]>[2];
                    float t = 0f;
                    for (float phase = 0f; t < duration; t += dt, phase += f * dt)
                    {
                        var inp = new MaxModelRig.Inputs
                        {
                            Speed01 = s, GaitPhase01 = Mathf.Repeat(phase, 1f), Time = t,
                            HandTargetL = rest.HandTargetL, HandTargetR = rest.HandTargetR,
                        };
                        rig.Pose(inp, -1f);
                        Transform[] feet = { rig.FootL, rig.FootR };
                        for (int k = 0; k < 2; k++)
                        {
                            Vector3 p = axes.InverseTransformPoint(feet[k].position);
                            bool stance = t > 0f && p.z - prevZ[k] < -1e-5f;
                            prevZ[k] = p.z;
                            if (stance)
                            {
                                if (open[k] == null) { open[k] = new List<float[]>(); stances[k].Add(open[k]); }
                                open[k].Add(new[] { p.x, p.z + v * t });   // ground frame: the body has advanced v * t along +z
                            }
                            else open[k] = null;
                        }
                    }

                    int measured = 0;
                    float worst = 0f;
                    for (int k = 0; k < 2; k++)
                        foreach (var run in stances[k])
                        {
                            if (run.Count < 6) continue;
                            measured++;
                            foreach (var a in run)
                                foreach (var b in run)
                                    worst = Mathf.Max(worst, Vector2.Distance(new Vector2(a[0], a[1]), new Vector2(b[0], b[1])));
                        }
                    Assert.That(measured, Is.GreaterThanOrEqualTo(2), $"speed {s}: fewer than two stance phases were measured");
                    Assert.That(worst, Is.LessThan(0.05f), $"speed {s} x max: a planted foot drifted {worst:F3} m over its stance");
                }
            }
            finally { Object.DestroyImmediate(axes.gameObject); }
        }
    }
}
