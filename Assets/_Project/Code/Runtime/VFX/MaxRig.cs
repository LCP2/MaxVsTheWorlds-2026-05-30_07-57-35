using System.Collections.Generic;
using UnityEngine;
using MaxWorlds.Arena;
using MaxWorlds.Combat;
using MaxWorlds.Core;
using MaxWorlds.Enemies;
using MaxWorlds.Feel;
using MaxWorlds.Player;
using MaxWorlds.Rendering;
using MaxWorlds.UI;
using MaxWorlds.Weapons;

namespace MaxWorlds.VFX
{
    /// <summary>
    /// Max (YT-95) — the 12-year-old tinkerer, and until now a capsule.
    ///
    /// The hero of the game has been Unity's default capsule primitive, tinted hot orange-red by
    /// <see cref="CharacterSkin"/>, with a cube stuck on the front so you could tell which way it was
    /// pointing. Every other actor in the yard has had a shape that means something for weeks — the
    /// rusher is a capsule because it is quick, the bruiser is a box because it is a fridge, the boss
    /// is a mower (YT-90). The one thing on screen the player is actually looking at was a blob.
    ///
    /// MV-851 redraws him to match the title-reveal hero art: a dark-blue sleeveless tunic and shorts,
    /// bare arms and shins, slim dark boots, dark gloves and a static hair cap — replacing the earlier
    /// MV-669 red hoodie/goggles body, built to be read from thirty metres up at 72° — which, per the
    /// art bible, is the only angle anybody will ever see him from. That angle decides everything below:
    ///
    ///   * THE KNEE. The old body was a rigid pole from the hip, so the walk cycle's own bob (1.7 px)
    ///     was invisible. A real knee joint (<see cref="MaxBody.MaxBodyResult.Knees"/>) flexing on top
    ///     of the hip's thigh swing is what makes a step read as a step from a 60° camera.
    ///   * THE EYES. Two white spheres with dark pupils, canted up toward the camera, replace the old
    ///     goggle lenses — the goggle geometry that used to read as "his eyes" is gone outright (MV-851).
    ///   * THE HAIR CAP AND TUNIC SILHOUETTE, and the tool-belt's one pouch. Corners that break an
    ///     otherwise symmetrical blob. A silhouette you can read is a silhouette with corners on it; a
    ///     capsule has none, which is exactly why the capsule failed.
    ///
    /// ---------------------------------------------------------------------------------------------
    /// HE CARRIES THE GADGET, AND HE RAISES IT TO AIM
    ///
    /// From the GDD: "Holds the gadget two-handed at the hip when running; raises it to aim." That is
    /// a character note and it is also, for free, the clearest piece of gameplay feedback in the game:
    /// the Water Blaster only fires while the aim stick is pushed (<see cref="PlayerController.IsAiming"/>
    /// gates it), and until now NOTHING on screen told you the gadget was live except the water itself.
    /// Max presents the weapon. You can see the gun come up before a drop of water leaves it.
    ///
    /// Both hands are welded to the gun and the SLEEVES are rebuilt each frame to span shoulder-to-hand
    /// (<see cref="PoseArm"/>), so the arms cannot come off the weapon no matter what pose it is in.
    /// A stretchy sleeve on a 30-pixel character is invisible; an arm floating next to its own gun is
    /// not.
    ///
    /// ---------------------------------------------------------------------------------------------
    /// NOTHING HERE MAY BE PAINTED BY ANYONE ELSE
    ///
    /// This is the same trap the boss's rig had to be built around, and it is worth stating plainly
    /// because it is not obvious and it is fatal:
    ///
    ///   * <see cref="CharacterSkinDirector"/> claims every MeshRenderer under an
    ///     <see cref="IDamageable"/> and repaints it flat orange in LateUpdate. Max IS an IDamageable
    ///     (<see cref="PlayerHealth"/>). So if this rig were parented to him — the obvious thing to do —
    ///     every part of it would be claimed and every colour below would be overwritten. His hair, his
    ///     tunic, his skin, the water in the tank: all flat player-orange, one frame later. The rig is
    ///     therefore a scene-root object that FOLLOWS Max (see <see cref="Follow"/>) and is under no
    ///     damageable at all. <see cref="KeepsOwnMaterial"/> does NOT save you here — the director does
    ///     not honour it.
    ///   * <see cref="RuntimeSurfaceDirector"/> DOES honour <see cref="KeepsOwnMaterial"/>, and without
    ///     it would classify these parts by shape and repaint the backpack as a paving stone.
    ///
    /// So every renderer is handed a real material explicitly, from materials this rig owns and
    /// destroys. A primitive's default material has no URP subshader and ships MAGENTA (YT-58).
    ///
    /// Reads gameplay, writes none of it: <see cref="PlayerController.MoveInput"/>,
    /// <see cref="PlayerController.IsAiming"/> and <see cref="WaterBlaster.IsFiring"/> are all getters.
    /// Delete this file and the game plays identically — Max just goes back to being a capsule.
    /// </summary>
    [DisallowMultipleComponent]
    [MaxWorlds.Core.PerfSection("rig")]
    public sealed class MaxRig : MonoBehaviour
    {
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            if (FindFirstObjectByType<MaxRig>() != null) return;
            if (FindFirstObjectByType<PlayerController>() == null) return;   // no Max, nothing to build

            new GameObject("MaxRig").AddComponent<MaxRig>();
        }

        /// <summary>MV-1071: the live rig, published here so <see cref="DamageFeedbackVfx"/> can reach
        /// Max's actual visible body without a per-hit <c>Find*</c> call — <see cref="Install"/> only
        /// ever builds one of these, and this is set the moment that one finishes <see cref="Awake"/>.
        /// Null whenever no rig exists (before install, or after <see cref="OnDestroy"/>).</summary>
        public static MaxRig Instance { get; private set; }

        /// <summary>MV-1071: every renderer that is Max's BODY, for the hit-flash to tint — everything
        /// under this rig except the gadget glow / lens renderers <see cref="_lensMpb"/> already drives
        /// continuously (<see cref="_gadgetGlow"/>, <see cref="_lppeGlow"/>, <see cref="_rackTubeGlow"/>),
        /// which the ticket calls out to leave alone. Built once in <see cref="Build"/>; never reassigned
        /// afterward, so a caller may cache the reference instead of re-reading this property per hit.</summary>
        public Renderer[] BodyRenderers { get; private set; }

        // ---------------------------------------------------------------- the palette
        //
        // Max is the only WARM thing that moves. The robots are turquoise and violet, the boss is
        // near-black, the yard is a held-back green and brown (YT-69, YT-77, YT-86). That temperature
        // split is the whole figure-ground plan, so nothing on this body is allowed to be cool except
        // the steel of the gadget and the water inside it — and those are 10 cm of him.

        /// <summary>MV-851: the tunic and shorts, dark blue — off the hot player-orange
        /// <see cref="CharacterSkin"/> gives every other actor keyed to <c>CharacterRole.Player</c> (the
        /// ground ring, YT-85, and the damage numbers still read that colour; only Max's own body paint
        /// moved). Straight from the approved prototype's <c>buildNew()</c>.</summary>
        private static readonly Color Tunic = new Color(0.13f, 0.19f, 0.33f);

        /// <summary>The collar and the shorts hem — a step down in value from <see cref="Tunic"/>, the
        /// same "folded cloth reads darker than stretched cloth" logic the old hood used to lean on.</summary>
        private static readonly Color TunicDark = new Color(0.10f, 0.14f, 0.25f);

        private static readonly Color Skin = new Color(0.87f, 0.63f, 0.46f);

        /// <summary>MV-1133: short, swept blue-black — replaces the MV-851 dark-brown mane (Lee, on the
        /// shipped look: "looks like a caveman"). buildV3()'s own number.</summary>
        private static readonly Color Hair = new Color(0.05f, 0.065f, 0.125f);

        /// <summary>The boots. Near-black, distinct from <see cref="Dark"/> (the gadget/rack housing
        /// colour) so a design-fidelity pass can tell the two apart in a screenshot.</summary>
        private static readonly Color Boot = new Color(0.12f, 0.11f, 0.12f);

        /// <summary>The soles. MV-851 drops the old near-white "Bone" sole — visible boot soles are no
        /// longer the only near-white on him now that the eyes are visible too (see <see cref="Eye"/>),
        /// so there is no readability reason left to keep them bright.</summary>
        private static readonly Color Sole = new Color(0.20f, 0.17f, 0.16f);

        /// <summary>MV-1133: the glove, buildV3()'s own dark neutral — distinct from both <see cref="Boot"/>
        /// and the gadget's own <see cref="Dark"/>/<see cref="Housing"/> colours.</summary>
        private static readonly Color Glove = new Color(0.14f, 0.14f, 0.16f);

        /// <summary>The Shoulder Rack's own near-black tubes — untouched by MV-1133. Distinct from the
        /// gadget's own <see cref="Housing"/> colour below so the two don't drift together by accident.</summary>
        private static readonly Color Dark = new Color(0.13f, 0.13f, 0.15f);

        /// <summary>MV-1133: the gadget's own dark housing — buildV3()'s own "gun" colour, replacing the
        /// RCDA/LPPE's separate housings (see <see cref="MaxBody.BuildGunBody"/>). "This housing and
        /// barrel are the gadget's body in every world."</summary>
        private static readonly Color Housing = new Color(0.23f, 0.25f, 0.30f);

        /// <summary>The gadget's barrel and side plate. Cold, pale steel — the same family as the blades
        /// on the boss's reel and deliberately NOT the family of anything else on Max. A tool is not
        /// part of a person. MV-1133: buildV3()'s own number.</summary>
        private static readonly Color Steel = new Color(0.66f, 0.71f, 0.78f);

        /// <summary>The tank. This is <see cref="WaterVfx"/>'s own <c>waterColor</c>, to the digit —
        /// the ammunition you can see through the side of the gadget is the ammunition that comes out
        /// of it. Get this wrong and the tank is just a blue block.</summary>
        private static readonly Color Water = new Color(0.31f, 0.76f, 0.97f);

        /// <summary>MV-851: the goggle geometry that used to wear this colour is gone (AC2), but the
        /// "pale blue-white" family it established stays — the LPPE's lens and the Shoulder Rack's tubes
        /// below both still read this way, and both still need one shared cool colour to lerp toward as
        /// they reload. Public: <see cref="MaxPortraitStage"/>'s separate primitive bust reads this too,
        /// rather than carrying its own copy of the number that could drift.</summary>
        public static readonly Color LensGlass = new Color(0.75f, 0.89f, 1f);

        /// <summary>MV-1133: the belt band, its one pouch and the gadget's own strap wraps, now dark
        /// webbing — replaces MV-851's warm brown leather (Lee: "not brown leather").</summary>
        private static readonly Color Belt = new Color(0.16f, 0.16f, 0.19f);

        /// <summary>The eye whites — visible for the first time under MV-851; the old body's goggle
        /// lenses stood in for "his eyes" instead. <see cref="Pupil"/> sits in front of this.</summary>
        private static readonly Color Eye = new Color(0.96f, 0.95f, 0.92f);

        /// <summary>The pupils. Close to but distinct from the gadget's own <see cref="Dark"/> — the
        /// approved prototype gives the pupil its own slightly bluer near-black.</summary>
        private static readonly Color Pupil = new Color(0.08f, 0.08f, 0.10f);

        /// <summary>MV-702: the LPPE's own cyan-white lens — <see cref="LensGlass"/>, to the digit, so
        /// the gadget's glow reads as the same "pale blue-white" family the goggles already established,
        /// distinct from the RCDA's more saturated water-cyan tank glow (<see cref="Water"/>).</summary>
        private static readonly Color LppeLens = LensGlass;

        /// <summary>The Shoulder Rack's tubes, dim while reloading. <see cref="RackTubeReady"/> is the
        /// colour they lerp to as they finish reloading — the same cyan-white family as the LPPE's own
        /// lens, since the rack is welded to the LPPE's own primary once World 2's morph fires.</summary>
        private static readonly Color RackTubeCharging = LensGlass * 0.25f;
        private static readonly Color RackTubeReady = LensGlass;

        private static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
        private static readonly int EmissionId = Shader.PropertyToID("_EmissionColor");
        private static readonly int OutlineWidthId = Shader.PropertyToID("_OutlineWidth");
        private static readonly int RimColorId = Shader.PropertyToID("_RimColor");
        private static readonly int RimStrengthId = Shader.PropertyToID("_RimStrength");

