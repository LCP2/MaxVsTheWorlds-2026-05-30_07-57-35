using UnityEngine;
using MaxWorlds.Core;
using MaxWorlds.Rendering;
using MaxWorlds.VFX;

namespace MaxWorlds.Arena
{
    /// <summary>
    /// MV-965: dresses the shell MV-964's <see cref="MaxWorlds.Intro.WorldJoinSequence"/> already builds
    /// (the exit corridor's segments A/B/C and the World 2 arrival shell) — called right after that class
    /// builds each one, parenting every piece onto the segment root it exposes
    /// (<c>CorridorSegmentRoot</c>/<c>ArrivalRoot</c>) rather than reaching into its private geometry.
    /// MV-1126 re-authored the World 1 exit row's own garden/kerb/ramp/pipe-mouth story (segment A's
    /// garden now runs d 0-12, segment B carries the kerb/ramp/pipe-mouth ring at d 12-19) without
    /// touching the shell's own segment-root boundaries (still d 9/13) — dressing d-ranges don't have to
    /// line up with which segment root a piece is parented under.
    ///
    /// `d` is metres outward from the door mouth along the wall's own travel axis (the design image's own
    /// convention). Every position below is one of the ticket's own authored d-values, not a procedural
    /// placement — a test asserting a specific d-slice holds a dressing piece always gets the same answer.
    ///
    /// Scenery only, same contract every kit in <see cref="MaxWorlds.Rendering"/> keeps: nothing built
    /// here carries a collider (<see cref="StormdrainKit.Strip"/> strips every piece), so the 2.0 m centre
    /// lane this ticket's own AC1b checks is never touched regardless of where a piece is placed.
    /// </summary>
    public static class WorldJoinDressing
    {
        // ------------------------------------------------------------------ geometry helpers
        // Mirrors MaxWorlds.Intro.WorldJoinSequence's own private OutwardDir/AcrossDir — duplicated
        // rather than exposed, the same call StormdrainKit's own colour constants make against Arena.

        private static Vector3 OutwardDir(Wall wall) => wall switch
        {
            Wall.N => Vector3.forward,
            Wall.S => Vector3.back,
            Wall.E => Vector3.right,
            Wall.W => Vector3.left,
            _ => Vector3.forward,
        };

        private static Vector3 AcrossDir(Wall wall)
        {
            Vector3 d = OutwardDir(wall);
            return new Vector3(-d.z, 0f, d.x);
        }

        private static Vector3 At(Vector2 doorMouth, Wall wall, float along, float across, float y) =>
            new Vector3(doorMouth.x, y, doorMouth.y) + OutwardDir(wall) * along + AcrossDir(wall) * across;

        /// <summary>The ground-plane (X, Z) half of <see cref="At"/> — the world XZ point a
        /// <see cref="CityKit"/> builder taking a flat <c>Vector2</c>/<c>Rect</c> footprint wants (that
        /// kit's own header: "a Rect is a flat footprint in the ground plane"), for any <see cref="Wall"/>
        /// — <see cref="OutwardDir"/>/<see cref="AcrossDir"/> are always axis-aligned (never diagonal),
        /// so the result is always a true axis-aligned footprint regardless of which wall the corridor
        /// cuts.</summary>
        private static Vector2 Pt(Vector2 doorMouth, Wall wall, float along, float across)
        {
            Vector3 p = At(doorMouth, wall, along, across, 0f);
            return new Vector2(p.x, p.z);
        }

        /// <summary>The axis-aligned <see cref="Rect"/> footprint spanning two <see cref="Pt"/> corners —
        /// min/max rather than assuming an order, since a caller may hand either corner first.</summary>
        private static Rect FootprintRect(Vector2 doorMouth, Wall wall, float dMin, float dMax, float acrossMin, float acrossMax)
        {
            Vector2 a = Pt(doorMouth, wall, dMin, acrossMin);
            Vector2 b = Pt(doorMouth, wall, dMax, acrossMax);
            float xMin = Mathf.Min(a.x, b.x), xMax = Mathf.Max(a.x, b.x);
            float zMin = Mathf.Min(a.y, b.y), zMax = Mathf.Max(a.y, b.y);
            return new Rect(xMin, zMin, xMax - xMin, zMax - zMin);
        }

        /// <summary>A world-axis-aligned box spanning [<paramref name="dMin"/>, <paramref name="dMax"/>]
        /// outward from <paramref name="doorMouth"/>, offset <paramref name="acrossOffset"/> across it —
        /// same size formula <c>WorldJoinSequence.BuildBox</c> uses, so a piece built here always lines
        /// up with the shell it dresses regardless of which wall the transition cuts.</summary>
        private static GameObject Bar(Transform parent, string name, Vector2 doorMouth, Wall wall,
            float dMin, float dMax, float acrossOffset, float acrossSize, float height, float centerY,
            Color tone, SurfaceKind kind = SurfaceKind.Stone)
        {
            Vector3 dir = OutwardDir(wall);
            Vector3 across = AcrossDir(wall);
            float mid = (dMin + dMax) * 0.5f;
            float length = dMax - dMin;

            Vector3 center = new Vector3(doorMouth.x, centerY, doorMouth.y) + dir * mid + across * acrossOffset;
            Vector3 size = new Vector3(
                Mathf.Abs(dir.x) * length + Mathf.Abs(across.x) * acrossSize,
                height,
                Mathf.Abs(dir.z) * length + Mathf.Abs(across.z) * acrossSize);

            return StormdrainKit.Box(parent, name, center, size, tone, kind);
        }

        // ------------------------------------------------------------------ emissive materials
        // StormdrainKit.Unlit has no _EMISSION keyword (by design — a lamp LENS doesn't need one, it
        // reads as lit purely by staying unshaded). This ticket's own AC1c needs a real one, so these
        // two follow StormdrainKit's own HazardStripeMaterial idiom instead.

        private static Material _statusLampMaterial;

        private static Material EmissiveMaterial(ref Material cache, string name, Color tone, float emissiveScale)
        {
            if (cache != null) return cache;
            Shader shader = MaterialLibrary.SurfaceShader;
            if (shader == null) return null;

            var m = new Material(shader)
            {
                name = "WorldJoin_" + name,
                hideFlags = HideFlags.HideAndDontSave,
                enableInstancing = true,
            };
            if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", tone);
            if (m.HasProperty("_Color")) m.SetColor("_Color", tone);
            if (m.HasProperty("_EmissionColor")) m.SetColor("_EmissionColor", tone * emissiveScale);
            m.EnableKeyword("_EMISSION");
            m.globalIlluminationFlags = MaterialGlobalIlluminationFlags.RealtimeEmissive;

            cache = m;
            return m;
        }

        private static Material StatusLampMaterial() =>
            EmissiveMaterial(ref _statusLampMaterial, "StatusLamp", StormdrainKit.Status, 1.6f);

        /// <summary>Drops the cached materials this class owns — mirrors <see cref="StormdrainKit.Clear"/>
        /// so an EditMode run that builds the corridor repeatedly across tests never leaks one Material
        /// per run into the editor's asset-less object count.</summary>
        public static void Clear()
        {
            if (_statusLampMaterial != null)
            {
                if (Application.isPlaying) Object.Destroy(_statusLampMaterial);
                else Object.DestroyImmediate(_statusLampMaterial);
                _statusLampMaterial = null;
            }
        }

        private static GameObject StatusLamp(Transform parent, string name, Vector3 worldPos, float diameter)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            go.name = name;
            go.transform.SetParent(parent, false);
            go.transform.localPosition = worldPos;
            go.transform.localScale = Vector3.one * diameter;
            StormdrainKit.Strip(go);
            var rend = go.GetComponent<Renderer>();
            if (rend != null) rend.sharedMaterial = StatusLampMaterial();
            return go;
        }

        // ================================================================== exit side

        /// <summary>Segments A (garden), B (kerb + grate) and C (culvert) — MV-964's own three
        /// fixed-distance stretches, dressed exactly per the ticket's own d-ranges (the World 1 -> World 2
        /// row is the only one this ticket covers).</summary>
        public static void DressExit(Transform segA, Transform segB, Transform segC,
            Vector2 doorMouth, Wall wall, float wallHeight, WorldTransitionEntry entry)
        {
            if (segA != null) DressGarden(segA, doorMouth, wall);
            if (segB != null) DressKerbRampAndPipeMouth(segB, doorMouth, wall);
            if (segC != null) DressCulvertExit(segC, doorMouth, wall, wallHeight, entry.SegmentBEnd, entry.CorridorLength);
        }