        // ---------------------------------------------------------------- MV-857: world-independent colour
        //
        // Bug (Lee, live build): World 2's Stormdrain look (BackyardLook.Stormdrain) is dim and cool,
        // so Max's own dark tunic/hair diffuse to near-black under it — and StylizedCharacter.shader's
        // rim is ADDED, untinted by the surface's own colour (MaterialLibrary.Character's shared
        // Stylized_Character carries a bright cool-white rim every robot wears). With the diffuse term
        // gone dark, that untinted rim is most of what's left, and it reads as a wash toward grey
        // rather than as an edge on a blue tunic. World 1's bright warm key hid this; it was never fixed.
        //
        // The fix is two per-material knobs, both computed here rather than off the shared template
        // (robots must keep the loud cool rim YT-86 tuned for them):
        //   1. Tint Max's own rim toward his surface's own colour, so the edge reads as an edge ON
        //      that colour rather than as a wash of someone else's.
        //   2. Add back, as emission, whatever diffuse illumination the active world's look is short
        //      of World 1's own — so the FLAT part of the surface reads the same regardless of world.

        /// <summary>MV-857: how far Max's own rim leans toward his surface's own base colour, away
        /// from the shared roster's cool white. Per the fix spec: 70% of the way there.</summary>
        private const float RimTintAmount = 0.7f;

        /// <summary>MV-857: Max's own rim strength — down from the shared roster's 1.25, because a
        /// rim tinted toward the surface's own colour does not need to shout as loud to still read
        /// as an edge.</summary>
        private const float MaxRimStrength = 0.6f;

        /// <summary>MV-857: a stand-in for "how lit is an average bit of Max" — a mid-tilt facet
        /// (ndotl = 0.5) under no shadow. The real answer varies per normal and per pixel; the ticket
        /// only asks the compensation to land within 15% luminance of World 1, not to match any one
        /// fragment exactly.</summary>
        private const float RepresentativeNdotl = 0.5f;

        private static float Luminance(Color c) => 0.2126f * c.r + 0.7152f * c.g + 0.0722f * c.b;

        /// <summary>The representative diffuse level (ambient + key*ndotl) a <see cref="BackyardLook"/>
        /// lights an average facet of Max with — the number <see cref="WorldCompensationK"/> compares
        /// across worlds. Trilight ambient's three bands are averaged rather than sampled by normal,
        /// for the same "representative, not exact" reason <see cref="RepresentativeNdotl"/> is a
        /// constant and not a per-fragment value.</summary>
        private static float DiffuseLevel(BackyardLook look)
        {
            Color ambient = (look.AmbientSky + look.AmbientEquator + look.AmbientGround) / 3f;
            return Luminance(ambient) + Luminance(look.KeyColor) * look.KeyIntensity * RepresentativeNdotl;
        }

        /// <summary>
        /// MV-857 AC1/AC2: how much World 1-equivalent brightness the active <paramref name="look"/>
        /// is short of — 0 in World 1 itself (nothing to compensate for), positive wherever the world
        /// is dimmer than World 1, and never negative (a BRIGHTER world must not DARKEN Max — nothing
        /// in the spec asks for that, and a negative emission is not a thing this shader can render).
        /// Public and pure so a test can hold it to account without spinning up a scene.
        /// </summary>
        public static float WorldCompensationK(BackyardLook look)
            => Mathf.Max(0f, DiffuseLevel(BackyardLook.Default) - DiffuseLevel(look));

        /// <summary>The emission <see cref="CharacterMaterial"/> sets on a body-colour material under
        /// <paramref name="look"/> — <paramref name="baseColor"/> scaled by <see cref="WorldCompensationK"/>,
        /// so it always carries the same hue as the surface it is compensating for. Exposed standalone
        /// (mirrors <see cref="GadgetPose"/>/<see cref="BarrelHeight"/>'s own pattern) so a test can
        /// assert the resolved value directly — <see cref="Awake"/> requires a live
        /// <see cref="Player.PlayerController"/> in the scene, which building one material does not.</summary>
        public static Color WorldCompensationEmission(Color baseColor, BackyardLook look)
            => baseColor * WorldCompensationK(look);

        /// <summary>The designed tunic colour (MV-851/854 — see <see cref="Tunic"/>), exposed for the
        /// MV-857 EditMode test to check the compensation emission's hue against without duplicating
        /// the number.</summary>
        public static Color TunicColor => Tunic;

        // ---------------------------------------------------------------- the skeleton, in metres
        //
        // Ground at y = 0, +Z is where he is looking. He stands 1.83 m to the tips of his hair.
        //
        // His CharacterController is 2 m tall and 1 m wide (EnemyArchetype.PlayerHeight/PlayerRadius)
        // and that is a HITBOX, not a height — nothing about a top-down camera can see the top of a
        // capsule. What the yard's scale actually has to respect is the rule those constants exist to
        // enforce (YT-74): nothing in the swarm may out-size Max. The rusher stands 1.4 m and the
        // bruiser 1.15 m, so at 1.83 m he is comfortably the largest thing in the yard that is not the
        // boss — while still being a KID next to a 3 m mower, and while carrying the head-to-body ratio
        // (about 1:5.5) that reads as twelve years old rather than as a small adult. Chunky, not chibi.

        private const float HipY = 0.74f;         // the waist: legs below, everything else above
        private const float HipX = 0.155f;

        /// <summary>MV-851: shoulder pivots move to (±0.25, 1.36) per the approved prototype —
        /// <see cref="ShoulderY"/> is that 1.36 expressed in TORSO space (torso sits at <see
        /// cref="HipY"/> above ground: 1.36 - 0.74 = 0.62), so it still bobs with him.</summary>
        private const float ShoulderY = 0.62f;
        private const float ShoulderX = 0.25f;

        /// <summary>MV-1133: the sleeve's own beam radius (<c>Beam(1,.5,.4,6)</c>'s unit profile scaled
        /// uniformly) — 0.5 * 0.128 = 0.064 at the shoulder end, 0.4 * 0.128 = 0.0512 at the wrist end,
        /// matching buildV3()'s own static sleeve segment (radii 0.064/0.052) to within a millimetre.
        /// Up from MV-851's bare-arm 0.096 — "thicker than today's bare arm", per the ticket.</summary>
        private const float SleeveWidth = 0.128f;

        /// <summary>MV-851: how far a relaxed arm hangs down from the shoulder while not aiming — the
        /// approved prototype's own 0.44 m bare-arm length. See <see cref="PoseArms"/> for why this has
        /// to be nonzero.</summary>
        private const float ArmHangDrop = 0.44f;

        // ------------------------------------------------------------ MV-1162: the idle wave
        //
        // Lee, 10 Oct: "on an interval of about 20 seconds ... if he's left idle, then he will turn to
        // face the camera, look up and wave." TickIdleWave (below) owns the clock and the AnimSequence;
        // these are just the pose this rig's existing transforms are driven to.

        /// <summary>The world yaw whose forward is -Z — the direction <c>FixedAngleCameraRig</c> sits
        /// off toward (its own offset backs the camera off along -Z with no yaw of its own; see that
        /// class's <c>ComputeOffset</c>). "Face the camera" means turning <see cref="_torso"/> until
        /// its net world yaw lands here, by the shortest way round (<c>Mathf.DeltaAngle</c>).</summary>
        private const float WaveFacingYawDegrees = 180f;

        /// <summary>Step 2's "head pitches 20 degrees further chin-up" — negative like <see
        /// cref="MaxBody"/>'s own <c>ChinUpPitchDegrees</c>, whose doc explains why negative is up.
        /// Applied to <see cref="_head"/>'s own local pitch, on top of (not replacing) the fixed tilt
        /// already baked into the face geometry under it.</summary>
        private const float WaveHeadPitchDegrees = -20f;

        /// <summary>Step 3: "about 150 degrees (hand above head height)". <see cref="WaveRaiseOffset"/>
        /// is the shoulder-relative point this resolves to — not a literal 150 degree rotation, since
        /// <see cref="PoseArm"/> only ever takes a shoulder/target pair and stretches a beam between
        /// them. 0.95 m above the shoulder (world y 0.62 + 0.74 + 0.95 = 2.31) clears the hair cap's own
        /// 1.83 m crown (see this class's own skeleton doc above) with room to spare; 0.12 m forward
        /// keeps the hand in front of his face rather than directly overhead.</summary>
        private static readonly Vector3 WaveRaiseOffset = new Vector3(0f, 0.95f, 0.12f);

        /// <summary>Step 4: "rock side to side plus or minus 25 degrees, 3 full waves" — a literal
        /// rotation of <see cref="WaveRaiseOffset"/> about the torso's own forward (local Z) axis, so
        /// the hand swings left-right the way a raised forearm actually pivots from the shoulder.</summary>
        private const float WaveRockAmplitudeDegrees = 25f;
        private const float WaveRockCycles = 3f;

        /// <summary>"Any input instantly cancels the wave: the arm and head blend back to their normal
        /// pose over 0.15 s" — <see cref="_waveCancelT"/>'s own ceiling.</summary>
        private const float WaveCancelSeconds = 0.15f;

        /// <summary>One AnimSequence, bound once here as data (per the ticket's own instruction) rather
        /// than re-authored per trigger. Index order matches the ticket's six numbered steps exactly —
        /// <see cref="KickThenReturn"/> and the Wave* pose methods below read specific indices by that
        /// order, so re-ordering this array would silently re-wire which step drives which part.</summary>
        private static readonly AnimStep[] IdleWaveSteps =
        {
            new AnimStep(0.00f, 0.40f, AnimEase.OutQuad),   // 0: body yaws to face the camera
            new AnimStep(0.20f, 0.40f, AnimEase.InOutQuad), // 1: head pitches further chin-up
            new AnimStep(0.40f, 0.40f, AnimEase.OutQuad),   // 2: off-hand arm raises
            new AnimStep(0.80f, 1.20f, AnimEase.Linear),    // 3: wave rock, 3 full cycles
            new AnimStep(2.00f, 0.40f, AnimEase.InQuad),    // 4: arm lowers to rest
            new AnimStep(2.20f, 0.40f, AnimEase.InOutQuad), // 5: head returns to neutral
        };

        /// <summary>
        /// MV-669 (Lee: "10% bigger"), then reverted: applied uniformly at <see cref="_body"/> — the
        /// rig's model root, which sits at ground level (<c>Pivot("Body", transform, Vector3.zero)</c>)
        /// — so a non-1 value here would grow the whole kid together. Lee tried the +10% build on
        /// device and rejected it (revision 2, 2026-09-06): Max ships at 1, his original size. The
        /// re-emitted body block was independently re-tuned (shorter/thinner legs, upper body dropped
        /// 0.076 m) to land within 2% of the pre-MV-669 ~1.95 m crown at this scale, so no compensating
        /// value was needed — see the fix comment for the measured before/after heights.
        ///
        /// This must never touch <see cref="EnemyArchetype.PlayerHeight"/>/<see
        /// cref="EnemyArchetype.PlayerRadius"/> or Max's <c>CharacterController</c> — those drive every
        /// robot's body-separation clamp, the spawn-height maths and the YT-74 "nothing out-sizes Max"
        /// rule. <see cref="MaxRig"/> is a scene-root object that only FOLLOWS Max (see
        /// <see cref="Follow"/>) and never touches his collider, so scaling this transform cannot reach
        /// the CharacterController even by accident.
        ///
        /// Feet stay on the ground for free: <c>Torso</c> sits at local (0, HipY, 0) under <see
        /// cref="_body"/> and <c>Feet</c> sits at local (0, -HipY, 0) under <c>Torso</c>, so Feet's
        /// position IN BODY SPACE is exactly (0, 0, 0) — the ground pivot itself. Scaling a transform
        /// never moves points that already sit at its own origin, so the feet don't float or sink at
        /// any scale factor.
        /// </summary>
        public const float VisualScale = 1f;

        /// <summary>Where the gadget sits when he is just running: down at the hip, across the body,
        /// held two-handed. This is the pose you see 90% of the time.
        ///
        /// MV-730: the Y was 0.155 (implying an absolute hip height of 0.895) but the gadget mesh
        /// <see cref="MaxBody"/> actually builds sits at world y ≈ 0.75 — a stale constant nobody had
        /// re-measured since the gadget was ported pre-MV-669. <see cref="BarrelHeight"/> is the number
        /// <see cref="WaterVfx"/>'s jet is judged against, so a 14 cm gap between that formula and where
        /// the gun is actually drawn read as the muzzle floating below the visible barrel. 0.01 matches
        /// the real built mesh instead.</summary>
        private static readonly Vector3 GunHipPos = new Vector3(0.03f, 0.01f, 0.30f);
        private static readonly Vector3 GunHipRot = new Vector3(17f, -13f, 0f);

        /// <summary>
        /// And where it goes when he aims. Up, level, and pointed at whatever he is about to soak.
        ///
        /// The height is not a taste decision. <see cref="WaterBlaster"/> casts its damage from
        /// <c>transform.position</c> — Max's capsule centre, 1.0 m off the ground — and
        /// <see cref="WaterVfx"/> emits the stream from that same origin. In TORSO space (which starts
        /// at <see cref="HipY"/>) that is y = 0.26. This pose puts the barrel's axis at 0.30, so the
        /// water leaves the gadget at the height the gadget is actually held at, and the jet reads as
        /// coming out of the nozzle rather than out of his chest.
        ///
        /// MV-730 (Lee: "all the action happens below the waist"): raised from 0.285 — a small nudge on
        /// top of the <see cref="GunHipPos"/> recalibration above, which is what actually does the work.
        /// Together they put the built gadget's own muzzle glow at world y ≈ 1.06 at full aim (was 0.90),
        /// comfortably clear of <see cref="HipY"/> (0.74).
        /// </summary>
        private static readonly Vector3 GunAimPos = new Vector3(0.09f, 0.30f, 0.32f);
        private static readonly Vector3 GunAimRot = new Vector3(0f, 0f, 0f);

        /// <summary>Shoulders roll forward and in when he presents the weapon. Without this the left
        /// arm has to reach 70 cm across his own body to hold the fore-grip, and a sleeve that long on
        /// a 12-year-old reads as a broken rig.</summary>
        private static readonly Vector3 ShoulderRestOffset = Vector3.zero;
        private static readonly Vector3 ShoulderAimOffset = new Vector3(-0.05f, -0.01f, 0.10f);

        /// <summary>
        /// Where the gadget sits at a given presentation amount: 0 at the hip, 1 up and aiming. In
        /// TORSO space, which starts at <see cref="HipY"/>.
        ///
        /// Pure, and public, because the claim that actually matters here is a claim about THIS
        /// FUNCTION — "the water leaves the gadget at the height the gadget is held at" — and a test
        /// should be able to ask it without having to synthesise a gamepad to make Max aim.
        /// </summary>
        public static void GadgetPose(float aim, out Vector3 pos, out Quaternion rot)
        {
            float t = Mathf.Clamp01(aim);
            pos = Vector3.Lerp(GunHipPos, GunAimPos, t);
            rot = Quaternion.Slerp(Quaternion.Euler(GunHipRot), Quaternion.Euler(GunAimRot), t);
        }

        /// <summary>
        /// How high off the lawn the barrel is at a given presentation amount.
        ///
        /// At <paramref name="aim"/> = 1 this has to land on <see cref="WaterBlaster"/>'s firing
        /// origin — Max's capsule centre, <see cref="EnemyArchetype.PlayerHeight"/> / 2 — because that
        /// is where the damage is cast from and where <see cref="WaterVfx"/> puts the jet. Miss it and
        /// the water comes out of his chest while the gadget he is holding points somewhere else.
        /// </summary>
        public static float BarrelHeight(float aim) =>
            HipY + Vector3.Lerp(GunHipPos, GunAimPos, Mathf.Clamp01(aim)).y;

        // ---------------------------------------------------------------- tuning

        [Header("Run cycle (MV-851)")]
        [Tooltip("Strides per second at full stick. The legs swing at this rate and he bobs twice per " +
                 "stride, which is what a step is. MV-851: 1.75 Hz, the approved prototype's own number.")]
        [SerializeField] private float strideRate = 1.75f;   // MV-851: was 1.85 (MV-678's own tune, now superseded)

        [Tooltip("How far the THIGH swings at the hip, in degrees, at full stick. MV-851: the approved " +
                 "prototype's own 28°.")]
        [SerializeField] private float legSwing = 28f;   // MV-851: was 26 (MV-678's own tune, now superseded)

        [Tooltip("How far the shin flexes at the knee, in degrees, at full stick, on top of the " +
                 "resting kneeFlexBase — MV-851's new knee joint. Formula: max(0, cos(phase)) * " +
                 "kneeFlexRange + kneeFlexBase, so the leg is nearly straight mid-swing and bends hard " +
                 "as the foot plants.")]
        [SerializeField] private float kneeFlexRange = 58f;

        [Tooltip("The knee's resting flex, in degrees, even at the straightest point of the stride — a " +
                 "real knee is never perfectly locked.")]
        [SerializeField] private float kneeFlexBase = 6f;

        [Tooltip("How far he bobs, in metres, peak-to-peak at full stick — MV-851's own formula: " +
                 "(1 - |sin(phase)|) * bobAmplitude - bobOffset, so he rises as his legs pass under him " +
                 "and dips at each footfall (the inverse timing of the pre-MV-851 body's bob).")]
        [SerializeField] private float bobAmplitude = 0.06f;

        [Tooltip("MV-851: how far bobAmplitude's own zero point sits below the waist, in metres — " +
                 "centres the bob so it dips as well as rises rather than only ever adding height.")]
        [SerializeField] private float bobOffset = 0.03f;

        [Tooltip("Degrees he leans INTO the direction he is travelling. Not the direction he is " +
                 "facing — he can strafe, and a kid running sideways leans sideways. MV-851: 6°, the " +
                 "approved prototype's own forward-lean number.")]
        [SerializeField] private float leanAngle = 6f;   // MV-851: was 9 (MV-669-era tune, now superseded)

        [Tooltip("MV-851: how far the torso yaws on the stride, in degrees at full stick — the approved " +
                 "prototype's own 7°.")]
        [SerializeField] private float torsoYawAngle = 7f;

        [Tooltip("MV-851: how far the head counter-yaws against the torso's own stride yaw, in degrees " +
                 "at full stick — the approved prototype's own 6°. Composes with (does not replace) the " +
                 "turning head-lag TickHeadLag already drives.")]
        [SerializeField] private float headStrideYawAngle = 6f;

        [Header("Secondary motion")]
        [Tooltip("How hard the hair and the charms whip when he changes direction. The GDD asks for " +
                 "'messy brown hair (secondary motion)' by name and this is it: they lag behind him, " +
                 "then catch up.")]
        [SerializeField] private float whip = 26f;

        [Tooltip("How fast the lag catches up. Low = floppier.")]
        [SerializeField] private float whipCatchUp = 7f;

        [Header("The line")]
        [Tooltip("Max's outline width, in the shader's screen-space units — and deliberately NOT the " +
                 "0.013 the rest of the cast wears (MaterialLibrary). The line is a constant number of " +
                 "PIXELS at any zoom; a robot is ONE primitive and wears it as a clean ring, while Max " +
                 "is thirty-five and wears thirty-five of them. Measured at the real camera: 0.013 " +
                 "buries him (a black smudge with an orange hem), 0.0045 still eats his arms and his " +
                 "gadget, 0.003 is an ink line on a kid you can find at a glance.")]
        [Range(0f, 0.02f)]
        [SerializeField] private float outlineWidth = 0.003f;

        [Header("The gadget")]
        [Tooltip("How fast the gadget comes up when he starts aiming. Fast — this is the tell that " +
                 "says the weapon is live, and a tell that eases in arrives after the shot.")]
        [SerializeField] private float presentSpeed = 13f;

        [Tooltip("How far the gadget kicks back while the water is actually flowing, in metres.")]
        [SerializeField] private float recoil = 0.022f;

        [Tooltip("MV-717: how long the anticipation dip lasts before the raise, in seconds. A prop " +
                 "that snaps straight to its target reads as teleporting onto a socket; a dip first " +
                 "reads as hefting it.")]
        [SerializeField] private float anticipationDuration = 0.06f;

        [Tooltip("How far the gadget dips down during the anticipation beat, in metres.")]
        [SerializeField] private float anticipationDip = 0.02f;

        [Header("Weapon recoil (MV-770)")]
        [Tooltip("How far the gun/rack kicks back on an LPPE pulse or a Rack rocket launch, in metres " +
                 "(spec: \"kicks back 0.08m and returns over 0.10s\").")]
        [SerializeField] private float weaponRecoilDistance = 0.08f;
        [SerializeField] private float weaponRecoilKickSeconds = 0.02f;
        [SerializeField] private float weaponRecoilReturnSeconds = 0.10f;

        [Tooltip("How far the whole body leans, in degrees, on the LPPE's own Shock (4th) hit landing " +
                 "(spec: \"on the SHOCK pulse the whole body leans\" — no magnitude given, picked to " +
                 "read against the existing run-lean's own leanAngle without swamping it).")]
        [SerializeField] private float shockLeanAngle = 6f;
        [SerializeField] private float shockLeanKickSeconds = 0.03f;
        [SerializeField] private float shockLeanReturnSeconds = 0.12f;

        [Header("Arms (MV-717)")]
        [Tooltip("How far the arms swing opposite the legs while not aiming, in metres at the hand. " +
                 "MV-851: 0.196 m ≈ ArmHangDrop * tan(24°) — the approved prototype specifies the swing " +
                 "as an angle (±24°) but this rig reaches for a hand TARGET POSITION rather than driving " +
                 "a shoulder rotation directly, so the amplitude is the metre offset that produces the " +
                 "same 24° swing at the current arm length.")]
        [SerializeField] private float armSwingAmplitude = 0.196f;   // MV-851: was 0.10 (MV-717's own tune, now superseded)

        [Tooltip("MV-730: how far the SHOULDER itself travels through the same swing, in metres. " +
                 "Without this the shoulder end of PoseArm's sleeve never moves while running (only the " +
                 "hand end does), which reads as the top of the arm being welded to the torso.")]
        [SerializeField] private float shoulderSwingAmplitude = 0.035f;

        [Header("Hair (MV-854)")]
        [Tooltip("How hard the wind blows the hair while he stands still — the approved prototype's " +
                 "own 0.55. No scene-wide wind vector exists to read instead (see MaxHair.WindDirWorld's " +
                 "doc): the foliage/lawn shaders only ever carry a bend AMPLITUDE, never a direction.")]
        [SerializeField] private float hairWindStrength = MaxHair.WindStrengthDefault;

        [Tooltip("World-space direction the hair streams in — the approved prototype's own (1, 0, 0.35).")]
        [SerializeField] private Vector3 hairWindDirection = new Vector3(1f, 0f, 0.35f);

        [Header("Idle (MV-717)")]
        [Tooltip("How fast he breathes while standing still and not aiming, in Hz. He must never be " +
                 "perfectly frozen. MV-851: 0.35 Hz, the approved prototype's own number.")]
        [SerializeField] private float idleBobRate = 0.35f;   // MV-851: was 0.4

        [Tooltip("How far he bobs while breathing, in metres. MV-851: 0.012 m, the approved prototype's " +
                 "own number.")]
        [SerializeField] private float idleBobAmount = 0.012f;   // MV-851: was 0.005

        [Tooltip("How fast his head catches up after his body turns, in Hz-like terms — higher is " +
                 "snappier. Picked so the catch-up reads as roughly 0.12 s.")]
        [SerializeField] private float headCatchUp = 8f;

        [Tooltip("How far he rolls toward the planted foot on each footfall, in degrees. Kept small — " +
                 "this is a weight shift, not a stagger. MV-730 (Lee: \"it's now a bit of a waddle\"): " +
                 "was 2.5 — this IS the lateral (roll) component TickRun adds on top of the legs' own " +
                 "sagittal swing, and Lee's own diagnosis (\"a waddle is nearly always too much " +
                 "side-to-side\") points straight at it. Halved rather than zeroed: some roll is what " +
                 "keeps a stride reading as weight actually shifting underneath him rather than his legs " +
                 "just windmilling in place.")]
        [SerializeField] private float weightShiftAngle = 1.2f;

        // ---------------------------------------------------------------- state