        /// <summary>The World 2 arrival shell — segment C's own dressing continued (MV-965's own
        /// instruction), scaled to the shell's shorter length.</summary>
        public static void DressArrival(Transform arrivalRoot, Vector2 doorMouth, Wall wall, float wallHeight, float shellLength)
        {
            if (arrivalRoot != null) DressCulvertArrival(arrivalRoot, doorMouth, wall, wallHeight, shellLength);
        }

        // ------------------------------------------------------------------ segment A: garden (d 0-9)

        private static readonly float[] PaverD = { 1.0f, 2.5f, 4.0f, 5.5f, 7.0f, 8.5f, 10.0f, 11.3f };
        private const float BedInner = 1.0f;   // the 2.0 m centre lane's own edge
        private const float BedWidth = 0.5f;
        private const float BedAcross = BedInner + BedWidth * 0.5f;

        /// <summary>MV-1126 item 1: the garden now runs d 0-12 (was d 0-9) -- re-spaced for the 5 m
        /// width, same pavers/beds/foliage/hose-reel/pot, just carried further out to where the kerb
        /// now sits (<see cref="KerbD"/>).</summary>
        private const float GardenEndD = 12f;

        private static void DressGarden(Transform segA, Vector2 doorMouth, Wall wall)
        {
            BiomePalette yard = BiomePalette.Backyard;
            float dEnd = GardenEndD;

            foreach (float d in PaverD)
            {
                Bar(segA, $"Paver d{d:0.0}", doorMouth, wall, d - 0.45f, d + 0.45f, 0f, 0.6f,
                    0.02f, 0.01f, yard.ColorFor(SurfaceKind.Stone), SurfaceKind.Stone);
            }

            foreach (float side in new[] { 1f, -1f })
            {
                Bar(segA, side > 0 ? "Bed E" : "Bed W", doorMouth, wall, 0f, dEnd, side * BedAcross, BedWidth,
                    0.02f, 0.01f, yard.ColorFor(SurfaceKind.Dirt), SurfaceKind.Dirt);

                for (float d = 0.75f; d < dEnd; d += 1.5f)
                {
                    Vector3 at = At(doorMouth, wall, d, side * BedAcross, 0.1f);
                    BuildFoliageClump(segA, $"Foliage {(side > 0 ? "E" : "W")} d{d:0.0}", at, 0.28f, yard);
                }
            }

            // Hose reel (W side, d 3), tipped terracotta pot (E side, d 9) — both inside their own bed,
            // both under 0.6 m footprint, both scenery only.
            BuildHoseReel(segA, At(doorMouth, wall, 3f, -BedAcross, 0f), yard);
            BuildTippedPot(segA, At(doorMouth, wall, 9f, BedAcross, 0f));

            // MV-1126 item 1: "Timber fence walls" -- retint this segment's own two wall boxes (MV-964's
            // shell) onto the yard's Wood tone, the same re-skin idiom DressDeckAndWalls already uses for
            // the Reef row's "Wall 1"/"Wall 2" renderers.
            foreach (MeshRenderer r in segA.GetComponentsInChildren<MeshRenderer>(true))
            {
                if (r.transform.parent != segA) continue;
                if (r.name.Contains("Wall 1") || r.name.Contains("Wall 2"))
                    r.sharedMaterial = MaterialLibrary.Tinted(SurfaceKind.Wood, yard.ColorFor(SurfaceKind.Wood));
            }
        }