        private PlayerController _max;
        private CharacterController _maxCc;
        private WaterBlaster _blaster;
        private PlayerHealth _playerHealth;

        /// <summary>MV-1162: the idle-wave's own clock — see <see cref="IdleWaveTracker"/> for why it
        /// is a separate, pure class rather than fields on this MonoBehaviour.</summary>
        private readonly IdleWaveTracker _idleWave = new IdleWaveTracker();

        /// <summary>Non-null from the tick a wave is triggered until it is torn down: first while the
        /// gesture itself plays (<see cref="IdleWaveTracker.IsWaving"/> true), then still non-null
        /// through the hold afterwards (<see cref="IdleWaveTracker.EndWave"/> already called, but every
        /// step's <see cref="AnimSequence.Progress"/> has settled at its own final value — body yaw at
        /// 1, arm/head back at 0 — which IS "holds facing the camera") until a fresh trigger replaces
        /// it or input starts <see cref="_waveCancelling"/>.</summary>
        private AnimSequence _waveSeq;

        private bool _waveCancelling;
        private float _waveCancelT;

        /// <summary>MV-1162: health/alive read back every frame rather than through a new PlayerHealth
        /// event — a drop in <see cref="PlayerHealth.Current"/> or a flip in <see
        /// cref="PlayerHealth.IsAlive"/> is "input" for the idle clock's own purposes (see
        /// <see cref="TickIdleWave"/>), and polling here keeps PlayerHealth untouched.</summary>
        private float _lastHealth;
        private bool _wasAlive;

        private Transform _body;       // lean pivot, at the ground
        private Transform _torso;      // bob + counter-rotation, at the waist
        private Transform _hairPivot;
        private Transform _charmPivot;
        private Transform _gun;
        private Transform _armL, _armR;
        private Transform _handL, _handR;

        // MV-1605: while ZERO POINT runs, the right hand follows the canister (a world point).
        private Vector3? _zeroPointHand;

        /// <summary>MV-1605: pin the right hand to a world point (the ZERO POINT canister); null releases it.</summary>
        public void SetZeroPointHand(Vector3? world) => _zeroPointHand = world;
        private Transform _head;
        private Vector3 _headRestLocalPos;
        /// <summary>MV-1386: the neck point in Head-local space (matches MaxBody's ChinUpPivot). The Head
        /// pivot sits at the body root (feet level), so a pitch about its origin swings the skull on a
        /// 1.47 m lever; the wave's head pitch must rotate about this point instead.</summary>
        private static readonly Vector3 HeadNeckLocal = new Vector3(0f, 1.474f, 0f);
        private readonly Transform[] _hips = new Transform[2];

        /// <summary>MV-851: one knee pivot per leg, child of the matching <see cref="_hips"/> entry —
        /// see <see cref="MaxBody.MaxBodyResult.Knees"/> for why the old body never had one.</summary>
        private readonly Transform[] _knees = new Transform[2];

        /// <summary>MV-851: the head's own stride-synced counter-yaw (±<see
        /// cref="headStrideYawAngle"/>), computed in <see cref="TickRun"/> and composed with the
        /// turning head-lag <see cref="TickHeadLag"/> already drives, rather than replacing it.</summary>
        private float _headStrideYaw;

        /// <summary>MV-717: decays from 1 to 0 over <see cref="anticipationDuration"/> once the aim
        /// stick is pushed — see <see cref="TickGadget"/>.</summary>
        private float _anticipation;
        private bool _wasAiming;

        /// <summary>MV-717: the breathing idle's own phase. Advances every tick regardless of whether
        /// he is actually idle, so he is never caught mid-reset — only the AMPLITUDE fades him out
        /// while he is moving or aiming (see <see cref="TickRun"/>).</summary>
        private float _idlePhase;

        /// <summary>MV-717: the head-lag's own smoothed copy of <see cref="Transform.eulerAngles"/>'s
        /// Y — see <see cref="TickHeadLag"/>.</summary>
        private float _laggedFacingYaw;

        /// <summary>The gadget glow (MV-451) — the two emissive parts <see cref="MaxBody.Build"/>
        /// returns. The only cool light in the whole cast; see <see cref="Water"/>.</summary>
        private MeshRenderer[] _gadgetGlow;

        /// <summary>MV-702: the two gadget submeshes toggled on <see cref="WeaponSystemState.ActivePrimary"/>,
        /// the LPPE's own lens (tinted separately from the RCDA's), and the Shoulder Rack's mount + its
        /// three tube-tip lenses (migrated here from <c>ShoulderRack</c>'s own placeholder — see that
        /// class's history).</summary>
        private GameObject _rcdaGadget, _lppeGadget, _rackMount;

        /// <summary>MV-1196: the City's RICOCHET gadget submesh, toggled the same way as
        /// <see cref="_rcdaGadget"/>/<see cref="_lppeGadget"/> — see <see cref="ApplyPrimaryVisual()"/>.</summary>
        private GameObject _ricochetGadget;
        private MeshRenderer[] _lppeGlow, _rackTubeGlow;
        private ShoulderRack _shoulderRack;
        private Vector3 _rackMountBasePos;

        /// <summary>MV-770: the two weapon-arm recoil kicks (one per LPPE pulse, one per Rack rocket)
        /// and the Shock body lean — each a fresh two-step AnimSequence started by its own
        /// <see cref="HudSignals"/> event, ticked and applied in <see cref="TickGadget"/>/
        /// <see cref="TickShoulderRackMount"/>/<see cref="TickRun"/> respectively.</summary>
        private AnimSequence _gunRecoilSeq, _rackRecoilSeq, _shockLeanSeq;

        /// <summary>MV-804: the movement lean's own smoothed state, kept separate from
        /// <c>_body.localRotation</c> so the Shock lean composes fresh on top of it every frame
        /// instead of being multiplied into a field <see cref="TickRun"/> also reads back the
        /// next frame — which is what let the Shock lean re-apply itself on top of its own prior
        /// application every frame it ran, arching Max further back each frame instead of kicking
        /// once and returning.</summary>
        private Quaternion _moveLean = Quaternion.identity;

        private Material _skinMat, _hairMat, _hairRibbonMat, _tunicMat, _tunicDarkMat, _beltMat, _bootMat,
                         _soleMat, _gloveMat, _eyeMat, _pupilMat, _darkMat, _metalMat, _housingMat;
        private MaterialPropertyBlock _lensMpb;

        /// <summary>MV-854: the 31 flowing locks — owns their own merged dynamic mesh; see that
        /// class's doc for why the spring maths itself lives in the separate, pure <see cref="MaxHair"/>.</summary>
        private MaxHairRig _hairLocks;

        private float _stride;

        /// <summary>MV-678: +1 while the stride is running forwards, -1 backwards. Held across frames
        /// where <c>moveLocal.z</c> sits inside <see cref="StrideDeadband"/> — a pure strafe puts it
        /// near zero, and flipping on the raw sign there makes the direction flicker every frame.
        /// Starts forwards, matching the direction the old, always-forwards stride used to run in.</summary>
        private float _strideDir = 1f;

        /// <summary>How far <c>moveLocal.z</c> has to clear, either side of zero, before the stride
        /// direction is allowed to flip. Picked by looking at the same twin-stick input that already
        /// drives <see cref="TickRun"/>'s lean: a stick pushed hard enough to register as a deliberate
        /// strafe (not noise) sits well under this, and a stick pushed hard enough to register as
        /// travel forwards or back clears it easily.</summary>
        private const float StrideDeadband = 0.15f;

        private float _aim;            // 0 = at the hip, 1 = presented
        private Vector3 _lastPos;
        private Vector3 _velocity;
        private Vector3 _laggedVelocity;

        /// <summary>How far the gadget is presented: 0 at the hip, 1 up and aiming. What a test looks
        /// at to prove the weapon actually comes up when the aim stick does.</summary>
        public float AimPose => _aim;

        /// <summary>Stride phase, in radians. Advances only while he is moving.</summary>
        public float Stride => _stride;

        /// <summary>MV-804: <c>_body</c>'s own resolved local pitch (X-axis), in degrees, signed to
        /// (-180, 180] rather than wrapped to [0, 360) the way <see cref="Quaternion.eulerAngles"/>
        /// reports it — so a test can read the lean's magnitude and direction without reasoning
        /// about wrap-around. The same "expose the resolved value" contract <see cref="Stride"/>
        /// and <see cref="AimPose"/> already make for this rig.</summary>
        public float BodyLeanPitchDegrees
        {
            get
            {
                float x = _body.localRotation.eulerAngles.x;
                return x > 180f ? x - 360f : x;
            }
        }

        /// <summary>MV-730: the shoulder point <see cref="PoseArm"/> stretches the left sleeve from,
        /// in torso space — the same claim <see cref="AimPose"/> makes for the gadget's own pose, here
        /// so a test can prove the shoulder travels through the stride rather than sitting welded to
        /// the torso while only the hand end of the sleeve moves.</summary>
        public Vector3 ShoulderL { get; private set; }

        /// <summary>The mirror of <see cref="ShoulderL"/>, for the right sleeve.</summary>
        public Vector3 ShoulderR { get; private set; }

        /// <summary>MV-1079: the gadget's own world position right now — where the finale's weapon-taken
        /// flash and the exit beat's travelling bolt both originate, so neither effect is invented at
        /// Max's capsule centre. Falls back to this rig's own transform before <see cref="Build"/> has
        /// run (there is nothing better to offer yet).</summary>
        public Vector3 GunWorldPosition => _gun != null ? _gun.position : transform.position;

        // ---------------------------------------------------------------- build

        private void Awake()
        {
            _max = FindFirstObjectByType<PlayerController>();
            if (_max == null) return;

            Instance = this; // MV-1071: published before Build() so a hit landing mid-Awake can still reach us

            _maxCc = _max.GetComponent<CharacterController>();
            _blaster = _max.GetComponent<WaterBlaster>();
            _shoulderRack = _max.GetComponent<ShoulderRack>();

            // MV-1162: seeded before the first TickIdleWave, same reason _lastPos is seeded below —
            // otherwise frame one reads a 0 -> real-health "drop" as damage taken.
            _playerHealth = _max.GetComponent<PlayerHealth>();
            if (_playerHealth != null)
            {
                _lastHealth = _playerHealth.Current;
                _wasAlive = _playerHealth.IsAlive;
            }

            // RuntimeSurfaceDirector honours this, and it covers everything parented below us. Without
            // it, the director classifies each part BY SHAPE and repaints the backpack as a paving
            // stone — what it did to the factory's impeller (YT-78).
            //
            // CharacterSkinDirector does NOT honour it. Staying off Max's transform is what keeps that
            // one out; see the class comment.
            gameObject.AddComponent<KeepsOwnMaterial>();

            _lensMpb = new MaterialPropertyBlock();
            BuildMaterials();

            // The greybox goes — the capsule AND the cube nose that was bolted on so you could tell
            // which way the capsule was pointing (Stage34PlayerScaffold). Their COLLIDERS stay: the
            // CharacterController is what the robots hit and what Max walks the yard with, and only the
            // visual is this ticket's to change (docs/CODE_DRIVEN_SCENES.md).
            foreach (var r in _max.GetComponentsInChildren<MeshRenderer>(includeInactive: true))
            {
                r.enabled = false;
            }

            Build();

            // MV-702: the LPPE gadget only shows once WeaponSystemState.ActivePrimary flips (MV-689's
            // World 2 morph) — both submeshes are already built (see Build()/MaxBody.Build), so this is
            // a visibility flip, not a rebuild. Subscribed once, for the rig's whole lifetime; matched
            // by the unsubscribe in OnDestroy.
            ApplyPrimaryVisual();
            WeaponSystemState.Changed += ApplyPrimaryVisual;

            // MV-770: one recoil kick per shot/rocket, one body lean per Shock hit — matched by the
            // unsubscribe in OnDestroy, same pairing as WeaponSystemState.Changed just above.
            HudSignals.LppePulseFired += OnLppePulseFired;
            HudSignals.RocketMuzzle += OnRocketMuzzle;
            HudSignals.ShockPulseLanded += OnShockPulseLanded;

            // Stand him on Max BEFORE the first frame, or he spends frame one at the world origin and
            // frame two three metres away — and the hair, which reads its whip off how far he actually
            // moved, snaps like he was fired out of a cannon.
            Follow();
            _lastPos = transform.position;
        }

        /// <summary>
        /// Thirteen materials, all OURS. MV-851 replaces the MV-669 hoodie/goggles set (thirteen
        /// materials: Jacket, Hood, Fabric, Goggle and Pouch are gone; Tunic, TunicDark, Glove and Pupil
        /// are new) — the goggles are removed outright (AC2), and the belt's one pouch now shares the
        /// belt's own material rather than carrying a separate one. MV-1133 adds a thirteenth:
        /// <c>Housing</c>, the gadget's own shared housing colour (see <see cref="MaxBody.BuildGunBody"/>).
        ///
        /// Instances of <see cref="MaterialLibrary.Character()"/> — never that material itself, which
        /// is worn by every robot in the yard and by the boss, and tinting it to give Max brown hair
        /// would give the entire cast brown hair.
        ///
        /// Instances rather than one material and thirteen MaterialPropertyBlocks, for the same reason
        /// the boss's rig does it: a property block is what BREAKS SRP batching, and a shared material
        /// instance is what keeps it. Thirteen materials on one shader batch; thirteen blocks do not.
        /// </summary>
        private void BuildMaterials()
        {
            _skinMat = CharacterMaterial("Max_Skin", Skin);
            _hairMat = CharacterMaterial("Max_Hair", Hair);
            // MV-854: no outline — a screen-space hull on a strand this thin is exactly the "charm"
            // trap the class doc's outline section warns about (smaller than its own line, so the hull
            // just buries it in black). Double-sidedness is handled at the mesh level instead (see
            // MaxHairRig.BuildIndices) rather than by a material-level Cull toggle, since this shared
            // character shader hard-codes Cull Back in its main pass.
            _hairRibbonMat = CharacterMaterial("Max_HairRibbon", Hair, outline: false);
            _tunicMat = CharacterMaterial("Max_Tunic", Tunic);
            _tunicDarkMat = CharacterMaterial("Max_TunicDark", TunicDark);
            _beltMat = CharacterMaterial("Max_Belt", Belt);
            _bootMat = CharacterMaterial("Max_Boot", Boot);
            _soleMat = CharacterMaterial("Max_Sole", Sole);
            _gloveMat = CharacterMaterial("Max_Glove", Glove);
            _eyeMat = CharacterMaterial("Max_Eye", Eye);
            _pupilMat = CharacterMaterial("Max_Pupil", Pupil);
            _darkMat = CharacterMaterial("Max_Dark", Dark);
            _metalMat = CharacterMaterial("Max_Metal", Steel);
            _housingMat = CharacterMaterial("Max_Housing", Housing);
        }

        /// <summary>
        /// AN OUTLINE IS A SILHOUETTE DEVICE, AND A 7 cm CHARM HAS NO SILHOUETTE.
        ///
        /// This is the measurement that nearly sank the whole ticket, and it is not obvious until you
        /// look at the shipped frame at the size it actually ships at.
        ///
        /// The character outline is a SCREEN-SPACE inverted hull — <c>positionCS.xy += dir *
        /// _OutlineWidth * positionCS.w</c> — so it holds a constant PIXEL width however far away the
        /// camera is. That is exactly right, and it is why the robots read at any zoom (YT-82). At the
        /// game's real camera it works out around five to eight pixels.
        ///
        /// A robot is ONE primitive, so it wears that as a clean ring. Max is thirty-five, and he wears
        /// THIRTY-FIVE of them. Two things follow, and neither is visible until you look at a real
        /// frame at the size it really ships at:
        ///
        ///   * Any part smaller than the line is SMALLER THAN ITS OWN OUTLINE. The hull swallows it and
        ///     it renders as a solid near-black lozenge. His charms, his hair tufts, his buckles, his
        ///     goggle strap — at gameplay zoom every one of them was pure outline.
        ///   * Every part that pokes into open air contributes its own six-pixel border, and the UNION
        ///     of all those borders — around the arms, the hood, the pack, the shoulders, the gadget —
        ///     is a black halo covering most of a character who is only forty-odd pixels tall.
        ///
        /// Together they turned the player character into a black smudge with an orange hem: measurably
        /// WORSE than the capsule he replaced, which was at least a solid slab of hot orange you could
        /// always find. That is a readability failure, and readability is the first tie-breaker in the
        /// Craft Bible — ahead of both game feel and the house style's love of a thick line.
        ///
        /// So the line is drawn where there is a silhouette to draw it on, and it is drawn THIN. The
        /// big masses are hulled at <see cref="outlineWidth"/>, which was picked by rendering him at
        /// the game's own camera and looking: 0.013 buries him, 0.0045 still eats his arms and his
        /// gadget, 0.003 is an ink line on a kid you can pick out of a fight at a glance. Everything
        /// too small to survive a line goes without one — up close it is a charm, and at gameplay zoom
        /// it is two honest pixels of brass instead of ten dishonest pixels of black.
        /// </summary>
        private Material CharacterMaterial(string name, Color color, bool outline = true)
        {
            // No character shader in this build is a look regression, never a magenta one (YT-58): a
            // plain lit material still draws a correctly coloured kid, just without the outline.
            var template = MaterialLibrary.Character();
            var m = template != null
                ? new Material(template)
                : new Material(MaterialLibrary.SurfaceShader);

            m.name = name;
            m.hideFlags = HideFlags.HideAndDontSave;
            if (m.HasProperty(BaseColorId)) m.SetColor(BaseColorId, color);
            if (m.HasProperty("_Color")) m.SetColor("_Color", color);
            if (m.HasProperty(OutlineWidthId)) m.SetFloat(OutlineWidthId, outline ? outlineWidth : 0f);

            // MV-857: tint Max's own rim toward his own colour instead of leaving the shared roster's
            // cool white — read off whatever the cloned template just handed this instance, rather
            // than reaching into MaterialLibrary's own constants, so a future rim tune there still
            // flows through here automatically.
            if (m.HasProperty(RimColorId) && m.HasProperty(RimStrengthId))
            {
                Color sharedRim = m.GetColor(RimColorId);
                m.SetColor(RimColorId, Color.Lerp(sharedRim, color * 2f, RimTintAmount));
                m.SetFloat(RimStrengthId, MaxRimStrength);
            }

            // MV-857: fill back in whatever diffuse brightness the active world's look is short of
            // World 1's own, computed once here at build time from that look's own key/ambient —
            // never a hard-coded per-world number. Zero in World 1, so his look there is unchanged.
            if (m.HasProperty(EmissionId))
            {
                BackyardLook activeLook = WorldCatalog.ForActivePalette().Look;
                m.SetColor(EmissionId, WorldCompensationEmission(color, activeLook));
            }

            return m;
        }

        // ---------------------------------------------------------------- the kid

        /// <summary>
        /// MV-451: the body is generated geometry now (<see cref="MaxBody"/>), one fused static mesh
        /// in place of the thirty-five hand-placed primitives this method used to assemble part by
        /// part. <see cref="_body"/> (lean) and <see cref="_torso"/> (bob) stay — the whole mesh hangs
        /// under a "Feet" pivot at the torso's own hip offset, so <c>MaxBody</c>'s "feet at y = 0"
        /// coordinates land on the ground exactly the way <see cref="RobotBodies"/> does it for the
        /// robots. <see cref="_hips"/> came back at MV-474: <c>MaxBody.Build</c> hands back two hip
        /// pivots with the boot geometry hanging off them, so <c>TickRun</c>'s stride rotation — which
        /// kept writing <c>_hips[i].localRotation</c> the whole time, into a null-guarded no-op — has
        /// something to turn again. MV-717 brings back the rest of what MV-451 dropped: the gun, both
        /// arms, both hand grips and the head all get wired up below, the same "hand back a rig point,
        /// keep everything else static" pattern the hips already proved out. The hair and charm pivots
        /// (<see cref="_hairPivot"/>/<see cref="_charmPivot"/>) are still gone — out of MV-717's scope,
        /// since the body doc names no static geometry to hang them off.
        /// </summary>
        private void Build()
        {
            _body = Pivot("Body", transform, Vector3.zero);           // leans, at the ground
            _body.localScale = Vector3.one * VisualScale;              // MV-669 rev.2: reverted to 1x
            _torso = Pivot("Torso", _body, new Vector3(0f, HipY, 0f)); // bobs, at the waist

            var feet = Pivot("Feet", _torso, new Vector3(0f, -HipY, 0f));
            var palette = new MaxPalette(_skinMat, _hairMat, _tunicMat, _tunicDarkMat, _beltMat,
                                         _bootMat, _soleMat, _gloveMat, _eyeMat, _pupilMat,
                                         _darkMat, _metalMat, _housingMat);
            var body = MaxBody.Build(feet, palette, HipY);
            _gadgetGlow = body.GadgetGlow;
            _hips[0] = body.Hips[0];
            _hips[1] = body.Hips[1];
            _knees[0] = body.Knees[0];
            _knees[1] = body.Knees[1];

            _rcdaGadget = body.RcdaGadget;
            _lppeGadget = body.LppeGadget;
            _ricochetGadget = body.RicochetGadget;
            _lppeGlow = body.LppeGlow;
            _rackMount = body.RackMount;
            _rackTubeGlow = body.RackTubeGlow;
            // MV-770: the rack's resting local pose, so a per-rocket recoil kick has a fixed point to
            // offset from and return to rather than drifting off whatever TickShoulderRackMount last set.
            if (_rackMount != null) _rackMountBasePos = _rackMount.transform.localPosition;

            // MV-717: wire up the moving parts MV-451's fused mesh dropped (see the class doc's "HE
            // CARRIES THE GADGET" section). All of this happens here, in Build, still inside Awake and
            // before torso or feet have ever been rotated by a tick — the worldPositionStays reparents
            // below only resolve to the right numbers while that holds.
            //
            // The gun: MaxBody handed back "Gun" sitting at feet's own origin, wrapping the gadget at
            // its current (correct, already-shipped) appearance. A pivot placed at GunHipPos/GunHipRot
            // — both already TORSO-space constants — absorbs it with worldPositionStays, so Unity
            // solves "what local offset keeps this rendering exactly where it already is" once, and
            // the result becomes this pivot's own local pose. Hoisting that pivot onto _torso the same
            // way then resolves it to GunHipPos/GunHipRot exactly, because _torso is still at identity
            // rotation at this point in Awake — so TickGadget's very first frame (_aim = 0) sets
            // _gun's transform right back to the pose it is already sitting at. No visual jump.
            var gunRestPivot = Pivot("GunRest", feet, GunHipPos + new Vector3(0f, HipY, 0f));
            gunRestPivot.localRotation = Quaternion.Euler(GunHipRot);
            body.Gun.SetParent(gunRestPivot, worldPositionStays: true);
            gunRestPivot.SetParent(_torso, worldPositionStays: true);
            _gun = gunRestPivot;

            // The hands: fixed grip points MaxBody placed on the gun itself, so they move with it for
            // free — PoseArms only ever reads their world position.
            _handL = body.HandL;
            _handR = body.HandR;

            // The arms: brand-new dynamic sleeves, nothing to preserve visually — straight under the
            // torso, which is the space PoseArm's own math already assumes.
            _armL = body.ArmL;
            _armL.SetParent(_torso, worldPositionStays: false);
            _armR = body.ArmR;
            _armR.SetParent(_torso, worldPositionStays: false);

            // The head: same "preserve what's already correct" hoist as the gun, minus the extra rest
            // pose — nothing ever moved this before, so there is nothing to re-seat it against.
            _head = body.Head;
            _head.SetParent(_torso, worldPositionStays: true);
            _headRestLocalPos = _head.localPosition;   // MV-1386: the neck-fixed pitch offsets from this

            // MV-854: the 31 flowing locks, built once here (like everything else in this method) and
            // driven every LateUpdate from TickHair below. MV-1161: rooted under FaceTilt rather than
            // _head directly, so the locks tilt chin-up along with the face they grow out of instead of
            // staying level while it pitches.
            _hairLocks = new MaxHairRig(body.FaceTilt, _hairRibbonMat);

            // The gadget glow is the only COOL light in the whole cast, against every robot's warm eye
            // (see the class doc). Coloured once here, the same way the old goggle lenses were.
            if (_lensMpb == null) _lensMpb = new MaterialPropertyBlock();
            for (int i = 0; i < _gadgetGlow.Length; i++)
            {
                var r = _gadgetGlow[i];
                if (r == null) continue;
                r.GetPropertyBlock(_lensMpb);
                _lensMpb.SetColor(BaseColorId, Water);
                r.SetPropertyBlock(_lensMpb);
            }

            // MV-702: the LPPE's own lens, tinted separately (see LppeLens's doc for why).
            for (int i = 0; i < _lppeGlow.Length; i++)
            {
                var r = _lppeGlow[i];
                if (r == null) continue;
                r.GetPropertyBlock(_lensMpb);
                _lensMpb.SetColor(BaseColorId, LppeLens);
                r.SetPropertyBlock(_lensMpb);
            }

            // MV-1071: everything under the rig IS the body except the three groups above — those are
            // driven continuously through _lensMpb and the ticket calls them out to leave alone.
            var glowExclude = new HashSet<Renderer>();
            foreach (var r in _gadgetGlow) if (r != null) glowExclude.Add(r);
            foreach (var r in _lppeGlow) if (r != null) glowExclude.Add(r);
            foreach (var r in _rackTubeGlow) if (r != null) glowExclude.Add(r);

            Renderer[] everything = GetComponentsInChildren<Renderer>(true);
            var bodyRenderers = new List<Renderer>(everything.Length);
            foreach (var r in everything) if (!glowExclude.Contains(r)) bodyRenderers.Add(r);
            BodyRenderers = bodyRenderers.ToArray();
        }