        private static void BuildFoliageClump(Transform parent, string name, Vector3 worldPos, float diameter,
            BiomePalette palette)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            go.name = name;
            go.transform.SetParent(parent, false);
            go.transform.localPosition = worldPos;
            go.transform.localScale = new Vector3(diameter, diameter * 0.8f, diameter);
            StormdrainKit.Strip(go);
            var rend = go.GetComponent<Renderer>();
            if (rend != null) rend.sharedMaterial = MaterialLibrary.Tinted(SurfaceKind.Foliage, palette.ColorFor(SurfaceKind.Foliage));
        }

        private static void BuildHoseReel(Transform parent, Vector3 at, BiomePalette yard)
        {
            var root = new GameObject("Hose Reel");
            root.transform.SetParent(parent, false);
            root.transform.localPosition = at;

            StormdrainKit.Box(root.transform, "Stand", new Vector3(0f, 0.25f, 0f), new Vector3(0.16f, 0.5f, 0.16f),
                yard.ColorFor(SurfaceKind.Wood), SurfaceKind.Wood);
            GameObject coil = StormdrainKit.Tube(root.transform, "Coil", new Vector3(0f, 0.5f, 0f), 0.2f, 0.1f,
                Quaternion.Euler(90f, 0f, 0f), yard.ColorFor(SurfaceKind.Metal));
            coil.transform.localPosition = new Vector3(0f, 0.5f, 0f);
        }

        private static readonly Color TerracottaTone = new Color(0.72f, 0.40f, 0.28f);

        private static void BuildTippedPot(Transform parent, Vector3 at)
        {
            GameObject pot = StormdrainKit.Box(parent, "Tipped Pot", at + Vector3.up * 0.12f,
                new Vector3(0.34f, 0.24f, 0.28f), TerracottaTone, SurfaceKind.Dirt);
            pot.transform.localRotation = Quaternion.Euler(0f, 20f, 32f);
        }

        // ------------------------------------------------------------------ segment B: kerb, ramp, pipe mouth (d 12-19)

        private const float KerbD = 12f;               // MV-1126: "the lawn stops at a concrete kerb" -- the one event.
        private const float RampStartD = 12f;
        private const float RampEndD = 18f;

        /// <summary>MV-1126 fallback (see the ticket's own escape hatch and the PR comment): the floor
        /// is NOT actually lowered 1.5 m this ticket -- lowering segment C's real floor collider would
        /// mean reworking <see cref="MaxWorlds.Intro.WorldJoinSequence"/>'s own shell-building code
        /// (bank heights, wall heights, every other row/segment that shares it), far outside this
        /// ticket's tight slice. Instead this draws a shallow visual wedge, "no higher than a step," on
        /// the existing flat floor -- AC1a's "equal" branch applies, not its "1.5 m lower" branch.</summary>
        private const float RampDropFallback = 0.3f;
        private const float RampThickness = 0.15f;

        private const float PipeMouthStartD = 18f;
        private const float PipeMouthEndD = 19f;
        private const float PipeMouthOuterDiameter = 5f;
        private const float PipeMouthRingWidth = 0.4f;    // radial thickness -- "a thick concrete ring"
        private const float PipeMouthRingDepth = 0.45f;   // extrusion depth along the ring's own normal
        private const float PipeMouthLeanDeg = 35f;       // ticket item 4: "leaning back about 35 degrees"

        private static void DressKerbRampAndPipeMouth(Transform segB, Vector2 doorMouth, Wall wall)
        {
            Bar(segB, "Kerb Band", doorMouth, wall, KerbD, KerbD + 0.25f, 0f, 3.0f,
                0.12f, 0.06f, StormdrainKit.KerbConcrete);

            BuildRamp(segB, doorMouth, wall);
            BuildPipeMouthRing(segB, doorMouth, wall);
        }

        /// <summary>MV-1126 item 3: a shallow visual ramp down into the drain -- a thin tilted slab,
        /// dressing only (no collider: the real floor underneath stays flat per the fallback above, so
        /// this never risks the AC1c sweep or the fall safety net's margin), with a sludge-green trickle
        /// down its centre.</summary>
        private static void BuildRamp(Transform parent, Vector2 doorMouth, Wall wall)
        {
            float run = RampEndD - RampStartD;
            float thetaRad = Mathf.Atan2(RampDropFallback, run);
            float thetaDeg = thetaRad * Mathf.Rad2Deg;
            float slopeLen = Mathf.Sqrt(run * run + RampDropFallback * RampDropFallback);

            float midD = (RampStartD + RampEndD) * 0.5f;
            float dropMid = RampDropFallback * 0.5f;
            float halfT = RampThickness * 0.5f;

            Vector3 center = At(doorMouth, wall, midD - halfT * Mathf.Sin(thetaRad), 0f,
                -(dropMid + halfT * Mathf.Cos(thetaRad)));

            Vector3 size = new Vector3(4.6f, RampThickness, slopeLen);
            GameObject ramp = StormdrainKit.Box(parent, "Ramp", center, size, StormdrainKit.KerbConcrete);
            ramp.transform.localRotation = Quaternion.LookRotation(OutwardDir(wall), Vector3.up) * Quaternion.Euler(thetaDeg, 0f, 0f);

            Bar(parent, "Ramp Sludge Trickle", doorMouth, wall, RampStartD, RampEndD, 0f, 0.5f, 0.03f,
                -(dropMid + 0.02f), StormdrainKit.Sludge, SurfaceKind.Foliage);
        }

        /// <summary>MV-1126 item 4: the pipe-mouth headwall, reduced to the ring itself (BUILD MODE:
        /// INDICATIVE -- the image is reference, not spec; a separate solid headwall slab was dropped so
        /// the opening stays genuinely open, matching the ticket's own "nothing may hide him for more
        /// than 2 m of travel"). A real <see cref="CharacterMeshes.Ring"/> mesh, standing to face
        /// outward along the corridor and leaning back <see cref="PipeMouthLeanDeg"/>, no collider
        /// (dressing only -- Max simply walks through the opening).</summary>
        private static void BuildPipeMouthRing(Transform parent, Vector2 doorMouth, Wall wall)
        {
            float midD = (PipeMouthStartD + PipeMouthEndD) * 0.5f;
            float outerRadius = PipeMouthOuterDiameter * 0.5f;
            float innerRadius = outerRadius - PipeMouthRingWidth;

            Vector3 pos = At(doorMouth, wall, midD, 0f, outerRadius);

            var go = new GameObject("Pipe Mouth Ring");
            go.transform.SetParent(parent, false);
            go.transform.localPosition = pos;
            go.transform.localRotation = Quaternion.LookRotation(OutwardDir(wall), Vector3.up)
                * Quaternion.Euler(90f + PipeMouthLeanDeg, 0f, 0f);
            go.AddComponent<MeshFilter>().sharedMesh = CharacterMeshes.Ring(innerRadius, outerRadius, PipeMouthRingDepth, 28);
            var rend = go.AddComponent<MeshRenderer>();
            rend.sharedMaterial = MaterialLibrary.Tinted(SurfaceKind.Stone, StormdrainKit.Rust * 0.6f + StormdrainKit.KerbConcrete * 0.4f);
        }

        // ------------------------------------------------------------------ segment C: culvert (d 13-30)

        private static void DressCulvertExit(Transform segC, Vector2 doorMouth, Wall wall, float wallHeight,
            float dStart, float dEnd)
        {
            DressBaysAndJoints(segC, doorMouth, wall, dStart, dEnd);
            DressSludgeTrickle(segC, doorMouth, wall, 15f, dEnd);
            DressRustPipe(segC, doorMouth, wall, wallHeight, 14f, dEnd);
            // MV-1126: one more lamp near the far door (d 29.5) than MV-965 originally authored --
            // removing the portal spill below leaves MV965's own last 4 m window [29, 30) with nothing
            // emissive in it otherwise.
            DressStatusLamps(segC, doorMouth, wall, new[] { 16f, 20f, 24f, 28f, 29.5f });
            // MV-1126 (AC1e): the portal spill is removed -- a "leaving World 2" violet glow doesn't
            // belong on a storm-drain pipe mouth. DressPortalSpill/PortalSpillMaterial are deleted.
        }

        /// <summary>The arrival shell (MV-964 4.7): shorter, but the same culvert language — bays/joints
        /// on a 2 m pitch, a sludge trickle its whole length, the rust pipe and its collars, and a couple
        /// of status lamps. No portal spill (that reads as "leaving World 2", not "arriving in it") and no
        /// AC1c emission-window requirement here — this shell isn't segment C.</summary>
        private static void DressCulvertArrival(Transform arrivalRoot, Vector2 doorMouth, Wall wall, float wallHeight,
            float length)
        {
            DressBaysAndJoints(arrivalRoot, doorMouth, wall, 0f, length);
            DressSludgeTrickle(arrivalRoot, doorMouth, wall, 0f, length);
            DressRustPipe(arrivalRoot, doorMouth, wall, wallHeight, 0f, length);

            var lamps = new System.Collections.Generic.List<float>();
            for (float d = length * 0.3f; d < length; d += length * 0.4f) lamps.Add(d);
            DressStatusLamps(arrivalRoot, doorMouth, wall, lamps.ToArray());
        }

        // MV-1557: floor dressing layers must each sit >= 0.01 m clear of the one below, or they z-fight
        // when the camera moves. Floor top 0 < bay top +0.012 < trickle top +0.024 < lips top +0.036 < chevron top +0.05.
        private const float BayCenterY = -0.038f;   // 0.1 m box -> top +0.012

        private static void DressBaysAndJoints(Transform parent, Vector2 doorMouth, Wall wall, float dStart, float dEnd)
        {
            const float pitch = 2f;
            const float inset = 0.2f;
            int i = 0;
            for (float d = dStart + pitch; d < dEnd; d += pitch, i++)
            {
                float bayMid = d - pitch * 0.5f;
                Color tone = (i % 3 == 0) ? StormdrainKit.GroundDry : (i % 3 == 1) ? StormdrainKit.GroundAccent : StormdrainKit.GroundBase;
                Bar(parent, $"Bay{i}", doorMouth, wall, bayMid - (pitch - inset) * 0.5f, bayMid + (pitch - inset) * 0.5f,
                    0f, 3f - inset, 0.1f, BayCenterY, tone);
                Bar(parent, $"Joint{i}", doorMouth, wall, d - 0.035f, d + 0.035f, 0f, 3f,
                    0.05f, -0.06f, StormdrainKit.PanelJoint);
            }
        }

        private static readonly Color SludgeChevron = StormdrainKit.SludgeBright;

        private static void DressSludgeTrickle(Transform parent, Vector2 doorMouth, Wall wall, float dStart, float dEnd)
        {
            if (dEnd - dStart < 0.5f) return;

            Bar(parent, "Sludge Trickle", doorMouth, wall, dStart, dEnd, 0f, 0.5f, 0.05f, -0.001f, StormdrainKit.Sludge, SurfaceKind.Foliage);
            Bar(parent, "Sludge Lip A", doorMouth, wall, dStart, dEnd, 0.27f, 0.06f, 0.05f, 0.011f, StormdrainKit.SludgeBright, SurfaceKind.Foliage);
            Bar(parent, "Sludge Lip B", doorMouth, wall, dStart, dEnd, -0.27f, 0.06f, 0.05f, 0.011f, StormdrainKit.SludgeBright, SurfaceKind.Foliage);

            int i = 0;
            for (float d = dStart + 2f; d < dEnd; d += 2f, i++)
            {
                GameObject chevron = Bar(parent, $"Sludge Chevron{i}", doorMouth, wall, d - 0.15f, d + 0.15f, 0f, 0.4f,
                    0.04f, 0.03f, SludgeChevron, SurfaceKind.Foliage);
                chevron.transform.localRotation = Quaternion.Euler(0f, 45f, 0f);
            }
        }

        private const float PipeAcross = -1.3f;

        private static void DressRustPipe(Transform parent, Vector2 doorMouth, Wall wall, float wallHeight,
            float dStart, float dEnd)
        {
            if (dEnd - dStart < 1f) return;

            float mid = (dStart + dEnd) * 0.5f;
            float length = dEnd - dStart;
            float y = 0.6f * wallHeight;
            Vector3 dir = OutwardDir(wall);
            Vector3 across = AcrossDir(wall);
            Quaternion lie = Quaternion.LookRotation(dir, Vector3.up) * Quaternion.Euler(90f, 0f, 0f);

            Vector3 pipeCenter = new Vector3(doorMouth.x, y, doorMouth.y) + dir * mid + across * PipeAcross;
            StormdrainKit.Tube(parent, "Rust Pipe", pipeCenter, 0.15f, length, lie, StormdrainKit.Rust);

            for (float d = dStart; d <= dEnd + 0.01f; d += 3f)
            {
                Vector3 at = new Vector3(doorMouth.x, y, doorMouth.y) + dir * d + across * PipeAcross;
                StormdrainKit.Tube(parent, $"Rust Collar d{d:0.0}", at, 0.2f, 0.2f, lie, StormdrainKit.RustDark);
            }
        }

        private static void DressStatusLamps(Transform parent, Vector2 doorMouth, Wall wall, float[] ds)
        {
            foreach (float d in ds)
            {
                Vector3 at = At(doorMouth, wall, d, 1.35f, 0.9f);
                StatusLamp(parent, $"Status Lamp d{d:0.0}", at, 0.2f);
            }
        }

        // ================================================================== World 2 -> World 3 (MV-967)
        //
        // "The Outfall Breach": segment A (outfall, d 0-10, Stormdrain flavoured), segment B (breach,
        // d 10-16, the hull tearing through), segment C (hull, d 16-30, full Reef dressing), and the
        // World 3 arrival shell (segment C's dressing continued, scaled to its own shorter length). The
        // exit wall for this row is always E and the arrival wall always W (WorldTransitions.For(1)), so
        // AcrossDir's own +Z result for one and -Z for the other are exactly opposite — NorthSign below
        // corrects for that so "north" always means the design image's own top-of-plan wall (+Z) on
        // either side of the transition.

        private static float NorthSign(Wall wall) => AcrossDir(wall).z >= 0f ? 1f : -1f;

        // MV-1473: the City -> Reef exit corridor v2. The street slopes down to the waterfront as ONE
        // run: every element blends into the next by fraction of the corridor length (the floor and
        // walls themselves are built by WorldJoinSequence.BuildContinuousCityReefShell; this adds the
        // dressing on top). The three segment hosts are only parents (thirds); nothing here is sectional.
        private static readonly Color GantryBollard = new Color(0.16f, 0.20f, 0.22f);
        private static readonly Color GratingBar = new Color(0.07f, 0.10f, 0.12f);
        private static readonly Color PlankGap = new Color(0.12f, 0.08f, 0.05f);
        private static readonly Color PavingJoint = new Color(0.24f, 0.22f, 0.20f);
        private static readonly Color RailSteel = new Color(0.55f, 0.58f, 0.58f);
        private static readonly Color HatchTeal = new Color(0.30f, 0.85f, 0.88f);
        private static readonly Color HatchFrame = new Color(0.10f, 0.22f, 0.26f);

        /// <summary>Spacing of the corridor's light posts (m); they alternate sides, so there is always a post within this of any point.</summary>
        public const float ReefCorridorLampPitch = 3.75f;
        /// <summary>Fraction of the corridor length where the south sea railing begins.</summary>
        public const float ReefRailStart = 0.40f;

        public static void DressExitReef(Transform segA, Transform segB, Transform segC,
            Vector2 doorMouth, Wall wall, float wallHeight, WorldTransitionEntry entry)
        {
            float length = entry.CorridorLength;
            float third = length / 3f;
            Transform[] hosts = { segA, segB, segC };
            Transform HostAt(float d) => hosts[Mathf.Clamp(Mathf.FloorToInt(d / third), 0, 2)] ?? segA ?? segB ?? segC;
            if (segA == null && segB == null && segC == null) return;

            float halfWidth = WorldTransitionEntry.CorridorWidth * 0.5f;
            float width = WorldTransitionEntry.CorridorWidth;
            Vector3 dir = OutwardDir(wall);
            Quaternion lie = Quaternion.LookRotation(dir, Vector3.up) * Quaternion.Euler(90f, 0f, 0f);

            // --- street: pavements and a kerb to 30%, then kerbs and lane paint fade out by 42% ---
            float streetEnd = 0.30f * length;
            DressCityStreetStrip(HostAt(1f), doorMouth, wall, 0f, streetEnd);
            CityKit.BuildDashedLine(HostAt(1f), Pt(doorMouth, wall, 0.5f, 0f), Pt(doorMouth, wall, streetEnd, 0f), 1.2f, 1.0f, 0.14f);
            float[] fade = { 1.2f, 0.9f, 0.5f };
            float fd = streetEnd + 0.6f;
            foreach (float len in fade)
            {
                if (fd + len > 0.42f * length) break;
                Transform h = HostAt(fd);
                foreach (float side in new[] { 1f, -1f })
                    CityKit.BuildKerbLine(h, Pt(doorMouth, wall, fd, side * 0.9f), Pt(doorMouth, wall, fd + len, side * 0.9f));
                CityKit.BuildDashedLine(h, Pt(doorMouth, wall, fd, 0f), Pt(doorMouth, wall, fd + len, 0f), len, 0.1f, 0.14f);
                fd += len + 0.6f;
            }

            // --- floor joints that follow the material: paving slabs, plank gaps, grating bars ---
            for (float d = 0.28f * length; d < 0.46f * length; d += 1f)
                Bar(HostAt(d), $"Paving Joint d{d:0.0}", doorMouth, wall, d - 0.02f, d + 0.02f, 0f, width - 0.1f, 0.012f, 0.006f, PavingJoint, SurfaceKind.Stone);
            for (float d = 0.62f * length; d < 0.76f * length; d += 0.5f)
                Bar(HostAt(d), $"Plank Gap d{d:0.0}", doorMouth, wall, d - 0.015f, d + 0.015f, 0f, width - 0.1f, 0.012f, 0.006f, PlankGap, SurfaceKind.Wood);
            for (float d = 0.80f * length; d < length; d += 0.5f)
                Bar(HostAt(d), $"Grating Bar d{d:0.0}", doorMouth, wall, d - 0.04f, d + 0.04f, 0f, width - 0.1f, 0.014f, 0.007f, GratingBar, SurfaceKind.Metal);

            // --- north steel bulkhead ribs (55-85%) ---
            for (float d = 0.57f * length; d < 0.85f * length; d += 2f)
                Bar(HostAt(d), $"Bulkhead Rib d{d:0.0}", doorMouth, wall, d - 0.06f, d + 0.06f, halfWidth - 0.05f, 0.1f, wallHeight * 0.9f, wallHeight * 0.45f,
                    new Color(0.13f, 0.20f, 0.23f), SurfaceKind.Metal);

            // --- south sea railing (top rail, posts, bollards from 52%) with a collider: Max cannot leave ---
            float railAcross = -(halfWidth - 0.12f);
            float r0 = ReefRailStart * length;
            for (float d = r0; d < length - 0.01f; d += 1.5f)
            {
                float seg = Mathf.Min(1.5f, length - d);
                Transform h = HostAt(d);
                var rail = StormdrainKit.Tube(h, $"Sea Railing Rail d{d:0.0}", At(doorMouth, wall, d + seg * 0.5f, railAcross, 1.0f), 0.035f, seg, lie, RailSteel);
                rail.AddComponent<BoxCollider>();
                var post = StormdrainKit.AddMeshPart(h, $"Sea Railing Post d{d:0.0}", CharacterMeshes.Beam(1.0f, 0.05f, 0.04f),
                    At(doorMouth, wall, d, railAcross, 0.5f), SurfaceKind.Metal, RailSteel);
                post.AddComponent<BoxCollider>();
            }
            for (float d = 0.52f * length; d <= length - 0.5f; d += 3f)
                StormdrainKit.AddMeshPart(HostAt(d), $"Sea Bollard d{d:0.0}", CharacterMeshes.Beam(0.7f, 0.13f, 0.1f),
                    At(doorMouth, wall, d, -(halfWidth - 0.35f), 0.35f), SurfaceKind.Metal, GantryBollard);

            // --- light posts, alternating sides, overlapping pools, colour drifting with the key light ---
            int lampIndex = 0;
            for (float d = 1.5f; d < length - 0.5f; d += ReefCorridorLampPitch, lampIndex++)
            {
                float u = d / length;
                float side = lampIndex % 2 == 0 ? -1f : 1f;
                Vector3 across = AcrossDir(wall);
                Transform h = HostAt(d);
                Vector3 foot = At(doorMouth, wall, d, side * (halfWidth - 0.2f), 0f);
                if (u < 0.38f)
                {
                    GameObject lamp = CityKit.BuildStreetLamp(h, foot, -side * across, StreetLampHeight, StreetLampArmLength);
                    lamp.name = $"Corridor Lamp d{d:0.0}";
                }
                else
                {
                    Color tone = MaxWorlds.Intro.WorldJoinSequence.CityReefKeyColor(u);
                    bool gantry = u >= 0.75f;
                    float mast = gantry ? 3.6f : 3.0f;
                    var root = new GameObject($"Corridor Lamp d{d:0.0}");
                    root.transform.SetParent(h, false);
                    StormdrainKit.AddMeshPart(root.transform, "Post", CharacterMeshes.Beam(mast, 0.07f, 0.05f),
                        foot + Vector3.up * (mast * 0.5f), SurfaceKind.Metal, new Color(0.10f, 0.12f, 0.14f));
                    Vector3 head = foot + Vector3.up * mast - side * across * 0.5f;
                    var lens = StormdrainKit.AddMeshPart(root.transform, gantry ? "Gantry Light" : "Harbour Lantern", CharacterMeshes.Sphere(),
                        head, SurfaceKind.Metal, tone);
                    lens.transform.localScale = gantry ? new Vector3(0.34f, 0.14f, 0.34f) : Vector3.one * 0.3f;
                    lens.GetComponent<Renderer>().sharedMaterial = StormdrainKit.Unlit(tone, gantry ? "GantryLight" : "HarbourLantern");
                    CityKit.BuildSoftPool(root.transform, new Vector3(foot.x, 0f, foot.z) - side * across * 0.6f, CityKit.LampPoolRadius, tone);
                    StormdrainKit.Strip(root);
                }
            }

            // --- the Reef's round hull hatch, framing the far end: a ring and a teal glow disc ---
            Transform end = hosts[2] ?? segA ?? segB;
            Vector3 hatchAt = At(doorMouth, wall, length - 0.06f, 0f, Mathf.Min(wallHeight * 0.5f, 1.4f));
            float hatchR = Mathf.Min(halfWidth, wallHeight * 0.5f) - 0.05f;
            var ring = StormdrainKit.AddMeshPart(end, "Reef Hatch Frame", CharacterMeshes.Ring(hatchR - 0.18f, hatchR, 0.12f, 32),
                hatchAt, SurfaceKind.Metal, HatchFrame);
            ring.transform.localRotation = Quaternion.FromToRotation(Vector3.up, dir);
            StormdrainKit.Glow(end, "Reef Hatch Glow", hatchAt - dir * 0.02f, Vector3.one * ((hatchR - 0.18f) * 2f),
                Quaternion.LookRotation(dir, Vector3.up), HatchTeal);
        }

        /// <summary>The World 3 arrival shell — segment C's own hull dressing continued (MV-967's own
        /// instruction), scaled to the shell's shorter length.</summary>
        public static void DressArrivalReef(Transform arrivalRoot, Vector2 doorMouth, Wall wall, float wallHeight, float shellLength)
        {
            if (arrivalRoot != null) DressHullSegment(arrivalRoot, doorMouth, wall, wallHeight, 0f, shellLength, isArrival: true);
        }

        // ------------------------------------------------------------------ segment A: outfall (d 0-10)

        private static void DressOutfall(Transform segA, Vector2 doorMouth, Wall wall, float wallHeight, float dEnd)
        {
            DressBaysAndJoints(segA, doorMouth, wall, 0f, dEnd);

            float north = NorthSign(wall);
            float halfWidth = WorldTransitionEntry.CorridorWidth * 0.5f;

            // Two flush standing-water pools, as drawn.
            Bar(segA, "Outfall Pool A", doorMouth, wall, 2.0f, 5.0f, north * 0.15f, 2.0f, 0.03f, 0.015f,
                StormdrainKit.StandingWater, SurfaceKind.Foliage);
            Bar(segA, "Outfall Pool B", doorMouth, wall, 6.0f, 8.0f, -north * 0.15f, 1.6f, 0.03f, 0.015f,
                StormdrainKit.StandingWater, SurfaceKind.Foliage);

            // A sludge channel along the N wall base.
            float wallHug = halfWidth - 0.225f;
            Bar(segA, "Outfall Sludge Channel", doorMouth, wall, 0f, dEnd, north * wallHug, 0.45f, 0.03f, 0.015f,
                StormdrainKit.Sludge, SurfaceKind.Foliage);

            // Rust pipe along the N wall at 0.6 x wallHeight, with RustDark collars every 3 m.
            DressOutfallPipe(segA, doorMouth, wall, wallHeight, north, dEnd);

            // Valve wheel on the N wall at d 6.
            BuildValveWheel(segA, doorMouth, wall, 6f, 0.6f * wallHeight, north);

            // Hazard striping on both door jambs at d 0.
            BuildJambStripes(segA, doorMouth, wall);
        }

        private static void DressOutfallPipe(Transform segA, Vector2 doorMouth, Wall wall, float wallHeight,
            float north, float dEnd)
        {
            float halfWidth = WorldTransitionEntry.CorridorWidth * 0.5f;
            float y = 0.6f * wallHeight;
            float acrossOffset = north * (halfWidth - 0.35f);
            Vector3 dir = OutwardDir(wall);
            Vector3 across = AcrossDir(wall);
            Quaternion lie = Quaternion.LookRotation(dir, Vector3.up) * Quaternion.Euler(90f, 0f, 0f);

            Vector3 pipeCenter = new Vector3(doorMouth.x, y, doorMouth.y) + dir * (dEnd * 0.5f) + across * acrossOffset;
            StormdrainKit.Tube(segA, "Outfall Rust Pipe", pipeCenter, 0.15f, dEnd, lie, StormdrainKit.Rust);

            for (float d = 0f; d <= dEnd + 0.01f; d += 3f)
            {
                Vector3 at = new Vector3(doorMouth.x, y, doorMouth.y) + dir * d + across * acrossOffset;
                StormdrainKit.Tube(segA, $"Outfall Rust Collar d{d:0.0}", at, 0.2f, 0.2f, lie, StormdrainKit.RustDark);
            }
        }

        private static void BuildValveWheel(Transform segA, Vector2 doorMouth, Wall wall, float d, float y, float north)
        {
            float halfWidth = WorldTransitionEntry.CorridorWidth * 0.5f;
            Vector3 across = AcrossDir(wall);
            Vector3 intoRoom = -north * across;
            Vector3 pos = At(doorMouth, wall, d, north * (halfWidth - 0.02f), y);
            Quaternion rot = Quaternion.LookRotation(intoRoom, Vector3.up) * Quaternion.Euler(90f, 0f, 0f);
            StormdrainKit.Tube(segA, $"Valve Wheel d{d:0.0}", pos, 0.28f, 0.06f, rot, StormdrainKit.Rust);
        }

        private static void BuildJambStripes(Transform segA, Vector2 doorMouth, Wall wall)
        {
            float halfWidth = WorldTransitionEntry.CorridorWidth * 0.5f;
            Vector3 across = AcrossDir(wall);
            Vector3 baseCentre = new Vector3(doorMouth.x, 0.02f, doorMouth.y) + OutwardDir(wall) * 0.2f;
            StormdrainKit.BuildHazardBanding(segA, baseCentre + across * (halfWidth - 0.3f), 0.5f, 0.06f, alongX: false, depth: 0.5f);
            StormdrainKit.BuildHazardBanding(segA, baseCentre - across * (halfWidth - 0.3f), 0.5f, 0.06f, alongX: false, depth: 0.5f);
        }

        // ------------------------------------------------------------------ segment B: breach (d 10-16)

        private static void DressBreach(Transform segB, Vector2 doorMouth, Wall wall, float wallHeight,
            float dStart, float dEnd)
        {
            float north = NorthSign(wall);
            float halfWidth = WorldTransitionEntry.CorridorWidth * 0.5f;

            // The floor tone goes from Stormdrain ground to StandingWater across the segment.
            Bar(segB, "Breach Floor Sheen", doorMouth, wall, dStart, dEnd, 0f, 2.6f, 0.02f, 0.005f,
                Color.Lerp(StormdrainKit.GroundBase, StormdrainKit.StandingWater, 0.6f), SurfaceKind.Foliage);

            // Crack lines radiating across the floor from d 10.4 to d 13.8.
            float[] crackD = { 10.4f, 11.5f, 12.4f, 13.2f, 13.8f };
            float[] crackAcross = { 0.0f, 0.85f, -0.9f, 0.55f, -0.35f };
            for (int i = 0; i < crackD.Length; i++)
            {
                Vector3 at = At(doorMouth, wall, crackD[i], crackAcross[i], 0f);
                StormdrainKit.BuildCrack(segB, at, crackD[i] * 0.37f + i);
            }

            // A ReefShipWall hull plate jammed diagonally through the N wall, with a ReefCircuitCyan
            // seam along it — stays inside the wall band, never the 2.0 m centre lane.
            float plateD = 13f;   // centred in the ticket's own d 11-15 span, regardless of segment bounds
            Vector3 dir = OutwardDir(wall);
            Vector3 across = AcrossDir(wall);
            Vector3 plateCenter = new Vector3(doorMouth.x, wallHeight * 0.5f, doorMouth.y)
                + dir * plateD + across * (north * (halfWidth - 0.15f));

            GameObject plate = GameObject.CreatePrimitive(PrimitiveType.Cube);
            plate.name = "Hull Breach Plate";
            plate.transform.SetParent(segB, false);
            plate.transform.position = plateCenter;
            plate.transform.rotation = Quaternion.Euler(0f, 18f, 0f);
            plate.transform.localScale = new Vector3(4f, wallHeight * 0.8f, 0.4f);
            StormdrainKit.Strip(plate);
            var plateRend = plate.GetComponent<MeshRenderer>();
            if (plateRend != null) plateRend.sharedMaterial = WorldMaterials.M_ShipWall;

            GameObject seam = GameObject.CreatePrimitive(PrimitiveType.Cube);
            seam.name = "Hull Breach Seam";
            seam.transform.SetParent(segB, false);
            seam.transform.position = plateCenter + Vector3.up * (wallHeight * 0.22f) + across * (north * 0.05f);
            seam.transform.rotation = plate.transform.rotation;
            seam.transform.localScale = new Vector3(3.6f, 0.08f, 0.05f);
            StormdrainKit.Strip(seam);
            var seamRend = seam.GetComponent<MeshRenderer>();
            if (seamRend != null) seamRend.sharedMaterial = WorldMaterials.M_Circuit_Cyan;

            // The first ReefBioGlow growth, emissive, on the concrete floor.
            float[] glowD = { 12f, 13f, 14f };
            float[] glowAcross = { 0.7f, -0.6f, 0.5f };
            for (int i = 0; i < glowD.Length; i++)
                BuildBioGlow(segB, $"Bio Glow d{glowD[i]:0.0}", At(doorMouth, wall, glowD[i], glowAcross[i], 0.08f), 0.22f);
        }

        private static GameObject BuildBioGlow(Transform parent, string name, Vector3 pos, float diameter)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            go.name = name;
            go.transform.SetParent(parent, false);
            go.transform.localPosition = pos;
            go.transform.localScale = Vector3.one * diameter;
            StormdrainKit.Strip(go);
            var rend = go.GetComponent<Renderer>();
            if (rend != null) rend.sharedMaterial = WorldMaterials.M_BioGlow;
            return go;
        }

        // ------------------------------------------------------------------ segment C: hull (d 16-30)
        // and the World 3 arrival shell (segment C's own dressing, continued and scaled).

        private static void DressHullSegment(Transform host, Vector2 doorMouth, Wall wall, float wallHeight,
            float dStart, float dEnd, bool isArrival)
        {
            DressDeckAndWalls(host, doorMouth, wall, dStart, dEnd);
            DressHullStripLights(host, doorMouth, wall, dStart, dEnd);

            float span = dEnd - dStart;
            if (isArrival)
            {
                DressObservationWindows(host, doorMouth, wall, wallHeight, new[] { dStart + span * 0.5f });
                DressAccentLamps(host, doorMouth, wall, wallHeight, new[] { dStart + span * 0.3f, dStart + span * 0.7f });
                DressHullBioGlow(host, doorMouth, wall, new[] { dStart + span * 0.2f, dStart + span * 0.5f, dStart + span * 0.8f });
            }
            else
            {
                DressObservationWindows(host, doorMouth, wall, wallHeight, new[] { 19f, 25f });
                DressAccentLamps(host, doorMouth, wall, wallHeight, new[] { 18f, 22f, 26f });
                DressHullBioGlow(host, doorMouth, wall, new[] { 17.2f, 20.8f, 23.5f, 27.4f, 28.8f });
            }
        }

        /// <summary>Re-skins the shell's own floor and walls with the ReefShipFloor/ReefShipWall
        /// materials, and lays a 1 m seam grid plus one centreline seam on the deck plate.</summary>
        private static void DressDeckAndWalls(Transform host, Vector2 doorMouth, Wall wall, float dStart, float dEnd)
        {
            foreach (MeshRenderer r in host.GetComponentsInChildren<MeshRenderer>(true))
            {
                if (r.transform.parent != host) continue;   // the shell's own Floor/Wall boxes only
                if (r.name.EndsWith("Floor")) r.sharedMaterial = WorldMaterials.M_ShipFloor;
                else if (r.name.Contains("Wall 1") || r.name.Contains("Wall 2")) r.sharedMaterial = WorldMaterials.M_ShipWall;
            }

            Bar(host, "Deck Centerline Seam", doorMouth, wall, dStart, dEnd, 0f, 0.06f, 0.02f, -0.015f, WorldMaterials.ReefMetalDark);
            for (float d = dStart + 1f; d < dEnd; d += 1f)
                Bar(host, $"Deck Seam d{d:0.0}", doorMouth, wall, d - 0.03f, d + 0.03f, 0f, 2.8f, 0.02f, -0.02f, WorldMaterials.ReefMetalDark);
        }

        /// <summary>ReefKit.DressHull-style base strip lights along both walls, built in contiguous 2 m
        /// chunks (not one long bar per wall) so every 3 m slice AND every 4 m emission window has its
        /// own renderer — AC1a and AC1c both read a renderer's own bounds, not a shared one spanning the
        /// whole segment.</summary>
        private static void DressHullStripLights(Transform host, Vector2 doorMouth, Wall wall, float dStart, float dEnd)
        {
            const float pitch = 2f;
            float north = NorthSign(wall);
            float halfWidth = WorldTransitionEntry.CorridorWidth * 0.5f;
            float wallHug = halfWidth - 0.08f;

            for (float d = dStart; d < dEnd; d += pitch)
            {
                float segEnd = Mathf.Min(d + pitch, dEnd);
                foreach (float side in new[] { north, -north })
                {
                    string label = side > 0f ? "N" : "S";
                    GameObject strip = Bar(host, $"Hull Strip {label} d{d:0.0}", doorMouth, wall, d, segEnd,
                        side * wallHug, 0.12f, 0.1f, 0.05f, WorldMaterials.ReefCircuitCyan);
                    var rend = strip.GetComponent<Renderer>();
                    if (rend != null) rend.sharedMaterial = WorldMaterials.M_Circuit_Cyan;
                }
            }
        }

        /// <summary>Observation windows on the N wall only, 2.5 m wide, 0.25-0.85 x wallHeight, each with
        /// its own ocean backdrop behind it (ReefKit.BuildObservationWindow + BuildOceanBackdrop).</summary>
        private static void DressObservationWindows(Transform host, Vector2 doorMouth, Wall wall, float wallHeight, float[] ds)
        {
            float north = NorthSign(wall);
            float halfWidth = WorldTransitionEntry.CorridorWidth * 0.5f;
            float yMin = 0.25f * wallHeight;
            float yMax = 0.85f * wallHeight;
            float yMid = (yMin + yMax) * 0.5f;
            float height = yMax - yMin;

            foreach (float d in ds)
            {
                Vector3 pos = At(doorMouth, wall, d, north * (halfWidth + 0.02f), yMid);
                GameObject window = ReefKit.BuildObservationWindow(host, pos, new Vector3(2.5f, height, 0.1f));

                // MV-1171: BuildOceanBackdrop's own four layers are authored at a flat local scale (6x3)
                // against an UNSCALED parent (MV713ReefKitTests' own fixture) -- parenting straight onto
                // the window above would hand them the window's own non-uniform (2.5, height, 0.1) local
                // scale instead, ballooning each layer to world-space (15, ~5.4, 0.1) and lifting it well
                // above the window itself: the cyan slab Lee saw hanging over the whole corridor. A plain
                // anchor at the window's own world position, with no scale of its own, is what the
                // backdrop actually expects.
                var backdropAnchor = new GameObject("Ocean Backdrop Anchor");
                backdropAnchor.transform.SetParent(host, false);
                backdropAnchor.transform.position = window.transform.position;
                ReefKit.BuildOceanBackdrop(backdropAnchor.transform);
            }
        }

        /// <summary>ReefCircuitPurple accent lamps at the S wall top — the S wall carries nothing taller
        /// than 0.2 x wallHeight above its own top edge, so these sit just under it, never above.</summary>
        private static void DressAccentLamps(Transform host, Vector2 doorMouth, Wall wall, float wallHeight, float[] ds)
        {
            float north = NorthSign(wall);
            float halfWidth = WorldTransitionEntry.CorridorWidth * 0.5f;
            float y = wallHeight * 0.92f;

            foreach (float d in ds)
            {
                Vector3 pos = At(doorMouth, wall, d, -north * (halfWidth - 0.05f), y);
                var go = GameObject.CreatePrimitive(PrimitiveType.Sphere);
                go.name = $"Accent Lamp d{d:0.0}";
                go.transform.SetParent(host, false);
                go.transform.localPosition = pos;
                go.transform.localScale = Vector3.one * 0.2f;
                StormdrainKit.Strip(go);
                var rend = go.GetComponent<Renderer>();
                if (rend != null) rend.sharedMaterial = WorldMaterials.M_Circuit_Purple;
            }
        }

        /// <summary>ReefBioGlow growth clumps at alternating wall bases.</summary>
        private static void DressHullBioGlow(Transform host, Vector2 doorMouth, Wall wall, float[] ds)
        {
            float north = NorthSign(wall);
            float halfWidth = WorldTransitionEntry.CorridorWidth * 0.5f;

            for (int i = 0; i < ds.Length; i++)
            {
                float side = (i % 2 == 0) ? north : -north;
                Vector3 pos = At(doorMouth, wall, ds[i], side * (halfWidth - 0.15f), 0.1f);
                BuildBioGlow(host, $"Hull Bio Glow d{ds[i]:0.0}", pos, 0.24f);
            }
        }

        // ================================================================== World 2 -> City (MV-1178)
        //
        // "The climb out of the sewer": segment A (outfall, d 0-10, the Stormdrain's own walkway, reused
        // unchanged), segment B (roadworks hole, d 10-16, a rubble ramp climbing through a dug hole) and
        // segment C (street, d 16-30, a lit City street with a roller-shutter housing over the far door).
        // The City's own arrival stub continues the street language, scaled to its own shorter length.
        //
        // AC1b's own centre-lane height cap (d 10-16, max y 0.35) is why the climb is a shallow flight of
        // flat steps rather than one continuous tilted slab (MV-1126 precedent: "the climb is drawn, not
        // built as a slope") — a single 6 m slab tilted to a 0.3 m rise measures its OWN vertical bounds
        // from both its thickness and its length's own sine component, which overshoots 0.35 m; a stack
        // of flat, unrotated steps never grows a diagonal term at all, so the last (highest) step is the
        // whole budget (0.3 m) with margin to spare.

        private const float RoadworksRise = 0.3f;
        private const int RoadworksStepCount = 6;
        private const float RoadworksRampWidth = 4.6f;   // ticket's own figure
        private const float StreetLaneHalf = 1.0f;        // the AC's own 2.0 m centre lane, half-width
        private const float StreetPavementWidth = 0.6f;
        private const float StreetLampD = 22f;
        private const float StreetLampHeight = 4f;
        private const float StreetLampArmLength = 2.2f;
        private const float ShopfrontRunD0 = 18f;
        private const float ShopfrontRunD1 = 28f;

        /// <summary>Segment A (outfall, reused), B (roadworks hole) and C (street) — MV-964's own three
        /// fixed-distance stretches for the Stormdrain's own exit row, dressed per this ticket's own
        /// d-ranges.</summary>
        public static void DressExitCity(Transform segA, Transform segB, Transform segC,
            Vector2 doorMouth, Wall wall, float wallHeight, WorldTransitionEntry entry)
        {
            if (segA != null) DressOutfall(segA, doorMouth, wall, wallHeight, entry.SegmentAEnd);
            if (segB != null) DressRoadworksHole(segB, doorMouth, wall, entry.SegmentAEnd, entry.SegmentBEnd);
            if (segC != null) DressStreetSegment(segC, doorMouth, wall, wallHeight, entry.SegmentBEnd, entry.CorridorLength);
        }

        /// <summary>The City arrival shell — the same street language continued (MV-1178's own
        /// instruction), scaled to the shell's shorter length: pavement strips, kerb, one lamp at d 5,
        /// and a shutter frame at the City stub's own door.</summary>
        public static void DressArrivalCity(Transform arrivalRoot, Vector2 doorMouth, Wall wall, float wallHeight, float shellLength)
        {
            if (arrivalRoot == null) return;

            DressCityStreetStrip(arrivalRoot, doorMouth, wall, 0f, shellLength);

            float halfWidth = WorldTransitionEntry.CorridorWidth * 0.5f;
            Vector3 lampFoot = At(doorMouth, wall, 5f, -(halfWidth - 0.2f), 0f);
            Vector3 lampArm = AcrossDir(wall);   // from the south bank, in toward the centre lane
            CityKit.BuildStreetLamp(arrivalRoot, lampFoot, lampArm, StreetLampHeight, StreetLampArmLength);

            DressShutterHousing(arrivalRoot, doorMouth, wall, wallHeight, shellLength);
        }

        // ------------------------------------------------------------------ segment B: roadworks hole (d 10-16)

        private static void DressRoadworksHole(Transform segB, Vector2 doorMouth, Wall wall, float dStart, float dEnd)
        {
            int steps = RoadworksStepCount;
            float stepLen = (dEnd - dStart) / steps;
            float stepRise = RoadworksRise / steps;
            const float stepThickness = 0.06f;

            for (int i = 0; i < steps; i++)
            {
                float d0 = dStart + i * stepLen;
                float d1 = d0 + stepLen;
                float topY = (i + 1) * stepRise;
                Bar(segB, $"Climb Step{i}", doorMouth, wall, d0, d1, 0f, RoadworksRampWidth,
                    stepThickness, topY - stepThickness * 0.5f, CityKit.Concrete);
            }

            // Concrete/Slate rubble chunks, 0.3-0.8 m, along both banks -- outside the 2.0 m centre lane
            // (AC1b), so their own height carries no cap the way the steps above do.
            float bankAcross = (StreetLaneHalf + RoadworksRampWidth * 0.5f) * 0.5f;
            int chunkIndex = 0;
            foreach (float side in new[] { 1f, -1f })
            {
                for (float d = dStart + 0.5f; d < dEnd; d += 0.8f, chunkIndex++)
                {
                    float jitter = 0.15f * ((chunkIndex % 2 == 0) ? 1f : -1f);
                    float size = 0.3f + 0.25f * (chunkIndex % 3);
                    Vector3 at = At(doorMouth, wall, d, side * (bankAcross + jitter), size * 0.5f);
                    Color tone = (chunkIndex % 2 == 0) ? CityKit.Concrete : CityKit.Slate;
                    GameObject chunk = StormdrainKit.Box(segB, $"Rubble Chunk{chunkIndex}", at, Vector3.one * size, tone, SurfaceKind.Stone);
                    chunk.transform.localRotation = Quaternion.Euler(0f, (chunkIndex * 37) % 360, 0f);
                }
            }

            // Two CityKit.BuildConcreteBarrier + two BuildWireFence panels on the bank tops (roadworks).
            Vector3 barrierSize = new Vector3(1.4f, 0.9f, 0.3f);
            Vector3 fenceSize = new Vector3(1.6f, 1.1f, 0.15f);
            float barrierAcross = StreetLaneHalf + 0.5f;
            float fenceAcross = StreetLaneHalf + 0.9f;
            float midD = (dStart + dEnd) * 0.5f;

            CityKit.BuildConcreteBarrier(segB, At(doorMouth, wall, dStart + 0.5f, barrierAcross, 0f), barrierSize);
            CityKit.BuildConcreteBarrier(segB, At(doorMouth, wall, dEnd - 0.5f, -barrierAcross, 0f), barrierSize);
            CityKit.BuildWireFence(segB, At(doorMouth, wall, midD, fenceAcross, 0f), fenceSize);
            CityKit.BuildWireFence(segB, At(doorMouth, wall, midD, -fenceAcross, 0f), fenceSize);
        }

        // ------------------------------------------------------------------ segment C: street (d 16-30)

        private static void DressStreetSegment(Transform segC, Vector2 doorMouth, Wall wall, float wallHeight, float dStart, float dEnd)
        {
            DressCityStreetStrip(segC, doorMouth, wall, dStart, dEnd);

            float halfWidth = WorldTransitionEntry.CorridorWidth * 0.5f;

            // The street lamp, on the south bank, arm reaching in over the centre lane.
            Vector3 lampFoot = At(doorMouth, wall, StreetLampD, -(halfWidth - 0.2f), 0f);
            Vector3 lampArm = AcrossDir(wall);
            CityKit.BuildStreetLamp(segC, lampFoot, lampArm, StreetLampHeight, StreetLampArmLength);

            // A short shopfront run on the far (north) bank top -- neon pink and white (CityKit never
            // emits cyan for a shop sign, so the ticket's "the cyan shop sign is white" exception already
            // holds without any extra work here).
            Vector2 shopA = Pt(doorMouth, wall, Mathf.Max(ShopfrontRunD0, dStart), halfWidth - 0.08f);
            Vector2 shopB = Pt(doorMouth, wall, Mathf.Min(ShopfrontRunD1, dEnd), halfWidth - 0.08f);
            CityKit.BuildShopfrontRun(segC, shopA, shopB, -AcrossDir(wall), wallHeight, seed: 0);

            DressShutterHousing(segC, doorMouth, wall, wallHeight, dEnd);
        }

        /// <summary>Pavement strips plus a kerb line along both banks -- shared between the exit street
        /// segment and the City's own arrival shell, which carry the same street language at different
        /// lengths.</summary>
        private static void DressCityStreetStrip(Transform host, Vector2 doorMouth, Wall wall, float dStart, float dEnd)
        {
            float halfWidth = WorldTransitionEntry.CorridorWidth * 0.5f;
            float outer = Mathf.Min(StreetLaneHalf + StreetPavementWidth, halfWidth - 0.02f);

            foreach (float side in new[] { 1f, -1f })
            {
                Rect pavementArea = FootprintRect(doorMouth, wall, dStart, dEnd, side * StreetLaneHalf, side * outer);
                CityKit.BuildPavement(host, pavementArea);

                Vector2 kerbA = Pt(doorMouth, wall, dStart, side * StreetLaneHalf);
                Vector2 kerbB = Pt(doorMouth, wall, dEnd, side * StreetLaneHalf);
                CityKit.BuildKerbLine(host, kerbA, kerbB);
            }
        }

        /// <summary>The roller-shutter housing over a door: a Slate lintel, two Pale posts and a pink
        /// neon frame bar -- shared between segment C's own far door and the arrival shell's City stub
        /// door, both of which end in a City-skinned <see cref="AreaGate"/> (see
        /// <see cref="MaxWorlds.Arena.AreaGate.ApplyCitySkin"/> for the gate leaf's own slats).</summary>
        private static void DressShutterHousing(Transform host, Vector2 doorMouth, Wall wall, float wallHeight, float dEnd)
        {
            float halfWidth = WorldTransitionEntry.CorridorWidth * 0.5f;
            float housingWidth = WorldTransitionEntry.CorridorWidth + 0.6f;
            float d0 = Mathf.Max(0f, dEnd - 0.6f);
            float d1 = Mathf.Max(d0 + 0.1f, dEnd - 0.2f);
            float lintelY = wallHeight * 0.88f;

            Bar(host, "Shutter Housing Lintel", doorMouth, wall, d0, d1, 0f, housingWidth,
                wallHeight * 0.22f, lintelY, CityKit.Slate, SurfaceKind.Stone);

            foreach (float side in new[] { 1f, -1f })
                Bar(host, side > 0f ? "Shutter Housing Post N" : "Shutter Housing Post S", doorMouth, wall,
                    d0, dEnd, side * (halfWidth + 0.08f), 0.3f, wallHeight * 0.92f, wallHeight * 0.46f,
                    CityKit.Pale, SurfaceKind.Stone);

            GameObject frame = Bar(host, "Shutter Neon Frame", doorMouth, wall, d0, d1, 0f, housingWidth,
                0.06f, lintelY + wallHeight * 0.13f, CityKit.NeonPink, SurfaceKind.Metal);
            var frameRend = frame.GetComponent<Renderer>();
            if (frameRend != null) frameRend.sharedMaterial = StormdrainKit.Unlit(CityKit.NeonPink, "CityShutterFrame");
        }

        // ================================================================== World 4 (Reef) -> World 5
        // (Mothership) (MV-1229)
        //
        // The drop-pod launch: segment A (wet deck, d 0-10) and segment C (ship deck plating, d 22-30)
        // both reuse DressHullSegment's own relative-position branch (the same ReefShip floor/wall
        // re-skin, strip lights, observation window, accent lamp and bio-glow language MV-967 already
        // established for the Reef's own ship-hull corridor) -- "Reef materials" and "ship deck plating"
        // read as the same kit in this project's own vocabulary, and the Mothership's row itself still
        // copies the Reef's Kit/Palette/GateSkin until MV-1230 lands its real ship kit. Segment B (the
        // pod tube, d 10-22) is new: a standing ring wall around the walkway with two porthole discs
        // PodLaunchPorthole drives from ocean blue to sky to star field as Max walks through it.

        private const float PodWallThickness = 0.15f;
        private const float PodRimHeightFraction = 0.65f;
        private const float PodPortholeRadius = 0.6f;
        private const float PodPortholeThickness = 0.06f;
        private static readonly Color PodOceanBlue = new Color(0.102f, 0.282f, 0.482f);

        /// <summary>Segment A (wet deck), B (pod tube) and C (ship deck plating) -- the Reef's own exit
        /// row for MV-1229.</summary>
        public static void DressExitPodLaunch(Transform segA, Transform segB, Transform segC,
            Vector2 doorMouth, Wall wall, float wallHeight, WorldTransitionEntry entry, Transform player)
        {
            if (segA != null) DressHullSegment(segA, doorMouth, wall, wallHeight, 0f, entry.SegmentAEnd, isArrival: true);
            if (segB != null) DressPodLaunchTube(segB, doorMouth, wall, wallHeight, entry.SegmentAEnd, entry.SegmentBEnd, player);
            if (segC != null) DressHullSegment(segC, doorMouth, wall, wallHeight, entry.SegmentBEnd, entry.CorridorLength, isArrival: true);
        }

        /// <summary>The Mothership's own arrival shell -- the ship-deck language continued onto its stub,
        /// scaled to the shell's own shorter length.</summary>
        public static void DressArrivalPodLift(Transform arrivalRoot, Vector2 doorMouth, Wall wall, float wallHeight, float shellLength)
        {
            if (arrivalRoot != null) DressHullSegment(arrivalRoot, doorMouth, wall, wallHeight, 0f, shellLength, isArrival: true);
        }

        /// <summary>The pod itself: a standing ring wall (<see cref="WorldTransitionEntry.CorridorWidth"/>'s
        /// own walkway stays open through its middle -- <see cref="PodRadius"/> is comfortably wider than
        /// Max's own CharacterController, MV-1123's "Max keeps control the whole way" holds unchanged), a
        /// floor ring marking its own footprint, and two porthole discs <see cref="PodLaunchPorthole"/>
        /// drives from the tube's own d-span. No collider on any of it (dressing only, same contract every
        /// kit here keeps) -- the walkway's own flat floor, already built by
        /// <see cref="MaxWorlds.Intro.WorldJoinSequence.BuildSegment"/>, is what MV-1229's own "the pod
        /// floor carries him" refers to.</summary>
        private const float PodRadius = 1.3f;

        private static void DressPodLaunchTube(Transform segB, Vector2 doorMouth, Wall wall, float wallHeight,
            float dStart, float dEnd, Transform player)
        {
            float podD = (dStart + dEnd) * 0.5f;
            float rimHeight = wallHeight * PodRimHeightFraction;
            float outerRadius = PodRadius + PodWallThickness;
            Vector3 rimBase = At(doorMouth, wall, podD, 0f, 0f);

            var rim = new GameObject("Pod Rim");
            rim.transform.SetParent(segB, false);
            rim.transform.localPosition = rimBase + Vector3.up * (rimHeight * 0.5f);
            rim.AddComponent<MeshFilter>().sharedMesh = CharacterMeshes.Ring(PodRadius, outerRadius, rimHeight, 28);
            rim.AddComponent<MeshRenderer>().sharedMaterial = MaterialLibrary.Tinted(SurfaceKind.Metal, WorldMaterials.ReefMetalDark);

            var floorRing = new GameObject("Pod Floor Ring");
            floorRing.transform.SetParent(segB, false);
            floorRing.transform.localPosition = rimBase + Vector3.up * 0.015f;
            floorRing.AddComponent<MeshFilter>().sharedMesh = CharacterMeshes.Ring(PodRadius - 0.1f, PodRadius, 0.02f, 28);
            floorRing.AddComponent<MeshRenderer>().sharedMaterial = MaterialLibrary.Tinted(SurfaceKind.Metal, WorldMaterials.ReefCircuitCyan);

            var portholes = new Renderer[2];
            int i = 0;
            foreach (float side in new[] { 1f, -1f })
            {
                Vector3 pos = At(doorMouth, wall, podD, side * outerRadius, rimHeight * 0.55f);
                var disc = new GameObject(side > 0f ? "Porthole N" : "Porthole S");
                disc.transform.SetParent(segB, false);
                disc.transform.localPosition = pos;
                disc.transform.localRotation = Quaternion.LookRotation(AcrossDir(wall) * side, Vector3.up) * Quaternion.Euler(90f, 0f, 0f);
                disc.AddComponent<MeshFilter>().sharedMesh = CharacterMeshes.Ring(0f, PodPortholeRadius, PodPortholeThickness, 20);
                var rend = disc.AddComponent<MeshRenderer>();
                rend.sharedMaterial = StormdrainKit.Unlit(PodOceanBlue, disc.name);
                portholes[i++] = rend;
            }

            segB.gameObject.AddComponent<PodLaunchPorthole>().Configure(doorMouth, wall, dStart, dEnd, portholes, player);
        }
    }
}