        /// <summary>MV-702: shows the gadget submesh matching <see cref="WeaponSystemState.ActivePrimary"/>
        /// and hides the other — both are already built (see <see cref="Build"/>), so this is a
        /// visibility flip, not a rebuild. Runs once at build time and again every time
        /// <see cref="WeaponSystemState.Changed"/> fires (MV-689's World 2 morph is the only thing that
        /// ever actually changes it mid-run).</summary>
        private void ApplyPrimaryVisual()
        {
            WeaponCatalog.PrimaryKind primary = WeaponSystemState.ActivePrimary;
            ApplyPrimaryVisual(_rcdaGadget, _lppeGadget, _ricochetGadget, primary);

            // MV-1196: the launcher's own rail/drum/vent stage also has to re-fit on every RATE
            // level-up, not just on a primary swap — WeaponSystemState.Changed (this method's own
            // subscription) fires for both, so one extra call here covers it without a second handler.
            // MV-1204: CAPACITY's own cell-segment stack rides the same subscription.
            if (primary == WeaponCatalog.PrimaryKind.Ricochet)
            {
                MaxBody.ApplyRicochetRate(_ricochetGadget, WeaponSystemState.RicochetTrackLevel(RicochetTrackKind.Rate));
                MaxBody.ApplyRicochetCapacity(_ricochetGadget, WeaponSystemState.RicochetTrackLevel(RicochetTrackKind.Capacity));
            }
        }

        /// <summary>The toggle rule itself, pulled out as a pure static so an EditMode test can prove
        /// the resolved <c>GameObject.activeSelf</c> state directly off <see cref="MaxBody.Build"/>'s
        /// own output — <see cref="Awake"/> requires a live <see cref="PlayerController"/> in the scene,
        /// which <see cref="MaxBody.Build"/> does not.</summary>
        public static void ApplyPrimaryVisual(GameObject rcdaGadget, GameObject lppeGadget, GameObject ricochetGadget,
            WeaponCatalog.PrimaryKind primary)
        {
            bool lppe = primary == WeaponCatalog.PrimaryKind.Lppe;
            bool ricochet = primary == WeaponCatalog.PrimaryKind.Ricochet;
            if (rcdaGadget != null) rcdaGadget.SetActive(!lppe && !ricochet);
            if (lppeGadget != null) lppeGadget.SetActive(lppe);
            if (ricochetGadget != null) ricochetGadget.SetActive(ricochet);
        }

        private static Transform Pivot(string name, Transform parent, Vector3 at)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, worldPositionStays: false);
            go.transform.localPosition = at;
            return go.transform;
        }

        // ---------------------------------------------------------------- running him

        /// <summary>
        /// LateUpdate, not Update: <see cref="PlayerController"/> moves the CharacterController in
        /// Update, and a Max who followed it in Update would render one frame behind his own hitbox —
        /// visible daylight between the kid and the thing the robots are actually hitting.
        /// </summary>
        private void LateUpdate()
        {
            if (_max == null) return;

            Follow();

            float dt = Time.deltaTime;
            if (dt <= 0f) return;   // paused on the result screen — freeze him mid-stride, don't reset

            Vector3 pos = transform.position;
            _velocity = (pos - _lastPos) / dt;
            _lastPos = pos;

            TickIdleWave(dt);   // before TickRun/TickHeadLag/PoseArms, which all read its pose this frame
            TickRun(dt);
            TickGadget(dt);
            TickShoulderRackMount();
            TickSecondary(dt);
            TickHeadLag(dt);
            TickHair(dt);

            // The sleeves go LAST. They are stretched between the shoulders and the hands, and both of
            // those have just moved.
            PoseArms();
        }

        /// <summary>
        /// Max stands wherever his own feet actually are, facing where he faces.
        ///
        /// His transform's y is his capsule's CENTRE, not his feet — <see cref="_maxCc"/>'s own
        /// <c>center.y</c> and <c>height</c> say by how much, and are read live rather than assumed,
        /// so a future tuning pass to either can never silently detach the drawn kid from his own
        /// collider again. MV-793: this used to hard-code the ground at world y = 0, which is why it
        /// never showed in World 1 (flat ground, always 0) but pinned Max to the floor on every one of
        /// World 2's 33 decks. Yaw only: <see cref="PlayerController"/> only ever turns him on the spot,
        /// and taking his full rotation would let any pitch the controller picks up tip the kid into
        /// the grass.
        /// </summary>
        private void Follow()
        {
            Vector3 p = _max.transform.position;
            float feetY = p.y + _maxCc.center.y - _maxCc.height * 0.5f;
            transform.SetPositionAndRotation(
                new Vector3(p.x, feetY, p.z),
                Quaternion.Euler(0f, _max.transform.eulerAngles.y, 0f));
        }

        /// <summary>
        /// The run cycle: legs, bob, and a lean.
        ///
        /// The lean is into the direction he is TRAVELLING, not the direction he is facing, and those
        /// are routinely different — this is a twin-stick, so he spends most of a fight backpedalling
        /// away from a robot while hosing it down. A kid running backwards leans backwards. Getting
        /// this wrong is what makes a character look like it is being dragged rather than running.
        /// </summary>
        private void TickRun(float dt)
        {
            float speed01 = Mathf.Clamp01(_max.MoveInput.magnitude);

            // Max's own yaw is our yaw, so his move input — which is already in world XZ — has to come
            // back into local space to know whether he is running forwards, backwards, or sideways.
            // Read up here, before the stride update below, because the stride needs the same signed
            // value the lean uses at the bottom of this method.
            Vector3 moveLocal = transform.InverseTransformDirection(
                new Vector3(_max.MoveInput.x, 0f, _max.MoveInput.y));

            // MV-678: moveLocal.z is signed — positive forwards, negative back — so the legs can now
            // run backwards when he does, instead of always playing a forwards cycle while he
            // backpedals. A raw sign flip would flicker every frame during a pure strafe, where
            // moveLocal.z hovers around zero: only cross StrideDeadband to change direction, and hold
            // the last direction while inside it.
            if (moveLocal.z > StrideDeadband) _strideDir = 1f;
            else if (moveLocal.z < -StrideDeadband) _strideDir = -1f;

            // The stride only advances while he is actually moving, so he stops mid-step instead of
            // marching on the spot.
            _stride += strideRate * speed01 * dt * Mathf.PI * 2f * _strideDir;
            if (_stride > Mathf.PI * 2f) _stride -= Mathf.PI * 2f;
            else if (_stride < -Mathf.PI * 2f) _stride += Mathf.PI * 2f;

            float swing = Mathf.Sin(_stride) * legSwing * speed01;
            if (_hips[0] != null) _hips[0].localRotation = Quaternion.Euler(swing, 0f, 0f);
            if (_hips[1] != null) _hips[1].localRotation = Quaternion.Euler(-swing, 0f, 0f);

            // MV-851: the knee, flexing on top of the hip's own thigh swing. Each leg reads a phase
            // half a cycle apart from the other (leg 0 at _stride, leg 1 at _stride + PI — the same
            // "legs[i] at q = p + i*PI" the approved prototype drives), so cos(q) peaks to 1 (fully
            // flexed, 64° at full speed) right as that leg's own thigh swing passes through zero — the
            // moment a real knee bends hardest is the moment the foot is lifting off the ground, not
            // the moment it's planted. max(0, cos(q)) keeps the OTHER half of the cycle (the leg
            // swinging back to plant) nearly straight at kneeFlexBase.
            float kneeL = (Mathf.Max(0f, Mathf.Cos(_stride)) * kneeFlexRange + kneeFlexBase) * speed01;
            float kneeR = (Mathf.Max(0f, Mathf.Cos(_stride + Mathf.PI)) * kneeFlexRange + kneeFlexBase) * speed01;
            if (_knees[0] != null) _knees[0].localRotation = Quaternion.Euler(kneeL, 0f, 0f);
            if (_knees[1] != null) _knees[1].localRotation = Quaternion.Euler(kneeR, 0f, 0f);

            // MV-851: (1 - |sin(phase)|) * bobAmplitude - bobOffset, the approved prototype's own
            // formula — he rises as his legs pass under him (sin ≈ 0) and dips at each footfall
            // (|sin| ≈ 1), the inverse timing of the pre-MV-851 body's Abs(Sin) bob.
            float bounce = (1f - Mathf.Abs(Mathf.Sin(_stride))) * bobAmplitude * speed01 - bobOffset * speed01;

            // MV-717: the breathing idle. The phase always advances — he must never be perfectly
            // frozen — but the amplitude fades to nothing once he is actually moving or presenting the
            // gadget, so it never fights the stride bounce or the aim-in hold.
            _idlePhase += dt * idleBobRate * Mathf.PI * 2f;
            float idleBounce = Mathf.Sin(_idlePhase) * idleBobAmount * (1f - speed01) * (1f - _aim);

            // MV-717: a small roll toward the planted foot, on the same stride phase as the legs — the
            // weight actually shifting underneath him, not just the legs swinging in place.
            float weightShift = -Mathf.Sin(_stride) * weightShiftAngle * speed01;

            // Shoulders counter-rotate against the hips. This is what stops a run cycle from reading as
            // a puppet on a stick. The gadget is parented to the torso, so it swings with him — which
            // is what a thing held in two hands does.
            //
            // MV-851: the torso yaw is now the approved prototype's own dedicated ±torsoYawAngle on the
            // stride phase (was swing * 0.35, a fraction of the thigh-swing angle) — <see
            // cref="_headStrideYaw"/> is the mirrored counter-yaw TickHeadLag composes onto the head.
            float torsoYaw = Mathf.Sin(_stride) * torsoYawAngle * speed01;
            _headStrideYaw = -Mathf.Sin(_stride) * headStrideYawAngle * speed01;
            _torso.localPosition = new Vector3(0f, HipY + bounce + idleBounce, 0f);
            // MV-1162: step 1 of the idle wave — turning to face the camera — rides the same torso
            // yaw the stride counter-rotation already drives, additively (it reads 0 whenever no wave
            // is playing, so this is a no-op the rest of the time).
            _torso.localRotation = Quaternion.Euler(0f, torsoYaw + WaveBodyYaw(), weightShift);

            _moveLean = Quaternion.Slerp(
                _moveLean,
                Quaternion.Euler(moveLocal.z * leanAngle, 0f, -moveLocal.x * leanAngle),
                1f - Mathf.Exp(-14f * dt));

            // MV-770 spec part 2, item 2: "on the SHOCK pulse the whole body leans" — additive on top
            // of the movement lean above, not replacing it, so a Shock landing mid-backpedal still
            // reads as a punch through whatever he is already doing.
            //
            // MV-804: composed fresh from _moveLean each frame, never multiplied into
            // _body.localRotation itself — that field used to be both the Slerp's target-of-record
            // AND the thing the Shock lean multiplied into, so the Shock lean re-applied on top of
            // its own accumulated effect every frame it ran instead of kicking once.
            Quaternion shock = Quaternion.identity;
            if (_shockLeanSeq != null)
            {
                _shockLeanSeq.Tick(dt);
                float u = RecoilAmount(_shockLeanSeq);
                if (u > 0f) shock = Quaternion.Euler(-shockLeanAngle * u, 0f, 0f);
            }
            _body.localRotation = _moveLean * shock;
        }

        /// <summary>MV-770: the eased 0..1 "how far into its kick-then-return" a two-step recoil/lean
        /// <see cref="AnimSequence"/> (step 0 = kick out, step 1 = return) is right now — 0 before it
        /// starts, back to 0 once <see cref="AnimSequence.IsComplete"/>, peaking at 1 exactly at the
        /// step-0/step-1 boundary. Shared by the gun kick, the rack kick and the Shock lean so all
        /// three "kick then return" the same way.</summary>
        private static float RecoilAmount(AnimSequence seq)
        {
            float kickU = seq.Progress(0);
            return kickU < 1f ? kickU : 1f - seq.Progress(1);
        }

        /// <summary>
        /// MV-717: the head yaws slightly behind the body when he turns, then catches up — the
        /// strongest single cue at this size that he is alive rather than a sprite being dragged.
        ///
        /// The rig root snaps to Max's yaw exactly (see <see cref="Follow"/>), so to make the head
        /// APPEAR to lag, its LOCAL yaw is set to the difference between that instant facing and a
        /// smoothed copy of it — the head's world yaw is then the smoothed value, which catches up to
        /// the real one as the smoothing converges. MV-851 composes <see cref="_headStrideYaw"/> (the
        /// stride-synced counter-yaw <c>TickRun</c> computes) on top of that turning lag, rather than
        /// replacing it — the two cues answer different questions ("which way is he turning" vs. "which
        /// leg is forward") and both read at once on a real stride.
        /// </summary>
        private void TickHeadLag(float dt)
        {
            float facingYaw = transform.eulerAngles.y;
            _laggedFacingYaw = Mathf.LerpAngle(_laggedFacingYaw, facingYaw, 1f - Mathf.Exp(-headCatchUp * dt));

            if (_head != null)
                // MV-1162: step 2/6 of the idle wave — the further chin-up and its own return — as an
                // additive local pitch on top of the existing yaw-only head-lag (0 outside a wave).
            {
                Quaternion rot = Quaternion.Euler(WaveHeadPitch(),
                    Mathf.DeltaAngle(facingYaw, _laggedFacingYaw) + _headStrideYaw, 0f);
                _head.localRotation = rot;
                // MV-1386: keep the neck point fixed under the rotation (zero offset for a pure yaw,
                // since the neck lies on the yaw axis, so outside a wave the head is unchanged).
                Vector3 neck = Vector3.Scale(_head.localScale, HeadNeckLocal);
                _head.localPosition = _headRestLocalPos + (neck - rot * neck);
            }
        }

        /// <summary>
        /// MV-854: his hair — the head's own facing (post head-lag, so the ribbons answer the same
        /// "which way is he actually looking" question the head-lag cue just resolved) plus the wind
        /// pushes every lock's spring target; see <see cref="MaxHair.Tick"/> for the maths itself.
        /// </summary>
        private void TickHair(float dt)
        {
            if (_hairLocks == null || _head == null) return;

            float speed01 = Mathf.Clamp01(_max.MoveInput.magnitude);

            Vector3 facing = _head.forward;
            facing.y = 0f;
            facing = facing.sqrMagnitude > 1e-6f ? facing.normalized : Vector3.forward;

            Vector3 windDir = hairWindDirection.sqrMagnitude > 1e-6f
                ? hairWindDirection.normalized
                : MaxHair.WindDirWorld;

            _hairLocks.Tick(dt, facing, speed01, _stride, Time.time, hairWindStrength, windDir);
        }

        /// <summary>
        /// MV-1162 — drives <see cref="_idleWave"/>'s clock and <see cref="_waveSeq"/>'s lifetime.
        /// Resolves the ticket's whole reset list into one bool, exactly as the pure tracker's
        /// contract asks for, then starts/advances/ends the gesture's own AnimSequence.
        ///
        /// Also the single place that gates the whole feature off: dead, or a menu/THE RIG open
        /// (<see cref="ModalFrameRateGate.OpenCount"/>) — neither accrues idle time nor lets a wave
        /// keep playing, per the ticket's "Do not: trigger it in menus, cutscenes, THE RIG or while
        /// dead." <see cref="LateUpdate"/>'s own <c>dt &lt;= 0f</c> guard already covers a hard pause.
        /// </summary>
        private void TickIdleWave(float dt)
        {
            bool alive = _playerHealth == null || _playerHealth.IsAlive;
            bool diedOrRevived = alive != _wasAlive;
            _wasAlive = alive;

            float health = _playerHealth != null ? _playerHealth.Current : 0f;
            bool tookDamage = health < _lastHealth - 0.01f;
            _lastHealth = health;

            // Both of these reset the clock immediately even on the very frame they also freeze or
            // cancel everything below — "resets to 0 on ... any damage Max takes, and Max dying or
            // respawning" reads as a real reset, not merely "nothing happens while dead".
            bool resetNow = diedOrRevived || tookDamage;

            if (!alive || ModalFrameRateGate.OpenCount > 0)
            {
                if (resetNow) _idleWave.Tick(0f, hasInput: true);
                if (_waveSeq != null && !_waveCancelling) BeginWaveCancel();
                TickWaveCancel(dt);
                return;
            }

            // "Any move-stick or aim-stick input, any button tap, any shot fired (manual or
            // automatic)": every primary's own IsFiring already reads straight off IsAiming (see
            // WaterBlaster/PulseLaser/Undertow), so aiming alone covers "a shot fired" for this slice
            // bar DevMode's auto-fire override — _blaster.IsFiring catches that too. There is no
            // button-tap input in this slice yet (no ability is bound to a direct button) to wire up.
            bool hasInput = resetNow
                           || _max.MoveInput.sqrMagnitude > 0.0001f
                           || _max.IsAiming
                           || (_blaster != null && _blaster.IsFiring);

            if (hasInput && _waveSeq != null && !_waveCancelling) BeginWaveCancel();

            bool triggered = _idleWave.Tick(dt, hasInput);

            if (triggered)
            {
                _waveSeq = new AnimSequence(IdleWaveSteps);
                _waveCancelling = false;
                _waveCancelT = 0f;
                return;
            }

            if (_waveCancelling)
            {
                TickWaveCancel(dt);
                return;
            }

            if (_waveSeq != null)
            {
                _waveSeq.Tick(dt);
                // The gesture's own motion is done (2.6 s); let the idle clock start counting a fresh
                // 20 s while _waveSeq itself stays alive — every step's Progress is already settled at
                // its own final value (body yaw at 1, arm/head back at 0), which IS "holds facing the
                // camera" with no further code needed.
                if (_waveSeq.IsComplete) _idleWave.EndWave();
            }
        }

        private void BeginWaveCancel()
        {
            _waveCancelling = true;
            _waveCancelT = 0f;
        }

        /// <summary>Advances the 0.15 s cancel-out and tears <see cref="_waveSeq"/> down once it's
        /// spent — <see cref="_waveSeq"/> is never ticked further once cancelling starts, so every
        /// Wave* pose method below keeps reading the exact pose it was cancelled from, fading only via
        /// <see cref="WaveCancelFade"/>.</summary>
        private void TickWaveCancel(float dt)
        {
            if (!_waveCancelling) return;
            _waveCancelT += dt;
            if (_waveCancelT >= WaveCancelSeconds)
            {
                _waveSeq = null;
                _waveCancelling = false;
            }
        }

        private float WaveCancelFade => _waveCancelling
            ? Mathf.Clamp01(1f - _waveCancelT / WaveCancelSeconds)
            : 1f;

        /// <summary>The shared "kick then return" read two adjacent AnimSequence steps make: 0 before
        /// <paramref name="riseStep"/> starts, 1 once it completes and held there until
        /// <paramref name="fallStep"/> starts, then back to 0 as that one completes. Same shape as this
        /// class's own <see cref="RecoilAmount"/>, generalised to <see cref="IdleWaveSteps"/>' two
        /// non-adjacent rise/fall pairs (head: 1/5, arm: 2/4) rather than RecoilAmount's hard-coded
        /// 0/1.</summary>
        private static float KickThenReturn(AnimSequence seq, int riseStep, int fallStep)
        {
            float rise = seq.Progress(riseStep);
            return rise < 1f ? rise : 1f - seq.Progress(fallStep);
        }

        /// <summary>Step 1: the extra torso yaw, in degrees, to turn and then hold facing the camera —
        /// 0 whenever <see cref="_waveSeq"/> is null (the rest of the time).</summary>
        private float WaveBodyYaw()
        {
            if (_waveSeq == null) return 0f;
            float toCamera = Mathf.DeltaAngle(transform.eulerAngles.y, WaveFacingYawDegrees);
            return toCamera * _waveSeq.Progress(0) * WaveCancelFade;
        }

        /// <summary>Steps 2/6: the extra head pitch, in degrees (negative = further chin-up).</summary>
        private float WaveHeadPitch()
        {
            if (_waveSeq == null) return 0f;
            return WaveHeadPitchDegrees * KickThenReturn(_waveSeq, 1, 5) * WaveCancelFade;
        }

        /// <summary>Steps 3/5: 0..1, how raised the off-hand arm is right now.</summary>
        private float WaveArmFactor()
        {
            if (_waveSeq == null) return 0f;
            return KickThenReturn(_waveSeq, 2, 4) * WaveCancelFade;
        }

        /// <summary>Step 4: the raised hand's side-to-side rock, in degrees, about the torso's forward
        /// axis — 3 full cycles over the step's own 1.2 s, zero at both ends (an integer number of
        /// cycles), so it hands off cleanly to/from the raise and lower steps either side of it.</summary>
        private float WaveRockDegrees()
        {
            if (_waveSeq == null) return 0f;
            float u = _waveSeq.Progress(3);
            return Mathf.Sin(u * WaveRockCycles * Mathf.PI * 2f) * WaveRockAmplitudeDegrees * WaveCancelFade;
        }

        /// <summary>
        /// Up to aim, down to run — the pose the GDD asks for by name, and the only thing on screen
        /// that says the gadget is live before the water does.
        /// </summary>
        private void TickGadget(float dt)
        {
            bool aiming = _max.IsAiming;
            float target = aiming ? 1f : 0f;

            // MV-717: a brief anticipation dip before the raise. Kicked only on the false-to-true edge
            // (not on release, and not re-kicked while already aiming) and decayed linearly over
            // anticipationDuration; Sin(t * PI) shapes it into a bump that starts and ends at zero so
            // it blends cleanly into the lerp below rather than snapping in and out.
            if (aiming && !_wasAiming) _anticipation = 1f;
            _wasAiming = aiming;
            _anticipation = Mathf.Max(0f, _anticipation - dt / anticipationDuration);

            _aim = Mathf.Lerp(_aim, target, 1f - Mathf.Exp(-presentSpeed * dt));

            GadgetPose(_aim, out Vector3 pos, out Quaternion rot);
            pos.y -= Mathf.Sin(_anticipation * Mathf.PI) * anticipationDip;

            // A kick while the water is actually flowing. Not while merely AIMING: the blaster stops
            // firing when the energy runs out (YT-80), and a gun that keeps bucking on an empty tank is
            // a gun that is lying to you about whether you still have ammo.
            if (_blaster != null && _blaster.IsFiring)
            {
                // Along the gadget's own axis, so the kick is always backwards down the barrel.
                float shudder = Mathf.Sin(Time.time * 47f) * 0.35f + 0.65f;
                pos -= rot * Vector3.forward * (recoil * shudder);
            }

            // MV-770 spec part 2, item 2: one discrete kick per LPPE pulse, on top of (not instead of)
            // the RCDA's own continuous shudder above — the two primaries are never live at once
            // (WeaponSystemState.ActivePrimary), so in practice only one of these is ever non-zero.
            if (_gunRecoilSeq != null)
            {
                _gunRecoilSeq.Tick(dt);
                pos -= rot * Vector3.forward * (weaponRecoilDistance * RecoilAmount(_gunRecoilSeq));
            }

            // MV-717: the gadget is a real rig point again (see Build) — the gun raises to aim, and the
            // arms follow it (see PoseArms).
            if (_gun == null) return;
            _gun.localPosition = pos;
            _gun.localRotation = rot;
        }

        /// <summary>MV-702: shows the Shoulder Rack mount once <see cref="ShoulderRack.IsBought"/> (AC2,
        /// carried over from MV-694's own placeholder), and glows its three tubes from dim to bright as
        /// <see cref="ShoulderRack.ReloadFraction01"/> climbs back to 1 — "tubes glow as they reload".</summary>
        private void TickShoulderRackMount()
        {
            bool bought = _shoulderRack != null && _shoulderRack.IsBought;
            if (_rackMount != null && _rackMount.activeSelf != bought) _rackMount.SetActive(bought);

            // MV-770 spec part 2, item 2: "on a rocket salvo, one kick per rocket" — ticked whether or
            // not the mount is currently shown, same "the rocket already left, the visual finishes"
            // shape as ProcessPendingLaunches keeps firing regardless of IsBought.
            if (_rackMount != null && _rackRecoilSeq != null)
            {
                _rackRecoilSeq.Tick(Time.deltaTime);
                float u = RecoilAmount(_rackRecoilSeq);
                _rackMount.transform.localPosition = _rackMountBasePos + Vector3.back * (weaponRecoilDistance * u);
            }

            if (!bought || _rackTubeGlow == null) return;

            Color glow = Color.Lerp(RackTubeCharging, RackTubeReady, _shoulderRack.ReloadFraction01);
            for (int i = 0; i < _rackTubeGlow.Length; i++)
            {
                var r = _rackTubeGlow[i];
                if (r == null) continue;
                r.GetPropertyBlock(_lensMpb);
                _lensMpb.SetColor(BaseColorId, glow);
                r.SetPropertyBlock(_lensMpb);
            }
        }

        // ---------------------------------------------------------------- weapon recoil (MV-770)

        private AnimSequence NewRecoilSequence() => new AnimSequence(new[]
        {
            new AnimStep(0f, weaponRecoilKickSeconds, AnimEase.OutQuad),
            new AnimStep(weaponRecoilKickSeconds, weaponRecoilReturnSeconds, AnimEase.OutQuad),
        });

        private void OnLppePulseFired(Vector3 worldPos, Vector3 forward) => _gunRecoilSeq = NewRecoilSequence();

        private void OnRocketMuzzle(Vector3 worldPos, Vector3 forward) => _rackRecoilSeq = NewRecoilSequence();

        /// <summary>MV-891: Shock lands per-ROBOT, every 4th pulse hit on that same robot
        /// (<c>PulseLaser.ShockHitInterval</c>) — independent of frame time, so a handful of
        /// independently-tracked robots can each cross that threshold within the same ~0.15s window
        /// (<see cref="shockLeanKickSeconds"/> + <see cref="shockLeanReturnSeconds"/>), and a higher
        /// Rate track level only shortens that window further. <see cref="MaxWorlds.Feel.GameFeel"/>
        /// already guards its own hit-stop half of this same signal with a shared cooldown, precisely
        /// so "a stream through a crowd" can't "freeze time several times a second" and "stutter, not
        /// punch" (its own doc comment) — but the lean half had no equivalent guard, so it kept
        /// restarting mid-return on every qualifying hit instead of letting one kick resolve before
        /// the next could start, reading as a shudder instead of the single punctuation lean it is
        /// meant to be. Guarding on the sequence's own completion (rather than duplicating GameFeel's
        /// tuned interval) keeps the two effects the player perceives as one moment in sync without
        /// hardcoding a second copy of that number here.</summary>
        private void OnShockPulseLanded(Vector3 worldPos)
        {
            if (_shockLeanSeq != null && !_shockLeanSeq.IsComplete) return;
            _shockLeanSeq = new AnimSequence(new[]
            {
                new AnimStep(0f, shockLeanKickSeconds, AnimEase.OutQuad),
                new AnimStep(shockLeanKickSeconds, shockLeanReturnSeconds, AnimEase.OutQuad),
            });
        }

        /// <summary>
        /// The hair and the charms lag behind him, then catch up.
        ///
        /// A smoothed velocity trails the real one; the DIFFERENCE between them is how hard he just
        /// changed direction, and that is what the hair reacts to. Take off at a sprint and it blows
        /// back; stop dead and it swings forward past him. It costs one Vector3 and it is most of what
        /// separates a character from a statue being slid around a lawn.
        /// </summary>
        private void TickSecondary(float dt)
        {
            _laggedVelocity = Vector3.Lerp(_laggedVelocity, _velocity, 1f - Mathf.Exp(-whipCatchUp * dt));

            // In HIS space, so a hard left turn throws the hair to his right and not to the world's.
            Vector3 lag = transform.InverseTransformDirection(_laggedVelocity - _velocity);
            lag = Vector3.ClampMagnitude(lag, 6f);

            var tilt = Quaternion.Euler(lag.z * whip * 0.1f, 0f, -lag.x * whip * 0.1f);

            if (_hairPivot != null)
            {
                _hairPivot.localRotation = Quaternion.Slerp(_hairPivot.localRotation, tilt,
                                                            1f - Mathf.Exp(-18f * dt));
            }

            if (_charmPivot != null)
            {
                // The charms swing on the stride as well as on the turn — they are hanging off a bag
                // on a running kid, and a bag bounces.
                float swing = Mathf.Sin(_stride * 2f) * 7f * Mathf.Clamp01(_max.MoveInput.magnitude);
                _charmPivot.localRotation = Quaternion.Slerp(
                    _charmPivot.localRotation,
                    tilt * Quaternion.Euler(swing, 0f, 0f),
                    1f - Mathf.Exp(-13f * dt));
            }
        }

        /// <summary>
        /// MV-717: while not aiming, the arms swing opposite the legs off the same stride phase — so
        /// they cannot drift out of sync with the walk — and blend out to the fixed hand-on-gun grip as
        /// <see cref="_aim"/> rises. The left arm swings opposite the LEFT leg (i.e. with the right, per
        /// a natural contralateral gait), and the right arm the mirror.
        ///
        /// MV-730 (Lee: "the top part of his arms are glued to his body when he walks"): the shoulder
        /// point below now carries its own (smaller) share of the same swing — see
        /// <see cref="shoulderSwingAmplitude"/>. Before this fix the shoulder passed to <see
        /// cref="PoseArm"/> only ever moved via <see cref="ShoulderAimOffset"/> (aim-only), so while
        /// running the near end of the sleeve sat at a completely static point and only the hand end
        /// travelled — a box pivoting from a point that never moves reads as welded to the torso.
        /// </summary>
        private void PoseArms()
        {
            Vector3 aimOffset = Vector3.Lerp(ShoulderRestOffset, ShoulderAimOffset, _aim);

            float speed01 = Mathf.Clamp01(_max.MoveInput.magnitude);
            float swingL = -Mathf.Sin(_stride) * armSwingAmplitude * speed01;
            float swingR = Mathf.Sin(_stride) * armSwingAmplitude * speed01;

            // The shoulder travels through a fraction of the same swing, fading out as he aims (the aim
            // pose fixes the shoulder via ShoulderAimOffset instead) — see this method's own doc.
            float shoulderSwingL = -Mathf.Sin(_stride) * shoulderSwingAmplitude * speed01 * (1f - _aim);
            float shoulderSwingR = Mathf.Sin(_stride) * shoulderSwingAmplitude * speed01 * (1f - _aim);

            Vector3 shoulderL = new Vector3(-ShoulderX - aimOffset.x, ShoulderY + aimOffset.y, aimOffset.z + shoulderSwingL);
            Vector3 shoulderR = new Vector3(ShoulderX + aimOffset.x, ShoulderY + aimOffset.y, aimOffset.z + shoulderSwingR);
            ShoulderL = shoulderL;
            ShoulderR = shoulderR;

            // A relaxed arm hangs DOWN from the shoulder, not level with it — ArmHangDrop is that
            // vertical reach, roughly to hip height. Without it the swing target sits at shoulder
            // height and only ever moves in Z, so FromToRotation only ever sees two possible
            // directions (the swing's sign) instead of a continuously varying angle — the arm would
            // twitch between two poses instead of swinging through them.
            Vector3 freeL = shoulderL + new Vector3(0f, -ArmHangDrop, swingL);
            Vector3 freeR = shoulderR + new Vector3(0f, -ArmHangDrop, swingR);

            // Both hands settle on the gun's fixed grip points as _aim rises (Part 1's HandL/HandR,
            // parented to the gadget so they cannot come off it); at _aim = 0 the arm swing above is
            // what actually reaches, since there is nothing to grip while he is just running.
            Vector3 targetL = _handL != null
                ? Vector3.Lerp(freeL, _torso.InverseTransformPoint(_handL.position), _aim)
                : freeL;
            Vector3 targetR = _handR != null
                ? Vector3.Lerp(freeR, _torso.InverseTransformPoint(_handR.position), _aim)
                : freeR;

            // MV-1162: step 3/4/5 of the idle wave, on the LEFT arm — MV-730's own split has the RIGHT
            // hand as the one that operates the gadget (rises to drive it) and the LEFT merely bracing,
            // so the left is "the arm NOT holding the gun" the ticket means. 0 outside a wave, so this
            // is a no-op the rest of the time; _aim is already 0 whenever a wave can be playing (aiming
            // is itself input, which cancels the wave the same tick), so it never fights the gun grip.
            float waveArm = WaveArmFactor();
            if (waveArm > 0f)
            {
                Vector3 raised = shoulderL + Quaternion.Euler(0f, 0f, WaveRockDegrees()) * WaveRaiseOffset;
                targetL = Vector3.Lerp(targetL, raised, waveArm);
            }

            if (_zeroPointHand.HasValue) targetR = _torso.InverseTransformPoint(_zeroPointHand.Value);   // MV-1605

            PoseArm(_armL, shoulderL, targetL);
            PoseArm(_armR, shoulderR, targetR);
        }

        /// <summary>
        /// One sleeve, stretched from a shoulder to wherever the hand is reaching this frame.
        ///
        /// There is no elbow and there is no IK. The sleeve is a box whose length is however far the
        /// target happens to be, which means the arm CANNOT come off the gadget once it settles there —
        /// and a hand floating next to its own gun is the single most obvious way a rig like this
        /// breaks. The cost is that his arms stretch by a few centimetres between the hip carry and the
        /// aim; at the size he is actually drawn, that is a fraction of a pixel.
        ///
        /// All of it in torso space: the shoulder and the target are both already given in that space
        /// (see <see cref="PoseArms"/>), so nothing here has to touch world coordinates or care that he
        /// is bobbing.
        /// </summary>
        private void PoseArm(Transform arm, Vector3 shoulder, Vector3 targetLocal)
        {
            if (arm == null) return;

            Vector3 along = targetLocal - shoulder;

            float len = along.magnitude;
            if (len < 0.01f) return;

            arm.localPosition = (shoulder + targetLocal) * 0.5f;
            arm.localRotation = Quaternion.FromToRotation(Vector3.down, along / len);
            arm.localScale = new Vector3(SleeveWidth, len, SleeveWidth);
        }

        private void OnDestroy()
        {
            if (Instance == this) Instance = null; // MV-1071

            WeaponSystemState.Changed -= ApplyPrimaryVisual;
            HudSignals.LppePulseFired -= OnLppePulseFired;
            HudSignals.RocketMuzzle -= OnRocketMuzzle;
            HudSignals.ShockPulseLanded -= OnShockPulseLanded;

            // Instances, and ours: nothing else points at them, so nothing else has to be told.
            Kill(_skinMat); Kill(_hairMat); Kill(_hairRibbonMat); Kill(_tunicMat); Kill(_tunicDarkMat);
            Kill(_beltMat); Kill(_bootMat); Kill(_soleMat); Kill(_gloveMat); Kill(_eyeMat);
            Kill(_pupilMat); Kill(_darkMat); Kill(_metalMat); Kill(_housingMat);

            // MV-854: the merged hair mesh is a runtime instance too — nothing else destroys it when
            // the GameObject that renders it goes down with the rest of this rig.
            _hairLocks?.DestroyResources();
        }

        private static void Kill(Material m)
        {
            if (m != null) Destroy(m);
        }
    }
}
