using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using Unity.Cinemachine;
using UnityEngine;
using UnityEngine.Profiling;
using static UnityEngine.Object;
using MaxWorlds.Arena;
using MaxWorlds.Bosses;
using MaxWorlds.CameraRig;
using MaxWorlds.Combat;
using MaxWorlds.Core;
using MaxWorlds.Enemies;
using MaxWorlds.Factories;
using MaxWorlds.Intro;
using MaxWorlds.Pickups;
using MaxWorlds.Player;
using MaxWorlds.Rendering;
using MaxWorlds.Save;
using MaxWorlds.UI;
using MaxWorlds.VFX;
using MaxWorlds.Weapons;

namespace MaxWorlds.Dev
{
    /// <summary>Thrown by a <see cref="CapturePreset"/>'s <c>Prepare</c>/shot setup to abort the run
    /// with a reason, in place of the old per-director "Fail(why); yield break;" idiom.</summary>
    public sealed class CaptureAbortException : Exception
    {
        public CaptureAbortException(string reason) : base(reason) { }
    }

    /// <summary>One screenshot to take once a preset's <c>Prepare</c> has run: a name, a callback that
    /// positions the camera / mutates world state for exactly this shot, and optional extra absolute
    /// paths to mirror the PNG to verbatim (for the odd fixed-filename design-review copy).</summary>
    public sealed class CaptureShot
    {
        public readonly string Name;
        public readonly Func<Camera, IEnumerator> Setup;
        public readonly string[] MirrorPaths;

        /// <summary>MV-1024: optional pixel readback of the exact <see cref="Texture2D"/> <see cref="CaptureDirector.Capture"/>
        /// is about to encode to PNG — for a rendered-colour AC (Tier 3, CLAUDE.md's testing policy)
        /// that needs a measured value in the hand-off report, not a second render and not an
        /// EditMode test asserting the authored constant.</summary>
        public readonly Action<Texture2D> Measure;

        public CaptureShot(string name, Func<Camera, IEnumerator> setup, string[] mirrorPaths = null, Action<Texture2D> measure = null)
        {
            Name = name;
            Setup = setup;
            MirrorPaths = mirrorPaths;
            Measure = measure;
        }
    }

    /// <summary>Everything one capture invocation needs: the flag/marker that arms it, where it
    /// writes, how big, which scene, and the shot(s) to take. A visual ticket supplies one of these
    /// to <see cref="CapturePresets"/> instead of writing a new director/entry-point pair (MV-592) —
    /// see CC_AUTONOMY.md's guardrail on new files under Runtime/Dev or Editor.</summary>
    public sealed class CapturePreset
    {
        public string Key;
        public string LogTag;
        public string Flag;
        public string ArmFile;
        public string HeadlessMarker;
        public string DoneFileName;
        public string Scene = "Assets/_Project/Scenes/Backyard_Slice.unity";

        /// <summary>MV-1263: the name of the <see cref="QualitySettings"/> level this preset must
        /// render under (e.g. "Mobile"), resolved by <see cref="CaptureDirector.ApplyQualityLevel"/>
        /// against <see cref="QualitySettings.names"/> rather than a hard-coded index -- a capture
        /// launched against the standalone .exe otherwise renders under whatever quality level
        /// Standalone defaults to (<c>ProjectSettings/QualitySettings.asset</c>'s own
        /// <c>m_PerPlatformDefaultQuality.Standalone</c>, "PC"/HDR-on), never the LDR tier the real
        /// iPhone/WebGL build ships under. Null/empty leaves the active quality level untouched, same as
        /// every preset before this one.</summary>
        public string QualityLevelName;

        public int Width;
        public int Height;
        public int SuperSample = 2;
        public bool DisableBrain = true;
        public string[] OutputDirs;
        public double TimeoutSeconds = 90;

        /// <summary>Runs once, before scene load — for state (like RigState unlocks) that has to be in
        /// place before some other system's own Awake bakes a decision from it.</summary>
        public Action BeforeSceneLoad;

        /// <summary>Runs once after the camera/aspect/brain are set up, before the shot loop.</summary>
        public Func<Camera, IEnumerator> Prepare;

        public List<CaptureShot> Shots;

        /// <summary>Best-effort teardown after every shot has been captured.</summary>
        public Action Cleanup;

        /// <summary>Extra lines appended to the done-marker report (diagnostics only — nothing parses
        /// past the leading "ok"/"fail" token, so this is log fidelity, not behaviour).</summary>
        public Func<string> ExtraReport;
    }

    /// <summary>The single reusable capture director (MV-592) that supersedes the per-ticket
    /// director/entry-point pairs that used to accumulate one pair per human-check screenshot AC.
    /// Self-installs only when a <see cref="CapturePresets"/> entry is armed (its command-line flag or
    /// <c>Temp/*.arm</c> marker is present), otherwise never touches the game — same INERT-unless-armed
    /// contract every one of the old directors had. Positions <c>Camera.main</c>, renders to a
    /// supersampled <see cref="RenderTexture"/>, and writes PNG(s), driven entirely by the armed
    /// preset's data and callbacks.</summary>
    public sealed class CaptureDirector : MonoBehaviour
    {
        private CapturePreset _preset;
        private string _failReason;

        /// <summary>MV-1263: the quality level index <see cref="Run"/> switched FROM, so
        /// <see cref="Finish"/>/<see cref="Fail"/> can put it back. Null when <see cref="CapturePreset.QualityLevelName"/>
        /// is unset, or once it has already been restored -- restoring exactly once matters for
        /// <see cref="CaptureEntryPoint.RunFromMenu"/>, the one capture path that keeps the live Editor
        /// session running afterward instead of exiting the process.</summary>
        private int? _prevQualityLevel;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void RunBeforeSceneLoadHooks()
        {
            foreach (var preset in CapturePresets.All.Values)
                if (preset.BeforeSceneLoad != null && IsArmed(preset)) preset.BeforeSceneLoad();
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            var preset = ArmedPreset();
            if (preset == null) return;
            if (FindFirstObjectByType<CaptureDirector>() != null) return;
            var director = new GameObject("CaptureDirector:" + preset.Key).AddComponent<CaptureDirector>();
            director._preset = preset;
        }

        private static CapturePreset ArmedPreset()
        {
            foreach (var preset in CapturePresets.All.Values)
                if (IsArmed(preset)) return preset;
            return null;
        }

        /// <summary>Is any preset currently armed? Public so the Home screen (MV-1032) can take the
        /// same skip-the-modal bypass PressKitDirector/UiScreensDirector/PerfCaptureDirector already
        /// use, routing a capture run through <c>HomeScreen.StartSlot</c>'s clean wipe instead of
        /// trusting whatever a stale <see cref="SaveSystem.ActiveSlot"/> already points at — a capture
        /// must never resume a live/saved run.</summary>
        public static bool Armed() => ArmedPreset() != null;

        private static bool IsArmed(CapturePreset preset)
        {
            foreach (var a in Environment.GetCommandLineArgs())
                if (string.Equals(a, preset.Flag, StringComparison.OrdinalIgnoreCase)) return true;
            try { return File.Exists(preset.ArmFile); } catch { return false; }
        }

        /// <summary>Set the moment <see cref="Finish"/> or <see cref="Fail"/> writes the done-marker —
        /// <see cref="Watchdog"/>'s cue that it no longer needs to force one (MV-1032).</summary>
        private bool _done;

        private void Start()
        {
            StartCoroutine(Run());
            StartCoroutine(Watchdog());
        }

        /// <summary>Independent of anything <see cref="Run"/> awaits on: an unattended capture can hang
        /// for reasons no preset-authored wait sees coming (MV-1032) — Max dying mid-shot freezes
        /// <see cref="Time.timeScale"/>, which used to freeze every preset wait built on scaled
        /// <see cref="Time.time"/> right along with it. This timer runs on <see cref="Time.unscaledTime"/>
        /// so it keeps counting through a frozen game, and forces the same <see cref="Fail"/> path any
        /// other capture failure takes once <see cref="CapturePreset.TimeoutSeconds"/> is up — so a
        /// headless run always exits via its own done-marker instead of hanging for the editor-side
        /// watchdog (<c>CaptureEntryPoint.PollHeadless</c>) to notice.</summary>
        private IEnumerator Watchdog()
        {
            var preset = _preset;
            float deadline = Time.unscaledTime + (float)preset.TimeoutSeconds;
            while (!_done && Time.unscaledTime < deadline) yield return null;
            if (_done) yield break;

            var liveDirs = new List<string>();
            foreach (var dir in preset.OutputDirs)
            {
                try { Directory.CreateDirectory(dir); liveDirs.Add(dir); }
                catch { /* best effort — Fail() below falls back to "." if this stays empty */ }
            }
            Fail(preset, liveDirs, $"watchdog: exceeded TimeoutSeconds ({preset.TimeoutSeconds}s) with no result");
        }

        private IEnumerator Run()
        {
            var preset = _preset;
            var liveDirs = new List<string>();
            foreach (var dir in preset.OutputDirs)
            {
                try { Directory.CreateDirectory(dir); liveDirs.Add(dir); }
                catch (Exception e)
                {
                    if (liveDirs.Count == 0) { Fail(preset, liveDirs, $"couldn't create output dir {dir}: {e.Message}"); yield break; }
                    LogWarn(preset, $"secondary output dir unavailable ({dir}): {e.Message}");
                }
            }
            Log(preset, $"{preset.Key} capture starting -> {liveDirs[0]}" + (liveDirs.Count > 1 ? $" (+{liveDirs.Count - 1} more)" : ""));

            var cam = Camera.main;
            if (cam == null) { Fail(preset, liveDirs, "no Camera.main in the scene"); yield break; }
            if (preset.DisableBrain && cam.TryGetComponent<CinemachineBrain>(out var brain)) brain.enabled = false;
            cam.aspect = (float)preset.Width / preset.Height;

            if (!string.IsNullOrEmpty(preset.QualityLevelName))
            {
                try { _prevQualityLevel = ApplyQualityLevel(preset.QualityLevelName); }
                catch (CaptureAbortException ex) { Fail(preset, liveDirs, ex.Message); yield break; }
                Log(preset, $"quality level set to '{preset.QualityLevelName}'");
            }

            if (preset.Prepare != null)
            {
                yield return Drive(preset.Prepare(cam));
                if (_failReason != null) { Fail(preset, liveDirs, _failReason); yield break; }
            }

            foreach (var shot in preset.Shots)
            {
                yield return Drive(shot.Setup(cam));
                if (_failReason != null) { Fail(preset, liveDirs, _failReason); yield break; }
                Capture(preset, liveDirs, cam, shot);
            }

            preset.Cleanup?.Invoke();
            Finish(preset, liveDirs);
        }

        /// <summary>Pumps a nested setup/prepare IEnumerator, catching any exception (MV-1032: not just
        /// a deliberate <see cref="CaptureAbortException"/> — an unplanned one, e.g. a reflection call
        /// failing or a null scene reference, used to end the coroutine with no done-marker at all,
        /// which is exactly what left CI hanging until the watchdog took over) into
        /// <see cref="_failReason"/> instead of letting it fault the whole coroutine — a plain
        /// try/catch can't wrap a yield, so the MoveNext() driving happens inside the try and the yield
        /// happens outside it.</summary>
        private IEnumerator Drive(IEnumerator inner)
        {
            while (true)
            {
                bool more;
                try { more = inner.MoveNext(); }
                catch (Exception ex)
                {
                    _failReason = ex is CaptureAbortException ? ex.Message : ex.ToString();
                    yield break;
                }
                if (!more) yield break;
                yield return inner.Current;
            }
        }

        private void Capture(CapturePreset preset, List<string> liveDirs, Camera cam, CaptureShot shot)
        {
            int rw = preset.Width * preset.SuperSample, rh = preset.Height * preset.SuperSample;
            var rt = new RenderTexture(rw, rh, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            var small = new RenderTexture(preset.Width, preset.Height, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            var tex = new Texture2D(preset.Width, preset.Height, TextureFormat.RGB24, false);
            var prevTarget = cam.targetTexture;
            var prevActive = RenderTexture.active;
            try
            {
                cam.targetTexture = rt;
                cam.Render();
                cam.targetTexture = prevTarget;

                Graphics.Blit(rt, small);
                RenderTexture.active = small;
                tex.ReadPixels(new Rect(0, 0, preset.Width, preset.Height), 0, 0);
                tex.Apply();

                shot.Measure?.Invoke(tex);

                byte[] png = tex.EncodeToPNG();
                for (int i = 0; i < liveDirs.Count; i++)
                {
                    string path = Path.Combine(liveDirs[i], shot.Name + ".png");
                    try
                    {
                        File.WriteAllBytes(path, png);
                        if (i == 0) Log(preset, $"wrote {shot.Name}.png");
                    }
                    catch (Exception e)
                    {
                        if (i == 0) throw;
                        LogWarn(preset, $"secondary write failed for {shot.Name}: {e.Message}");
                    }
                }

                if (shot.MirrorPaths != null)
                {
                    foreach (var mp in shot.MirrorPaths)
                    {
                        try
                        {
                            Directory.CreateDirectory(Path.GetDirectoryName(mp));
                            File.WriteAllBytes(mp, png);
                            Log(preset, $"wrote {mp}");
                        }
                        catch (Exception e) { LogWarn(preset, $"couldn't write {mp}: {e.Message}"); }
                    }
                }
            }
            finally
            {
                RenderTexture.active = prevActive;
                cam.targetTexture = prevTarget;
                Destroy(tex);
                rt.Release(); Destroy(rt);
                small.Release(); Destroy(small);
            }
        }

        private void Finish(CapturePreset preset, List<string> liveDirs)
        {
            if (_done) return;
            _done = true;
            if (_prevQualityLevel.HasValue) { RestoreQualityLevel(_prevQualityLevel.Value); _prevQualityLevel = null; }
            var manifest = new System.Text.StringBuilder();
            foreach (var shot in preset.Shots) manifest.Append(shot.Name).Append(".png\n");
            string report = "ok\n" + manifest + (preset.ExtraReport?.Invoke() ?? "");
            File.WriteAllText(Path.Combine(liveDirs[0], preset.DoneFileName), report);
            Log(preset, preset.Key + " capture complete. " + report);
            QuitIfStandalonePlayer(0);
        }

        private void Fail(CapturePreset preset, List<string> liveDirs, string why)
        {
            if (_done) return;
            _done = true;
            if (_prevQualityLevel.HasValue) { RestoreQualityLevel(_prevQualityLevel.Value); _prevQualityLevel = null; }
            LogWarn(preset, preset.Key + " capture aborted: " + why);
            try
            {
                string dir = liveDirs.Count > 0 ? liveDirs[0] : ".";
                File.WriteAllText(Path.Combine(dir, preset.DoneFileName), "fail: " + why + "\n");
            }
            catch { /* best effort */ }
            QuitIfStandalonePlayer(1);
        }

        /// <summary>MV-1063: every preset above was written for <see cref="CaptureEntryPoint"/>'s
        /// Editor-Play-Mode harness, which stops play mode and exits the EDITOR process itself once the
        /// done-marker lands — nothing here ever quit a running PLAYER. A ticket whose AC specifically
        /// needs player-build evidence (not Editor evidence — shader-variant stripping and other
        /// build-only effects don't reproduce in the Editor) launches the already-built standalone .exe
        /// with this preset's own command-line flag instead of going through the Editor at all; without
        /// this, that process would sit at its done-marker forever under <c>-batchmode</c>, since nothing
        /// else ever calls <see cref="Application.Quit"/> for it. A no-op in the Editor (Play Mode exits
        /// via <c>EditorApplication.isPlaying = false</c> in <see cref="CaptureEntryPoint"/> instead,
        /// same as it always has — this never fires there).</summary>
        private static void QuitIfStandalonePlayer(int exitCode)
        {
            if (Application.isEditor) return;
            Application.Quit(exitCode);
        }

        private static void Log(CapturePreset preset, string m) => Debug.Log($"{preset.LogTag} {m}");
        private static void LogWarn(CapturePreset preset, string m) => Debug.LogWarning($"{preset.LogTag} {m}");

        /// <summary>MV-1263: resolves <paramref name="levelName"/> against <see cref="QualitySettings.names"/>
        /// -- never a hard-coded index, since index 0/1 flip meaning the moment a level is added or
        /// reordered in <c>ProjectSettings/QualitySettings.asset</c> -- and switches the active quality
        /// level to it. Public (this project carries no <c>InternalsVisibleTo</c> back to the EditMode
        /// test assembly, same reasoning <c>WorldCatalog</c>/<c>MusicDirector</c>/etc. already give for
        /// their own test seams) so both <see cref="Run"/> and the MV-1263 EditMode test drive the exact
        /// same resolution instead of the test re-deriving it independently.</summary>
        /// <returns>The quality level index that was active before the switch, for
        /// <see cref="RestoreQualityLevel"/>.</returns>
        /// <exception cref="CaptureAbortException"><paramref name="levelName"/> isn't a name in
        /// <see cref="QualitySettings.names"/>.</exception>
        public static int ApplyQualityLevel(string levelName)
        {
            int idx = Array.IndexOf(QualitySettings.names, levelName);
            if (idx < 0)
                throw new CaptureAbortException($"quality level '{levelName}' not found in " +
                    $"QualitySettings.names ({string.Join(", ", QualitySettings.names)})");
            int prev = QualitySettings.GetQualityLevel();
            QualitySettings.SetQualityLevel(idx, applyExpensiveChanges: true);
            return prev;
        }

        /// <summary>Puts back the quality level <see cref="ApplyQualityLevel"/> switched away from.</summary>
        public static void RestoreQualityLevel(int previousLevel) =>
            QualitySettings.SetQualityLevel(previousLevel, applyExpensiveChanges: true);

        /// <summary>MV-1266: the production <see cref="FixedAngleCameraRig"/>'s own resolved play
        /// distance/pitch, built fresh off a probe component rather than copied as a literal — the
        /// same "read off the built rig, not a constant" seam
        /// <c>CameraFramingTests.CommittedDistance</c> already uses for the rig itself. Public so
        /// <see cref="BuildMv1266ReefPlayCameraCheck"/>'s own report and its EditMode test read the
        /// SAME resolution instead of the test re-deriving it independently.</summary>
        public static (float Distance, float Pitch) ResolveProductionCameraPose()
        {
            var go = new GameObject("Mv1266RigProbe");
            try
            {
                var rig = go.AddComponent<FixedAngleCameraRig>();
                rig.ApplyDeviceDefault();
                return (rig.Distance, rig.Pitch);
            }
            finally
            {
                if (Application.isPlaying) Destroy(go); else DestroyImmediate(go);
            }
        }

        /// <summary>Tolerance for <see cref="IsUnoccludedSample"/>'s own "did the ray actually reach the
        /// sample point" distance check -- metres of float/collider-geometry slop to absorb, not a
        /// deliberately generous margin. The map floor and every <c>MapRuntime</c> wall are exact boxes
        /// (<c>GameObject.CreatePrimitive</c>'s own collider, resized to the authored dimensions), so an
        /// unoccluded ray should land within millimetres of the sample's own distance from the camera.</summary>
        private const float OcclusionTolerance = 0.1f;

        /// <summary>MV-1276: the ground-truth answer to "is the first thing the camera actually draws at
        /// <paramref name="worldPos"/> really there, or is something nearer occluding it" -- a real
        /// <see cref="Physics.Raycast"/> aimed FROM the camera toward the sample point. Before this,
        /// every <c>BuildMv1274HangarCheck</c> sample trusted <c>cam.WorldToViewportPoint</c> plus a raw
        /// pixel index with no occlusion test at all (zero <see cref="Physics.Raycast"/> calls existed
        /// anywhere in this file) -- every sample reported whatever was DRAWN at that screen pixel, never
        /// confirmed against what was actually at that world point. Two of AC4's six falloff samples sat
        /// pinned within 5 luma of the frame's own brightest pixel across three relighting rounds, unmoved
        /// by halving the lamp pool or changing which lamp was probed: the probe was reading the Hangar's
        /// wall-top cap neon drawn over the floor at that screen position, never the floor itself.
        ///
        /// Public so <c>BuildMv1274HangarCheck</c>'s own AC3/AC4/AC5 probes and the MV-1276 EditMode test
        /// drive the exact same resolution instead of the test re-deriving it independently (same
        /// "test and production share one seam" contract <see cref="ApplyQualityLevel"/> and
        /// <see cref="ResolveProductionCameraPose"/> already use). <paramref name="accept"/> decides
        /// whether the first thing the ray actually hits counts -- the floor
        /// (<c>c => c.GetComponentInParent&lt;StructuralFloor&gt;() != null</c>) for a floor sample, or a
        /// specific robot's own collider for a body sample -- checked BEFORE the distance-to-target
        /// comparison, not after: an AC5 body sample (<c>robot.position + up * 0.4</c>) sits inside that
        /// same robot's own collider, not on its surface, so the ray reaches that collider's near face a
        /// little short of <paramref name="worldPos"/>'s own distance even with nothing else in the way.
        /// Gating on distance first would reject a robot's own body sample as occluded by itself.</summary>
        /// <param name="rejectionReason">Human-readable cause when this returns false: "camera-at-target"
        /// (degenerate zero-length ray), "no-collider-hit" (nothing was hit within range at all),
        /// "occluded-by:&lt;name&gt;" (something that fails <paramref name="accept"/>, hit well short of
        /// <paramref name="worldPos"/>'s own distance), or "unexpected-hit:&lt;name&gt;" (something that
        /// fails <paramref name="accept"/>, hit at ~that same distance -- overlapping geometry, not a
        /// nearer occluder). <c>null</c> when this returns true.</param>
        public static bool IsUnoccludedSample(Camera cam, Vector3 worldPos, Func<Collider, bool> accept,
            out string rejectionReason)
        {
            Vector3 origin = cam.transform.position;
            Vector3 delta = worldPos - origin;
            float dist = delta.magnitude;
            if (dist < 1e-4f)
            {
                rejectionReason = "camera-at-target";
                return false;
            }

            if (!Physics.Raycast(origin, delta / dist, out RaycastHit hit, dist + OcclusionTolerance, ~0,
                    QueryTriggerInteraction.Ignore))
            {
                rejectionReason = "no-collider-hit";
                return false;
            }
            // Accept-first, not distance-first: an AC5 body sample (robot.position + up * 0.4) sits
            // INSIDE that same robot's own collider, not on its surface, so the ray hits that collider's
            // own near face a little short of worldPos's own distance even when nothing else is in the
            // way -- gating on distance before accept would reject a robot's own body sample as
            // "occluded by itself". Whatever the ray hits first still has to pass accept(), so a genuine
            // occluder (something else, nearer) is still rejected -- only the "it's the right thing, just
            // not sitting exactly at worldPos's own distance" case is let through.
            if (accept(hit.collider))
            {
                rejectionReason = null;
                return true;
            }
            rejectionReason = hit.distance < dist - OcclusionTolerance
                ? $"occluded-by:{hit.collider.name}"
                : $"unexpected-hit:{hit.collider.name}";
            return false;
        }

        /// <summary>MV-1277: <see cref="IsUnoccludedSample"/>'s own counterpart for an occluder that
        /// carries no <see cref="Collider"/> at all -- <see cref="Physics.Raycast"/> can never see one,
        /// which is exactly the gap <c>ShipKit</c>'s dressing/VFX sits in (its own class doc: "nothing
        /// here carries a collider"). Casts the identical camera-to-<paramref name="worldPos"/> ray
        /// <see cref="IsUnoccludedSample"/> uses, but tests each <paramref name="candidates"/> renderer's
        /// engine-resolved <see cref="Renderer.bounds"/> AABB (MV-465 Tier 2 -- a resolved value, not an
        /// authored constant) instead of a physics collider. Returns the nearest candidate whose bounds
        /// the ray crosses strictly before reaching <paramref name="worldPos"/> (a millimetre-scale
        /// epsilon, NOT <see cref="OcclusionTolerance"/> -- that 0.1 m budget was tuned for
        /// <see cref="Physics.Raycast"/>'s own box-collider slop, and is far too generous here: at a
        /// shallow camera angle a thin occluder can sit only centimetres nearer, in straight-line camera
        /// distance, than the floor point it visually hides), or <c>null</c> when none do -- i.e.
        /// <paramref name="worldPos"/> has a clear bearing from <paramref name="cam"/>. An AABB test is
        /// coarser than the mesh itself, but is enough to name the specific piece a differential
        /// culling-mask capture already proved is (or isn't) sitting between the camera and a sample
        /// point -- it never has to carry the merge on its own.</summary>
        public static Renderer FindColliderFreeOccluder(Camera cam, Vector3 worldPos, IEnumerable<Renderer> candidates)
        {
            const float BoundsEpsilon = 1e-3f;
            Vector3 origin = cam.transform.position;
            Vector3 delta = worldPos - origin;
            float dist = delta.magnitude;
            if (dist < 1e-4f) return null;
            var ray = new Ray(origin, delta / dist);

            Renderer nearest = null;
            float nearestDist = dist - BoundsEpsilon;
            foreach (Renderer r in candidates)
            {
                if (r == null || !r.enabled || !r.gameObject.activeInHierarchy) continue;
                if (r.bounds.IntersectRay(ray, out float hitDist) && hitDist < nearestDist)
                {
                    nearest = r;
                    nearestDist = hitDist;
                }
            }
            return nearest;
        }

        /// <summary>The middle of the largest <see cref="ZoneKind.Open"/> room on the loaded map, or
        /// null if no map is loaded. Shared by any preset that wants to frame a shot away from the
        /// Entry room's hedges/flower beds (previously duplicated per-director).</summary>
        internal static Vector3? OpenZoneCenter()
        {
            var path = FindFirstObjectByType<BackyardPath>();
            if (path == null || path.Map == null || path.Map.zones == null) return null;

            MapZone best = null;
            foreach (var z in path.Map.zones)
            {
                if (z == null || z.Kind != ZoneKind.Open) continue;
                if (best == null || z.width * z.depth > best.width * best.depth) best = z;
            }
            return best?.Center;
        }

        /// <summary>MV-1209 root cause: a bare <c>cam.Render()</c> with the camera's own
        /// <c>targetTexture</c> left null renders to the screen backbuffer — which does not exist
        /// under <c>-batchmode</c> and kills the Editor process natively (exit -1073740791 /
        /// 0xC0000409 <c>STATUS_STACK_BUFFER_OVERRUN</c>, no managed exception, no stack trace, no
        /// crash dump). Six presets (MV693Replicator, MV699Sludgequeen, MV775ReplicatorMachine,
        /// MV1018Anchorhead, MV738SludgeCheck, MV769SludgeTreatment) had each separately pasted a
        /// throwaway <c>cam.Render()</c> a few frames before their real shot, on a since-stale
        /// diagnosis ("URP Render Graph throws once on the session's first manual Render() call") —
        /// bisected on MV1201CityRelay by stripping the preset down to nothing but this one call
        /// (CapturePresets with zero extra GameObjects, no Replicator, still crashed identically;
        /// removing only this render-to-backbuffer call made it exit 0, see MV-1209's fix comment for
        /// the four isolation runs). <see cref="CaptureDirector.Capture"/>'s own render a few frames
        /// later never crashed, in any preset, ever — because it always targets an explicit
        /// <see cref="RenderTexture"/> first. This helper gives a "warm-up" render the same safe
        /// destination, at the shared call site every preset above now goes through, rather than each
        /// one gambling on the backbuffer again.</summary>
        internal static void WarmUpRender(Camera cam)
        {
            var prevTarget = cam.targetTexture;
            var rt = RenderTexture.GetTemporary(Mathf.Max(cam.pixelWidth, 4), Mathf.Max(cam.pixelHeight, 4),
                24, RenderTextureFormat.ARGB32);
            try
            {
                cam.targetTexture = rt;
                cam.Render();
            }
            finally
            {
                cam.targetTexture = prevTarget;
                RenderTexture.ReleaseTemporary(rt);
            }
        }
    }

    /// <summary>Registry of every armable capture preset, keyed by <see cref="CapturePreset.Key"/>.
    /// Migrated from four of the nine former per-ticket director/entry-point pairs (MV-592) —
    /// HealthBarCluster, MissileTrail (MV-508), WaterGroundTrail (MV-555), MV585ForceField — chosen
    /// because none of them are referenced by any .bat or by another capture director, so migrating
    /// them carries no risk to the cc-verify.bat gate or to RobotRosterDirector/MsaaComparisonDirector's
    /// existing coupling. See MV-592's hand-off comment for which pairs were deliberately left bespoke
    /// and why.</summary>
    public static class CapturePresets
    {
        public static readonly Dictionary<string, CapturePreset> All = Build();

        /// <summary>A shot whose framing was already finished by the preset's own Prepare — nothing
        /// left to do before Capture() fires.</summary>
        private static IEnumerator NoSetup(Camera cam) { yield break; }

        private static Dictionary<string, CapturePreset> Build()
        {
            var d = new Dictionary<string, CapturePreset>(StringComparer.OrdinalIgnoreCase);
            void Add(CapturePreset p) => d[p.Key] = p;

            Add(BuildHealthBarCluster());
            Add(BuildMissileTrail());
            Add(BuildWaterGroundTrail());
            Add(BuildMv585ForceField());
            Add(BuildMv606Hud("mv6061920", "-mv6061920shot", "Temp/mv6061920.arm", "Temp/mv6061920.headless",
                "_mv6061920_done.txt", "MV-606-1920", 1920, 1080));
            Add(BuildMv606Hud("mv606phone", "-mv606phoneshot", "Temp/mv606phone.arm", "Temp/mv606phone.headless",
                "_mv606phone_done.txt", "MV-606-phone", 852, 393)); // 852x393: the project's own iPhone-landscape convention (see UiScreensDirector)
            Add(BuildMv617WaterReach());
            Add(BuildMv616SentinelBeam());
            Add(BuildMv674TeleportCrackle());
            Add(BuildMv693Replicator());
            Add(BuildMv702LppeShoulderRack());
            Add(BuildMv699Sludgequeen());
            Add(BuildIntroHandoffFrame());
            Add(BuildMv738SludgeCheck());
            Add(BuildMv769SludgeTreatment());
            Add(BuildMv742StormdrainCheck());
            Add(BuildMv750DressingCheck());
            Add(BuildMv754LightCheck());
            Add(BuildMv755StormdrainDressingCheck());
            Add(BuildMv758LppeSalvo());
            Add(BuildMv759GateDoorsCheck());
            Add(BuildMv770RocketSalvo());
            Add(BuildMv1025RocketFireEvent());
            Add(BuildMv773GrateLurker());
            Add(BuildMv775ReplicatorMachine());
            Add(BuildMv1201CityRelay());
            Add(BuildMv1294Pylon());
            Add(BuildMv1227AssemblyCradle());
            Add(BuildMv1229PodLaunch());
            Add(BuildMv818CoverCheck());
            Add(BuildMv819PipeCheck());
            Add(BuildMv821DeckWalkwayCheck());
            Add(BuildMv822HazardBandingCheck());
            Add(BuildMv825LppeFire());
            Add(BuildMv824LitGroundCheck());
            Add(BuildMv857MaxWorld2Colors());
            Add(BuildMv913MissileLauncherCheck());
            Add(BuildMv939W2ColorCheck());
            Add(BuildMv965Corridor());
            Add(BuildMv1693Transition(arrival: false));
            Add(BuildMv1693Transition(arrival: true));
            Add(BuildMv1126Ramp());
            Add(BuildMv967Corridor());
            Add(BuildMv993Crossing());
            Add(BuildMv1018Anchorhead());
            Add(BuildMv1024SentinelColorCheck());
            Add(BuildMv1019ReefFloorCheck());
            Add(BuildMv1094EdgeWallCheck());
            Add(BuildMv1063ReefFixCheck());
            Add(BuildMv1064UndertowLatchCheck());
            Add(BuildMv1121UndertowBeamCheck());
            Add(BuildMv1097ShedLaserBeamCheck());
            Add(BuildMv1112GroundFillCheck());
            Add(BuildMv1113SentinelArrival());
            Add(BuildMv1196RicochetLook());
            Add(BuildMv1211LightMissileLook());
            Add(BuildMv1205CityGroundCheck());
            Add(BuildMv1207CityBrightnessCheck());
            Add(BuildMv1215ReefKitSheet());
            Add(BuildMv1230ShipKitSheet());
            Add(BuildMv1231BreakerLook());
            Add(BuildMv1232HangarBayCheck());
            Add(BuildMv1241OrbitalsLook());
            Add(BuildMv1242HelmsmanLook());
            Add(BuildMv1369HelmsmanBridge());
            Add(BuildMv1245EndShotCheck());
            Add(BuildMv1249MothershipLookCheck());
            Add(BuildMv1356LookRolloutCheck());
            Add(BuildMv1278EliteCheck());
            Add(BuildMv1274HangarCheck());
            Add(BuildMv1250ReefLookCheck());
            Add(BuildMv1251ReefStructureKitCheck());
            Add(BuildMv1255ReefWallDetailCheck());
            Add(BuildMv1256ReefFloorDetailCheck());
            Add(BuildMv1257ReefAmbientCheck());
            Add(BuildMv1258ReefSetPiecesCheck());
            Add(BuildMv1260ShipWallDressingCheck());
            Add(BuildMv1266ReefPlayCameraCheck());
            Add(BuildMv1295HatcheryClamLook());
            Add(BuildMv1299Gridlock());
            Add(BuildMv1320SecretCover());
            Add(BuildMv1321Vault());
            Add(BuildMv1403RealVault());
            Add(BuildMv1532ShieldedDevice());
            Add(BuildMv1631TetherInventory());
            Add(BuildMv1404VaultKey());
            Add(BuildMv1409PylonCable());
            Add(BuildMv1412Wedge());
            Add(BuildMv1413ShieldedPlate());
            Add(BuildMv1417CanisterBlast());
            Add(BuildMv1419CityBarricades());
            Add(BuildMv1423LiveCityA3());
            Add(BuildMv1418CityA13());
            Add(BuildMv1332HangarBloomCheck());
            Add(BuildMv1334ReefDeckBusyCheck());
            Add(BuildMv1335CurrentLaneCheck());
            Add(BuildMv1336ShipGlowCapCheck());
            Add(BuildMv1337CradleRingThinCheck());
            Add(BuildMv1338CradleHueCheck());
            Add(BuildMv1339ReefHullPanelCheck());
            Add(BuildMv1340ReefBrightnessCheck());
            Add(BuildMv1342ReefAquaticLookCheck());
            Add(BuildMv1349ReefLookCheck());
            Add(BuildMv1354LightMissilePowerLook());
            Add(BuildMv1373OrbitalsPowerLook());
            Add(BuildMv1375ProjectorLimeLook());
            Add(BuildMv1343ThermalCaptureCheck());
            Add(BuildMv1345OrbitalLook());
            Add(BuildMv1426ArcStrikerMark());
            Add(BuildMv1429MarksmanBolter());
            Add(BuildMv1435MarksmanWheels());
            Add(BuildMv1448RocketCrate());
            Add(BuildMv1478PartsCache());
            Add(BuildMv1470CityReefCorridor());
            Add(BuildCityReefCorridorPreset("MV-1473", "mv1473cityreefv2", "-mv1473shot", new[] { 0.15f, 0.50f, 0.85f },
                new[] { "MV-1473-1-street-15pct", "MV-1473-2-quay-50pct", "MV-1473-3-gantry-85pct" }));
            Add(BuildMv1472CityStreetLook());
            Add(BuildMv1483CityMood());
            Add(BuildMv1486CityPools());
            Add(BuildMv1502Railing());
            Add(BuildMv1499CityCar());
            Add(BuildMv1506CarBay());
            Add(BuildMv1507RepairRecharge());
            Add(BuildMv1698RepairBayPad());
            Add(BuildMv1510Overshield());
            Add(BuildMv1511EmpPulse());
            Add(BuildMv1512Overdrive());
            Add(BuildMv1513Bottomless());
            Add(BuildMv1524EdgeIcons());
            Add(BuildMv1526BoosterTray());
            Add(BuildMv1667HudBars());
            Add(BuildMv1684PylonPlacement());
            Add(BuildMv1687Pylon());
            Add(BuildMv1554BottomlessTray());
            Add(BuildMv1561LppeBolt());
            Add(BuildMv1605ZeroPointWave());
            Add(BuildMv1608MaxModel());
            Add(BuildMv1612Weapons());
            Add(BuildMv1613RigTurntable());
            Add(BuildMv1436A5TopDown());
            return d;
        }

        // ---- HealthBarCluster (MV-473) -------------------------------------------------------

        private static Vector3 HealthBarClusterOffset(int i) => i switch
        {
            0 => new Vector3(-0.6f, 0f, 0.4f),
            1 => new Vector3(0.6f, 0f, 0.4f),
            2 => new Vector3(0f, 0f, -0.5f),
            _ => new Vector3(0f, 0f, 0.6f),   // the Bruiser, front and centre — largest silhouette closest to camera
        };

        /// <summary>Same greybox recipe RobotRosterDirector's own BuildRobot uses — the shipped
        /// no-prefab spawn path, minus pooling this one-shot capture doesn't need.</summary>
        private static GameObject BuildClusterRobot(EnemyKind kind, Vector3 at)
        {
            EnemyArchetype a = EnemyArchetype.Of(kind);
            var go = GameObject.CreatePrimitive(a.Shape == EnemyShape.Box ? PrimitiveType.Cube : PrimitiveType.Capsule);
            go.name = $"HealthBarCluster {kind}";
            go.transform.SetPositionAndRotation(new Vector3(at.x, a.SpawnHeight, at.z), Quaternion.identity);
            go.transform.localScale = a.BodyScale;

            var cc = go.AddComponent<CharacterController>();
            float lateral = Mathf.Max(a.BodyScale.x, a.BodyScale.z);
            cc.height = a.ColliderHeight / Mathf.Max(a.BodyScale.y, 1e-4f);
            cc.radius = a.ColliderRadius / Mathf.Max(lateral, 1e-4f);
            cc.center = Vector3.zero;

            var e = go.AddComponent<RobotEnemy>();
            e.Apply(a);
            e.SetCutsceneFrozen(true);   // MV-1081: hold the pose — nothing in this shot for it to chase

            go.AddComponent<MaxWorlds.VFX.RobotRig>();
            return go;
        }

        private static CapturePreset BuildHealthBarCluster()
        {
            var clusterMix = new[] { EnemyKind.Rusher, EnemyKind.Rusher, EnemyKind.Rusher, EnemyKind.Bruiser };
            const float clusterSpacing = 1.1f;
            string primary = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "docs", "press", "health-bar-cluster"));
            const string secondary = @"C:\Dev\MaxVsTheWorlds-Images\_screens\health-bar-cluster";

            GameObject[] cluster = null;
            GameObject[] offscreen = null;
            float pitch = 0f, distance = 0f;
            int liveCount = 0;
            double resolveMicros = 0;

            IEnumerator Prepare(Camera cam)
            {
                var rig = FindFirstObjectByType<FixedAngleCameraRig>();
                pitch = rig != null ? rig.Pitch : 60f;
                distance = rig != null ? rig.Distance : 24.284037f;

                var max = GameObject.FindGameObjectWithTag("Player");
                Vector3 focusBase = CaptureDirector.OpenZoneCenter()
                    ?? (max != null ? max.transform.position + max.transform.forward * 6f : Vector3.forward * 6f);

                for (int i = 0; i < 4; i++) yield return null;   // let the self-installing systems dress the world first

                cluster = new GameObject[clusterMix.Length];
                for (int i = 0; i < clusterMix.Length; i++)
                {
                    Vector3 at = focusBase + HealthBarClusterOffset(i) * clusterSpacing;
                    cluster[i] = BuildClusterRobot(clusterMix[i], at);
                }

                int scattered = Mathf.Max(0, EnemySpawner.GlobalMaxLiveEnemies - clusterMix.Length);
                offscreen = new GameObject[scattered];
                for (int i = 0; i < scattered; i++)
                {
                    Vector3 at = focusBase + new Vector3(60f + i * 2f, 0f, 60f);
                    offscreen[i] = BuildClusterRobot(i % 4 == 0 ? EnemyKind.Bruiser : EnemyKind.Rusher, at);
                }

                for (int i = 0; i < 3; i++) yield return null;   // let the rigs build and the declutter pass settle

                var rot = Quaternion.Euler(pitch, 0f, 0f);
                cam.transform.SetPositionAndRotation(focusBase - rot * Vector3.forward * distance, rot);

                yield return null;
                yield return null;

                resolveMicros = WorldHealthBarDeclutter.LastResolveMicroseconds;
                liveCount = WorldHealthBar.LastShowingCount;
            }

            return new CapturePreset
            {
                Key = "healthbarcluster",
                LogTag = "[HealthBarCluster]",
                Flag = "-healthbarcluster",
                ArmFile = "Temp/healthbarcluster.arm",
                HeadlessMarker = "Temp/healthbarcluster.headless",
                DoneFileName = "_healthbarcluster_done.txt",
                Width = 1920,
                Height = 1080,
                OutputDirs = new[] { primary, secondary },
                TimeoutSeconds = 120,
                Prepare = Prepare,
                Shots = new List<CaptureShot> { new CaptureShot("cluster", NoSetup) },
                Cleanup = () =>
                {
                    if (cluster != null) foreach (var go in cluster) if (go != null) Destroy(go);
                    if (offscreen != null) foreach (var go in offscreen) if (go != null) Destroy(go);
                },
                ExtraReport = () => $"pitch={pitch:F2}deg distance={distance:F3}m\n" +
                                     $"declutter pass at {liveCount} live robots: {resolveMicros:F1} microseconds\n",
            };
        }

        // ---- MissileTrail (MV-508 AC6) --------------------------------------------------------

        private static CapturePreset BuildMissileTrail()
        {
            const float pitch = 60f;
            const float distance = 3f;
            const float travelDistanceForShot = 1.2f;
            const int maxSettleFrames = 300;

            string outDir = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "docs", "press", "missile-trail"));
            const string mirrorPath = @"C:\Dev\MaxVsTheWorlds-Images\MV-508-missile-trail.png";

            HomingMissile missile = null;
            GameObject fakeTarget = null;

            IEnumerator Setup(Camera cam)
            {
                for (int i = 0; i < 4; i++) yield return null;   // let the self-installing systems dress the world first

                var max = GameObject.FindGameObjectWithTag("Player");
                Vector3 focus = CaptureDirector.OpenZoneCenter()
                    ?? (max != null ? max.transform.position + max.transform.forward * 6f : Vector3.forward * 6f);

                Vector3 origin = focus + new Vector3(-4f, 0f, 0f);
                Vector3 targetPos = focus + new Vector3(500f, 0f, 0f);
                fakeTarget = new GameObject("MissileTrailCapture_FakeTarget");
                fakeTarget.transform.position = targetPos;

                missile = HomingMissile.Fire(origin, fakeTarget.transform, speed: 4.5f, damage: 1f, splashRadius: 1f);

                int frame = 0;
                while (missile != null && frame < maxSettleFrames &&
                       Vector3.Distance(missile.transform.position, origin) < travelDistanceForShot)
                {
                    yield return null;
                    frame++;
                }

                if (missile == null)
                {
                    Destroy(fakeTarget);
                    throw new CaptureAbortException("the missile detonated (geometry or contact) before it had travelled far enough to frame");
                }

                // Frame and render on the SAME tick the distance check passed — any further yield here
                // would let the missile move again before Capture()'s manual cam.Render() actually fires.
                var rot = Quaternion.Euler(pitch, 0f, 0f);
                Vector3 mp = missile.transform.position;
                cam.transform.SetPositionAndRotation(mp - rot * Vector3.forward * distance, rot);

                // Reseed the trail deterministically — headless real-time frames can spike past the
                // trail's own 0.12s memory window, ageing it out to nothing between Updates.
                var trail = missile.GetComponent<TrailRenderer>();
                if (trail != null)
                {
                    trail.Clear();
                    Vector3 back = -missile.transform.forward;
                    for (int i = 6; i >= 0; i--) trail.AddPosition(mp + back * (0.08f * i));
                }
            }

            return new CapturePreset
            {
                Key = "missiletrail",
                LogTag = "[MissileTrailCapture]",
                Flag = "-missiletrail",
                ArmFile = "Temp/missiletrail.arm",
                HeadlessMarker = "Temp/missiletrail.headless",
                DoneFileName = "_missiletrail_done.txt",
                Width = 1920,
                Height = 1080,
                OutputDirs = new[] { outDir },
                TimeoutSeconds = 90,
                Shots = new List<CaptureShot>
                {
                    new CaptureShot("missile-in-flight", Setup, new[] { mirrorPath }),
                },
                Cleanup = () =>
                {
                    if (missile != null) Destroy(missile.gameObject);
                    if (fakeTarget != null) Destroy(fakeTarget);
                },
            };
        }

        // ---- WaterGroundTrail (MV-555) --------------------------------------------------------

        private static CapturePreset BuildWaterGroundTrail()
        {
            const string outDir = @"C:\Dev\MaxVsTheWorlds-Images";
            const float pitch = 60f;
            const int maxSettleFrames = 90;

            GameObject maxGo = null;
            PlayerController player = null;
            FieldInfo facingField = null;
            WaterBlaster blaster = null;

            IEnumerator Prepare(Camera cam)
            {
                DevMode.Enabled = true;
                DevMode.Invincible = true;
                DevMode.InfiniteEnergy = true;
                DevMode.AutoFire = true;

                for (int i = 0; i < 4; i++) yield return null;

                maxGo = GameObject.FindGameObjectWithTag("Player");
                if (maxGo == null) throw new CaptureAbortException("no Player-tagged Max in the scene");
                facingField = typeof(PlayerController).GetField("_facing", BindingFlags.NonPublic | BindingFlags.Instance);
                player = maxGo.GetComponent<PlayerController>();
                blaster = maxGo.GetComponent<WaterBlaster>();

                var hud = FindFirstObjectByType<HudController>();
                if (hud != null) hud.gameObject.SetActive(false);
            }

            IEnumerator AimFireAndCapture(Camera cam, Vector3 dir)
            {
                if (player != null && facingField != null) facingField.SetValue(player, dir);

                int frame = 0;
                while (frame < maxSettleFrames && Vector3.Angle(maxGo.transform.forward, dir) > 1f)
                {
                    yield return null;
                    frame++;
                }
                for (int i = 0; i < 10; i++) yield return null;   // let the stream + ground trail build up

                float range = blaster != null ? blaster.Range : WaterBlaster.DefaultRange;
                Vector3 focus = maxGo.transform.position; focus.y = 1f;
                var rot = Quaternion.Euler(pitch, 0f, 0f);
                float distance = Mathf.Max(8f, range * 1.8f);
                cam.transform.SetPositionAndRotation(focus - rot * Vector3.forward * distance, rot);

                yield return null;
            }

            return new CapturePreset
            {
                Key = "watergroundtrail",
                LogTag = "[MV555Capture]",
                Flag = "-mv555shots",
                ArmFile = "Temp/mv555.arm",
                HeadlessMarker = "Temp/mv555.headless",
                DoneFileName = "_mv555_done.txt",
                Width = 1133,
                Height = 744,
                OutputDirs = new[] { outDir },
                TimeoutSeconds = 90,
                Prepare = Prepare,
                Shots = new List<CaptureShot>
                {
                    new CaptureShot("MV-555-left", cam => AimFireAndCapture(cam, Vector3.left)),
                    new CaptureShot("MV-555-right", cam => AimFireAndCapture(cam, Vector3.right)),
                },
            };
        }

        // ---- MV585ForceField (MV-585 AC6) -----------------------------------------------------

        private static CapturePreset BuildMv585ForceField()
        {
            const string outDir = @"C:\Dev\MaxVsTheWorlds-Images";

            IEnumerator Setup(Camera cam)
            {
                var maxGo = GameObject.FindGameObjectWithTag("Player");
                if (maxGo == null) throw new CaptureAbortException("no Player-tagged Max in the scene");
                var abilities = maxGo.GetComponent<PlayerAbilities>();
                if (abilities == null) throw new CaptureAbortException("Max has no PlayerAbilities");

                var hud = FindFirstObjectByType<HudController>();
                if (hud == null) throw new CaptureAbortException("no HudController in the scene");

                abilities.ForceActivateForceFieldForTuning();

                // Let HudController's own Update tick the label from the freshly-raised bubble.
                for (int i = 0; i < 3; i++) yield return null;

                hud.gameObject.SetActive(true);
                int ui = LayerMask.NameToLayer("UI");
                if (ui >= 0) cam.cullingMask |= (1 << ui);
                var hudCanvas = hud.GetComponentInChildren<Canvas>(true);
                if (hudCanvas != null)
                {
                    hudCanvas.renderMode = RenderMode.ScreenSpaceCamera;
                    hudCanvas.worldCamera = cam;
                    hudCanvas.planeDistance = 1f;
                }

                yield return null;
            }

            return new CapturePreset
            {
                Key = "mv585forcefield",
                LogTag = "[MV585Capture]",
                Flag = "-mv585shot",
                ArmFile = "Temp/mv585.arm",
                HeadlessMarker = "Temp/mv585.headless",
                DoneFileName = "_mv585_done.txt",
                Width = 852,
                Height = 393,
                DisableBrain = false,   // the shot never repositions the camera — Cinemachine keeps driving it
                OutputDirs = new[] { outDir },
                TimeoutSeconds = 90,
                BeforeSceneLoad = () =>
                {
                    // HudController.Awake bakes the Force Field button's visibility from RigState once,
                    // before AfterSceneLoad — the unlock has to land before that Awake runs.
                    RigState.Reset();
                    foreach (string id in RigBoard.AllCategoryIds) RigState.UnlockCategory(id);
                    RigState.AcquireCap("e_ff");
                },
                // MV-602 reuses this same armed run to also drop its own hand-off PNG (the field's
                // still raised on Max from the identical Setup) rather than adding a second preset.
                Shots = new List<CaptureShot> { new CaptureShot("MV-585", Setup), new CaptureShot("MV-602", Setup) },
            };
        }

        // ---- MV606Hud (MV-606 AC8) -----------------------------------------------------------

        /// <summary>The reshuffled HUD only reads as intended once Force Field, Teleport and Water
        /// Balloon are all on screen at once alongside the RIG's own move — one shared preset builder,
        /// called twice below for the desktop (1920x1080) and iPhone-landscape (852x393) hand-off
        /// shots the ticket's human-check AC asks for.</summary>
        private static CapturePreset BuildMv606Hud(string key, string flag, string armFile, string headlessMarker,
            string doneFileName, string shotName, int width, int height)
        {
            const string outDir = @"C:\Dev\MaxVsTheWorlds-Images";

            IEnumerator Setup(Camera cam)
            {
                var hud = FindFirstObjectByType<HudController>();
                if (hud == null) throw new CaptureAbortException("no HudController in the scene");

                hud.gameObject.SetActive(true);
                int ui = LayerMask.NameToLayer("UI");
                if (ui >= 0) cam.cullingMask |= (1 << ui);
                var hudCanvas = hud.GetComponentInChildren<Canvas>(true);
                if (hudCanvas != null)
                {
                    hudCanvas.renderMode = RenderMode.ScreenSpaceCamera;
                    hudCanvas.worldCamera = cam;
                    hudCanvas.planeDistance = 1f;
                }

                yield return null;
            }

            return new CapturePreset
            {
                Key = key,
                LogTag = "[MV606Capture]",
                Flag = flag,
                ArmFile = armFile,
                HeadlessMarker = headlessMarker,
                DoneFileName = doneFileName,
                Width = width,
                Height = height,
                DisableBrain = false,   // the shot never repositions the camera — Cinemachine keeps driving it
                OutputDirs = new[] { outDir },
                TimeoutSeconds = 90,
                BeforeSceneLoad = () =>
                {
                    // HudController.Awake bakes each control's visibility from RigState once, before
                    // AfterSceneLoad — the unlocks have to land before that Awake runs.
                    RigState.Reset();
                    foreach (string id in RigBoard.AllCategoryIds) RigState.UnlockCategory(id);
                    RigState.AcquireCap("e_ff");  // Force Field
                    RigState.AcquireCap("m_tp");  // Teleport
                    RigState.AcquireCap("s_bal"); // Water Balloon
                },
                Shots = new List<CaptureShot> { new CaptureShot(shotName, Setup) },
            };
        }

        // ---- MV617WaterReach (MV-617 AC5) -----------------------------------------------------

        /// <summary>Fires the primary dead ahead, auto-firing (DevMode), long enough for the stream,
        /// the ground outline and its splashes to settle, then frames wide enough to show the whole
        /// reach — proof the stream's visible tip, the outline, and the splash all land at the same
        /// distance, the thing MV-617 fixed.</summary>
        private static CapturePreset BuildMv617WaterReach()
        {
            const string outDir = @"C:\Dev\MaxVsTheWorlds-Images";
            const float pitch = 60f;
            const int maxSettleFrames = 90;

            GameObject maxGo = null;
            WaterBlaster blaster = null;

            IEnumerator Prepare(Camera cam)
            {
                DevMode.Enabled = true;
                DevMode.Invincible = true;
                DevMode.InfiniteEnergy = true;
                DevMode.AutoFire = true;

                for (int i = 0; i < 4; i++) yield return null;

                maxGo = GameObject.FindGameObjectWithTag("Player");
                if (maxGo == null) throw new CaptureAbortException("no Player-tagged Max in the scene");
                var facingField = typeof(PlayerController).GetField("_facing", BindingFlags.NonPublic | BindingFlags.Instance);
                var player = maxGo.GetComponent<PlayerController>();
                blaster = maxGo.GetComponent<WaterBlaster>();
                // Same firing direction MV-555's capture settled on: clear of the Entry room's
                // fences/hedges that sit in front of Max's spawn facing.
                if (player != null && facingField != null) facingField.SetValue(player, Vector3.left);

                var hud = FindFirstObjectByType<HudController>();
                if (hud != null) hud.gameObject.SetActive(false);

                int frame = 0;
                while (frame < maxSettleFrames && Vector3.Angle(maxGo.transform.forward, Vector3.left) > 1f)
                {
                    yield return null;
                    frame++;
                }
                for (int i = 0; i < 12; i++) yield return null;   // let the stream, outline and splashes settle

                float range = blaster != null ? blaster.Range : WaterBlaster.DefaultRange;
                Vector3 focus = maxGo.transform.position; focus.y = 1f;
                var rot = Quaternion.Euler(pitch, 0f, 0f);
                float distance = Mathf.Max(8f, range * 1.8f);
                cam.transform.SetPositionAndRotation(focus - rot * Vector3.forward * distance, rot);

                yield return null;
            }

            return new CapturePreset
            {
                Key = "mv617waterreach",
                LogTag = "[MV617Capture]",
                Flag = "-mv617shot",
                ArmFile = "Temp/mv617.arm",
                HeadlessMarker = "Temp/mv617.headless",
                DoneFileName = "_mv617_done.txt",
                Width = 1600,
                Height = 1000,
                OutputDirs = new[] { outDir },
                TimeoutSeconds = 90,
                Prepare = Prepare,
                Shots = new List<CaptureShot> { new CaptureShot("MV-617", NoSetup) },
            };
        }

        // ---- MV616SentinelBeam (MV-616 AC5) ---------------------------------------------------

        /// <summary>Deploys one sentinel and a stationary target robot, waits for the sentinel's own
        /// auto-fire (no forced/scripted shot — this proves the REAL firing path, the same one
        /// <see cref="Sentinel.Update"/> drives every frame), then frames and captures the instant a
        /// shot is actually live (polls the private <c>_beamTimer</c> the same way
        /// <see cref="MaxWorlds.Tests.EditMode.SentinelBeamVfxTests"/> does, since the beam is only
        /// visible for a sub-0.12s window and a fixed frame delay could easily miss it).</summary>
        private static CapturePreset BuildMv616SentinelBeam()
        {
            const string outDir = @"C:\Dev\MaxVsTheWorlds-Images";
            const float pitch = 60f;
            const float distance = 9f;
            const int maxWaitFrames = 240;
            const int maxFireAttempts = 8;

            Sentinel sentinel = null;
            GameObject sentinelGo = null;
            GameObject targetGo = null;
            FieldInfo beamTimerField = typeof(Sentinel).GetField("_beamTimer", BindingFlags.NonPublic | BindingFlags.Instance);

            IEnumerator Setup(Camera cam)
            {
                for (int i = 0; i < 4; i++) yield return null;   // let the self-installing systems dress the world first

                Vector3 focus = CaptureDirector.OpenZoneCenter() ?? Vector3.zero;
                Vector3 sentinelPos = focus + new Vector3(-1.5f, 0f, 0f);
                Vector3 targetPos = focus + new Vector3(2.5f, 0f, 0f);

                sentinelGo = new GameObject("MV616CaptureSentinel");
                sentinel = sentinelGo.AddComponent<Sentinel>();
                sentinel.Init(sentinelPos, maxHp: 60f, range: 8f, fireInterval: 0.5f,
                    moveSpeed: 0f, standoffDistance: 2.5f, followTarget: null);

                targetGo = BuildClusterRobot(EnemyKind.Gunner, targetPos);
                Physics.SyncTransforms();

                // Aim the camera at the pair BEFORE waiting for a shot — ParticleSystem's default
                // culling mode only simulates a system while it's visible to a camera, so leaving the
                // camera at its untouched default position during the wait silently starved every
                // particle of simulation (isPlaying stayed true, particleCount stayed 0 the whole time).
                var rot = Quaternion.Euler(pitch, 0f, 0f);
                Vector3 camFocus = Vector3.Lerp(sentinelPos, targetPos, 0.5f); camFocus.y = 1f;
                cam.transform.SetPositionAndRotation(camFocus - rot * Vector3.forward * distance, rot);
                yield return null;

                // Wait for the sentinel's own auto-fire (real path, no scripted shot) to go live, then
                // let several more frames of real particle simulation accumulate before capturing — a
                // render on the very frame Play() fires catches the stream at zero live droplets
                // (emission hasn't been simulated yet), and even one frame later is only a handful.
                // The droplets' own lifetime (WaterVfx.travelTime, 0.32s) far outlives BeamVisibleSeconds
                // (<=0.12s), so waiting past the beam's own active window still shows a live, settled jet.
                bool captured = false;
                int frame = 0;
                for (int attempt = 0; attempt < maxFireAttempts && !captured; attempt++)
                {
                    while (frame < maxWaitFrames && (float)beamTimerField.GetValue(sentinel) <= 0f)
                    {
                        yield return null;
                        frame++;
                    }
                    if ((float)beamTimerField.GetValue(sentinel) <= 0f) break; // ran out of frames entirely

                    // Belt-and-braces against the same starvation the BeforeSceneLoad fix above solves
                    // for the frozen-time case: force every system to simulate regardless of whether
                    // it's currently inside the camera's frustum.
                    var liveOrigin = sentinelGo.transform.Find("BeamOrigin");
                    if (liveOrigin != null)
                    {
                        foreach (var livePs in liveOrigin.GetComponentsInChildren<ParticleSystem>(true))
                        {
                            var m = livePs.main;
                            m.cullingMode = ParticleSystemCullingMode.AlwaysSimulate;
                        }
                    }

                    for (int settle = 0; settle < 6; settle++) yield return null;
                    captured = true;
                }
                if (!captured)
                    throw new CaptureAbortException("never caught a live beam frame within the capture window");
            }

            return new CapturePreset
            {
                Key = "mv616sentinelbeam",
                LogTag = "[MV616Capture]",
                Flag = "-mv616shot",
                ArmFile = "Temp/mv616.arm",
                HeadlessMarker = "Temp/mv616.headless",
                DoneFileName = "_mv616_done.txt",
                Width = 1600,
                Height = 1000,
                OutputDirs = new[] { outDir },
                TimeoutSeconds = 90,
                BeforeSceneLoad = () =>
                {
                    // HomeScreen's pick-a-slot modal only skips itself for PressKitDirector/
                    // UiScreensDirector/PerfCaptureDirector — it doesn't know about this shared
                    // CapturePresets system (MV-592 postdates it) — so on a clean profile (no slot
                    // picked yet) it opens and freezes Time.timeScale at 0 for the whole session,
                    // which silently starves every ParticleSystem of simulation (isPlaying stays
                    // true, particleCount stays 0 forever). Marking a slot active here trips
                    // HomeScreen's OWN existing "a slot is already live" skip (its first check,
                    // before the capture-director checks), so time is never paused in the first place.
                    SaveSystem.ActiveSlot = 0;
                },
                Shots = new List<CaptureShot> { new CaptureShot("MV-616", Setup) },
                Cleanup = () =>
                {
                    if (sentinelGo != null) Destroy(sentinelGo);
                    if (targetGo != null) Destroy(targetGo);
                },
            };
        }

        // ---- MV674TeleportCrackle (MV-674 AC3) ------------------------------------------------

        /// <summary>Fires Max's own teleport through the real <see cref="PlayerAbilities.TryTeleport"/>
        /// path (not a scripted VFX call) and frames the arrival point once the beat's staggered
        /// arrival burst has fired — long enough for the new electric crackle layer (MV-674) to be
        /// live alongside the existing cyan-violet surge/shockwave, short enough that the crackle's
        /// own ~0.1-0.2s life hasn't faded yet. Waits on <see cref="Time.unscaledTime"/> rather than a
        /// fixed frame count (MV-1032: not scaled <c>Time.time</c> — an unattended Max dying mid-capture
        /// freezes <see cref="Time.timeScale"/>, which would freeze a scaled-time wait right along with
        /// it): an idle headless scene can render far more or fewer frames per real second than 60, and
        /// <see cref="MaxWorlds.VFX.CombatVfx"/>'s own beat coroutine stagger (<c>TeleportFlashStagger</c>,
        /// 0.08s) is itself real-time-driven, not frame-count-driven.</summary>
        private static CapturePreset BuildMv674TeleportCrackle()
        {
            const float pitch = 60f;
            const float distance = 4f;
            const float settleSeconds = 0.12f; // just past the 0.08s stagger — arrival burst freshly fired, nothing has faded

            string outDir = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "docs", "press", "teleport-crackle"));
            const string mirrorPath = @"C:\Dev\MaxVsTheWorlds-Images\MV-674-teleport-crackle.png";

            IEnumerator Setup(Camera cam)
            {
                for (int i = 0; i < 4; i++) yield return null;   // let the self-installing systems dress the world first

                var maxGo = GameObject.FindGameObjectWithTag("Player");
                if (maxGo == null) throw new CaptureAbortException("no Player-tagged Max in the scene");
                var abilities = maxGo.GetComponent<PlayerAbilities>();
                if (abilities == null) throw new CaptureAbortException("Max has no PlayerAbilities");

                var hud = FindFirstObjectByType<HudController>();
                if (hud != null) hud.gameObject.SetActive(false);

                // Same starvation MV616SentinelBeam's own belt-and-braces fix guards against: a
                // ParticleSystem outside the camera's frustum doesn't simulate (isPlaying stays true,
                // particleCount stays 0), and the camera isn't pointed at the arrival spot until AFTER
                // the teleport below. Force every Max-teleport burst to simulate regardless.
                foreach (string burstName in new[] { "MaxTeleportSurge", "MaxTeleportShockwave", "MaxTeleportFlash", "MaxTeleportCrackle" })
                {
                    var burstGo = GameObject.Find(burstName);
                    if (burstGo != null && burstGo.TryGetComponent<ParticleSystem>(out var burstPs))
                    {
                        var m = burstPs.main;
                        m.cullingMode = ParticleSystemCullingMode.AlwaysSimulate;
                    }
                }

                // Same clear-of-hedges direction MV-555/MV-617's captures already settled on.
                float teleportedAt = Time.unscaledTime;
                if (!abilities.TryTeleport(Vector3.left))
                    throw new CaptureAbortException("TryTeleport returned false — ability not acquired or on cooldown");

                // transform.position is already the arrival point (TryTeleport sets it synchronously).
                Vector3 focus = maxGo.transform.position; focus.y = 1f;
                var rot = Quaternion.Euler(pitch, 0f, 0f);
                cam.transform.SetPositionAndRotation(focus - rot * Vector3.forward * distance, rot);

                while (Time.unscaledTime - teleportedAt < settleSeconds) yield return null;
            }

            return new CapturePreset
            {
                Key = "mv674teleportcrackle",
                LogTag = "[MV674Capture]",
                Flag = "-mv674shot",
                ArmFile = "Temp/mv674.arm",
                HeadlessMarker = "Temp/mv674.headless",
                DoneFileName = "_mv674_done.txt",
                Width = 1600,
                Height = 1000,
                OutputDirs = new[] { outDir },
                TimeoutSeconds = 90,
                BeforeSceneLoad = () =>
                {
                    // HudController.Awake bakes Teleport's own visibility from RigState once, before
                    // AfterSceneLoad — the unlock has to land before that Awake runs.
                    RigState.Reset();
                    foreach (string id in RigBoard.AllCategoryIds) RigState.UnlockCategory(id);
                    RigState.AcquireCap("m_tp"); // Teleport
                    // Same clean-profile guard as MV616SentinelBeam's own preset above: on a fresh
                    // profile (no slot picked yet) HomeScreen's pick-a-slot modal freezes
                    // Time.timeScale at 0, which would starve every ParticleSystem of simulation.
                    SaveSystem.ActiveSlot = 0;
                },
                Shots = new List<CaptureShot> { new CaptureShot("MV-674-teleport-crackle", Setup, new[] { mirrorPath }) },
            };
        }

        // ---- MV693Replicator (MV-693) ---------------------------------------------------------

        /// <summary>Builds a standalone Replicator the same way <c>MapRuntime.BuildReplicator</c>
        /// does (primitive-cube collider host, <c>Configure</c> after <c>AddComponent</c>) and
        /// frames it so the generated hull/hazard band/hatch/valve-wheel body (MV-693) is
        /// visible — proof of the actual result, not a description of one.</summary>
        private static CapturePreset BuildMv693Replicator()
        {
            const float pitch = 60f;
            const float distance = 5f;

            const string outDir = @"C:\Dev\MaxVsTheWorlds-Images";

            GameObject replicatorGo = null;

            IEnumerator Setup(Camera cam)
            {
                for (int i = 0; i < 4; i++) yield return null;   // let the self-installing systems dress the world first

                Vector3 focus = CaptureDirector.OpenZoneCenter() ?? Vector3.zero;

                replicatorGo = GameObject.CreatePrimitive(PrimitiveType.Cube);
                replicatorGo.name = "MV693CaptureReplicator";
                replicatorGo.transform.position = focus;
                replicatorGo.transform.localScale = new Vector3(2f, 2f, 1.5f);
                var replicator = replicatorGo.AddComponent<Replicator>();
                replicator.Configure(1);

                for (int i = 0; i < 3; i++) yield return null;   // let the generated body settle

                var rot = Quaternion.Euler(pitch, 0f, 0f);
                Vector3 camFocus = focus + Vector3.up * 1f;
                cam.transform.SetPositionAndRotation(camFocus - rot * Vector3.forward * distance, rot);

                // MV-1209: see WarmUpRender's own doc — a bare cam.Render() here targeted the screen
                // backbuffer, which crashes the Editor outright under -batchmode.
                CaptureDirector.WarmUpRender(cam);
                for (int i = 0; i < 3; i++) yield return null;
            }

            return new CapturePreset
            {
                Key = "mv693replicator",
                LogTag = "[MV693Capture]",
                Flag = "-mv693shot",
                ArmFile = "Temp/mv693.arm",
                HeadlessMarker = "Temp/mv693.headless",
                DoneFileName = "_mv693_done.txt",
                Width = 1600,
                Height = 1000,
                OutputDirs = new[] { outDir },
                TimeoutSeconds = 90,
                BeforeSceneLoad = () =>
                {
                    // Same clean-profile guard MV616SentinelBeam/MV674TeleportCrackle's own presets
                    // use: on a fresh profile (no slot picked yet) HomeScreen's pick-a-slot modal
                    // freezes Time.timeScale at 0 and blocks this capture indefinitely.
                    SaveSystem.ActiveSlot = 0;
                },
                Shots = new List<CaptureShot> { new CaptureShot("MV-693-result", Setup) },
                Cleanup = () => { if (replicatorGo != null) Destroy(replicatorGo); },
            };
        }

        // ---- MV702LppeShoulderRack (MV-702) ---------------------------------------------------

        /// <summary>Frames Max with the LPPE gadget live and the Shoulder Rack mount bought (MV-702) —
        /// proof the generated meshes actually show on <c>MaxRig</c>, not a description of one. Reaches
        /// World 2 state the same proven way <c>MV689WeaponCoreMorphTests</c> does (the real
        /// collect-a-core-then-open-THE-RIG morph), rather than hand-setting
        /// <c>WeaponSystemState.ActivePrimary</c>/<c>SecondaryKind</c> directly against a World-1 board
        /// that has no <c>s_rkt</c> node to acquire.</summary>
        private static CapturePreset BuildMv702LppeShoulderRack()
        {
            const float pitch = 60f;
            const float distance = 4f;
            const string outDir = @"C:\Dev\MaxVsTheWorlds-Images";

            IEnumerator Setup(Camera cam)
            {
                for (int i = 0; i < 4; i++) yield return null;   // let the self-installing systems dress the world first

                var maxGo = GameObject.FindGameObjectWithTag("Player");
                if (maxGo == null) throw new CaptureAbortException("no Player-tagged Max in the scene");

                var hud = FindFirstObjectByType<HudController>();
                if (hud != null) hud.gameObject.SetActive(false);

                for (int i = 0; i < 3; i++) yield return null;   // let MaxRig's own Awake read the morphed state

                Vector3 focus = maxGo.transform.position + Vector3.up * 1f;
                var rot = Quaternion.Euler(pitch, 0f, 0f);
                cam.transform.SetPositionAndRotation(focus - rot * Vector3.forward * distance, rot);

                yield return null;
            }

            return new CapturePreset
            {
                Key = "mv702lppeshoulderrack",
                LogTag = "[MV702Capture]",
                Flag = "-mv702shot",
                ArmFile = "Temp/mv702.arm",
                HeadlessMarker = "Temp/mv702.headless",
                DoneFileName = "_mv702_done.txt",
                Width = 1600,
                Height = 1000,
                OutputDirs = new[] { outDir },
                TimeoutSeconds = 90,
                BeforeSceneLoad = () =>
                {
                    // The same real morph path MV689WeaponCoreMorphTests proves: collect a Weapon Core,
                    // then THE RIG's next open. Landing on World 2's board this way (rather than poking
                    // ActivePrimary/SecondaryKind directly against a still-World-1 board) is what makes
                    // "s_rkt" a real, acquirable node.
                    WeaponSystemState.Reset();
                    PendingMorphingModule.Reset();
                    PendingMorphingModule.SetWeaponCore();
                    WeaponSystemState.OpenWeaponCoreMorphIfPending(worldIndex: WorldCatalog.IndexOf(WorldIds.Stormdrain));
                    RigState.AcquireCap("s_rkt");   // clears SECONDARY's mystery lock, buys the rack to L1
                    SaveSystem.ActiveSlot = 0;
                },
                Shots = new List<CaptureShot> { new CaptureShot("MV-702-result", Setup) },
            };
        }

        // ---- MV699Sludgequeen (MV-699) ---------------------------------------------------------

        /// <summary>Builds a standalone Sludgequeen and explicitly grows her rig via
        /// <c>SludgequeenRig.CreateFor</c> — the boss doesn't do this itself yet (wiring into
        /// <c>MapRuntime</c>'s <c>bosses[]</c> dispatch is still MV-696's own out-of-scope follow-up) —
        /// then frames it so the generated drum/hatches/valve-wheel-crown/eye body (MV-699) is
        /// visible: proof of the actual result, not a description of one.</summary>
        private static CapturePreset BuildMv699Sludgequeen()
        {
            const float pitch = 60f;
            // 18 m, not MV693Replicator's 5 m: this boss's own footprint (6 m drum, ~4.5 m to the
            // crown's top) is 3x that box's, and a distance that only cleared the smaller Replicator
            // framed nothing but this crown's own top face.
            const float distance = 18f;

            const string outDir = @"C:\Dev\MaxVsTheWorlds-Images";

            GameObject bossGo = null;
            SludgequeenRig rig = null;

            IEnumerator Setup(Camera cam)
            {
                for (int i = 0; i < 4; i++) yield return null;   // let the self-installing systems dress the world first

                Vector3 focus = CaptureDirector.OpenZoneCenter() ?? Vector3.zero;

                bossGo = GameObject.CreatePrimitive(PrimitiveType.Cube);
                bossGo.name = "MV699CaptureSludgequeen";
                bossGo.transform.position = focus;
                // The camera below approaches from -Z looking toward +Z — face the rig's own +Z
                // front (the CuratorEye's side) back at it, or the one part meant to read as a face
                // would sit on the far, camera-away side of the drum.
                bossGo.transform.rotation = Quaternion.Euler(0f, 180f, 0f);
                var boss = bossGo.AddComponent<SludgequeenBoss>();
                boss.SetArenaBounds(new Rect(focus.x - 22f, focus.z - 22f, 44f, 44f));

                rig = SludgequeenRig.CreateFor(boss);

                for (int i = 0; i < 3; i++) yield return null;   // let the generated body settle

                // MV-1132: walk her forward in real time (this is Play mode, so the rig's own
                // LateUpdate is actually running every frame) long enough to clear more than one full
                // stride cycle, so the shot below lands mid-stride -- some feet planted, some stepping
                // -- rather than catching her standing still on all six.
                float walked = 0f;
                const float walkSeconds = 2.5f;
                while (walked < walkSeconds)
                {
                    float dt = Time.deltaTime;
                    bossGo.transform.position += new Vector3(BossTuning.MoveSpeed * dt, 0f, 0f);
                    walked += dt;
                    yield return null;
                }

                var rot = Quaternion.Euler(pitch, 0f, 0f);
                Vector3 camFocus = bossGo.transform.position + Vector3.up * 2.2f;   // follow the walk, roughly mid-height on the drum
                cam.transform.SetPositionAndRotation(camFocus - rot * Vector3.forward * distance, rot);

                // MV-1209: see WarmUpRender's own doc.
                CaptureDirector.WarmUpRender(cam);
                for (int i = 0; i < 3; i++) yield return null;
            }

            return new CapturePreset
            {
                Key = "mv699sludgequeen",
                LogTag = "[MV699Capture]",
                Flag = "-mv699shot",
                ArmFile = "Temp/mv699.arm",
                HeadlessMarker = "Temp/mv699.headless",
                DoneFileName = "_mv699_done.txt",
                Width = 1600,
                Height = 1000,
                OutputDirs = new[] { outDir },
                TimeoutSeconds = 90,
                BeforeSceneLoad = () =>
                {
                    // Same clean-profile guard MV616SentinelBeam/MV674TeleportCrackle/MV693Replicator's
                    // own presets use: on a fresh profile (no slot picked yet) HomeScreen's pick-a-slot
                    // modal freezes Time.timeScale at 0 and blocks this capture indefinitely.
                    SaveSystem.ActiveSlot = 0;
                },
                Shots = new List<CaptureShot> { new CaptureShot("MV-699-result", Setup) },
                Cleanup = () =>
                {
                    if (rig != null) Destroy(rig.gameObject);
                    if (bossGo != null) Destroy(bossGo);
                },
            };
        }

        // ---- MV1299Gridlock (MV-1299) -------------------------------------------------------

        /// <summary>Builds a standalone GRIDLOCK in a test arena and grows her rig via
        /// <see cref="GridlockRig.CreateFor"/> — same shape as <see cref="BuildMv699Sludgequeen"/>:
        /// proof of the actual generated body (drum, dial, core, eye, gold ring, legs), not a
        /// description of one. Walks her forward in real time first so the shot lands mid-stride.</summary>
        private static CapturePreset BuildMv1299Gridlock()
        {
            // Lower than BuildMv699Sludgequeen's 60 degrees: a near-top-down pitch at this boss's own
            // true 6.8 m scale (unlike that preset, this one does NOT leave bossGo at CreatePrimitive's
            // default 1 m scale -- see the true-size localScale set below) framed nothing but the roof
            // dial from 22 m out. A shallower, more oblique angle is also what actually reads her
            // side -- the eye, rack lights and legs -- the way the approved design image frames her.
            const float pitch = 40f;
            const float distance = 42f;

            const string outDir = @"C:\Dev\MaxVsTheWorlds-Images";

            GameObject bossGo = null;
            GridlockRig rig = null;

            IEnumerator Setup(Camera cam)
            {
                for (int i = 0; i < 8; i++) yield return null;   // let the self-installing systems dress the world first -- longer than BuildMv699Sludgequeen's 4 so BackyardPath has reliably finished installing before OpenZoneCenter() below reads it

                // The largest open room's centre (same source BuildMv699Sludgequeen uses) clears Max's
                // own spawn structure/gate dressing, which her 6.8 m drum is wide enough to clip if
                // placed right at Max's own start position instead.
                Vector3 focus = CaptureDirector.OpenZoneCenter() ?? GameObject.FindGameObjectWithTag("Player")?.transform.position ?? Vector3.zero;

                bossGo = GameObject.CreatePrimitive(PrimitiveType.Cube);
                bossGo.name = "MV1299CaptureGridlock";
                bossGo.transform.position = focus;
                // The camera below approaches from -Z looking toward +Z -- face the rig's own +Z
                // front (the eye's side) back at it, same reasoning BuildMv699Sludgequeen's own
                // comment gives.
                bossGo.transform.rotation = Quaternion.Euler(0f, 180f, 0f);
                // GridlockRig's own AuthoredBodyWidth (6.8 m, the ticket's own number) -- matching it
                // here is what makes _rigScale come out to 1 (true authored size), the same scale a
                // real map-authored boss entity gets from its own authored e.Size in MapRuntime.BuildBoss.
                bossGo.transform.localScale = Vector3.one * 6.8f;
                var boss = bossGo.AddComponent<GridlockBoss>();

                rig = GridlockRig.CreateFor(boss);

                for (int i = 0; i < 3; i++) yield return null;   // let the generated body settle

                // Walk her forward in real time (this is Play mode, so the rig's own LateUpdate is
                // actually running every frame) long enough to clear more than one full stride cycle,
                // so the shot below lands mid-stride -- same reasoning BuildMv699Sludgequeen gives.
                float walked = 0f;
                const float walkSeconds = 2.5f;
                while (walked < walkSeconds)
                {
                    float dt = Time.deltaTime;
                    bossGo.transform.position += new Vector3(GridlockTuning.MoveSpeed * dt, 0f, 0f);
                    walked += dt;
                    yield return null;
                }

                var rot = Quaternion.Euler(pitch, 0f, 0f);
                Vector3 camFocus = bossGo.transform.position + Vector3.up * 2.4f;   // follow the walk, roughly mid-drum height
                cam.transform.SetPositionAndRotation(camFocus - rot * Vector3.forward * distance, rot);

                // MV-1209: see WarmUpRender's own doc.
                CaptureDirector.WarmUpRender(cam);
                for (int i = 0; i < 3; i++) yield return null;
            }

            return new CapturePreset
            {
                Key = "mv1299gridlock",
                LogTag = "[MV1299Capture]",
                Flag = "-mv1299shot",
                ArmFile = "Temp/mv1299.arm",
                HeadlessMarker = "Temp/mv1299.headless",
                DoneFileName = "_mv1299_done.txt",
                Width = 1600,
                Height = 1000,
                OutputDirs = new[] { outDir },
                TimeoutSeconds = 90,
                BeforeSceneLoad = () =>
                {
                    // Same clean-profile guard BuildMv699Sludgequeen's own preset uses: on a fresh
                    // profile (no slot picked yet) HomeScreen's pick-a-slot modal freezes
                    // Time.timeScale at 0 and blocks this capture indefinitely.
                    SaveSystem.ActiveSlot = 0;
                },
                Shots = new List<CaptureShot> { new CaptureShot("MV-1299-result", Setup) },
                Cleanup = () =>
                {
                    if (rig != null) Destroy(rig.gameObject);
                    if (bossGo != null) Destroy(bossGo);
                },
            };
        }

        // ---- Mv1320SecretCover (MV-1320 AC2) --------------------------------------------------

        /// <summary>AC2's own "ONE capture with a secret piece beside an ordinary destructible piece"
        /// — two real <see cref="DestructibleCover"/> instances (same AddComponent/SetId/Configure/
        /// SetSecret/Build call shape <c>MV1320SecretCacheTests</c> itself drives), side by side: one
        /// ordinary (secret false, today's plain intact tint) and one secret (secret true, carrying the
        /// one hairline crack) — proof the two read differently, not a description of one.</summary>
        private static CapturePreset BuildMv1320SecretCover()
        {
            // Shallow, same reasoning BuildMv1231BreakerLook's own comment gives for its own 32-degree
            // custom inspection angle: a steep top-down pitch reads only the roof of a 1.5 m-tall box,
            // never the vertical face the hairline crack is etched onto.
            const float pitch = 30f;
            const float distance = 6f;
            const string outDir = @"C:\Dev\MaxVsTheWorlds-Images\_screens";

            GameObject ordinaryGo = null;
            GameObject secretGo = null;

            GameObject BuildPiece(string id, Vector3 pos, bool secret)
            {
                var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
                go.name = id;
                go.transform.position = pos;
                // The camera below approaches from -Z looking toward +Z -- face the piece's own +Z
                // front (the face DestructibleCover.ApplySecretVisual etches the hairline onto) back at
                // it, same reasoning BuildMv1299Gridlock's own comment gives.
                go.transform.rotation = Quaternion.Euler(0f, 180f, 0f);
                go.transform.localScale = new Vector3(2f, 1.5f, 1f); // same footprint MV1320SecretCacheTests' own fixture authors
                var cover = go.AddComponent<DestructibleCover>();
                cover.SetId(id);
                cover.Configure(null, 50f);
                cover.SetSecret(secret);
                cover.Build();
                return go;
            }

            IEnumerator Setup(Camera cam)
            {
                for (int i = 0; i < 4; i++) yield return null;   // let the self-installing systems dress the world first

                var maxGo = GameObject.FindGameObjectWithTag("Player");
                if (maxGo == null) throw new CaptureAbortException("no Player-tagged Max in the scene");

                Vector3 focus = maxGo.transform.position + maxGo.transform.forward * 10f;
                Vector3 ordinaryPos = focus + maxGo.transform.right * -1.3f;
                Vector3 secretPos = focus + maxGo.transform.right * 1.3f;

                ordinaryGo = BuildPiece("MV1320CaptureOrdinary", ordinaryPos, secret: false);
                secretGo = BuildPiece("MV1320CaptureSecret", secretPos, secret: true);

                for (int i = 0; i < 3; i++) yield return null;   // let the tint/hairline settle

                Vector3 camFocus = focus + Vector3.up * 0.75f; // mid-height on the 1.5 m piece
                var rot = Quaternion.Euler(pitch, 0f, 0f);
                cam.transform.SetPositionAndRotation(camFocus - rot * Vector3.forward * distance, rot);

                CaptureDirector.WarmUpRender(cam);
                for (int i = 0; i < 3; i++) yield return null;
            }

            return new CapturePreset
            {
                Key = "mv1320secretcover",
                LogTag = "[MV1320Capture]",
                Flag = "-mv1320shot",
                ArmFile = "Temp/mv1320.arm",
                HeadlessMarker = "Temp/mv1320.headless",
                DoneFileName = "_mv1320_done.txt",
                Width = 1600,
                Height = 1000,
                OutputDirs = new[] { outDir },
                TimeoutSeconds = 90,
                BeforeSceneLoad = () =>
                {
                    // Same clean-profile guard every other preset in this file uses: on a fresh profile
                    // (no slot picked yet) HomeScreen's pick-a-slot modal freezes Time.timeScale at 0.
                    SaveSystem.ActiveSlot = 0;
                },
                Shots = new List<CaptureShot> { new CaptureShot("MV-1320-secret-cover", Setup) },
                Cleanup = () =>
                {
                    if (ordinaryGo != null) Destroy(ordinaryGo);
                    if (secretGo != null) Destroy(secretGo);
                },
            };
        }

        // ---- Mv1321Vault (MV-1321) ------------------------------------------------------------

        /// <summary>MV-1321 hand-off: one capture of a vault (closed, gold door, padlock icon) beside a
        /// KEY elite's "ELITE  KEY" nameplate. Same "manual construction beside Max, not a scripted pose
        /// of a built level" idiom <see cref="BuildMv1320SecretCover"/> uses — no world authors a vault
        /// yet (placement is MV-1323/MV-1324's own ticket), so the walls/door are built directly here,
        /// by hand, the same geometry <see cref="MapRuntime.BuildVault"/> builds from data. The KEY
        /// elite reuses <see cref="BuildClusterRobot"/>'s own greybox recipe, then is re-stamped through
        /// the real <see cref="RobotEnemy.Apply"/> API with a <see cref="EnemyArchetype.WithElite"/>/
        /// <see cref="EnemyArchetype.WithCarriesKey"/> archetype — same "construct the real thing
        /// directly" idiom <see cref="BuildMv1278EliteCheck"/> uses — ticked once to resolve its
        /// nameplate before <see cref="RobotEnemy.SetCutsceneFrozen"/> holds the pose.</summary>
        private static CapturePreset BuildMv1321Vault()
        {
            // Steep, near-production pitch (CLAUDE.md: "Camera is fixed angled top-down at ~72deg") —
            // a shallow inspection angle like BuildMv1320SecretCover's own 30deg instead framed the
            // Backyard spawn's own hedge rows chest-on, filling the whole shot (MV-1321's own first
            // capture attempt). Looking down from height clears them.
            const float pitch = 60f;
            const float distance = 19f;
            const string outDir = @"C:\Dev\MaxVsTheWorlds-Images\_screens";

            GameObject vaultGo = null;
            GameObject robotGo = null;

            IEnumerator Setup(Camera cam)
            {
                for (int i = 0; i < 4; i++) yield return null;   // let the self-installing systems dress the world first

                var maxGo = GameObject.FindGameObjectWithTag("Player");
                if (maxGo == null) throw new CaptureAbortException("no Player-tagged Max in the scene");

                Vector3 focus = maxGo.transform.position + maxGo.transform.forward * 18f;

                const float w = 6f, d = 6f;
                float wallThickness = Factories.Vault.WallThickness, wallHeight = Factories.Vault.WallHeight, doorWidth = Factories.Vault.DoorWidth;
                float halfW = w * 0.5f, halfD = d * 0.5f;

                vaultGo = new GameObject("MV1321CaptureVault");
                vaultGo.transform.position = focus;

                GameObject BuildWall(string wallName, Vector3 localCenter, Vector3 size)
                {
                    var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
                    go.name = wallName;
                    go.transform.SetParent(vaultGo.transform, false);
                    go.transform.localPosition = localCenter;
                    go.transform.localScale = size;
                    // THIS IS THE MAGENTA (RuntimeSurfaceDirector's own doc comment): CreatePrimitive
                    // hands out Unity's built-in default material, which URP draws magenta in a player
                    // build. RuntimeSurfaceDirector's one-time sweep only catches scenery built while
                    // the map assembles (MapRuntime.Build, before its own Start fires); this preset
                    // builds its walls several frames into the capture, well after that sweep already
                    // ran, so it must dress itself explicitly — same material a real wall would resolve
                    // to via RuntimeSurfaceDirector's own MaterialFor.
                    var renderer = go.GetComponent<MeshRenderer>();
                    if (renderer != null) renderer.sharedMaterial = MaterialLibrary.Surface(WorldMaterials.KindOf(renderer));
                    return go;
                }

                BuildWall("N", new Vector3(0f, wallHeight * 0.5f, halfD), new Vector3(w, wallHeight, wallThickness));
                BuildWall("E", new Vector3(halfW, wallHeight * 0.5f, 0f), new Vector3(wallThickness, wallHeight, d));
                BuildWall("W", new Vector3(-halfW, wallHeight * 0.5f, 0f), new Vector3(wallThickness, wallHeight, d));
                float seg = (w - doorWidth) * 0.5f;
                BuildWall("S_a", new Vector3(-halfW + seg * 0.5f, wallHeight * 0.5f, -halfD), new Vector3(seg, wallHeight, wallThickness));
                BuildWall("S_b", new Vector3(halfW - seg * 0.5f, wallHeight * 0.5f, -halfD), new Vector3(seg, wallHeight, wallThickness));

                GameObject door = BuildWall("Door", new Vector3(0f, wallHeight * 0.5f, -halfD), new Vector3(doorWidth, wallHeight, wallThickness));
                MeshRenderer doorRenderer = door.GetComponent<MeshRenderer>();
                if (doorRenderer != null) doorRenderer.sharedMaterial = MaterialLibrary.Tinted(SurfaceKind.Metal, new Color(0.90f, 0.70f, 0.18f)); // same gold MapRuntime.BuildVault's own door uses

                var vault = vaultGo.AddComponent<Factories.Vault>();
                vault.Configure("mv1321_capture_vault", door.transform, door.transform.localPosition,
                    door.transform.localPosition + Vector3.right * doorWidth);
                vault.Build();

                // Placed opposite the hedge row that otherwise occludes the +right side of this frame
                // (MV-1321's own earlier capture attempt) — the open grass in frame is to -right.
                robotGo = BuildClusterRobot(EnemyKind.Rusher, focus - maxGo.transform.right * 5f);
                var robot = robotGo.GetComponent<RobotEnemy>();
                robot.Apply(EnemyArchetype.Of(EnemyKind.Rusher).WithElite(EliteAffix.None).WithCarriesKey());
                robot.Tick(0.016f);           // resolve the "ELITE  KEY" nameplate once before freezing the pose
                robot.SetCutsceneFrozen(true); // hold the pose — nothing in this shot for it to chase

                for (int i = 0; i < 3; i++) yield return null;   // let the icon/nameplate settle

                Vector3 camFocus = focus + Vector3.up * 1f;
                var rot = Quaternion.Euler(pitch, 0f, 0f);
                cam.transform.SetPositionAndRotation(camFocus - rot * Vector3.forward * distance, rot);

                CaptureDirector.WarmUpRender(cam);
                for (int i = 0; i < 3; i++) yield return null;
            }

            return new CapturePreset
            {
                Key = "mv1321vault",
                LogTag = "[MV1321Capture]",
                Flag = "-mv1321shot",
                ArmFile = "Temp/mv1321.arm",
                HeadlessMarker = "Temp/mv1321.headless",
                DoneFileName = "_mv1321_done.txt",
                Width = 1600,
                Height = 1000,
                OutputDirs = new[] { outDir },
                TimeoutSeconds = 90,
                BeforeSceneLoad = () =>
                {
                    SaveSystem.ActiveSlot = 0;
                },
                Shots = new List<CaptureShot> { new CaptureShot("MV-1321-vault-and-key-elite", Setup) },
                Cleanup = () =>
                {
                    if (robotGo != null) Destroy(robotGo);
                    if (vaultGo != null) Destroy(vaultGo);
                },
            };
        }

        // ---- Mv1403RealVault (MV-1403 AC2) ----------------------------------------------------

        /// <summary>MV-1403 AC2: ONE capture of the REAL City <c>a7_vault1</c> (built by
        /// <see cref="MapRuntime.BuildVault"/>), locked, framed from its door side (door "N" = +z) so the
        /// gold door, padlock and VAULT word read. Same City-load + zone-gate idiom as
        /// <see cref="BuildMv1205CityGroundCheck"/> (zone id is "area"+index, a7 = index 7). Does not
        /// touch <see cref="BuildMv1321Vault"/>.</summary>
        private static CapturePreset BuildMv1403RealVault()
        {
            const string outDir = @"C:\Dev\MaxVsTheWorlds-Images\_screens";

            IEnumerator Prepare(Camera cam)
            {
                for (int i = 0; i < 6; i++) yield return null;   // let BackyardPath.Awake + MapStaticBatchRoot.Start finish

                var batchRoot = FindFirstObjectByType<MapStaticBatchRoot>();
                if (batchRoot == null) throw new CaptureAbortException("City built no MapStaticBatchRoot");
                batchRoot.ApplyAreaGate("area7");

                Factories.Vault vault = null;
                foreach (var v in FindObjectsByType<Factories.Vault>(FindObjectsSortMode.None))
                    if (v != null && v.Id == "a7_vault1") vault = v;
                if (vault == null) throw new CaptureAbortException("City built no vault 'a7_vault1'");

                var rig = FindFirstObjectByType<FixedAngleCameraRig>();
                float pitch = rig != null ? rig.Pitch : 60f;
                float distance = rig != null ? rig.Distance : 20f;

                // Door is on the +z (N) wall: look from the north (yaw 180) so the door face is toward the camera.
                Vector3 focus = vault.transform.position + Vector3.up * 1f;
                var rot = Quaternion.Euler(pitch, 180f, 0f);
                cam.transform.SetPositionAndRotation(focus - rot * Vector3.forward * distance, rot);
                for (int i = 0; i < 4; i++) yield return null;
                CaptureDirector.WarmUpRender(cam);
                for (int i = 0; i < 3; i++) yield return null;
            }

            return new CapturePreset
            {
                Key = "mv1403realvault",
                LogTag = "[MV1403Capture]",
                Flag = "-mv1403shot",
                ArmFile = "Temp/mv1403.arm",
                HeadlessMarker = "Temp/mv1403.headless",
                DoneFileName = "_mv1403_done.txt",
                Width = 1600,
                Height = 1000,
                OutputDirs = new[] { outDir },
                TimeoutSeconds = 90,
                BeforeSceneLoad = () =>
                {
                    SaveSlotData data = SaveSystem.Load(0);
                    data.WorldIndex = WorldCatalog.IndexOf(WorldIds.City);
                    SaveSystem.Save(0, data);
                    SaveSystem.ActiveSlot = 0;
                },
                Prepare = Prepare,
                Shots = new List<CaptureShot> { new CaptureShot("MV-1403-a7-vault", NoSetup) },
            };
        }

        // ---- Mv1532ShieldedDevice (MV-1532 AC3) -----------------------------------------------

        /// <summary>MV-1532 AC3: ONE capture of World 1's first sealed Device and its green line to the live shed.</summary>
        private static CapturePreset BuildMv1532ShieldedDevice()
        {
            const string outDir = @"C:\Dev\MaxVsTheWorlds-Images\_screens";

            IEnumerator Prepare(Camera cam)
            {
                for (int i = 0; i < 6; i++) yield return null;

                if (Pickups.ShedDeviceTethers.All.Count == 0) throw new CaptureAbortException("World 1 built no shed Device tether");
                Pickups.ShedDeviceTether t = Pickups.ShedDeviceTethers.All[0];

                var batchRoot = FindFirstObjectByType<MapStaticBatchRoot>();
                if (batchRoot == null) throw new CaptureAbortException("built no MapStaticBatchRoot");
                batchRoot.ApplyAreaGate("area" + t.Area);

                var rig = FindFirstObjectByType<FixedAngleCameraRig>();
                float pitch = rig != null ? rig.Pitch : 60f;
                float distance = rig != null ? rig.Distance : 20f;
                Vector3 focus = (t.Shed.position + t.Device.transform.position) * 0.5f;
                distance *= 1.5f;
                var rot = Quaternion.Euler(pitch, 0f, 0f);
                cam.transform.SetPositionAndRotation(focus - rot * Vector3.forward * distance, rot);
                for (int i = 0; i < 4; i++) yield return null;
                CaptureDirector.WarmUpRender(cam);
                for (int i = 0; i < 3; i++) yield return null;
                // Staging only: Max is in area 1, so the game's own gate hides area 3's pieces; force the tether on for the shot.
                foreach (Renderer r in t.Root.GetComponentsInChildren<Renderer>(true)) r.enabled = true;
                foreach (Renderer r in t.Device.GetComponentsInChildren<Renderer>(true)) r.enabled = true;
                foreach (Renderer r in t.Shed.GetComponentsInChildren<Renderer>(true)) r.enabled = true;
            }

            return new CapturePreset
            {
                Key = "mv1532shieldeddevice",
                LogTag = "[MV1532Capture]",
                Flag = "-mv1532shot",
                ArmFile = "Temp/mv1532.arm",
                HeadlessMarker = "Temp/mv1532.headless",
                DoneFileName = "_mv1532_done.txt",
                Width = 1600,
                Height = 1000,
                OutputDirs = new[] { outDir },
                TimeoutSeconds = 90,
                BeforeSceneLoad = () =>
                {
                    SaveSlotData data = SaveSystem.Load(0);
                    data.WorldIndex = 0;
                    SaveSystem.Save(0, data);
                    SaveSystem.ActiveSlot = 0;
                },
                Prepare = Prepare,
                Shots = new List<CaptureShot> { new CaptureShot("MV-1532-sealed-device", NoSetup) },
            };
        }

        // ---- Mv1631TetherInventory (MV-1631) --------------------------------------------------

        /// <summary>MV-1631: boots World 2, stands Max in a13 then a11, logs every tether of those areas every 0.5 s
        /// (released / alive / cable active / line enabled / gate zones) and takes ONE top-down shot of a13.</summary>
        private static CapturePreset BuildMv1631TetherInventory()
        {
            const string outDir = @"C:\Dev\MaxVsTheWorlds-Images\_screens";
            const string tag = "[MV1631Capture]";

            Vector3? ZoneCenter(string zoneId)
            {
                var path = FindFirstObjectByType<BackyardPath>();
                if (path == null || path.Map == null || path.Map.zones == null) return null;
                foreach (MapZone z in path.Map.zones) if (z != null && z.id == zoneId) return z.Center;
                return null;
            }

            void MoveMax(Vector3 at)
            {
                var max = GameObject.FindGameObjectWithTag("Player");
                if (max == null) throw new CaptureAbortException("no Player-tagged Max in the scene");
                var cc = max.GetComponent<CharacterController>();
                bool was = cc != null && cc.enabled;
                if (cc != null) cc.enabled = false;
                max.transform.position = new Vector3(at.x, max.transform.position.y, at.z);
                if (cc != null) cc.enabled = was;
                Physics.SyncTransforms();
            }

            void LogTethers(string label, float t, params int[] areas)
            {
                var batch = MapStaticBatchRoot.Active;
                foreach (Pickups.ShedDeviceTether s in Pickups.ShedDeviceTethers.All)
                {
                    if (Array.IndexOf(areas, s.Area) < 0 || s.Line == null) continue;
                    bool al = s.Alive != null && s.Alive();
                    Debug.Log($"{tag} {label} t={t:0.0} area={s.Area} shed={s.ShedId} released={s.Released} seenAlive={s.SeenAlive} alive={al} " +
                              $"cableActive={s.CableRoot != null && s.CableRoot.gameObject.activeInHierarchy} line.enabled={s.Line.enabled} under.enabled={(s.LineUnder != null && s.LineUnder.enabled)} " +
                              $"pts={s.Line.positionCount} line:{(batch != null ? batch.DescribeGate(s.Line) : "no-batch")} under:{(batch != null ? batch.DescribeGate(s.LineUnder) : "-")}");
                }
            }

            IEnumerator Prepare(Camera cam)
            {
                for (int i = 0; i < 6; i++) yield return null;
                if (Pickups.ShedDeviceTethers.All.Count == 0) throw new CaptureAbortException("World 2 built no shed tether");
                var batchRoot = FindFirstObjectByType<MapStaticBatchRoot>();
                if (batchRoot == null) throw new CaptureAbortException("built no MapStaticBatchRoot");

                Vector3? a13 = ZoneCenter("area13");
                Vector3? a11 = ZoneCenter("area11");
                if (a13 == null || a11 == null) throw new CaptureAbortException("World 2 map lacks area13/area11");

                foreach (var step in new[] { ("a13", a13.Value), ("a11", a11.Value) })
                {
                    MoveMax(step.Item2);
                    float start = Time.unscaledTime;
                    float next = 0f;
                    while (Time.unscaledTime - start < 10f)
                    {
                        float el = Time.unscaledTime - start;
                        if (el >= next) { LogTethers(step.Item1, el, 11, 13); next += 0.5f; }
                        yield return null;
                    }
                    if (step.Item1 == "a13") break;   // a13 first for the 10 s log; a11 follows after the shot (see below)
                }

                var rig = FindFirstObjectByType<FixedAngleCameraRig>();
                float pitch = 80f;
                var rot = Quaternion.Euler(pitch, 0f, 0f);
                cam.transform.SetPositionAndRotation(a13.Value - rot * Vector3.forward * 60f, rot);
                for (int i = 0; i < 4; i++) yield return null;
                CaptureDirector.WarmUpRender(cam);
                for (int i = 0; i < 3; i++) yield return null;
                LogTethers("shot", 0f, 13);

                MoveMax(a11.Value);
                float s2 = Time.unscaledTime, n2 = 0f;
                while (Time.unscaledTime - s2 < 10f)
                {
                    float el = Time.unscaledTime - s2;
                    if (el >= n2) { LogTethers("a11", el, 11); n2 += 0.5f; }
                    yield return null;
                }
                MoveMax(a13.Value);
                for (int i = 0; i < 20; i++) yield return null;
                cam.transform.SetPositionAndRotation(a13.Value - rot * Vector3.forward * 60f, rot);
                CaptureDirector.WarmUpRender(cam);
                for (int i = 0; i < 3; i++) yield return null;
            }

            return new CapturePreset
            {
                Key = "mv1631tethers",
                LogTag = tag,
                Flag = "-mv1631shot",
                ArmFile = "Temp/mv1631.arm",
                HeadlessMarker = "Temp/mv1631.headless",
                DoneFileName = "_mv1631_done.txt",
                Width = 1600,
                Height = 1000,
                OutputDirs = new[] { outDir },
                TimeoutSeconds = 150,
                BeforeSceneLoad = () =>
                {
                    SaveSlotData data = SaveSystem.Load(0);
                    data.WorldIndex = WorldCatalog.IndexOf(WorldIds.Stormdrain);
                    SaveSystem.Save(0, data);
                    SaveSystem.ActiveSlot = 0;
                },
                Prepare = Prepare,
                Shots = new List<CaptureShot> { new CaptureShot("MV-1631-a13", NoSetup) },
            };
        }

        // ---- Mv1404VaultKey (MV-1404 AC2) -----------------------------------------------------

        /// <summary>MV-1404 AC2: ONE capture of the real City a7 area with a dropped vault key lying near
        /// Max and the HUD as it reads just after a pickup (key icon + banner + arrow). The key is placed
        /// through <see cref="PickupDirector.PlaceVaultKeyAt"/>; the held state is staged through
        /// <see cref="VaultKeyState.SetHeld"/> so the guide shows its pickup banner this frame. Same
        /// City-load + zone-gate idiom as <see cref="BuildMv1403RealVault"/>.</summary>
        private static CapturePreset BuildMv1404VaultKey()
        {
            const string outDir = @"C:\Dev\MaxVsTheWorlds-Images\_screens";

            IEnumerator Prepare(Camera cam)
            {
                for (int i = 0; i < 6; i++) yield return null;

                var batchRoot = FindFirstObjectByType<MapStaticBatchRoot>();
                if (batchRoot == null) throw new CaptureAbortException("City built no MapStaticBatchRoot");
                batchRoot.ApplyAreaGate("area7");

                Factories.Vault vault = null;
                foreach (var v in FindObjectsByType<Factories.Vault>(FindObjectsSortMode.None))
                    if (v != null && v.Id == "a7_vault1") vault = v;
                if (vault == null) throw new CaptureAbortException("City built no vault 'a7_vault1'");

                var max = GameObject.FindGameObjectWithTag("Player");
                if (max == null) throw new CaptureAbortException("no Player-tagged Max in the scene");
                var cc = max.GetComponent<CharacterController>();
                bool was = cc != null && cc.enabled;
                if (cc != null) cc.enabled = false;
                Vector3 maxAt = vault.transform.position + new Vector3(0f, 0f, 9f);
                max.transform.position = new Vector3(maxAt.x, max.transform.position.y, maxAt.z);
                if (cc != null) cc.enabled = was;
                Physics.SyncTransforms();

                // A dropped key a few metres from Max (the second shot's subject), then the held state.
                Pickups.PickupDirector.EnsureInstalled().PlaceVaultKeyAt(maxAt + new Vector3(3.5f, 0f, -1.5f), vault.Id);
                Factories.VaultKeyState.SetHeld(vault.Id);
                for (int i = 0; i < 6; i++) yield return null;   // let the guide build its HUD, banner and arrow

                var rig = FindFirstObjectByType<FixedAngleCameraRig>();
                float pitch = rig != null ? rig.Pitch : 60f;
                float distance = rig != null ? rig.Distance : 20f;
                Vector3 focus = maxAt + new Vector3(1.5f, 1f, -3f);
                var rot = Quaternion.Euler(pitch, 0f, 0f);
                cam.transform.SetPositionAndRotation(focus - rot * Vector3.forward * distance, rot);
                CaptureDirector.WarmUpRender(cam);
                for (int i = 0; i < 3; i++) yield return null;
            }

            return new CapturePreset
            {
                Key = "mv1404vaultkey",
                LogTag = "[MV1404Capture]",
                Flag = "-mv1404shot",
                ArmFile = "Temp/mv1404.arm",
                HeadlessMarker = "Temp/mv1404.headless",
                DoneFileName = "_mv1404_done.txt",
                Width = 1600,
                Height = 1000,
                OutputDirs = new[] { outDir },
                TimeoutSeconds = 90,
                BeforeSceneLoad = () =>
                {
                    SaveSlotData data = SaveSystem.Load(0);
                    data.WorldIndex = WorldCatalog.IndexOf(WorldIds.City);
                    SaveSystem.Save(0, data);
                    SaveSystem.ActiveSlot = 0;
                },
                Prepare = Prepare,
                Shots = new List<CaptureShot> { new CaptureShot("MV-1404-vault-key", NoSetup) },
                Cleanup = () => Factories.VaultKeyState.Reset(),
            };
        }

        // ---- Mv1409PylonCable (MV-1409 AC1) ---------------------------------------------------

        /// <summary>MV-1409 AC1: the REAL City, two shots from the play camera - <c>a2_rep1_pylon1</c> and
        /// its relay <c>a2_rep1</c> (the defect), then <c>a29_rep1_pylon1</c> and <c>a29_rep1</c> (the
        /// control whose cable Lee sees). Each shot's <see cref="CaptureShot.Measure"/> projects the
        /// cable's own L-route to the screen, samples points along it (skipping any point inside the
        /// pylon's or relay's own footprint, where the box legitimately covers the cable) and reports the
        /// fraction whose rendered pixel is the cable's red, plus the LineRenderer's resolved state, to
        /// <c>Logs/MV-1409-cable.txt</c>. Run it from the repo root via <c>cc-mv1409-capture.bat</c>.</summary>
        private static CapturePreset BuildMv1409PylonCable()
        {
            const int W = 1600, H = 1000;
            var report = new System.Text.StringBuilder();

            Factories.Pylon FindPylon(string id)
            {
                foreach (var p in FindObjectsByType<Factories.Pylon>(FindObjectsSortMode.None))
                    if (p != null && p.Id == id) return p;
                return null;
            }

            Func<Camera, IEnumerator> Setup(string zone, string pylonId, string feedId)
            {
                IEnumerator Run(Camera cam)
                {
                    var batchRoot = FindFirstObjectByType<MapStaticBatchRoot>();
                    if (batchRoot == null) throw new CaptureAbortException("City built no MapStaticBatchRoot");
                    var pylon = FindPylon(pylonId);
                    if (pylon == null) throw new CaptureAbortException($"City built no pylon '{pylonId}'");
                    var relay = GameObject.Find(feedId);
                    if (relay == null) throw new CaptureAbortException($"City built no relay '{feedId}'");

                    batchRoot.ApplyAreaGate(zone);
                    var rig = FindFirstObjectByType<FixedAngleCameraRig>();
                    float pitch = rig != null ? rig.Pitch : 60f;
                    float distance = rig != null ? rig.Distance : 20f;
                    Vector3 focus = (pylon.transform.position + relay.transform.position) * 0.5f;
                    focus.y = 0f;
                    var rot = Quaternion.Euler(pitch, 0f, 0f);
                    cam.transform.SetPositionAndRotation(focus - rot * Vector3.forward * distance, rot);
                    for (int i = 0; i < 4; i++) yield return null;
                    CaptureDirector.WarmUpRender(cam);
                    for (int i = 0; i < 3; i++) yield return null;
                }
                return Run;
            }

            Action<Texture2D> Measure(string label, string pylonId, string feedId, Camera[] camHolder)
            {
                return tex =>
                {
                    var cam = Camera.main;
                    var pylon = FindPylon(pylonId);
                    var relay = GameObject.Find(feedId);
                    var prend = pylon.GetComponentsInChildren<Renderer>();
                    var rrend = relay.GetComponentsInChildren<Renderer>();
                    bool Covered(Vector3 p)
                    {
                        foreach (var r in prend) if (r != null && r.bounds.Contains(new Vector3(p.x, r.bounds.center.y, p.z))) return true;
                        foreach (var r in rrend) if (r != null && r.bounds.Contains(new Vector3(p.x, r.bounds.center.y, p.z))) return true;
                        return false;
                    }

                    Vector3 s = pylon.transform.position, e = relay.transform.position;
                    float length = Mathf.Abs(e.x - s.x) + Mathf.Abs(e.z - s.z);
                    int total = 0, hit = 0, offscreen = 0;
                    const int N = 60;
                    for (int i = 0; i < N; i++)
                    {
                        Vector3 p = pylon.PointAlongCable(length * (i + 0.5f) / N);
                        if (Covered(p)) continue;
                        Vector3 v = cam.WorldToViewportPoint(p);
                        int px = Mathf.RoundToInt(v.x * W), py = Mathf.RoundToInt(v.y * H);
                        if (v.z <= 0f || px < 2 || py < 2 || px >= W - 2 || py >= H - 2) { offscreen++; continue; }
                        total++;
                        bool found = false;
                        for (int dy = -2; dy <= 2 && !found; dy++)
                            for (int dx = -2; dx <= 2 && !found; dx++)
                            {
                                Color c = tex.GetPixel(px + dx, py + dy);
                                if (c.r >= 0.4f && c.r - Mathf.Max(c.g, c.b) >= 0.25f) found = true;
                            }
                        if (found) hit++;
                    }
                    float frac = total > 0 ? (float)hit / total : 0f;
                    report.Append($"{label}: cable-colour fraction = {frac:P1} ({hit}/{total} samples; {offscreen} off-screen; pylon={pylonId} relay={feedId})\n");

                    foreach (var lr in FindObjectsByType<LineRenderer>(FindObjectsSortMode.None))
                    {
                        if (lr == null || lr.gameObject.name != pylonId + "_Cable") continue;
                        var m = lr.sharedMaterial;
                        report.Append($"  line: enabled={lr.enabled} activeInHierarchy={lr.gameObject.activeInHierarchy} layer={lr.gameObject.layer} " +
                                      $"inCullingMask={(cam.cullingMask & (1 << lr.gameObject.layer)) != 0} positions={lr.positionCount} " +
                                      $"width={lr.startWidth:F2} bounds={lr.bounds.center}/{lr.bounds.size} sortingOrder={lr.sortingOrder} " +
                                      $"material={(m != null ? m.name : "NULL")} shader={(m != null && m.shader != null ? m.shader.name : "NULL")} " +
                                      $"queue={(m != null ? m.renderQueue : -1)} parent={(lr.transform.parent != null ? lr.transform.parent.name : "none")}\n");
                    }
                    File.WriteAllText(Path.Combine("Logs", "MV-1409-cable.txt"), report.ToString());
                };
            }

            return new CapturePreset
            {
                Key = "mv1409pylonCable",
                LogTag = "[MV1409Capture]",
                Flag = "-mv1409shot",
                ArmFile = "Temp/mv1409.arm",
                HeadlessMarker = "Temp/mv1409.headless",
                DoneFileName = "_mv1409_done.txt",
                Width = W,
                Height = H,
                OutputDirs = new[] { "Logs" },
                TimeoutSeconds = 120,
                BeforeSceneLoad = () =>
                {
                    SaveSlotData data = SaveSystem.Load(0);
                    data.WorldIndex = WorldCatalog.IndexOf(WorldIds.City);
                    SaveSystem.Save(0, data);
                    SaveSystem.ActiveSlot = 0;
                },
                Prepare = cam => WaitFrames(6),
                Shots = new List<CaptureShot>
                {
                    new CaptureShot("MV-1409-a2", Setup("area2", "a2_rep1_pylon1", "a2_rep1"),
                        measure: Measure("a2 ", "a2_rep1_pylon1", "a2_rep1", null)),
                    new CaptureShot("MV-1409-a29", Setup("area29", "a29_rep1_pylon1", "a29_rep1"),
                        measure: Measure("a29", "a29_rep1_pylon1", "a29_rep1", null)),
                },
            };
        }

        // ---- Mv1412Wedge (MV-1412 AC2) --------------------------------------------------------

        /// <summary>MV-1412 AC2: the four wedge orientations (NW, NE, SE, SW solid corners) side by
        /// side, 3 m legs, built through the real <see cref="MapRuntime.BuildCover"/> in the real City on
        /// the play camera, concrete-tinted as the City's own cover. ONE shot, no tuning loop. Run via
        /// <c>cc-mv1412-capture.bat</c>; writes <c>Logs/MV-1412-wedges.png</c>.</summary>
        private static CapturePreset BuildMv1412Wedge()
        {
            const int W = 1600, H = 1000;

            IEnumerator Run(Camera cam)
            {
                // Far outside the City's buildings (the street camera sits under roofs): a plain ground slab.
                Vector3 focus = new Vector3(600f, 0f, 600f);
                var host = new GameObject("MV1412 Wedges").transform;
                var ground = GameObject.CreatePrimitive(PrimitiveType.Cube);
                ground.name = "MV1412 Ground";
                ground.transform.SetParent(host, false);
                ground.transform.position = focus + new Vector3(0f, -0.5f, 0f);
                ground.transform.localScale = new Vector3(30f, 1f, 30f);
                ground.GetComponent<Renderer>().sharedMaterial =
                    MaterialLibrary.Tinted(SurfaceKind.Stone, new Color(0.16f, 0.17f, 0.22f));
                Material concrete = MaterialLibrary.Tinted(SurfaceKind.Stone, CityKit.Concrete);
                string[] corners = { "NW", "NE", "SW", "SE" };
                for (int i = 0; i < 4; i++)
                {
                    float x = focus.x + (i % 2 == 0 ? -3f : 3f);
                    float z = focus.z + (i < 2 ? 3f : -3f);
                    CoverPiece piece = MapRuntime.BuildCover(host, new MapEntity
                    {
                        id = "wedge_" + corners[i], kind = "cover", shape = "wedge", corner = corners[i],
                        x = x, z = z, width = 3f, depth = 3f, height = 1.8f,
                    });
                    var r = piece.Body.GetComponent<Renderer>();
                    if (r != null) r.sharedMaterial = concrete;
                }
                float pitch = 60f, distance = 14f;
                var fixedRig = FindFirstObjectByType<FixedAngleCameraRig>();
                if (fixedRig != null) { pitch = fixedRig.Pitch; }
                var rot = Quaternion.Euler(pitch, 0f, 0f);
                cam.transform.SetPositionAndRotation(focus - rot * Vector3.forward * distance, rot);
                for (int i = 0; i < 4; i++) yield return null;
                CaptureDirector.WarmUpRender(cam);
                for (int i = 0; i < 3; i++) yield return null;
            }

            return new CapturePreset
            {
                Key = "mv1412wedge",
                LogTag = "[MV1412Capture]",
                Flag = "-mv1412shot",
                ArmFile = "Temp/mv1412.arm",
                HeadlessMarker = "Temp/mv1412.headless",
                DoneFileName = "_mv1412_done.txt",
                Width = W,
                Height = H,
                OutputDirs = new[] { "Logs" },
                TimeoutSeconds = 120,
                BeforeSceneLoad = () =>
                {
                    SaveSlotData data = SaveSystem.Load(0);
                    data.WorldIndex = WorldCatalog.IndexOf(WorldIds.City);
                    SaveSystem.Save(0, data);
                    SaveSystem.ActiveSlot = 0;
                },
                Prepare = cam => WaitFrames(6),
                Shots = new List<CaptureShot> { new CaptureShot("MV-1412-wedges", Run) },
            };
        }

        // ---- Mv1413ShieldedPlate (MV-1413 AC2) ------------------------------------------------

        /// <summary>MV-1413 AC2: a Shielded Bolter seen from the front at the play camera's pitch. The
        /// robot is built in the production order (rig first, affix stamped by
        /// <see cref="RobotEnemy.Apply"/> afterwards). ONE shot, no tuning loop. Run via
        /// <c>cc-mv1413-capture.bat</c>; writes <c>Logs/MV-1413-shielded-bolter.png</c>.</summary>
        private static CapturePreset BuildMv1413ShieldedPlate()
        {
            IEnumerator Run(Camera cam)
            {
                Vector3 focus = new Vector3(600f, 0f, 600f);
                var host = new GameObject("MV1413 Bolter").transform;
                var ground = GameObject.CreatePrimitive(PrimitiveType.Cube);
                ground.name = "MV1413 Ground";
                ground.transform.SetParent(host, false);
                ground.transform.position = focus + new Vector3(0f, -0.5f, 0f);
                ground.transform.localScale = new Vector3(30f, 1f, 30f);
                ground.GetComponent<Renderer>().sharedMaterial =
                    MaterialLibrary.Tinted(SurfaceKind.Stone, new Color(0.16f, 0.17f, 0.22f));

                var go = GameObject.CreatePrimitive(PrimitiveType.Capsule);
                go.transform.SetParent(host, false);
                go.transform.position = focus + new Vector3(0f, 1f, 0f);
                go.AddComponent<CharacterController>();
                RobotEnemy robot = go.AddComponent<RobotEnemy>();
                EnemyArchetype plain = EnemyArchetype.Of(EnemyKind.Bolter);
                robot.Apply(plain);
                go.AddComponent<RobotRig>();
                for (int i = 0; i < 2; i++) yield return null;
                robot.Apply(plain.WithElite(EliteAffix.Shielded));
                for (int i = 0; i < 2; i++) yield return null;
                robot.enabled = false;   // hold the pose: the robot faces +Z, the camera looks back at its front

                float pitch = 60f, distance = 9f;
                var fixedRig = FindFirstObjectByType<FixedAngleCameraRig>();
                if (fixedRig != null) pitch = fixedRig.Pitch;
                var rot = Quaternion.Euler(pitch, 180f, 0f);
                cam.transform.SetPositionAndRotation(focus - rot * Vector3.forward * distance, rot);
                for (int i = 0; i < 4; i++) yield return null;
                CaptureDirector.WarmUpRender(cam);
                for (int i = 0; i < 3; i++) yield return null;
            }

            return new CapturePreset
            {
                Key = "mv1413shielded",
                LogTag = "[MV1413Capture]",
                Flag = "-mv1413shot",
                ArmFile = "Temp/mv1413.arm",
                HeadlessMarker = "Temp/mv1413.headless",
                DoneFileName = "_mv1413_done.txt",
                Width = 1600,
                Height = 1000,
                OutputDirs = new[] { "Logs" },
                TimeoutSeconds = 120,
                BeforeSceneLoad = () =>
                {
                    SaveSlotData data = SaveSystem.Load(0);
                    data.WorldIndex = WorldCatalog.IndexOf(WorldIds.City);
                    SaveSystem.Save(0, data);
                    SaveSystem.ActiveSlot = 0;
                },
                Prepare = cam => WaitFrames(6),
                Shots = new List<CaptureShot> { new CaptureShot("MV-1413-shielded-bolter", Run) },
            };
        }

        // ---- Mv1417CanisterBlast (MV-1417 AC2) ------------------------------------------------

        /// <summary>MV-1417 AC2: a canister in the City world, shot dead, captured ~0.15 s into its
        /// explosion at the play camera's pitch. ONE shot, no tuning loop. Run via
        /// <c>cc-mv1417-capture.bat</c>; writes <c>Logs/MV-1417-canister-blast.png</c>.</summary>
        private static CapturePreset BuildMv1417CanisterBlast()
        {
            IEnumerator Run(Camera cam)
            {
                Vector3 focus = new Vector3(600f, 0f, 600f);
                var host = new GameObject("MV1417 Canister").transform;
                var ground = GameObject.CreatePrimitive(PrimitiveType.Cube);
                ground.name = "MV1417 Ground";
                ground.transform.SetParent(host, false);
                ground.transform.position = focus + new Vector3(0f, -0.5f, 0f);
                ground.transform.localScale = new Vector3(30f, 1f, 30f);
                ground.GetComponent<Renderer>().sharedMaterial =
                    MaterialLibrary.Tinted(SurfaceKind.Stone, new Color(0.26f, 0.27f, 0.30f));

                var go = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
                go.transform.SetParent(host, false);
                go.transform.position = focus + new Vector3(0f, WorldMapLoader.CanisterHeight * 0.5f, 0f);
                go.transform.localScale = new Vector3(WorldMapLoader.CanisterFootprint, WorldMapLoader.CanisterHeight * 0.5f,
                    WorldMapLoader.CanisterFootprint);
                Canister canister = go.AddComponent<Canister>();
                for (int i = 0; i < 3; i++) yield return null;

                float pitch = 60f, distance = 9f;
                var fixedRig = FindFirstObjectByType<FixedAngleCameraRig>();
                if (fixedRig != null) pitch = fixedRig.Pitch;
                var rot = Quaternion.Euler(pitch, 180f, 0f);
                cam.transform.SetPositionAndRotation(focus - rot * Vector3.forward * distance, rot);

                canister.TakeDamage(new DamageInfo(80f, go.transform.position, Vector3.down, Team.Player));
                float deadline = Time.realtimeSinceStartup + 6f;
                while (canister.Fireball == null && Time.realtimeSinceStartup < deadline) yield return null;
                // Frame timing in the standalone varies, so shoot on the fireball's own size (full grown ~0.2 s in).
                deadline = Time.realtimeSinceStartup + 3f;
                while (canister.FireballRadius < 2.3f && Time.realtimeSinceStartup < deadline) yield return null;
                CaptureDirector.WarmUpRender(cam);
                yield return null;
            }

            return new CapturePreset
            {
                Key = "mv1417canister",
                LogTag = "[MV1417Capture]",
                Flag = "-mv1417shot",
                ArmFile = "Temp/mv1417.arm",
                HeadlessMarker = "Temp/mv1417.headless",
                DoneFileName = "_mv1417_done.txt",
                Width = 1600,
                Height = 1000,
                OutputDirs = new[] { "Logs" },
                TimeoutSeconds = 120,
                BeforeSceneLoad = () =>
                {
                    SaveSlotData data = SaveSystem.Load(0);
                    data.WorldIndex = WorldCatalog.IndexOf(WorldIds.City);
                    SaveSystem.Save(0, data);
                    SaveSystem.ActiveSlot = 0;
                },
                Prepare = cam => WaitFrames(6),
                Shots = new List<CaptureShot> { new CaptureShot("MV-1417-canister-blast", Run) },
            };
        }

        // ---- Mv1418CityA13 (MV-1418 AC3) -------------------------------------------------------

        /// <summary>MV-1418 AC3: ONE top-down capture of City a13 (nested walls, centre pylons) built from the
        /// real city_config. Run via <c>cc-mv1418-capture.bat</c>; writes <c>Logs/MV-1418-a13.png</c>.</summary>
        private static CapturePreset BuildMv1418CityA13()
        {
            IEnumerator Run(Camera cam)
            {
                WorldConfig cfg = WorldLibrary.Load(WorldLibrary.City);
                if (!WorldMapLoader.TryLoad(cfg, out MapData map, out string reason)) { Debug.LogWarning("[MV1418Capture] " + reason); yield break; }
                var host = new GameObject("MV1418 Host").transform;
                MapBuild built = MapRuntime.Build(map, host);
                CityDressing.Dress(host, map, cfg, built.Cover);
                for (int i = 0; i < 3; i++) yield return null;

                Vector3 focus = new Vector3(104f, 0f, 212f);
                var rot = Quaternion.Euler(90f, 0f, 0f);
                cam.transform.SetPositionAndRotation(focus + Vector3.up * 40f, rot);
                yield return null;
                CaptureDirector.WarmUpRender(cam);
                yield return null;
            }

            return new CapturePreset
            {
                Key = "mv1418a13",
                LogTag = "[MV1418Capture]",
                Flag = "-mv1418shot",
                ArmFile = "Temp/mv1418.arm",
                HeadlessMarker = "Temp/mv1418.headless",
                DoneFileName = "_mv1418_done.txt",
                Width = 1600,
                Height = 1600,
                OutputDirs = new[] { "Logs" },
                TimeoutSeconds = 120,
                BeforeSceneLoad = () =>
                {
                    SaveSlotData data = SaveSystem.Load(0);
                    data.WorldIndex = WorldCatalog.IndexOf(WorldIds.City);
                    SaveSystem.Save(0, data);
                    SaveSystem.ActiveSlot = 0;
                },
                Prepare = cam => WaitFrames(6),
                Shots = new List<CaptureShot> { new CaptureShot("MV-1418-a13", Run) },
            };
        }

        // ---- Mv1419CityBarricades (MV-1419 AC2) -----------------------------------------------

        /// <summary>MV-1419 AC2: a City area with four destructible pieces of different sizes (1x1, 2x1,
        /// 3x1, 2x3), one at 30% HP, one just hit. ONE shot, no tuning loop. Run via
        /// <c>cc-mv1419-capture.bat</c>; writes <c>Logs/MV-1419-city-barricades.png</c>.</summary>
        private static CapturePreset BuildMv1419CityBarricades()
        {
            IEnumerator Run(Camera cam)
            {
                const float ox = 600f, oz = 600f;
                WorldCover Piece(string id, float x, float z, float w, float d, string dressing) => new WorldCover
                {
                    id = id, x = ox + x, z = oz + 10f + z, width = w, height = 1.2f, depth = d,
                    shape = "box", hp = 150f, dressing = dressing,
                };
                var cfg = new WorldConfig
                {
                    world = "MV-1419 Capture",
                    dials = new WorldDials { areaCount = 1, baseThreat = 0f, threatGrowth = 0f, pacingRhythm = new[] { 1f }, powerupCadence = 99 },
                    areas = new[]
                    {
                        new WorldArea { id = "stub", index = 0, role = "entry",
                            origin = new WorldAreaOrigin { x = ox - 2f, z = oz - 6f }, size = new WorldAreaSize { w = 4f, d = 6f } },
                        new WorldArea { id = "a1", index = 1, role = "normal",
                            origin = new WorldAreaOrigin { x = ox - 10f, z = oz }, size = new WorldAreaSize { w = 20f, d = 20f },
                            cover = new[]
                            {
                                Piece("c1", -6f, -3f, 1f, 1f, "bin"),
                                Piece("c2", -2f, -3f, 2f, 1f, "barrier"),
                                Piece("c3", 3f, -3f, 3f, 1f, "car"),
                                Piece("c4", -4f, 2.5f, 2f, 3f, "bus"),
                                Piece("c5", 3f, 2.5f, 3f, 1f, "car"),
                            } },
                    },
                    gates = new[]
                    {
                        new WorldGate { id = "g0", width = 3f, opensWith = "start",
                            from = new WorldGateEndpoint { area = "stub", wall = "N", pos = 0.5f },
                            to = new WorldGateEndpoint { area = "a1", wall = "S", pos = 0.5f } },
                    },
                };
                if (!WorldMapLoader.TryLoad(cfg, out MapData map, out string reason)) { Debug.LogWarning("[MV1419Capture] " + reason); yield break; }
                var host = new GameObject("MV1419 Host").transform;
                MapBuild built = MapRuntime.Build(map, host);
                CityDressing.Dress(host, map, cfg, built.Cover);
                for (int i = 0; i < 3; i++) yield return null;

                // c3 at 30% HP, c5 just hit (flash + sparks + chips).
                built.Cover[2].Body.GetComponent<DestructibleCover>().TakeDamage(new DamageInfo(105f, built.Cover[2].Body.transform.position, Vector3.down, Team.Player));
                built.Cover[3].Body.GetComponent<DestructibleCover>().TakeDamage(new DamageInfo(105f, built.Cover[3].Body.transform.position, Vector3.down, Team.Player));
                built.Cover[4].Body.GetComponent<DestructibleCover>().TakeDamage(new DamageInfo(10f, built.Cover[4].Body.transform.position + Vector3.up, Vector3.down, Team.Player));

                Vector3 focus = new Vector3(ox, 0f, oz + 10f);
                float pitch = 60f, distance = 14f;
                var fixedRig = FindFirstObjectByType<FixedAngleCameraRig>();
                if (fixedRig != null) pitch = fixedRig.Pitch;
                var rot = Quaternion.Euler(pitch, 180f, 0f);
                cam.transform.SetPositionAndRotation(focus - rot * Vector3.forward * distance, rot);
                yield return null;
                CaptureDirector.WarmUpRender(cam);
                yield return null;
            }

            return new CapturePreset
            {
                Key = "mv1419barricades",
                LogTag = "[MV1419Capture]",
                Flag = "-mv1419shot",
                ArmFile = "Temp/mv1419.arm",
                HeadlessMarker = "Temp/mv1419.headless",
                DoneFileName = "_mv1419_done.txt",
                Width = 1600,
                Height = 1000,
                OutputDirs = new[] { "Logs" },
                TimeoutSeconds = 120,
                BeforeSceneLoad = () =>
                {
                    SaveSlotData data = SaveSystem.Load(0);
                    data.WorldIndex = WorldCatalog.IndexOf(WorldIds.City);
                    SaveSystem.Save(0, data);
                    SaveSystem.ActiveSlot = 0;
                },
                Prepare = cam => WaitFrames(6),
                Shots = new List<CaptureShot> { new CaptureShot("MV-1419-city-barricades", Run) },
            };
        }

        // ---- Mv1423LiveCityA3 (MV-1423 AC2) ---------------------------------------------------

        /// <summary>MV-1423 AC2: ONE capture of the REAL City world (city_config, same build path as BackyardPath),
        /// area a3, at the play camera - canisters and destructible pieces as the live game draws them. Run via
        /// <c>cc-mv1423-capture.bat</c>; writes <c>Logs/MV-1423-city-a3.png</c>.</summary>
        private static CapturePreset BuildMv1423LiveCityA3()
        {
            IEnumerator Run(Camera cam)
            {
                WorldConfig cfg = WorldLibrary.Load(WorldLibrary.City);
                if (!WorldMapLoader.TryLoad(cfg, out MapData map, out string reason)) { Debug.LogWarning("[MV1423Capture] " + reason); yield break; }
                var host = new GameObject("MV1423 Host").transform;
                MapBuild built = MapRuntime.Build(map, host);
                var wm = FindFirstObjectByType<MaxWorlds.Rendering.WorldMaterials>();
                if (wm == null) wm = new GameObject("WorldMaterials").AddComponent<MaxWorlds.Rendering.WorldMaterials>();
                wm.Apply(WorldCatalog.Get(WorldCatalog.IndexOf(WorldIds.City)).Palette);
                CityDressing.Dress(host, map, cfg, built.Cover);
                for (int i = 0; i < 12; i++) yield return null;   // Start (area gate + snapshot) and the surface sweep run for real

                // Max is not in a3 in this scene, so switch the live gate to a3 exactly as crossing into it would.
                if (built.Canisters.Count > 0 && MapStaticBatchRoot.Active != null)
                {
                    foreach (Canister c in built.Canisters)
                    {
                        if (!c.Id.StartsWith("a3_")) continue;
                        Vector3 cp = c.transform.position;
                        MapZone z = map.ZoneAt(cp.x, cp.y, cp.z);
                        if (z != null) { MapStaticBatchRoot.Active.ApplyAreaGate(z.id); MapStaticBatchRoot.Active.enabled = false; break; }  // frozen: nothing re-gates it back to Max's own area
                    }
                }
                for (int i = 0; i < 3; i++) yield return null;
                Vector3 focus = new Vector3(47f, 0f, 42f);
                float pitch = 60f, distance = 24f;
                var fixedRig = FindFirstObjectByType<FixedAngleCameraRig>();
                if (fixedRig != null) pitch = fixedRig.Pitch;
                var rot = Quaternion.Euler(pitch, 180f, 0f);
                cam.transform.SetPositionAndRotation(focus - rot * Vector3.forward * distance, rot);
                yield return null;
                CaptureDirector.WarmUpRender(cam);
                yield return null;
            }

            return new CapturePreset
            {
                Key = "mv1423livecity",
                LogTag = "[MV1423Capture]",
                Flag = "-mv1423shot",
                ArmFile = "Temp/mv1423.arm",
                HeadlessMarker = "Temp/mv1423.headless",
                DoneFileName = "_mv1423_done.txt",
                Width = 1600,
                Height = 1000,
                OutputDirs = new[] { "Logs" },
                TimeoutSeconds = 120,
                BeforeSceneLoad = () =>
                {
                    SaveSlotData data = SaveSystem.Load(0);
                    data.WorldIndex = WorldCatalog.IndexOf(WorldIds.City);
                    SaveSystem.Save(0, data);
                    SaveSystem.ActiveSlot = 0;
                },
                Prepare = cam => WaitFrames(6),
                Shots = new List<CaptureShot> { new CaptureShot("MV-1423-city-a3", Run) },
            };
        }

        /// <summary>MV-1426 AC2: ONE capture of the City a6 ARC STRIKER with a live mark circle under Max, at the
        /// play camera. Run via <c>cc-mv1426-capture.bat</c>; writes <c>Logs/MV-1426-arc-striker-mark.png</c>.</summary>
        private static CapturePreset BuildMv1426ArcStrikerMark()
        {
            string found = "no ARC STRIKER found";

            IEnumerator Prepare(Camera cam)
            {
                for (int i = 0; i < 6; i++) yield return null;

                if (!DevModeController.TryJumpToArea("a6"))
                    throw new CaptureAbortException("DevModeController.TryJumpToArea(\"a6\") found no map/player to jump");

                var hud = FindFirstObjectByType<HudController>();
                if (hud != null) hud.gameObject.SetActive(false);

                var player = FindFirstObjectByType<PlayerController>();
                // The a6 garrison only spawns when Max walks in through the gate (not on a teleport), so stage ONE
                // real ARC STRIKER through the shipped spawner path, 9 m beyond Max in the open.
                RobotEnemy striker = null;
                var spawner = FindFirstObjectByType<EnemySpawner>();
                if (spawner == null) spawner = new GameObject("MV1426 Spawner").AddComponent<EnemySpawner>();
                var spawned = spawner.SpawnExact(EnemyKind.ArcStriker, 1, 0f, true, true);
                if (spawned.Count > 0) striker = spawned[0];
                if (striker != null && player != null)
                {
                    Vector3 pp = player.transform.position;
                    CharacterControllerSafety.SafeReposition(striker.GetComponent<CharacterController>(), new Vector3(pp.x, pp.y, pp.z + 9f), "MV1426CaptureStriker");
                }
                if (striker == null || player == null)
                    throw new CaptureAbortException($"MV-1426: no ARC STRIKER ({(striker == null ? "none" : "found")}) / player ({(player == null ? "none" : "found")}) after jumping to City a6; robots in scene: {FindObjectsByType<RobotEnemy>(FindObjectsInactive.Include).Length}");

                Vector3 sp = striker.transform.position;
                Vector3 p = player.transform.position;
                float until = Time.time + 12f;
                while (Time.time < until && !(striker.ArcStrike != null && striker.ArcStrike.IsMarking && striker.ArcStrike.MarkProgress > 0.4f))
                    yield return null;
                found = $"ARC STRIKER at {sp}, Max at {p}, marking={(striker.ArcStrike != null && striker.ArcStrike.IsMarking)}, strikes={(striker.ArcStrike != null ? striker.ArcStrike.Strikes : -1)}";

                Time.timeScale = 0f;   // hold the live mark for the frame
                Vector3 focus = (sp + p) * 0.5f;
                float pitch = 60f, distance = 13f;
                var fixedRig = FindFirstObjectByType<FixedAngleCameraRig>();
                if (fixedRig != null) { pitch = fixedRig.Pitch; fixedRig.enabled = false; }
                var rot = Quaternion.Euler(pitch, 0f, 0f);
                cam.transform.SetPositionAndRotation(focus - rot * Vector3.forward * distance, rot);
                yield return null;
                CaptureDirector.WarmUpRender(cam);
                yield return null;
            }

            return new CapturePreset
            {
                Key = "mv1426arcstrikermark",
                LogTag = "[MV1426Capture]",
                Flag = "-mv1426shot",
                ArmFile = "Temp/mv1426.arm",
                HeadlessMarker = "Temp/mv1426.headless",
                DoneFileName = "_mv1426_done.txt",
                Width = 1600,
                Height = 1000,
                DisableBrain = false,
                QualityLevelName = "Mobile",
                OutputDirs = new[] { "Logs" },
                TimeoutSeconds = 120,
                BeforeSceneLoad = () =>
                {
                    SaveSlotData data = SaveSystem.Load(0);
                    data.WorldIndex = WorldCatalog.IndexOf(WorldIds.City);
                    SaveSystem.Save(0, data);
                    SaveSystem.ActiveSlot = 0;
                },
                Prepare = Prepare,
                Shots = new List<CaptureShot> { new CaptureShot("MV-1434-arc-striker-mark", NoSetup) },
                ExtraReport = () => found + "\n",
            };
        }

        /// <summary>MV-1429 AC2: ONE capture of City marksman Bolters at the play camera - one mid-aim (red aim
        /// line on Max) and another one's bolt in flight. Run via <c>cc-mv1429-capture.bat</c>; writes
        /// <c>Logs/MV-1429-marksman-bolter.png</c>.</summary>
        private static CapturePreset BuildMv1429MarksmanBolter()
        {
            string found = "no marksman Bolter found";

            RobotEnemy Stage(EnemySpawner spawner, PlayerController player, Vector3 offset, string tag)
            {
                var spawned = spawner.SpawnExact(EnemyKind.Bolter, 1, 0f, true, true);
                if (spawned.Count == 0) return null;
                RobotEnemy r = spawned[0];
                Vector3 pp = player.transform.position;
                CharacterControllerSafety.SafeReposition(r.GetComponent<CharacterController>(), pp + offset, tag);
                return r;
            }

            IEnumerator Prepare(Camera cam)
            {
                for (int i = 0; i < 6; i++) yield return null;

                if (!DevModeController.TryJumpToArea("a6"))
                    throw new CaptureAbortException("DevModeController.TryJumpToArea(\"a6\") found no map/player to jump");

                var hud = FindFirstObjectByType<HudController>();
                if (hud != null) hud.gameObject.SetActive(false);

                var player = FindFirstObjectByType<PlayerController>();
                var spawner = FindFirstObjectByType<EnemySpawner>();
                if (spawner == null) spawner = new GameObject("MV1429 Spawner").AddComponent<EnemySpawner>();
                if (player == null) throw new CaptureAbortException("MV-1429: no player after jumping to City a6");

                RobotEnemy first = Stage(spawner, player, new Vector3(0f, 0f, 11f), "MV1429CaptureFirst");
                if (first == null || !first.IsMarksman)
                    throw new CaptureAbortException($"MV-1429: first Bolter missing or not a marksman ({(first == null ? "none" : "not marksman")})");

                float until = Time.time + 20f;
                while (Time.time < until && (first.Rifle == null || first.Rifle.Shots < 1)) yield return null;

                // The first bolt is now in flight; a second marksman, 11 m the other way, starts its aim.
                RobotEnemy second = Stage(spawner, player, new Vector3(0f, 0f, -11f), "MV1429CaptureSecond");
                if (second == null) throw new CaptureAbortException("MV-1429: second Bolter missing");
                until = Time.time + 6f;
                while (Time.time < until && !(second.Rifle != null && second.Rifle.IsAiming && second.Rifle.AimElapsed > 0.3f)) yield return null;

                Vector3 p = player.transform.position;
                found = $"first shots={(first.Rifle != null ? first.Rifle.Shots : -1)}, bolt alive={(first.Rifle != null && first.Rifle.LastBolt != null)}, second aiming={(second.Rifle != null && second.Rifle.IsAiming)} elapsed={(second.Rifle != null ? second.Rifle.AimElapsed : -1f):F2}, Max at {p}";

                Time.timeScale = 0f;
                float pitch = 60f, distance = 24f;
                var fixedRig = FindFirstObjectByType<FixedAngleCameraRig>();
                if (fixedRig != null) { pitch = fixedRig.Pitch; fixedRig.enabled = false; }
                var rot = Quaternion.Euler(pitch, 0f, 0f);
                cam.transform.SetPositionAndRotation(p - rot * Vector3.forward * distance, rot);
                yield return null;
                CaptureDirector.WarmUpRender(cam);
                yield return null;
            }

            return new CapturePreset
            {
                Key = "mv1429marksmanbolter",
                LogTag = "[MV1429Capture]",
                Flag = "-mv1429shot",
                ArmFile = "Temp/mv1429.arm",
                HeadlessMarker = "Temp/mv1429.headless",
                DoneFileName = "_mv1429_done.txt",
                Width = 1600,
                Height = 1000,
                DisableBrain = false,
                QualityLevelName = "Mobile",
                OutputDirs = new[] { "Logs" },
                TimeoutSeconds = 120,
                BeforeSceneLoad = () =>
                {
                    SaveSlotData data = SaveSystem.Load(0);
                    data.WorldIndex = WorldCatalog.IndexOf(WorldIds.City);
                    SaveSystem.Save(0, data);
                    SaveSystem.ActiveSlot = 0;
                },
                Prepare = Prepare,
                Shots = new List<CaptureShot> { new CaptureShot("MV-1429-marksman-bolter", NoSetup) },
                ExtraReport = () => found + "\n",
            };
        }

        /// <summary>MV-1435 AC2: ONE capture of a City marksman Bolter on its three-wheeled base at the play
        /// camera. Run via <c>cc-mv1435-capture.bat</c>; writes <c>Logs/MV-1435-marksman-wheels.png</c>.</summary>
        private static CapturePreset BuildMv1435MarksmanWheels()
        {
            string found = "no marksman Bolter found";

            IEnumerator Prepare(Camera cam)
            {
                for (int i = 0; i < 6; i++) yield return null;
                if (!DevModeController.TryJumpToArea("a6"))
                    throw new CaptureAbortException("DevModeController.TryJumpToArea(\"a6\") found no map/player to jump");
                var hud = FindFirstObjectByType<HudController>();
                if (hud != null) hud.gameObject.SetActive(false);
                var player = FindFirstObjectByType<PlayerController>();
                var spawner = FindFirstObjectByType<EnemySpawner>();
                if (spawner == null) spawner = new GameObject("MV1435 Spawner").AddComponent<EnemySpawner>();
                if (player == null) throw new CaptureAbortException("MV-1435: no player after jumping to City a6");

                var spawned = spawner.SpawnExact(EnemyKind.Bolter, 1, 0f, true, true);
                if (spawned.Count == 0 || !spawned[0].IsMarksman)
                    throw new CaptureAbortException("MV-1435: marksman Bolter missing");
                RobotEnemy r = spawned[0];
                Vector3 pp = player.transform.position;
                CharacterControllerSafety.SafeReposition(r.GetComponent<CharacterController>(), pp + new Vector3(2.5f, 0f, 5f), "MV1435Capture");
                float until = Time.time + 0.6f;   // a short drive so the wheels have turned, still near Max
                while (Time.time < until) yield return null;

                Vector3 rp = r.transform.position;
                found = $"marksman at {rp}, Max at {pp}";
                Time.timeScale = 0f;
                float pitch = 60f, distance = 9f;
                var fixedRig = FindFirstObjectByType<FixedAngleCameraRig>();
                if (fixedRig != null) { pitch = fixedRig.Pitch; fixedRig.enabled = false; }
                var rot = Quaternion.Euler(pitch, 0f, 0f);
                cam.transform.SetPositionAndRotation(rp - rot * Vector3.forward * distance, rot);
                yield return null;
                CaptureDirector.WarmUpRender(cam);
                yield return null;
            }

            return new CapturePreset
            {
                Key = "mv1435marksmanwheels",
                LogTag = "[MV1435Capture]",
                Flag = "-mv1435shot",
                ArmFile = "Temp/mv1435.arm",
                HeadlessMarker = "Temp/mv1435.headless",
                DoneFileName = "_mv1435_done.txt",
                Width = 1600,
                Height = 1000,
                DisableBrain = false,
                QualityLevelName = "Mobile",
                OutputDirs = new[] { "Logs" },
                TimeoutSeconds = 120,
                BeforeSceneLoad = () =>
                {
                    SaveSlotData data = SaveSystem.Load(0);
                    data.WorldIndex = WorldCatalog.IndexOf(WorldIds.City);
                    SaveSystem.Save(0, data);
                    SaveSystem.ActiveSlot = 0;
                },
                Prepare = Prepare,
                Shots = new List<CaptureShot> { new CaptureShot("MV-1435-marksman-wheels", NoSetup) },
                ExtraReport = () => found + "\n",
            };
        }

        /// <summary>MV-1436 AC2: ONE straight-down orthographic capture of City a5 (Back Alleys) from the real
        /// City build. Run via <c>cc-mv1436-capture.bat</c>; writes <c>Logs/MV-1436-a5-top-down.png</c>.</summary>
        private static CapturePreset BuildMv1436A5TopDown()
        {
            string found = "a5 not framed";

            IEnumerator Prepare(Camera cam)
            {
                for (int i = 0; i < 6; i++) yield return null;
                if (!DevModeController.TryJumpToArea("a5"))
                    throw new CaptureAbortException("DevModeController.TryJumpToArea(\"a5\") found no map/player to jump");
                var hud = FindFirstObjectByType<HudController>();
                if (hud != null) hud.gameObject.SetActive(false);
                for (int i = 0; i < 30; i++) yield return null;

                WorldConfig city = WorldLibrary.Load(WorldLibrary.City);
                Rect fp = city.Area("a5").Footprint;
                Time.timeScale = 0f;
                var fixedRig = FindFirstObjectByType<FixedAngleCameraRig>();
                if (fixedRig != null) fixedRig.enabled = false;
                cam.orthographic = true;
                cam.orthographicSize = Mathf.Max(fp.height * 0.5f, fp.width * 0.5f / cam.aspect) + 1f;
                cam.transform.SetPositionAndRotation(new Vector3(fp.center.x, 60f, fp.center.y), Quaternion.Euler(90f, 0f, 0f));
                found = $"a5 footprint {fp}, ortho size {cam.orthographicSize:F1}";
                yield return null;
                CaptureDirector.WarmUpRender(cam);
                yield return null;
            }

            return new CapturePreset
            {
                Key = "mv1436a5topdown",
                LogTag = "[MV1436Capture]",
                Flag = "-mv1436shot",
                ArmFile = "Temp/mv1436.arm",
                HeadlessMarker = "Temp/mv1436.headless",
                DoneFileName = "_mv1436_done.txt",
                Width = 1600,
                Height = 1000,
                DisableBrain = false,
                QualityLevelName = "Mobile",
                OutputDirs = new[] { "Logs" },
                TimeoutSeconds = 120,
                BeforeSceneLoad = () =>
                {
                    SaveSlotData data = SaveSystem.Load(0);
                    data.WorldIndex = WorldCatalog.IndexOf(WorldIds.City);
                    SaveSystem.Save(0, data);
                    SaveSystem.ActiveSlot = 0;
                },
                Prepare = Prepare,
                Shots = new List<CaptureShot> { new CaptureShot("MV-1436-a5-top-down", NoSetup) },
                ExtraReport = () => found + "\n",
            };
        }

        /// <summary>MV-1470 AC2: three shots of the City -> Reef exit corridor from the play camera, one
        /// per section (d = 5, 15, 25 m), saved under Logs/ with each shot's median luminance written to
        /// <c>Logs/MV-1470-luminance.txt</c>. Run via <c>cc-mv1470-capture.bat</c>.</summary>
        private static CapturePreset BuildMv1470CityReefCorridor() =>
            BuildCityReefCorridorPreset("MV-1470", "mv1470citreefcorridor", "-mv1470shot", new[] { 5f / 30f, 15f / 30f, 25f / 30f },
                new[] { "MV-1470-1-station-street", "MV-1470-2-underpass", "MV-1470-3-harbour-gantry" });

        /// <summary>MV-1473 AC2 (and MV-1470's): shots of the City -> Reef corridor at fractions of its length.</summary>
        private static CapturePreset BuildCityReefCorridorPreset(string ticket, string key, string flag, float[] fractions, string[] names)
        {
            string outDir = System.IO.Path.GetFullPath(System.IO.Path.Combine(Application.dataPath, "..", "Logs"));
            float[] shotD = new float[fractions.Length];
            string tag = ticket.Replace("-", "");
            var report = new System.Text.StringBuilder();
            Vector2 doorMouth = default;
            Wall wall = Wall.E;
            Vector3 Out(Wall w) => w switch { Wall.N => Vector3.forward, Wall.S => Vector3.back, Wall.E => Vector3.right, _ => Vector3.left };

            IEnumerator Prepare(Camera cam)
            {
                for (int i = 0; i < 6; i++) yield return null;
                var path = FindFirstObjectByType<BackyardPath>();
                if (path == null || path.Cfg == null || path.Map == null)
                    throw new CaptureAbortException("the City built no BackyardPath to open the corridor from");
                int city = WorldCatalog.IndexOf(WorldIds.City);
                WorldTransitionEntry entry = WorldCatalog.Get(city).Entry;
                WorldJoinSequence.OpenExitDoor(path.Cfg, path.Map, entry, city, path.ExitGate);
                for (int i = 0; i < 4; i++) yield return null;
                if (FindFirstObjectByType<WorldJoinSequence>() == null)
                    throw new CaptureAbortException("WorldJoinSequence failed to build the City exit corridor");
                doorMouth = entry.ExitDoorMouth(path.Cfg);
                wall = entry.ExitWall;
                for (int f = 0; f < fractions.Length; f++) shotD[f] = fractions[f] * entry.CorridorLength;
                var hud = FindFirstObjectByType<HudController>();
                if (hud != null) hud.gameObject.SetActive(false);

                // WorldJoinSequence re-teleports Max to d=1 the instant he first crosses the door
                // (MV-1123 BeginCorridorWalk), so cross it once here; later placements then stick.
                var p0 = FindFirstObjectByType<PlayerController>();
                if (p0 == null) throw new CaptureAbortException("no Max in the scene");
                var cc0 = p0.GetComponent<CharacterController>();
                if (cc0 != null) cc0.enabled = false;
                p0.transform.position = new Vector3(doorMouth.x, p0.transform.position.y, doorMouth.y) + Out(wall) * 2f;
                if (cc0 != null) cc0.enabled = true;
                for (int i = 0; i < 4; i++) yield return null;
            }

            Func<Camera, IEnumerator> Setup(int idx)
            {
                IEnumerator Run(Camera cam)
                {
                    var player = FindFirstObjectByType<PlayerController>();
                    if (player == null) throw new CaptureAbortException("no Max in the scene");
                    var cc = player.GetComponent<CharacterController>();
                    Vector3 at = new Vector3(doorMouth.x, player.transform.position.y, doorMouth.y) + Out(wall) * shotD[idx];
                    if (cc != null) cc.enabled = false;
                    player.transform.position = at;
                    if (cc != null) cc.enabled = true;
                    // WorldJoinSequence.Update drives the lighting from Max's position; the capture
                    // camera is placed with the production rig's own pitch and distance.
                    for (int i = 0; i < 4; i++) yield return null;
                    var rig = FindFirstObjectByType<FixedAngleCameraRig>();
                    float pitch = rig != null ? rig.Pitch : 60f;
                    float distance = rig != null ? rig.Distance : 20f;
                    var rot = Quaternion.Euler(pitch, 0f, 0f);
                    cam.transform.SetPositionAndRotation(new Vector3(at.x, 1f, at.z) - rot * Vector3.forward * distance, rot);
                    CaptureDirector.WarmUpRender(cam);
                    for (int i = 0; i < 3; i++) yield return null;
                }
                return Run;
            }

            Action<Texture2D> Measure(int idx) => tex =>
            {
                var px = tex.GetPixels32();
                var lum = new byte[px.Length];
                for (int i = 0; i < px.Length; i++)
                    lum[i] = (byte)Mathf.Clamp(Mathf.RoundToInt(0.2126f * px[i].r + 0.7152f * px[i].g + 0.0722f * px[i].b), 0, 255);
                Array.Sort(lum);
                report.AppendLine($"{names[idx]} d={shotD[idx]}m median luminance = {lum[lum.Length / 2]}/255");
                System.IO.File.WriteAllText(System.IO.Path.Combine(outDir, ticket + "-luminance.txt"), report.ToString());
            };

            var shots = new List<CaptureShot>();
            for (int i = 0; i < names.Length; i++) shots.Add(new CaptureShot(names[i], Setup(i), null, Measure(i)));

            return new CapturePreset
            {
                Key = key,
                LogTag = $"[{tag}Capture]",
                Flag = flag,
                ArmFile = $"Temp/{tag.ToLowerInvariant()}.arm",
                HeadlessMarker = $"Temp/{tag.ToLowerInvariant()}.headless",
                DoneFileName = $"_{tag.ToLowerInvariant()}_done.txt",
                Width = 1600,
                Height = 1000,
                OutputDirs = new[] { outDir },
                TimeoutSeconds = 120,
                BeforeSceneLoad = () =>
                {
                    SaveSlotData data = SaveSystem.Load(0);
                    data.WorldIndex = WorldCatalog.IndexOf(WorldIds.City);
                    SaveSystem.Save(0, data);
                    SaveSystem.ActiveSlot = 0;
                },
                Prepare = Prepare,
                Shots = shots,
            };
        }

        /// <summary>MV-1472 AC2: City a2 and a15 from the production camera and look (HUD hidden), saved under
        /// <c>Logs/</c>, each measured for median luminance, median B minus R and the share of amber pixels
        /// (R &gt; B + 40 and R &gt; 90), written to <c>Logs/MV-1472-metrics.txt</c>. Run via
        /// <c>cc-mv1472-capture.bat</c>. Same production-camera route as <see cref="BuildMv1249MothershipLookCheck"/>.</summary>
        private static CapturePreset BuildMv1472CityStreetLook()
        {
            string outDir = System.IO.Path.GetFullPath(System.IO.Path.Combine(Application.dataPath, "..", "Logs"));
            string[] areas = { "a2", "a15" };
            var report = new System.Text.StringBuilder();

            IEnumerator FrameArea(string area)
            {
                if (!DevModeController.TryJumpToArea(area))
                    throw new CaptureAbortException($"DevModeController.TryJumpToArea(\"{area}\") found no map/player to jump");
                float until = Time.time + 3f;
                while (Time.time < until) yield return null;
            }

            IEnumerator Prepare(Camera cam)
            {
                for (int i = 0; i < 6; i++) yield return null;
                var hud = FindFirstObjectByType<HudController>();
                if (hud != null) hud.gameObject.SetActive(false);
                yield return FrameArea(areas[0]);
            }

            Action<Texture2D> Measure(string area) => tex =>
            {
                Color32[] px = tex.GetPixels32();
                var lum = new byte[px.Length];
                var bMinusR = new short[px.Length];
                int amber = 0;
                for (int i = 0; i < px.Length; i++)
                {
                    Color32 c = px[i];
                    lum[i] = (byte)Mathf.Clamp(Mathf.RoundToInt(0.2126f * c.r + 0.7152f * c.g + 0.0722f * c.b), 0, 255);
                    bMinusR[i] = (short)(c.b - c.r);
                    if (c.r > c.b + 40 && c.r > 90) amber++;
                }
                Array.Sort(lum);
                Array.Sort(bMinusR);
                report.AppendLine($"{area}: median luminance={lum[lum.Length / 2]}/255 median B-R={bMinusR[bMinusR.Length / 2]} " +
                                  $"amber={100f * amber / px.Length:F1}%");
                System.IO.File.WriteAllText(System.IO.Path.Combine(outDir, "MV-1472-metrics.txt"), report.ToString());
            };

            var shots = new List<CaptureShot>();
            for (int i = 0; i < areas.Length; i++)
            {
                string area = areas[i];
                Func<Camera, IEnumerator> setup = i == 0 ? NoSetup : (cam => FrameArea(area));
                shots.Add(new CaptureShot($"MV-1472-{area}", setup, null, Measure(area)));
            }

            return new CapturePreset
            {
                Key = "mv1472citystreetlook",
                LogTag = "[MV1472Capture]",
                Flag = "-mv1472shot",
                ArmFile = "Temp/mv1472.arm",
                HeadlessMarker = "Temp/mv1472.headless",
                DoneFileName = "_mv1472_done.txt",
                Width = 1600,
                Height = 1000,
                DisableBrain = false,   // the live production camera, never a manual pose
                OutputDirs = new[] { outDir },
                TimeoutSeconds = 150,
                BeforeSceneLoad = () =>
                {
                    SaveSlotData data = SaveSystem.Load(0);
                    data.WorldIndex = WorldCatalog.IndexOf(WorldIds.City);
                    SaveSystem.Save(0, data);
                    SaveSystem.ActiveSlot = 0;
                },
                Prepare = Prepare,
                Shots = shots,
            };
        }

        /// <summary>MV-1483 AC2: City a2, a15 and a Pylon outside every lamp pool, from the production camera and look
        /// (HUD hidden). Per frame: median luminance, unlit tarmac (darkest 40%) median luminance and |R-B|, amber share
        /// (R &gt; B + 40 and R &gt; 90) with its median luminance; for the pylon shot, the median B-R of the pylon's
        /// on-screen body. Written to <c>Logs/MV-1483-metrics.txt</c>. Run via <c>cc-mv1483-capture.bat</c>.</summary>
        private static CapturePreset BuildMv1483CityMood()
        {
            string outDir = System.IO.Path.GetFullPath(System.IO.Path.Combine(Application.dataPath, "..", "Logs"));
            string[] areas = { "a2", "a15" };
            var report = new System.Text.StringBuilder();
            Rect pylonRect = Rect.zero;
            string pylonInfo = "";

            IEnumerator FrameArea(string area)
            {
                if (!DevModeController.TryJumpToArea(area))
                    throw new CaptureAbortException("DevModeController.TryJumpToArea(" + area + ") found no map/player to jump");
                float until = Time.time + 3f;
                while (Time.time < until) yield return null;
            }

            IEnumerator Prepare(Camera cam)
            {
                for (int i = 0; i < 6; i++) yield return null;
                var hud = FindFirstObjectByType<HudController>();
                if (hud != null) hud.gameObject.SetActive(false);
                yield return FrameArea(areas[0]);
            }

            IEnumerator FramePylon(Camera cam)
            {
                // The Pylon farthest from every lamp pool: its body is lit by the moon/ambient only.
                var pools = new List<Renderer>();
                foreach (var r in FindObjectsByType<MeshRenderer>(FindObjectsSortMode.None))
                    if (r != null && r.name == "Pool") pools.Add(r);
                Pylon best = null; float bestD = -1f;
                foreach (var p in FindObjectsByType<Pylon>(FindObjectsSortMode.None))
                {
                    if (p == null) continue;
                    float d = float.MaxValue;
                    foreach (var r in pools)
                    {
                        Vector3 c = r.bounds.center; c.y = p.transform.position.y;
                        d = Mathf.Min(d, Vector3.Distance(c, p.transform.position) - r.bounds.extents.x);
                    }
                    if (d > bestD) { bestD = d; best = p; }
                }
                if (best == null) throw new CaptureAbortException("no Pylon found in the City");
                GameObject playerObj = GameObject.FindGameObjectWithTag("Player");
                if (playerObj == null) throw new CaptureAbortException("no Player");
                var cc = playerObj.GetComponent<CharacterController>();
                bool was = cc != null && cc.enabled;
                if (cc != null) cc.enabled = false;
                playerObj.transform.position = best.transform.position + new Vector3(2.5f, 0f, -1.0f);
                if (cc != null) cc.enabled = was;
                float until = Time.time + 3f;
                while (Time.time < until) yield return null;

                Bounds b = default; bool has = false;
                foreach (var r in best.GetComponentsInChildren<Renderer>())
                {
                    if (r == null || !r.enabled) continue;
                    if (!has) { b = r.bounds; has = true; } else b.Encapsulate(r.bounds);
                }
                Vector3 mn = cam.WorldToScreenPoint(new Vector3(b.min.x, b.min.y, b.min.z));
                Vector3 mx = cam.WorldToScreenPoint(new Vector3(b.max.x, b.max.y, b.max.z));
                Vector3 m2 = cam.WorldToScreenPoint(new Vector3(b.min.x, b.max.y, b.max.z));
                Vector3 m3 = cam.WorldToScreenPoint(new Vector3(b.max.x, b.min.y, b.min.z));
                float x0 = Mathf.Min(Mathf.Min(mn.x, mx.x), Mathf.Min(m2.x, m3.x)), x1 = Mathf.Max(Mathf.Max(mn.x, mx.x), Mathf.Max(m2.x, m3.x));
                float y0 = Mathf.Min(Mathf.Min(mn.y, mx.y), Mathf.Min(m2.y, m3.y)), y1 = Mathf.Max(Mathf.Max(mn.y, mx.y), Mathf.Max(m2.y, m3.y));
                float sx = 1f / Mathf.Max(1, cam.pixelWidth), sy = 1f / Mathf.Max(1, cam.pixelHeight);
                pylonRect = new Rect(x0 * sx, y0 * sy, (x1 - x0) * sx, (y1 - y0) * sy);   // normalised
                pylonInfo = "pylon '" + best.name + "' at " + best.transform.position + ", " + bestD.ToString("F1") + " m outside the nearest pool";
            }

            Action<Texture2D> Measure(string name, bool pylon) => tex =>
            {
                Color32[] px = tex.GetPixels32();
                int n = px.Length;
                var lum = new byte[n];
                for (int i = 0; i < n; i++)
                {
                    Color32 c = px[i];
                    lum[i] = (byte)Mathf.Clamp(Mathf.RoundToInt(0.2126f * c.r + 0.7152f * c.g + 0.0722f * c.b), 0, 255);
                }
                var order = new int[n];
                for (int i = 0; i < n; i++) order[i] = i;
                Array.Sort(order, (a, b) => lum[a].CompareTo(lum[b]));
                int dark = (int)(n * 0.4f);
                var dr = new byte[dark]; var db = new byte[dark]; var dl = new byte[dark];
                for (int i = 0; i < dark; i++) { dr[i] = px[order[i]].r; db[i] = px[order[i]].b; dl[i] = lum[order[i]]; }
                Array.Sort(dr); Array.Sort(db);
                var amberLum = new List<byte>();
                for (int i = 0; i < n; i++)
                {
                    Color32 c = px[i];
                    if (c.r > c.b + 40 && c.r > 90) amberLum.Add(lum[i]);
                }
                amberLum.Sort();
                string line = name + ": median luminance=" + lum[order[n / 2]] + "/255; unlit tarmac (darkest 40%): median lum=" + dl[dark / 2] +
                              " median R=" + dr[dark / 2] + " median B=" + db[dark / 2] + " |R-B|=" + Mathf.Abs(dr[dark / 2] - db[dark / 2]) +
                              "; amber=" + (100f * amberLum.Count / n).ToString("F1") + "% amber median lum=" + (amberLum.Count > 0 ? amberLum[amberLum.Count / 2] : 0);
                if (pylon)
                {
                    int x0 = Mathf.Clamp(Mathf.RoundToInt(pylonRect.xMin * tex.width), 0, tex.width - 1);
                    int x1 = Mathf.Clamp(Mathf.RoundToInt(pylonRect.xMax * tex.width), x0 + 1, tex.width);
                    int y0 = Mathf.Clamp(Mathf.RoundToInt(pylonRect.yMin * tex.height), 0, tex.height - 1);
                    int y1 = Mathf.Clamp(Mathf.RoundToInt(pylonRect.yMax * tex.height), y0 + 1, tex.height);
                    var bmr = new List<int>(); var rs = new List<int>(); var gs = new List<int>(); var bs = new List<int>();
                    for (int y = y0; y < y1; y++)
                    for (int x = x0; x < x1; x++)
                    {
                        Color32 c = px[y * tex.width + x];
                        bmr.Add(c.b - c.r); rs.Add(c.r); gs.Add(c.g); bs.Add(c.b);
                    }
                    bmr.Sort(); rs.Sort(); gs.Sort(); bs.Sort();
                    int m = bmr.Count / 2;
                    line += "; " + pylonInfo + "; pylon box px=[" + x0 + "," + y0 + ".." + x1 + "," + y1 + "] median RGB=(" + rs[m] + "," + gs[m] + "," + bs[m] + ") median B-R=" + bmr[m];
                }
                report.AppendLine(line);
                System.IO.File.WriteAllText(System.IO.Path.Combine(outDir, "MV-1483-metrics.txt"), report.ToString());
            };

            var shots = new List<CaptureShot>();
            for (int i = 0; i < areas.Length; i++)
            {
                string area = areas[i];
                Func<Camera, IEnumerator> setup = i == 0 ? NoSetup : (cam => FrameArea(area));
                shots.Add(new CaptureShot("MV-1483-" + area, setup, null, Measure(area, false)));
            }
            shots.Add(new CaptureShot("MV-1483-pylon", FramePylon, null, Measure("pylon", true)));

            return new CapturePreset
            {
                Key = "mv1483citymood",
                LogTag = "[MV1483Capture]",
                Flag = "-mv1483shot",
                ArmFile = "Temp/mv1483.arm",
                HeadlessMarker = "Temp/mv1483.headless",
                DoneFileName = "_mv1483_done.txt",
                Width = 1600,
                Height = 1000,
                DisableBrain = false,
                OutputDirs = new[] { outDir },
                TimeoutSeconds = 200,
                BeforeSceneLoad = () =>
                {
                    SaveSlotData data = SaveSystem.Load(0);
                    data.WorldIndex = WorldCatalog.IndexOf(WorldIds.City);
                    SaveSystem.Save(0, data);
                    SaveSystem.ActiveSlot = 0;
                },
                Prepare = Prepare,
                Shots = shots,
            };
        }

        /// <summary>MV-1486 AC2: City a2 and a15 from the production camera and look (HUD hidden). Per frame: amber pixels
        /// (R &gt; B + 40 and R &gt; 90) median and 95th-percentile luminance; unlit tarmac (darkest 40%) median luminance and |R-B|;
        /// and the count of amber pixels whose camera ray first hits an upward-facing surface above 0.3 m (a wall or roof top
        /// face), found by Physics.Raycast on every 3rd pixel in each axis. Written to <c>Logs/MV-1486-metrics.txt</c>.
        /// Run via <c>cc-mv1486-capture.bat</c>.</summary>
        private static CapturePreset BuildMv1486CityPools()
        {
            string outDir = System.IO.Path.GetFullPath(System.IO.Path.Combine(Application.dataPath, "..", "Logs"));
            string[] areas = { "a2", "a15" };
            var report = new System.Text.StringBuilder();
            Camera shotCam = null;

            IEnumerator FrameArea(string area)
            {
                if (!DevModeController.TryJumpToArea(area))
                    throw new CaptureAbortException("DevModeController.TryJumpToArea(" + area + ") found no map/player to jump");
                float until = Time.time + 3f;
                while (Time.time < until) yield return null;
            }

            IEnumerator Prepare(Camera cam)
            {
                shotCam = cam;
                for (int i = 0; i < 6; i++) yield return null;
                var hud = FindFirstObjectByType<HudController>();
                if (hud != null) hud.gameObject.SetActive(false);
                yield return FrameArea(areas[0]);
            }

            Action<Texture2D> Measure(string name) => tex =>
            {
                Color32[] px = tex.GetPixels32();
                int n = px.Length;
                var lum = new byte[n];
                for (int i = 0; i < n; i++)
                {
                    Color32 c = px[i];
                    lum[i] = (byte)Mathf.Clamp(Mathf.RoundToInt(0.2126f * c.r + 0.7152f * c.g + 0.0722f * c.b), 0, 255);
                }
                var order = new int[n];
                for (int i = 0; i < n; i++) order[i] = i;
                Array.Sort(order, (a, b) => lum[a].CompareTo(lum[b]));
                int dark = (int)(n * 0.4f);
                var dr = new byte[dark]; var db = new byte[dark];
                for (int i = 0; i < dark; i++) { dr[i] = px[order[i]].r; db[i] = px[order[i]].b; }
                Array.Sort(dr); Array.Sort(db);
                var amberLum = new List<byte>();
                for (int i = 0; i < n; i++)
                {
                    Color32 c = px[i];
                    if (c.r > c.b + 40 && c.r > 90) amberLum.Add(lum[i]);
                }
                amberLum.Sort();
                int topFace = 0, sampled = 0;
                var hitNames = new Dictionary<string, int>();
                var poolRects = new List<Bounds>();
                foreach (var pr in FindObjectsByType<MeshRenderer>(FindObjectsSortMode.None))
                    if (pr != null && pr.name == "Pool" && pr.transform.parent != null && pr.transform.parent.name == "Street Lamp") poolRects.Add(pr.bounds);
                if (shotCam != null)
                {
                    for (int y = 0; y < tex.height; y += 3)
                    for (int x = 0; x < tex.width; x += 3)
                    {
                        Color32 c = px[y * tex.width + x];
                        if (!(c.r > c.b + 40 && c.r > 90)) continue;
                        sampled++;
                        Ray ray = shotCam.ScreenPointToRay(new Vector3((x + 0.5f) * shotCam.pixelWidth / tex.width, (y + 0.5f) * shotCam.pixelHeight / tex.height, 0f));
                        if (Physics.Raycast(ray, out RaycastHit hit, 500f, ~0, QueryTriggerInteraction.Ignore) && hit.normal.y > 0.7f && hit.point.y > 0.3f)
                        {
                            bool inPool = false;
                            foreach (Bounds pb in poolRects)
                                if (Mathf.Abs(hit.point.x - pb.center.x) < pb.extents.x && Mathf.Abs(hit.point.z - pb.center.z) < pb.extents.z) { inPool = true; break; }
                            if (inPool) { topFace++; string hn = hit.collider.name; hitNames[hn] = hitNames.TryGetValue(hn, out int hc) ? hc + 1 : 1; }
                        }
                    }
                }
                int dm = dark / 2;
                int p95 = amberLum.Count > 0 ? amberLum[Mathf.Min(amberLum.Count - 1, (int)(amberLum.Count * 0.95f))] : 0;
                report.AppendLine(name + ": amber=" + (100f * amberLum.Count / n).ToString("F1") + "% median lum=" + (amberLum.Count > 0 ? amberLum[amberLum.Count / 2] : 0) + " p95 lum=" + p95 +
                                  "; unlit tarmac (darkest 40%): median R=" + dr[dm] + " median B=" + db[dm] + " |R-B|=" + Mathf.Abs(dr[dm] - db[dm]) + " median lum=" + lum[order[dm]] +
                                  "; amber pixels sampled=" + sampled + " whose ray first hits a top face above 0.3 m inside a lamp pool's footprint=" + topFace + " [" + string.Join(", ", System.Linq.Enumerable.Select(hitNames, kv => kv.Key + " x" + kv.Value)) + "]");
                System.IO.File.WriteAllText(System.IO.Path.Combine(outDir, "MV-1486-metrics.txt"), report.ToString());
            };

            var shots = new List<CaptureShot>();
            for (int i = 0; i < areas.Length; i++)
            {
                string area = areas[i];
                Func<Camera, IEnumerator> setup = i == 0 ? NoSetup : (cam => FrameArea(area));
                shots.Add(new CaptureShot("MV-1486-" + area, setup, null, Measure(area)));
            }

            return new CapturePreset
            {
                Key = "mv1486citypools",
                LogTag = "[MV1486Capture]",
                Flag = "-mv1486shot",
                ArmFile = "Temp/mv1486.arm",
                HeadlessMarker = "Temp/mv1486.headless",
                DoneFileName = "_mv1486_done.txt",
                Width = 1600,
                Height = 1000,
                DisableBrain = false,
                OutputDirs = new[] { outDir },
                TimeoutSeconds = 200,
                BeforeSceneLoad = () =>
                {
                    SaveSlotData data = SaveSystem.Load(0);
                    data.WorldIndex = WorldCatalog.IndexOf(WorldIds.City);
                    SaveSystem.Save(0, data);
                    SaveSystem.ActiveSlot = 0;
                },
                Prepare = Prepare,
                Shots = shots,
            };
        }

        /// <summary>MV-1502 AC2: ONE capture of a railing run (an L of two 6 m runs) from the play camera, City a2, HUD hidden.
        /// The runs are built by <c>CityKit.BuildRailing</c> beside Max for the shot only. Writes <c>docs/press/mv1502-railing.png</c>.
        /// Run via <c>cc-mv1502-capture.bat</c>.</summary>
        private static CapturePreset BuildMv1502Railing()
        {
            string outDir = System.IO.Path.GetFullPath(System.IO.Path.Combine(Application.dataPath, "..", "docs", "press"));
            GameObject host = null;

            IEnumerator Prepare(Camera cam)
            {
                for (int i = 0; i < 6; i++) yield return null;
                var hud = FindFirstObjectByType<HudController>();
                if (hud != null) hud.gameObject.SetActive(false);
                if (!DevModeController.TryJumpToArea("a2"))
                    throw new CaptureAbortException("DevModeController.TryJumpToArea(a2) found no map/player to jump");
                float until = Time.time + 3f;
                while (Time.time < until) yield return null;
                var player = GameObject.FindGameObjectWithTag("Player");
                if (player == null) throw new CaptureAbortException("no Player");
                Vector3 p = player.transform.position;
                host = new GameObject("MV1502 Railing Host");
                CityKit.BuildRailing(host.transform, new Vector3(p.x + 2f, 0f, p.z + 3f), new Vector3(6f, 1.1f, 0.2f));
                CityKit.BuildRailing(host.transform, new Vector3(p.x + 5f, 0f, p.z + 0f), new Vector3(0.2f, 1.1f, 6f));
                for (int i = 0; i < 3; i++) yield return null;
            }

            return new CapturePreset
            {
                Key = "mv1502railing",
                LogTag = "[MV1502Capture]",
                Flag = "-mv1502shot",
                ArmFile = "Temp/mv1502.arm",
                HeadlessMarker = "Temp/mv1502.headless",
                DoneFileName = "_mv1502_done.txt",
                Width = 1600,
                Height = 1000,
                DisableBrain = false,
                OutputDirs = new[] { outDir },
                TimeoutSeconds = 200,
                BeforeSceneLoad = () =>
                {
                    SaveSlotData data = SaveSystem.Load(0);
                    data.WorldIndex = WorldCatalog.IndexOf(WorldIds.City);
                    SaveSystem.Save(0, data);
                    SaveSystem.ActiveSlot = 0;
                },
                Prepare = Prepare,
                Shots = new List<CaptureShot> { new CaptureShot("mv1502-railing", NoSetup) },
                Cleanup = () => { if (host != null) UnityEngine.Object.Destroy(host); },
            };
        }

        /// <summary>MV-1499 AC2: ONE capture of City cars (one along X, one along Z, two body colours) beside Max from the play
        /// camera, City a1, HUD hidden. Built by <c>CityKit.BuildCar</c> for the shot only. Writes <c>docs/press/mv1499-city-car.png</c>.
        /// Run via <c>cc-mv1499-capture.bat</c>.</summary>
        private static CapturePreset BuildMv1499CityCar()
        {
            string outDir = System.IO.Path.GetFullPath(System.IO.Path.Combine(Application.dataPath, "..", "docs", "press"));
            GameObject host = null;

            IEnumerator Prepare(Camera cam)
            {
                for (int i = 0; i < 6; i++) yield return null;
                var hud = FindFirstObjectByType<HudController>();
                if (hud != null) hud.gameObject.SetActive(false);
                if (!DevModeController.TryJumpToArea("a1"))
                    throw new CaptureAbortException("DevModeController.TryJumpToArea(a1) found no map/player to jump");
                float until = Time.time + 3f;
                while (Time.time < until) yield return null;
                var player = GameObject.FindGameObjectWithTag("Player");
                if (player == null) throw new CaptureAbortException("no Player");
                Vector3 p = player.transform.position;
                host = new GameObject("MV1499 Car Host");
                CityKit.BuildCar(host.transform, new Vector3(p.x + 3.5f, 0f, p.z + 2.5f), new Vector3(4f, 1.2f, 1.8f));
                CityKit.BuildCar(host.transform, new Vector3(p.x - 3.5f, 0f, p.z + 3.5f), new Vector3(1.8f, 1.2f, 4f));
                for (int i = 0; i < 3; i++) yield return null;
            }

            return new CapturePreset
            {
                Key = "mv1499citycar",
                LogTag = "[MV1499Capture]",
                Flag = "-mv1499shot",
                ArmFile = "Temp/mv1499.arm",
                HeadlessMarker = "Temp/mv1499.headless",
                DoneFileName = "_mv1499_done.txt",
                Width = 1600,
                Height = 1000,
                DisableBrain = false,
                OutputDirs = new[] { outDir },
                TimeoutSeconds = 200,
                BeforeSceneLoad = () =>
                {
                    SaveSlotData data = SaveSystem.Load(0);
                    data.WorldIndex = WorldCatalog.IndexOf(WorldIds.City);
                    SaveSystem.Save(0, data);
                    SaveSystem.ActiveSlot = 0;
                },
                Prepare = Prepare,
                Shots = new List<CaptureShot> { new CaptureShot("mv1499-city-car", NoSetup) },
                Cleanup = () => { if (host != null) UnityEngine.Object.Destroy(host); },
            };
        }

        /// <summary>MV-1506 AC2: ONE capture of City a1's real parked car a1_k6 with its parking-bay lines, from the play camera,
        /// HUD hidden. Writes <c>docs/press/mv1506-car-bay.png</c>. Run via <c>cc-mv1506-capture.bat</c>.</summary>
        private static CapturePreset BuildMv1506CarBay()
        {
            string outDir = System.IO.Path.GetFullPath(System.IO.Path.Combine(Application.dataPath, "..", "docs", "press"));

            IEnumerator Prepare(Camera cam)
            {
                for (int i = 0; i < 6; i++) yield return null;
                var hud = FindFirstObjectByType<HudController>();
                if (hud != null) hud.gameObject.SetActive(false);
                if (!DevModeController.TryJumpToArea("a1"))
                    throw new CaptureAbortException("DevModeController.TryJumpToArea(a1) found no map/player to jump");
                float until = Time.time + 3f;
                while (Time.time < until) yield return null;
                var player = GameObject.FindGameObjectWithTag("Player");
                if (player == null) throw new CaptureAbortException("no Player");
                var cc = player.GetComponent<CharacterController>();
                if (cc != null) cc.enabled = false;
                player.transform.position = new Vector3(25f, player.transform.position.y, 5f); // a1_k6 stands at (25, 1.1)
                if (cc != null) cc.enabled = true;
                until = Time.time + 2f;
                while (Time.time < until) yield return null;
            }

            return new CapturePreset
            {
                Key = "mv1506carbay",
                LogTag = "[MV1506Capture]",
                Flag = "-mv1506shot",
                ArmFile = "Temp/mv1506.arm",
                HeadlessMarker = "Temp/mv1506.headless",
                DoneFileName = "_mv1506_done.txt",
                Width = 1600,
                Height = 1000,
                DisableBrain = false,
                OutputDirs = new[] { outDir },
                TimeoutSeconds = 200,
                BeforeSceneLoad = () =>
                {
                    SaveSlotData data = SaveSystem.Load(0);
                    data.WorldIndex = WorldCatalog.IndexOf(WorldIds.City);
                    SaveSystem.Save(0, data);
                    SaveSystem.ActiveSlot = 0;
                },
                Prepare = Prepare,
                Shots = new List<CaptureShot> { new CaptureShot("mv1506-car-bay", NoSetup) },
            };
        }

        /// <summary>MV-1507 AC2: ONE capture of a City repair bay recharging at ~50% (forced through its own checkpoint-restore
        /// entry point), from the play camera, HUD hidden. Writes <c>docs/press/mv1507-repair-recharge.png</c>.
        /// Run via <c>cc-mv1507-capture.bat</c>.</summary>
        private static CapturePreset BuildMv1507RepairRecharge()
        {
            string outDir = System.IO.Path.GetFullPath(System.IO.Path.Combine(Application.dataPath, "..", "docs", "press"));

            IEnumerator Prepare(Camera cam)
            {
                for (int i = 0; i < 6; i++) yield return null;
                var hud = FindFirstObjectByType<HudController>();
                if (hud != null) hud.gameObject.SetActive(false);
                if (!DevModeController.TryJumpToArea("a1"))
                    throw new CaptureAbortException("DevModeController.TryJumpToArea(a1) found no map/player to jump");
                float until = Time.time + 3f;
                while (Time.time < until) yield return null;
                var player = GameObject.FindGameObjectWithTag("Player");
                if (player == null) throw new CaptureAbortException("no Player");

                RepairBay bay = null;
                foreach (RepairBay b in FindObjectsByType<RepairBay>(FindObjectsSortMode.None))
                    if (b.Id.Length > 0 && (bay == null || b.transform.position.z < bay.transform.position.z)) bay = b;
                if (bay == null) throw new CaptureAbortException("no repair bay built");

                RepairBay.ApplyCheckpointStates(new[] { bay.Id }, new[] { RepairBay.RechargeSeconds * 0.5f }, null);
                var cc = player.GetComponent<CharacterController>();
                if (cc != null) cc.enabled = false;
                Vector3 bp = bay.transform.position;
                player.transform.position = new Vector3(bp.x + 3.5f, player.transform.position.y, bp.z - 1.5f);
                if (cc != null) cc.enabled = true;
                until = Time.time + 2f;
                while (Time.time < until) yield return null;
            }

            return new CapturePreset
            {
                Key = "mv1507recharge",
                LogTag = "[MV1507Capture]",
                Flag = "-mv1507shot",
                ArmFile = "Temp/mv1507.arm",
                HeadlessMarker = "Temp/mv1507.headless",
                DoneFileName = "_mv1507_done.txt",
                Width = 1600,
                Height = 1000,
                DisableBrain = false,
                OutputDirs = new[] { outDir },
                TimeoutSeconds = 200,
                BeforeSceneLoad = () =>
                {
                    SaveSlotData data = SaveSystem.Load(0);
                    data.WorldIndex = WorldCatalog.IndexOf(WorldIds.City);
                    SaveSystem.Save(0, data);
                    SaveSystem.ActiveSlot = 0;
                },
                Prepare = Prepare,
                Shots = new List<CaptureShot> { new CaptureShot("mv1507-repair-recharge", NoSetup) },
            };
        }

        /// <summary>MV-1698 AC2: ONE capture of Max standing on a READY City repair bay, from the play camera, HUD hidden.
        /// The bay's Update is disabled so standing on it does not spend it. Writes <c>MV-1698-after.png</c> into the images
        /// folder. Run via <c>cc-mv1698-capture.bat</c>.</summary>
        private static CapturePreset BuildMv1698RepairBayPad()
        {
            string outDir = @"C:\Dev\MaxVsTheWorlds-Images";

            IEnumerator Prepare(Camera cam)
            {
                for (int i = 0; i < 6; i++) yield return null;
                var hud = FindFirstObjectByType<HudController>();
                if (hud != null) hud.gameObject.SetActive(false);
                if (!DevModeController.TryJumpToArea("a1"))
                    throw new CaptureAbortException("DevModeController.TryJumpToArea(a1) found no map/player to jump");
                float until = Time.time + 3f;
                while (Time.time < until) yield return null;
                var player = GameObject.FindGameObjectWithTag("Player");
                if (player == null) throw new CaptureAbortException("no Player");

                RepairBay bay = null;
                foreach (RepairBay b in FindObjectsByType<RepairBay>(FindObjectsSortMode.None))
                    if (b.Id.Length > 0 && (bay == null || b.transform.position.z < bay.transform.position.z)) bay = b;
                if (bay == null) throw new CaptureAbortException("no repair bay built");

                bay.enabled = false;   // stay READY with Max standing on it
                var cc = player.GetComponent<CharacterController>();
                if (cc != null) cc.enabled = false;
                Vector3 bp = bay.transform.position;
                player.transform.position = new Vector3(bp.x, player.transform.position.y, bp.z);
                if (cc != null) cc.enabled = true;
                until = Time.time + 2f;
                while (Time.time < until) yield return null;
            }

            return new CapturePreset
            {
                Key = "mv1698pad",
                LogTag = "[MV1698Capture]",
                Flag = "-mv1698shot",
                ArmFile = "Temp/mv1698.arm",
                HeadlessMarker = "Temp/mv1698.headless",
                DoneFileName = "_mv1698_done.txt",
                Width = 1600,
                Height = 1000,
                DisableBrain = false,
                OutputDirs = new[] { outDir },
                TimeoutSeconds = 200,
                BeforeSceneLoad = () =>
                {
                    SaveSlotData data = SaveSystem.Load(0);
                    data.WorldIndex = WorldCatalog.IndexOf(WorldIds.City);
                    SaveSystem.Save(0, data);
                    SaveSystem.ActiveSlot = 0;
                },
                Prepare = Prepare,
                Shots = new List<CaptureShot> { new CaptureShot("MV-1698-after", NoSetup) },
            };
        }

        /// <summary>MV-1510 AC3: ONE capture with OVERSHIELD active - gold-plated Max, plated health bar (after a hit taken
        /// first, so the bar is not full) and the booster icon. Writes <c>MV-1510-capture.png</c> into the images folder.
        /// Run via <c>cc-mv1510-capture.bat</c>.</summary>
        private static CapturePreset BuildMv1510Overshield()
        {
            string outDir = @"C:\Dev\MaxVsTheWorlds-Images";

            IEnumerator Prepare(Camera cam)
            {
                for (int i = 0; i < 6; i++) yield return null;
                if (!DevModeController.TryJumpToArea("a1"))
                    throw new CaptureAbortException("DevModeController.TryJumpToArea(a1) found no map/player to jump");
                float until = Time.time + 3f;
                while (Time.time < until) yield return null;
                var player = GameObject.FindGameObjectWithTag("Player");
                var health = player != null ? player.GetComponent<PlayerHealth>() : null;
                if (health == null) throw new CaptureAbortException("no PlayerHealth");
                health.TakeDamage(new DamageInfo(health.Max * 0.35f, player.transform.position, Vector3.forward, Team.Enemy));
                BoosterState.Collect(BoosterKind.Overshield); BoosterState.Use(BoosterKind.Overshield);
                BoosterState.Tick(8f);   // part-way through, so the plating has peeled back from the right
                PickupDirector.EnsureInstalled().PlaceBooster(player.transform.position + new Vector3(3f, 0f, 0.5f));
                var hud = FindFirstObjectByType<HudController>();
                if (hud == null) throw new CaptureAbortException("no HudController in the scene");
                hud.gameObject.SetActive(true);
                int ui = LayerMask.NameToLayer("UI");
                if (ui >= 0) cam.cullingMask |= (1 << ui);
                var hudCanvas = hud.GetComponentInChildren<Canvas>(true);
                if (hudCanvas != null)
                {
                    hudCanvas.renderMode = RenderMode.ScreenSpaceCamera;
                    hudCanvas.worldCamera = cam;
                    hudCanvas.planeDistance = 1f;
                }
                until = Time.time + 0.4f;
                while (Time.time < until) yield return null;
                BoosterState.ReportBlockedHit(player.transform.position + Vector3.up);   // a gold spark burst in frame
                until = Time.time + 0.12f;
                while (Time.time < until) yield return null;
            }

            return new CapturePreset
            {
                Key = "mv1510overshield",
                LogTag = "[MV1510Capture]",
                Flag = "-mv1510shot",
                ArmFile = "Temp/mv1510.arm",
                HeadlessMarker = "Temp/mv1510.headless",
                DoneFileName = "_mv1510_done.txt",
                Width = 1600,
                Height = 1000,
                DisableBrain = false,
                OutputDirs = new[] { outDir },
                TimeoutSeconds = 200,
                BeforeSceneLoad = () =>
                {
                    SaveSlotData data = SaveSystem.Load(0);
                    data.WorldIndex = WorldCatalog.IndexOf(WorldIds.City);
                    SaveSystem.Save(0, data);
                    SaveSystem.ActiveSlot = 0;
                },
                Prepare = Prepare,
                Shots = new List<CaptureShot> { new CaptureShot("MV-1510-capture", NoSetup) },
            };
        }

        /// <summary>MV-1511 AC3: ONE capture just after an EMP PULSE - the shock ring mid-expansion and the robots it has
        /// reached sparking blue. Writes <c>MV-1511-capture.png</c> into the images folder. Run via <c>cc-mv1511-capture.bat</c>.</summary>
        private static CapturePreset BuildMv1511EmpPulse()
        {
            string outDir = @"C:\Dev\MaxVsTheWorlds-Images";
            var robots = new List<GameObject>();

            IEnumerator Prepare(Camera cam)
            {
                for (int i = 0; i < 6; i++) yield return null;
                if (!DevModeController.TryJumpToArea("a1"))
                    throw new CaptureAbortException("DevModeController.TryJumpToArea(a1) found no map/player to jump");
                float until = Time.time + 3f;
                while (Time.time < until) yield return null;
                var player = GameObject.FindGameObjectWithTag("Player");
                if (player == null) throw new CaptureAbortException("no player");
                Vector3 p = player.transform.position;
                Vector3[] offsets = { new Vector3(3f, 0f, 2f), new Vector3(-4f, 0f, 3f), new Vector3(2f, 0f, -6f), new Vector3(-6f, 0f, -3f), new Vector3(9f, 0f, 3f) };
                for (int i = 0; i < offsets.Length; i++)
                    robots.Add(BuildClusterRobot(i % 2 == 0 ? EnemyKind.Rusher : EnemyKind.Bruiser, p + offsets[i]));
                var hud = FindFirstObjectByType<HudController>();
                if (hud != null)
                {
                    hud.gameObject.SetActive(true);
                    int ui = LayerMask.NameToLayer("UI");
                    if (ui >= 0) cam.cullingMask |= (1 << ui);
                    var hudCanvas = hud.GetComponentInChildren<Canvas>(true);
                    if (hudCanvas != null)
                    {
                        hudCanvas.renderMode = RenderMode.ScreenSpaceCamera;
                        hudCanvas.worldCamera = cam;
                        hudCanvas.planeDistance = 1f;
                    }
                }
                for (int i = 0; i < 3; i++) yield return null;
                BoosterState.Collect(BoosterKind.EmpPulse); BoosterState.Use(BoosterKind.EmpPulse);   // BoosterDirector fires the ring
                until = Time.time + 0.32f;                    // ring ~10 m out, the near robots already stunned
                while (Time.time < until) yield return null;
            }

            return new CapturePreset
            {
                Key = "mv1511emp",
                LogTag = "[MV1511Capture]",
                Flag = "-mv1511shot",
                ArmFile = "Temp/mv1511.arm",
                HeadlessMarker = "Temp/mv1511.headless",
                DoneFileName = "_mv1511_done.txt",
                Width = 1600,
                Height = 1000,
                DisableBrain = false,
                OutputDirs = new[] { outDir },
                TimeoutSeconds = 200,
                BeforeSceneLoad = () =>
                {
                    SaveSlotData data = SaveSystem.Load(0);
                    data.WorldIndex = WorldCatalog.IndexOf(WorldIds.City);
                    SaveSystem.Save(0, data);
                    SaveSystem.ActiveSlot = 0;
                },
                Prepare = Prepare,
                Shots = new List<CaptureShot> { new CaptureShot("MV-1511-capture", NoSetup) },
                Cleanup = () => { foreach (var go in robots) if (go != null) Destroy(go); robots.Clear(); },
            };
        }

        /// <summary>MV-1512 AC3: ONE capture with OVERDRIVE active - red booster icon + ring between the top bars and the
        /// heat embers rising off Max. Writes <c>MV-1512-capture.png</c> into the images folder. Run via <c>cc-mv1512-capture.bat</c>.</summary>
        private static CapturePreset BuildMv1512Overdrive()
        {
            string outDir = @"C:\Dev\MaxVsTheWorlds-Images";

            IEnumerator Prepare(Camera cam)
            {
                for (int i = 0; i < 6; i++) yield return null;
                if (!DevModeController.TryJumpToArea("a1"))
                    throw new CaptureAbortException("DevModeController.TryJumpToArea(a1) found no map/player to jump");
                float until = Time.time + 3f;
                while (Time.time < until) yield return null;
                var hud = FindFirstObjectByType<HudController>();
                if (hud != null)
                {
                    hud.gameObject.SetActive(true);
                    int ui = LayerMask.NameToLayer("UI");
                    if (ui >= 0) cam.cullingMask |= (1 << ui);
                    var hudCanvas = hud.GetComponentInChildren<Canvas>(true);
                    if (hudCanvas != null)
                    {
                        hudCanvas.renderMode = RenderMode.ScreenSpaceCamera;
                        hudCanvas.worldCamera = cam;
                        hudCanvas.planeDistance = 1f;
                    }
                }
                for (int i = 0; i < 3; i++) yield return null;
                BoosterState.Collect(BoosterKind.Overdrive); BoosterState.Use(BoosterKind.Overdrive);
                BoosterState.Tick(6f);   // part-way round the ring
                until = Time.time + 0.6f;
                while (Time.time < until) yield return null;
            }

            return new CapturePreset
            {
                Key = "mv1512overdrive",
                LogTag = "[MV1512Capture]",
                Flag = "-mv1512shot",
                ArmFile = "Temp/mv1512.arm",
                HeadlessMarker = "Temp/mv1512.headless",
                DoneFileName = "_mv1512_done.txt",
                Width = 1600,
                Height = 1000,
                DisableBrain = false,
                OutputDirs = new[] { outDir },
                TimeoutSeconds = 200,
                BeforeSceneLoad = () =>
                {
                    SaveSlotData data = SaveSystem.Load(0);
                    data.WorldIndex = WorldCatalog.IndexOf(WorldIds.City);
                    SaveSystem.Save(0, data);
                    SaveSystem.ActiveSlot = 0;
                },
                Prepare = Prepare,
                Shots = new List<CaptureShot> { new CaptureShot("MV-1512-capture", NoSetup) },
            };
        }

        /// <summary>MV-1513 AC3: ONE capture with BOTTOMLESS active - cyan infinity booster icon + ring, the locked-full shimmering weapon gauge and the ring at Max's feet. Writes <c>MV-1513-capture.png</c> into the images folder. Run via <c>cc-mv1513-capture.bat</c>.</summary>
        private static CapturePreset BuildMv1513Bottomless()
        {
            string outDir = @"C:\Dev\MaxVsTheWorlds-Images";

            IEnumerator Prepare(Camera cam)
            {
                for (int i = 0; i < 6; i++) yield return null;
                if (!DevModeController.TryJumpToArea("a1"))
                    throw new CaptureAbortException("DevModeController.TryJumpToArea(a1) found no map/player to jump");
                float until = Time.time + 3f;
                while (Time.time < until) yield return null;
                var hud = FindFirstObjectByType<HudController>();
                if (hud != null)
                {
                    hud.gameObject.SetActive(true);
                    int ui = LayerMask.NameToLayer("UI");
                    if (ui >= 0) cam.cullingMask |= (1 << ui);
                    var hudCanvas = hud.GetComponentInChildren<Canvas>(true);
                    if (hudCanvas != null)
                    {
                        hudCanvas.renderMode = RenderMode.ScreenSpaceCamera;
                        hudCanvas.worldCamera = cam;
                        hudCanvas.planeDistance = 1f;
                    }
                }
                for (int i = 0; i < 3; i++) yield return null;
                BoosterState.Collect(BoosterKind.Bottomless); BoosterState.Use(BoosterKind.Bottomless);
                BoosterState.Tick(6f);   // part-way round the ring
                until = Time.time + 0.6f;
                while (Time.time < until) yield return null;
            }

            return new CapturePreset
            {
                Key = "mv1513bottomless",
                LogTag = "[MV1513Capture]",
                Flag = "-mv1513shot",
                ArmFile = "Temp/mv1513.arm",
                HeadlessMarker = "Temp/mv1513.headless",
                DoneFileName = "_mv1513_done.txt",
                Width = 1600,
                Height = 1000,
                DisableBrain = false,
                OutputDirs = new[] { outDir },
                TimeoutSeconds = 200,
                BeforeSceneLoad = () =>
                {
                    SaveSlotData data = SaveSystem.Load(0);
                    data.WorldIndex = WorldCatalog.IndexOf(WorldIds.City);
                    SaveSystem.Save(0, data);
                    SaveSystem.ActiveSlot = 0;
                },
                Prepare = Prepare,
                Shots = new List<CaptureShot> { new CaptureShot("MV-1513-capture", NoSetup) },
            };
        }

        /// <summary>MV-1524 AC3: ONE capture of the HUD v2 edge icons - HOME/HELP/MAP left column, the larger RIG hex with its halo and red count badge, and the Parts/Cells readouts under it. Writes <c>MV-1524-capture.png</c> into the images folder. Run via <c>cc-mv1524-capture.bat</c>.</summary>
        private static CapturePreset BuildMv1524EdgeIcons()
        {
            string outDir = @"C:\Dev\MaxVsTheWorlds-Images";

            IEnumerator Prepare(Camera cam)
            {
                for (int i = 0; i < 6; i++) yield return null;
                if (!DevModeController.TryJumpToArea("a1"))
                    throw new CaptureAbortException("DevModeController.TryJumpToArea(a1) found no map/player to jump");
                float until = Time.time + 3f;
                while (Time.time < until) yield return null;
                var hud = FindFirstObjectByType<HudController>();
                if (hud != null)
                {
                    hud.gameObject.SetActive(true);
                    int ui = LayerMask.NameToLayer("UI");
                    if (ui >= 0) cam.cullingMask |= (1 << ui);
                    var hudCanvas = hud.GetComponentInChildren<Canvas>(true);
                    if (hudCanvas != null)
                    {
                        hudCanvas.renderMode = RenderMode.ScreenSpaceCamera;
                        hudCanvas.worldCamera = cam;
                        hudCanvas.planeDistance = 1f;
                    }
                }
                MaxWorlds.Pickups.PickupWallet.SetPowerCells(MaxWorlds.Pickups.PickupWallet.Capacity); // makes upgrades affordable: halo + count badge
                for (int i = 0; i < 3; i++) yield return null;
                until = Time.time + 0.8f;
                while (Time.time < until) yield return null;
            }

            return new CapturePreset
            {
                Key = "mv1524edgeicons",
                LogTag = "[MV1524Capture]",
                Flag = "-mv1524shot",
                ArmFile = "Temp/mv1524.arm",
                HeadlessMarker = "Temp/mv1524.headless",
                DoneFileName = "_mv1524_done.txt",
                Width = 1600,
                Height = 900,
                DisableBrain = false,
                OutputDirs = new[] { outDir },
                TimeoutSeconds = 200,
                BeforeSceneLoad = () =>
                {
                    SaveSlotData data = SaveSystem.Load(0);
                    data.WorldIndex = WorldCatalog.IndexOf(WorldIds.City);
                    SaveSystem.Save(0, data);
                    SaveSystem.ActiveSlot = 0;
                },
                Prepare = Prepare,
                Shots = new List<CaptureShot> { new CaptureShot("MV-1524-capture", NoSetup) },
            };
        }

        /// <summary>MV-1667: ONE capture at 2556x1179 (iPhone landscape) of World 4 (Reef) a1 showing the 2x HEALTH / CAPACITY
        /// captions and bars in the top strip. Writes <c>MV-1667-capture.png</c> into the images folder. Run via <c>cc-mv1667-capture.bat</c>.</summary>
        private static CapturePreset BuildMv1667HudBars()
        {
            const string outDir = @"C:\Dev\MaxVsTheWorlds-Images";

            IEnumerator Prepare(Camera cam)
            {
                for (int i = 0; i < 6; i++) yield return null;
                if (!DevModeController.TryJumpToArea("a1"))
                    throw new CaptureAbortException("DevModeController.TryJumpToArea(a1) found no map/player to jump");
                float until = Time.time + 3f;
                while (Time.time < until) yield return null;
                var hud = FindFirstObjectByType<HudController>();
                if (hud != null)
                {
                    hud.gameObject.SetActive(true);
                    int ui = LayerMask.NameToLayer("UI");
                    if (ui >= 0) cam.cullingMask |= (1 << ui);
                    var hudCanvas = hud.GetComponentInChildren<Canvas>(true);
                    if (hudCanvas != null)
                    {
                        hudCanvas.renderMode = RenderMode.ScreenSpaceCamera;
                        hudCanvas.worldCamera = cam;
                        hudCanvas.planeDistance = 1f;
                    }
                }
                for (int i = 0; i < 3; i++) yield return null;
                until = Time.time + 0.8f;
                while (Time.time < until) yield return null;
            }

            return new CapturePreset
            {
                Key = "mv1667hudbars",
                LogTag = "[MV1667Capture]",
                Flag = "-mv1667shot",
                ArmFile = "Temp/mv1667.arm",
                HeadlessMarker = "Temp/mv1667.headless",
                DoneFileName = "_mv1667_done.txt",
                Width = 2556,
                Height = 1179,
                DisableBrain = false,
                OutputDirs = new[] { outDir },
                TimeoutSeconds = 200,
                BeforeSceneLoad = () =>
                {
                    SaveSlotData data = SaveSystem.Load(0);
                    data.WorldIndex = WorldCatalog.IndexOf(WorldIds.Reef);
                    SaveSystem.Save(0, data);
                    SaveSystem.ActiveSlot = 0;
                },
                Prepare = Prepare,
                Shots = new List<CaptureShot> { new CaptureShot("MV-1667-capture", NoSetup) },
            };
        }

        /// <summary>MV-1687: ONE capture of a City pylon in game at the play camera. Writes <c>MV-1687-capture.png</c> into the images
        /// folder. Run via <c>cc-mv1687-capture.bat</c>. Evidence for Lee's judgment only - never tuned from.</summary>
        private static CapturePreset BuildMv1687Pylon()
        {
            const string outDir = @"C:\Dev\MaxVsTheWorlds-Images";

            IEnumerator Prepare(Camera cam)
            {
                for (int i = 0; i < 6; i++) yield return null;
                if (!DevModeController.TryJumpToArea("a1"))
                    throw new CaptureAbortException("DevModeController.TryJumpToArea(a1) found no map/player to jump");
                float until = Time.time + 3f;
                while (Time.time < until) yield return null;
                Pylon target = null;
                foreach (var p in FindObjectsByType<Pylon>(FindObjectsSortMode.None))
                    if (p != null && p.IsAlive && p.Visual != null) { target = p; break; }
                if (target == null) throw new CaptureAbortException("no live Pylon with a visual in the City");
                GameObject playerObj = GameObject.FindGameObjectWithTag("Player");
                if (playerObj == null) throw new CaptureAbortException("no Player");
                var cc = playerObj.GetComponent<CharacterController>();
                bool was = cc != null && cc.enabled;
                if (cc != null) cc.enabled = false;
                playerObj.transform.position = target.transform.position + new Vector3(3.5f, 0f, -1.5f);
                if (cc != null) cc.enabled = was;
                until = Time.time + 3f;
                while (Time.time < until) yield return null;
            }

            return new CapturePreset
            {
                Key = "mv1687pylon",
                LogTag = "[MV1687Capture]",
                Flag = "-mv1687shot",
                ArmFile = "Temp/mv1687.arm",
                HeadlessMarker = "Temp/mv1687.headless",
                DoneFileName = "_mv1687_done.txt",
                Width = 1920,
                Height = 1080,
                DisableBrain = false,
                OutputDirs = new[] { outDir },
                TimeoutSeconds = 200,
                BeforeSceneLoad = () =>
                {
                    SaveSlotData data = SaveSystem.Load(0);
                    data.WorldIndex = WorldCatalog.IndexOf(WorldIds.City);
                    SaveSystem.Save(0, data);
                    SaveSystem.ActiveSlot = 0;
                },
                Prepare = Prepare,
                Shots = new List<CaptureShot> { new CaptureShot("MV-1687-capture", NoSetup) },
            };
        }

        /// <summary>MV-1684: ONE capture per world of one named area, for Lee's sign-off of the proposed pylon positions (evidence, not a gate).
        /// Run via <c>cc-mv1684-capture.bat</c>, which passes <c>-mv1684target &lt;world&gt;:&lt;area&gt;</c> (e.g. backyard:a11); writes
        /// <c>C:\Dev\MaxVsTheWorlds-Images\MV-1684-captures\&lt;file&gt;.png</c>.</summary>
        private static CapturePreset BuildMv1684PylonPlacement()
        {
            const string outDir = @"C:\Dev\MaxVsTheWorlds-Images\MV-1684-captures";
            string world = WorldIds.City, area = "a10", file = "city_a10";
            string[] args = Environment.GetCommandLineArgs();
            for (int i = 0; i < args.Length - 1; i++)
            {
                if (!string.Equals(args[i], "-mv1684target", StringComparison.OrdinalIgnoreCase)) continue;
                string[] parts = args[i + 1].Split(':');
                if (parts.Length != 3) break;
                world = parts[0]; area = parts[1]; file = parts[2];
            }

            IEnumerator Prepare(Camera cam)
            {
                for (int i = 0; i < 6; i++) yield return null;
                if (!DevModeController.TryJumpToArea(area))
                    throw new CaptureAbortException("DevModeController.TryJumpToArea(" + area + ") found no map/player to jump");
                float until = Time.time + 3f;
                while (Time.time < until) yield return null;
            }

            return new CapturePreset
            {
                Key = "mv1684pylonplacement",
                LogTag = "[MV1684Capture]",
                Flag = "-mv1684shot",
                ArmFile = "Temp/mv1684.arm",
                HeadlessMarker = "Temp/mv1684.headless",
                DoneFileName = "_mv1684_done.txt",
                Width = 2556,
                Height = 1179,
                DisableBrain = false,
                OutputDirs = new[] { outDir },
                TimeoutSeconds = 200,
                BeforeSceneLoad = () =>
                {
                    System.IO.Directory.CreateDirectory(outDir);
                    SaveSlotData data = SaveSystem.Load(0);
                    data.WorldIndex = WorldCatalog.IndexOf(world);
                    SaveSystem.Save(0, data);
                    SaveSystem.ActiveSlot = 0;
                },
                Prepare = Prepare,
                Shots = new List<CaptureShot> { new CaptureShot(file, NoSetup) },
            };
        }

        /// <summary>MV-1526 AC3: ONE capture of the bottom-centre booster tray holding boosters (S x2, E x1, O none, inf x3). Writes <c>MV-1526-capture.png</c> into the images folder. Run via <c>cc-mv1526-capture.bat</c>.</summary>
        private static CapturePreset BuildMv1526BoosterTray()
        {
            string outDir = @"C:\Dev\MaxVsTheWorlds-Images";

            IEnumerator Prepare(Camera cam)
            {
                for (int i = 0; i < 6; i++) yield return null;
                if (!DevModeController.TryJumpToArea("a1"))
                    throw new CaptureAbortException("DevModeController.TryJumpToArea(a1) found no map/player to jump");
                float until = Time.time + 3f;
                while (Time.time < until) yield return null;
                var hud = FindFirstObjectByType<HudController>();
                if (hud != null)
                {
                    hud.gameObject.SetActive(true);
                    int ui = LayerMask.NameToLayer("UI");
                    if (ui >= 0) cam.cullingMask |= (1 << ui);
                    var hudCanvas = hud.GetComponentInChildren<Canvas>(true);
                    if (hudCanvas != null)
                    {
                        hudCanvas.renderMode = RenderMode.ScreenSpaceCamera;
                        hudCanvas.worldCamera = cam;
                        hudCanvas.planeDistance = 1f;
                    }
                }
                BoosterState.Collect(BoosterKind.Overshield);
                BoosterState.Collect(BoosterKind.Overshield);
                BoosterState.Collect(BoosterKind.EmpPulse);
                for (int i = 0; i < 3; i++) BoosterState.Collect(BoosterKind.Bottomless);
                for (int i = 0; i < 3; i++) yield return null;
                until = Time.time + 0.8f;
                while (Time.time < until) yield return null;
            }

            return new CapturePreset
            {
                Key = "mv1526boostertray",
                LogTag = "[MV1526Capture]",
                Flag = "-mv1526shot",
                ArmFile = "Temp/mv1526.arm",
                HeadlessMarker = "Temp/mv1526.headless",
                DoneFileName = "_mv1526_done.txt",
                Width = 1600,
                Height = 900,
                DisableBrain = false,
                OutputDirs = new[] { outDir },
                TimeoutSeconds = 200,
                BeforeSceneLoad = () =>
                {
                    SaveSlotData data = SaveSystem.Load(0);
                    data.WorldIndex = WorldCatalog.IndexOf(WorldIds.City);
                    SaveSystem.Save(0, data);
                    SaveSystem.ActiveSlot = 0;
                },
                Prepare = Prepare,
                Shots = new List<CaptureShot> { new CaptureShot("MV-1526-capture", NoSetup) },
            };
        }

        /// <summary>MV-1605: ONE capture of ZERO POINT's WAVE mid-frame (progress 0.5) in Reef area 1 - the molten ring,
        /// its cracks and the canister. Writes <c>MV-1605-wave.png</c>. Run via <c>cc-mv1605-capture.bat</c>.</summary>
        private static CapturePreset BuildMv1605ZeroPointWave()
        {
            const string outDir = @"C:\Dev\MaxVsTheWorlds-Images";

            IEnumerator Shot(Camera cam)
            {
                for (int i = 0; i < 8; i++) yield return null;
                var max = GameObject.FindGameObjectWithTag("Player");
                if (max == null) throw new CaptureAbortException("no Max in the scene");
                var abilities = max.GetComponent<PlayerAbilities>();
                if (abilities == null) throw new CaptureAbortException("Max carries no PlayerAbilities");
                WeaponSystemState.ApplyWeaponCoreMorph(WorldCatalog.IndexOf(WorldIds.Reef));
                RigState.UnlockCategory("ENERGY");
                bool granted = RigState.AcquireCap("e_zp");
                var hud = FindFirstObjectByType<HudController>();
                if (hud != null) hud.gameObject.SetActive(false);
                if (!abilities.TryZeroPoint())
                    throw new CaptureAbortException($"ZERO POINT would not start (AcquireCap={granted}, owned={abilities.ZeroPointOwned}, ready={abilities.ZeroPointReady})");

                int guard = 0;
                while (!(abilities.ZeroPointStepNow == ZeroPointStep.Wave && abilities.ZeroPointStepProgress >= 0.5f) && guard++ < 600)
                    yield return null;
                if (guard >= 600) throw new CaptureAbortException("the WAVE mid-frame was never reached");

                Time.timeScale = 0f;   // hold the mid-wave frame
                var rig = FindFirstObjectByType<FixedAngleCameraRig>();
                float pitch = rig != null ? rig.Pitch : 60f;
                var rot = Quaternion.Euler(pitch, 0f, 0f);
                cam.transform.SetPositionAndRotation(max.transform.position + Vector3.up * 0.5f - rot * Vector3.forward * 13f, rot);
                for (int i = 0; i < 3; i++) yield return null;
            }

            return new CapturePreset
            {
                Key = "mv1605zeropoint",
                LogTag = "[MV1605Capture]",
                Flag = "-mv1605shot",
                ArmFile = "Temp/mv1605.arm",
                HeadlessMarker = "Temp/mv1605.headless",
                DoneFileName = "_mv1605_done.txt",
                Width = 1920,
                Height = 1080,
                DisableBrain = false,
                OutputDirs = new[] { outDir },
                TimeoutSeconds = 150,
                BeforeSceneLoad = () =>
                {
                    SaveSlotData data = SaveSystem.Load(0);
                    data.WorldIndex = WorldCatalog.IndexOf(WorldIds.Reef);
                    SaveSystem.Save(0, data);
                    SaveSystem.ActiveSlot = 0;
                },
                Shots = new List<CaptureShot> { new CaptureShot("MV-1605-wave", Shot) },
                Cleanup = () => { Time.timeScale = 1f; },
            };
        }

        /// <summary>MV-1608: TWO stills of the new Max at the play camera's angle - standing, then mid-stride. Writes
        /// <c>docs/press/MV-1608-standing.png</c> and <c>MV-1608-stride.png</c>. Run via <c>cc-mv1608-capture.bat</c>.</summary>
        private static CapturePreset BuildMv1608MaxModel()
        {
            string outDir = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "docs", "press"));

            void Frame(GameObject max, Camera cam)
            {
                var rig = FindFirstObjectByType<FixedAngleCameraRig>();
                float pitch = rig != null ? rig.Pitch : 60f;
                var rot = Quaternion.Euler(pitch, 0f, 0f);
                cam.transform.SetPositionAndRotation(max.transform.position - rot * Vector3.forward * 7f, rot);
            }

            IEnumerator Standing(Camera cam)
            {
                for (int i = 0; i < 20; i++) yield return null;
                var max = GameObject.FindGameObjectWithTag("Player");
                if (max == null) throw new CaptureAbortException("no Max in the scene");
                var hud = FindFirstObjectByType<HudController>();
                if (hud != null) hud.gameObject.SetActive(false);
                Frame(max, cam);
                for (int i = 0; i < 3; i++) yield return null;
            }

            IEnumerator Stride(Camera cam)
            {
                var max = GameObject.FindGameObjectWithTag("Player");
                var pc = max.GetComponent<PlayerController>();
                var rig = MaxRig.Instance;
                if (pc == null || rig == null) throw new CaptureAbortException("no PlayerController / MaxRig");
                var setter = typeof(PlayerController).GetProperty("MoveInput").GetSetMethod(true);
                // Coroutines resume after Update and before LateUpdate, so this survives PlayerController's own
                // per-frame reset and reaches MaxRig.LateUpdate. Run until the gait is at a clear mid-swing.
                int guard = 0;
                while (guard++ < 600)
                {
                    setter.Invoke(pc, new object[] { new Vector2(0f, 1f) });
                    Frame(max, cam);
                    float phase = Mathf.Repeat(rig.Stride / (Mathf.PI * 2f), 1f);
                    if (guard > 30 && Mathf.Abs(phase - 0.25f) < 0.03f) break;
                    yield return null;
                }
                if (guard >= 600) throw new CaptureAbortException("the mid-stride phase was never reached");
                Time.timeScale = 0f;   // hold the mid-stride frame
                for (int i = 0; i < 3; i++) yield return null;
            }

            return new CapturePreset
            {
                Key = "mv1608maxmodel",
                LogTag = "[MV1608Capture]",
                Flag = "-mv1608shot",
                ArmFile = "Temp/mv1608.arm",
                HeadlessMarker = "Temp/mv1608.headless",
                DoneFileName = "_mv1608_done.txt",
                Width = 1920,
                Height = 1080,
                DisableBrain = true,
                OutputDirs = new[] { outDir },
                TimeoutSeconds = 150,
                Shots = new List<CaptureShot> { new CaptureShot("MV-1608-standing", Standing), new CaptureShot("MV-1608-stride", Stride) },
                Cleanup = () => { Time.timeScale = 1f; },
            };
        }

        /// <summary>MV-1612: FIVE stills of Max holding each world's primary + secondary (Meshy models on the sockets),
        /// close in on the play camera's angle. Writes <c>docs/press/MV-1612-w1.png</c> .. <c>-w5.png</c>. Run via
        /// <c>cc-mv1612-capture.bat</c>.</summary>
        private static CapturePreset BuildMv1612Weapons()
        {
            string outDir = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "docs", "press"));
            var loadouts = new[]
            {
                (WeaponCatalog.PrimaryKind.Rcda, SecondaryKind.WaterBalloon),
                (WeaponCatalog.PrimaryKind.Lppe, SecondaryKind.ShoulderRack),
                (WeaponCatalog.PrimaryKind.Ricochet, SecondaryKind.ShoulderRack),
                (WeaponCatalog.PrimaryKind.Undertow, SecondaryKind.ShoulderRack),
                (WeaponCatalog.PrimaryKind.LightMissile, SecondaryKind.Orbitals),
            };

            IEnumerator Shot(Camera cam, int world)
            {
                var max = GameObject.FindGameObjectWithTag("Player");
                if (max == null) throw new CaptureAbortException("no Max in the scene");
                var hud = FindFirstObjectByType<HudController>();
                if (hud != null) hud.gameObject.SetActive(false);
                WeaponSystemState.ApplyLoadout(world, loadouts[world].Item1, loadouts[world].Item2);
                foreach (string id in RigBoard.AllCategoryIds) RigState.UnlockCategory(id);
                WeaponSystemState.AcquireEquippedSecondaryDefaults();
                for (int i = 0; i < 20; i++) yield return null;
                var rot = Quaternion.Euler(25f, 300f, 0f);   // from his side-rear, low, so the gun in his hand and the rack / back mounts read
                cam.transform.SetPositionAndRotation(max.transform.position + Vector3.up * 0.55f - rot * Vector3.forward * 3.4f, rot);
                for (int i = 0; i < 3; i++) yield return null;
            }

            var shots = new List<CaptureShot>();
            for (int w = 0; w < 5; w++)
            {
                int world = w;
                shots.Add(new CaptureShot("MV-1612-w" + (w + 1), cam => Shot(cam, world)));
            }

            return new CapturePreset
            {
                Key = "mv1612weapons",
                LogTag = "[MV1612Capture]",
                Flag = "-mv1612shot",
                ArmFile = "Temp/mv1612.arm",
                HeadlessMarker = "Temp/mv1612.headless",
                DoneFileName = "_mv1612_done.txt",
                Width = 1920,
                Height = 1080,
                DisableBrain = true,
                OutputDirs = new[] { outDir },
                TimeoutSeconds = 180,
                Shots = shots,
            };
        }

        /// <summary>MV-1613: FIVE stills of THE RIG on PRIMARY, one per world, showing the weapon turntable in the detail
        /// panel's free band (16:9). Writes <c>docs/press/MV-1613-w1.png</c> .. <c>-w5.png</c>. Run via
        /// <c>cc-mv1613-capture.bat</c>.</summary>
        private static CapturePreset BuildMv1613RigTurntable()
        {
            string outDir = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "docs", "press"));
            var loadouts = new[]
            {
                (WeaponCatalog.PrimaryKind.Rcda, SecondaryKind.WaterBalloon),
                (WeaponCatalog.PrimaryKind.Lppe, SecondaryKind.ShoulderRack),
                (WeaponCatalog.PrimaryKind.Ricochet, SecondaryKind.ShoulderRack),
                (WeaponCatalog.PrimaryKind.Undertow, SecondaryKind.ShoulderRack),
                (WeaponCatalog.PrimaryKind.LightMissile, SecondaryKind.Orbitals),
            };

            IEnumerator Shot(Camera cam, int world)
            {
                var hud = FindFirstObjectByType<HudController>();
                if (hud != null) hud.gameObject.SetActive(false);
                var screen = FindFirstObjectByType<WeaponsScreen>();
                if (screen == null) throw new CaptureAbortException("no WeaponsScreen in the scene");
                if (screen.IsOpen) screen.Close();   // the previous world's shot
                screen.Open(); screen.Close();       // first-ever Build() happens here, not mid-shot
                for (int i = 0; i < 3; i++) yield return null;
                WeaponSystemState.ApplyLoadout(world, loadouts[world].Item1, loadouts[world].Item2);
                for (int i = 0; i < 3; i++) yield return null;
                screen.Open();
                screen.ApplyBoardScale(16f / 9f, 1080);   // lay the RIG out for the 1920x1080 target, not the headless player's ambient window
                for (int i = 0; i < 3; i++) yield return null;
                // The RIG's own ScreenSpaceOverlay canvas is invisible to cam.Render(): flip it for the shot (same fix as MV-1245).
                int ui = LayerMask.NameToLayer("UI");
                if (ui >= 0) cam.cullingMask |= (1 << ui);
                Canvas canvas = screen.RootCanvas;
                canvas.renderMode = RenderMode.ScreenSpaceCamera;
                canvas.worldCamera = cam;
                canvas.planeDistance = 1f;
                for (int i = 0; i < 40; i++)   // the stage renders by hand at 30 fps on unscaled time
                {
                    screen.ApplyBoardScale(16f / 9f, 1080);   // any RIG refresh re-reads the ambient aspect; hold the 16:9 layout
                    yield return null;
                }
                var stage = screen.Turntable;
                string diag = "stage=" + (stage != null) + " image=" + (screen.TurntableImage != null && screen.TurntableImage.gameObject.activeInHierarchy);
                if (stage != null)
                {
                    diag += " model=" + (stage.Model != null ? stage.Model.name : "null") + " renders=" + stage.RenderCount + " rt=" + (stage.Texture != null && stage.Texture.IsCreated());
                    if (stage.Texture != null)
                    {
                        var prev = RenderTexture.active;
                        RenderTexture.active = stage.Texture;
                        var probe = new Texture2D(stage.Texture.width, stage.Texture.height, TextureFormat.RGBA32, false);
                        probe.ReadPixels(new Rect(0, 0, stage.Texture.width, stage.Texture.height), 0, 0);
                        RenderTexture.active = prev;
                        int lit = 0; foreach (var px in probe.GetPixels32()) if (px.a > 8) lit++;
                        diag += " litPixels=" + lit + "/" + (stage.Texture.width * stage.Texture.height);
                        Destroy(probe);
                    }
                }
                Debug.Log("[MV1613Capture] world " + (world + 1) + " " + diag);
            }

            var shots = new List<CaptureShot>();
            for (int w = 0; w < 5; w++)
            {
                int world = w;
                shots.Add(new CaptureShot("MV-1613-w" + (w + 1), cam => Shot(cam, world)));
            }

            return new CapturePreset
            {
                Key = "mv1613rig",
                LogTag = "[MV1613Capture]",
                Flag = "-mv1613shot",
                ArmFile = "Temp/mv1613.arm",
                HeadlessMarker = "Temp/mv1613.headless",
                DoneFileName = "_mv1613_done.txt",
                Width = 1920,
                Height = 1080,
                DisableBrain = true,
                OutputDirs = new[] { outDir },
                TimeoutSeconds = 240,
                Shots = shots,
                Cleanup = () => { Time.timeScale = 1f; },
            };
        }

        /// <summary>MV-1561: ONE still of the LPPE pulse at POWER L1 and ONE at the cap with ARC owned (hit burst + ring
        /// + the arc lightning to a second point). Writes <c>MV-1561-L1.png</c> / <c>MV-1561-cap-arc.png</c>. Run via
        /// <c>cc-mv1561-capture.bat</c>.</summary>
        private static CapturePreset BuildMv1561LppeBolt()
        {
            const string outDir = @"C:\Dev\MaxVsTheWorlds-Images";
            SeekerPulse pulse = null;

            IEnumerator Shot(Camera cam, float power)
            {
                for (int i = 0; i < 4; i++) yield return null;
                var max = GameObject.FindGameObjectWithTag("Player");
                Vector3 focus = CaptureDirector.OpenZoneCenter()
                    ?? (max != null ? max.transform.position + max.transform.forward * 6f : Vector3.forward * 6f);
                Vector3 origin = focus + new Vector3(-6f, 0f, 0f);

                pulse = SeekerPulse.Fire(origin, Vector3.right, 18f, 0f, 3f, 9f, 14f, 35f, powerLevelFraction: power);
                int frame = 0;
                while (pulse != null && !pulse.IsSpent && frame < 300 &&
                       Vector3.Distance(pulse.transform.position, origin) < 5f)
                {
                    yield return null;
                    frame++;
                }
                if (pulse == null || pulse.IsSpent) throw new CaptureAbortException("the pulse retired before it could be framed");

                Vector3 mp = pulse.transform.position;
                if (power >= 1f)
                {
                    // Cap + ARC owned: the burst and ring where it lands, and the arc jumping to a second point.
                    Vector3 hit = mp + Vector3.right * 2.2f + Vector3.up * 0.6f;
                    LppeVfx vfx = LppeVfx.GetShared();
                    vfx.Impact(hit, 9f, false, power);
                    vfx.Arc(hit, hit + new Vector3(1.6f, 0f, 1.8f));
                }
                var rot = Quaternion.Euler(60f, 0f, 0f);
                cam.transform.SetPositionAndRotation(mp + Vector3.right * 1.2f - rot * Vector3.forward * 6f, rot);
            }

            return new CapturePreset
            {
                Key = "mv1561lppebolt",
                LogTag = "[MV1561Capture]",
                Flag = "-mv1561shot",
                ArmFile = "Temp/mv1561.arm",
                HeadlessMarker = "Temp/mv1561.headless",
                DoneFileName = "_mv1561_done.txt",
                Width = 1920,
                Height = 1080,
                OutputDirs = new[] { outDir },
                TimeoutSeconds = 120,
                Shots = new List<CaptureShot>
                {
                    new CaptureShot("MV-1561-L1", cam => Shot(cam, 0f)),
                    new CaptureShot("MV-1561-cap-arc", cam => Shot(cam, 1f)),
                },
                Cleanup = () => { if (pulse != null && !pulse.IsSpent) Destroy(pulse.gameObject); },
            };
        }

        /// <summary>MV-1554: ONE capture of the booster tray holding a Bottomless (infinity drawn as a sprite). Writes <c>MV-1554-capture.png</c>. Run via <c>cc-mv1554-capture.bat</c>.</summary>
        private static CapturePreset BuildMv1554BottomlessTray()
        {
            string outDir = @"C:\Dev\MaxVsTheWorlds-Images";

            IEnumerator Prepare(Camera cam)
            {
                for (int i = 0; i < 6; i++) yield return null;
                if (!DevModeController.TryJumpToArea("a1"))
                    throw new CaptureAbortException("DevModeController.TryJumpToArea(a1) found no map/player to jump");
                float until = Time.time + 3f;
                while (Time.time < until) yield return null;
                var hud = FindFirstObjectByType<HudController>();
                if (hud != null)
                {
                    hud.gameObject.SetActive(true);
                    int ui = LayerMask.NameToLayer("UI");
                    if (ui >= 0) cam.cullingMask |= (1 << ui);
                    var hudCanvas = hud.GetComponentInChildren<Canvas>(true);
                    if (hudCanvas != null)
                    {
                        hudCanvas.renderMode = RenderMode.ScreenSpaceCamera;
                        hudCanvas.worldCamera = cam;
                        hudCanvas.planeDistance = 1f;
                    }
                }
                BoosterState.Collect(BoosterKind.Bottomless);
                for (int i = 0; i < 3; i++) yield return null;
                until = Time.time + 0.8f;
                while (Time.time < until) yield return null;
            }

            return new CapturePreset
            {
                Key = "mv1554bottomless",
                LogTag = "[MV1554Capture]",
                Flag = "-mv1554shot",
                ArmFile = "Temp/mv1554.arm",
                HeadlessMarker = "Temp/mv1554.headless",
                DoneFileName = "_mv1554_done.txt",
                Width = 1600,
                Height = 900,
                DisableBrain = false,
                OutputDirs = new[] { outDir },
                TimeoutSeconds = 200,
                BeforeSceneLoad = () =>
                {
                    SaveSlotData data = SaveSystem.Load(0);
                    data.WorldIndex = WorldCatalog.IndexOf(WorldIds.City);
                    SaveSystem.Save(0, data);
                    SaveSystem.ActiveSlot = 0;
                },
                Prepare = Prepare,
                Shots = new List<CaptureShot> { new CaptureShot("MV-1554-capture", NoSetup) },
            };
        }

        /// <summary>MV-1478 AC7: ONE capture of City a1's Parts Cache in each of its four states - SEALED, UNSEALED, a lock
        /// broken, BURST - taken in one run (no capture loop). Run via <c>cc-mv1478-capture.bat</c>; writes
        /// <c>Logs/MV-1478-1-sealed.png</c> ... <c>Logs/MV-1478-4-burst.png</c>. The states are forced through the cache's own
        /// checkpoint-restore and damage entry points, so the shots show the real pod, not a mock.</summary>
        private static CapturePreset BuildMv1478PartsCache()
        {
            PartsCache cache = null;

            IEnumerator Wait(float seconds)
            {
                float until = Time.time + seconds;
                while (Time.time < until) yield return null;
            }

            IEnumerator Prepare(Camera cam)
            {
                for (int i = 0; i < 6; i++) yield return null;
                if (!DevModeController.TryJumpToArea("a1"))
                    throw new CaptureAbortException("DevModeController.TryJumpToArea(\"a1\") found no map/player to jump");
                var hud = FindFirstObjectByType<HudController>();
                if (hud != null) hud.gameObject.SetActive(false);
                foreach (PartsCache c in PartsCache.All) if (c != null && c.Id == "a1_partscache1") cache = c;
                if (cache == null) throw new CaptureAbortException("MV-1478: City a1 has no Parts Cache");

                Vector3 at = cache.transform.position + Vector3.up * 0.8f;
                float pitch = 60f, distance = 8.5f;   // the play camera's own pitch, pulled in so the pod and its label are legible
                var fixedRig = FindFirstObjectByType<FixedAngleCameraRig>();
                if (fixedRig != null) { pitch = fixedRig.Pitch; fixedRig.enabled = false; }
                var rot = Quaternion.Euler(pitch, 0f, 0f);
                cam.transform.SetPositionAndRotation(at - rot * Vector3.forward * distance, rot);
                yield return Wait(0.5f);
                CaptureDirector.WarmUpRender(cam);
                yield return null;
            }

            IEnumerator Sealed(Camera cam) { yield return Wait(0.3f); }

            IEnumerator Unsealed(Camera cam)
            {
                PartsCache.ApplyCheckpointStates(null, new[] { cache.Id });
                yield return Wait(0.5f);
            }

            IEnumerator OneLockBroken(Camera cam)
            {
                cache.TakeDamage(new DamageInfo(cache.MaxHealth * 0.34f, cache.transform.position, Vector3.forward, Team.Player));
                yield return Wait(0.6f);
            }

            IEnumerator Burst(Camera cam)
            {
                cache.TakeDamage(new DamageInfo(cache.MaxHealth, cache.transform.position, Vector3.forward, Team.Player));
                yield return Wait(0.2f);
            }

            return new CapturePreset
            {
                Key = "mv1478partscache",
                LogTag = "[MV1478Capture]",
                Flag = "-mv1478shot",
                ArmFile = "Temp/mv1478.arm",
                HeadlessMarker = "Temp/mv1478.headless",
                DoneFileName = "_mv1478_done.txt",
                Width = 1600,
                Height = 1000,
                DisableBrain = true,
                QualityLevelName = "Mobile",
                OutputDirs = new[] { "Logs" },
                TimeoutSeconds = 120,
                BeforeSceneLoad = () =>
                {
                    SaveSlotData data = SaveSystem.Load(0);
                    data.WorldIndex = WorldCatalog.IndexOf(WorldIds.City);
                    SaveSystem.Save(0, data);
                    SaveSystem.ActiveSlot = 0;
                },
                Prepare = Prepare,
                Shots = new List<CaptureShot>
                {
                    new CaptureShot("MV-1478-1-sealed", Sealed),
                    new CaptureShot("MV-1478-2-unsealed", Unsealed),
                    new CaptureShot("MV-1478-3-locks", OneLockBroken),
                    new CaptureShot("MV-1478-4-burst", Burst),
                },
            };
        }

        /// <summary>MV-1448 AC2: ONE capture of a lit and a dim Rocket Crate side by side at the play camera.
        /// Run via <c>cc-mv1448-capture.bat</c>; writes <c>Logs/MV-1448-rocket-crate.png</c>.</summary>
        private static CapturePreset BuildMv1448RocketCrate()
        {
            string found = "no crates placed";

            IEnumerator Prepare(Camera cam)
            {
                for (int i = 0; i < 6; i++) yield return null;
                if (!DevModeController.TryJumpToArea("a6"))
                    throw new CaptureAbortException("DevModeController.TryJumpToArea(\"a6\") found no map/player to jump");
                var hud = FindFirstObjectByType<HudController>();
                if (hud != null) hud.gameObject.SetActive(false);
                var player = FindFirstObjectByType<PlayerController>();
                if (player == null) throw new CaptureAbortException("MV-1448: no player after jumping to City a6");

                PickupDirector director = PickupDirector.EnsureInstalled();
                Vector3 pp = player.transform.position;
                PickupWallet.SetPowerCellSecondary(5);   // lit: 5 <= 30 - 10
                Pickup lit = director.PlaceRocketCrate(pp + new Vector3(-1.0f, 0f, -2.6f), "mv1448_capture_lit");
                Pickup dim = director.PlaceRocketCrate(pp + new Vector3(1.0f, 0f, -2.6f), "mv1448_capture_dim");
                if (lit == null || dim == null) throw new CaptureAbortException("MV-1448: crates not placed");
                director.enabled = false;   // stop its per-frame re-light so the dim one stays dim
                dim.SetCrateLit(false);
                float until = Time.time + 0.5f;
                while (Time.time < until) yield return null;

                found = $"lit crate lit={lit.IsCrateLit} dim crate lit={dim.IsCrateLit}, Max at {pp}";
                Vector3 mid = (lit.transform.position + dim.transform.position) * 0.5f;
                Time.timeScale = 0f;
                float pitch = 60f, distance = 4.5f;   // the play camera's own pitch, pulled in so the pair is legible
                var fixedRig = FindFirstObjectByType<FixedAngleCameraRig>();
                if (fixedRig != null) { pitch = fixedRig.Pitch; fixedRig.enabled = false; }
                var rot = Quaternion.Euler(pitch, 0f, 0f);
                cam.transform.SetPositionAndRotation(mid - rot * Vector3.forward * distance, rot);
                yield return null;
                CaptureDirector.WarmUpRender(cam);
                yield return null;
            }

            return new CapturePreset
            {
                Key = "mv1448rocketcrate",
                LogTag = "[MV1448Capture]",
                Flag = "-mv1448shot",
                ArmFile = "Temp/mv1448.arm",
                HeadlessMarker = "Temp/mv1448.headless",
                DoneFileName = "_mv1448_done.txt",
                Width = 1600,
                Height = 1000,
                DisableBrain = false,
                QualityLevelName = "Mobile",
                OutputDirs = new[] { "Logs" },
                TimeoutSeconds = 120,
                BeforeSceneLoad = () =>
                {
                    SaveSlotData data = SaveSystem.Load(0);
                    data.WorldIndex = WorldCatalog.IndexOf(WorldIds.City);
                    SaveSystem.Save(0, data);
                    SaveSystem.ActiveSlot = 0;
                },
                Prepare = Prepare,
                Shots = new List<CaptureShot> { new CaptureShot("MV-1448-rocket-crate", NoSetup) },
                ExtraReport = () => found + "\n",
            };
        }

        private static IEnumerator WaitFrames(int n) { for (int i = 0; i < n; i++) yield return null; }

        // ---- IntroHandoffFrame (MV-719 AC6) ---------------------------------------------------

        /// <summary>The single reference frame the opening cinematic's cross-fade hands off onto — Max
        /// at <see cref="MapData"/>'s <see cref="EntityKind.PlayerSpawn"/>, framed by
        /// <see cref="FixedAngleCameraRig"/>'s resting pitch and distance, HUD hidden. Lee's decision
        /// (2026-09-07): the pre-rendered opening film is authored to END on this frame, using the video
        /// model's start/end-frame control, so this is the reference the film gets made to land on — not
        /// a conformance shot, and deliberately NOT wired into cc-verify/cc-screens (MV-719 AC6). Written
        /// beside the other press shots in docs/press/, not the MaxVsTheWorlds-Images folder every other
        /// preset here uses.</summary>
        private static CapturePreset BuildIntroHandoffFrame()
        {
            string outDir = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "docs", "press"));

            Vector3 spawnPos = default;
            Vector3 camPos = default;
            Quaternion camRot = default;

            IEnumerator Prepare(Camera cam)
            {
                for (int i = 0; i < 4; i++) yield return null;   // let the self-installing systems dress the world

                var rig = FindFirstObjectByType<FixedAngleCameraRig>();
                if (rig == null) throw new CaptureAbortException("no FixedAngleCameraRig in the scene");

                MapData map = MapLibrary.Load(MapLibrary.BackyardSlice);
                MapEntity spawn = map?.First(EntityKind.PlayerSpawn);
                if (spawn == null) throw new CaptureAbortException("the shipped map has no PlayerSpawn");
                spawnPos = spawn.GroundedCenter;

                var max = GameObject.FindGameObjectWithTag("Player");
                if (max == null) throw new CaptureAbortException("no Player-tagged Max in the scene");

                // Same collider-disable/teleport/re-enable shape MapRuntime.Adopt uses to place Max at
                // the map's start — a live CharacterController would otherwise fight a direct position set.
                var cc = max.GetComponent<CharacterController>();
                bool was = cc != null && cc.enabled;
                if (cc != null) cc.enabled = false;
                Vector3 at = max.transform.position;
                max.transform.position = new Vector3(spawnPos.x, at.y, spawnPos.z);
                if (cc != null) cc.enabled = was;
                Physics.SyncTransforms();

                rig.RestingPose(spawnPos, out camPos, out camRot);
                cam.transform.SetPositionAndRotation(camPos, camRot);

                var hud = FindFirstObjectByType<HudController>();
                if (hud != null) hud.gameObject.SetActive(false);

                // A clean reference pose has no business showing transient VFX anyway, and disabling
                // every particle renderer sidesteps a real access-violation crash this shot hit inside
                // URP's billboard batcher (GfxDevice::DrawSharedGeometryJobs) under -nographics —
                // headless has no GPU context for the ambient/idle particle systems the world builds.
                foreach (var pr in FindObjectsByType<ParticleSystemRenderer>(FindObjectsSortMode.None))
                    pr.enabled = false;

                // MV-1209: see WarmUpRender's own doc.
                CaptureDirector.WarmUpRender(cam);
                for (int i = 0; i < 3; i++) yield return null;
            }

            return new CapturePreset
            {
                Key = "introhandoffframe",
                LogTag = "[IntroHandoffFrame]",
                Flag = "-introHandoffFrame",
                ArmFile = "Temp/introhandoffframe.arm",
                HeadlessMarker = "Temp/introhandoffframe.headless",
                DoneFileName = "_intro_handoff_frame_done.txt",
                Width = 2560,
                Height = 1440,
                SuperSample = 1,   // a still reference frame, not a hero shot — no need to 2x-blit for AA
                OutputDirs = new[] { outDir },
                BeforeSceneLoad = () =>
                {
                    // Same clean-profile guard MV616SentinelBeam/MV674TeleportCrackle/MV693Replicator/
                    // MV699Sludgequeen's own presets use: on a fresh profile (no slot picked yet)
                    // HomeScreen's pick-a-slot modal freezes Time.timeScale at 0 and blocks this capture.
                    SaveSystem.ActiveSlot = 0;
                },
                Prepare = Prepare,
                Shots = new List<CaptureShot> { new CaptureShot("intro_handoff_frame", NoSetup) },
                ExtraReport = () =>
                    $"spawn_world_pos={spawnPos:F3}\ncamera_pos={camPos:F3}\ncamera_rot_euler={camRot.eulerAngles:F3}\n",
            };
        }

        // ---- MV738SludgeCheck (MV-738 AC3) ----------------------------------------------------

        /// <summary>Boots straight into World 2's real shipped config — same <c>WorldIndex</c>
        /// <see cref="MaxWorlds.UI.HomeScreen.StartSlotWorld2"/> seeds, just landed before the FIRST
        /// scene load instead of a second one, since a capture preset only gets one boot to shoot
        /// from — and frames whichever sludge tile <see cref="MaxWorlds.Arena.BackyardPath"/>'s own
        /// <c>MapRuntime.Build</c> actually produced, so the shot proves the real end-to-end boot
        /// path (not an isolated material call) renders acid-green rather than MV-738's magenta.</summary>
        private static CapturePreset BuildMv738SludgeCheck()
        {
            const string outDir = @"C:\Dev\MaxVsTheWorlds-Images\_screens";

            IEnumerator Prepare(Camera cam)
            {
                for (int i = 0; i < 6; i++) yield return null;   // let BackyardPath.Awake + WorldMaterials finish

                var sludge = FindFirstObjectByType<SludgeFlow>();
                if (sludge == null) throw new CaptureAbortException("World 2 built no sludge tile to shoot");

                var rig = FindFirstObjectByType<FixedAngleCameraRig>();
                float pitch = rig != null ? rig.Pitch : 60f;
                float distance = rig != null ? rig.Distance : 20f;

                Vector3 focus = sludge.transform.position + Vector3.up * 0.5f;
                var rot = Quaternion.Euler(pitch, 0f, 0f);
                cam.transform.SetPositionAndRotation(focus - rot * Vector3.forward * distance, rot);

                // MV-1209: see WarmUpRender's own doc.
                CaptureDirector.WarmUpRender(cam);
                for (int i = 0; i < 3; i++) yield return null;
            }

            return new CapturePreset
            {
                Key = "mv738sludge",
                LogTag = "[MV738Capture]",
                Flag = "-mv738shot",
                ArmFile = "Temp/mv738.arm",
                HeadlessMarker = "Temp/mv738.headless",
                DoneFileName = "_mv738_done.txt",
                Width = 1600,
                Height = 1000,
                OutputDirs = new[] { outDir },
                TimeoutSeconds = 90,
                BeforeSceneLoad = () =>
                {
                    // The same WorldIndex HomeScreen's WORLD 2 dev button seeds via StartSlotWorld —
                    // just seeded before the first scene load rather than triggering a second one.
                    SaveSlotData data = SaveSystem.Load(0);
                    data.WorldIndex = WorldCatalog.IndexOf(WorldIds.Stormdrain);
                    SaveSystem.Save(0, data);
                    SaveSystem.ActiveSlot = 0;
                },
                Prepare = Prepare,
                Shots = new List<CaptureShot> { new CaptureShot("MV-738-sludge", NoSetup) },
            };
        }

        // ---- MV769SludgeTreatment (MV-769) ----------------------------------------------------

        /// <summary>MV-769's own AC: "one capture of a puddle and a sludge lane" — two shots off one
        /// boot into World 2 (same <see cref="BuildMv738SludgeCheck"/> seeding). Shot 1 frames an
        /// authored sludge lane close enough that the flow scroll and the new bubble emitters actually
        /// read; shot 2 spawns a Sludge Drone's own <see cref="SludgePuddle"/> nearby and frames that —
        /// proof of the irregular fan outline and the unlit glow, not a description of one.</summary>
        private static CapturePreset BuildMv769SludgeTreatment()
        {
            const string outDir = @"C:\Dev\MaxVsTheWorlds-Images\_screens";

            Transform laneTransform = null;
            SludgePuddle puddle = null;

            IEnumerator Prepare(Camera cam)
            {
                for (int i = 0; i < 6; i++) yield return null;   // let BackyardPath.Awake + WorldMaterials finish

                var sludge = FindFirstObjectByType<SludgeFlow>();
                if (sludge == null) throw new CaptureAbortException("World 2 built no sludge tile to shoot");
                laneTransform = sludge.transform;
            }

            // Bubbles rise for RiseFraction (0.7) of their 1.8 s loop, so ~75 real-time frames at the
            // project's capped 60 fps (Bootstrap.cs) lands a shot mid-to-near-peak rise instead of the
            // very bottom of the cycle — waiting only 3 frames (this preset's first pass) never let a
            // single bubble clear the surface before the shot fired.
            const int bubbleSettleFrames = 75;

            IEnumerator SetupLane(Camera cam)
            {
                var rig = FindFirstObjectByType<FixedAngleCameraRig>();
                float pitch = rig != null ? rig.Pitch : 60f;
                // Same distance MV738SludgeCheck already proved frames a lane tile cleanly — this
                // preset's first pass shrank it to 6 m, which put the camera almost inside the (large)
                // tile and filled the whole frame with a single flat green wall.
                float distance = rig != null ? rig.Distance : 20f;

                Vector3 focus = laneTransform.position + Vector3.up * 0.3f;
                var rot = Quaternion.Euler(pitch, 0f, 0f);
                cam.transform.SetPositionAndRotation(focus - rot * Vector3.forward * distance, rot);

                for (int i = 0; i < bubbleSettleFrames; i++) yield return null;

                // MV-1209: see WarmUpRender's own doc.
                CaptureDirector.WarmUpRender(cam);
                for (int i = 0; i < 3; i++) yield return null;
            }

            IEnumerator SetupPuddle(Camera cam)
            {
                // Neither an offset from the lane tile NOR OpenZoneCenter() is safe: the former put the
                // camera inside Stormdrain wall/pipe dressing, and the latter turned out to sit ON TOP
                // of an authored sludge tile itself here — the puddle's own fan blobs (y=0.01/0.02) sit
                // BELOW that tile's top surface (y=0.05) and rendered fully hidden underneath it. Max's
                // own spawn point is guaranteed to be plain floor (same idiom BuildHealthBarCluster/
                // BuildMissileTrail already use for a safe prop-spawn focus).
                var max = GameObject.FindGameObjectWithTag("Player");
                Vector3 spawnAt = max != null
                    ? max.transform.position + max.transform.forward * 10f
                    : laneTransform.position + new Vector3(10f, 0f, 10f);
                // 3rd fix: this preset's previous pass put the puddle only 3 m ahead of Max, so his own
                // floating "MAX" WorldHealthBar (always-show, billboarded) filled almost the whole
                // frame — same reason BuildMv674TeleportCrackle hides HudController for its own shot.
                // Hiding Max entirely (10 m away now anyway) is the cleanest way to guarantee this is a
                // clean shot of the puddle, nothing else.
                if (max != null) max.SetActive(false);
                puddle = SludgePuddle.Spawn(spawnAt, radius: 2f, duration: 30f, seed: 11);

                for (int i = 0; i < bubbleSettleFrames; i++) yield return null;

                var rig = FindFirstObjectByType<FixedAngleCameraRig>();
                float pitch = rig != null ? rig.Pitch : 60f;
                const float distance = 5f;

                Vector3 focus = spawnAt + Vector3.up * 0.3f;
                var rot = Quaternion.Euler(pitch, 0f, 0f);
                cam.transform.SetPositionAndRotation(focus - rot * Vector3.forward * distance, rot);

                // MV-1209: see WarmUpRender's own doc.
                CaptureDirector.WarmUpRender(cam);
                for (int i = 0; i < 3; i++) yield return null;
            }

            return new CapturePreset
            {
                Key = "mv769sludge",
                LogTag = "[MV769Capture]",
                Flag = "-mv769shot",
                ArmFile = "Temp/mv769.arm",
                HeadlessMarker = "Temp/mv769.headless",
                DoneFileName = "_mv769_done.txt",
                Width = 1600,
                Height = 1000,
                OutputDirs = new[] { outDir },
                TimeoutSeconds = 90,
                BeforeSceneLoad = () =>
                {
                    // Same WorldIndex seeding as BuildMv742StormdrainCheck/BuildMv738SludgeCheck.
                    SaveSlotData data = SaveSystem.Load(0);
                    data.WorldIndex = WorldCatalog.IndexOf(WorldIds.Stormdrain);
                    SaveSystem.Save(0, data);
                    SaveSystem.ActiveSlot = 0;
                },
                Prepare = Prepare,
                Shots = new List<CaptureShot>
                {
                    new CaptureShot("MV-769-sludge-lane", SetupLane),
                    new CaptureShot("MV-769-sludge-puddle", SetupPuddle),
                },
                Cleanup = () => { if (puddle != null) Destroy(puddle.gameObject); },
            };
        }

        // ---- MV742StormdrainCheck (MV-742 AC3) ------------------------------------------------

        /// <summary>Boots straight into World 2's real shipped config, same seeding as
        /// <see cref="BuildMv738SludgeCheck"/>, and shoots wherever the fixed-angle rig frames Max's
        /// own spawn naturally — no custom camera placement — so the shot proves what a player's first
        /// frame of World 2 actually looks like: floor, wall and cover together, wearing the Stormdrain
        /// palette rather than World 1's Backyard one (MV-742).</summary>
        private static CapturePreset BuildMv742StormdrainCheck()
        {
            const string outDir = @"C:\Dev\MaxVsTheWorlds-Images\_screens";

            IEnumerator Prepare(Camera cam)
            {
                for (int i = 0; i < 6; i++) yield return null;   // let BackyardPath.Awake + WorldMaterials finish

                // CaptureDirector.Run disables the CinemachineBrain (DisableBrain defaults true) before
                // every shot, so the camera never follows Max on its own here — frame him explicitly,
                // same fixed top-down angle the rig itself uses, just aimed by hand (same idiom
                // BuildMv738SludgeCheck uses for the sludge tile).
                var player = FindFirstObjectByType<PlayerController>();
                if (player == null) throw new CaptureAbortException("World 2 built no PlayerController to shoot");

                var rig = FindFirstObjectByType<FixedAngleCameraRig>();
                float pitch = rig != null ? rig.Pitch : 60f;
                float distance = rig != null ? rig.Distance : 20f;

                Vector3 focus = player.transform.position + Vector3.up * 1f;
                var rot = Quaternion.Euler(pitch, 0f, 0f);
                cam.transform.SetPositionAndRotation(focus - rot * Vector3.forward * distance, rot);
                for (int i = 0; i < 3; i++) yield return null;
            }

            return new CapturePreset
            {
                Key = "mv742stormdrain",
                LogTag = "[MV742Capture]",
                Flag = "-mv742shot",
                ArmFile = "Temp/mv742.arm",
                HeadlessMarker = "Temp/mv742.headless",
                DoneFileName = "_mv742_done.txt",
                Width = 1600,
                Height = 1000,
                OutputDirs = new[] { outDir },
                TimeoutSeconds = 90,
                BeforeSceneLoad = () =>
                {
                    // The same WorldIndex HomeScreen's WORLD 2 dev button seeds via StartSlotWorld —
                    // just seeded before the first scene load rather than triggering a second one.
                    SaveSlotData data = SaveSystem.Load(0);
                    data.WorldIndex = WorldCatalog.IndexOf(WorldIds.Stormdrain);
                    SaveSystem.Save(0, data);
                    SaveSystem.ActiveSlot = 0;
                },
                Prepare = Prepare,
                Shots = new List<CaptureShot> { new CaptureShot("MV-742-stormdrain", NoSetup) },
            };
        }

        // ---- Mv1112GroundFillCheck (MV-1112 AC2) ----------------------------------------------

        /// <summary>MV-1112's own AC2 capture: standing in World 2's entry stub (the "start room"),
        /// looking toward its west wall -- exactly where Lee's own phone screenshot showed the
        /// clear-colour void this ticket replaces with <see cref="MaxWorlds.Arena.World2GroundFill"/>'s
        /// solid ground. Same real-build idiom as <see cref="BuildMv1094EdgeWallCheck"/>: boots the
        /// real World 2 config through <c>BackyardPath.Awake</c>, teleports Max there rather than
        /// walking him (same collider-disable/teleport/re-enable shape), the fixed rig's own committed
        /// pose. The stub's own authored rect (world2_config.json: origin (2,107), size 6x6) puts its
        /// centre at x=5, z=110 and its west wall at x=2 -- framed 2 m clear of that wall, close enough
        /// to keep the former void (now ground fill) in frame on the left of screen, matching Lee's own
        /// evidence shot's framing. ONE capture only, per the ticket's own "do not iterate" instruction.</summary>
        private static CapturePreset BuildMv1112GroundFillCheck()
        {
            const string outDir = @"C:\Dev\MaxVsTheWorlds-Images\_screens";
            static Vector3 StubNearWest(float y) => new Vector3(4f, y, 110f);

            IEnumerator Prepare(Camera cam)
            {
                for (int i = 0; i < 6; i++) yield return null;   // let BackyardPath.Awake + StormdrainDressing/World2GroundFill finish

                var rig = FindFirstObjectByType<FixedAngleCameraRig>();
                if (rig == null) throw new CaptureAbortException("no FixedAngleCameraRig in the scene");

                var max = GameObject.FindGameObjectWithTag("Player");
                if (max == null) throw new CaptureAbortException("World 2 built no Player-tagged Max to shoot");

                var cc = max.GetComponent<CharacterController>();
                bool was = cc != null && cc.enabled;
                if (cc != null) cc.enabled = false;
                Vector3 target = StubNearWest(max.transform.position.y);
                max.transform.position = target;
                if (cc != null) cc.enabled = was;
                Physics.SyncTransforms();

                float until = Time.unscaledTime + 1.5f;
                while (Time.unscaledTime < until) yield return null;

                rig.RestingPose(target, out Vector3 camPos, out Quaternion camRot);
                cam.transform.SetPositionAndRotation(camPos, camRot);

                var hud = FindFirstObjectByType<HudController>();
                if (hud != null) hud.gameObject.SetActive(false);

                for (int i = 0; i < 3; i++) yield return null;
            }

            return new CapturePreset
            {
                Key = "mv1112groundfill",
                LogTag = "[MV1112Capture]",
                Flag = "-mv1112shot",
                ArmFile = "Temp/mv1112.arm",
                HeadlessMarker = "Temp/mv1112.headless",
                DoneFileName = "_mv1112_done.txt",
                Width = 1600,
                Height = 1000,
                OutputDirs = new[] { outDir },
                TimeoutSeconds = 90,
                BeforeSceneLoad = () =>
                {
                    // World 2 is index 1 -- same WorldIndex seeding idiom as BuildMv742StormdrainCheck.
                    SaveSlotData data = SaveSystem.Load(0);
                    data.WorldIndex = WorldCatalog.IndexOf(WorldIds.Stormdrain);
                    SaveSystem.Save(0, data);
                    SaveSystem.ActiveSlot = 0;
                },
                Prepare = Prepare,
                Shots = new List<CaptureShot> { new CaptureShot("MV-1112-stub-west", NoSetup) },
            };
        }

        // ---- MV1113SentinelArrival (MV-1113 AC2) ----------------------------------------------

        /// <summary>Deploys one Sentinel directly through <see cref="Sentinel.Init"/>/<see cref="Sentinel.BeginArrival"/>
        /// (same "construct the real component, not a screenshot of prose" idiom <see cref="BuildMv616SentinelBeam"/>
        /// uses) and captures it exactly <c>CaptureAtSeconds</c> into its 3.0s teleport-style arrival —
        /// real <see cref="Sentinel.Update"/>/<see cref="Sentinel.TickSentinel"/> ticking, not a scripted
        /// pose, waited out on <see cref="Time.unscaledTime"/> (MV-1032: survives a frozen
        /// <see cref="Time.timeScale"/>). ONE capture only, per the ticket's own "do not iterate"
        /// instruction; Lee judges the look on staging.</summary>
        private static CapturePreset BuildMv1113SentinelArrival()
        {
            const float pitch = 60f;
            const float distance = 6f;
            const float captureAtSeconds = 1.5f;

            string outDir = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "docs", "press", "sentinel-arrival"));
            const string mirrorPath = @"C:\Dev\MaxVsTheWorlds-Images\MV-1113-sentinel-arrival.png";

            GameObject sentinelGo = null;

            IEnumerator Setup(Camera cam)
            {
                for (int i = 0; i < 4; i++) yield return null;   // let the self-installing systems dress the world first

                Vector3 focus = CaptureDirector.OpenZoneCenter() ?? Vector3.zero;

                sentinelGo = new GameObject("MV1113CaptureSentinel");
                var sentinel = sentinelGo.AddComponent<Sentinel>();
                sentinel.Init(focus, maxHp: 60f, range: 8f, fireInterval: 0.5f,
                    moveSpeed: 0f, standoffDistance: 2.5f, followTarget: null);
                sentinel.BeginArrival();

                var rot = Quaternion.Euler(pitch, 0f, 0f);
                Vector3 camFocus = focus; camFocus.y = 1f;
                cam.transform.SetPositionAndRotation(camFocus - rot * Vector3.forward * distance, rot);

                float startedAt = Time.unscaledTime;
                while (Time.unscaledTime - startedAt < captureAtSeconds) yield return null;
            }

            return new CapturePreset
            {
                Key = "mv1113sentinelarrival",
                LogTag = "[MV1113Capture]",
                Flag = "-mv1113shot",
                ArmFile = "Temp/mv1113.arm",
                HeadlessMarker = "Temp/mv1113.headless",
                DoneFileName = "_mv1113_done.txt",
                Width = 1600,
                Height = 1000,
                OutputDirs = new[] { outDir },
                TimeoutSeconds = 90,
                BeforeSceneLoad = () =>
                {
                    // Same clean-profile guard BuildMv616SentinelBeam's own preset uses: on a fresh
                    // profile (no slot picked yet) HomeScreen's pick-a-slot modal freezes
                    // Time.timeScale at 0, starving every ParticleSystem of simulation.
                    SaveSystem.ActiveSlot = 0;
                },
                Shots = new List<CaptureShot> { new CaptureShot("MV-1113-sentinel-arrival", Setup, new[] { mirrorPath }) },
                Cleanup = () => { if (sentinelGo != null) Destroy(sentinelGo); },
            };
        }

        // ---- MV1196RicochetLook (MV-1196 AC2) --------------------------------------------------

        /// <summary>Four static discs (Marks I-IV, left to right) then Max's own RICOCHET launcher
        /// framed at Rate 1, 3 and 5 — one armed run, four shots, no tuning loop (AC2's own words). The
        /// discs are spawned at zero speed/turn-rate purely so they hold still for the shot; the
        /// launcher shots drive the REAL path (the City's own Weapon Core morph, then
        /// <c>WeaponSystemState.RaiseLevelById("p_rof")</c>, which fires <c>Changed</c> and lets
        /// <see cref="MaxRig"/>'s own subscription re-fit the rig) so what's captured is the resolved
        /// rig, not a hand-built stand-in.</summary>
        private static CapturePreset BuildMv1196RicochetLook()
        {
            const float discPitch = 55f;
            const float discDistance = 3.5f;
            // The launcher sits low (world y ~= 0.75-1.06m -- see MaxRig.GunHipPos/GunAimPos's own
            // doc), close to the CharacterController's own capsule-centre height, not up at the
            // Shoulder Rack's ~1.28m -- BuildMv702LppeShoulderRack's own "+1m, pitch 60, distance 4"
            // recipe frames the WRONG height for this gadget (MV-1196 iteration 2: his hair/head
            // swallowed the shot). Framing on the capsule centre directly, a little closer, keeps the
            // hip/glove area the launcher actually rides on in frame instead.
            const float launcherPitch = 40f;
            const float launcherDistance = 1.8f;
            const string outDir = @"C:\Dev\MaxVsTheWorlds-Images";

            GameObject maxGo = null;

            IEnumerator Prepare(Camera cam)
            {
                for (int i = 0; i < 4; i++) yield return null;   // let HomeScreen's own captureBypass StartSlot (frame 1) finish first

                // MV-1196 iteration 4: HomeScreen.Start()'s own captureBypass path (MV-1032, "a capture
                // never resumes a live run") unconditionally calls StartSlot(0, ...) the instant
                // CaptureDirector.Armed() is true -- which it already is for this whole run -- and that
                // calls WeaponSystemState.Reset(). Staging the City's own Weapon Core morph in
                // BeforeSceneLoad (as BuildMv702LppeShoulderRack's own preset does) is therefore silently
                // wiped a frame later by HomeScreen itself; applying it HERE, after that wipe has
                // already happened, is what actually sticks.
                WeaponSystemState.Reset();
                PendingMorphingModule.Reset();
                PendingMorphingModule.SetWeaponCore();
                WeaponSystemState.OpenWeaponCoreMorphIfPending(worldIndex: WorldCatalog.IndexOf(WorldIds.City));

                maxGo = GameObject.FindGameObjectWithTag("Player");
                if (maxGo == null) throw new CaptureAbortException("no Player-tagged Max in the scene");

                var hud = FindFirstObjectByType<HudController>();
                if (hud != null) hud.gameObject.SetActive(false);

                for (int i = 0; i < 3; i++) yield return null;   // let MaxRig's own Awake read the morphed state

                // MV-1196 iteration 5: facing the camera dead-on (Vector3.back) put the camera looking
                // straight down the launcher's own barrel axis -- its parallel rails only ever differ
                // by a lateral Y offset along THAT axis, so from dead-on they all overlap into one
                // blob regardless of how many are actually active (iteration 4's images). Facing him
                // SIDEWAYS instead (same idiom BuildMv555WaterGroundTrail/BuildMv617WaterReach use to
                // force a direction via reflection) turns the barrel perpendicular to the lens, so the
                // rails fan out in profile instead of stacking.
                var facingField = typeof(PlayerController).GetField("_facing", BindingFlags.NonPublic | BindingFlags.Instance);
                var player = maxGo.GetComponent<PlayerController>();
                Vector3 targetFacing = Vector3.right;
                if (player != null && facingField != null) facingField.SetValue(player, targetFacing);
                int turnFrame = 0;
                while (turnFrame < 90 && Vector3.Angle(maxGo.transform.forward, targetFacing) > 1f)
                {
                    yield return null;
                    turnFrame++;
                }
            }

            IEnumerator DiscsSetup(Camera cam)
            {
                Vector3 focus = CaptureDirector.OpenZoneCenter() ?? (maxGo.transform.position + maxGo.transform.forward * 4f);
                focus.y = 1f;

                // MV-1451 AC2: ONE shot at the play camera -- a POWER 8 disc that has flown 8 m (so its
                // lightning trail has a path to follow) beside four frozen robots 3 m apart; the chain
                // lightning runs from the first robot across the next three (visual only).
                var robots = new List<RobotEnemy>();
                Vector3[] offsets =
                {
                    new Vector3(1.5f, 0f, 1.2f), new Vector3(4.5f, 0f, 2.2f),
                    new Vector3(7.5f, 0f, 0.8f), new Vector3(10.5f, 0f, 2.0f),
                };
                foreach (Vector3 o in offsets)
                    robots.Add(BuildClusterRobot(EnemyKind.Rusher, focus + o).GetComponent<RobotEnemy>());
                Physics.SyncTransforms();

                // MV-1469: one bounce - an invisible wall in the disc's path so the lightning trail bends round it.
                var wall = GameObject.CreatePrimitive(PrimitiveType.Cube);
                wall.name = "MV1469CaptureWall";
                UnityEngine.Object.Destroy(wall.GetComponent<MeshRenderer>());
                wall.transform.position = focus + new Vector3(-1f, 0f, 0f);
                wall.transform.localScale = new Vector3(0.2f, 3f, 12f);
                Physics.SyncTransforms();

                RicochetDisc disc = RicochetDisc.Spawn(focus + new Vector3(-5f, 0f, -2.5f), new Vector3(1f, 0f, 0.5f).normalized,
                    speed: 8f, bounces: 2,
                    powerLevel: 8, aimLevel: 0,
                    damage: 0f, bankBonusPerBounce: 0f, turnRateDegPerSec: 0f, lookaheadMetres: 0f,
                    radius: 0.25f, lifetime: 120f);
                for (int i = 0; i < 45 && disc != null && disc.IsActiveDisc; i++) disc.Tick(1f / 60f);

                var rot = Quaternion.Euler(72f, 0f, 0f);
                Vector3 camFocus = focus + new Vector3(3.5f, 0f, 0.5f);
                cam.transform.SetPositionAndRotation(camFocus - rot * Vector3.forward * 14f, rot);
                for (int i = 0; i < 2; i++) yield return null;

                int arcs = RicochetChain.Run(robots[0], 8);
                MaxWorlds.VFX.RobotFrazzleVfx.Trigger(robots[0]);
                Debug.Log($"[MV1451Capture] chain arcs drawn: {arcs}");
                CaptureDirector.WarmUpRender(cam);
                RicochetChain.Run(robots[0], 8);
                yield return null;
            }

            IEnumerator LauncherSetup(Camera cam, int targetRateLevel)
            {
                int level = WeaponSystemState.RicochetTrackLevel(RicochetTrackKind.Rate);
                int guard = 0;
                while (level < targetRateLevel && guard++ < 10)
                {
                    if (!WeaponSystemState.RaiseLevelById("p_rof")) break;
                    level = WeaponSystemState.RicochetTrackLevel(RicochetTrackKind.Rate);
                }
                for (int i = 0; i < 3; i++) yield return null;   // let MaxRig's ApplyPrimaryVisual re-fit the rails

                Vector3 focus = maxGo.transform.position;
                var rot = Quaternion.Euler(launcherPitch, 0f, 0f);
                cam.transform.SetPositionAndRotation(focus - rot * Vector3.forward * launcherDistance, rot);
                yield return null;
            }

            return new CapturePreset
            {
                Key = "mv1196ricochetlook",
                LogTag = "[MV1196Capture]",
                Flag = "-mv1196shot",
                ArmFile = "Temp/mv1196.arm",
                HeadlessMarker = "Temp/mv1196.headless",
                DoneFileName = "_mv1196_done.txt",
                Width = 1600,
                Height = 1000,
                OutputDirs = new[] { outDir },
                TimeoutSeconds = 90,
                BeforeSceneLoad = () => SaveSystem.ActiveSlot = 0,
                Prepare = Prepare,
                Shots = new List<CaptureShot>
                {
                    new CaptureShot("MV-1469-chain", DiscsSetup),
                },
                Cleanup = () => RicochetDisc.DestroyPoolForTests(),
            };
        }

        // ---- MV1211LightMissileLook (MV-1211 AC3) ---------------------------------------------

        /// <summary>Two static LIGHT MISSILE balls, POWER 1 and POWER 8 side by side, one shot — AC3's
        /// own "one capture... do not iterate on art". Spawned at zero speed purely so they hold still
        /// for the shot, the same idiom <see cref="BuildMv1196RicochetLook"/>'s own DiscsSetup uses for
        /// RICOCHET's discs.</summary>
        private static CapturePreset BuildMv1211LightMissileLook()
        {
            const float pitch = 55f;
            const float distance = 2.2f;
            const string outDir = @"C:\Dev\MaxVsTheWorlds-Images";

            IEnumerator Setup(Camera cam)
            {
                for (int i = 0; i < 6; i++) yield return null;   // let BackyardPath.Awake + self-installing systems settle

                Vector3 focus = CaptureDirector.OpenZoneCenter() ?? Vector3.zero;
                focus.y = LightMissileBall.FlightHeight;

                LightMissileBall.Spawn(focus + new Vector3(-0.6f, 0f, 0f), Vector3.forward, speed: 0f,
                    damage: 0f, trackingBase: 0f, areaIndex: 0, powerLevel: 1);
                LightMissileBall.Spawn(focus + new Vector3(0.6f, 0f, 0f), Vector3.forward, speed: 0f,
                    damage: 0f, trackingBase: 0f, areaIndex: 0, powerLevel: 8);

                var rot = Quaternion.Euler(pitch, 0f, 0f);
                Vector3 camFocus = focus; camFocus.y = 1.1f;
                cam.transform.SetPositionAndRotation(camFocus - rot * Vector3.forward * distance, rot);

                for (int i = 0; i < 3; i++) yield return null;   // let the spike spin settle, a frame of trail
            }

            return new CapturePreset
            {
                Key = "mv1211lightmissilelook",
                LogTag = "[MV1211Capture]",
                Flag = "-mv1211shot",
                ArmFile = "Temp/mv1211.arm",
                HeadlessMarker = "Temp/mv1211.headless",
                DoneFileName = "_mv1211_done.txt",
                Width = 1600,
                Height = 1000,
                OutputDirs = new[] { outDir },
                TimeoutSeconds = 90,
                Shots = new List<CaptureShot> { new CaptureShot("MV-1211-balls", Setup) },
                Cleanup = () => LightMissileBall.DestroyPoolForTests(),
            };
        }

        // ---- MV1295HatcheryClamLook (MV-1295 AC2) ---------------------------------------------

        /// <summary>MV-1295 AC2: one capture of a clam OPEN and a clam SHUT, side by side — same
        /// "two states, one shot" idiom <see cref="BuildMv1211LightMissileLook"/> uses for LIGHT
        /// MISSILE's two power levels. Two synthetic <see cref="MowerHutch"/> bodies, same "spawn it
        /// fresh in the open zone" recipe <see cref="BuildMv1097ShedLaserBeamCheck"/> uses, each turned
        /// into a Hatchery Clam; the right one is ticked 9s into its own 8-open/4-shut cycle (1s into
        /// shut) so the two read as the ticket's own two static poses rather than a mid-swing blur.</summary>
        private static CapturePreset BuildMv1295HatcheryClamLook()
        {
            const float pitch = 50f;
            const float distance = 7f;
            const string outDir = @"C:\Dev\MaxVsTheWorlds-Images";

            GameObject openGo = null;
            GameObject shutGo = null;

            MowerHutch SpawnClam(Vector3 position, string name)
            {
                var go = new GameObject(name);
                go.transform.position = position;
                go.transform.localScale = new Vector3(3f, 2f, 3f); // the body MapRuntime's own sheds build at
                var hutch = go.AddComponent<MowerHutch>();
                typeof(MowerHutch).GetMethod("Awake", BindingFlags.NonPublic | BindingFlags.Instance)
                    .Invoke(hutch, null);
                hutch.ApplyReefSkin();
                hutch.ApplyHatcheryClamBehavior();
                return hutch;
            }

            IEnumerator Setup(Camera cam)
            {
                for (int i = 0; i < 6; i++) yield return null;   // let BackyardPath.Awake + self-installing systems settle

                Vector3 origin = CaptureDirector.OpenZoneCenter() ?? Vector3.zero;

                MowerHutch open = SpawnClam(origin + new Vector3(-2.2f, 0f, 0f), "MV1295CaptureClamOpen");
                openGo = open.gameObject;

                MowerHutch shut = SpawnClam(origin + new Vector3(2.2f, 0f, 0f), "MV1295CaptureClamShut");
                shutGo = shut.gameObject;
                shut.TickClamPhase(9f); // 1s into the shut phase — the ticket's own second static pose

                var rot = Quaternion.Euler(pitch, 0f, 0f);
                Vector3 focus = origin + Vector3.up * 1f;
                cam.transform.SetPositionAndRotation(focus - rot * Vector3.forward * distance, rot);

                yield return null;
            }

            return new CapturePreset
            {
                Key = "mv1295hatcheryclamlook",
                LogTag = "[MV1295Capture]",
                Flag = "-mv1295shot",
                ArmFile = "Temp/mv1295.arm",
                HeadlessMarker = "Temp/mv1295.headless",
                DoneFileName = "_mv1295_done.txt",
                Width = 1600,
                Height = 1000,
                OutputDirs = new[] { outDir },
                TimeoutSeconds = 90,
                Shots = new List<CaptureShot> { new CaptureShot("MV-1295-clam-open-shut", Setup) },
                Cleanup = () =>
                {
                    if (openGo != null) Destroy(openGo);
                    if (shutGo != null) Destroy(shutGo);
                },
            };
        }

        // ---- MV1019ReefFloorCheck (MV-1019 AC3) -----------------------------------------------

        /// <summary>Same boot/frame idiom as <see cref="BuildMv742StormdrainCheck"/>, one world
        /// further in — World 3's real shipped config, Max's own spawn in area a1, the fixed rig's own
        /// angle — proof of how the lifted Reef floor/crate palette (MV-1019) actually reads together,
        /// not a description of one. ONE capture only, per the ticket's own "no art iteration"
        /// instruction; Lee judges the look on staging.</summary>
        private static CapturePreset BuildMv1019ReefFloorCheck()
        {
            const string outDir = @"C:\Dev\MaxVsTheWorlds-Images\_screens";

            IEnumerator Prepare(Camera cam)
            {
                for (int i = 0; i < 6; i++) yield return null;   // let BackyardPath.Awake + WorldMaterials/ReefKit finish

                var player = FindFirstObjectByType<PlayerController>();
                if (player == null) throw new CaptureAbortException("World 3 built no PlayerController to shoot");

                var rig = FindFirstObjectByType<FixedAngleCameraRig>();
                float pitch = rig != null ? rig.Pitch : 60f;
                float distance = rig != null ? rig.Distance : 20f;

                Vector3 focus = player.transform.position + Vector3.up * 1f;
                var rot = Quaternion.Euler(pitch, 0f, 0f);
                cam.transform.SetPositionAndRotation(focus - rot * Vector3.forward * distance, rot);
                for (int i = 0; i < 3; i++) yield return null;
            }

            return new CapturePreset
            {
                Key = "mv1019reeffloor",
                LogTag = "[MV1019Capture]",
                Flag = "-mv1019shot",
                ArmFile = "Temp/mv1019.arm",
                HeadlessMarker = "Temp/mv1019.headless",
                DoneFileName = "_mv1019_done.txt",
                Width = 1600,
                Height = 1000,
                OutputDirs = new[] { outDir },
                TimeoutSeconds = 90,
                BeforeSceneLoad = () =>
                {
                    // Same WorldIndex seeding idiom as BuildMv742StormdrainCheck, one world further in.
                    SaveSlotData data = SaveSystem.Load(0);
                    data.WorldIndex = WorldCatalog.IndexOf(WorldIds.Reef);
                    SaveSystem.Save(0, data);
                    SaveSystem.ActiveSlot = 0;
                },
                Prepare = Prepare,
                Shots = new List<CaptureShot> { new CaptureShot("MV-1019-reef-floor", NoSetup) },
            };
        }

        // ---- MV1215ReefKitSheet (MV-1215 AC3) -------------------------------------------------

        /// <summary>MV-1215's own AC3 capture: one instance of each of the Reef structure kit's seven
        /// pieces (pillar, manifold, drum, console, planter, floor pipe, crate — the ticket's own
        /// table), spawned in a row on the Reef floor via the SAME <see cref="ReefKit"/> builders
        /// <see cref="ReefDressing.DressCover"/> calls in production, then framed at the fixed rig's own
        /// angle — same boot/frame idiom as <see cref="BuildMv1019ReefFloorCheck"/>. reef_config.json
        /// authors none of these yet (the ticket's own "changes no area data"), so the row is built here,
        /// not loaded off the map. ONE capture only, per the ticket's own "compare once" instruction.
        /// </summary>
        private static CapturePreset BuildMv1215ReefKitSheet()
        {
            // AC3: "written to docs/press/" — the ticket's own wording, unlike most capture presets
            // above (which only ever wrote to the Images-repo mirror). Mirrored there too, same two-dir
            // idiom BuildHealthBarCluster already uses.
            string docsPress = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "docs", "press"));
            const string mirror = @"C:\Dev\MaxVsTheWorlds-Images\_screens";
            const float spacing = 5f;

            IEnumerator Prepare(Camera cam)
            {
                for (int i = 0; i < 6; i++) yield return null;   // let BackyardPath.Awake + WorldMaterials/ReefKit finish

                var player = FindFirstObjectByType<PlayerController>();
                if (player == null) throw new CaptureAbortException("World 3 built no PlayerController to shoot");

                var sheet = new GameObject("MV-1215 Kit Sheet").transform;
                Vector3 rowStart = player.transform.position + Vector3.forward * 8f - Vector3.right * (3f * spacing);

                void Place(int index, Func<Transform, Vector3, Vector3, GameObject> build, Vector3 size)
                {
                    Vector3 center = rowStart + Vector3.right * (index * spacing) + Vector3.up * (size.y * 0.5f);
                    build(sheet, center, size);
                }

                Place(0, ReefKit.BuildPillar, new Vector3(2f, 3f, 2f));
                Place(1, ReefKit.BuildManifold, new Vector3(4f, 1.8f, 2f));
                Place(2, ReefKit.BuildDrum, new Vector3(3f, 2.4f, 3f));
                Place(3, ReefKit.BuildConsole, new Vector3(2f, 1f, 1f));
                Place(4, ReefKit.BuildPlanterRow, new Vector3(1f, 0.9f, 3f));
                Place(5, ReefKit.BuildFloorPipe, new Vector3(1f, 0.5f, 4f));

                // The crate: a plain box skinned via the same ReefKit.ApplyCrateSkin ReefDressing calls
                // for CoverDressing.None/ReefCrate — no dedicated ReefKit builder exists for it (the
                // ticket's own table: "the existing ApplyCrateSkin crate look").
                var crate = GameObject.CreatePrimitive(PrimitiveType.Cube);
                crate.transform.SetParent(sheet, false);
                crate.transform.position = rowStart + Vector3.right * (6 * spacing) + Vector3.up * 0.75f;
                crate.transform.localScale = Vector3.one * 1.5f;
                ReefKit.ApplyCrateSkin(crate, true);
                var crateCollider = crate.GetComponent<Collider>();
                if (crateCollider != null) Destroy(crateCollider);

                var rig = FindFirstObjectByType<FixedAngleCameraRig>();
                float pitch = rig != null ? rig.Pitch : 60f;

                Vector3 focus = rowStart + Vector3.right * (3f * spacing) + Vector3.up * 1.5f;
                var rotQ = Quaternion.Euler(pitch, 0f, 0f);
                cam.transform.SetPositionAndRotation(focus - rotQ * Vector3.forward * 44f, rotQ);
                for (int i = 0; i < 3; i++) yield return null;
            }

            return new CapturePreset
            {
                Key = "mv1215reefkit",
                LogTag = "[MV1215Capture]",
                Flag = "-mv1215shot",
                ArmFile = "Temp/mv1215.arm",
                HeadlessMarker = "Temp/mv1215.headless",
                DoneFileName = "_mv1215_done.txt",
                Width = 1920,
                Height = 1080,
                OutputDirs = new[] { docsPress, mirror },
                TimeoutSeconds = 90,
                BeforeSceneLoad = () =>
                {
                    // Same WorldIndex seeding idiom as BuildMv1019ReefFloorCheck.
                    SaveSlotData data = SaveSystem.Load(0);
                    data.WorldIndex = WorldCatalog.IndexOf(WorldIds.Reef);
                    SaveSystem.Save(0, data);
                    SaveSystem.ActiveSlot = 0;
                },
                Prepare = Prepare,
                Shots = new List<CaptureShot> { new CaptureShot("MV-1215-reef-kit-sheet", NoSetup) },
            };
        }

        // ---- MV1230ShipKitSheet (MV-1230 AC3) -------------------------------------------------

        /// <summary>MV-1230's own AC3 capture: one instance of each of the Mothership's ship kit's
        /// eight new pieces (dropship, drop pod, crate, low crate, glass case, conveyor, console bank,
        /// bulkhead stub — the ticket's own table), spawned in a row on the Mothership's floor via the
        /// SAME <see cref="ShipKit"/> builders <see cref="ShipDressing.DressCover"/> calls in
        /// production, then framed at the fixed rig's own angle — same boot/frame idiom as
        /// <see cref="BuildMv1215ReefKitSheet"/> one world over. The Mothership's own config
        /// (MV-1225) ships only a one-area placeholder with none of these authored yet (the Hangar Bay
        /// layout is MV-1232's job), so the row is built here, not loaded off the map. ONE capture
        /// only, per the ticket's own "compare once" instruction.</summary>
        private static CapturePreset BuildMv1230ShipKitSheet()
        {
            string docsPress = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "docs", "press"));
            const string mirror = @"C:\Dev\MaxVsTheWorlds-Images\_screens";
            const float spacing = 8f;

            IEnumerator Prepare(Camera cam)
            {
                for (int i = 0; i < 6; i++) yield return null;   // let BackyardPath.Awake + WorldMaterials/ShipKit finish

                var player = FindFirstObjectByType<PlayerController>();
                if (player == null) throw new CaptureAbortException("World 5 built no PlayerController to shoot");

                var sheet = new GameObject("MV-1230 Kit Sheet").transform;
                Vector3 rowStart = player.transform.position + Vector3.forward * 10f - Vector3.right * (3.5f * spacing);

                // ShipKit's own builders take a GROUND-level centre (Y=0) and add their own
                // half-height — see ShipDressing.BuildPiece's own doc for why this differs from
                // ReefKit's BuildPillar-style "true centre" convention BuildMv1215ReefKitSheet's own
                // Place helper uses.
                void Place(int index, Func<Transform, Vector3, Vector3, GameObject> build, Vector3 size)
                {
                    Vector3 at = rowStart + Vector3.right * (index * spacing);
                    build(sheet, at, size);
                }

                Place(0, ShipKit.BuildDropship, new Vector3(10f, 1.6f, 4f));
                Place(1, ShipKit.BuildDropPod, new Vector3(1.4f, 1.2f, 1.4f));
                Place(2, ShipKit.BuildCrate, new Vector3(3f, 1.6f, 3f));
                Place(3, ShipKit.BuildCrate, new Vector3(3f, 1.0f, 3f));
                Place(4, ShipKit.BuildGlassCase, new Vector3(2.2f, 1.6f, 2.2f));
                Place(5, ShipKit.BuildConveyor, new Vector3(2f, 0.6f, 3f));
                Place(6, ShipKit.BuildConsoleBank, new Vector3(2f, 1.0f, 1f));
                Place(7, ShipKit.BuildBulkheadStub, new Vector3(1.4f, 1.6f, 0.4f));

                var rig = FindFirstObjectByType<FixedAngleCameraRig>();
                float pitch = rig != null ? rig.Pitch : 60f;

                Vector3 focus = rowStart + Vector3.right * (3.5f * spacing) + Vector3.up * 2f;
                var rotQ = Quaternion.Euler(pitch, 0f, 0f);
                cam.transform.SetPositionAndRotation(focus - rotQ * Vector3.forward * 85f, rotQ);
                for (int i = 0; i < 3; i++) yield return null;
            }

            return new CapturePreset
            {
                Key = "mv1230shipkit",
                LogTag = "[MV1230Capture]",
                Flag = "-mv1230shot",
                ArmFile = "Temp/mv1230.arm",
                HeadlessMarker = "Temp/mv1230.headless",
                DoneFileName = "_mv1230_done.txt",
                Width = 1920,
                Height = 1080,
                OutputDirs = new[] { docsPress, mirror },
                TimeoutSeconds = 90,
                BeforeSceneLoad = () =>
                {
                    // Same WorldIndex seeding idiom as BuildMv1215ReefKitSheet.
                    SaveSlotData data = SaveSystem.Load(0);
                    data.WorldIndex = WorldCatalog.IndexOf(WorldIds.Mothership);
                    SaveSystem.Save(0, data);
                    SaveSystem.ActiveSlot = 0;
                },
                Prepare = Prepare,
                Shots = new List<CaptureShot> { new CaptureShot("MV-1230-ship-kit-sheet", NoSetup) },
            };
        }

        // ---- MV1232HangarBayCheck (MV-1232 AC3) -----------------------------------------------

        /// <summary>MV-1232 AC3: the Hangar Bay's real, in-game build — the same real-config boot idiom
        /// as <see cref="BuildMv1230ShipKitSheet"/>, framed from just inside the IN gate ("g0") at the
        /// production play camera's own pitch/distance (<see cref="FixedAngleCameraRig"/>).
        ///
        /// First pass copied <see cref="BuildMv759GateDoorsCheck"/>'s "yaw to face the gate" idiom, but
        /// that preset is an explicit, documented DEPARTURE from the production angle (its own comment:
        /// "a design-review framing... not this game's ~72 deg in-game rig angle") — the live rig
        /// (<see cref="FixedAngleCameraRig.Apply"/>) never yaws at all, only
        /// <c>Quaternion.Euler(pitchDegrees, 0, 0)</c>, a fixed WORLD-space tilt that does not turn to
        /// face whichever way a gate happens to open. Yawing toward the gate's own forward pointed the
        /// camera down the W5 entry stub (unbuilt void) instead of into the Hangar Bay, caught by
        /// actually opening the written PNG (CC_AUTONOMY's own QA-loop step) — a resolved-pixel defect
        /// an EditMode test cannot see. <see cref="BuildMv1230ShipKitSheet"/>'s own zero-yaw
        /// <c>Quaternion.Euler(pitch, 0, 0)</c> is the one this preset now matches exactly.</summary>
        private static CapturePreset BuildMv1232HangarBayCheck()
        {
            const string outDir = @"C:\Dev\MaxVsTheWorlds-Images\_screens";

            IEnumerator Prepare(Camera cam)
            {
                for (int i = 0; i < 6; i++) yield return null;   // let BackyardPath.Awake + ShipDressing.Dress finish

                GameObject gateGo = GameObject.Find("g0");
                AreaGate gate = gateGo != null ? gateGo.GetComponent<AreaGate>() : null;
                if (gate == null) throw new CaptureAbortException("World 5 built no IN gate ('g0') to shoot from");

                var rig = FindFirstObjectByType<FixedAngleCameraRig>();
                float pitch = rig != null ? rig.Pitch : 60f;
                float distance = rig != null ? rig.Distance : 20f;

                // Only used to push the focus a few metres off the wall, onto the "PLAY FRAME" spot
                // the ticket's own design image marks just inside the IN gate — never for rotation
                // (BuildAreaGate's own E/W-wall spin still makes this point into the room, not the
                // stub, exactly as MapRuntime.BuildAreaGate's own doc explains).
                Vector3 approach = gate.transform.forward;
                if (approach.sqrMagnitude < 0.01f) approach = Vector3.right;
                approach.Normalize();

                Vector3 focus = gate.transform.position + approach * 6f + Vector3.up * 1f;
                var rotQ = Quaternion.Euler(pitch, 0f, 0f);
                cam.transform.SetPositionAndRotation(focus - rotQ * Vector3.forward * distance, rotQ);
                for (int i = 0; i < 3; i++) yield return null;
            }

            return new CapturePreset
            {
                Key = "mv1232hangarbay",
                LogTag = "[MV1232Capture]",
                Flag = "-mv1232shot",
                ArmFile = "Temp/mv1232.arm",
                HeadlessMarker = "Temp/mv1232.headless",
                DoneFileName = "_mv1232_done.txt",
                Width = 1920,
                Height = 1080,
                OutputDirs = new[] { outDir },
                TimeoutSeconds = 90,
                BeforeSceneLoad = () =>
                {
                    // Same WorldIndex seeding idiom as BuildMv1230ShipKitSheet.
                    SaveSlotData data = SaveSystem.Load(0);
                    data.WorldIndex = WorldCatalog.IndexOf(WorldIds.Mothership);
                    SaveSystem.Save(0, data);
                    SaveSystem.ActiveSlot = 0;
                },
                Prepare = Prepare,
                Shots = new List<CaptureShot> { new CaptureShot("MV-1232-hangar-bay-in-gate", NoSetup) },
            };
        }

        // ---- MV1094EdgeWallCheck (MV-1094 AC2) ------------------------------------------------

        /// <summary>MV-1094's own AC2 capture: World 3 area 10 (Drowned Mess Hall)'s real east edge,
        /// loaded through the real per-world build (<see cref="BackyardPath.Awake"/>'s own path, same
        /// as <see cref="BuildMv1019ReefFloorCheck"/> one world over) rather than a synthetic probe —
        /// the ticket's own defect (MV-1054's observation-glass swap reading as a missing wall on a
        /// phone) is specifically about how a REAL built area reads, not a standalone material check.
        /// Area 10's own authored rect (reef_config.json: origin (172,106), size 28x36) puts its east
        /// wall at x=200, z in [106,142] — Max is teleported there directly (same collider-disable/
        /// teleport/re-enable shape <see cref="BuildIntroHandoffFrame"/> already uses) rather than
        /// walked there, with a settle window long enough for the gate self-heal (MV-925/972, throttled
        /// to at most 4x/second) to notice the crossing and enable area 10's own renderers before the
        /// shot.</summary>
        private static CapturePreset BuildMv1094EdgeWallCheck()
        {
            const string outDir = @"C:\Dev\MaxVsTheWorlds-Images\_screens";
            // Area 10 (Drowned Mess Hall): origin (172,106), size 28x36 -> east wall at x=200,
            // z spanning [106,142]. Framed from just inside it, facing the wall.
            static Vector3 AreaTenEastEdge(float y) => new Vector3(197f, y, 124f);

            IEnumerator Prepare(Camera cam)
            {
                for (int i = 0; i < 6; i++) yield return null;   // let BackyardPath.Awake + WorldMaterials/ReefKit finish

                var rig = FindFirstObjectByType<FixedAngleCameraRig>();
                if (rig == null) throw new CaptureAbortException("no FixedAngleCameraRig in the scene");

                var max = GameObject.FindGameObjectWithTag("Player");
                if (max == null) throw new CaptureAbortException("World 3 built no Player-tagged Max to shoot");

                // Same collider-disable/teleport/re-enable shape BuildIntroHandoffFrame already uses — a
                // live CharacterController would otherwise fight a direct position set.
                var cc = max.GetComponent<CharacterController>();
                bool was = cc != null && cc.enabled;
                if (cc != null) cc.enabled = false;
                Vector3 target = AreaTenEastEdge(max.transform.position.y);
                max.transform.position = target;
                if (cc != null) cc.enabled = was;
                Physics.SyncTransforms();

                // Let the gate self-heal (TickGateSelfHeal, throttled to at most 4x/second) notice the
                // teleport and enable area 10's own renderers before the shot.
                float until = Time.unscaledTime + 1.5f;
                while (Time.unscaledTime < until) yield return null;

                rig.RestingPose(target, out Vector3 camPos, out Quaternion camRot);
                cam.transform.SetPositionAndRotation(camPos, camRot);

                var hud = FindFirstObjectByType<HudController>();
                if (hud != null) hud.gameObject.SetActive(false);

                for (int i = 0; i < 3; i++) yield return null;
            }

            return new CapturePreset
            {
                Key = "mv1094edgewall",
                LogTag = "[MV1094Capture]",
                Flag = "-mv1094shot",
                ArmFile = "Temp/mv1094.arm",
                HeadlessMarker = "Temp/mv1094.headless",
                DoneFileName = "_mv1094_done.txt",
                Width = 1600,
                Height = 1000,
                OutputDirs = new[] { outDir },
                TimeoutSeconds = 90,
                BeforeSceneLoad = () =>
                {
                    // Same WorldIndex seeding idiom as BuildMv1019ReefFloorCheck -- World 3 is index 2.
                    SaveSlotData data = SaveSystem.Load(0);
                    data.WorldIndex = WorldCatalog.IndexOf(WorldIds.Reef);
                    SaveSystem.Save(0, data);
                    SaveSystem.ActiveSlot = 0;
                },
                Prepare = Prepare,
                Shots = new List<CaptureShot> { new CaptureShot("MV-1094-area10-east-wall", NoSetup) },
            };
        }

        // ---- MV1063ReefFixCheck (MV-1063 AC1/AC2) ---------------------------------------------

        /// <summary>MV-1063's own player-build evidence. A real World 3 area's hydroponic-bed and
        /// wall-lamp placement is level-authored (<c>MaxWorlds.Arena.ReefHydroponics</c>'s own
        /// cover/gate/garrison-aware search, not a fixed spot this capture could frame reliably) — same
        /// reason <see cref="BuildMv616SentinelBeam"/>/<see cref="BuildMv693Replicator"/>/
        /// <see cref="BuildMv1024SentinelColorCheck"/> all build a synthetic probe instead of trusting
        /// where the real map happens to put things. This probe calls the exact production dressing
        /// code (<see cref="ReefKit.DressHull"/>, <see cref="ReefKit.BuildHydroponicBed"/>) a real World
        /// 3 area calls, then reflectively fires the installed <see cref="RuntimeSurfaceDirector"/>'s
        /// own <c>Sweep()</c> — simulating the one-time pass that runs after every object's Awake in a
        /// real scene, which is NOT guaranteed to land before this coroutine's own next frame if left to
        /// Unity's own scheduling. Launched directly against the standalone .exe
        /// (<c>-mv1063shot</c>, no Editor involved at all) so the pixels this measures are player-build
        /// ones, not Editor ones — the ticket's own AC1.</summary>
        private static CapturePreset BuildMv1063ReefFixCheck()
        {
            const float pitch = 60f;
            const float distance = 16f;
            const int floorPatchBoxHalf = 50;
            const int bedLampBoxHalf = 30;
            const string outDir = @"C:\Dev\MaxVsTheWorlds-Images\_screens";

            GameObject host = null;
            Vector3 bedWorldPos = Vector3.zero;
            Vector3 lampWorldPos = Vector3.zero;
            Vector3 floorPatchWorldPos = new Vector3(4f, 0.1f, 2f);   // open floor, clear of the bed (0,-2) and the wall (z=6)

            float cyanVioletPercent = -1f;
            float floorLuminanceStdDev = -1f;
            float bedMeanValue = -1f;
            float lampMeanValue = -1f;

            IEnumerator Setup(Camera cam)
            {
                host = new GameObject("MV1063 Reef Fix Probe");

                GameObject floorGo = GameObject.CreatePrimitive(PrimitiveType.Cube);
                floorGo.name = "Probe Floor";
                floorGo.transform.SetParent(host.transform, false);
                floorGo.transform.localScale = new Vector3(14f, 0.2f, 14f);
                floorGo.AddComponent<StructuralFloor>();

                GameObject wallGo = GameObject.CreatePrimitive(PrimitiveType.Cube);
                wallGo.name = "Probe Wall";
                wallGo.transform.SetParent(host.transform, false);
                wallGo.transform.position = new Vector3(0f, 1.5f, 6f);
                wallGo.transform.localScale = new Vector3(14f, 3f, 0.3f);
                wallGo.AddComponent<StructuralWall>();

                // The exact call BackyardPath.Awake makes for a real World 3 scene: sets
                // M_ShipFloor/M_ShipWall, lays the circuit spine along the wall base, builds the
                // observation-glass/wall-lamp groups, and (MV-1063's fix) tags every piece it builds
                // with KeepsOwnMaterial.
                ReefKit.DressHull(host.transform);

                bedWorldPos = new Vector3(0f, 0f, -2f);
                ReefKit.BuildHydroponicBed(host.transform, bedWorldPos);

                yield return null;
                yield return null;

                var director = FindFirstObjectByType<RuntimeSurfaceDirector>();
                if (director == null)
                    throw new CaptureAbortException("no RuntimeSurfaceDirector installed — its AfterSceneLoad hook did not fire");
                typeof(RuntimeSurfaceDirector).GetMethod("Sweep", BindingFlags.NonPublic | BindingFlags.Instance)
                    .Invoke(director, null);

                Transform lampsRoot = host.transform.Find("Wall Lamps");
                if (lampsRoot == null || lampsRoot.childCount == 0)
                    throw new CaptureAbortException("DressHull built no wall lamps for the probe wall");
                lampWorldPos = lampsRoot.GetChild(0).position;

                var rot = Quaternion.Euler(pitch, 0f, 0f);
                Vector3 focus = new Vector3(0f, 1f, 1f);
                cam.transform.SetPositionAndRotation(focus - rot * Vector3.forward * distance, rot);

                yield return null;
            }

            void Measure(Texture2D tex)
            {
                var cam = Camera.main;
                if (cam == null) return;

                // AC2a: cyan (hue 170-200deg) or violet (hue 265-295deg) at value>=0.7, across every
                // pixel the probe put on screen — at this framing that's floor, wall, circuit spine,
                // bed and lamp, i.e. "the floor pixels" the AC means by a World 3 surface that reads
                // as Reef rather than flat.
                int cyanOrViolet = 0, totalPixels = tex.width * tex.height;
                for (int y = 0; y < tex.height; y++)
                {
                    for (int x = 0; x < tex.width; x++)
                    {
                        Color.RGBToHSV(tex.GetPixel(x, y), out float h, out float s, out float v);
                        float deg = h * 360f;
                        bool cyan = deg >= 170f && deg <= 200f;
                        bool violet = deg >= 265f && deg <= 295f;
                        if ((cyan || violet) && v >= 0.7f) cyanOrViolet++;
                    }
                }
                cyanVioletPercent = totalPixels > 0 ? cyanOrViolet * 100f / totalPixels : 0f;

                // AC2b: plate-seam contrast — luminance std-dev over an open floor patch, clear of the
                // bed/wall/lamp, compared against the SAME patch captured on the pre-fix commit (see
                // the ticket comment for that paired baseline run).
                floorLuminanceStdDev = SampleLuminanceStdDev(tex, cam, floorPatchWorldPos, floorPatchBoxHalf);

                // AC2c: hydroponic bed / wall lamp mean value >= 0.6.
                bedMeanValue = SampleMeanValue(tex, cam, bedWorldPos + Vector3.up * 0.15f, bedLampBoxHalf);
                lampMeanValue = SampleMeanValue(tex, cam, lampWorldPos, bedLampBoxHalf);
            }

            return new CapturePreset
            {
                Key = "mv1063reeffix",
                LogTag = "[MV1063Capture]",
                Width = 1600,
                Height = 1000,
                Flag = "-mv1063shot",
                ArmFile = "Temp/mv1063.arm",
                HeadlessMarker = "Temp/mv1063.headless",
                DoneFileName = "_mv1063_done.txt",
                OutputDirs = new[] { outDir },
                TimeoutSeconds = 90,
                Shots = new List<CaptureShot> { new CaptureShot("MV-1063-reef-fix", Setup, measure: Measure) },
                Cleanup = () => { if (host != null) Destroy(host); },
                ExtraReport = () =>
                    $"cyan/violet floor pixels: {cyanVioletPercent:F2}% (AC2a >= 1.50%)\n" +
                    $"floor patch luminance std-dev: {floorLuminanceStdDev:F4} (AC2b: compare against the pre-fix baseline run, needs >= 3x)\n" +
                    $"hydroponic bed mean value: {bedMeanValue:F3} (AC2c >= 0.600)\n" +
                    $"wall lamp mean value: {lampMeanValue:F3} (AC2c >= 0.600)\n",
            };
        }

        /// <summary>Mean HSV value (brightness) over a square pixel box centred on <paramref name="worldPos"/>'s
        /// own viewport projection — shared by every bed/lamp/body sample in this file
        /// (<see cref="BuildMv1024SentinelColorCheck"/>'s own inline version predates this extraction).</summary>
        private static float SampleMeanValue(Texture2D tex, Camera cam, Vector3 worldPos, int boxHalf)
        {
            Vector3 vp = cam.WorldToViewportPoint(worldPos);
            int cx = Mathf.RoundToInt(vp.x * tex.width);
            int cy = Mathf.RoundToInt(vp.y * tex.height);
            double sum = 0;
            int count = 0;
            for (int dy = -boxHalf; dy <= boxHalf; dy++)
            {
                int y = cy + dy;
                if (y < 0 || y >= tex.height) continue;
                for (int dx = -boxHalf; dx <= boxHalf; dx++)
                {
                    int x = cx + dx;
                    if (x < 0 || x >= tex.width) continue;
                    Color.RGBToHSV(tex.GetPixel(x, y), out _, out _, out float v);
                    sum += v;
                    count++;
                }
            }
            return count > 0 ? (float)(sum / count) : -1f;
        }

        /// <summary>Population std-dev of HSV value over the same kind of box <see cref="SampleMeanValue"/>
        /// samples — the plate-seam-contrast metric AC2b asks for (a flat, undetailed surface reads as a
        /// near-zero std-dev; visible seams/tiling push it up).</summary>
        private static float SampleLuminanceStdDev(Texture2D tex, Camera cam, Vector3 worldPos, int boxHalf)
        {
            Vector3 vp = cam.WorldToViewportPoint(worldPos);
            int cx = Mathf.RoundToInt(vp.x * tex.width);
            int cy = Mathf.RoundToInt(vp.y * tex.height);
            var values = new List<float>();
            for (int dy = -boxHalf; dy <= boxHalf; dy++)
            {
                int y = cy + dy;
                if (y < 0 || y >= tex.height) continue;
                for (int dx = -boxHalf; dx <= boxHalf; dx++)
                {
                    int x = cx + dx;
                    if (x < 0 || x >= tex.width) continue;
                    Color.RGBToHSV(tex.GetPixel(x, y), out _, out _, out float v);
                    values.Add(v);
                }
            }
            if (values.Count == 0) return -1f;
            float mean = 0f;
            foreach (float v in values) mean += v;
            mean /= values.Count;
            float sumSq = 0f;
            foreach (float v in values) sumSq += (v - mean) * (v - mean);
            return Mathf.Sqrt(sumSq / values.Count);
        }

        // ---- Mv1064UndertowLatchCheck (MV-1064 AC3) --------------------------------------------

        /// <summary>MV-1064 AC3: one standalone-PLAYER capture (this preset, launched via its own
        /// <c>-mv1064shot</c> flag — never <c>-nographics</c>, so this is the actual player-build
        /// shader/material path the ticket's own point #11 calls out) of UNDERTOW latched onto a
        /// robot, wrapped in the new coils/sparks. A fresh <see cref="Undertow"/> on a synthetic
        /// GameObject (no <see cref="PlayerController"/> attached, so <c>aimSource</c> stays null and
        /// <see cref="Undertow.SetFiring"/> drives it directly) aimed point-blank at a stationary
        /// <see cref="RobotEnemy"/> built the same <c>BuildClusterRobot</c> way
        /// <see cref="BuildHealthBarCluster"/>/<see cref="BuildMv758LppeSalvo"/> already do — same
        /// "fresh probe, not the real Player-tagged Max" idiom <see cref="BuildMv758LppeSalvo"/>'s own
        /// doc comment explains (deterministic, no dependency on a real scene's spawn roster). Driven
        /// by REAL <c>Update()</c> frames (this runs inside an actual Play session, so
        /// <c>Time.deltaTime</c> ticks for real) until <see cref="Undertow.IsLatched"/>, then a further
        /// settle so the coils/sparks (which ease in over <c>CoilAppearSeconds</c>) are fully built up
        /// for the shot.</summary>
        private static CapturePreset BuildMv1064UndertowLatchCheck()
        {
            const string outDir = @"C:\Dev\MaxVsTheWorlds-Images\_screens";
            const float pitch = 55f;
            const float distance = 3.5f;
            const float robotAheadDistance = 4f;
            const int maxAcquireFrames = 120;
            const int settleFramesAfterLatch = 30;
            const float probeRadiusMetres = 1.2f;   // AC3's own "within 1.2m of the robot"

            GameObject undertowGo = null;
            GameObject robotGo = null;
            Undertow undertow = null;
            int orangeRedPixels = -1;
            int probeRadiusPx = -1;

            IEnumerator Setup(Camera cam)
            {
                for (int i = 0; i < 4; i++) yield return null;   // let the self-installing systems dress the world first

                WeaponSystemState.ApplyWorldLoadout(WorldCatalog.IndexOf(WorldIds.Reef));   // World 3 -> UNDERTOW is the active primary
                DevMode.Enabled = true;
                DevMode.InfiniteEnergy = true;

                var playerGo = GameObject.FindGameObjectWithTag("Player");
                Vector3 focus = playerGo != null ? playerGo.transform.position : (CaptureDirector.OpenZoneCenter() ?? Vector3.zero);
                Vector3 aimDir = playerGo != null ? playerGo.transform.forward : Vector3.forward;
                aimDir.y = 0f;
                if (aimDir.sqrMagnitude < 0.01f) aimDir = Vector3.forward; else aimDir.Normalize();

                undertowGo = new GameObject("MV1064CaptureUndertow");
                undertowGo.transform.SetPositionAndRotation(focus, Quaternion.LookRotation(aimDir, Vector3.up));
                undertow = undertowGo.AddComponent<Undertow>();

                robotGo = BuildClusterRobot(EnemyKind.Rusher, focus + aimDir * robotAheadDistance);
                Physics.SyncTransforms();

                undertow.SetFiring(true);

                int frame = 0;
                while (!undertow.IsLatched && frame < maxAcquireFrames)
                {
                    yield return null;
                    frame++;
                }
                if (!undertow.IsLatched)
                    throw new CaptureAbortException($"Undertow never latched onto the probe robot within {maxAcquireFrames} frames");

                for (int i = 0; i < settleFramesAfterLatch; i++) yield return null;   // let the coils/sparks ease fully in and build up

                var rot = Quaternion.Euler(pitch, 0f, 0f);
                Vector3 camFocus = robotGo.transform.position + Vector3.up * 0.6f;
                cam.transform.SetPositionAndRotation(camFocus - rot * Vector3.forward * distance, rot);

                yield return null;
            }

            void Measure(Texture2D tex)
            {
                var cam = Camera.main;
                if (cam == null || robotGo == null) { orangeRedPixels = 0; return; }

                Vector3 centre = robotGo.transform.position + Vector3.up * 0.6f;
                Vector3 edge = centre + cam.transform.right * probeRadiusMetres;
                Vector3 cvp = cam.WorldToViewportPoint(centre);
                Vector3 evp = cam.WorldToViewportPoint(edge);
                int cx = Mathf.RoundToInt(cvp.x * tex.width);
                int cy = Mathf.RoundToInt(cvp.y * tex.height);
                int ex = Mathf.RoundToInt(evp.x * tex.width);
                int ey = Mathf.RoundToInt(evp.y * tex.height);
                float radiusPx = Mathf.Max(4f, Mathf.Sqrt((ex - cx) * (ex - cx) + (float)(ey - cy) * (ey - cy)));
                probeRadiusPx = Mathf.RoundToInt(radiusPx);

                // AC3: "hue 0-40deg, value >= 0.6" -- orange/red family, within probeRadiusMetres
                // (approximated as a screen-space circle at this fixed framing, the same box-around-a-
                // world-point idiom SampleMeanValue/SampleLuminanceStdDev use elsewhere in this file).
                int count = 0;
                int boxHalf = Mathf.CeilToInt(radiusPx);
                for (int dy = -boxHalf; dy <= boxHalf; dy++)
                {
                    int y = cy + dy;
                    if (y < 0 || y >= tex.height) continue;
                    for (int dx = -boxHalf; dx <= boxHalf; dx++)
                    {
                        int x = cx + dx;
                        if (x < 0 || x >= tex.width) continue;
                        if (dx * dx + dy * dy > radiusPx * radiusPx) continue;
                        Color.RGBToHSV(tex.GetPixel(x, y), out float h, out float s, out float v);
                        float deg = h * 360f;
                        if (deg <= 40f && v >= 0.6f) count++;
                    }
                }
                orangeRedPixels = count;
            }

            return new CapturePreset
            {
                Key = "mv1064undertowlatch",
                LogTag = "[MV1064Capture]",
                Flag = "-mv1064shot",
                ArmFile = "Temp/mv1064.arm",
                HeadlessMarker = "Temp/mv1064.headless",
                DoneFileName = "_mv1064_done.txt",
                Width = 1600,
                Height = 1000,
                OutputDirs = new[] { outDir },
                TimeoutSeconds = 90,
                BeforeSceneLoad = () =>
                {
                    // Same HomeScreen-modal-freezes-time dodge BuildMv758LppeSalvo/BuildMv616SentinelBeam
                    // use — without it, HomeScreen.Start() has no slot to resume and blocks on the
                    // pick-a-slot modal forever in an unattended capture.
                    SaveSystem.ActiveSlot = 0;
                },
                Shots = new List<CaptureShot> { new CaptureShot("MV-1064-undertow-latch", Setup, measure: Measure) },
                Cleanup = () =>
                {
                    if (undertowGo != null) Destroy(undertowGo);
                    if (robotGo != null) Destroy(robotGo);
                },
                ExtraReport = () =>
                    $"orange/red pixels within {probeRadiusMetres}m ({probeRadiusPx}px) of the latched robot: " +
                    $"{orangeRedPixels} (AC3 >= 300)\n",
            };
        }

        // ---- Mv1121UndertowBeamCheck (MV-1121 AC2) --------------------------------------------

        /// <summary>MV-1121 AC2: up to four captures of the refreshed UNDERTOW beam in World 3
        /// (<c>WorldIndex</c> seeded to 2, same idiom as <see cref="BuildMv1019ReefFloorCheck"/>) — free
        /// and searching, bending toward a candidate robot, locked on an ordinary robot, and locked on
        /// World 3's largest robot kind (<see cref="EnemyKind.Brute"/>, the biggest <c>BodyScale</c>/
        /// <c>ColliderRadius</c> among <see cref="EnemyArchetype"/>'s roster). Same synthetic-probe
        /// technique as <see cref="BuildMv1064UndertowLatchCheck"/> (a fresh <see cref="Undertow"/> with
        /// no <see cref="PlayerController"/> aim source, driven by real <c>Update()</c> frames in a real
        /// Play session) so the four states are deterministic rather than dependent on where World 3's
        /// own live roster happens to be standing.</summary>
        private static CapturePreset BuildMv1121UndertowBeamCheck()
        {
            const string outDir = @"C:\Dev\MaxVsTheWorlds-Images\_screens";
            const float pitch = 55f;
            const float distance = 6f;
            const int maxWaitFrames = 180;

            GameObject undertowGo = null;
            Undertow undertow = null;
            GameObject ordinaryGo = null;
            GameObject bigGo = null;
            Vector3 origin = Vector3.zero;
            Vector3 aimDir = Vector3.forward;

            IEnumerator Prepare(Camera cam)
            {
                for (int i = 0; i < 4; i++) yield return null;   // let the self-installing systems dress the world first

                // PauseSpawns (BeforeSceneLoad) only stops NEW spawns -- World 3's own area-accumulation
                // pass can already have placed a robot or two before this coroutine ever runs, and the
                // probe's own candidate search would happily latch onto one of those instead of the
                // synthetic robots this preset places on purpose. Clear the board first.
                foreach (var stray in FindObjectsByType<RobotEnemy>(FindObjectsSortMode.None))
                    if (stray != null) Destroy(stray.gameObject);

                WeaponSystemState.ApplyWorldLoadout(WorldCatalog.IndexOf(WorldIds.Reef));   // World 3 -> UNDERTOW is the active primary
                DevMode.Enabled = true;
                DevMode.InfiniteEnergy = true;

                // The largest OPEN zone on the loaded map, not the real player's own spawn point --
                // World 3's real level geometry (walls, cover, hydroponic beds) sits close enough to
                // Max's own spawn that a robot placed a few metres off-angle from it can clip LineOfSight/
                // CombatLevel checks the real seek logic depends on. An open zone keeps this probe's own
                // candidate search geometry clean regardless of which area the map happens to open into.
                var playerGo = GameObject.FindGameObjectWithTag("Player");
                origin = CaptureDirector.OpenZoneCenter() ?? (playerGo != null ? playerGo.transform.position : Vector3.zero);
                aimDir = playerGo != null ? playerGo.transform.forward : Vector3.forward;
                aimDir.y = 0f;
                aimDir = aimDir.sqrMagnitude > 0.01f ? aimDir.normalized : Vector3.forward;

                undertowGo = new GameObject("MV1121CaptureUndertow");
                undertowGo.transform.SetPositionAndRotation(origin, Quaternion.LookRotation(aimDir, Vector3.up));
                undertow = undertowGo.AddComponent<Undertow>();
                undertow.SetFiring(true);
            }

            void FrameOn(Camera cam, Vector3 focus)
            {
                var rot = Quaternion.Euler(pitch, 0f, 0f);
                cam.transform.SetPositionAndRotation(focus - rot * Vector3.forward * distance, rot);
            }

            IEnumerator FreeShot(Camera cam)
            {
                for (int i = 0; i < 60; i++) yield return null;   // let the free-aim sway settle into its own rhythm
                FrameOn(cam, origin + aimDir * (undertow.Range * 0.5f));
                for (int i = 0; i < 2; i++) yield return null;
            }

            IEnumerator BendingShot(Camera cam)
            {
                Vector3 dir = Quaternion.AngleAxis(30f, Vector3.up) * aimDir;
                Vector3 pos = origin + dir * 6f;
                ordinaryGo = BuildClusterRobot(EnemyKind.Rusher, pos);
                Physics.SyncTransforms();

                for (int i = 0; i < 10 && !undertow.IsLatched; i++) yield return null;   // bending, not yet latched
                if (undertow.IsLatched)
                    throw new CaptureAbortException("the tip latched before the bending shot could be framed -- tighten the frame budget");

                FrameOn(cam, ordinaryGo.transform.position);
                for (int i = 0; i < 2; i++) yield return null;
            }

            IEnumerator LockedOrdinaryShot(Camera cam)
            {
                int frame = 0;
                while (!undertow.IsLatched && frame < maxWaitFrames) { yield return null; frame++; }
                if (!undertow.IsLatched)
                    throw new CaptureAbortException("the tip never latched onto the ordinary robot");
                for (int i = 0; i < 20; i++) yield return null;   // let the ring/coils ease fully in

                FrameOn(cam, ordinaryGo.transform.position + Vector3.up * 0.6f);
                for (int i = 0; i < 2; i++) yield return null;
            }

            IEnumerator LockedBigShot(Camera cam)
            {
                if (ordinaryGo != null) { Destroy(ordinaryGo); ordinaryGo = null; }
                for (int i = 0; i < 10; i++) yield return null;   // let the dropped latch vanish

                foreach (var stray in FindObjectsByType<RobotEnemy>(FindObjectsSortMode.None))
                    if (stray != null) Destroy(stray.gameObject);

                Vector3 pos = origin + aimDir * 6f;
                bigGo = BuildClusterRobot(EnemyKind.Brute, pos);
                Physics.SyncTransforms();

                int frame = 0;
                while (!undertow.IsLatched && frame < maxWaitFrames) { yield return null; frame++; }
                if (!undertow.IsLatched)
                    throw new CaptureAbortException("the tip never latched onto the big robot");
                for (int i = 0; i < 20; i++) yield return null;   // let the ring/coils ease fully in, sized to the bigger body

                FrameOn(cam, bigGo.transform.position + Vector3.up * 0.9f);
                for (int i = 0; i < 2; i++) yield return null;
            }

            return new CapturePreset
            {
                Key = "mv1121undertowbeam",
                LogTag = "[MV1121Capture]",
                Flag = "-mv1121shot",
                ArmFile = "Temp/mv1121.arm",
                HeadlessMarker = "Temp/mv1121.headless",
                DoneFileName = "_mv1121_done.txt",
                Width = 1600,
                Height = 1000,
                OutputDirs = new[] { outDir },
                TimeoutSeconds = 120,
                BeforeSceneLoad = () =>
                {
                    // Same WorldIndex seeding idiom as BuildMv1019ReefFloorCheck.
                    SaveSlotData data = SaveSystem.Load(0);
                    data.WorldIndex = WorldCatalog.IndexOf(WorldIds.Reef);
                    SaveSystem.Save(0, data);
                    SaveSystem.ActiveSlot = 0;
                    // Set from frame 0 (before the scene even loads) so World 3's own live roster never
                    // gets a chance to spawn and contest the synthetic probe's candidate search.
                    DevMode.Enabled = true;
                    DevMode.PauseSpawns = true;
                },
                Prepare = Prepare,
                Shots = new List<CaptureShot>
                {
                    new CaptureShot("MV-1121-free", FreeShot),
                    new CaptureShot("MV-1121-bending", BendingShot),
                    new CaptureShot("MV-1121-locked-ordinary", LockedOrdinaryShot),
                    new CaptureShot("MV-1121-locked-big", LockedBigShot),
                },
                Cleanup = () =>
                {
                    if (undertowGo != null) Destroy(undertowGo);
                    if (ordinaryGo != null) Destroy(ordinaryGo);
                    if (bigGo != null) Destroy(bigGo);
                },
            };
        }

        // ---- Mv1097ShedLaserBeamCheck (MV-1097 AC2) -------------------------------------------

        /// <summary>MV-1097 AC2: one capture of a shed Laser fitting mid-beam, World 1. Builds a
        /// synthetic <see cref="MowerHutch"/> + Laser <see cref="ShedFitting"/> directly in the loaded
        /// level's own largest open zone (same "spawn it fresh" technique
        /// <see cref="BuildMv1121UndertowBeamCheck"/> uses for UNDERTOW, same CharacterController/
        /// Awake-by-reflection recipe <c>Mv912ShedDamagesSentinelsTests.BuildMobileShed</c> uses) rather
        /// than hunting a specific pre-authored shed's own corner turret — the fix being evidenced lives
        /// in the fitting/rig, not in any one shed's placement, and a synthetic fitting gives a
        /// deterministic frame with no real-level line-of-sight risk. The real <see cref="PlayerController"/>
        /// is moved into range so the fitting's own real <c>Update()</c> loop drives the attack exactly as
        /// it would in a live level; the shot is framed once <see cref="ShedFitting.LaserBeamLineForTests"/>
        /// reports the Beam-phase full width.</summary>
        private static CapturePreset BuildMv1097ShedLaserBeamCheck()
        {
            const string outDir = @"C:\Dev\MaxVsTheWorlds-Images\_screens";
            const float distance = 6f;
            const int maxWaitFrames = 400;

            GameObject hutchGo = null;
            ShedFitting fitting = null;
            PlayerController player = null;
            Vector3 originalMaxPos = Vector3.zero;

            IEnumerator Prepare(Camera cam)
            {
                for (int i = 0; i < 6; i++) yield return null;   // let World 1's own build finish

                player = FindFirstObjectByType<PlayerController>();
                if (player == null) throw new CaptureAbortException("World 1 built no PlayerController to shoot");
                originalMaxPos = player.transform.position;

                Vector3 origin = CaptureDirector.OpenZoneCenter() ?? player.transform.position;

                hutchGo = new GameObject("MV1097CaptureHutch");
                hutchGo.transform.position = origin;
                hutchGo.transform.localScale = new Vector3(2.25f, 1.5f, 2.25f);   // MV-541's shed footprint
                var strayCol = hutchGo.GetComponent<BoxCollider>();
                if (strayCol != null) Destroy(strayCol);
                var cc = hutchGo.AddComponent<CharacterController>();
                cc.center = Vector3.zero;
                cc.height = 1f;
                cc.radius = 0.5f;
                var hutch = hutchGo.AddComponent<MowerHutch>();
                typeof(MowerHutch).GetMethod("Awake", BindingFlags.NonPublic | BindingFlags.Instance)
                    .Invoke(hutch, null);

                var fittingGo = new GameObject("MV1097CaptureFitting");
                fittingGo.transform.SetParent(hutchGo.transform, worldPositionStays: false);
                fittingGo.transform.localPosition = new Vector3(0f, 0.5f, 0f);
                fittingGo.transform.localScale = Vector3.one * 0.5f;   // ShedFitting's own FittingSize
                fitting = fittingGo.AddComponent<ShedFitting>();
                fitting.Bind(hutch, ShedFittingKind.Laser);

                player.transform.position = origin + Vector3.forward * 5f;
                Physics.SyncTransforms();

                int frame = 0;
                LineRenderer line = null;
                while (frame < maxWaitFrames)
                {
                    line ??= fitting.LaserBeamLineForTests;
                    if (line != null && line.enabled && line.widthMultiplier >= 0.18f) break;
                    yield return null;
                    frame++;
                }
                if (fitting.LaserBeamLineForTests == null || !fitting.LaserBeamLineForTests.enabled ||
                    fitting.LaserBeamLineForTests.widthMultiplier < 0.18f)
                    throw new CaptureAbortException("the synthetic laser fitting never reached Beam phase within the capture's frame budget");

                // A pitch-only FrameOn (every other preset's idiom) foreshortens this specific shot to a
                // near-invisible hairline whenever the locked beam direction happens to point roughly
                // along the camera's own forward axis -- framed broadside instead, off the resolved
                // LockedBeamDirectionForTests, so the beam reads as a glowing bar regardless of which
                // way the synthetic fitting happened to be facing when Beam locked.
                Vector3 beamDir = fitting.LockedBeamDirectionForTests;
                Vector3 side = Vector3.Cross(Vector3.up, beamDir);
                side = side.sqrMagnitude > 0.01f ? side.normalized : Vector3.right;
                Vector3 focus = fittingGo.transform.position + beamDir * 2.5f + Vector3.up * 0.4f;
                Vector3 camPos = focus + side * distance + Vector3.up * (distance * 0.6f);
                cam.transform.SetPositionAndRotation(camPos, Quaternion.LookRotation((focus - camPos).normalized, Vector3.up));
                for (int i = 0; i < 2; i++) yield return null;
            }

            return new CapturePreset
            {
                Key = "mv1097shedlaser",
                LogTag = "[MV1097Capture]",
                Flag = "-mv1097shot",
                ArmFile = "Temp/mv1097.arm",
                HeadlessMarker = "Temp/mv1097.headless",
                DoneFileName = "_mv1097_done.txt",
                Width = 1600,
                Height = 1000,
                OutputDirs = new[] { outDir },
                TimeoutSeconds = 90,
                BeforeSceneLoad = () =>
                {
                    SaveSlotData data = SaveSystem.Load(0);
                    data.WorldIndex = 0;   // World 1
                    SaveSystem.Save(0, data);
                    SaveSystem.ActiveSlot = 0;
                    DevMode.Enabled = true;
                    DevMode.PauseSpawns = true;
                },
                Prepare = Prepare,
                Shots = new List<CaptureShot> { new CaptureShot("MV-1097", NoSetup) },
                Cleanup = () =>
                {
                    if (hutchGo != null) Destroy(hutchGo);
                    if (player != null) player.transform.position = originalMaxPos;
                },
            };
        }

        // ---- MV750DressingCheck (MV-750 AC3) --------------------------------------------------

        /// <summary>Same boot/frame idiom as <see cref="BuildMv742StormdrainCheck"/> — World 2's real
        /// shipped config, Max's own spawn in area a1 (Outfall Steps), the fixed rig's own angle — shot
        /// fresh under this ticket's own key so scoping the garden dressing to World 1
        /// (<see cref="MapData.WantsGardenDressing"/>) doesn't overwrite MV-742's own evidence file.</summary>
        private static CapturePreset BuildMv750DressingCheck()
        {
            const string outDir = @"C:\Dev\MaxVsTheWorlds-Images\_screens";

            IEnumerator Prepare(Camera cam)
            {
                for (int i = 0; i < 6; i++) yield return null;   // let BackyardPath.Awake + WorldMaterials finish

                var player = FindFirstObjectByType<PlayerController>();
                if (player == null) throw new CaptureAbortException("World 2 built no PlayerController to shoot");

                var rig = FindFirstObjectByType<FixedAngleCameraRig>();
                float pitch = rig != null ? rig.Pitch : 60f;
                float distance = rig != null ? rig.Distance : 20f;

                Vector3 focus = player.transform.position + Vector3.up * 1f;
                var rot = Quaternion.Euler(pitch, 0f, 0f);
                cam.transform.SetPositionAndRotation(focus - rot * Vector3.forward * distance, rot);
                for (int i = 0; i < 3; i++) yield return null;
            }

            return new CapturePreset
            {
                Key = "mv750dressing",
                LogTag = "[MV750Capture]",
                Flag = "-mv750shot",
                ArmFile = "Temp/mv750.arm",
                HeadlessMarker = "Temp/mv750.headless",
                DoneFileName = "_mv750_done.txt",
                Width = 1600,
                Height = 1000,
                OutputDirs = new[] { outDir },
                TimeoutSeconds = 90,
                BeforeSceneLoad = () =>
                {
                    // Same WorldIndex seeding as BuildMv742StormdrainCheck/BuildMv738SludgeCheck.
                    SaveSlotData data = SaveSystem.Load(0);
                    data.WorldIndex = WorldCatalog.IndexOf(WorldIds.Stormdrain);
                    SaveSystem.Save(0, data);
                    SaveSystem.ActiveSlot = 0;
                },
                Prepare = Prepare,
                Shots = new List<CaptureShot> { new CaptureShot("MV-750-dressing-fixed", NoSetup) },
            };
        }

        // ---- Mv754LightCheck (MV-754 AC4) -----------------------------------------------------

        /// <summary>Same boot/frame idiom as <see cref="BuildMv742StormdrainCheck"/> — World 2's real
        /// shipped config, Max's own spawn, the fixed rig's own angle — shot fresh under this ticket's
        /// own key so re-lighting the drain (MV-754) has its own before/after evidence rather than
        /// overwriting MV-742's file.</summary>
        private static CapturePreset BuildMv754LightCheck()
        {
            const string outDir = @"C:\Dev\MaxVsTheWorlds-Images\_screens";

            IEnumerator Prepare(Camera cam)
            {
                for (int i = 0; i < 6; i++) yield return null;   // let BackyardPath.Awake + WorldMaterials finish

                var player = FindFirstObjectByType<PlayerController>();
                if (player == null) throw new CaptureAbortException("World 2 built no PlayerController to shoot");

                var rig = FindFirstObjectByType<FixedAngleCameraRig>();
                float pitch = rig != null ? rig.Pitch : 60f;
                float distance = rig != null ? rig.Distance : 20f;

                Vector3 focus = player.transform.position + Vector3.up * 1f;
                var rot = Quaternion.Euler(pitch, 0f, 0f);
                cam.transform.SetPositionAndRotation(focus - rot * Vector3.forward * distance, rot);
                for (int i = 0; i < 3; i++) yield return null;
            }

            return new CapturePreset
            {
                Key = "mv-w2-light",
                LogTag = "[MV754Capture]",
                Flag = "-mv754shot",
                ArmFile = "Temp/mv754.arm",
                HeadlessMarker = "Temp/mv754.headless",
                DoneFileName = "_mv754_done.txt",
                Width = 1600,
                Height = 1000,
                OutputDirs = new[] { outDir },
                TimeoutSeconds = 90,
                BeforeSceneLoad = () =>
                {
                    // Same WorldIndex seeding as BuildMv742StormdrainCheck/BuildMv738SludgeCheck.
                    SaveSlotData data = SaveSystem.Load(0);
                    data.WorldIndex = WorldCatalog.IndexOf(WorldIds.Stormdrain);
                    SaveSystem.Save(0, data);
                    SaveSystem.ActiveSlot = 0;
                },
                Prepare = Prepare,
                Shots = new List<CaptureShot> { new CaptureShot("MV-754-w2-light", NoSetup) },
            };
        }

        // ---- Mv755StormdrainDressingCheck (MV-755 AC7) ----------------------------------------

        /// <summary>Same boot/frame idiom as <see cref="BuildMv742StormdrainCheck"/> — World 2's real
        /// shipped config, Max's own spawn, the fixed rig's own angle — shot fresh under this ticket's
        /// own key so the Stormdrain kit (MV-755: kerbs, pipe banks, lamps, dressed cover, sludge
        /// chevrons) has its own before/after evidence rather than overwriting MV-742's bare-palette
        /// file.</summary>
        private static CapturePreset BuildMv755StormdrainDressingCheck()
        {
            const string outDir = @"C:\Dev\MaxVsTheWorlds-Images\_screens";

            IEnumerator Prepare(Camera cam)
            {
                for (int i = 0; i < 6; i++) yield return null;   // let BackyardPath.Awake + WorldMaterials finish

                var player = FindFirstObjectByType<PlayerController>();
                if (player == null) throw new CaptureAbortException("World 2 built no PlayerController to shoot");

                var rig = FindFirstObjectByType<FixedAngleCameraRig>();
                float pitch = rig != null ? rig.Pitch : 60f;
                float distance = rig != null ? rig.Distance : 20f;

                Vector3 focus = player.transform.position + Vector3.up * 1f;
                var rot = Quaternion.Euler(pitch, 0f, 0f);
                cam.transform.SetPositionAndRotation(focus - rot * Vector3.forward * distance, rot);
                for (int i = 0; i < 3; i++) yield return null;
            }

            // MV-791: the whole point of sinking the floor away from the bays is that the camera can
            // move without the depth buffer's pick between two coplanar surfaces changing frame to
            // frame — so the second frame's own setup is a lateral translation, not a state change, and
            // the pass/fail read is "the same surface visible in both", not any pixel measurement.
            IEnumerator TranslateCamera2m(Camera cam)
            {
                cam.transform.position += cam.transform.right * 2f;
                for (int i = 0; i < 3; i++) yield return null;
            }

            return new CapturePreset
            {
                Key = "mv-w2-kit",
                LogTag = "[MV755Capture]",
                Flag = "-mv755shot",
                ArmFile = "Temp/mv755.arm",
                HeadlessMarker = "Temp/mv755.headless",
                DoneFileName = "_mv755_done.txt",
                Width = 1600,
                Height = 1000,
                OutputDirs = new[] { outDir },
                TimeoutSeconds = 90,
                BeforeSceneLoad = () =>
                {
                    // Same WorldIndex seeding as BuildMv742StormdrainCheck/BuildMv738SludgeCheck.
                    SaveSlotData data = SaveSystem.Load(0);
                    data.WorldIndex = WorldCatalog.IndexOf(WorldIds.Stormdrain);
                    SaveSystem.Save(0, data);
                    SaveSystem.ActiveSlot = 0;
                },
                Prepare = Prepare,
                Shots = new List<CaptureShot>
                {
                    new CaptureShot("MV-755-stormdrain-kit", NoSetup),
                    // MV-791: same rig, camera translated 2 m sideways — the floor/bay depth fix's own
                    // evidence that no surface's visibility flips between the two frames.
                    new CaptureShot("MV-791-floor-depth-shifted", TranslateCamera2m),
                },
                // MV-782: FrameContrastGate (MV-777) existed only as a pure function proven against a
                // checked-in fixture and a synthetic texture in EditMode — nothing ever ran it against a
                // frame this preset actually produced, so a real regression (this ticket's own fog
                // defect) shipped straight past it. Loading the shot back in and logging the gate's own
                // figures into the done-report is the fix: diagnostic only (this never blocks
                // cc-verify, which doesn't run this preset), but it means the next World 2 visual
                // ticket has real numbers to quote instead of none. Same 40%-width skybox-wedge crop
                // MV777FrameContrastTests already applies to this exact preset's own captures.
                ExtraReport = () =>
                {
                    string path = Path.Combine(outDir, "MV-755-stormdrain-kit.png");
                    if (!File.Exists(path)) return "FrameContrastGate: capture file missing\n";

                    var full = new Texture2D(2, 2, TextureFormat.RGB24, false);
                    Texture2D playArea = null;
                    try
                    {
                        if (!ImageConversion.LoadImage(full, File.ReadAllBytes(path)))
                            return "FrameContrastGate: could not decode capture\n";

                        int cropX0 = Mathf.RoundToInt(full.width * 0.40f);
                        int cropWidth = full.width - cropX0;
                        playArea = new Texture2D(cropWidth, full.height, TextureFormat.RGB24, false);
                        playArea.SetPixels(full.GetPixels(cropX0, 0, cropWidth, full.height));
                        playArea.Apply();

                        FrameContrastGate.Result result = FrameContrastGate.Check(playArea);
                        return $"FrameContrastGate: {result}\n";
                    }
                    finally
                    {
                        Destroy(full);
                        if (playArea != null) Destroy(playArea);
                    }
                },
            };
        }

        // ---- MV758LppeSalvo (MV-758) ----------------------------------------------------------

        /// <summary>Puts a standalone <see cref="PulseLaser"/>'s muzzle flash and impact/Shock beat on
        /// screen together for one representative frame, via the same real production calls
        /// <c>FireTick()</c>/<c>RegisterHit()</c> make (a real <c>FireTick()</c> invocation for the
        /// muzzle, the same public <c>LppeVfx.Impact()</c> for the impact/Shock beat) — not a scripted
        /// VFX call, but also not a wait on <see cref="SeekerPulse"/>'s own autonomous fire-and-lock
        /// loop, which proved non-deterministic and slow against World 2's still-spawning roster (see
        /// the method body comment). <c>Mv758LppeVfxTests</c> is what proves each call actually fires
        /// off the real path; this preset only needs to frame the result.</summary>
        private static CapturePreset BuildMv758LppeSalvo()
        {
            const string outDir = @"C:\Dev\MaxVsTheWorlds-Images\_screens";
            const float pitch = 60f;
            const float distance = 4.5f;

            FieldInfo pulseLaserVfxField =
                typeof(PulseLaser).GetField("_vfx", BindingFlags.NonPublic | BindingFlags.Instance);
            FieldInfo[] burstFields = typeof(LppeVfx).GetFields(BindingFlags.NonPublic | BindingFlags.Instance);
            MethodInfo fireTickMethod =
                typeof(PulseLaser).GetMethod("FireTick", BindingFlags.NonPublic | BindingFlags.Instance);

            GameObject laserGo = null;
            GameObject targetGo = null;

            IEnumerator Setup(Camera cam)
            {
                // Deliberately NOT waiting on SeekerPulse's own autonomous fire-and-lock loop here:
                // World 2's still-spawning roster (dozens of robots sharing RobotEnemy.Active) made
                // target acquisition non-deterministic, and the multi-second real-world wait for
                // several 0.22s-cadence pulses to land made this preset fragile under the same
                // frame-time spikes cc-verify's own gate records during scene load. The muzzle flash
                // (via a single real FireTick() call) and the impact/Shock beat (via the same public
                // Impact() RegisterHit calls) are each individually proven by the EditMode tests
                // (Mv758LppeVfxTests) to fire off the real production path — this preset only needs to
                // put them on screen together for one representative frame, fast and deterministically.
                for (int i = 0; i < 4; i++) yield return null;   // let the self-installing systems dress the world first

                var playerGo = GameObject.FindGameObjectWithTag("Player");
                Vector3 focus = playerGo != null ? playerGo.transform.position : (CaptureDirector.OpenZoneCenter() ?? Vector3.zero);
                Vector3 aimDir = playerGo != null ? playerGo.transform.forward : Vector3.forward;
                aimDir.y = 0f;
                if (aimDir.sqrMagnitude < 0.01f) aimDir = Vector3.forward; else aimDir.Normalize();

                Vector3 laserPos = focus;
                Vector3 targetPos = focus + aimDir * 4f;
                laserGo = new GameObject("MV758CaptureLaser");
                laserGo.transform.SetPositionAndRotation(laserPos,
                    Quaternion.LookRotation(aimDir, Vector3.up));
                PulseLaser laser = laserGo.AddComponent<PulseLaser>();

                targetGo = BuildClusterRobot(EnemyKind.Bruiser, targetPos);
                Physics.SyncTransforms();

                var rot = Quaternion.Euler(pitch, 0f, 0f);
                Vector3 camFocus = targetPos + Vector3.up * 0.6f;
                cam.transform.SetPositionAndRotation(camFocus - rot * Vector3.forward * distance, rot);

                var vfx = (LppeVfx)pulseLaserVfxField.GetValue(laser);
                foreach (var field in burstFields)
                {
                    var burst = field.GetValue(vfx) as VfxBurst;
                    if (burst == null || burst.GameObject == null) continue;
                    var m = burst.GameObject.GetComponent<ParticleSystem>().main;
                    m.cullingMode = ParticleSystemCullingMode.AlwaysSimulate;
                }

                fireTickMethod.Invoke(laser, null);   // real FireTick() -> real Muzzle() call
                yield return null;

                Vector3 impactPoint = targetGo.transform.position + Vector3.up * 0.6f;
                vfx.Impact(impactPoint, 9f, isShockHit: false);   // same public Impact() RegisterHit calls
                yield return null;
                vfx.Impact(impactPoint, 9f, isShockHit: true);    // the Shock-carrying 4th-hit beat

                if (vfx.MuzzleFlashEmitCount < 1)
                    throw new CaptureAbortException("FireTick did not produce a muzzle flash");

                for (int settle = 0; settle < 2; settle++) yield return null;
            }

            return new CapturePreset
            {
                Key = "mv758lppesalvo",
                LogTag = "[MV758Capture]",
                Flag = "-mv758shot",
                ArmFile = "Temp/mv758.arm",
                HeadlessMarker = "Temp/mv758.headless",
                DoneFileName = "_mv758_done.txt",
                Width = 1600,
                Height = 1000,
                OutputDirs = new[] { outDir },
                TimeoutSeconds = 90,
                BeforeSceneLoad = () =>
                {
                    // Same HomeScreen-modal-freezes-time dodge BuildMv616SentinelBeam uses.
                    SaveSystem.ActiveSlot = 0;
                },
                Shots = new List<CaptureShot> { new CaptureShot("MV-758", Setup) },
                Cleanup = () =>
                {
                    if (laserGo != null) Destroy(laserGo);
                    if (targetGo != null) Destroy(targetGo);
                },
            };
        }

        // ---- Mv759GateDoorsCheck (MV-759 AC6) --------------------------------------------------

        /// <summary>Before/after evidence for the World 2 gate re-skin (MV-759): the same World-2-real-
        /// config boot idiom as <see cref="BuildMv755StormdrainDressingCheck"/>, framed on a specific,
        /// ordinary-sized doorway gate ("g9" in the shipped map — 3.8 x 1.5 x 0.64, well clear of the
        /// player's own spawn point) rather than whichever gate <c>FindFirstObjectByType</c> happens to
        /// return first, which is unstable run to run and, for an 11.8 m-wide boss gate or a gate right
        /// next to Max's own spawn, framed nothing recognisable at this preset's distance. Shot 1 is the
        /// gate as <see cref="BackyardPath"/> left it (closed, ring + double doors shut); shot 2 calls
        /// the same public <see cref="AreaGate.ForceOpen"/> every other gate test/preset uses and then
        /// waits out real frames (this preset runs inside an actual Play session, so
        /// <c>Time.deltaTime</c> ticks for real) well past the 0.45 s slide, so the doors are caught
        /// fully open, not mid-slide.</summary>
        private static CapturePreset BuildMv759GateDoorsCheck()
        {
            const string outDir = @"C:\Dev\MaxVsTheWorlds-Images\_screens";
            const string gateId = "g9";   // an ordinary doorway gate well away from the player's spawn point
            // A shallow, near-frontal pitch on purpose, not this game's ~72 deg in-game rig angle: the
            // shipped map's gates are short (~1.5 m) and wide, so the production top-down angle
            // forecloses almost the entire ring/door face behind the near wall crest — a design-review
            // framing, the same departure BuildMv758LppeSalvo's own close-up angle already takes from
            // the rig.
            const float pitch = 14f;
            const float distance = 5.5f;

            AreaGate gate = null;

            IEnumerator Prepare(Camera cam)
            {
                for (int i = 0; i < 6; i++) yield return null;   // let BackyardPath.Awake + the World 2 gate skin pass finish

                GameObject gateGo = GameObject.Find(gateId);
                gate = gateGo != null ? gateGo.GetComponent<AreaGate>() : null;
                if (gate == null) gate = FindFirstObjectByType<AreaGate>();
                if (gate == null) throw new CaptureAbortException("World 2 built no AreaGate to shoot");

                // Out of frame, not out of the scene: Max's own spawn sits close enough to some gates
                // that the camera ended up looking straight into his own head model (caught during this
                // ticket's own QA pass) — nothing downstream of Awake needs him active for a single
                // still frame.
                var playerGo = GameObject.FindGameObjectWithTag("Player");
                if (playerGo != null) playerGo.SetActive(false);

                // Faces the gate's own FRONT (its local forward), not a fixed world axis — a gate on an
                // E/W wall is spun 90 deg by MapRuntime.BuildAreaGate, so a fixed approach direction
                // would view half the gates in the map edge-on instead of framing the ring.
                Vector3 approach = gate.transform.forward;
                if (approach.sqrMagnitude < 0.01f) approach = Vector3.forward;
                approach.Normalize();

                Vector3 focus = gate.transform.position + Vector3.up * 0.15f;
                Quaternion facing = Quaternion.LookRotation(approach, Vector3.up) * Quaternion.Euler(pitch, 0f, 0f);
                cam.transform.SetPositionAndRotation(focus - facing * Vector3.forward * distance, facing);
                for (int i = 0; i < 3; i++) yield return null;
            }

            IEnumerator OpenGate(Camera cam)
            {
                gate.ForceOpen();
                for (int i = 0; i < 40; i++) yield return null;   // >> 0.45s slide at the project's 60fps target
            }

            return new CapturePreset
            {
                Key = "mv-w2-gate-doors",
                LogTag = "[MV759Capture]",
                Flag = "-mv759shot",
                ArmFile = "Temp/mv759.arm",
                HeadlessMarker = "Temp/mv759.headless",
                DoneFileName = "_mv759_done.txt",
                Width = 1600,
                Height = 1000,
                OutputDirs = new[] { outDir },
                TimeoutSeconds = 90,
                BeforeSceneLoad = () =>
                {
                    // Same WorldIndex seeding as BuildMv742StormdrainCheck/BuildMv755StormdrainDressingCheck.
                    SaveSlotData data = SaveSystem.Load(0);
                    data.WorldIndex = WorldCatalog.IndexOf(WorldIds.Stormdrain);
                    SaveSystem.Save(0, data);
                    SaveSystem.ActiveSlot = 0;
                },
                Prepare = Prepare,
                Shots = new List<CaptureShot>
                {
                    new CaptureShot("MV-759-gate-closed", NoSetup),
                    new CaptureShot("MV-759-gate-open", OpenGate),
                },
            };
        }

        // ---- MV770RocketSalvo (MV-770) --------------------------------------------------------

        /// <summary>Frames a stand-in <see cref="ShoulderRack"/> firing a real, auto-triggered salvo at
        /// a live target robot — proof the staggered launch (MV-770: three rockets over a 0.24s window,
        /// not one same-frame burst) and the rescaled body/nose/fins/exhaust are what actually lands on
        /// screen, not a description of them. Same stand-in-emitter idiom
        /// <see cref="BuildMv758LppeSalvo"/> uses (a fresh GameObject, not the real Player-tagged Max) —
        /// sidesteps the real Max's own camera rig/nameplate/HUD entanglement entirely, since this
        /// preset only needs the rack's own real firing/timing path on screen, not Max himself. Same
        /// "set the RIG state directly, don't drive the whole morph choreography" shortcut
        /// <c>MV768WeaponNodesAreWiredTests.AssertCluster</c> uses in EditMode.</summary>
        private static CapturePreset BuildMv770RocketSalvo()
        {
            const string outDir = @"C:\Dev\MaxVsTheWorlds-Images\_screens";
            // Near-top-down rather than the game's own ~60 deg rig angle — a design-review framing,
            // the same departure BuildMv759GateDoorsCheck's own close-up angle already takes from the
            // rig, and one that can never show sky/horizon by construction (this ticket's own capture
            // pass burned several iterations on a horizon-line artifact at pitch 60 whose actual cause
            // was never pinned down; looking straight down sidesteps the whole class of bug).
            const float pitch = 88f;
            const float distance = 8f;
            // Just past two of the three staggered launches (0s/0.12s/0.24s spacing) — enough for
            // multiple rockets to be visibly in flight at once without waiting out the third.
            const float settleSeconds = 0.16f;
            const float maxWaitSeconds = 3f; // >> the rack's own 1.8s base reload window

            GameObject rackGo = null;
            GameObject targetGo = null;

            IEnumerator Setup(Camera cam)
            {
                for (int i = 0; i < 4; i++) yield return null;   // let the self-installing systems dress the world first

                var hud = FindFirstObjectByType<HudController>();
                if (hud != null) hud.gameObject.SetActive(false);

                // Out of frame, not out of the scene: the REAL Max's always-on nameplate/health bar
                // otherwise sits right on top of the stand-in rack and dominates the shot (caught during
                // this ticket's own capture pass). Same "hide the real Max for a single still frame"
                // idiom BuildMv759GateDoorsCheck already uses.
                var playerGo = GameObject.FindGameObjectWithTag("Player");
                if (playerGo != null) playerGo.SetActive(false);

                // The largest open room on the map. Vector3.left, not Max's own spawn facing (world
                // +Z) — the same direction BuildWaterGroundTrail/BuildMv617WaterReach/BuildMv674TeleportCrackle
                // all deliberately fire/blink toward, specifically because the Entry room's own
                // fences/hedges sit directly in front of Max's default spawn facing and clipped straight
                // through an earlier version of this capture (caught during this ticket's own pass).
                Vector3 focus = CaptureDirector.OpenZoneCenter() ?? Vector3.zero;
                Vector3 aimDir = Vector3.left;

                rackGo = new GameObject("MV770CaptureRack");
                rackGo.transform.SetPositionAndRotation(focus, Quaternion.LookRotation(aimDir, Vector3.up));
                rackGo.AddComponent<CharacterController>();
                rackGo.AddComponent<ShoulderRack>();

                Vector3 targetPos = focus + aimDir * 6f;
                targetGo = BuildClusterRobot(EnemyKind.Rusher, targetPos);
                Physics.SyncTransforms();

                float waitStart = Time.unscaledTime;
                while (PlayerRocket.Active.Count < 1 && Time.unscaledTime - waitStart < maxWaitSeconds) yield return null;
                if (PlayerRocket.Active.Count < 1)
                    throw new CaptureAbortException("the Shoulder Rack never fired a salvo within the capture window");

                float firstLaunchAt = Time.unscaledTime;
                while (Time.unscaledTime - firstLaunchAt < settleSeconds) yield return null;

                // Framed on the midpoint between rack and target — same "frame the pair, not just one
                // end" recipe BuildMv616SentinelBeam uses for its own beam-between-two-actors shot.
                var rot = Quaternion.Euler(pitch, 0f, 0f);
                Vector3 camFocus = Vector3.Lerp(focus, targetPos, 0.5f) + Vector3.up * 0.6f;
                cam.transform.SetPositionAndRotation(camFocus - rot * Vector3.forward * distance, rot);

                yield return null;
            }

            return new CapturePreset
            {
                Key = "mv770rocketsalvo",
                LogTag = "[MV770Capture]",
                Flag = "-mv770shot",
                ArmFile = "Temp/mv770.arm",
                HeadlessMarker = "Temp/mv770.headless",
                DoneFileName = "_mv770_done.txt",
                Width = 1600,
                Height = 1000,
                OutputDirs = new[] { outDir },
                TimeoutSeconds = 90,
                BeforeSceneLoad = () =>
                {
                    // Same HomeScreen-modal-freezes-time dodge BuildMv616SentinelBeam uses.
                    SaveSystem.ActiveSlot = 0;
                    RigBoard.UseWorld(WorldCatalog.IndexOf(WorldIds.Stormdrain));   // s_rkt/s_sal live only on rig_board.world2.json
                    WeaponSystemState.SecondaryKind = SecondaryKind.ShoulderRack;
                    RigState.RestoreSnapshot(new Dictionary<string, int> { { "s_rkt", 1 }, { "s_sal", 3 } },
                        new[] { "SECONDARY" });
                    PickupWallet.SetPowerCellSecondary(3);
                },
                Shots = new List<CaptureShot> { new CaptureShot("MV-770-rocket-salvo", Setup) },
                Cleanup = () =>
                {
                    if (rackGo != null) Destroy(rackGo);
                    if (targetGo != null) Destroy(targetGo);
                },
            };
        }

        // ---- MV1025RocketFireEvent (MV-1025) --------------------------------------------------

        /// <summary>The ticket's own AC3: "World 2, three rockets mid-flight ... report the flame's
        /// bounding box in pixels and its peak RGB." Same real-salvo recipe <see cref="BuildMv770RocketSalvo"/>
        /// already proved out (a live <see cref="ShoulderRack"/> firing at a real target, not a scripted
        /// VFX call), just waiting for all 3 salvo rockets to be airborne instead of just the first, and
        /// reading back the flame layers' own pixels instead of only saving the PNG.</summary>
        private static CapturePreset BuildMv1025RocketFireEvent()
        {
            const string outDir = @"C:\Dev\MaxVsTheWorlds-Images\_screens";
            const float pitch = 88f;
            const float distance = 5f;
            const float maxWaitSeconds = 3f;
            const int flameSampleHalf = 40; // covers the ~38x11px outer flame plus slop for camera/projection drift

            GameObject rackGo = null;
            GameObject targetGo = null;
            // Each rocket's own flame-layer CENTRE in world space (not its body position) — the outer
            // flame sits Length/2 + OuterFlameLength/2 behind the body along its own forward axis (see
            // PlayerRocket.BuildExhaustFlame), roughly 31px away at this framing: a sample box centred
            // on the BODY instead of the flame put that whole distance right at the box edge, which is
            // what clipped the real flame tip out of the very first capture pass and left only diluted
            // (alpha < 1) trail pixels behind for Measure to find.
            var flameWorldPositions = new List<Vector3>();

            var perRocketReports = new List<string>();
            int bestLength = -1, bestR = -1, bestG = -1, bestB = -1;

            IEnumerator Setup(Camera cam)
            {
                for (int i = 0; i < 4; i++) yield return null;   // let the self-installing systems dress the world first

                var hud = FindFirstObjectByType<HudController>();
                if (hud != null) hud.gameObject.SetActive(false);

                var playerGo = GameObject.FindGameObjectWithTag("Player");
                if (playerGo != null) playerGo.SetActive(false);   // same "hide the real Max" dodge BuildMv770RocketSalvo uses

                Vector3 focus = CaptureDirector.OpenZoneCenter() ?? Vector3.zero;
                Vector3 aimDir = Vector3.left;

                rackGo = new GameObject("MV1025CaptureRack");
                rackGo.transform.SetPositionAndRotation(focus, Quaternion.LookRotation(aimDir, Vector3.up));
                rackGo.AddComponent<CharacterController>();
                rackGo.AddComponent<ShoulderRack>();

                Vector3 targetPos = focus + aimDir * 6f;
                targetGo = BuildClusterRobot(EnemyKind.Rusher, targetPos);
                Physics.SyncTransforms();

                float waitStart = Time.unscaledTime;
                while (PlayerRocket.Active.Count < 3 && Time.unscaledTime - waitStart < maxWaitSeconds) yield return null;
                if (PlayerRocket.Active.Count < 3)
                    throw new CaptureAbortException(
                        $"only {PlayerRocket.Active.Count} of 3 salvo rockets were airborne within the capture window");

                // Frame as soon as all 3 are airborne rather than waiting out a further real-time
                // settle (BuildMv770RocketSalvo's own 0.16s, tuned for ONE rocket) — the third rocket in
                // a 3-salvo already took ~0.24s (2 * the 0.12s stagger) to leave the tube, and any extra
                // wait only lets all three diverge further apart at TurnRateDegPerSec, forcing a wider,
                // more zoomed-out shot that dilutes every rocket's own flame pixels on downsample.
                for (int i = 0; i < 2; i++) yield return null;

                Vector3 centroid = Vector3.zero;
                int count = 0;
                foreach (PlayerRocket r in PlayerRocket.Active) { if (r == null) continue; centroid += r.transform.position; count++; }
                centroid /= Mathf.Max(count, 1);
                float maxRadius = 0.5f;
                foreach (PlayerRocket r in PlayerRocket.Active)
                {
                    if (r == null) continue;
                    Vector3 d = r.transform.position - centroid; d.y = 0f;
                    maxRadius = Mathf.Max(maxRadius, d.magnitude);
                }

                var rot = Quaternion.Euler(pitch, 0f, 0f);
                float framingDistance = Mathf.Max(distance, maxRadius * 2.2f + 2f);
                cam.transform.SetPositionAndRotation(centroid - rot * Vector3.forward * framingDistance, rot);
                yield return null;

                // Snapshot every live rocket's own flame-centre position on this exact frame — the same
                // frame Capture()'s manual cam.Render() below fires — so Measure()'s viewport projection
                // matches what actually landed in the saved PNG.
                CombatVfxTuning.RocketBodyTuning bodyTuning = CombatVfxTuning.RocketBody();
                float flameOffset = bodyTuning.Length * 0.5f + bodyTuning.OuterFlameLength * 0.5f;
                flameWorldPositions.Clear();
                foreach (PlayerRocket r in PlayerRocket.Active)
                    if (r != null) flameWorldPositions.Add(r.transform.position - r.transform.forward * flameOffset);
            }

            void Measure(Texture2D tex)
            {
                var cam = Camera.main;
                if (cam == null || flameWorldPositions.Count == 0) return;

                for (int ri = 0; ri < flameWorldPositions.Count; ri++)
                {
                    Vector3 vp = cam.WorldToViewportPoint(flameWorldPositions[ri]);
                    if (vp.z <= 0f) { perRocketReports.Add($"R{ri + 1}: off-camera"); continue; }
                    int cx = Mathf.RoundToInt(vp.x * tex.width);
                    int cy = Mathf.RoundToInt(vp.y * tex.height);

                    int minX = int.MaxValue, minY = int.MaxValue, maxX = int.MinValue, maxY = int.MinValue;
                    int peakR = -1, peakG = -1, peakB = -1, matched = 0;

                    for (int dy = -flameSampleHalf; dy <= flameSampleHalf; dy++)
                    {
                        int y = cy + dy;
                        if (y < 0 || y >= tex.height) continue;
                        for (int dx = -flameSampleHalf; dx <= flameSampleHalf; dx++)
                        {
                            int x = cx + dx;
                            if (x < 0 || x >= tex.width) continue;

                            Color32 c = tex.GetPixel(x, y);
                            // Additive HDR flame pixels clip bright red/white — the outer layer's
                            // (2.4, 0.35, 0.10) and inner core's (2.2, 1.7, 0.9) both tonemap well past
                            // ordinary lit-surface brightness. A plain "is this bright" threshold is
                            // enough to isolate the flame from the gunmetal body/background within each
                            // rocket's own small sample box.
                            if (c.r < 200) continue;

                            if (x < minX) minX = x;
                            if (x > maxX) maxX = x;
                            if (y < minY) minY = y;
                            if (y > maxY) maxY = y;
                            if (c.r > peakR) { peakR = c.r; peakG = c.g; peakB = c.b; }
                            matched++;
                        }
                    }

                    if (matched == 0) { perRocketReports.Add($"R{ri + 1}: no bright flame pixel found"); continue; }

                    int w = maxX - minX + 1, h = maxY - minY + 1, length = Mathf.Max(w, h);
                    perRocketReports.Add($"R{ri + 1}: bbox {w}x{h}px (n={matched}px), length={length}px, peak RGB=({peakR},{peakG},{peakB})");
                    if (peakR > bestR) { bestLength = length; bestR = peakR; bestG = peakG; bestB = peakB; }
                }
            }

            return new CapturePreset
            {
                Key = "mv1025rocketfireevent",
                LogTag = "[MV1025Capture]",
                Flag = "-mv1025shot",
                ArmFile = "Temp/mv1025.arm",
                HeadlessMarker = "Temp/mv1025.headless",
                DoneFileName = "_mv1025_done.txt",
                Width = 1600,
                Height = 1000,
                OutputDirs = new[] { outDir },
                TimeoutSeconds = 90,
                BeforeSceneLoad = () =>
                {
                    SaveSystem.ActiveSlot = 0;
                    RigBoard.UseWorld(WorldCatalog.IndexOf(WorldIds.Stormdrain));   // s_rkt/s_sal live only on rig_board.world2.json
                    WeaponSystemState.SecondaryKind = SecondaryKind.ShoulderRack;
                    RigState.RestoreSnapshot(new Dictionary<string, int> { { "s_rkt", 1 }, { "s_sal", 3 } },
                        new[] { "SECONDARY" });
                    PickupWallet.SetPowerCellSecondary(3);
                },
                Shots = new List<CaptureShot> { new CaptureShot("MV-1025-rockets", Setup, measure: Measure) },
                Cleanup = () =>
                {
                    if (rackGo != null) Destroy(rackGo);
                    if (targetGo != null) Destroy(targetGo);
                },
                ExtraReport = () => (perRocketReports.Count > 0 ? string.Join("\n", perRocketReports) + "\n" : "no rockets sampled\n") +
                    (bestR >= 0 ? $"best: length={bestLength}px peak RGB=({bestR},{bestG},{bestB})\n" : "best: FAILED TO SAMPLE\n"),
            };
        }

        // ---- MV773GrateLurker (MV-773) --------------------------------------------------------

        /// <summary>The AC's own "one capture of a grate with a Lurker on it" — builds a real
        /// <see cref="MaxWorlds.Rendering.StormdrainKit.BuildGrate"/> and a real Lurker
        /// (<see cref="BuildClusterRobot"/>, held at its default Chase/body-visible state, same as
        /// every other stand-in in this file) centred on the SAME tile, proof of the actual result
        /// rather than a description of one.</summary>
        private static CapturePreset BuildMv773GrateLurker()
        {
            // Near-top-down (same departure BuildMv770RocketSalvo/BuildMv759GateDoorsCheck already take
            // from the game's own ~60 deg rig angle) and pulled back far enough that the 1x1 m grate's
            // own frame/bars/rim are visible around the Lurker's feet, not hidden entirely under its body.
            const float pitch = 80f;
            const float distance = 3.2f;
            const string outDir = @"C:\Dev\MaxVsTheWorlds-Images\_screens";

            GameObject grateGo = null;
            GameObject lurkerGo = null;

            IEnumerator Setup(Camera cam)
            {
                for (int i = 0; i < 4; i++) yield return null;   // let the self-installing systems dress the world first

                Vector3 focus = CaptureDirector.OpenZoneCenter() ?? Vector3.zero;
                var corner = new Vector2(focus.x - 0.5f, focus.z - 0.5f);

                // floorTopY 0.02 (not the production default 0): this stand-in has no real floor slab
                // under it the way a built map does, only Backyard_Slice's own grass plane — a hair
                // above it avoids the two coplanar surfaces fighting for the same pixel in a still frame.
                grateGo = MaxWorlds.Rendering.StormdrainKit.BuildGrate(null, "MV773CaptureGrate", corner, floorTopY: 0.02f);
                lurkerGo = BuildClusterRobot(EnemyKind.Lurker, focus);

                for (int i = 0; i < 3; i++) yield return null;   // let the rig build and settle

                var rot = Quaternion.Euler(pitch, 0f, 0f);
                Vector3 camFocus = focus + Vector3.up * 0.15f;
                cam.transform.SetPositionAndRotation(camFocus - rot * Vector3.forward * distance, rot);

                yield return null;
            }

            return new CapturePreset
            {
                Key = "mv773gratelurker",
                LogTag = "[MV773Capture]",
                Flag = "-mv773shot",
                ArmFile = "Temp/mv773.arm",
                HeadlessMarker = "Temp/mv773.headless",
                DoneFileName = "_mv773_done.txt",
                Width = 1600,
                Height = 1000,
                OutputDirs = new[] { outDir },
                TimeoutSeconds = 90,
                Shots = new List<CaptureShot> { new CaptureShot("MV-773-grate-lurker", Setup) },
                Cleanup = () =>
                {
                    if (grateGo != null) Destroy(grateGo);
                    if (lurkerGo != null) Destroy(lurkerGo);
                },
            };
        }

        // ---- MV775ReplicatorMachine (MV-775) --------------------------------------------------

        /// <summary>The AC's own "one capture mid-cycle" — builds a real Replicator and a real Rusher,
        /// lures and consumes it through the Intake beat via the actual <see cref="Replicator.TickLure"/>/
        /// <see cref="Replicator.TickConsumption"/> path (no scripted VFX call), then advances exactly
        /// half of <see cref="Replicator.CycleSeconds"/> so the shot lands mid-Cycle: hatch shut again,
        /// fan spinning, amber hatch-glow still lit while the pair it becomes is cooking — proof of the
        /// actual staged result, not a description of one.</summary>
        private static CapturePreset BuildMv775ReplicatorMachine()
        {
            const float pitch = 60f;
            const float distance = 5f;
            const string outDir = @"C:\Dev\MaxVsTheWorlds-Images";

            GameObject replicatorGo = null;
            GameObject rusherGo = null;

            IEnumerator Setup(Camera cam)
            {
                for (int i = 0; i < 4; i++) yield return null;   // let the self-installing systems dress the world first

                Vector3 focus = CaptureDirector.OpenZoneCenter() ?? Vector3.zero;

                replicatorGo = GameObject.CreatePrimitive(PrimitiveType.Cube);
                replicatorGo.name = "MV775CaptureReplicator";
                replicatorGo.transform.position = focus;
                replicatorGo.transform.localScale = new Vector3(2f, 2f, 1.5f);
                var replicator = replicatorGo.AddComponent<Replicator>();
                replicator.Configure(1);

                for (int i = 0; i < 3; i++) yield return null;   // let the generated body (hatch/fan/LED) settle

                rusherGo = BuildClusterRobot(EnemyKind.Rusher, replicator.HatchPosition + new Vector3(5f, 0f, 0f));
                // MV-1081: BuildClusterRobot freezes its RobotEnemy to "hold the pose" — unfreeze it for
                // the real lure/intake simulation below.
                rusherGo.GetComponent<RobotEnemy>().SetCutsceneFrozen(false);

                // The real lure/intake path, not a scripted pose: TickLure hands it the hatch as its
                // seek target, then TickConsumption draws it in and starts the Cycle beat.
                replicator.TickLure();
                rusherGo.transform.position = replicator.HatchPosition;
                replicator.TickConsumption(Replicator.IntakeSeconds + 0.01f);
                replicator.TickConsumption(Replicator.CycleSeconds * 0.5f);   // land the shot mid-Cycle

                var rot = Quaternion.Euler(pitch, 0f, 0f);
                Vector3 camFocus = focus + Vector3.up * 1f;
                cam.transform.SetPositionAndRotation(camFocus - rot * Vector3.forward * distance, rot);

                // MV-1209: see WarmUpRender's own doc.
                CaptureDirector.WarmUpRender(cam);
                for (int i = 0; i < 3; i++) yield return null;
            }

            return new CapturePreset
            {
                Key = "mv775replicatormachine",
                LogTag = "[MV775Capture]",
                Flag = "-mv775shot",
                ArmFile = "Temp/mv775.arm",
                HeadlessMarker = "Temp/mv775.headless",
                DoneFileName = "_mv775_done.txt",
                Width = 1600,
                Height = 1000,
                OutputDirs = new[] { outDir },
                TimeoutSeconds = 90,
                BeforeSceneLoad = () =>
                {
                    // Same clean-profile guard MV616SentinelBeam/MV693Replicator's own presets use: on
                    // a fresh profile HomeScreen's pick-a-slot modal freezes Time.timeScale at 0.
                    SaveSystem.ActiveSlot = 0;
                },
                Shots = new List<CaptureShot> { new CaptureShot("MV-775-mid-cycle", Setup) },
                Cleanup = () =>
                {
                    if (replicatorGo != null) Destroy(replicatorGo);
                    if (rusherGo != null) Destroy(rusherGo);
                },
            };
        }

        // ---- MV1201CityRelay (MV-1201) ---------------------------------------------------------

        /// <summary>AC2's own "one capture of a City relay next to Max" — builds a real Replicator,
        /// re-skins it via the actual <see cref="Replicator.ApplyCityRelaySkin"/> production entry point
        /// (no scripted VFX call), and frames it beside the real Player-tagged Max: proof of the actual
        /// result, not a description of one.</summary>
        private static CapturePreset BuildMv1201CityRelay()
        {
            const float pitch = 55f;
            const float distance = 7f;
            const string outDir = @"C:\Dev\MaxVsTheWorlds-Images";

            GameObject replicatorGo = null;

            IEnumerator Setup(Camera cam)
            {
                for (int i = 0; i < 4; i++) yield return null;   // let the self-installing systems dress the world first

                var maxGo = GameObject.FindGameObjectWithTag("Player");
                if (maxGo == null) throw new CaptureAbortException("no Player-tagged Max in the scene");

                Vector3 focus = maxGo.transform.position + maxGo.transform.right * 3.5f;

                replicatorGo = GameObject.CreatePrimitive(PrimitiveType.Cube);
                replicatorGo.name = "MV1201CaptureCityRelay";
                replicatorGo.transform.position = focus;
                replicatorGo.transform.localScale = new Vector3(2f, 1.5f, 2f); // the authored 2x1.5x2 footprint
                var replicator = replicatorGo.AddComponent<Replicator>();
                replicator.Configure(1);
                replicator.ApplyCityRelaySkin();

                for (int i = 0; i < 3; i++) yield return null;   // let the generated body (mast/glow) settle

                Vector3 camFocus = Vector3.Lerp(maxGo.transform.position, focus, 0.5f) + Vector3.up * 1.2f;
                var rot = Quaternion.Euler(pitch, 0f, 0f);
                cam.transform.SetPositionAndRotation(camFocus - rot * Vector3.forward * distance, rot);

                CaptureDirector.WarmUpRender(cam);
                for (int i = 0; i < 3; i++) yield return null;
            }

            return new CapturePreset
            {
                Key = "mv1201cityrelay",
                LogTag = "[MV1201Capture]",
                Flag = "-mv1201shot",
                ArmFile = "Temp/mv1201.arm",
                HeadlessMarker = "Temp/mv1201.headless",
                DoneFileName = "_mv1201_done.txt",
                Width = 1600,
                Height = 1000,
                OutputDirs = new[] { outDir },
                TimeoutSeconds = 90,
                BeforeSceneLoad = () =>
                {
                    // Same clean-profile guard MV616SentinelBeam/MV693Replicator's own presets use: on
                    // a fresh profile HomeScreen's pick-a-slot modal freezes Time.timeScale at 0.
                    SaveSystem.ActiveSlot = 0;
                },
                Shots = new List<CaptureShot> { new CaptureShot("MV-1201-city-relay", Setup) },
                Cleanup = () => { if (replicatorGo != null) Destroy(replicatorGo); },
            };
        }

        // ---- Mv1294Pylon (MV-1294 AC2) ---------------------------------------------------------

        /// <summary>AC2's own "ONE capture of a pylon and its cable" — builds a real
        /// <see cref="Pylon"/> next to the real Player-tagged Max, feeding a real (re-skinned)
        /// <see cref="Replicator"/> relay a few metres away via the real
        /// <see cref="Pylon.SetFeedTarget"/>/<see cref="Pylon.Build"/> path: proof of the actual built
        /// mast, its health bar and its own glowing floor cable with travelling dots, not a description
        /// of one.</summary>
        private static CapturePreset BuildMv1294Pylon()
        {
            const float pitch = 45f;
            const float distance = 14f;
            const string outDir = @"C:\Dev\MaxVsTheWorlds-Images\_screens";
            const string relayId = "MV1294CaptureRelay";

            GameObject relayGo = null;
            GameObject pylonGo = null;

            IEnumerator Setup(Camera cam)
            {
                for (int i = 0; i < 4; i++) yield return null;   // let the self-installing systems dress the world first

                var maxGo = GameObject.FindGameObjectWithTag("Player");
                if (maxGo == null) throw new CaptureAbortException("no Player-tagged Max in the scene");

                // Same proven-safe direction MV1201CityRelay's own preset already frames clear of scene
                // geometry (right * 3.5f) — the pylon sits further along that SAME line rather than off
                // on a second axis, so this shot can't land behind a wall/roof the way an added
                // forward/back offset did on the first capture pass.
                Vector3 relayFocus = maxGo.transform.position + maxGo.transform.right * 3.5f;
                Vector3 pylonFocus = maxGo.transform.position + maxGo.transform.right * 8f;

                relayGo = GameObject.CreatePrimitive(PrimitiveType.Cube);
                relayGo.name = relayId;
                relayGo.transform.position = relayFocus;
                relayGo.transform.localScale = new Vector3(2f, 1.5f, 2f); // the authored 2x1.5x2 footprint
                var relay = relayGo.AddComponent<Replicator>();
                relay.Configure(1);
                relay.SetId(relayId);
                relay.ApplyCityRelaySkin();

                pylonGo = GameObject.CreatePrimitive(PrimitiveType.Cube);
                pylonGo.name = "MV1294CapturePylon";
                pylonGo.transform.position = pylonFocus;
                pylonGo.transform.localScale = new Vector3(1.4f, 3f, 1.4f); // the authored 1.4x3x1.4 footprint
                var pylon = pylonGo.AddComponent<Pylon>();
                pylon.SetId("MV1294CapturePylon");
                pylon.Configure(relayId);
                pylon.SetFeedTarget(relayGo.transform);

                for (int i = 0; i < 8; i++) yield return null;   // let the generated body and the cable's travelling dots settle

                Vector3 camFocus = Vector3.Lerp(pylonFocus, relayFocus, 0.5f) + Vector3.up * 1.2f;
                var rot = Quaternion.Euler(pitch, 0f, 0f);
                cam.transform.SetPositionAndRotation(camFocus - rot * Vector3.forward * distance, rot);

                CaptureDirector.WarmUpRender(cam);
                for (int i = 0; i < 3; i++) yield return null;
            }

            return new CapturePreset
            {
                Key = "mv1294pylon",
                LogTag = "[MV1294Capture]",
                Flag = "-mv1294shot",
                ArmFile = "Temp/mv1294.arm",
                HeadlessMarker = "Temp/mv1294.headless",
                DoneFileName = "_mv1294_done.txt",
                Width = 1600,
                Height = 1000,
                OutputDirs = new[] { outDir },
                TimeoutSeconds = 90,
                BeforeSceneLoad = () =>
                {
                    // Same clean-profile guard MV616SentinelBeam/MV693Replicator/MV1201CityRelay's own
                    // presets use: on a fresh profile HomeScreen's pick-a-slot modal freezes
                    // Time.timeScale at 0.
                    SaveSystem.ActiveSlot = 0;
                },
                Shots = new List<CaptureShot> { new CaptureShot("MV-1294-pylon-cable", Setup) },
                Cleanup = () =>
                {
                    if (pylonGo != null) Destroy(pylonGo);
                    if (relayGo != null) Destroy(relayGo);
                },
            };
        }

        // ---- Mv1227AssemblyCradle (MV-1227 AC3) -----------------------------------------------

        /// <summary>AC3's own "one capture of a cradle mid-build" — builds a real
        /// <see cref="AssemblyCradle"/> next to the real Player-tagged Max, drives it into the Plates
        /// stage via the actual production <see cref="AssemblyCradle.Tick"/> loop (no scripted VFX
        /// call — the exact state a live cradle reaches 3.2 s into a build), and frames it: proof of
        /// the actual result, not a description of one.</summary>
        private static CapturePreset BuildMv1227AssemblyCradle()
        {
            const float pitch = 50f;
            const float distance = 14f;
            const string outDir = @"C:\Dev\MaxVsTheWorlds-Images\_screens";

            GameObject cradleGo = null;

            IEnumerator Setup(Camera cam)
            {
                for (int i = 0; i < 4; i++) yield return null;   // let the self-installing systems dress the world first

                var maxGo = GameObject.FindGameObjectWithTag("Player");
                if (maxGo == null) throw new CaptureAbortException("no Player-tagged Max in the scene");

                // Well clear of whatever set dressing (a gate, cover) sits close to Max's own spawn —
                // MV1201CityRelay's 3.5-5 m offset was still inside a nearby prop's footprint here.
                Vector3 focus = maxGo.transform.position + maxGo.transform.forward * 10f;

                cradleGo = GameObject.CreatePrimitive(PrimitiveType.Cube);
                cradleGo.name = "MV1227CaptureAssemblyCradle";
                cradleGo.transform.position = focus;
                cradleGo.transform.localScale = new Vector3(3f, 3f, 3f); // the ticket's own 3x3x3 m footprint
                var cradle = cradleGo.AddComponent<AssemblyCradle>(); // Awake runs Build() synchronously in Play mode

                var spawner = cradleGo.GetComponent<EnemySpawner>();
                spawner.ConfigureAreaComposition(new WorldComposition { rusher = 1 });
                cradle.SetMaxInArea(true);
                cradle.Tick(3.2f); // 3.0 <= t < 4.0: the Plates stage — a cradle caught mid-build

                for (int i = 0; i < 3; i++) yield return null;   // let the generated body settle

                // Weighted toward the cradle itself (the subject of this shot) — Max stays in frame for
                // scale only. Centred 1.6 m up so the full 3 m frame (plus the gold lens on top) fits.
                Vector3 camFocus = Vector3.Lerp(maxGo.transform.position, focus, 0.8f) + Vector3.up * 1.6f;
                var rot = Quaternion.Euler(pitch, 0f, 0f);
                cam.transform.SetPositionAndRotation(camFocus - rot * Vector3.forward * distance, rot);

                CaptureDirector.WarmUpRender(cam);
                for (int i = 0; i < 3; i++) yield return null;
            }

            return new CapturePreset
            {
                Key = "mv1227assemblycradle",
                LogTag = "[MV1227Capture]",
                Flag = "-mv1227shot",
                ArmFile = "Temp/mv1227.arm",
                HeadlessMarker = "Temp/mv1227.headless",
                DoneFileName = "_mv1227_done.txt",
                Width = 1600,
                Height = 1000,
                OutputDirs = new[] { outDir },
                TimeoutSeconds = 90,
                BeforeSceneLoad = () =>
                {
                    // Same clean-profile guard MV1201CityRelay/MV616SentinelBeam's own presets use: on
                    // a fresh profile HomeScreen's pick-a-slot modal freezes Time.timeScale at 0.
                    SaveSystem.ActiveSlot = 0;
                },
                Shots = new List<CaptureShot> { new CaptureShot("MV-1227-assembly-cradle", Setup) },
                Cleanup = () => { if (cradleGo != null) Destroy(cradleGo); },
            };
        }

        // ---- Mv818CoverCheck (MV-818 AC4) -----------------------------------------------------

        /// <summary>MV-818's own AC4 evidence: World 2's real shipped a3, both 10 m cover strips
        /// (<c>a3_cover3</c>, the planter trough, and <c>a3_cover4</c>, the pump line — both authored
        /// at x=67, z=120/101 in <c>world2_config.json</c>) in one frame, so the fix reads against the
        /// design sheet's own row of cells rather than the single-hopper regression it replaces. Framed
        /// by hand at the fixed rig's own pitch, pulled back from the default 26.02 m so a 19 m gap
        /// between the two strips' centres both fit with margin — not the player's own spawn framing
        /// every earlier World 2 capture preset uses, since a3 is not where Max starts.</summary>
        private static CapturePreset BuildMv818CoverCheck()
        {
            const string outDir = @"C:\Dev\MaxVsTheWorlds-Images\_screens";

            // The two strips' own authored centres (world2_config.json: a3_cover3 x=67 z=120,
            // a3_cover4 x=67 z=101) — hand-picked rather than looked up by id, since this is a one-off
            // evidence shot, not a general-purpose "find area a3" capture other tickets would reuse.
            var stripMidpoint = new Vector3(67f, 0f, 110.5f);
            const float distance = 44f;

            IEnumerator Prepare(Camera cam)
            {
                for (int i = 0; i < 6; i++) yield return null;   // let BackyardPath.Awake + StormdrainDressing finish

                var rig = FindFirstObjectByType<FixedAngleCameraRig>();
                float pitch = rig != null ? rig.Pitch : 60f;

                Vector3 focus = stripMidpoint + Vector3.up * 1f;
                var rot = Quaternion.Euler(pitch, 0f, 0f);
                cam.transform.SetPositionAndRotation(focus - rot * Vector3.forward * distance, rot);
                for (int i = 0; i < 3; i++) yield return null;
            }

            return new CapturePreset
            {
                Key = "mv818cover",
                LogTag = "[MV818Capture]",
                Flag = "-mv818shot",
                ArmFile = "Temp/mv818.arm",
                HeadlessMarker = "Temp/mv818.headless",
                DoneFileName = "_mv818_done.txt",
                Width = 1600,
                Height = 1000,
                OutputDirs = new[] { outDir },
                TimeoutSeconds = 90,
                BeforeSceneLoad = () =>
                {
                    // Same WorldIndex seeding as BuildMv742StormdrainCheck/BuildMv750DressingCheck.
                    SaveSlotData data = SaveSystem.Load(0);
                    data.WorldIndex = WorldCatalog.IndexOf(WorldIds.Stormdrain);
                    SaveSystem.Save(0, data);
                    SaveSystem.ActiveSlot = 0;
                },
                Prepare = Prepare,
                Shots = new List<CaptureShot> { new CaptureShot("MV-818", NoSetup) },
            };
        }

        // ---- Mv819PipeCheck (MV-819 AC4) ------------------------------------------------------

        /// <summary>MV-819's own AC4 evidence: World 2's real shipped area a3 ("Junction Hall,
        /// floor"), framed at the ACTUAL gameplay camera's own pitch/distance — unlike
        /// <see cref="BuildMv818CoverCheck"/>'s deliberately pulled-back design-review framing, this
        /// ticket's AC asks for "one capture ... at the play camera", so the retuned overhead mains,
        /// cross-main and junction boxes are proven to read at the angle players actually see, not a
        /// flattering angle chosen for the screenshot. Framed on a3's own centre (world2_config.json:
        /// origin x=54 z=96, size 36x30 -> centre 72,111) rather than Max's spawn, since a3 is not
        /// where he starts.</summary>
        private static CapturePreset BuildMv819PipeCheck()
        {
            const string outDir = @"C:\Dev\MaxVsTheWorlds-Images\_screens";
            var areaCentre = new Vector3(72f, 0f, 111f);

            IEnumerator Prepare(Camera cam)
            {
                for (int i = 0; i < 6; i++) yield return null;   // let BackyardPath.Awake + StormdrainDressing finish

                var rig = FindFirstObjectByType<FixedAngleCameraRig>();
                float pitch = rig != null ? rig.Pitch : 60f;
                float distance = rig != null ? rig.Distance : 26.02f;

                Vector3 focus = areaCentre + Vector3.up * 1f;
                var rot = Quaternion.Euler(pitch, 0f, 0f);
                cam.transform.SetPositionAndRotation(focus - rot * Vector3.forward * distance, rot);
                for (int i = 0; i < 3; i++) yield return null;
            }

            return new CapturePreset
            {
                Key = "mv819pipecheck",
                LogTag = "[MV819Capture]",
                Flag = "-mv819shot",
                ArmFile = "Temp/mv819.arm",
                HeadlessMarker = "Temp/mv819.headless",
                DoneFileName = "_mv819_done.txt",
                Width = 1600,
                Height = 1000,
                OutputDirs = new[] { outDir },
                TimeoutSeconds = 90,
                BeforeSceneLoad = () =>
                {
                    // Same WorldIndex seeding as BuildMv742StormdrainCheck/BuildMv750DressingCheck.
                    SaveSlotData data = SaveSystem.Load(0);
                    data.WorldIndex = WorldCatalog.IndexOf(WorldIds.Stormdrain);
                    SaveSystem.Save(0, data);
                    SaveSystem.ActiveSlot = 0;
                },
                Prepare = Prepare,
                Shots = new List<CaptureShot> { new CaptureShot("MV-819", NoSetup) },
            };
        }

        // ---- Mv821DeckWalkwayCheck (MV-821 AC4) -----------------------------------------------

        /// <summary>MV-821's own AC4 evidence: World 2's real shipped area a3 ("Junction Hall,
        /// floor"), same "at the play camera" framing <see cref="BuildMv819PipeCheck"/> uses (a1's own
        /// centre, actual gameplay pitch/distance) — the deck rails there used to read as a walled
        /// block; this proves the rebuilt open walkway (flat hazard edge, posts, beam, ground shadow)
        /// reads as walkable at the angle players actually see it.</summary>
        private static CapturePreset BuildMv821DeckWalkwayCheck()
        {
            const string outDir = @"C:\Dev\MaxVsTheWorlds-Images\_screens";
            var areaCentre = new Vector3(72f, 0f, 111f);

            IEnumerator Prepare(Camera cam)
            {
                for (int i = 0; i < 6; i++) yield return null;   // let BackyardPath.Awake + StormdrainDressing finish

                var rig = FindFirstObjectByType<FixedAngleCameraRig>();
                float pitch = rig != null ? rig.Pitch : 60f;
                float distance = rig != null ? rig.Distance : 26.02f;

                Vector3 focus = areaCentre + Vector3.up * 1f;
                var rot = Quaternion.Euler(pitch, 0f, 0f);
                cam.transform.SetPositionAndRotation(focus - rot * Vector3.forward * distance, rot);
                for (int i = 0; i < 3; i++) yield return null;
            }

            return new CapturePreset
            {
                Key = "mv821deckwalkway",
                LogTag = "[MV821Capture]",
                Flag = "-mv821shot",
                ArmFile = "Temp/mv821.arm",
                HeadlessMarker = "Temp/mv821.headless",
                DoneFileName = "_mv821_done.txt",
                Width = 1600,
                Height = 1000,
                OutputDirs = new[] { outDir },
                TimeoutSeconds = 90,
                BeforeSceneLoad = () =>
                {
                    // Same WorldIndex seeding as BuildMv742StormdrainCheck/BuildMv750DressingCheck.
                    SaveSlotData data = SaveSystem.Load(0);
                    data.WorldIndex = WorldCatalog.IndexOf(WorldIds.Stormdrain);
                    SaveSystem.Save(0, data);
                    SaveSystem.ActiveSlot = 0;
                },
                Prepare = Prepare,
                Shots = new List<CaptureShot> { new CaptureShot("MV-821", NoSetup) },
            };
        }

        // ---- Mv822HazardBandingCheck (MV-822 AC4) ---------------------------------------------

        /// <summary>MV-822's own AC4 evidence: World 2's real shipped area a3 ("Junction Hall,
        /// floor"), same "at the play camera" framing <see cref="BuildMv821DeckWalkwayCheck"/> uses
        /// (a3's own centre, actual gameplay pitch/distance) — proof the channel banding now reads
        /// past the MapRuntime slab this ticket switches off, and that a3's own gate jamb carries its
        /// hazard stripe whether or not it happens to be locked.</summary>
        private static CapturePreset BuildMv822HazardBandingCheck()
        {
            const string outDir = @"C:\Dev\MaxVsTheWorlds-Images\_screens";
            var areaCentre = new Vector3(72f, 0f, 111f);

            IEnumerator Prepare(Camera cam)
            {
                for (int i = 0; i < 6; i++) yield return null;   // let BackyardPath.Awake + StormdrainDressing finish

                var rig = FindFirstObjectByType<FixedAngleCameraRig>();
                float pitch = rig != null ? rig.Pitch : 60f;
                float distance = rig != null ? rig.Distance : 26.02f;

                Vector3 focus = areaCentre + Vector3.up * 1f;
                var rot = Quaternion.Euler(pitch, 0f, 0f);
                cam.transform.SetPositionAndRotation(focus - rot * Vector3.forward * distance, rot);
                for (int i = 0; i < 3; i++) yield return null;
            }

            return new CapturePreset
            {
                Key = "mv822hazardbanding",
                LogTag = "[MV822Capture]",
                Flag = "-mv822shot",
                ArmFile = "Temp/mv822.arm",
                HeadlessMarker = "Temp/mv822.headless",
                DoneFileName = "_mv822_done.txt",
                Width = 1600,
                Height = 1000,
                OutputDirs = new[] { outDir },
                TimeoutSeconds = 90,
                BeforeSceneLoad = () =>
                {
                    // Same WorldIndex seeding as BuildMv819PipeCheck/BuildMv821DeckWalkwayCheck.
                    SaveSlotData data = SaveSystem.Load(0);
                    data.WorldIndex = WorldCatalog.IndexOf(WorldIds.Stormdrain);
                    SaveSystem.Save(0, data);
                    SaveSystem.ActiveSlot = 0;
                },
                Prepare = Prepare,
                Shots = new List<CaptureShot> { new CaptureShot("MV-822", NoSetup) },
            };
        }

        // ---- Mv824LitGroundCheck (MV-824 AC4) --------------------------------------------------

        /// <summary>MV-824's own AC4 evidence: World 2's real shipped area a3 ("Junction Hall,
        /// floor"), same "at the play camera" framing <see cref="BuildMv822HazardBandingCheck"/> uses
        /// (a3's own centre, actual gameplay pitch/distance) — proof the raised
        /// <c>LitGroundBaseMultiplier</c> (0.38 -> 0.72) reads as a floor whose cast bays, joints and
        /// cracks are actually legible far from any fitting, not just brighter in the abstract.</summary>
        private static CapturePreset BuildMv824LitGroundCheck()
        {
            const string outDir = @"C:\Dev\MaxVsTheWorlds-Images\_screens";
            var areaCentre = new Vector3(72f, 0f, 111f);

            IEnumerator Prepare(Camera cam)
            {
                for (int i = 0; i < 6; i++) yield return null;   // let BackyardPath.Awake + StormdrainDressing finish

                var rig = FindFirstObjectByType<FixedAngleCameraRig>();
                float pitch = rig != null ? rig.Pitch : 60f;
                float distance = rig != null ? rig.Distance : 26.02f;

                Vector3 focus = areaCentre + Vector3.up * 1f;
                var rot = Quaternion.Euler(pitch, 0f, 0f);
                cam.transform.SetPositionAndRotation(focus - rot * Vector3.forward * distance, rot);
                for (int i = 0; i < 3; i++) yield return null;
            }

            return new CapturePreset
            {
                Key = "mv824litground",
                LogTag = "[MV824Capture]",
                Flag = "-mv824shot",
                ArmFile = "Temp/mv824.arm",
                HeadlessMarker = "Temp/mv824.headless",
                DoneFileName = "_mv824_done.txt",
                Width = 1600,
                Height = 1000,
                OutputDirs = new[] { outDir },
                TimeoutSeconds = 90,
                BeforeSceneLoad = () =>
                {
                    // Same WorldIndex seeding as BuildMv819PipeCheck/BuildMv821DeckWalkwayCheck/BuildMv822HazardBandingCheck.
                    SaveSlotData data = SaveSystem.Load(0);
                    data.WorldIndex = WorldCatalog.IndexOf(WorldIds.Stormdrain);
                    SaveSystem.Save(0, data);
                    SaveSystem.ActiveSlot = 0;
                },
                Prepare = Prepare,
                Shots = new List<CaptureShot> { new CaptureShot("MV-824", NoSetup) },
            };
        }

        // ---- Mv825LppeFire (MV-825 AC4) --------------------------------------------------------

        /// <summary>MV-825's own AC4 evidence: Max's rebuilt LPPE bolt (straight, along the travel
        /// axis, with its glow sheath and crackle) firing at a live target, framed at the ACTUAL
        /// gameplay camera's own pitch/distance -- same "at the play camera" idiom
        /// <see cref="BuildMv819PipeCheck"/> established -- rather than <see cref="BuildMv758LppeSalvo"/>'s
        /// own deliberately close, hand-picked design-review angle. Fires the REAL
        /// <see cref="PulseLaser"/> component <see cref="PlayerController"/> self-attaches to Max
        /// (MV-739) directly via <c>FireTick()</c>, not a standalone stand-in laser, so the bolt
        /// genuinely originates from Max's own rig and the shot is "Max firing", not a VFX-only
        /// isolate.</summary>
        private static CapturePreset BuildMv825LppeFire()
        {
            const string outDir = @"C:\Dev\MaxVsTheWorlds-Images\_screens";

            MethodInfo fireTickMethod =
                typeof(PulseLaser).GetMethod("FireTick", BindingFlags.NonPublic | BindingFlags.Instance);

            GameObject targetGo = null;

            IEnumerator Setup(Camera cam)
            {
                for (int i = 0; i < 4; i++) yield return null;   // let the self-installing systems dress the world first

                var playerGo = GameObject.FindGameObjectWithTag("Player");
                if (playerGo == null) throw new CaptureAbortException("no Player GameObject in the loaded scene");

                PulseLaser laser = playerGo.GetComponent<PulseLaser>();
                if (laser == null) throw new CaptureAbortException("Max's own PulseLaser never self-attached");

                // Max's actual equipped primary drives which weapon MaxRig renders in his hand --
                // FireTick() itself bypasses that gate (same reflection idiom BuildMv758LppeSalvo
                // uses), but the shot must still show the LPPE, not whatever World 1 defaults to.
                WeaponSystemState.ActivePrimary = WeaponCatalog.PrimaryKind.Lppe;

                // Max's own real spawn position/facing, untouched. Two different teleport-to-open-room
                // attempts (a plain transform write, then the same write with his CharacterController
                // disabled for the move) both left the captured frame showing nothing but his own
                // floating nameplate over a giant close dark surface -- something about his starting
                // alcove's own collision setup doesn't tolerate a scripted relocation this way, and
                // chasing it further isn't worth this one evidence shot. His real spawn, at a close but
                // untouched-position combat distance, is the one configuration already proven to render
                // correctly.
                Vector3 focus = playerGo.transform.position;
                Vector3 aimDir = playerGo.transform.forward;
                aimDir.y = 0f;
                if (aimDir.sqrMagnitude < 0.01f) aimDir = Vector3.forward; else aimDir.Normalize();

                // Close enough that the pulse locks well inside PulseLaser.DefaultLockRange/
                // DefaultLockHalfAngle (the reticle bracket + homing both read as real combat, not a
                // straight miss).
                Vector3 targetPos = focus + aimDir * 3f;
                targetGo = BuildClusterRobot(EnemyKind.Bruiser, targetPos);
                Physics.SyncTransforms();

                // AC4: "at the play camera" -- the live FixedAngleCameraRig's own pitch, and a
                // moderate partial zoom on its own distance (a hand-picked short distance put the
                // camera through this starting alcove's own low roof -- see this method's own doc
                // comment) so Max's actual rig and the bolt's flight both read clearly.
                var rig = FindFirstObjectByType<FixedAngleCameraRig>();
                float pitch = rig != null ? rig.Pitch : 60f;
                float distance = (rig != null ? rig.Distance : 24f) * 0.33f;
                var rot = Quaternion.Euler(pitch, 0f, 0f);
                Vector3 camFocus = focus + aimDir * 0.6f + Vector3.up * 1.1f;
                cam.transform.SetPositionAndRotation(camFocus - rot * Vector3.forward * distance, rot);

                fireTickMethod.Invoke(laser, null);   // real FireTick() -> real SeekerPulse.Fire + Muzzle()

                if (laser.LastSpawnedPulseForTests == null)
                    throw new CaptureAbortException("FireTick did not spawn a SeekerPulse");

                for (int settle = 0; settle < 2; settle++) yield return null;
            }

            return new CapturePreset
            {
                Key = "mv825lppefire",
                LogTag = "[MV825Capture]",
                Flag = "-mv825shot",
                ArmFile = "Temp/mv825.arm",
                HeadlessMarker = "Temp/mv825.headless",
                DoneFileName = "_mv825_done.txt",
                Width = 1600,
                Height = 1000,
                OutputDirs = new[] { outDir },
                TimeoutSeconds = 90,
                BeforeSceneLoad = () =>
                {
                    // Same WorldIndex seeding as BuildMv819PipeCheck/BuildMv821DeckWalkwayCheck --
                    // the LPPE is World 2's primary (MV-708).
                    SaveSlotData data = SaveSystem.Load(0);
                    data.WorldIndex = WorldCatalog.IndexOf(WorldIds.Stormdrain);
                    SaveSystem.Save(0, data);
                    SaveSystem.ActiveSlot = 0;
                },
                Shots = new List<CaptureShot> { new CaptureShot("MV-825", Setup) },
                Cleanup = () =>
                {
                    if (targetGo != null) Destroy(targetGo);
                },
            };
        }

        // ---- MV857MaxWorld2Colors (MV-857 AC3) ------------------------------------------------

        /// <summary>Boots straight into World 2 (same <c>WorldIndex</c> seeding as
        /// <see cref="BuildMv738SludgeCheck"/>) and frames Max at the same close-up pitch/distance
        /// <c>MaxDetailDirector</c> (MV-453) already uses in World 1, facing the camera — so this
        /// shot and a World-1 <c>cc-max-detail.bat</c> shot are directly comparable, pixel region
        /// for pixel region, for the tunic/hair average-RGB evidence the ticket's fix comment
        /// quotes.</summary>
        private static CapturePreset BuildMv857MaxWorld2Colors()
        {
            const float pitch = 64.88f;
            const float distance = 15.81f;
            const string outDir = @"C:\Dev\MaxVsTheWorlds-Images\_screens\max-detail";

            IEnumerator Prepare(Camera cam)
            {
                for (int i = 0; i < 4; i++) yield return null;   // let materials/map/MaxRig settle

                var maxGo = GameObject.FindGameObjectWithTag("Player");
                if (maxGo == null) throw new CaptureAbortException("no Player in the scene");
                var controller = maxGo.GetComponent<PlayerController>();
                var facingField = typeof(PlayerController).GetField("_facing",
                    BindingFlags.Instance | BindingFlags.NonPublic);
                if (controller == null || facingField == null)
                    throw new CaptureAbortException("PlayerController._facing not found");

                facingField.SetValue(controller, Vector3.forward);
                maxGo.transform.rotation = Quaternion.LookRotation(Vector3.forward, Vector3.up);

                for (int i = 0; i < 6; i++) yield return null;   // let the rig's LateUpdate settle on the facing

                Vector3 focus = maxGo.transform.position + Vector3.up * 0.9f;
                var rot = Quaternion.Euler(pitch, 0f, 0f);
                cam.transform.SetPositionAndRotation(focus - rot * Vector3.forward * distance, rot);

                yield return null;
                yield return null;
            }

            return new CapturePreset
            {
                Key = "mv857maxworld2",
                LogTag = "[MV857Capture]",
                Flag = "-mv857shot",
                ArmFile = "Temp/mv857.arm",
                HeadlessMarker = "Temp/mv857.headless",
                DoneFileName = "_mv857_done.txt",
                Width = 1920,
                Height = 1080,
                OutputDirs = new[] { outDir },
                TimeoutSeconds = 90,
                BeforeSceneLoad = () =>
                {
                    // Same WorldIndex seeding as BuildMv738SludgeCheck -- lands Max in World 2 on
                    // the one boot a capture preset gets, rather than a second scene load.
                    SaveSlotData data = SaveSystem.Load(0);
                    data.WorldIndex = WorldCatalog.IndexOf(WorldIds.Stormdrain);
                    SaveSystem.Save(0, data);
                    SaveSystem.ActiveSlot = 0;
                },
                Prepare = Prepare,
                Shots = new List<CaptureShot> { new CaptureShot("MV-857-max-world2", NoSetup) },
            };
        }

        // ---- MV939W2ColorCheck (MV-939 AC1) ---------------------------------------------------

        /// <summary>MV-939's own before/after evidence: World 2's real shipped config, framed on the
        /// zone centre of area10 then area13 — the same two "spots" Lee's TestFlight report named —
        /// via <see cref="MapStaticBatchRoot.ApplyAreaGate"/> called directly the same way
        /// MV934CombinedMeshTests/MV939CombinedMeshKeepsOwnMaterialTests already do in EditMode, so the
        /// zone's own combined mesh is actually enabled for the shot rather than gated off. Run once
        /// against the pre-fix commit and once after (see the fix comment for both filenames) — this is
        /// a local Windows-Editor Play capture, not a live WebGL view (CC_AUTONOMY.md / MV-934's own
        /// fix comment: the worker has no path to a deployed WebGL build from this session), but it is
        /// the same rendering pipeline and is what MV-857 already used for an equivalent colour-regression
        /// AC.</summary>
        private static CapturePreset BuildMv939W2ColorCheck()
        {
            const string outDir = @"C:\Dev\MaxVsTheWorlds-Images\_screens";

            Vector3? ZoneCenter(string zoneId)
            {
                var path = FindFirstObjectByType<BackyardPath>();
                if (path == null || path.Map == null || path.Map.zones == null) return null;
                foreach (MapZone z in path.Map.zones)
                    if (z != null && z.id == zoneId) return z.Center;
                return null;
            }

            IEnumerator FrameZone(Camera cam, string zoneId)
            {
                Vector3? center = ZoneCenter(zoneId);
                if (center == null) throw new CaptureAbortException($"World 2 map carries no zone '{zoneId}'");

                var batchRoot = FindFirstObjectByType<MapStaticBatchRoot>();
                if (batchRoot == null) throw new CaptureAbortException("World 2 built no MapStaticBatchRoot");
                batchRoot.ApplyAreaGate(zoneId);   // enable that zone's own combined mesh for the shot

                var rig = FindFirstObjectByType<FixedAngleCameraRig>();
                float pitch = rig != null ? rig.Pitch : 60f;
                float distance = rig != null ? rig.Distance : 20f;

                Vector3 focus = center.Value + Vector3.up * 1f;
                var rot = Quaternion.Euler(pitch, 0f, 0f);
                cam.transform.SetPositionAndRotation(focus - rot * Vector3.forward * distance, rot);
                for (int i = 0; i < 3; i++) yield return null;   // let the gate + renderer swap settle
            }

            IEnumerator Prepare(Camera cam)
            {
                for (int i = 0; i < 6; i++) yield return null;   // let BackyardPath.Awake + MapStaticBatchRoot.Start finish
                yield return FrameZone(cam, "area10");
            }

            IEnumerator SetupArea13(Camera cam) => FrameZone(cam, "area13");

            return new CapturePreset
            {
                Key = "mv939w2colors",
                LogTag = "[MV939Capture]",
                Flag = "-mv939shot",
                ArmFile = "Temp/mv939.arm",
                HeadlessMarker = "Temp/mv939.headless",
                DoneFileName = "_mv939_done.txt",
                Width = 1600,
                Height = 1000,
                OutputDirs = new[] { outDir },
                TimeoutSeconds = 90,
                BeforeSceneLoad = () =>
                {
                    // Same WorldIndex seeding as BuildMv742StormdrainCheck/BuildMv750DressingCheck.
                    SaveSlotData data = SaveSystem.Load(0);
                    data.WorldIndex = WorldCatalog.IndexOf(WorldIds.Stormdrain);
                    SaveSystem.Save(0, data);
                    SaveSystem.ActiveSlot = 0;
                },
                Prepare = Prepare,
                Shots = new List<CaptureShot>
                {
                    new CaptureShot("MV-939-a10", NoSetup),
                    new CaptureShot("MV-939-a13", SetupArea13),
                },
            };
        }

        // ---- Mv1205CityGroundCheck (MV-1205 AC2) ----------------------------------------------

        /// <summary>The ticket's own one-shot capture check: City a1 and a5 at the play camera, after
        /// MV-1205's asphalt road / paving-slab pavement / lighter kerbs. Same zone-framing idiom as
        /// <see cref="BuildMv939W2ColorCheck"/> — World 3's City shares the same generic
        /// <c>MapZone</c>/<c>MapStaticBatchRoot</c> runtime every world builds through.
        ///
        /// The zone id is NOT the config's own <c>WorldArea.id</c> ("a1"/"a5") — <see cref="WorldMapLoader"/>
        /// rewrites it to <c>"area" + index</c> for every area within <c>dials.areaCount</c>
        /// (city_config.json's a1/a5 carry index 1/5, well inside its areaCount of 30), exactly what
        /// burned the first run of this capture (logged "City map carries no zone 'a1'").</summary>
        private static CapturePreset BuildMv1205CityGroundCheck()
        {
            const string outDir = @"C:\Dev\MaxVsTheWorlds-Images\_screens";

            Vector3? ZoneCenter(string zoneId)
            {
                var path = FindFirstObjectByType<BackyardPath>();
                if (path == null || path.Map == null || path.Map.zones == null) return null;
                foreach (MapZone z in path.Map.zones)
                    if (z != null && z.id == zoneId) return z.Center;
                return null;
            }

            IEnumerator FrameZone(Camera cam, string zoneId)
            {
                Vector3? center = ZoneCenter(zoneId);
                if (center == null) throw new CaptureAbortException($"City map carries no zone '{zoneId}'");

                var batchRoot = FindFirstObjectByType<MapStaticBatchRoot>();
                if (batchRoot == null) throw new CaptureAbortException("City built no MapStaticBatchRoot");
                batchRoot.ApplyAreaGate(zoneId);   // enable that zone's own combined mesh for the shot

                var rig = FindFirstObjectByType<FixedAngleCameraRig>();
                float pitch = rig != null ? rig.Pitch : 60f;
                float distance = rig != null ? rig.Distance : 20f;

                Vector3 focus = center.Value + Vector3.up * 1f;
                var rot = Quaternion.Euler(pitch, 0f, 0f);
                cam.transform.SetPositionAndRotation(focus - rot * Vector3.forward * distance, rot);
                for (int i = 0; i < 3; i++) yield return null;   // let the gate + renderer swap settle
            }

            IEnumerator Prepare(Camera cam)
            {
                for (int i = 0; i < 6; i++) yield return null;   // let BackyardPath.Awake + MapStaticBatchRoot.Start finish
                yield return FrameZone(cam, "area1");
            }

            IEnumerator SetupA5(Camera cam) => FrameZone(cam, "area5");

            return new CapturePreset
            {
                Key = "mv1205cityground",
                LogTag = "[MV1205Capture]",
                Flag = "-mv1205shot",
                ArmFile = "Temp/mv1205.arm",
                HeadlessMarker = "Temp/mv1205.headless",
                DoneFileName = "_mv1205_done.txt",
                Width = 1600,
                Height = 1000,
                OutputDirs = new[] { outDir },
                TimeoutSeconds = 90,
                BeforeSceneLoad = () =>
                {
                    // Same WorldIndex seeding as BuildMv939W2ColorCheck/BuildMv742StormdrainCheck.
                    SaveSlotData data = SaveSystem.Load(0);
                    data.WorldIndex = WorldCatalog.IndexOf(WorldIds.City);
                    SaveSystem.Save(0, data);
                    SaveSystem.ActiveSlot = 0;
                },
                Prepare = Prepare,
                Shots = new List<CaptureShot>
                {
                    new CaptureShot("MV-1205-a1", NoSetup),
                    new CaptureShot("MV-1205-a5", SetupA5),
                },
            };
        }

        // ---- Mv1207CityBrightnessCheck (MV-1207 AC2) ------------------------------------------

        /// <summary>The ticket's own one-shot capture check: City a1 and a8 at the play camera, after
        /// MV-1207's ambient/key/fog/palette brightening. Same zone-framing idiom as
        /// <see cref="BuildMv1205CityGroundCheck"/> — reuses its "area" + index zone-id rewrite note
        /// (city_config.json's a1/a8 carry index 1/8, well inside its areaCount of 30) rather than
        /// re-deriving it.</summary>
        private static CapturePreset BuildMv1207CityBrightnessCheck()
        {
            const string outDir = @"C:\Dev\MaxVsTheWorlds-Images\_screens";

            Vector3? ZoneCenter(string zoneId)
            {
                var path = FindFirstObjectByType<BackyardPath>();
                if (path == null || path.Map == null || path.Map.zones == null) return null;
                foreach (MapZone z in path.Map.zones)
                    if (z != null && z.id == zoneId) return z.Center;
                return null;
            }

            IEnumerator FrameZone(Camera cam, string zoneId)
            {
                Vector3? center = ZoneCenter(zoneId);
                if (center == null) throw new CaptureAbortException($"City map carries no zone '{zoneId}'");

                var batchRoot = FindFirstObjectByType<MapStaticBatchRoot>();
                if (batchRoot == null) throw new CaptureAbortException("City built no MapStaticBatchRoot");
                batchRoot.ApplyAreaGate(zoneId);   // enable that zone's own combined mesh for the shot

                var rig = FindFirstObjectByType<FixedAngleCameraRig>();
                float pitch = rig != null ? rig.Pitch : 60f;
                float distance = rig != null ? rig.Distance : 20f;

                Vector3 focus = center.Value + Vector3.up * 1f;
                var rot = Quaternion.Euler(pitch, 0f, 0f);
                cam.transform.SetPositionAndRotation(focus - rot * Vector3.forward * distance, rot);
                for (int i = 0; i < 3; i++) yield return null;   // let the gate + renderer swap settle
            }

            IEnumerator Prepare(Camera cam)
            {
                for (int i = 0; i < 6; i++) yield return null;   // let BackyardPath.Awake + MapStaticBatchRoot.Start finish
                yield return FrameZone(cam, "area1");
            }

            IEnumerator SetupA8(Camera cam) => FrameZone(cam, "area8");

            return new CapturePreset
            {
                Key = "mv1207citybrightness",
                LogTag = "[MV1207Capture]",
                Flag = "-mv1207shot",
                ArmFile = "Temp/mv1207.arm",
                HeadlessMarker = "Temp/mv1207.headless",
                DoneFileName = "_mv1207_done.txt",
                Width = 1600,
                Height = 1000,
                OutputDirs = new[] { outDir },
                TimeoutSeconds = 90,
                BeforeSceneLoad = () =>
                {
                    SaveSlotData data = SaveSystem.Load(0);
                    data.WorldIndex = WorldCatalog.IndexOf(WorldIds.City);
                    SaveSystem.Save(0, data);
                    SaveSystem.ActiveSlot = 0;
                },
                Prepare = Prepare,
                Shots = new List<CaptureShot>
                {
                    new CaptureShot("MV-1207-a1", NoSetup),
                    new CaptureShot("MV-1207-a8", SetupA8),
                },
            };
        }

        /// <summary>MV-1249 AC3: captures the Mothership's five hero areas (one per deck) through the
        /// production camera and the production world look, and measures each frame's median and 90th-
        /// percentile luminance — "same shape as <see cref="BuildMv1207CityBrightnessCheck"/>" (one
        /// <see cref="CapturePreset"/>, each shot framing a named zone via <c>FrameZone</c>'s own
        /// idiom), plus a <see cref="CaptureShot.Measure"/>/<see cref="CapturePreset.ExtraReport"/> pair
        /// the City check didn't need (MV-1207's own brightness assertion lived entirely in its EditMode
        /// test, not its capture — this ticket's AC3 explicitly wants the numbers IN the report).
        ///
        /// MV-1268: re-pointed at the same production-camera route <see cref="BuildMv1266ReefPlayCameraCheck"/>
        /// added for the Reef — <see cref="DevModeController.TryJumpToArea"/> teleports Max (the SAME
        /// entry point the Settings jump widget uses), <see cref="CinemachineBrain"/> stays enabled, and
        /// each shot waits for the live rig to settle, rather than manually posing <c>cam.transform</c>
        /// at a standalone zone-framing distance. The deck relight and area gate are no longer applied by
        /// hand either: jumping fires <see cref="AreaAccumulationDirector.PlayerCrossedIntoArea"/>, which
        /// both <see cref="MothershipDeckLighting"/> (0.6s blend) and <see cref="MapStaticBatchRoot"/>'s
        /// own gate self-heal already pick up on their own — the same settle window below covers both.</summary>
        private static CapturePreset BuildMv1249MothershipLookCheck()
        {
            const string outDir = @"C:\Dev\MaxVsTheWorlds-Images\_screens";

            // (areaIndex, label, target median luminance per the ticket's own AC3).
            var heroAreas = new (int area, string label, float targetMedian)[]
            {
                (1, "Hangar", 31f),
                (8, "Assembly", 28f),
                (15, "Vault", 29f),
                (22, "Reactor", 87f),
                (30, "Bridge", 55f),
            };

            var medianByShot = new Dictionary<string, float>();
            var p90ByShot = new Dictionary<string, float>();

            IEnumerator FrameArea(Camera cam, int areaIndex)
            {
                if (!DevModeController.TryJumpToArea($"a{areaIndex}"))
                    throw new CaptureAbortException($"DevModeController.TryJumpToArea(\"a{areaIndex}\") found no map/player to jump");

                // Let MothershipDeckLighting's 0.6s crossing blend, MapStaticBatchRoot's gate self-heal
                // and the live Cinemachine rig's own follow damping all settle onto the production pose
                // — same "wait for the rig to settle" shape BuildMv1266ReefPlayCameraCheck's own Prepare
                // already uses, rather than asserting a shot immediately after the jump.
                float until = Time.time + 3f;
                while (Time.time < until) yield return null;
            }

            IEnumerator Prepare(Camera cam)
            {
                for (int i = 0; i < 6; i++) yield return null;   // let BackyardPath.Awake + MapStaticBatchRoot.Start finish

                var hud = FindFirstObjectByType<HudController>();
                if (hud != null) hud.gameObject.SetActive(false);

                yield return FrameArea(cam, heroAreas[0].area);
            }

            float Percentile(List<float> sorted, float p)
            {
                if (sorted.Count == 0) return 0f;
                if (sorted.Count == 1) return sorted[0];
                float idx = p * (sorted.Count - 1);
                int lo = Mathf.FloorToInt(idx);
                int hi = Mathf.CeilToInt(idx);
                return lo == hi ? sorted[lo] : Mathf.Lerp(sorted[lo], sorted[hi], idx - lo);
            }

            void Measure(string shotName, Texture2D tex)
            {
                // Rec. 709 luma, 0-255 — the same formula FrameContrastGate.Check already uses
                // elsewhere in this file, sampled every 4th pixel (its own default step) across the
                // WHOLE frame: AC3 wants each hero frame's own overall median/p90, not a patch.
                var lumas = new List<float>((tex.width / 4 + 1) * (tex.height / 4 + 1));
                for (int y = 0; y < tex.height; y += 4)
                    for (int x = 0; x < tex.width; x += 4)
                    {
                        Color c = tex.GetPixel(x, y);
                        lumas.Add((0.2126f * c.r + 0.7152f * c.g + 0.0722f * c.b) * 255f);
                    }
                lumas.Sort();
                medianByShot[shotName] = Percentile(lumas, 0.5f);
                p90ByShot[shotName] = Percentile(lumas, 0.9f);
            }

            var shots = new List<CaptureShot>();
            foreach (var hero in heroAreas)
            {
                var h = hero;   // per-iteration copy for the closures below
                string name = $"MV-1249-{h.label}";
                Func<Camera, IEnumerator> setup;
                if (h.area == heroAreas[0].area) setup = NoSetup;   // Prepare already framed the first hero area
                else setup = cam => FrameArea(cam, h.area);
                shots.Add(new CaptureShot(name, setup, measure: tex => Measure(name, tex)));
            }

            return new CapturePreset
            {
                Key = "mv1249mothershiplook",
                LogTag = "[MV1249Capture]",
                Flag = "-mv1249shot",
                ArmFile = "Temp/mv1249.arm",
                HeadlessMarker = "Temp/mv1249.headless",
                DoneFileName = "_mv1249_done.txt",
                Width = 1600,
                Height = 1000,
                DisableBrain = false,   // MV-1268: the live production camera, never a manual pose
                OutputDirs = new[] { outDir },
                TimeoutSeconds = 150,
                BeforeSceneLoad = () =>
                {
                    SaveSlotData data = SaveSystem.Load(0);
                    data.WorldIndex = WorldCatalog.IndexOf(WorldIds.Mothership);
                    SaveSystem.Save(0, data);
                    SaveSystem.ActiveSlot = 0;
                },
                Prepare = Prepare,
                Shots = shots,
                ExtraReport = () =>
                {
                    var sb = new System.Text.StringBuilder();
                    foreach (var h in heroAreas)
                    {
                        string name = $"MV-1249-{h.label}";
                        medianByShot.TryGetValue(name, out float median);
                        p90ByShot.TryGetValue(name, out float p90);
                        bool within = Mathf.Abs(median - h.targetMedian) <= 10f;
                        sb.Append($"{h.label} (a{h.area}): median={median:F1}/255 p90={p90:F1}/255 " +
                                  $"(target {h.targetMedian:F0} +/-10 -- {(within ? "PASS" : "OUT OF RANGE")})\n");
                    }
                    return sb.ToString();
                },
            };
        }

        // ---- Mv1356LookRolloutCheck (MV-1356 AC1/AC2/AC4) --------------------------------------

        /// <summary>MV-1356: one production-camera capture (HUD hidden) of each hero area (1, 8, 15, 22,
        /// 30) plus areas 5 and 6 each framed 3 m inside their own footprint, measuring whole-frame p10 /
        /// median and a bare-floor patch's mean RGB. The patch is picked live off the built scene: the
        /// on-screen, unoccluded floor point farthest (and at least 2 m) from every Light, "Wall Lamp",
        /// pool, neon, ring and hazard piece. Same route as <see cref="BuildMv1249MothershipLookCheck"/>.</summary>
        /// <summary>MV-1356 (Lee's 13 Nov ruling): the bare-floor patch for a22 / a30 is read at these fixed world points, chosen once.</summary>
        private static readonly Dictionary<int, Vector3> MV1356FixedFloorPoints = new Dictionary<int, Vector3>
        {
            { 22, new Vector3(484f, 0f, 392f) },   // dark west edge of the Reactor floor, outside the wash; scan-chosen once
            { 30, new Vector3(664f, 0f, 546f) },   // dark west side of the Bridge floor, outside the key wash; scan-chosen once
        };

        private static CapturePreset BuildMv1356LookRolloutCheck()
        {
            const string outDir = @"C:\Dev\MaxVsTheWorlds-Images\_screens";
            var shotsSpec = new (int area, bool insideCorner, float targetMedian)[]
            {
                (1, false, 31f), (8, false, 28f), (15, false, 29f), (22, false, 87f), (30, false, 55f),
                (5, true, -1f), (6, true, -1f),
            };
            var results = new Dictionary<string, string>();
            var patchByShot = new Dictionary<string, Color32>();

            IEnumerator Frame(int area, bool insideCorner)
            {
                if (!DevModeController.TryJumpToArea($"a{area}"))
                    throw new CaptureAbortException($"jump to a{area} failed");
                if (insideCorner)
                {
                    MapData map = EnemyNavigation.Map;
                    MapZone z = map != null ? map.Zone($"area{area}") : null;
                    GameObject playerObj = GameObject.FindGameObjectWithTag("Player");
                    if (z != null && playerObj != null)
                    {
                        Rect fp = z.Footprint;
                        var cc = playerObj.GetComponent<CharacterController>();
                        bool was = cc != null && cc.enabled;
                        if (cc != null) cc.enabled = false;
                        playerObj.transform.position = new Vector3(fp.xMin + 3f, playerObj.transform.position.y, fp.yMin + 3f);
                        if (cc != null) cc.enabled = was;
                    }
                }
                float until = Time.time + 3f;
                while (Time.time < until) yield return null;
            }

            IEnumerator Prepare(Camera cam)
            {
                for (int i = 0; i < 6; i++) yield return null;
                var hud = FindFirstObjectByType<HudController>();
                if (hud != null) hud.gameObject.SetActive(false);
                yield return Frame(shotsSpec[0].area, shotsSpec[0].insideCorner);
            }

            float Luma255(Color32 c) => (0.2126f * c.r + 0.7152f * c.g + 0.0722f * c.b);
            float Pct(List<float> sorted, float p)
            {
                float idx = p * (sorted.Count - 1);
                int lo = Mathf.FloorToInt(idx), hi = Mathf.CeilToInt(idx);
                return lo == hi ? sorted[lo] : Mathf.Lerp(sorted[lo], sorted[hi], idx - lo);
            }

            void Measure(string name, int area, Texture2D tex)
            {
                int w = tex.width, h = tex.height;
                Color32[] px = tex.GetPixels32();
                var lumas = new List<float>((w / 4 + 1) * (h / 4 + 1));
                for (int y = 0; y < h; y += 4)
                    for (int x = 0; x < w; x += 4) lumas.Add(Luma255(px[y * w + x]));
                lumas.Sort();
                float p10 = Pct(lumas, 0.10f), median = Pct(lumas, 0.50f);

                Camera cam = Camera.main;
                var lightPos = new List<Vector3>();
                var lightRadius = new List<(Vector3 pos, float r)>();
                foreach (Light l in FindObjectsByType<Light>(FindObjectsInactive.Exclude, FindObjectsSortMode.None))
                    if (l.type != LightType.Directional) lightPos.Add(l.transform.position);
                foreach (Transform t in FindObjectsByType<Transform>(FindObjectsInactive.Exclude, FindObjectsSortMode.None))
                {
                    string n = t.name;
                    if (n.StartsWith("Pool Step"))
                    {
                        // a pool is a light out to the outer edge of its 4th step; steps 4+ carry <= ~8% of the centre strength
                        if (n == "Pool Step 0" || n == "Pool Step 1" || n == "Pool Step 2" || n == "Pool Step 3") lightRadius.Add((t.position, t.localScale.x));
                    }
                    else if (n.Contains("Lamp") || n.Contains("Pool") || n.Contains("Neon") || n.Contains("Ring") || n.Contains("Hazard") || n.Contains("Glow"))
                        lightPos.Add(t.position);
                }

                string patchText = "no on-screen unoccluded floor candidate";
                MapData map = EnemyNavigation.Map;
                MapZone zone = map != null ? map.Zone($"area{area}") : null;
                // Lee's 13 Nov ruling: a22 / a30 measure at a FIXED world point (chosen once), not a live search.
                if (cam != null && (area == 22 || area == 30) && !name.Contains("inside3m"))
                {
                    if (MV1356FixedFloorPoints.TryGetValue(area, out Vector3 fixedWp))
                    {
                        Vector3 fvp = cam.WorldToViewportPoint(fixedWp);
                        int fx0 = Mathf.RoundToInt(fvp.x * w), fy0 = Mathf.RoundToInt(fvp.y * h);
                        long fr = 0, fg = 0, fb = 0; int fn = 0;
                        for (int dy = -6; dy <= 6; dy++)
                            for (int dx = -6; dx <= 6; dx++)
                            {
                                int x = Mathf.Clamp(fx0 + dx, 0, w - 1), y = Mathf.Clamp(fy0 + dy, 0, h - 1);
                                Color32 c = px[y * w + x]; fr += c.r; fg += c.g; fb += c.b; fn++;
                            }
                        var fmean = new Color32((byte)(fr / fn), (byte)(fg / fn), (byte)(fb / fn), 255);
                        patchByShot[name] = fmean;
                        results[name] = $"p10={p10:F1} median={median:F1} FIXED floor patch RGB {fmean.r}/{fmean.g}/{fmean.b} at {fixedWp} (viewport {fvp.x:F2},{fvp.y:F2})";
                        return;
                    }
                    var scan = new System.Text.StringBuilder();
                    Rect sfp = zone != null ? zone.Footprint : default;
                    for (float sx = sfp.xMin + 1f; sx <= sfp.xMax - 1f; sx += 2f)
                        for (float sz = sfp.yMin + 1f; sz <= sfp.yMax - 1f; sz += 2f)
                        {
                            var swp = new Vector3(sx, 0f, sz);
                            Vector3 svp = cam.WorldToViewportPoint(swp);
                            if (svp.z <= 0f || svp.x < 0.08f || svp.x > 0.92f || svp.y < 0.08f || svp.y > 0.92f) continue;
                            Vector3 sfrom = cam.transform.position; Vector3 sdir = swp - sfrom;
                            if (Physics.Raycast(sfrom, sdir.normalized, out RaycastHit shit, sdir.magnitude - 0.3f, ~0, QueryTriggerInteraction.Ignore)) continue;
                            int cx0 = Mathf.RoundToInt(svp.x * w), cy0 = Mathf.RoundToInt(svp.y * h);
                            long sr = 0, sg = 0, sb2 = 0; int sn = 0;
                            for (int dy = -6; dy <= 6; dy++)
                                for (int dx = -6; dx <= 6; dx++)
                                {
                                    int x = Mathf.Clamp(cx0 + dx, 0, w - 1), y = Mathf.Clamp(cy0 + dy, 0, h - 1);
                                    Color32 c = px[y * w + x]; sr += c.r; sg += c.g; sb2 += c.b; sn++;
                                }
                            scan.Append($"\n   SCAN ({sx:F0},{sz:F0}) vp {svp.x:F2},{svp.y:F2} RGB {sr / sn}/{sg / sn}/{sb2 / sn}");
                        }
                    results[name] = $"p10={p10:F1} median={median:F1} NO FIXED POINT YET{scan}";
                    return;
                }
                if (cam != null && zone != null)
                {
                    Rect fp = zone.Footprint;
                    float best = -1f; Vector3 bestPos = default; Vector3 bestVp = default;
                    foreach (float margin in new[] { 0.25f, 0.12f })
                    {
                        for (float fx = fp.xMin + 1f; fx <= fp.xMax - 1f; fx += 1f)
                            for (float fz = fp.yMin + 1f; fz <= fp.yMax - 1f; fz += 1f)
                            {
                                var wp = new Vector3(fx, 0f, fz);
                                Vector3 vp = cam.WorldToViewportPoint(wp);
                                if (vp.z <= 0f || vp.x < margin || vp.x > 1f - margin || vp.y < margin || vp.y > 1f - margin) continue;
                                float minD = 999f;
                                foreach (Vector3 lp in lightPos) minD = Mathf.Min(minD, Vector2.Distance(new Vector2(fx, fz), new Vector2(lp.x, lp.z)));
                                foreach (var lr in lightRadius) minD = Mathf.Min(minD, Vector2.Distance(new Vector2(fx, fz), new Vector2(lr.pos.x, lr.pos.z)) - lr.r);
                                float centreScore = 1f - Vector2.Distance(new Vector2(vp.x, vp.y), new Vector2(0.5f, 0.5f));
                                if (minD < 2f || centreScore <= best) continue;
                                Vector3 from = cam.transform.position;
                                Vector3 dir = wp - from;
                                if (Physics.Raycast(from, dir.normalized, out RaycastHit hit, dir.magnitude - 0.3f, ~0, QueryTriggerInteraction.Ignore)) continue;
                                best = centreScore; bestPos = wp; bestVp = vp;
                            }
                        if (best >= 0f) break;
                    }
                    if (best >= 0f)
                    {
                        int cx = Mathf.RoundToInt(bestVp.x * w), cy = Mathf.RoundToInt(bestVp.y * h);
                        long r = 0, g = 0, b = 0; int n = 0;
                        for (int dy = -6; dy <= 6; dy++)
                            for (int dx = -6; dx <= 6; dx++)
                            {
                                int x = Mathf.Clamp(cx + dx, 0, w - 1), y = Mathf.Clamp(cy + dy, 0, h - 1);
                                Color32 c = px[y * w + x]; r += c.r; g += c.g; b += c.b; n++;
                            }
                        var mean = new Color32((byte)(r / n), (byte)(g / n), (byte)(b / n), 255);
                        patchByShot[name] = mean;
                        patchText = $"floor patch RGB {mean.r}/{mean.g}/{mean.b} at {bestPos} (>= 2 m from every light)";
                    }
                }
                results[name] = $"p10={p10:F1} median={median:F1} {patchText}";
            }

            var shots = new List<CaptureShot>();
            for (int i = 0; i < shotsSpec.Length; i++)
            {
                var spec = shotsSpec[i];
                string name = spec.insideCorner ? $"MV-1356-a{spec.area}-inside3m" : $"MV-1356-a{spec.area}";
                Func<Camera, IEnumerator> setup = i == 0 ? NoSetup : (cam => Frame(spec.area, spec.insideCorner));
                shots.Add(new CaptureShot(name, setup, measure: tex => Measure(name, spec.area, tex)));
            }

            return new CapturePreset
            {
                Key = "mv1356lookrollout",
                LogTag = "[MV1356Capture]",
                Flag = "-mv1356shot",
                ArmFile = "Temp/mv1356.arm",
                HeadlessMarker = "Temp/mv1356.headless",
                DoneFileName = "_mv1356_done.txt",
                Width = 1600,
                Height = 1000,
                DisableBrain = false,
                OutputDirs = new[] { outDir },
                TimeoutSeconds = 240,
                BeforeSceneLoad = () =>
                {
                    SaveSlotData data = SaveSystem.Load(0);
                    data.WorldIndex = WorldCatalog.IndexOf(WorldIds.Mothership);
                    SaveSystem.Save(0, data);
                    SaveSystem.ActiveSlot = 0;
                },
                Prepare = Prepare,
                Shots = shots,
                ExtraReport = () =>
                {
                    var sb = new System.Text.StringBuilder();
                    foreach (var spec in shotsSpec)
                    {
                        string name = spec.insideCorner ? $"MV-1356-a{spec.area}-inside3m" : $"MV-1356-a{spec.area}";
                        results.TryGetValue(name, out string line);
                        sb.Append($"{name}: {line ?? "NOT MEASURED"}" + (spec.targetMedian > 0 ? $" (target median {spec.targetMedian:F0} +/-10, p10 <= 22, floor 26/34/50 +/-12)" : "") + "\n");
                    }
                    if (patchByShot.TryGetValue("MV-1356-a5-inside3m", out Color32 a) && patchByShot.TryGetValue("MV-1356-a6-inside3m", out Color32 b))
                        sb.Append($"AC2 deck boundary delta (a5 vs a6) per channel: {Mathf.Abs(a.r - b.r)}/{Mathf.Abs(a.g - b.g)}/{Mathf.Abs(a.b - b.b)} (limit 8)\n");
                    return sb.ToString();
                },
            };
        }

        // ---- Mv1278EliteCheck (MV-1278 AC3) ----------------------------------------------------

        /// <summary>MV-1278 AC3: one capture of a World 5 (Mothership) area with at least one elite
        /// robot on screen. Same real-production-camera route <see cref="BuildMv1249MothershipLookCheck"/>
        /// already uses for this world (<see cref="DevModeController.TryJumpToArea"/> into the Hangar,
        /// "a1" — populated by its own cradles/garrison, see MV-1223/MV-1232), framed through the live
        /// <see cref="CinemachineBrain"/> rig, not a manual pose.
        ///
        /// A fresh spawn's own <c>eliteChancePct</c> roll (40% for the Mothership) is not good enough
        /// for a ONE-capture, no-iteration shot — so this re-stamps one already-spawned, live, eligible
        /// robot elite through the REAL production API, <see cref="RobotEnemy.Apply"/> with an
        /// <see cref="EnemyArchetype.WithElite"/>-flagged archetype — the same "construct the real thing
        /// directly, not a scripted pose" idiom <see cref="BuildMv1113SentinelArrival"/> already uses for
        /// its own guaranteed-content capture, not a bespoke test-only hook on <see cref="RobotEnemy"/>.
        /// </summary>
        private static CapturePreset BuildMv1278EliteCheck()
        {
            const string outDir = @"C:\Dev\MaxVsTheWorlds-Images\_screens";
            const string hangarArea = "a1";

            IEnumerator Prepare(Camera cam)
            {
                for (int i = 0; i < 6; i++) yield return null;   // let BackyardPath.Awake + MapStaticBatchRoot.Start finish

                var hud = FindFirstObjectByType<HudController>();
                if (hud != null) hud.gameObject.SetActive(false);

                if (!DevModeController.TryJumpToArea(hangarArea))
                    throw new CaptureAbortException($"DevModeController.TryJumpToArea(\"{hangarArea}\") found no map/player to jump");

                // Same "wait for the rig to settle" window BuildMv1249MothershipLookCheck's own
                // FrameArea uses — the deck relight, gate self-heal and Cinemachine follow damping all
                // need this before the frame is the production pose, not mid-transition.
                float until = Time.time + 3f;
                while (Time.time < until) yield return null;

                GameObject playerGo = GameObject.FindGameObjectWithTag("Player");
                if (playerGo == null) throw new CaptureAbortException("Mothership built no Player-tagged Max to frame against");
                Vector3 playerPos = playerGo.transform.position;

                WorldConfig cfg = FindFirstObjectByType<BackyardPath>()?.Cfg;
                if (cfg == null) throw new CaptureAbortException("Mothership built no BackyardPath/WorldConfig to resolve the elite's archetype from");

                RobotEnemy nearest = null;
                float nearestSqr = float.MaxValue;
                foreach (RobotEnemy r in RobotEnemy.Active)
                {
                    if (r == null || !r.IsAlive || !EliteRoll.IsEligibleKind(r.Kind)) continue;
                    float sqr = (r.transform.position - playerPos).sqrMagnitude;
                    if (sqr < nearestSqr) { nearestSqr = sqr; nearest = r; }
                }
                if (nearest == null) throw new CaptureAbortException($"Mothership {hangarArea} built no eligible live robot to mark elite");

                // The real spawn API, not a new test-only setter — see this preset's own doc comment.
                nearest.Apply(EnemyArchetype.For(nearest.Kind, cfg).WithElite(EliteAffix.None));

                for (int i = 0; i < 3; i++) yield return null;   // let TickBody/GroundAnchorVfx pick up the new elite's tag/ring
            }

            return new CapturePreset
            {
                Key = "mv1278eliteshot",
                LogTag = "[MV1278Capture]",
                Flag = "-mv1278shot",
                ArmFile = "Temp/mv1278.arm",
                HeadlessMarker = "Temp/mv1278.headless",
                DoneFileName = "_mv1278_done.txt",
                Width = 1600,
                Height = 1000,
                DisableBrain = false,   // the live production camera, never a manual pose
                OutputDirs = new[] { outDir },
                TimeoutSeconds = 90,
                BeforeSceneLoad = () =>
                {
                    SaveSlotData data = SaveSystem.Load(0);
                    data.WorldIndex = WorldCatalog.IndexOf(WorldIds.Mothership);
                    SaveSystem.Save(0, data);
                    SaveSystem.ActiveSlot = 0;
                },
                Prepare = Prepare,
                Shots = new List<CaptureShot> { new CaptureShot("MV-1278-elite-hangar", NoSetup) },
            };
        }

        // ---- Mv1274HangarCheck (MV-1274 AC1-6) ------------------------------------------------

        /// <summary>MV-1274's own one-shot capture + measurement check for the Hangar deck relight
        /// (areas 1-5): launched directly against the standalone .exe (no Editor involved — same
        /// "player pixels, not Editor pixels" route <see cref="BuildMv1250ReefLookCheck"/>/
        /// <see cref="BuildMv1063ReefFixCheck"/> already use), jumps to area a1 via
        /// <see cref="DevModeController.TryJumpToArea"/> (the same production entry point
        /// <see cref="BuildMv1249MothershipLookCheck"/> uses), hides the HUD, and measures every
        /// pixel-level AC the ticket gates the merge on: whole-frame luminance percentiles (AC1), a
        /// bare-floor patch's own mean RGB (AC2), a bloom pixel count plus a near-hazard-stripe
        /// brightness delta (AC3), a radial falloff profile from a wall lamp pool (AC4), and a
        /// per-robot body-vs-floor-ring luminance ratio for every robot in frame (AC5). Every world
        /// position it samples is found LIVE off the actual built scene graph (a "Wall Lamp"/"Launch
        /// Pad Hazard Stripes" GameObject under the real "Wall a1 *"/world dressing roots), not a
        /// guessed offset, so the measurements track whatever MV-1274's own dressing pass actually
        /// built. Reads the frame once via <see cref="Texture2D.GetPixels32"/> (not a
        /// <see cref="Texture2D.GetPixel"/> call per sample) — the bloom count alone touches every one
        /// of a 1600x1000 frame's 1.6M pixels, and GetPixel's per-call marshalling cost at that volume
        /// risks the preset's own 150s watchdog.</summary>
        private static CapturePreset BuildMv1274HangarCheck()
        {
            const string outDir = @"C:\Dev\MaxVsTheWorlds-Images\_screens";

            float p10 = -1f, median = -1f, p90 = -1f;
            float brightestPixelDiag = -1f;   // MV-1274 diagnostic only, see ExtraReport
            Color floorPatchRgb = new Color(-1f, -1f, -1f);
            int bloomPixelCount = -1;
            float hazardDelta = float.NaN;
            var falloffProfile = new List<float>();
            // Lee's 28 Oct triage decision (MV-1274 comment, overrides the ticket's original flat AC5):
            // the 2.5x ratio gates a robot only while it stands on dark deck (its own floor-ring mean
            // <=60 luma); a robot inside a lamp pool is exempt from the ratio and is instead gated on
            // "its eye is the brightest pixel cluster within 1m". Every robot's ratio is still reported
            // either way, per the same decision.
            const float DarkDeckRingLumaMax = 60f;
            var robotRatios = new List<(string name, float ratio, float ringMean, bool onDarkDeck, bool eyeFound, bool eyeBrightest,
                float bodyLuma, float bodyMax, float eyeLuma, bool eyeOccluded, string eyeOccludedReason, int bodySampleCount)>();

            // MV-1276: every sample this Measure() takes used to trust cam.WorldToViewportPoint plus a
            // raw pixel index with no occlusion test -- whatever was DRAWN at that pixel, never confirmed
            // against what was actually AT that world point. These three collect what IsUnoccludedSample
            // rejects, per AC, so a rejected sample is reported, never silently dropped or silently kept.
            var hazardRejections = new List<string>();
            var falloffRejections = new List<string>();
            var robotRejections = new List<string>();

            // MV-1277: AC4's own six falloff-step world positions, filled by the first (dressing-included)
            // shot's Measure regardless of accept/reject, so the second (dressing-excluded) shot re-samples
            // the IDENTICAL points rather than re-deriving the lamp/pool geometry a second time.
            var mv1277SamplePositions = new Vector3[6];
            bool mv1277SamplesResolved = false;
            var mv1277FalloffNoDressing = new List<float>();
            Renderer mv1277OccluderSample2 = null, mv1277OccluderSample5 = null;
            var mv1277ExcludedCounts = new Dictionary<string, int>();
            Vector3 mv1277CamPos = default;
            Quaternion mv1277CamRot = default;
            float mv1277CamFov = 0f;
            string mv1277PoseCheck = "not run (second shot never fired)";

            List<Renderer> Mv1277FindDressingRenderers()
            {
                var list = new List<Renderer>();
                int dressingLayer = LayerMask.NameToLayer(ShipKit.DressingLayerName);
                if (dressingLayer < 0) return list;
                foreach (Renderer r in FindObjectsByType<Renderer>(FindObjectsSortMode.None))
                    if (r.gameObject.layer == dressingLayer) list.Add(r);
                return list;
            }

            // MV-1277 AC3/AC4: re-samples the SAME six AC4 world positions against a different texture
            // (the dressing-excluded shot's own render) -- a small deliberate duplicate of Measure()'s own
            // ToPixel/SampleMeanLuma rather than a refactor of it, so AC1/AC2/AC3/AC5's existing, already-
            // triaged logic is untouched by this ticket's tight slice.
            List<float> Mv1277SampleFalloffLuma(Texture2D tex)
            {
                var result = new List<float>();
                if (!mv1277SamplesResolved) return result;

                Camera cam = Camera.main;
                int w = tex.width, h = tex.height;
                Color32[] px = tex.GetPixels32();
                float Luma(Color32 c) => 0.2126f * c.r + 0.7152f * c.g + 0.0722f * c.b;

                Vector2Int ToPixel(Vector3 worldPos)
                {
                    Vector3 vp = cam.WorldToViewportPoint(worldPos);
                    return new Vector2Int(Mathf.RoundToInt(vp.x * w), Mathf.RoundToInt(vp.y * h));
                }

                float SampleMeanLuma(Vector3 worldPos, int boxHalf)
                {
                    Vector2Int p = ToPixel(worldPos);
                    double sum = 0; int count = 0;
                    for (int dy = -boxHalf; dy <= boxHalf; dy++)
                    {
                        int y = p.y + dy;
                        if (y < 0 || y >= h) continue;
                        for (int dx = -boxHalf; dx <= boxHalf; dx++)
                        {
                            int x = p.x + dx;
                            if (x < 0 || x >= w) continue;
                            sum += Luma(px[y * w + x]);
                            count++;
                        }
                    }
                    return count > 0 ? (float)(sum / count) : -1f;
                }

                foreach (Vector3 pos in mv1277SamplePositions) result.Add(SampleMeanLuma(pos, 2));
                return result;
            }

            string Mv1277Verdict()
            {
                if (falloffProfile.Count < 6 || mv1277FalloffNoDressing.Count < 6)
                    return "AC4 VERDICT: incomplete falloff profile (an occlusion rejection or a missing " +
                        "wall lamp/pool) -- cannot settle samples 2/5 from this capture.";

                // One 8-bit luma step: a deterministic re-render of the identical frame, with only the
                // Dressing layer's visibility changed, draws either the exact same pixel (delta 0, modulo
                // float/AA slop well under 1 unit) or a genuinely different one (an occluder actually
                // removed) -- there is no real-valued noise floor between those two outcomes at this
                // 5x5-px sample box size to tune a bigger threshold against.
                const float Threshold = 1.0f;
                float d2 = falloffProfile[2] - mv1277FalloffNoDressing[2];
                float d5 = falloffProfile[5] - mv1277FalloffNoDressing[5];
                bool moved2 = Mathf.Abs(d2) > Threshold;
                bool moved5 = Mathf.Abs(d5) > Threshold;

                if (!moved2 && !moved5)
                    return $"AC4 VERDICT: samples 2/5 are genuine floor luminance and MV-1274's AC4 is a " +
                        $"lighting defect, not a measurement one (delta s2={d2:F1} s5={d5:F1}, both under " +
                        $"the {Threshold:F1}-luma threshold).";

                var who = new List<string>();
                if (moved2 && mv1277OccluderSample2 != null) who.Add(mv1277OccluderSample2.name);
                if (moved5 && mv1277OccluderSample5 != null) who.Add(mv1277OccluderSample5.name);
                if (who.Count > 0)
                    return $"AC4 VERDICT: samples 2/5 were occluded by {string.Join(", ", who)} " +
                        $"(delta s2={d2:F1} s5={d5:F1}, threshold {Threshold:F1}).";

                return $"AC4 VERDICT: ambiguous -- sample(s) moved when dressing was excluded (delta " +
                    $"s2={d2:F1} s5={d5:F1}) but the bounds-based classifier named no specific occluder. " +
                    $"A number that would settle it: re-run with a wider candidate set than the Dressing " +
                    $"layer (the classifier only ever sees what MV-1277 tagged), or inspect " +
                    $"rig-mv1274hangarcheck PNGs side by side at sample 2/5's own screen position.";
            }

            Transform FindNamed(string name)
            {
                foreach (Transform t in FindObjectsByType<Transform>(FindObjectsSortMode.None))
                    if (t.name == name) return t;
                return null;
            }

            // MV-1274 round 3: the first "Wall Lamp" found on any wall is always panel index 0 --
            // the lamp nearest that wall's own start endpoint, i.e. right at a room CORNER. Two
            // perpendicular walls' corner lamps sit only ~2.1 m apart there (each wall's first lamp
            // is ~1.5 m from the shared corner along its own run), well inside their own 1.6 m pool
            // radius of each other -- so a corner lamp's "outward into the room" probe walks straight
            // through the ADJACENT wall's own pool, not its own far-side neighbour along the same
            // wall (lamps on the SAME wall are a full 6 m apart by construction, see
            // ShipKit.BuildBulkheadPanel's "i % 2 == 0" placement on a 3 m panel pitch -- well clear
            // of a 2 m probe). That is the real cause of comment 6's rise-then-fall-then-rise profile,
            // not a same-wall neighbour. Pick the lamp with the LARGEST minimum distance to every
            // other lamp instead, so the probe only ever walks through its own pool's true falloff.
            // MV-1277 settled AC4's samples 2/5 (previously pinned within 5 luma of the frame's own
            // brightest pixel across three rounds): they were occluded by the Hangar Bay's own painted
            // launch ring ("Ring Outer Gold"/"Ring Inner Cyan", ShipKit.BuildLaunchRingMarking) -- a
            // collider-free dressing element a Physics.Raycast can never see (ShipKit is deliberately
            // collider-free, see IsUnoccludedSample's own doc), confirmed by a culling-mask differential
            // capture (delta s2=175.9 s5=198.6 with the ring excluded). Not a lighting defect -- the
            // isolation-ranked lamp this used to always pick happens to sit close enough to the ring
            // (ring radius 6 m, centred near one wall) that its own 2 m outward probe line walks across
            // it. Rather than report that occluded reading as the floor's own falloff, walk the
            // isolation-ranked candidates and skip any whose six falloff points the ring (or any other
            // collider-free dressing) draws over, using the same FindColliderFreeOccluder MV-1277 built
            // to confirm this.
            Transform FindWallLamp()
            {
                var lamps = new List<Transform>();
                foreach (string side in new[] { "N", "E", "S", "W" })
                {
                    Transform wall = FindNamed($"Wall a1 {side}");
                    if (wall == null) continue;
                    foreach (Transform child in wall.GetComponentsInChildren<Transform>(true))
                        if (child.name == "Wall Lamp") lamps.Add(child);
                }
                if (lamps.Count == 0) return null;

                var byIsolation = new List<(Transform lamp, float minDist)>();
                foreach (Transform candidate in lamps)
                {
                    float minDist = float.MaxValue;
                    foreach (Transform other in lamps)
                    {
                        if (other == candidate) continue;
                        minDist = Mathf.Min(minDist, Vector3.Distance(candidate.position, other.position));
                    }
                    byIsolation.Add((candidate, minDist));
                }
                byIsolation.Sort((a, b) => b.minDist.CompareTo(a.minDist));

                Camera cam = Camera.main;
                var dressing = Mv1277FindDressingRenderers();
                foreach (var (candidate, _) in byIsolation)
                {
                    Transform step0 = candidate.parent.Find("Pool Step 0");
                    if (step0 == null) continue;
                    Vector3 lampGround = new Vector3(candidate.position.x, 0f, candidate.position.z);
                    Vector3 poolCentre = new Vector3(step0.position.x, 0f, step0.position.z);
                    Vector3 dir = (poolCentre - lampGround).sqrMagnitude > 0.0001f
                        ? (poolCentre - lampGround).normalized
                        : Vector3.forward;

                    bool clear = true;
                    for (float d = 0.1f; d <= 2.0f; d += 0.33f)
                    {
                        if (CaptureDirector.FindColliderFreeOccluder(cam, poolCentre + dir * d, dressing) != null)
                        {
                            clear = false;
                            break;
                        }
                    }
                    if (clear) return candidate;
                }

                // No candidate's line is fully clear of collider-free dressing -- fall back to the most
                // isolated lamp (the old behaviour), so Measure() still reports whatever it finds rather
                // than returning null outright. falloffRejections/the occlusion-validated loop below still
                // name and drop any sample this lamp's own line is occluded at, rather than silently
                // measuring the occluder.
                return byIsolation[0].lamp;
            }

            IEnumerator Prepare(Camera cam)
            {
                for (int i = 0; i < 6; i++) yield return null;   // let BackyardPath.Awake + MapStaticBatchRoot.Start finish

                if (!DevModeController.TryJumpToArea("a1"))
                    throw new CaptureAbortException("DevModeController.TryJumpToArea(\"a1\") found no map/player to jump");

                float until = Time.time + 3f;   // same settle window BuildMv1249MothershipLookCheck uses
                while (Time.time < until) yield return null;

                var hud = FindFirstObjectByType<HudController>();
                if (hud != null) hud.gameObject.SetActive(false);
            }

            float Percentile(List<float> sorted, float p)
            {
                if (sorted.Count == 0) return 0f;
                if (sorted.Count == 1) return sorted[0];
                float idx = p * (sorted.Count - 1);
                int lo = Mathf.FloorToInt(idx);
                int hi = Mathf.CeilToInt(idx);
                return lo == hi ? sorted[lo] : Mathf.Lerp(sorted[lo], sorted[hi], idx - lo);
            }

            void Measure(Texture2D tex)
            {
                Camera cam = Camera.main;
                int w = tex.width, h = tex.height;
                Color32[] px = tex.GetPixels32();

                float Luma(Color32 c) => 0.2126f * c.r + 0.7152f * c.g + 0.0722f * c.b;

                // MV-1276: AC3/AC4/AC5's own occlusion gate -- the floor's own StructuralFloor marker,
                // same identity MapRuntime.Build and StormdrainKit.MakeWalkable already tag the real
                // floor/walkable-floor colliders with, so this never has to re-derive "what counts as
                // floor" from shape or name.
                bool IsFloorCollider(Collider c) => c.GetComponentInParent<StructuralFloor>() != null;

                Vector2Int ToPixel(Vector3 worldPos)
                {
                    Vector3 vp = cam.WorldToViewportPoint(worldPos);
                    return new Vector2Int(Mathf.RoundToInt(vp.x * w), Mathf.RoundToInt(vp.y * h));
                }

                Color SampleMeanRgb(Vector3 worldPos, int boxHalf)
                {
                    Vector2Int p = ToPixel(worldPos);
                    double r = 0, g = 0, b = 0; int count = 0;
                    for (int dy = -boxHalf; dy <= boxHalf; dy++)
                    {
                        int y = p.y + dy;
                        if (y < 0 || y >= h) continue;
                        for (int dx = -boxHalf; dx <= boxHalf; dx++)
                        {
                            int x = p.x + dx;
                            if (x < 0 || x >= w) continue;
                            Color32 c = px[y * w + x];
                            r += c.r; g += c.g; b += c.b; count++;
                        }
                    }
                    return count > 0 ? new Color((float)(r / count) / 255f, (float)(g / count) / 255f, (float)(b / count) / 255f) : new Color(-1f, -1f, -1f);
                }

                float SampleMeanLuma(Vector3 worldPos, int boxHalf)
                {
                    Vector2Int p = ToPixel(worldPos);
                    double sum = 0; int count = 0;
                    for (int dy = -boxHalf; dy <= boxHalf; dy++)
                    {
                        int y = p.y + dy;
                        if (y < 0 || y >= h) continue;
                        for (int dx = -boxHalf; dx <= boxHalf; dx++)
                        {
                            int x = p.x + dx;
                            if (x < 0 || x >= w) continue;
                            sum += Luma(px[y * w + x]);
                            count++;
                        }
                    }
                    return count > 0 ? (float)(sum / count) : -1f;
                }

                bool InFrame(Vector3 worldPos, float margin)
                {
                    Vector3 vp = cam.WorldToViewportPoint(worldPos);
                    return vp.z > 0f && vp.x >= margin && vp.x <= 1f - margin && vp.y >= margin && vp.y <= 1f - margin;
                }

                // AC5 round 6: "the mean body luminance" read off every visible pixel of the robot's own
                // silhouette, not one fixed offset point. The 22/28 Oct rounds all sampled a single
                // feetPos+0.4m patch; round 5's Gunner 1.82x miss turned out to be that one patch landing
                // on the combined mesh's non-glowing Dark/Cool submesh rather than Gunner_Body (only
                // RobotRig's _bodyMaterialIndex submesh receives the Hangar glow write) -- re-aiming the
                // single point AT that submesh would narrow the AC's own measurement to the only place
                // it can pass, so this scans the robot's projected screen bounds instead and accepts
                // whatever pixels a real camera-to-pixel ray actually resolves to this robot's own
                // collider, exactly as every other AC5 sample is validated.
                // MV-1274 AC5 round 7 (29 Oct triage): also tracks the MAX over this same strided
                // sample set, so the eye-brightest gate below can compare the eye's own max against the
                // body's own max -- not a max against a MEAN, which let a body whose glowing submesh
                // clips the frame ceiling while its other submeshes drag the mean down still "win"
                // against an eye that never actually got brighter (log: pool Rusher body mean 199.4
                // against eye 221.5, scored PASS, while the glowing submesh itself was already at
                // 232.287). Same stride-3 sample, no extra raycasts -- just one more running value.
                (float mean, float max, int count) SampleRobotBodyMeanLuma(RobotEnemy targetRobot, Bounds worldBounds)
                {
                    float minVx = float.MaxValue, maxVx = float.MinValue, minVy = float.MaxValue, maxVy = float.MinValue;
                    bool anyInFront = false;
                    for (int i = 0; i < 8; i++)
                    {
                        Vector3 corner = new Vector3(
                            (i & 1) != 0 ? worldBounds.max.x : worldBounds.min.x,
                            (i & 2) != 0 ? worldBounds.max.y : worldBounds.min.y,
                            (i & 4) != 0 ? worldBounds.max.z : worldBounds.min.z);
                        Vector3 vp = cam.WorldToViewportPoint(corner);
                        if (vp.z <= 0f) continue;
                        anyInFront = true;
                        minVx = Mathf.Min(minVx, vp.x); maxVx = Mathf.Max(maxVx, vp.x);
                        minVy = Mathf.Min(minVy, vp.y); maxVy = Mathf.Max(maxVy, vp.y);
                    }
                    if (!anyInFront) return (-1f, -1f, 0);

                    int pxMinX = Mathf.Clamp(Mathf.FloorToInt(minVx * w), 0, w - 1);
                    int pxMaxX = Mathf.Clamp(Mathf.CeilToInt(maxVx * w), 0, w - 1);
                    int pxMinY = Mathf.Clamp(Mathf.FloorToInt(minVy * h), 0, h - 1);
                    int pxMaxY = Mathf.Clamp(Mathf.CeilToInt(maxVy * h), 0, h - 1);

                    // Every 3rd pixel each axis: dense enough for an honest mean across a robot that
                    // spans on the order of 100x150 px at this camera distance, without a per-pixel
                    // raycast sweep (up to ~3-4k rays otherwise, times every robot in frame) risking
                    // the preset's own 150s watchdog.
                    const int Stride = 3;
                    double sum = 0; int count = 0; float maxLuma = -1f;
                    for (int y = pxMinY; y <= pxMaxY; y += Stride)
                    {
                        for (int x = pxMinX; x <= pxMaxX; x += Stride)
                        {
                            Vector3 vpPoint = new Vector3((x + 0.5f) / w, (y + 0.5f) / h, 0f);
                            Ray ray = cam.ViewportPointToRay(vpPoint);
                            if (!Physics.Raycast(ray, out RaycastHit hit, cam.farClipPlane, ~0, QueryTriggerInteraction.Ignore))
                                continue;
                            if (hit.collider.GetComponentInParent<RobotEnemy>() != targetRobot) continue;
                            float sampleLuma = Luma(px[y * w + x]);
                            sum += sampleLuma;
                            count++;
                            if (sampleLuma > maxLuma) maxLuma = sampleLuma;
                        }
                    }
                    return count > 0 ? ((float)(sum / count), maxLuma, count) : (-1f, -1f, 0);
                }

                // AC5 round 6: the eye's own "brightest pixel CLUSTER within 1m" (the 28 Oct decision's
                // own wording) read as a MAX over the eye renderer's own projected bounds, not a small
                // fixed-size box mean anchored on one world point. TryGetEyeWorldPosition's single point
                // plus a 5x5 box is the same class of error SampleRobotBodyMeanLuma just fixed for the
                // body: a small additive lens sprite can sit off-centre in that box, diluting the read
                // with the dark socket around it rather than the lit cluster itself.
                (float max, int count) SampleRobotMaxLumaInBounds(RobotEnemy targetRobot, Bounds worldBounds)
                {
                    float minVx = float.MaxValue, maxVx = float.MinValue, minVy = float.MaxValue, maxVy = float.MinValue;
                    bool anyInFront = false;
                    for (int i = 0; i < 8; i++)
                    {
                        Vector3 corner = new Vector3(
                            (i & 1) != 0 ? worldBounds.max.x : worldBounds.min.x,
                            (i & 2) != 0 ? worldBounds.max.y : worldBounds.min.y,
                            (i & 4) != 0 ? worldBounds.max.z : worldBounds.min.z);
                        Vector3 vp = cam.WorldToViewportPoint(corner);
                        if (vp.z <= 0f) continue;
                        anyInFront = true;
                        minVx = Mathf.Min(minVx, vp.x); maxVx = Mathf.Max(maxVx, vp.x);
                        minVy = Mathf.Min(minVy, vp.y); maxVy = Mathf.Max(maxVy, vp.y);
                    }
                    if (!anyInFront) return (-1f, 0);

                    // A one-pixel pad: the eye renderer's own bounds are typically small (a lens
                    // sprite), so every pixel is scanned -- no stride needed, unlike the whole-body scan.
                    int pxMinX = Mathf.Clamp(Mathf.FloorToInt(minVx * w) - 1, 0, w - 1);
                    int pxMaxX = Mathf.Clamp(Mathf.CeilToInt(maxVx * w) + 1, 0, w - 1);
                    int pxMinY = Mathf.Clamp(Mathf.FloorToInt(minVy * h) - 1, 0, h - 1);
                    int pxMaxY = Mathf.Clamp(Mathf.CeilToInt(maxVy * h) + 1, 0, h - 1);

                    float max = -1f; int count = 0;
                    for (int y = pxMinY; y <= pxMaxY; y++)
                    {
                        for (int x = pxMinX; x <= pxMaxX; x++)
                        {
                            Vector3 vpPoint = new Vector3((x + 0.5f) / w, (y + 0.5f) / h, 0f);
                            Ray ray = cam.ViewportPointToRay(vpPoint);
                            if (!Physics.Raycast(ray, out RaycastHit hit, cam.farClipPlane, ~0, QueryTriggerInteraction.Ignore))
                                continue;
                            if (hit.collider.GetComponentInParent<RobotEnemy>() != targetRobot) continue;
                            float l = Luma(px[y * w + x]);
                            if (l > max) max = l;
                            count++;
                        }
                    }
                    return count > 0 ? (max, count) : (-1f, 0);
                }

                // AC1: whole-frame luminance percentiles (every 4th pixel, same step BuildMv1249MothershipLookCheck uses).
                var lumas = new List<float>((w / 4 + 1) * (h / 4 + 1));
                for (int y = 0; y < h; y += 4)
                    for (int x = 0; x < w; x += 4)
                        lumas.Add(Luma(px[y * w + x]));
                lumas.Sort();
                p10 = Percentile(lumas, 0.10f);
                median = Percentile(lumas, 0.50f);
                p90 = Percentile(lumas, 0.90f);

                // AC2: a bare floor patch, >= 2 m from any found wall lamp and off the launch pad --
                // both found live off the built scene, not assumed.
                BackyardPath path = FindFirstObjectByType<BackyardPath>();
                MapZone area1 = null;
                if (path != null && path.Map != null && path.Map.zones != null)
                    foreach (MapZone z in path.Map.zones) if (z != null && z.id == "area1") { area1 = z; break; }

                var lampPositions = new List<Vector3>();
                foreach (string side in new[] { "N", "E", "S", "W" })
                {
                    Transform wall = FindNamed($"Wall a1 {side}");
                    if (wall == null) continue;
                    foreach (Transform child in wall.GetComponentsInChildren<Transform>(true))
                        if (child.name == "Wall Lamp") lampPositions.Add(child.position);
                }

                Transform hazard = FindNamed("Launch Pad Hazard Stripes");
                Rect? padRect = null;
                Renderer hazardRenderer = hazard != null ? hazard.GetComponentInChildren<Renderer>() : null;
                if (hazardRenderer != null)
                {
                    Bounds hb = hazardRenderer.bounds;
                    padRect = new Rect(hb.min.x - 4f, hb.min.z - 4f, hb.size.x + 8f, hb.size.z + 8f);
                }

                Vector3 floorPatchPos = default;
                if (area1 != null)
                {
                    Rect fp = area1.Footprint;
                    float bestScore = -1f;
                    for (float fx = fp.xMin + 2f; fx <= fp.xMax - 2f; fx += 2f)
                    {
                        for (float fz = fp.yMin + 2f; fz <= fp.yMax - 2f; fz += 2f)
                        {
                            if (padRect.HasValue && padRect.Value.Contains(new Vector2(fx, fz))) continue;

                            float minDist = lampPositions.Count > 0 ? float.MaxValue : 999f;
                            foreach (Vector3 lamp in lampPositions)
                                minDist = Mathf.Min(minDist, Vector2.Distance(new Vector2(fx, fz), new Vector2(lamp.x, lamp.z)));

                            if (minDist > bestScore) { bestScore = minDist; floorPatchPos = new Vector3(fx, 0f, fz); }
                        }
                    }
                }
                floorPatchRgb = SampleMeanRgb(floorPatchPos, 6);
                float floorPatchLuma = Luma(new Color32(
                    (byte)Mathf.RoundToInt(floorPatchRgb.r * 255f),
                    (byte)Mathf.RoundToInt(floorPatchRgb.g * 255f),
                    (byte)Mathf.RoundToInt(floorPatchRgb.b * 255f), 255));

                // AC3: bloom pixel count across the whole frame, plus the near-hazard-stripe delta.
                int bloomCount = 0;
                float brightest = 0f;
                for (int i = 0; i < px.Length; i++)
                {
                    float lm = Luma(px[i]);
                    if (lm > 230f) bloomCount++;
                    if (lm > brightest) brightest = lm;
                }
                bloomPixelCount = bloomCount;
                brightestPixelDiag = brightest;

                if (hazardRenderer != null)
                {
                    // MV-1276: MV-1274's AC3 asks about "pixels within 0.3 m outside the hazard stripe"
                    // -- a band, all round -- not the single north-edge point this used to read alone.
                    // Round 3 widened the stripe chasing that one number and reported the result reads
                    // as a solid garish bar, not a neon accent: the single-point probe was steering the
                    // build away from the look, not measuring it. Each edge point is occlusion-validated
                    // the same way AC4/AC5 now are, and a rejected edge is reported, never dropped silently.
                    Bounds hb = hazardRenderer.bounds;
                    var edgeSamples = new (string label, Vector3 pos)[]
                    {
                        ("N", new Vector3(hb.center.x, 0.02f, hb.max.z + 0.15f)),
                        ("S", new Vector3(hb.center.x, 0.02f, hb.min.z - 0.15f)),
                        ("E", new Vector3(hb.max.x + 0.15f, 0.02f, hb.center.z)),
                        ("W", new Vector3(hb.min.x - 0.15f, 0.02f, hb.center.z)),
                    };

                    float deltaSum = 0f; int deltaCount = 0;
                    foreach (var (label, pos) in edgeSamples)
                    {
                        if (CaptureDirector.IsUnoccludedSample(cam, pos, IsFloorCollider, out string reason))
                        {
                            deltaSum += SampleMeanLuma(pos, 2) - floorPatchLuma;
                            deltaCount++;
                        }
                        else
                        {
                            hazardRejections.Add($"{label}:{reason}");
                        }
                    }
                    hazardDelta = deltaCount > 0 ? deltaSum / deltaCount : float.NaN;
                }

                // AC4: falloff profile from a wall lamp pool centre outward 2 m toward the room.
                // The pool itself (ShipKit.BuildGraduatedPool's "Pool Step 0"..4) sits ~1.44 m inset
                // from the wall under HangarLightPoolRadius*0.9 -- NOT at the wall-mounted "Wall Lamp"
                // fixture's own position. Sampling outward from the wall lamp instead of the pool's own
                // built centre starts the profile well short of the light and walks INTO it before
                // walking back out, which reads as a false rise-then-fall rather than a falloff.
                Transform wallLamp = FindWallLamp();
                Transform poolStep0 = wallLamp != null ? wallLamp.parent.Find("Pool Step 0") : null;
                if (wallLamp != null && poolStep0 != null)
                {
                    Vector3 wallLampGround = new Vector3(wallLamp.position.x, 0f, wallLamp.position.z);
                    Vector3 poolCentre = new Vector3(poolStep0.position.x, 0f, poolStep0.position.z);
                    // Sample straight on along the wall-to-pool line (the pool's own build direction,
                    // ShipKit.BuildWallLamp's "n") rather than toward the room's geometric centre --
                    // "toward room centre" can run near-parallel to the wall on a short end wall and
                    // wander into a NEIGHBOURING lamp pool spaced "every 4-6 m" along the same run,
                    // which reads as a false rise after the fall rather than this pool's own gradient.
                    Vector3 toCentre = (poolCentre - wallLampGround).sqrMagnitude > 0.0001f
                        ? (poolCentre - wallLampGround).normalized
                        : Vector3.forward;
                    // MV-1276: every step used to read whatever pixel ToPixel landed on with no check
                    // that it was the floor -- this is the defect two of AC4's six samples pinned on
                    // across three relighting rounds (within 5 luma of the frame's own brightest pixel,
                    // unmoved by halving the pool or changing which lamp was probed: not reading the
                    // pool at all). A rejected step is omitted from the profile and named in the report,
                    // never silently measured as if it were the floor.
                    //
                    // MV-1277 settled that those two samples were never a lighting defect at all: they
                    // were occluded by the Hangar Bay's own collider-free launch-ring dressing, which
                    // IsUnoccludedSample's Physics.Raycast can never see. FindWallLamp above now already
                    // skips any lamp whose own line crosses collider-free dressing -- this check is the
                    // same guarantee, asserted rather than assumed, so a future dressing change that
                    // creeps back across every remaining lamp's line is still caught and named here
                    // instead of silently measured as if it were the floor.
                    var mv1277Dressing = Mv1277FindDressingRenderers();
                    int mv1277StepIndex = 0;
                    for (float d = 0.1f; d <= 2.0f; d += 0.33f)
                    {
                        Vector3 samplePos = poolCentre + toCentre * d;
                        if (mv1277StepIndex < mv1277SamplePositions.Length) mv1277SamplePositions[mv1277StepIndex] = samplePos;
                        Renderer freeOccluder = CaptureDirector.FindColliderFreeOccluder(cam, samplePos, mv1277Dressing);
                        if (freeOccluder != null)
                            falloffRejections.Add($"d={d:F2}:occluded-by:{freeOccluder.name}");
                        else if (CaptureDirector.IsUnoccludedSample(cam, samplePos, IsFloorCollider, out string reason))
                            falloffProfile.Add(SampleMeanLuma(samplePos, 2));
                        else
                            falloffRejections.Add($"d={d:F2}:{reason}");
                        mv1277StepIndex++;
                    }
                    mv1277SamplesResolved = mv1277StepIndex >= mv1277SamplePositions.Length;

                    // MV-1277: name whatever collider-free dressing/VFX sits between cam and samples 2/5
                    // specifically (MV-1274's own two stuck falloff samples) -- found HERE, with every
                    // dressing renderer still visible, so the classifier sees exactly what this very
                    // capture actually drew at that screen position.
                    if (mv1277SamplesResolved)
                    {
                        mv1277OccluderSample2 = CaptureDirector.FindColliderFreeOccluder(cam, mv1277SamplePositions[2], mv1277Dressing);
                        mv1277OccluderSample5 = CaptureDirector.FindColliderFreeOccluder(cam, mv1277SamplePositions[5], mv1277Dressing);
                    }
                }

                // MV-1277 AC2: the pose this capture actually rendered from, so the second (dressing-
                // excluded) shot can assert identity against it rather than assume it.
                mv1277CamPos = cam.transform.position;
                mv1277CamRot = cam.transform.rotation;
                mv1277CamFov = cam.fieldOfView;

                // AC5: per-robot body-vs-floor-ring luminance ratio for every robot in frame.
                foreach (RobotEnemy robot in FindObjectsByType<RobotEnemy>(FindObjectsSortMode.None))
                {
                    if (robot == null || !robot.isActiveAndEnabled) continue;

                    // MV-1276 (triage, AC2): robot.transform.position is the CharacterController's own
                    // CENTRE, not its feet -- EnemyArchetype.Of(robot.Kind).SpawnHeight is the exact
                    // "ground clearance" every spawn path adds on top of floor height (same idiom
                    // RobotRig.BuildModel uses to drop its model's feet pivot to the floor). Without this,
                    // every ring/body sample floated SpawnHeight above the real StructuralFloor surface --
                    // for a1's Turret garrison (colliderHeight 1.0 m -> SpawnHeight 0.5 m) that put the
                    // ring points 0.5 m above the floor, well outside IsUnoccludedSample's tight
                    // dist+OcclusionTolerance raycast budget, so every sample reported "no-collider-hit".
                    Vector3 feetPos = robot.transform.position;
                    feetPos.y -= EnemyArchetype.Of(robot.Kind).SpawnHeight;

                    // AC5 round 6: mean over every visible pixel of the robot's own silhouette (see
                    // SampleRobotBodyMeanLuma's own doc) rather than one fixed feetPos+0.4m point.
                    if (!robot.TryGetComponent(out MaxWorlds.VFX.RobotRig bodyRig) ||
                        !bodyRig.TryGetBodyWorldBounds(out Bounds bodyBounds))
                    {
                        robotRejections.Add($"{robot.name}:body:no-renderer-bounds");
                        continue;
                    }
                    (float bodyLuma, float bodyMax, int bodySampleCount) = SampleRobotBodyMeanLuma(robot, bodyBounds);
                    if (bodyLuma < 0f)
                    {
                        robotRejections.Add($"{robot.name}:body:no-visible-pixels");
                        continue;
                    }

                    float ringSum = 0f; int ringCount = 0;
                    for (int a = 0; a < 8; a++)
                    {
                        float ang = a / 8f * Mathf.PI * 2f;
                        Vector3 ringPos = feetPos + new Vector3(Mathf.Cos(ang), 0f, Mathf.Sin(ang)) * 0.75f;
                        if (!InFrame(ringPos, 0f)) continue;

                        // MV-1276: a1's garrison stands two turrets 1.6 m apart, so each turret's own
                        // 0.75 m ring passes within 0.05 m of its neighbour's -- a ring point can land
                        // on the NEIGHBOURING robot instead of the floor. Reject that point rather than
                        // average a robot's own brightness into its neighbour's floor-ring denominator.
                        if (!CaptureDirector.IsUnoccludedSample(cam, ringPos, IsFloorCollider, out string ringReason))
                        {
                            robotRejections.Add($"{robot.name}:ring{a}:{ringReason}");
                            continue;
                        }
                        ringSum += SampleMeanLuma(ringPos, 2);
                        ringCount++;
                    }
                    if (ringCount == 0) continue;
                    float ringMean = ringSum / ringCount;
                    if (ringMean <= 0.5f) continue;

                    // Lee's 28 Oct decision: a robot inside a lamp pool (ring mean > DarkDeckRingLumaMax)
                    // is exempt from the ratio and gated instead on its eye being the brightest pixel
                    // cluster within 1m -- compared against the same body/ring samples already taken,
                    // not a fresh sample set, so this adds one sample per robot, not a new pass.
                    bool onDarkDeck = ringMean <= DarkDeckRingLumaMax;
                    bool eyeFound = false, eyeBrightest = false, eyeOccluded = false;
                    float eyeLuma = -1f;
                    string eyeOccludedReason = null;
                    // AC5 round 6: "brightest pixel cluster" read honestly off the eye renderer's own
                    // bounds (see SampleRobotMaxLumaInBounds's own doc), not TryGetEyeWorldPosition's
                    // single point plus a small fixed box -- that single-point gate turned out to be
                    // the SAME class of error as the body's old one-patch sample: this round's own
                    // capture log shows it returning "no-collider-hit" for pool robots whose eye the
                    // sweep below has no trouble finding. The sweep's own pixel count is now the gate;
                    // the single point is only consulted afterward, to label a genuine empty sweep with
                    // a human-readable reason (occluded-by:X) for the rejection log below.
                    if (robot.TryGetComponent(out MaxWorlds.VFX.RobotRig rig) && rig.TryGetEyeWorldBounds(out Bounds eyeBounds))
                    {
                        (float maxLuma, int eyeSweepCount) = SampleRobotMaxLumaInBounds(robot, eyeBounds);
                        if (eyeSweepCount > 0)
                        {
                            eyeFound = true;
                            eyeLuma = maxLuma;
                            // "brightest... within 1m": compared against this same robot's own body
                            // sample and its floor ring (both already within 1m), not a wider sweep --
                            // the ring is the brightest thing nearby a pool robot could lose to.
                            //
                            // MV-1274 AC5 round 7 (29 Oct triage): against bodyMAX, not bodyLuma (the
                            // body's MEAN) -- a mean compares the eye's brightest pixel against the
                            // body's average, so a body whose one glowing submesh already clips the
                            // frame ceiling while its other submeshes stay dark still "wins" on mean
                            // even though no body pixel is actually brighter than the eye.
                            eyeBrightest = eyeLuma > bodyMax && eyeLuma > ringMean;
                        }
                        else
                        {
                            // 28 Oct triage: "an occluded eye is not a dim eye" -- the Rusher that failed
                            // for eye:occluded-by:Max (Greybox) had the player standing in front of it,
                            // not a dim eye. Reported distinctly below (NOT MEASURED), never scored as a
                            // pass and never silently dropped -- the gate stays as strong as it is.
                            eyeOccluded = true;
                            if (rig.TryGetEyeWorldPosition(out Vector3 eyePos) &&
                                !CaptureDirector.IsUnoccludedSample(cam, eyePos,
                                    c => c.GetComponentInParent<RobotEnemy>() == robot, out string eyeReason))
                            {
                                eyeOccludedReason = eyeReason;
                            }
                            else
                            {
                                eyeOccludedReason = "no-visible-pixels-in-bounds";
                            }
                            robotRejections.Add($"{robot.name}:eye:{eyeOccludedReason}");
                        }
                    }

                    robotRatios.Add((robot.name, bodyLuma / ringMean, ringMean, onDarkDeck, eyeFound, eyeBrightest,
                        bodyLuma, bodyMax, eyeLuma, eyeOccluded, eyeOccludedReason, bodySampleCount));
                }
            }

            // MV-1277: the second shot of the differential pair -- identical pose to the first (asserted
            // below, not assumed), the Dressing layer's own renderers excluded from cam.cullingMask.
            // Nothing in this Setup yields a frame (no `yield return null`), so no Update/Cinemachine tick
            // runs between the two Capture() calls in CaptureDirector.Run's own shot loop -- the pose
            // really is bit-identical before the assertion below ever has to reject anything.
            IEnumerator Mv1277SetupExcludeDressing(Camera cam)
            {
                int dressingLayer = LayerMask.NameToLayer(ShipKit.DressingLayerName);
                if (dressingLayer < 0)
                    throw new CaptureAbortException("MV-1277: 'Dressing' layer not found in TagManager.asset -- cannot build the exclusion mask");

                // AC1: the excluded set, reported by name and count -- never silently applied.
                foreach (Renderer r in Mv1277FindDressingRenderers())
                {
                    mv1277ExcludedCounts.TryGetValue(r.name, out int n);
                    mv1277ExcludedCounts[r.name] = n + 1;
                }

                // AC2: assert pose identity rather than assume it -- a pose difference between the two
                // frames would fake a differential (ticket's own wording).
                float posDelta = Vector3.Distance(cam.transform.position, mv1277CamPos);
                float rotDelta = Quaternion.Angle(cam.transform.rotation, mv1277CamRot);
                float fovDelta = Mathf.Abs(cam.fieldOfView - mv1277CamFov);
                mv1277PoseCheck = $"posΔ={posDelta:F4}m rotΔ={rotDelta:F4}deg fovΔ={fovDelta:F4}deg";
                if (posDelta > 1e-3f || rotDelta > 1e-2f || fovDelta > 1e-2f)
                    throw new CaptureAbortException($"MV-1277: camera pose drifted between the two differential captures ({mv1277PoseCheck}) -- the differential cannot be trusted");

                cam.cullingMask &= ~(1 << dressingLayer);
                yield break;
            }

            void Mv1277MeasureExcludeDressing(Texture2D tex)
            {
                mv1277FalloffNoDressing.AddRange(Mv1277SampleFalloffLuma(tex));
            }

            return new CapturePreset
            {
                Key = "mv1274hangarcheck",
                LogTag = "[MV1274Capture]",
                Flag = "-mv1274shot",
                ArmFile = "Temp/mv1274.arm",
                HeadlessMarker = "Temp/mv1274.headless",
                DoneFileName = "_mv1274_done.txt",
                Width = 1600,
                Height = 1000,
                DisableBrain = false,   // the live production camera, same route as MV-1249/MV-1250
                QualityLevelName = "Mobile",   // MV-1273 only turned HDR (hence bloom) on for the Mobile tier
                OutputDirs = new[] { outDir },
                TimeoutSeconds = 150,
                BeforeSceneLoad = () =>
                {
                    SaveSlotData data = SaveSystem.Load(0);
                    data.WorldIndex = WorldCatalog.IndexOf(WorldIds.Mothership);
                    SaveSystem.Save(0, data);
                    SaveSystem.ActiveSlot = 0;
                },
                Prepare = Prepare,
                Shots = new List<CaptureShot>
                {
                    new CaptureShot("MV-1274-windows-a1", NoSetup, measure: Measure),
                    // MV-1277: same pose, Dressing layer excluded -- the differential this ticket exists
                    // to take. See Mv1277SetupExcludeDressing's own doc for why no frame passes in between.
                    new CaptureShot("MV-1277-windows-a1-no-dressing", Mv1277SetupExcludeDressing, measure: Mv1277MeasureExcludeDressing),
                },
                ExtraReport = () =>
                {
                    var sb = new System.Text.StringBuilder();
                    sb.AppendLine($"AC1 percentiles: p10={p10:F1} (target <=22) median={median:F1} (target 31+/-10) p90={p90:F1} (target >=60)");
                    sb.AppendLine($"AC2 floor patch RGB: {Mathf.RoundToInt(floorPatchRgb.r * 255f)}/{Mathf.RoundToInt(floorPatchRgb.g * 255f)}/{Mathf.RoundToInt(floorPatchRgb.b * 255f)} (target 26/34/50 +/-12 per channel)");
                    sb.AppendLine($"AC3 bloom pixel count: {bloomPixelCount} (target >=1500); near-hazard-stripe band delta: {hazardDelta:F1} (target >=25, mean of occlusion-validated N/S/E/W edge points)");
                    if (hazardRejections.Count > 0) sb.AppendLine($"AC3 rejected band samples: {string.Join(", ", hazardRejections)}");
                    // Lee's 28 Oct decision: AC4's own gate is the dressing-EXCLUDED profile (the pool's
                    // authored falloff, not whatever neon/dressing glow happens to land on the sample
                    // line) -- see "AC3 AC4 falloff WITH/WITHOUT dressing" below for both, unchanged.
                    sb.AppendLine($"AC4 falloff profile, dressing excluded (lamp pool outward, 0.33 m steps, luma 0-255, occlusion-validated, THIS IS THE GATE per Lee's 28 Oct decision): {string.Join(", ", mv1277FalloffNoDressing.ConvertAll(v => v.ToString("F1")))}");
                    sb.AppendLine($"AC4 falloff profile, dressing included (reported, no longer the gate): {string.Join(", ", falloffProfile.ConvertAll(v => v.ToString("F1")))}");
                    if (falloffRejections.Count > 0) sb.AppendLine($"AC4 rejected falloff samples: {string.Join(", ", falloffRejections)}");
                    // Lee's 28 Oct decision: the >=2.5x ratio gates a robot only on dark deck (its own
                    // floor-ring mean <=60 luma); a robot inside a lamp pool is exempt from the ratio and
                    // is gated instead on its eye being the brightest pixel cluster within 1m. Every
                    // robot's ratio is still reported either way.
                    sb.AppendLine($"AC5 robot body/floor-ring ratios ({robotRatios.Count} robots in frame; dark-deck robots (ring mean <={DarkDeckRingLumaMax:F0}) gate on ratio >=2.5x, pool robots gate on eye-brightest-within-1m instead):");
                    foreach (var r in robotRatios)
                    {
                        // 28 Oct triage "do this first": body/eye luma printed next to every ratio, not
                        // thrown away after computing the pass/fail -- this is the number that decides
                        // whether the eye can ever render above the body's own glow.
                        string eyeStr = r.eyeFound ? r.eyeLuma.ToString("F1") : "n/a";
                        if (r.onDarkDeck)
                        {
                            sb.AppendLine($"  {r.name}: {r.ratio:F2}x ratio, ring={r.ringMean:F1}, body={r.bodyLuma:F1} max={r.bodyMax:F1} (n={r.bodySampleCount}px), eye={eyeStr} (dark deck -- gate: {(r.ratio >= 2.5f ? "PASS" : "FAIL")})");
                        }
                        else
                        {
                            // 28 Oct triage: "an occluded eye is not a dim eye" -- distinguish NOT MEASURED
                            // (occluded, e.g. by Max standing in front of it) from a genuine FAIL (eye
                            // found and measured, just not the brightest). Never scored as a pass, never
                            // silently dropped either way.
                            string eyeVerdict = r.eyeOccluded ? $"NOT MEASURED ({r.eyeOccludedReason})"
                                : !r.eyeFound ? "FAIL (no eye found/visible)"
                                : (r.eyeBrightest ? "PASS" : "FAIL");
                            sb.AppendLine($"  {r.name}: {r.ratio:F2}x ratio, ring={r.ringMean:F1}, body={r.bodyLuma:F1} max={r.bodyMax:F1} (n={r.bodySampleCount}px), eye={eyeStr} (in lamp pool, ratio not gated -- eye-brightest gate: {eyeVerdict})");
                        }
                    }
                    if (robotRejections.Count > 0) sb.AppendLine($"AC5 rejected samples: {string.Join(", ", robotRejections)}");
                    Camera diagCam = Camera.main;
                    sb.AppendLine($"DIAG: allowHDR={diagCam?.allowHDR} qualityLevel={QualitySettings.names[QualitySettings.GetQualityLevel()]} pipeline={UnityEngine.Rendering.GraphicsSettings.currentRenderPipeline?.name} maxBrightestPixel={brightestPixelDiag:F3}");

                    // ---- MV-1277: differential culling-mask capture (AC1-AC4) -------------------------
                    sb.AppendLine("--- MV-1277 differential (dressing/VFX culling-mask exclusion) ---");
                    if (mv1277ExcludedCounts.Count == 0)
                    {
                        sb.AppendLine("AC1 excluded set: EMPTY -- no renderer found on the Dressing layer (see fix comment before trusting the differential below)");
                    }
                    else
                    {
                        int totalExcluded = 0;
                        var names = new List<string>();
                        foreach (var kv in mv1277ExcludedCounts) { totalExcluded += kv.Value; names.Add($"{kv.Key} x{kv.Value}"); }
                        sb.AppendLine($"AC1 excluded set ({totalExcluded} renderers): {string.Join(", ", names)}");
                    }
                    sb.AppendLine($"AC2 camera pose identity: {mv1277PoseCheck}");
                    sb.AppendLine($"AC3 AC4 falloff WITH dressing   : {string.Join(", ", falloffProfile.ConvertAll(v => v.ToString("F1")))}");
                    sb.AppendLine($"AC3 AC4 falloff WITHOUT dressing: {string.Join(", ", mv1277FalloffNoDressing.ConvertAll(v => v.ToString("F1")))}");
                    if (falloffProfile.Count == mv1277FalloffNoDressing.Count)
                    {
                        var deltas = new List<string>();
                        for (int i = 0; i < falloffProfile.Count; i++) deltas.Add($"s{i}:{falloffProfile[i] - mv1277FalloffNoDressing[i]:F1}");
                        sb.AppendLine($"AC3 per-sample delta (with - without): {string.Join(", ", deltas)}");
                    }
                    sb.AppendLine($"sample 2 occluder (dressing-included capture): {mv1277OccluderSample2?.name ?? "none"}");
                    sb.AppendLine($"sample 5 occluder (dressing-included capture): {mv1277OccluderSample5?.name ?? "none"}");
                    sb.AppendLine(Mv1277Verdict());
                    return sb.ToString();
                },
            };
        }

        // ---- Mv1250ReefLookCheck (MV-1250 AC2/AC3) --------------------------------------------

        /// <summary>The ticket's own one-shot capture check: the real Reef world's area 3, framed
        /// through the production <see cref="FixedAngleCameraRig"/> under the production
        /// <see cref="BackyardLook.Reef"/>, launched directly against the standalone .exe (no Editor
        /// involved) — same "player pixels, not Editor pixels" reasoning <see cref="BuildMv1063ReefFixCheck"/>
        /// gives for its own standalone launch, and the same zone-framing idiom
        /// <see cref="BuildMv1207CityBrightnessCheck"/> already uses (<c>FrameZone</c> looks up the
        /// zone by its RUNTIME id — <c>WorldMapLoader</c> rewrites "a3" to "area3" the same way
        /// <see cref="BuildMv1249MothershipLookCheck"/>'s own doc names for "a1"/"a8" — not the
        /// config's own "a3" <c>WorldArea.id</c>). HUD hidden so the measured pixels are the room, not
        /// the HUD (the ticket's own "with the HUD excluded").</summary>
        private static CapturePreset BuildMv1250ReefLookCheck()
        {
            const string outDir = @"C:\Dev\MaxVsTheWorlds-Images\_screens";

            float medianLuminance = -1f;
            float dominantHueDegrees = -1f;
            float dominantSaturation = -1f;

            Vector3? ZoneCenter(string zoneId)
            {
                var path = FindFirstObjectByType<BackyardPath>();
                if (path == null || path.Map == null || path.Map.zones == null) return null;
                foreach (MapZone z in path.Map.zones)
                    if (z != null && z.id == zoneId) return z.Center;
                return null;
            }

            IEnumerator FrameZone(Camera cam, string zoneId)
            {
                Vector3? center = ZoneCenter(zoneId);
                if (center == null) throw new CaptureAbortException($"Reef map carries no zone '{zoneId}'");

                var batchRoot = FindFirstObjectByType<MapStaticBatchRoot>();
                if (batchRoot == null) throw new CaptureAbortException("Reef built no MapStaticBatchRoot");
                batchRoot.ApplyAreaGate(zoneId);   // enable that zone's own combined mesh for the shot

                var hud = FindFirstObjectByType<HudController>();
                if (hud != null) hud.gameObject.SetActive(false);

                var rig = FindFirstObjectByType<FixedAngleCameraRig>();
                float pitch = rig != null ? rig.Pitch : 60f;
                float distance = rig != null ? rig.Distance : 20f;

                Vector3 focus = center.Value + Vector3.up * 1f;
                var rot = Quaternion.Euler(pitch, 0f, 0f);
                cam.transform.SetPositionAndRotation(focus - rot * Vector3.forward * distance, rot);
                for (int i = 0; i < 3; i++) yield return null;   // let the gate + renderer swap settle
            }

            IEnumerator Prepare(Camera cam)
            {
                for (int i = 0; i < 6; i++) yield return null;   // let BackyardPath.Awake + MapStaticBatchRoot.Start finish
                yield return FrameZone(cam, "area3");
            }

            void Measure(Texture2D tex)
            {
                // AC3: median luminance (Rec.709, 0-255), sampled every 4th pixel across the whole
                // frame — same formula/step as BuildMv1249MothershipLookCheck's own Measure.
                var lumas = new List<float>((tex.width / 4 + 1) * (tex.height / 4 + 1));

                // AC3's "hue and saturation of the most common colour": bin every sampled pixel's HSV
                // into coarse (hue, saturation, value) buckets and report the HSV at the centre of the
                // most-populated bucket — a literal per-value histogram (16.7M distinct floats) never
                // has a usefully "most common" entry, so this bins the way a human eyeballing a
                // thumbnail would (similar hues/sats read as "the same colour").
                var buckets = new Dictionary<(int h, int s, int v), int>();
                const int hueBuckets = 36;   // 10 degrees each
                const int satValBuckets = 10; // 0.1 each

                for (int y = 0; y < tex.height; y += 4)
                {
                    for (int x = 0; x < tex.width; x += 4)
                    {
                        Color c = tex.GetPixel(x, y);
                        lumas.Add((0.2126f * c.r + 0.7152f * c.g + 0.0722f * c.b) * 255f);

                        Color.RGBToHSV(c, out float h, out float s, out float v);
                        var key = (Mathf.Clamp(Mathf.FloorToInt(h * hueBuckets), 0, hueBuckets - 1),
                                   Mathf.Clamp(Mathf.FloorToInt(s * satValBuckets), 0, satValBuckets - 1),
                                   Mathf.Clamp(Mathf.FloorToInt(v * satValBuckets), 0, satValBuckets - 1));
                        buckets.TryGetValue(key, out int count);
                        buckets[key] = count + 1;
                    }
                }

                lumas.Sort();
                medianLuminance = lumas.Count == 0 ? 0f : lumas[lumas.Count / 2];

                (int h, int s, int v) bestKey = (0, 0, 0);
                int bestCount = -1;
                foreach (var kv in buckets)
                    if (kv.Value > bestCount) { bestCount = kv.Value; bestKey = kv.Key; }

                dominantHueDegrees = (bestKey.h + 0.5f) * (360f / hueBuckets);
                dominantSaturation = (bestKey.s + 0.5f) / satValBuckets;
            }

            return new CapturePreset
            {
                Key = "mv1250reeflook",
                LogTag = "[MV1250Capture]",
                Flag = "-mv1250shot",
                ArmFile = "Temp/mv1250.arm",
                HeadlessMarker = "Temp/mv1250.headless",
                DoneFileName = "_mv1250_done.txt",
                Width = 1600,
                Height = 1000,
                QualityLevelName = "Mobile",
                OutputDirs = new[] { outDir },
                TimeoutSeconds = 90,
                BeforeSceneLoad = () =>
                {
                    SaveSlotData data = SaveSystem.Load(0);
                    data.WorldIndex = WorldCatalog.IndexOf(WorldIds.Reef);
                    SaveSystem.Save(0, data);
                    SaveSystem.ActiveSlot = 0;
                },
                Prepare = Prepare,
                Shots = new List<CaptureShot> { new CaptureShot("MV-1250-a3", NoSetup, measure: Measure) },
                ExtraReport = () =>
                    $"median luminance={medianLuminance:F1}/255 dominant hue={dominantHueDegrees:F0}deg " +
                    $"dominant saturation={dominantSaturation:F2} " +
                    $"(target: median 25-45, hue 190-225)\n",
            };
        }

        // ---- Mv1266ReefPlayCameraCheck (MV-1266 AC1-AC3) ---------------------------------------

        /// <summary>MV-1266's own one-shot capture: the real Reef world, framed through the LIVE
        /// production camera path — <see cref="CinemachineBrain"/> left enabled, no manual
        /// <c>cam.transform</c> override, no zone-framing distance/pitch substitute. Every earlier
        /// Reef capture (<see cref="BuildMv1250ReefLookCheck"/> included) disables the brain before
        /// its first LateUpdate ever runs (<see cref="Run"/>'s own ordering: <c>DisableBrain</c>
        /// happens synchronously in the same <c>Start()</c> frame the brain is created, before any
        /// LateUpdate) and manually poses the camera at a standalone zone-framing distance — which
        /// never picks up the production <c>CinemachineCamera</c> Lens' 40° FieldOfView (the base
        /// Camera component's own scene-serialized 60° default, <c>Backyard_Slice.unity</c>'s "Main
        /// Camera", survives untouched instead) and never runs <see cref="MaxWorlds.CameraRig.CameraTargetRig"/>'s
        /// look-ahead or lets <see cref="Unity.Cinemachine.CinemachineFollow"/>'s position damping
        /// settle. A wide, manually-posed capture dilutes the frame with far more distant,
        /// heavily-fogged background than the real near play camera ever shows — which is why every
        /// earlier Reef capture measured dark navy (the design target) while Lee's own iPhone, and
        /// the chat's own WebGL staging playthrough, read mauve: the earlier captures were measuring
        /// the fog, not the room. This preset instead reproduces the real play sequence verbatim:
        /// boot into World 3 (Reef), let <see cref="MaxWorlds.Dev.DevModeController.TryJumpToArea"/>
        /// teleport Max to "a1" — the SAME entry point the Settings-panel jump widget and
        /// <c>?area=</c> URL param use, not a bespoke teleport — then wait for the live Cinemachine
        /// rig to actually settle onto its production pose before the shot, rather than asserting one
        /// immediately. From now on, any Reef look number is measured from this preset (MV-1266's own
        /// "Change" §1) — the zone-framing presets above stay for layout, never for colour.</summary>
        private static CapturePreset BuildMv1266ReefPlayCameraCheck()
        {
            const string outDir = @"C:\Dev\MaxVsTheWorlds-Images\_screens";

            float medianLuminance = -1f;
            float dominantHueDegrees = -1f;
            float dominantSaturation = -1f;
            float resolvedDistance = -1f;
            float resolvedPitch = -1f;

            IEnumerator Prepare(Camera cam)
            {
                for (int i = 0; i < 6; i++) yield return null;   // let BackyardPath.Awake + MapStaticBatchRoot.Start finish

                if (!DevModeController.TryJumpToArea("a1"))
                    throw new CaptureAbortException("DevModeController.TryJumpToArea(\"a1\") found no map/player to jump");

                var hud = FindFirstObjectByType<HudController>();
                if (hud != null) hud.gameObject.SetActive(false);

                var rig = FindFirstObjectByType<FixedAngleCameraRig>();
                if (rig != null) { resolvedDistance = rig.Distance; resolvedPitch = rig.Pitch; }

                // Let CameraTargetRig's look-ahead decay and CinemachineFollow's position damping
                // (Backyard_Slice.unity's TrackerSettings.PositionDamping = 0.6s) actually converge —
                // this preset's whole point is the camera's SETTLED play pose, not a mid-teleport one.
                float until = Time.time + 3f;
                while (Time.time < until) yield return null;
            }

            void Measure(Texture2D tex)
            {
                // Same formula/step as BuildMv1250ReefLookCheck's own Measure — median luminance
                // (Rec.709, 0-255) and the HSV-bucketed dominant hue/saturation, every 4th pixel.
                var lumas = new List<float>((tex.width / 4 + 1) * (tex.height / 4 + 1));
                var buckets = new Dictionary<(int h, int s, int v), int>();
                const int hueBuckets = 36;   // 10 degrees each
                const int satValBuckets = 10; // 0.1 each

                for (int y = 0; y < tex.height; y += 4)
                {
                    for (int x = 0; x < tex.width; x += 4)
                    {
                        Color c = tex.GetPixel(x, y);
                        lumas.Add((0.2126f * c.r + 0.7152f * c.g + 0.0722f * c.b) * 255f);

                        Color.RGBToHSV(c, out float h, out float s, out float v);
                        var key = (Mathf.Clamp(Mathf.FloorToInt(h * hueBuckets), 0, hueBuckets - 1),
                                   Mathf.Clamp(Mathf.FloorToInt(s * satValBuckets), 0, satValBuckets - 1),
                                   Mathf.Clamp(Mathf.FloorToInt(v * satValBuckets), 0, satValBuckets - 1));
                        buckets.TryGetValue(key, out int count);
                        buckets[key] = count + 1;
                    }
                }

                lumas.Sort();
                medianLuminance = lumas.Count == 0 ? 0f : lumas[lumas.Count / 2];

                (int h, int s, int v) bestKey = (0, 0, 0);
                int bestCount = -1;
                foreach (var kv in buckets)
                    if (kv.Value > bestCount) { bestCount = kv.Value; bestKey = kv.Key; }

                dominantHueDegrees = (bestKey.h + 0.5f) * (360f / hueBuckets);
                dominantSaturation = (bestKey.s + 0.5f) / satValBuckets;
            }

            return new CapturePreset
            {
                Key = "mv1266reefplaycam",
                LogTag = "[MV1266Capture]",
                Flag = "-mv1266shot",
                ArmFile = "Temp/mv1266.arm",
                HeadlessMarker = "Temp/mv1266.headless",
                DoneFileName = "_mv1266_done.txt",
                Width = 1600,
                Height = 1000,
                QualityLevelName = "Mobile",
                DisableBrain = false,   // MV-1266: the whole point — the LIVE production camera, never a manual pose
                OutputDirs = new[] { outDir },
                TimeoutSeconds = 90,
                BeforeSceneLoad = () =>
                {
                    SaveSlotData data = SaveSystem.Load(0);
                    data.WorldIndex = WorldCatalog.IndexOf(WorldIds.Reef);
                    SaveSystem.Save(0, data);
                    SaveSystem.ActiveSlot = 0;
                },
                Prepare = Prepare,
                Shots = new List<CaptureShot> { new CaptureShot("MV-1266-a1-playcam", NoSetup, measure: Measure) },
                ExtraReport = () =>
                {
                    var (expectedDistance, expectedPitch) = CaptureDirector.ResolveProductionCameraPose();
                    return $"median luminance={medianLuminance:F1}/255 dominant hue={dominantHueDegrees:F0}deg " +
                           $"dominant saturation={dominantSaturation:F2} " +
                           $"(target: median 25-45, hue 190-225)\n" +
                           $"resolved camera: distance={resolvedDistance:F2}m pitch={resolvedPitch:F1}deg " +
                           $"(production rig default: distance={expectedDistance:F2}m pitch={expectedPitch:F1}deg)\n";
                },
            };
        }

        // ---- MV1332HangarBloomCheck (MV-1332 AC1/AC4) -----------------------------------------

        /// <summary>MV-1332's own before/after evidence: the real Mothership Hangar (a1, same area
        /// <see cref="BuildMv1274HangarCheck"/>/<see cref="BuildMv1266ReefPlayCameraCheck"/> already
        /// use this technique for), under the Mobile quality tier (HDR on, MV-1273) at the LIVE play
        /// camera. Measures the frame's own worst 200x200 px region (AC1's own size) by building a
        /// summed-area table over the whole frame once rather than re-summing 200x200 pixels per
        /// candidate window, then Max's own body-vs-30px-ring luminance delta if he is in frame.
        /// Written to <c>Logs/</c> (not the shared <c>_screens</c> dir) per AC4's own instruction —
        /// this is one-shot before/after evidence for the fix comment, not a design-review asset.</summary>
        private static CapturePreset BuildMv1332HangarBloomCheck()
        {
            string outDir = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Logs"));

            float worstWindowMeanLuma = -1f;
            float worstWindowMedianLuma = -1f;
            int worstWindowX = -1, worstWindowY = -1;
            float maxBodyLuma = float.NaN;
            float maxRingLuma = float.NaN;
            bool maxFound = false;

            IEnumerator Prepare(Camera cam)
            {
                for (int i = 0; i < 6; i++) yield return null;

                if (!DevModeController.TryJumpToArea("a1"))
                    throw new CaptureAbortException("DevModeController.TryJumpToArea(\"a1\") found no map/player to jump");

                var hud = FindFirstObjectByType<HudController>();
                if (hud != null) hud.gameObject.SetActive(false);

                // Same settle window BuildMv1266ReefPlayCameraCheck uses -- let the camera's own
                // damping/look-ahead reach its settled play pose before the shot, not a mid-teleport one.
                float until = Time.time + 3f;
                while (Time.time < until) yield return null;
            }

            void Measure(Texture2D tex)
            {
                const int Window = 200; // AC1's own region size
                const int Stride = 50;  // overlap so the true worst region isn't straddled by a tile boundary
                int w = tex.width, h = tex.height;
                Color32[] px = tex.GetPixels32(); // row 0 = bottom, Unity's own texture convention
                float Luma(Color32 c) => 0.2126f * c.r + 0.7152f * c.g + 0.0722f * c.b;

                // Summed-area table (one extra row/col of zeros) so any window's sum is 4 lookups,
                // not a re-walk of its own 40000 pixels -- AC1 asks about EVERY 200x200 region, and a
                // sliding window at Stride 50 over a 1920x1080 frame is ~650 candidates.
                var sat = new double[(w + 1) * (h + 1)];
                for (int y = 0; y < h; y++)
                {
                    double rowSum = 0;
                    for (int x = 0; x < w; x++)
                    {
                        rowSum += Luma(px[y * w + x]);
                        sat[(y + 1) * (w + 1) + (x + 1)] = rowSum + sat[y * (w + 1) + (x + 1)];
                    }
                }
                double WindowSum(int x0, int y0) =>
                    sat[(y0 + Window) * (w + 1) + (x0 + Window)] - sat[y0 * (w + 1) + (x0 + Window)] -
                    sat[(y0 + Window) * (w + 1) + x0] + sat[y0 * (w + 1) + x0];

                double bestMean = -1;
                for (int y0 = 0; y0 + Window <= h; y0 += Stride)
                {
                    for (int x0 = 0; x0 + Window <= w; x0 += Stride)
                    {
                        double mean = WindowSum(x0, y0) / (Window * Window);
                        if (mean > bestMean) { bestMean = mean; worstWindowX = x0; worstWindowY = y0; }
                    }
                }
                worstWindowMeanLuma = (float)bestMean;

                // True median, sampled every 2nd pixel, for just the one worst window -- affordable
                // once, not for every one of the ~650 candidate windows above.
                if (worstWindowX >= 0)
                {
                    var sample = new List<float>(Window * Window / 4);
                    for (int dy = 0; dy < Window; dy += 2)
                        for (int dx = 0; dx < Window; dx += 2)
                            sample.Add(Luma(px[(worstWindowY + dy) * w + (worstWindowX + dx)]));
                    sample.Sort();
                    worstWindowMedianLuma = sample.Count == 0 ? 0f : sample[sample.Count / 2];
                }

                var maxGo = GameObject.FindGameObjectWithTag("Player");
                if (maxGo != null)
                {
                    Vector3 vp = Camera.main.WorldToViewportPoint(maxGo.transform.position + Vector3.up * 0.8f);
                    if (vp.z > 0f && vp.x >= 0f && vp.x <= 1f && vp.y >= 0f && vp.y <= 1f)
                    {
                        int cx = Mathf.RoundToInt(vp.x * w), cy = Mathf.RoundToInt(vp.y * h);

                        float SampleBox(int px0, int py0, int half)
                        {
                            double sum = 0; int count = 0;
                            for (int dy = -half; dy <= half; dy++)
                            {
                                int y = py0 + dy;
                                if (y < 0 || y >= h) continue;
                                for (int dx = -half; dx <= half; dx++)
                                {
                                    int x = px0 + dx;
                                    if (x < 0 || x >= w) continue;
                                    sum += Luma(px[y * w + x]);
                                    count++;
                                }
                            }
                            return count > 0 ? (float)(sum / count) : float.NaN;
                        }

                        maxBodyLuma = SampleBox(cx, cy, 8);

                        const int RingRadius = 30;
                        double ringSum = 0; int ringCount = 0;
                        for (int a = 0; a < 8; a++)
                        {
                            float rad = a * Mathf.PI * 2f / 8f;
                            int rx = cx + Mathf.RoundToInt(Mathf.Cos(rad) * RingRadius);
                            int ry = cy + Mathf.RoundToInt(Mathf.Sin(rad) * RingRadius);
                            float s = SampleBox(rx, ry, 2);
                            if (!float.IsNaN(s)) { ringSum += s; ringCount++; }
                        }
                        maxRingLuma = ringCount > 0 ? (float)(ringSum / ringCount) : float.NaN;
                        maxFound = true;
                    }
                }
            }

            return new CapturePreset
            {
                Key = "mv1332hangarbloom",
                LogTag = "[MV1332Capture]",
                Flag = "-mv1332shot",
                ArmFile = "Temp/mv1332.arm",
                HeadlessMarker = "Temp/mv1332.headless",
                DoneFileName = "_mv1332_done.txt",
                Width = 1920,
                Height = 1080,
                QualityLevelName = "Mobile",
                DisableBrain = false,   // the ticket's own "at the play camera"
                OutputDirs = new[] { outDir },
                TimeoutSeconds = 90,
                BeforeSceneLoad = () =>
                {
                    SaveSlotData data = SaveSystem.Load(0);
                    data.WorldIndex = WorldCatalog.IndexOf(WorldIds.Mothership);
                    SaveSystem.Save(0, data);
                    SaveSystem.ActiveSlot = 0;
                },
                Prepare = Prepare,
                Shots = new List<CaptureShot> { new CaptureShot("MV-1332-a1-hangar-bloom", NoSetup, measure: Measure) },
                ExtraReport = () =>
                    $"worst 200x200 window at ({worstWindowX},{worstWindowY}): mean luma={worstWindowMeanLuma:F1}/255 " +
                    $"median luma={worstWindowMedianLuma:F1}/255 (AC1 cap: median <=200)\n" +
                    (maxFound
                        ? $"Max body luma={maxBodyLuma:F1}/255 vs 30px ring luma={maxRingLuma:F1}/255 " +
                          $"delta={Mathf.Abs(maxBodyLuma - maxRingLuma):F1} (AC1 floor: >=25)\n"
                        : "Max not found in frame -- AC1's body/ring delta not measured this shot.\n"),
            };
        }

        // ---- MV1334ReefDeckBusyCheck (MV-1334 AC1/AC4) -----------------------------------------

        /// <summary>MV-1334's own before/after evidence: the real Reef floor (a1, same
        /// <see cref="BuildMv1266ReefPlayCameraCheck"/> route/settle technique, which already
        /// established that the LIVE play camera — never a standalone zone-framing pose — is what any
        /// Reef colour number must be measured from), under the Mobile quality tier (HDR on, MV-1273).
        /// Measures the same two numbers AC1 states directly: median luminance (target 25-40) and the
        /// share of sampled pixels with HSV saturation &gt; 0.4 and value &gt; 0.45 (target: &lt;=10%,
        /// and &gt;2% so the traces are still visible, not merely dimmed to nothing). Written to
        /// <c>Logs/</c> (not the shared <c>_screens</c> dir), same "one-shot before/after evidence for
        /// the fix comment" reasoning <see cref="BuildMv1332HangarBloomCheck"/> already documents.</summary>
        private static CapturePreset BuildMv1334ReefDeckBusyCheck()
        {
            string outDir = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Logs"));

            float medianLuminance = -1f;
            float busySharePercent = -1f;

            IEnumerator Prepare(Camera cam)
            {
                for (int i = 0; i < 6; i++) yield return null;

                if (!DevModeController.TryJumpToArea("a1"))
                    throw new CaptureAbortException("DevModeController.TryJumpToArea(\"a1\") found no map/player to jump");

                var hud = FindFirstObjectByType<HudController>();
                if (hud != null) hud.gameObject.SetActive(false);

                // Same settle window BuildMv1266ReefPlayCameraCheck uses -- let the camera's own
                // damping/look-ahead reach its settled play pose before the shot, not a mid-teleport one.
                float until = Time.time + 3f;
                while (Time.time < until) yield return null;
            }

            void Measure(Texture2D tex)
            {
                int w = tex.width, h = tex.height;
                Color32[] px = tex.GetPixels32();

                var lumas = new List<float>(w * h / 16 + 1);
                int busyCount = 0, sampleCount = 0;

                for (int y = 0; y < h; y += 4)
                {
                    for (int x = 0; x < w; x += 4)
                    {
                        Color32 c32 = px[y * w + x];
                        lumas.Add(0.2126f * c32.r + 0.7152f * c32.g + 0.0722f * c32.b);

                        Color.RGBToHSV((Color)c32, out _, out float s, out float v);
                        sampleCount++;
                        if (s > 0.4f && v > 0.45f) busyCount++;
                    }
                }

                lumas.Sort();
                medianLuminance = lumas.Count == 0 ? 0f : lumas[lumas.Count / 2];
                busySharePercent = sampleCount == 0 ? 0f : 100f * busyCount / sampleCount;
            }

            return new CapturePreset
            {
                Key = "mv1334reefdeckbusy",
                LogTag = "[MV1334Capture]",
                Flag = "-mv1334shot",
                ArmFile = "Temp/mv1334.arm",
                HeadlessMarker = "Temp/mv1334.headless",
                DoneFileName = "_mv1334_done.txt",
                Width = 1920,
                Height = 1080,
                QualityLevelName = "Mobile",
                DisableBrain = false,   // AC1's own "at the play camera"
                OutputDirs = new[] { outDir },
                TimeoutSeconds = 90,
                BeforeSceneLoad = () =>
                {
                    SaveSlotData data = SaveSystem.Load(0);
                    data.WorldIndex = WorldCatalog.IndexOf(WorldIds.Reef);
                    SaveSystem.Save(0, data);
                    SaveSystem.ActiveSlot = 0;
                },
                Prepare = Prepare,
                Shots = new List<CaptureShot> { new CaptureShot("MV-1334-a1-reefdeckbusy", NoSetup, measure: Measure) },
                ExtraReport = () =>
                    $"median luminance={medianLuminance:F1}/255 (AC1 target: 25-40)\n" +
                    $"saturated&bright share={busySharePercent:F1}% of sampled pixels " +
                    "(AC1 target: <=10%, traces still visible if >2%)\n",
            };
        }

        // ---- MV1339ReefHullPanelCheck (MV-1339 AC2/AC3/AC5) -----------------------------------

        /// <summary>MV-1339's own one-shot evidence (direction C: big hull panels, no floor circuitry,
        /// neon at the wall bases, lit reactor drums): two shots, a1 (ticket's own AC2 target area) and
        /// a3 (the reactor_bay room type — <c>ReefKit.BuildReactorCore</c>'s own doc comment calls it
        /// "the a3 central octagon"), both at the LIVE play camera under the Mobile quality tier, same
        /// technique <see cref="BuildMv1334ReefDeckBusyCheck"/> already established for this exact
        /// floor. a1's <c>Measure</c> is AC2's own two numbers (whole-frame median luminance and
        /// saturated&amp;bright pixel share — <see cref="BuildMv1334ReefDeckBusyCheck"/>'s own doc notes
        /// why a whole-frame sample is the honest proxy for a "floor crop" from this harness: fog/walls/
        /// robots pull the median below a true floor-only crop's, so this undershoots conservatively
        /// rather than overshoots). a3's <c>Measure</c> finds the brightest 100x100 window in the frame
        /// (same summed-area-table technique <see cref="BuildMv1332HangarBloomCheck"/> uses) as the
        /// stand-in for "a visible reactor drum's own lit top" and reports its luminance delta against
        /// the frame's own median (AC3's "differs from the floor around it by at least 40 luminance"),
        /// plus the share of sampled pixels landing in the cyan hue band (AC3's wall-base strip).</summary>
        private static CapturePreset BuildMv1339ReefHullPanelCheck()
        {
            string outDir = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Logs"));

            float a1MedianLuminance = -1f;
            float a1BusySharePercent = -1f;

            float a3FloorMedian = -1f;
            float a3DrumWindowMedian = -1f;
            float a3CyanSharePercent = -1f;

            IEnumerator JumpAndSettle(string areaId)
            {
                if (!DevModeController.TryJumpToArea(areaId))
                    throw new CaptureAbortException($"DevModeController.TryJumpToArea(\"{areaId}\") found no map/player to jump");

                var hud = FindFirstObjectByType<HudController>();
                if (hud != null) hud.gameObject.SetActive(false);

                // Same settle window BuildMv1266ReefPlayCameraCheck/BuildMv1334ReefDeckBusyCheck use —
                // let the camera's own damping/look-ahead reach its settled play pose before the shot.
                float until = Time.time + 3f;
                while (Time.time < until) yield return null;
            }

            IEnumerator Prepare(Camera cam)
            {
                for (int i = 0; i < 6; i++) yield return null;
                yield return JumpAndSettle("a1");
            }

            IEnumerator SetupA3(Camera cam) => JumpAndSettle("a3");

            float Luma(Color32 c) => 0.2126f * c.r + 0.7152f * c.g + 0.0722f * c.b;

            void MeasureA1(Texture2D tex)
            {
                int w = tex.width, h = tex.height;
                Color32[] px = tex.GetPixels32();

                var lumas = new List<float>(w * h / 16 + 1);
                int busyCount = 0, sampleCount = 0;

                for (int y = 0; y < h; y += 4)
                {
                    for (int x = 0; x < w; x += 4)
                    {
                        Color32 c32 = px[y * w + x];
                        lumas.Add(Luma(c32));

                        Color.RGBToHSV((Color)c32, out _, out float s, out float v);
                        sampleCount++;
                        if (s > 0.4f && v > 0.45f) busyCount++;
                    }
                }

                lumas.Sort();
                a1MedianLuminance = lumas.Count == 0 ? 0f : lumas[lumas.Count / 2];
                a1BusySharePercent = sampleCount == 0 ? 0f : 100f * busyCount / sampleCount;
            }

            void MeasureA3(Texture2D tex)
            {
                int w = tex.width, h = tex.height;
                Color32[] px = tex.GetPixels32();

                var lumas = new List<float>(w * h / 16 + 1);
                int cyanCount = 0, sampleCount = 0;
                for (int y = 0; y < h; y += 4)
                {
                    for (int x = 0; x < w; x += 4)
                    {
                        Color32 c32 = px[y * w + x];
                        lumas.Add(Luma(c32));

                        Color.RGBToHSV((Color)c32, out float hue, out float s, out float v);
                        sampleCount++;
                        float hueDeg = hue * 360f;
                        if (hueDeg > 150f && hueDeg < 210f && s > 0.35f && v > 0.4f) cyanCount++;
                    }
                }
                lumas.Sort();
                a3FloorMedian = lumas.Count == 0 ? 0f : lumas[lumas.Count / 2];
                a3CyanSharePercent = sampleCount == 0 ? 0f : 100f * cyanCount / sampleCount;

                // Worst (brightest) 100x100 window — the stand-in for a visible drum's own lit top —
                // via a summed-area table, same technique BuildMv1332HangarBloomCheck already uses.
                const int Window = 100, Stride = 25;
                var sat = new double[(w + 1) * (h + 1)];
                for (int y = 0; y < h; y++)
                {
                    double rowSum = 0;
                    for (int x = 0; x < w; x++)
                    {
                        rowSum += Luma(px[y * w + x]);
                        sat[(y + 1) * (w + 1) + (x + 1)] = rowSum + sat[y * (w + 1) + (x + 1)];
                    }
                }
                double WindowSum(int x0, int y0) =>
                    sat[(y0 + Window) * (w + 1) + (x0 + Window)] - sat[y0 * (w + 1) + (x0 + Window)] -
                    sat[(y0 + Window) * (w + 1) + x0] + sat[y0 * (w + 1) + x0];

                double best = -1; int bestX = -1, bestY = -1;
                for (int y0 = 0; y0 + Window <= h; y0 += Stride)
                {
                    for (int x0 = 0; x0 + Window <= w; x0 += Stride)
                    {
                        double mean = WindowSum(x0, y0) / (Window * Window);
                        if (mean > best) { best = mean; bestX = x0; bestY = y0; }
                    }
                }

                if (bestX >= 0)
                {
                    var sample = new List<float>(Window * Window / 4);
                    for (int dy = 0; dy < Window; dy += 2)
                        for (int dx = 0; dx < Window; dx += 2)
                            sample.Add(Luma(px[(bestY + dy) * w + (bestX + dx)]));
                    sample.Sort();
                    a3DrumWindowMedian = sample.Count == 0 ? 0f : sample[sample.Count / 2];
                }
            }

            return new CapturePreset
            {
                Key = "mv1339reefhullpanel",
                LogTag = "[MV1339Capture]",
                Flag = "-mv1339shot",
                ArmFile = "Temp/mv1339.arm",
                HeadlessMarker = "Temp/mv1339.headless",
                DoneFileName = "_mv1339_done.txt",
                Width = 1920,
                Height = 1080,
                QualityLevelName = "Mobile",
                DisableBrain = false,   // AC2/AC3's own "at the play camera"
                OutputDirs = new[] { outDir },
                TimeoutSeconds = 90,
                BeforeSceneLoad = () =>
                {
                    SaveSlotData data = SaveSystem.Load(0);
                    data.WorldIndex = WorldCatalog.IndexOf(WorldIds.Reef);
                    SaveSystem.Save(0, data);
                    SaveSystem.ActiveSlot = 0;
                },
                Prepare = Prepare,
                Shots = new List<CaptureShot>
                {
                    new CaptureShot("MV-1339-a1-hullpanels", NoSetup, measure: MeasureA1),
                    new CaptureShot("MV-1339-a3-reactorbay", SetupA3, measure: MeasureA3),
                },
                ExtraReport = () =>
                    $"a1: median luminance={a1MedianLuminance:F1}/255 (AC2 target: 25-35), " +
                    $"saturated&bright share={a1BusySharePercent:F1}% (AC2 target: <=3%)\n" +
                    $"a3: frame median luminance={a3FloorMedian:F1}/255, brightest 100x100 window median=" +
                    $"{a3DrumWindowMedian:F1}/255, delta={(a3DrumWindowMedian - a3FloorMedian):F1} " +
                    "(AC3 target: >=40 if that window is a visible drum top), " +
                    $"cyan-hue pixel share={a3CyanSharePercent:F1}% (AC3's wall-base strip presence)\n",
            };
        }

        // ---- MV1340ReefBrightnessCheck (MV-1340 AC1-AC4) --------------------------------------

        /// <summary>MV-1340's own before/after evidence: the real Reef (a1, same
        /// <see cref="BuildMv1266ReefPlayCameraCheck"/> play-camera/settle technique; a3, same
        /// <see cref="BuildMv1339ReefHullPanelCheck"/> reactor-bay route), under the Mobile quality
        /// tier (HDR on, MV-1273). Measures every number AC1-AC4 name directly: a1's median luminance,
        /// 90th-10th percentile spread and median hue (AC1), the frame's own cyan-hue mean luma against
        /// its overall median as the wall-base strip's own delta (AC3, same hue-band classification
        /// <see cref="BuildMv1339ReefHullPanelCheck"/>'s own a3CyanSharePercent already uses), Max's own
        /// body-vs-30px-ring luma delta (AC4, same technique <see cref="BuildMv1332HangarBloomCheck"/>
        /// already uses), and — in the a3 reactor-bay shot — the orange-hue (rim) and cyan-hue (core)
        /// mean luma against that frame's own floor-dominated median, as the drum rim/core delta's own
        /// proxy (AC2). Written to <c>Logs/</c>, same "one-shot before/after evidence for the fix
        /// comment" reasoning every capture preset above already documents — this ticket's own AC6
        /// caps it at one before/after pair, no further capture loops.</summary>
        private static CapturePreset BuildMv1340ReefBrightnessCheck()
        {
            string outDir = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Logs"));

            float a1MedianLuma = -1f, a1P10Luma = -1f, a1P90Luma = -1f, a1MedianHue = -1f;
            float a1CyanMeanLuma = float.NaN;
            float maxBodyLuma = float.NaN, maxRingLuma = float.NaN;
            bool maxFound = false;

            float a3FrameMedianLuma = -1f;
            float a3RimMeanLuma = float.NaN, a3CoreMeanLuma = float.NaN;

            float Luma(Color32 c) => 0.2126f * c.r + 0.7152f * c.g + 0.0722f * c.b;

            IEnumerator JumpAndSettle(string areaId)
            {
                if (!DevModeController.TryJumpToArea(areaId))
                    throw new CaptureAbortException($"DevModeController.TryJumpToArea(\"{areaId}\") found no map/player to jump");

                var hud = FindFirstObjectByType<HudController>();
                if (hud != null) hud.gameObject.SetActive(false);

                // Same settle window BuildMv1266ReefPlayCameraCheck/BuildMv1339ReefHullPanelCheck use —
                // let the camera's own damping/look-ahead reach its settled play pose before the shot.
                float until = Time.time + 3f;
                while (Time.time < until) yield return null;
            }

            IEnumerator Prepare(Camera cam)
            {
                for (int i = 0; i < 6; i++) yield return null;
                yield return JumpAndSettle("a1");
            }

            IEnumerator SetupA3(Camera cam) => JumpAndSettle("a3");

            void MeasureA1(Texture2D tex)
            {
                int w = tex.width, h = tex.height;
                Color32[] px = tex.GetPixels32();

                var lumas = new List<float>(w * h / 16 + 1);
                var hues = new List<float>(w * h / 16 + 1);
                double cyanSum = 0; int cyanCount = 0;

                for (int y = 0; y < h; y += 4)
                {
                    for (int x = 0; x < w; x += 4)
                    {
                        Color32 c32 = px[y * w + x];
                        float luma = Luma(c32);
                        lumas.Add(luma);

                        Color.RGBToHSV((Color)c32, out float hue01, out float s, out float v);
                        float hueDeg = hue01 * 360f;
                        hues.Add(hueDeg);

                        if (hueDeg > 150f && hueDeg < 210f && s > 0.35f && v > 0.4f)
                        {
                            cyanSum += luma;
                            cyanCount++;
                        }
                    }
                }

                lumas.Sort();
                hues.Sort();
                a1MedianLuma = lumas.Count == 0 ? 0f : lumas[lumas.Count / 2];
                a1P10Luma = lumas.Count == 0 ? 0f : lumas[(int)(lumas.Count * 0.10f)];
                a1P90Luma = lumas.Count == 0 ? 0f : lumas[Mathf.Min(lumas.Count - 1, (int)(lumas.Count * 0.90f))];
                a1MedianHue = hues.Count == 0 ? 0f : hues[hues.Count / 2];
                a1CyanMeanLuma = cyanCount == 0 ? float.NaN : (float)(cyanSum / cyanCount);

                var maxGo = GameObject.FindGameObjectWithTag("Player");
                if (maxGo != null)
                {
                    Vector3 vp = Camera.main.WorldToViewportPoint(maxGo.transform.position + Vector3.up * 0.8f);
                    if (vp.z > 0f && vp.x >= 0f && vp.x <= 1f && vp.y >= 0f && vp.y <= 1f)
                    {
                        int cx = Mathf.RoundToInt(vp.x * w), cy = Mathf.RoundToInt(vp.y * h);

                        float SampleBox(int px0, int py0, int half)
                        {
                            double sum = 0; int count = 0;
                            for (int dy = -half; dy <= half; dy++)
                            {
                                int yy = py0 + dy;
                                if (yy < 0 || yy >= h) continue;
                                for (int dx = -half; dx <= half; dx++)
                                {
                                    int xx = px0 + dx;
                                    if (xx < 0 || xx >= w) continue;
                                    sum += Luma(px[yy * w + xx]);
                                    count++;
                                }
                            }
                            return count > 0 ? (float)(sum / count) : float.NaN;
                        }

                        maxBodyLuma = SampleBox(cx, cy, 8);

                        const int RingRadius = 30;
                        double ringSum = 0; int ringCount = 0;
                        for (int a = 0; a < 8; a++)
                        {
                            float rad = a * Mathf.PI * 2f / 8f;
                            int rx = cx + Mathf.RoundToInt(Mathf.Cos(rad) * RingRadius);
                            int ry = cy + Mathf.RoundToInt(Mathf.Sin(rad) * RingRadius);
                            float s = SampleBox(rx, ry, 2);
                            if (!float.IsNaN(s)) { ringSum += s; ringCount++; }
                        }
                        maxRingLuma = ringCount > 0 ? (float)(ringSum / ringCount) : float.NaN;
                        maxFound = true;
                    }
                }
            }

            void MeasureA3(Texture2D tex)
            {
                int w = tex.width, h = tex.height;
                Color32[] px = tex.GetPixels32();

                var lumas = new List<float>(w * h / 16 + 1);
                double rimSum = 0; int rimCount = 0;
                double coreSum = 0; int coreCount = 0;

                for (int y = 0; y < h; y += 4)
                {
                    for (int x = 0; x < w; x += 4)
                    {
                        Color32 c32 = px[y * w + x];
                        float luma = Luma(c32);
                        lumas.Add(luma);

                        Color.RGBToHSV((Color)c32, out float hue01, out float s, out float v);
                        float hueDeg = hue01 * 360f;

                        if (hueDeg >= 15f && hueDeg <= 40f && s > 0.3f && v > 0.3f)
                        {
                            rimSum += luma;
                            rimCount++;
                        }
                        else if (hueDeg >= 180f && hueDeg <= 200f && s > 0.3f && v > 0.3f)
                        {
                            coreSum += luma;
                            coreCount++;
                        }
                    }
                }

                lumas.Sort();
                a3FrameMedianLuma = lumas.Count == 0 ? 0f : lumas[lumas.Count / 2];
                a3RimMeanLuma = rimCount == 0 ? float.NaN : (float)(rimSum / rimCount);
                a3CoreMeanLuma = coreCount == 0 ? float.NaN : (float)(coreSum / coreCount);
            }

            return new CapturePreset
            {
                Key = "mv1340reefbrightness",
                LogTag = "[MV1340Capture]",
                Flag = "-mv1340shot",
                ArmFile = "Temp/mv1340.arm",
                HeadlessMarker = "Temp/mv1340.headless",
                DoneFileName = "_mv1340_done.txt",
                Width = 1920,
                Height = 1080,
                QualityLevelName = "Mobile",
                DisableBrain = false,   // AC1-AC4's own "at the play camera"
                OutputDirs = new[] { outDir },
                TimeoutSeconds = 90,
                BeforeSceneLoad = () =>
                {
                    SaveSlotData data = SaveSystem.Load(0);
                    data.WorldIndex = WorldCatalog.IndexOf(WorldIds.Reef);
                    SaveSystem.Save(0, data);
                    SaveSystem.ActiveSlot = 0;
                },
                Prepare = Prepare,
                Shots = new List<CaptureShot>
                {
                    new CaptureShot("MV-1340-a1-playarea", NoSetup, measure: MeasureA1),
                    new CaptureShot("MV-1340-a3-reactorbay", SetupA3, measure: MeasureA3),
                },
                ExtraReport = () =>
                    $"a1: median luminance={a1MedianLuma:F1}/255 (AC1 target: 55-70), " +
                    $"p90-p10 spread={(a1P90Luma - a1P10Luma):F1} (AC1 target: >=35), " +
                    $"median hue={a1MedianHue:F0}deg (AC1 target: 190-230)\n" +
                    (maxFound
                        ? $"Max body luma={maxBodyLuma:F1}/255 vs 30px ring luma={maxRingLuma:F1}/255 " +
                          $"delta={Mathf.Abs(maxBodyLuma - maxRingLuma):F1} (AC4 floor: >=25)\n"
                        : "Max not found in frame -- AC4's body/ring delta not measured this shot.\n") +
                    (float.IsNaN(a1CyanMeanLuma)
                        ? "a1: no cyan-hue pixels found this shot -- AC3's wall-base strip delta not measured.\n"
                        : $"a1: cyan-hue mean luma={a1CyanMeanLuma:F1}/255 vs frame median={a1MedianLuma:F1}/255 " +
                          $"delta={(a1CyanMeanLuma - a1MedianLuma):F1} (AC3 floor: >=40)\n") +
                    $"a3: frame median luminance={a3FrameMedianLuma:F1}/255 (floor-beside-it proxy)\n" +
                    (float.IsNaN(a3RimMeanLuma)
                        ? "a3: no orange-hue (rim) pixels found this shot -- AC2's rim delta not measured.\n"
                        : $"a3: orange-hue (rim) mean luma={a3RimMeanLuma:F1}/255 delta vs frame median=" +
                          $"{(a3RimMeanLuma - a3FrameMedianLuma):F1} (AC2 floor: >=40)\n") +
                    (float.IsNaN(a3CoreMeanLuma)
                        ? "a3: no cyan-hue (core) pixels found this shot -- AC2's core delta not measured.\n"
                        : $"a3: cyan-hue (core) mean luma={a3CoreMeanLuma:F1}/255 delta vs frame median=" +
                          $"{(a3CoreMeanLuma - a3FrameMedianLuma):F1} (AC2 floor: >=40)\n"),
            };
        }

        // ---- MV1342ReefAquaticLookCheck (MV-1342 AC1/AC3/AC4/AC5) -----------------------------

        /// <summary>MV-1342's own before/after evidence: the real Reef, under the Mobile quality tier
        /// (HDR on, MV-1273), at the live play camera. Measures every AC this ticket's own build can
        /// measure from inside one Reef session: a1's median luminance/hue/p90-p10 spread (AC1, same
        /// technique <see cref="BuildMv1340ReefBrightnessCheck"/>'s own MeasureA1 already uses); whether
        /// the caustics overlay actually moves, by diffing TWO a1 captures taken 2s apart with the camera
        /// and Max both held still (AC3); the reactor bay's own drum rim/core delta against its floor
        /// (AC4, same technique that preset's own MeasureA3 already uses); and the current lane's own
        /// band vs. the new floor (AC5, same technique <see cref="BuildMv1335CurrentLaneCheck"/> already
        /// uses). AC2 (Reef vs. Mothership Hangar) is NOT captured here — a cross-world comparison needs
        /// two separate sessions (<c>BeforeSceneLoad</c> sets the world once per whole capture run), so
        /// AC2 is evaluated against the Hangar's own shipped/documented median (31/255, MV-1249 AC3 /
        /// BackyardLook.ShipHangar's own doc) instead of a fresh same-run capture — see this preset's own
        /// <see cref="CapturePreset.ExtraReport"/> for the explicit margin that leaves. AC6 (no further
        /// capture loops) means this runs once per before/after pair, same restraint every other preset
        /// in this file already documents for its own ticket.</summary>
        private static CapturePreset BuildMv1342ReefAquaticLookCheck()
        {
            string outDir = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Logs"));

            float a1MedianLuma = -1f, a1P10Luma = -1f, a1P90Luma = -1f, a1MedianHue = -1f;
            Color32[] a1FirstPixels = null;
            float causticsMeanAbsDiff = -1f;

            float a3FrameMedianLuma = -1f;
            float a3RimMeanLuma = float.NaN, a3CoreMeanLuma = float.NaN;

            float laneBandMeanHue = -1f, laneBandLuma = -1f, laneFloorLuma = -1f;
            bool laneMeasured = false;
            Vector3 lanePointWorld = default, laneFloorPointWorld = default;
            bool lanePointsResolved = false;

            float Luma(Color32 c) => 0.2126f * c.r + 0.7152f * c.g + 0.0722f * c.b;

            IEnumerator JumpAndSettle(string areaId)
            {
                if (!DevModeController.TryJumpToArea(areaId))
                    throw new CaptureAbortException($"DevModeController.TryJumpToArea(\"{areaId}\") found no map/player to jump");

                var hud = FindFirstObjectByType<HudController>();
                if (hud != null) hud.gameObject.SetActive(false);

                float until = Time.time + 3f;
                while (Time.time < until) yield return null;
            }

            IEnumerator Prepare(Camera cam)
            {
                for (int i = 0; i < 6; i++) yield return null;
                yield return JumpAndSettle("a1");
            }

            // AC3: hold position for exactly 2s (unscaled, same timing idiom every other preset in this
            // file uses) between the two a1 shots -- camera and Max both already stationary at the play
            // pose Prepare settled into, so nothing else needs to move.
            IEnumerator Wait2Seconds(Camera cam)
            {
                float until = Time.unscaledTime + 2f;
                while (Time.unscaledTime < until) yield return null;
            }

            IEnumerator SetupA3(Camera cam) => JumpAndSettle("a3");

            IEnumerator SetupLane(Camera cam)
            {
                yield return JumpAndSettle("a16");

                MapData map = EnemyNavigation.Map;
                MapEntity lane = map?.Entity("a16_cur1");
                if (lane == null)
                    throw new CaptureAbortException("reef_config.json's own a16_cur1 did not resolve after the area jump");

                GameObject playerObj = GameObject.FindGameObjectWithTag("Player");
                if (playerObj == null)
                    throw new CaptureAbortException("no Player found after the area jump");

                Vector3 flow = MapGeometry.CurrentDirectionVector(lane.facing);
                Vector3 across = new Vector3(flow.z, 0f, -flow.x);
                Vector3 laneCenter = new Vector3(lane.x, 0f, lane.z);
                lanePointWorld = laneCenter + flow * Mathf.Min(4f, lane.depth * 0.4f);
                laneFloorPointWorld = laneCenter + across * (lane.width * 0.5f + 3f);
                lanePointsResolved = true;

                var cc = playerObj.GetComponent<CharacterController>();
                bool wasEnabled = cc != null && cc.enabled;
                if (cc != null) cc.enabled = false;
                playerObj.transform.position = new Vector3(laneCenter.x, playerObj.transform.position.y, laneCenter.z);
                if (cc != null) cc.enabled = wasEnabled;

                float until = Time.time + 3f;
                while (Time.time < until) yield return null;
            }

            void MeasureA1First(Texture2D tex)
            {
                int w = tex.width, h = tex.height;
                Color32[] px = tex.GetPixels32();
                a1FirstPixels = px;

                var lumas = new List<float>(w * h / 16 + 1);
                var hues = new List<float>(w * h / 16 + 1);
                for (int y = 0; y < h; y += 4)
                for (int x = 0; x < w; x += 4)
                {
                    Color32 c32 = px[y * w + x];
                    lumas.Add(Luma(c32));
                    Color.RGBToHSV((Color)c32, out float hue01, out _, out _);
                    hues.Add(hue01 * 360f);
                }
                lumas.Sort();
                hues.Sort();
                a1MedianLuma = lumas.Count == 0 ? 0f : lumas[lumas.Count / 2];
                a1P10Luma = lumas.Count == 0 ? 0f : lumas[(int)(lumas.Count * 0.10f)];
                a1P90Luma = lumas.Count == 0 ? 0f : lumas[Mathf.Min(lumas.Count - 1, (int)(lumas.Count * 0.90f))];
                a1MedianHue = hues.Count == 0 ? 0f : hues[hues.Count / 2];
            }

            void MeasureA1Second(Texture2D tex)
            {
                if (a1FirstPixels == null) return;
                Color32[] px = tex.GetPixels32();
                if (px.Length != a1FirstPixels.Length) return;

                double sum = 0; int count = 0;
                for (int i = 0; i < px.Length; i += 4)
                {
                    sum += Mathf.Abs(Luma(px[i]) - Luma(a1FirstPixels[i]));
                    count++;
                }
                causticsMeanAbsDiff = count == 0 ? 0f : (float)(sum / count);
            }

            void MeasureA3(Texture2D tex)
            {
                int w = tex.width, h = tex.height;
                Color32[] px = tex.GetPixels32();

                var lumas = new List<float>(w * h / 16 + 1);
                double rimSum = 0; int rimCount = 0;
                double coreSum = 0; int coreCount = 0;

                for (int y = 0; y < h; y += 4)
                for (int x = 0; x < w; x += 4)
                {
                    Color32 c32 = px[y * w + x];
                    float luma = Luma(c32);
                    lumas.Add(luma);

                    Color.RGBToHSV((Color)c32, out float hue01, out float s, out float v);
                    float hueDeg = hue01 * 360f;

                    if (hueDeg >= 15f && hueDeg <= 40f && s > 0.3f && v > 0.3f) { rimSum += luma; rimCount++; }
                    else if (hueDeg >= 180f && hueDeg <= 200f && s > 0.3f && v > 0.3f) { coreSum += luma; coreCount++; }
                }

                lumas.Sort();
                a3FrameMedianLuma = lumas.Count == 0 ? 0f : lumas[lumas.Count / 2];
                a3RimMeanLuma = rimCount == 0 ? float.NaN : (float)(rimSum / rimCount);
                a3CoreMeanLuma = coreCount == 0 ? float.NaN : (float)(coreSum / coreCount);
            }

            bool TrySampleBox(Color32[] px, int w, int h, Vector3 worldPos, out float meanLuma, out float meanHueDeg)
            {
                meanLuma = 0f; meanHueDeg = 0f;
                if (Camera.main == null) return false;

                Vector3 vp = Camera.main.WorldToViewportPoint(worldPos);
                if (vp.z <= 0f || vp.x < 0f || vp.x > 1f || vp.y < 0f || vp.y > 1f) return false;

                int cx = Mathf.RoundToInt(vp.x * w), cy = Mathf.RoundToInt(vp.y * h);
                const int half = 10;
                double sumLuma = 0, sumHue = 0; int count = 0;
                for (int dy = -half; dy <= half; dy++)
                {
                    int y = cy + dy;
                    if (y < 0 || y >= h) continue;
                    for (int dx = -half; dx <= half; dx++)
                    {
                        int x = cx + dx;
                        if (x < 0 || x >= w) continue;
                        Color32 c32 = px[y * w + x];
                        sumLuma += Luma(c32);
                        Color.RGBToHSV((Color)c32, out float hue01, out _, out _);
                        sumHue += hue01 * 360f;
                        count++;
                    }
                }
                if (count == 0) return false;
                meanLuma = (float)(sumLuma / count);
                meanHueDeg = (float)(sumHue / count);
                return true;
            }

            void MeasureLane(Texture2D tex)
            {
                if (!lanePointsResolved) { laneMeasured = false; return; }
                int w = tex.width, h = tex.height;
                Color32[] px = tex.GetPixels32();
                bool laneOk = TrySampleBox(px, w, h, lanePointWorld, out laneBandLuma, out laneBandMeanHue);
                bool floorOk = TrySampleBox(px, w, h, laneFloorPointWorld, out laneFloorLuma, out _);
                laneMeasured = laneOk && floorOk;
            }

            return new CapturePreset
            {
                Key = "mv1342reefaquaticlook",
                LogTag = "[MV1342Capture]",
                Flag = "-mv1342shot",
                ArmFile = "Temp/mv1342.arm",
                HeadlessMarker = "Temp/mv1342.headless",
                DoneFileName = "_mv1342_done.txt",
                Width = 1920,
                Height = 1080,
                QualityLevelName = "Mobile",
                DisableBrain = false,   // AC1/AC3's own "at the play camera"
                OutputDirs = new[] { outDir },
                TimeoutSeconds = 120,
                BeforeSceneLoad = () =>
                {
                    SaveSlotData data = SaveSystem.Load(0);
                    data.WorldIndex = WorldCatalog.IndexOf(WorldIds.Reef);
                    SaveSystem.Save(0, data);
                    SaveSystem.ActiveSlot = 0;
                },
                Prepare = Prepare,
                Shots = new List<CaptureShot>
                {
                    new CaptureShot("MV-1342-a1-t0", NoSetup, measure: MeasureA1First),
                    new CaptureShot("MV-1342-a1-t1", Wait2Seconds, measure: MeasureA1Second),
                    new CaptureShot("MV-1342-a3-reactorbay", SetupA3, measure: MeasureA3),
                    new CaptureShot("MV-1342-a16-current-lane", SetupLane, measure: MeasureLane),
                },
                ExtraReport = () =>
                    $"a1: median luminance={a1MedianLuma:F1}/255 (AC1 target: 70-90), " +
                    $"p90-p10 spread={(a1P90Luma - a1P10Luma):F1} (AC1 target: >=30), " +
                    $"median hue={a1MedianHue:F0}deg (AC1 target: 170-195)\n" +
                    $"AC2 (vs Mothership Hangar): not re-captured this run (cross-world, needs a separate " +
                    $"session) -- compared against Hangar's own shipped median (31/255, MV-1249 AC3 / " +
                    $"BackyardLook.ShipHangar), delta={(a1MedianLuma - 31f):F1} (AC2 floor: >=25)\n" +
                    $"a1 caustics: mean abs pixel diff over 2s={causticsMeanAbsDiff:F1} (AC3 floor: >=3)\n" +
                    $"a3: frame median luminance={a3FrameMedianLuma:F1}/255\n" +
                    (float.IsNaN(a3RimMeanLuma)
                        ? "a3: no orange-hue (rim) pixels found this shot -- AC4's rim delta not measured.\n"
                        : $"a3: orange-hue (rim) mean luma={a3RimMeanLuma:F1}/255 delta vs frame median=" +
                          $"{(a3RimMeanLuma - a3FrameMedianLuma):F1} (AC4 floor: >=40)\n") +
                    (float.IsNaN(a3CoreMeanLuma)
                        ? "a3: no cyan-hue (core) pixels found this shot -- AC4's core delta not measured.\n"
                        : $"a3: cyan-hue (core) mean luma={a3CoreMeanLuma:F1}/255 delta vs frame median=" +
                          $"{(a3CoreMeanLuma - a3FrameMedianLuma):F1} (AC4 floor: >=40)\n") +
                    (laneMeasured
                        ? $"a16 lane band: mean hue={laneBandMeanHue:F1}deg, luma={laneBandLuma:F1}/255 vs floor " +
                          $"luma={laneFloorLuma:F1}/255, delta={Mathf.Abs(laneBandLuma - laneFloorLuma):F1} " +
                          $"(AC5 floor: hue or luma delta >=20)\n"
                        : "a16: lane/floor sample point(s) fell outside the captured frame -- AC5 not measured this shot.\n"),
            };
        }

        // ---- Mv1349ReefLookCheck (MV-1349 AC3) -----------------------------------------------

        /// <summary>MV-1349's one-shot evidence for the Reef relook: the real Reef under the Mobile tier at
        /// the live play camera (Cinemachine live, Max teleported by
        /// <see cref="DevModeController.TryJumpToArea"/>, same route as
        /// <see cref="BuildMv1266ReefPlayCameraCheck"/>). Shoots a1 (10, 37), a2 (13, 13) and a3 (37.5, 8.5)
        /// and reports each frame's median and 90th-percentile luminance. Runs once; the hand-off quotes
        /// whatever it measures (targets a1 54, a2 54, a3 47, +/-10).</summary>
        private static CapturePreset BuildMv1349ReefLookCheck()
        {
            string outDir = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Logs"));
            var median = new float[3] { -1f, -1f, -1f };
            var p90 = new float[3] { -1f, -1f, -1f };

            IEnumerator JumpAndSettle(string areaId)
            {
                if (!DevModeController.TryJumpToArea(areaId))
                    throw new CaptureAbortException($"DevModeController.TryJumpToArea(\"{areaId}\") found no map/player to jump");

                var hud = FindFirstObjectByType<HudController>();
                if (hud != null) hud.gameObject.SetActive(false);

                float until = Time.time + 3f;
                while (Time.time < until) yield return null;
            }

            IEnumerator Prepare(Camera cam)
            {
                for (int i = 0; i < 6; i++) yield return null;
                yield return JumpAndSettle("a1");
            }

            IEnumerator SetupA2(Camera cam) => JumpAndSettle("a2");
            IEnumerator SetupA3(Camera cam) => JumpAndSettle("a3");

            Action<Texture2D> Measure(int slot) => tex =>
            {
                int w = tex.width, h = tex.height;
                Color32[] px = tex.GetPixels32();
                var lumas = new List<float>(w * h / 16 + 1);
                for (int y = 0; y < h; y += 4)
                for (int x = 0; x < w; x += 4)
                {
                    Color32 c = px[y * w + x];
                    lumas.Add(0.2126f * c.r + 0.7152f * c.g + 0.0722f * c.b);
                }
                lumas.Sort();
                median[slot] = lumas.Count == 0 ? 0f : lumas[lumas.Count / 2];
                p90[slot] = lumas.Count == 0 ? 0f : lumas[Mathf.Min(lumas.Count - 1, (int)(lumas.Count * 0.90f))];
            };

            return new CapturePreset
            {
                Key = "mv1349reeflook",
                LogTag = "[MV1349Capture]",
                Flag = "-mv1349shot",
                ArmFile = "Temp/mv1349.arm",
                HeadlessMarker = "Temp/mv1349.headless",
                DoneFileName = "_mv1349_done.txt",
                Width = 1920,
                Height = 1080,
                QualityLevelName = "Mobile",
                DisableBrain = false,
                OutputDirs = new[] { outDir },
                TimeoutSeconds = 120,
                BeforeSceneLoad = () =>
                {
                    SaveSlotData data = SaveSystem.Load(0);
                    data.WorldIndex = WorldCatalog.IndexOf(WorldIds.Reef);
                    SaveSystem.Save(0, data);
                    SaveSystem.ActiveSlot = 0;
                },
                Prepare = Prepare,
                Shots = new List<CaptureShot>
                {
                    new CaptureShot("MV-1349-a1-cargo-bay", NoSetup, measure: Measure(0)),
                    new CaptureShot("MV-1349-a2-companionway", SetupA2, measure: Measure(1)),
                    new CaptureShot("MV-1349-a3-reactor-junction", SetupA3, measure: Measure(2)),
                },
                ExtraReport = () =>
                    $"a1 (10,37): median luminance={median[0]:F1}/255 p90={p90[0]:F1} (target 54 +/-10)\n" +
                    $"a2 (13,13): median luminance={median[1]:F1}/255 p90={p90[1]:F1} (target 54 +/-10)\n" +
                    $"a3 (37.5,8.5): median luminance={median[2]:F1}/255 p90={p90[2]:F1} (target 47 +/-10)\n",
            };
        }

        // ---- MV1335CurrentLaneCheck (MV-1335 AC3/AC5) -----------------------------------------

        /// <summary>MV-1335's own one-shot evidence: a16_cur1 (dir S, reverseEvery 10 — the same lane
        /// <c>MV1335CurrentLaneVisualTests</c> reads back), captured at the live play camera under the
        /// Mobile quality tier (HDR on, MV-1273) — same "LIVE play camera, never a standalone framing
        /// pose" technique <see cref="BuildMv1266ReefPlayCameraCheck"/> established. Measures the two
        /// numbers AC3 names: the band's own mean hue, sampled a couple of metres ahead of Max along
        /// the lane's own flow direction (clear of his own character silhouette, still inside the
        /// lane's rect), and its luminance delta against the plain floor beside it, sampled
        /// perpendicular to the lane just outside its own half-width — both world points resolved from
        /// the real loaded <see cref="MapEntity"/>, never guessed screen coordinates. Written to
        /// <c>Logs/</c>, same "one-shot evidence for the fix comment" reasoning
        /// <see cref="BuildMv1334ReefDeckBusyCheck"/> already documents — AC5's own "no further capture
        /// loops" means this runs once and reports whatever it measures.</summary>
        private static CapturePreset BuildMv1335CurrentLaneCheck()
        {
            string outDir = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Logs"));

            float bandMeanHue = -1f;
            float bandLuma = -1f;
            float floorLuma = -1f;
            bool measured = false;
            Vector3 lanePointWorld = default, floorPointWorld = default;
            bool pointsResolved = false;

            IEnumerator Prepare(Camera cam)
            {
                for (int i = 0; i < 6; i++) yield return null;

                if (!DevModeController.TryJumpToArea("a16"))
                    throw new CaptureAbortException("DevModeController.TryJumpToArea(\"a16\") found no map/player to jump");

                MapData map = EnemyNavigation.Map;
                MapEntity lane = map?.Entity("a16_cur1");
                if (lane == null)
                    throw new CaptureAbortException("reef_config.json's own a16_cur1 did not resolve after the area jump");

                GameObject playerObj = GameObject.FindGameObjectWithTag("Player");
                if (playerObj == null)
                    throw new CaptureAbortException("no Player found after the area jump");

                Vector3 flow = MapGeometry.CurrentDirectionVector(lane.facing);
                Vector3 across = new Vector3(flow.z, 0f, -flow.x);
                Vector3 laneCenter = new Vector3(lane.x, 0f, lane.z);
                // Offset FAR enough from where Max himself stands (laneCenter, below) that the sample
                // box lands on the band, not on his own body/selection-ring glow — MV-1335's first
                // capture stood Max exactly on lanePointWorld and then sampled that SAME point, so
                // "lane band" luma/hue barely moved across two real material-colour edits because it was
                // actually reading Max, not the lane.
                lanePointWorld = laneCenter + flow * Mathf.Min(4f, lane.depth * 0.4f);
                floorPointWorld = laneCenter + across * (lane.width * 0.5f + 3f);
                pointsResolved = true;

                // Same collider-disable/teleport/re-enable shape DevModeController.TryJumpToArea itself
                // uses — stand Max at the lane's own centre so the play camera frames it, clear of
                // where the band sample above is actually taken.
                var cc = playerObj.GetComponent<CharacterController>();
                bool wasEnabled = cc != null && cc.enabled;
                if (cc != null) cc.enabled = false;
                playerObj.transform.position = new Vector3(laneCenter.x, playerObj.transform.position.y, laneCenter.z);
                if (cc != null) cc.enabled = wasEnabled;

                // Same settle window BuildMv1266ReefPlayCameraCheck/BuildMv1334ReefDeckBusyCheck use —
                // let the camera's own damping/look-ahead reach its settled play pose before the shot.
                float until = Time.time + 3f;
                while (Time.time < until) yield return null;
            }

            bool TrySampleBox(Texture2D tex, Color32[] px, int w, int h, Vector3 worldPos, out float meanLuma, out float meanHueDeg)
            {
                meanLuma = 0f; meanHueDeg = 0f;
                if (Camera.main == null) return false;

                Vector3 vp = Camera.main.WorldToViewportPoint(worldPos);
                if (vp.z <= 0f || vp.x < 0f || vp.x > 1f || vp.y < 0f || vp.y > 1f) return false;

                int cx = Mathf.RoundToInt(vp.x * w), cy = Mathf.RoundToInt(vp.y * h);
                const int half = 10;
                double sumLuma = 0, sumHue = 0; int count = 0;
                for (int dy = -half; dy <= half; dy++)
                {
                    int y = cy + dy;
                    if (y < 0 || y >= h) continue;
                    for (int dx = -half; dx <= half; dx++)
                    {
                        int x = cx + dx;
                        if (x < 0 || x >= w) continue;
                        Color32 c32 = px[y * w + x];
                        sumLuma += 0.2126 * c32.r + 0.7152 * c32.g + 0.0722 * c32.b;
                        Color.RGBToHSV((Color)c32, out float hue, out _, out _);
                        sumHue += hue * 360f;
                        count++;
                    }
                }
                if (count == 0) return false;
                meanLuma = (float)(sumLuma / count);
                meanHueDeg = (float)(sumHue / count);
                return true;
            }

            void Measure(Texture2D tex)
            {
                if (!pointsResolved) { measured = false; return; }

                int w = tex.width, h = tex.height;
                Color32[] px = tex.GetPixels32();

                bool laneOk = TrySampleBox(tex, px, w, h, lanePointWorld, out bandLuma, out bandMeanHue);
                bool floorOk = TrySampleBox(tex, px, w, h, floorPointWorld, out floorLuma, out _);
                measured = laneOk && floorOk;
            }

            return new CapturePreset
            {
                Key = "mv1335currentlane",
                LogTag = "[MV1335Capture]",
                Flag = "-mv1335shot",
                ArmFile = "Temp/mv1335.arm",
                HeadlessMarker = "Temp/mv1335.headless",
                DoneFileName = "_mv1335_done.txt",
                Width = 1920,
                Height = 1080,
                QualityLevelName = "Mobile",
                DisableBrain = false,   // AC3's own "at the play camera"
                OutputDirs = new[] { outDir },
                TimeoutSeconds = 90,
                BeforeSceneLoad = () =>
                {
                    SaveSlotData data = SaveSystem.Load(0);
                    data.WorldIndex = WorldCatalog.IndexOf(WorldIds.Reef);
                    SaveSystem.Save(0, data);
                    SaveSystem.ActiveSlot = 0;
                },
                Prepare = Prepare,
                Shots = new List<CaptureShot> { new CaptureShot("MV-1335-a16-current-lane", NoSetup, measure: Measure) },
                ExtraReport = () =>
                    measured
                        ? $"lane band: mean hue={bandMeanHue:F1} deg (AC3 target 180-215), luma={bandLuma:F1}/255\n" +
                          $"plain floor beside it: luma={floorLuma:F1}/255, delta={Mathf.Abs(bandLuma - floorLuma):F1} (AC3 floor: >=20)\n"
                        : "lane/floor sample point(s) fell outside the captured frame -- AC3 not measured this shot.\n",
            };
        }

        // ---- MV1336ShipGlowCapCheck (MV-1336 AC1/AC4) -----------------------------------------

        /// <summary>MV-1336's own before/after evidence: the real Mothership Hangar (a1, same area
        /// <see cref="BuildMv1332HangarBloomCheck"/> already uses this technique for), under the Mobile
        /// quality tier (HDR on, MV-1273) at the LIVE play camera, with Orbitals forced to max level
        /// (ORBS/REACH/POWER/SPIN all maxed, same <see cref="BuildMv1241OrbitalsLook"/> state-setting,
        /// applied in <c>Prepare</c> rather than <c>BeforeSceneLoad</c> for the same reason that preset's
        /// own comment documents: <c>HomeScreen</c>'s "fresh run start" <c>WeaponSystemState.Reset()</c>
        /// fires during the boot window and would silently wipe an earlier override) so the real Max
        /// carries spinning orbs next to the Hangar's own hazard-yellow launch-pad lane lines
        /// (<see cref="ShipKit.BuildLaunchPadHazardStripes"/>, already dressed into area a1 by
        /// <see cref="MaxWorlds.Arena.ShipDressing.Dress"/>) — Lee's own screenshot scenario. Measures the
        /// same two AC1 numbers <see cref="BuildMv1332HangarBloomCheck"/> does (worst 200x200 px window,
        /// Max's own body-vs-30px-ring delta), re-thresholded to THIS ticket's own AC1 (median &lt;=170,
        /// not MV-1332's 200). Written to <c>Logs/</c>, same one-shot before/after reasoning
        /// <see cref="BuildMv1334ReefDeckBusyCheck"/> already documents.</summary>
        private static CapturePreset BuildMv1336ShipGlowCapCheck()
        {
            string outDir = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Logs"));

            float worstWindowMeanLuma = -1f;
            float worstWindowMedianLuma = -1f;
            int worstWindowX = -1, worstWindowY = -1;
            float maxBodyLuma = float.NaN;
            float maxRingLuma = float.NaN;
            bool maxFound = false;
            string orbitalsDiagnostic = "(not sampled)";

            IEnumerator Prepare(Camera cam)
            {
                for (int i = 0; i < 6; i++) yield return null;

                if (!DevModeController.TryJumpToArea("a1"))
                    throw new CaptureAbortException("DevModeController.TryJumpToArea(\"a1\") found no map/player to jump");

                // Same post-reset timing fix BuildMv1241OrbitalsLook's own comment documents: setting
                // this in BeforeSceneLoad gets silently wiped by HomeScreen's run-start reset.
                RigBoard.UseWorld(WorldCatalog.IndexOf(WorldIds.Mothership));   // s_orb/s_rad/s_odm/s_spd live only here
                WeaponSystemState.SecondaryKind = SecondaryKind.Orbitals;
                RigState.RestoreSnapshot(new Dictionary<string, int> { { "s_orb", 4 }, { "s_rad", 4 }, { "s_odm", 5 }, { "s_spd", 4 } },
                    new[] { "SECONDARY" });

                var hud = FindFirstObjectByType<HudController>();
                if (hud != null) hud.gameObject.SetActive(false);

                // Same settle window BuildMv1332HangarBloomCheck uses, plus extra time for the Orbitals
                // trail/ring to build and spin up to its own steady state.
                float until = Time.time + 3f;
                while (Time.time < until) yield return null;

                // Diagnostic only (not an AC) -- confirms whether the override above actually stuck on
                // the REAL player by shot time, so a dim/empty frame can be told apart from "Orbitals
                // just never got equipped this run".
                var diagPlayer = GameObject.FindGameObjectWithTag("Player");
                var diagOrbitals = diagPlayer != null ? diagPlayer.GetComponent<Orbitals>() : null;
                orbitalsDiagnostic = diagOrbitals != null
                    ? $"SecondaryKind={WeaponSystemState.SecondaryKind} SECONDARYunlocked={RigState.IsCategoryUnlocked("SECONDARY")} " +
                      $"OrbCount={diagOrbitals.OrbCount} Reach={diagOrbitals.Reach:F1}"
                    : "no Orbitals component found on the Player after the jump";
            }

            void Measure(Texture2D tex)
            {
                const int Window = 200; // AC1's own region size
                const int Stride = 50;  // overlap so the true worst region isn't straddled by a tile boundary
                int w = tex.width, h = tex.height;
                Color32[] px = tex.GetPixels32(); // row 0 = bottom, Unity's own texture convention
                float Luma(Color32 c) => 0.2126f * c.r + 0.7152f * c.g + 0.0722f * c.b;

                var sat = new double[(w + 1) * (h + 1)];
                for (int y = 0; y < h; y++)
                {
                    double rowSum = 0;
                    for (int x = 0; x < w; x++)
                    {
                        rowSum += Luma(px[y * w + x]);
                        sat[(y + 1) * (w + 1) + (x + 1)] = rowSum + sat[y * (w + 1) + (x + 1)];
                    }
                }
                double WindowSum(int x0, int y0) =>
                    sat[(y0 + Window) * (w + 1) + (x0 + Window)] - sat[y0 * (w + 1) + (x0 + Window)] -
                    sat[(y0 + Window) * (w + 1) + x0] + sat[y0 * (w + 1) + x0];

                double bestMean = -1;
                for (int y0 = 0; y0 + Window <= h; y0 += Stride)
                {
                    for (int x0 = 0; x0 + Window <= w; x0 += Stride)
                    {
                        double mean = WindowSum(x0, y0) / (Window * Window);
                        if (mean > bestMean) { bestMean = mean; worstWindowX = x0; worstWindowY = y0; }
                    }
                }
                worstWindowMeanLuma = (float)bestMean;

                if (worstWindowX >= 0)
                {
                    var sample = new List<float>(Window * Window / 4);
                    for (int dy = 0; dy < Window; dy += 2)
                        for (int dx = 0; dx < Window; dx += 2)
                            sample.Add(Luma(px[(worstWindowY + dy) * w + (worstWindowX + dx)]));
                    sample.Sort();
                    worstWindowMedianLuma = sample.Count == 0 ? 0f : sample[sample.Count / 2];
                }

                var maxGo = GameObject.FindGameObjectWithTag("Player");
                if (maxGo != null)
                {
                    Vector3 vp = Camera.main.WorldToViewportPoint(maxGo.transform.position + Vector3.up * 0.8f);
                    if (vp.z > 0f && vp.x >= 0f && vp.x <= 1f && vp.y >= 0f && vp.y <= 1f)
                    {
                        int cx = Mathf.RoundToInt(vp.x * w), cy = Mathf.RoundToInt(vp.y * h);

                        float SampleBox(int px0, int py0, int half)
                        {
                            double sum = 0; int count = 0;
                            for (int dy = -half; dy <= half; dy++)
                            {
                                int y = py0 + dy;
                                if (y < 0 || y >= h) continue;
                                for (int dx = -half; dx <= half; dx++)
                                {
                                    int x = px0 + dx;
                                    if (x < 0 || x >= w) continue;
                                    sum += Luma(px[y * w + x]);
                                    count++;
                                }
                            }
                            return count > 0 ? (float)(sum / count) : float.NaN;
                        }

                        maxBodyLuma = SampleBox(cx, cy, 8);

                        const int RingRadius = 30;
                        double ringSum = 0; int ringCount = 0;
                        for (int a = 0; a < 8; a++)
                        {
                            float rad = a * Mathf.PI * 2f / 8f;
                            int rx = cx + Mathf.RoundToInt(Mathf.Cos(rad) * RingRadius);
                            int ry = cy + Mathf.RoundToInt(Mathf.Sin(rad) * RingRadius);
                            float s = SampleBox(rx, ry, 2);
                            if (!float.IsNaN(s)) { ringSum += s; ringCount++; }
                        }
                        maxRingLuma = ringCount > 0 ? (float)(ringSum / ringCount) : float.NaN;
                        maxFound = true;
                    }
                }
            }

            return new CapturePreset
            {
                Key = "mv1336shipglowcap",
                LogTag = "[MV1336Capture]",
                Flag = "-mv1336shot",
                ArmFile = "Temp/mv1336.arm",
                HeadlessMarker = "Temp/mv1336.headless",
                DoneFileName = "_mv1336_done.txt",
                Width = 1920,
                Height = 1080,
                QualityLevelName = "Mobile",
                DisableBrain = false,   // the ticket's own "at the play camera"
                OutputDirs = new[] { outDir },
                TimeoutSeconds = 90,
                BeforeSceneLoad = () =>
                {
                    SaveSlotData data = SaveSystem.Load(0);
                    data.WorldIndex = WorldCatalog.IndexOf(WorldIds.Mothership);
                    SaveSystem.Save(0, data);
                    SaveSystem.ActiveSlot = 0;
                },
                Prepare = Prepare,
                Shots = new List<CaptureShot> { new CaptureShot("MV-1336-a1-ship-glow-cap", NoSetup, measure: Measure) },
                ExtraReport = () =>
                    $"worst 200x200 window at ({worstWindowX},{worstWindowY}): mean luma={worstWindowMeanLuma:F1}/255 " +
                    $"median luma={worstWindowMedianLuma:F1}/255 (AC1 cap: median <=170)\n" +
                    (maxFound
                        ? $"Max body luma={maxBodyLuma:F1}/255 vs 30px ring luma={maxRingLuma:F1}/255 " +
                          $"delta={Mathf.Abs(maxBodyLuma - maxRingLuma):F1} (AC1 floor: >=25)\n"
                        : "Max not found in frame -- AC1's body/ring delta not measured this shot.\n") +
                    $"Orbitals diagnostic: {orbitalsDiagnostic}\n",
            };
        }

        // ---- Mv1354LightMissilePowerLook (MV-1354 AC2) ----------------------------------------

        /// <summary>MV-1354 AC2: two shots through the live production camera (Mothership a1, Mobile tier,
        /// HDR bloom on), each a 5-ball Light Missile volley held still in front of Max - POWER 1, then
        /// POWER 8. Each ball's bright blob (pixels over 150 luma, 4-connected, flood-filled from the
        /// ball's own projected pixel) gives a pixel diameter (equivalent circle) and a mean hue.
        /// One capture each, no tuning loop.</summary>
        private static CapturePreset BuildMv1354LightMissilePowerLook()
        {
            string outDir = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Logs"));
            var diameters = new[] { new List<float>(), new List<float>() };
            var hues = new[] { new List<float>(), new List<float>() };
            var balls = new List<Vector3>();

            IEnumerator Prepare(Camera cam)
            {
                for (int i = 0; i < 6; i++) yield return null;
                if (!DevModeController.TryJumpToArea("a1"))
                    throw new CaptureAbortException("DevModeController.TryJumpToArea(\"a1\") found no map/player to jump");
                var hud = FindFirstObjectByType<HudController>();
                if (hud != null) hud.gameObject.SetActive(false);
                float until = Time.time + 3f;
                while (Time.time < until) yield return null;
            }

            Func<Camera, IEnumerator> SetupLevel(int level) => cam => SetupLevelRoutine(level);

            IEnumerator SetupLevelRoutine(int level)
            {
                LightMissileBall.ClearAll();
                balls.Clear();
                var max = GameObject.FindGameObjectWithTag("Player");
                Vector3 centre = (max != null ? max.transform.position : Vector3.zero) + new Vector3(0f, 0f, 3f);
                centre.y = LightMissileBall.FlightHeight;
                for (int i = 0; i < 5; i++)
                {
                    Vector3 p = centre + new Vector3((i - 2) * 2.0f, 0f, 0f);
                    balls.Add(p);
                    LightMissileBall.Spawn(p, Vector3.forward, speed: 0f, damage: 0f, trackingBase: 0f,
                        areaIndex: 0, powerLevel: level);
                }
                for (int i = 0; i < 4; i++) yield return null;
            }

            Action<Texture2D> Measure(int slot) => tex =>
            {
                int w = tex.width, h = tex.height;
                Color32[] px = tex.GetPixels32();
                float Luma(Color32 c) => 0.2126f * c.r + 0.7152f * c.g + 0.0722f * c.b;
                var visited = new bool[w * h];
                var stack = new Stack<int>();
                const int Window = 200;

                foreach (Vector3 wp in balls)
                {
                    Vector3 vp = Camera.main.WorldToViewportPoint(wp);
                    if (vp.z <= 0f) continue;
                    int cx = Mathf.RoundToInt(vp.x * w), cy = Mathf.RoundToInt(vp.y * h);
                    // seed = brightest pixel within 20 px of the projected centre
                    int seed = -1; float best = 150f;
                    for (int dy = -20; dy <= 20; dy++)
                    for (int dx = -20; dx <= 20; dx++)
                    {
                        int x = cx + dx, y = cy + dy;
                        if (x < 0 || y < 0 || x >= w || y >= h) continue;
                        float l = Luma(px[y * w + x]);
                        if (l > best) { best = l; seed = y * w + x; }
                    }
                    if (seed < 0) continue;

                    int count = 0; double r = 0, g = 0, b = 0;
                    stack.Clear(); stack.Push(seed); visited[seed] = true;
                    while (stack.Count > 0)
                    {
                        int idx = stack.Pop();
                        int x = idx % w, y = idx / w;
                        Color32 c = px[idx];
                        count++; r += c.r; g += c.g; b += c.b;
                        for (int k = 0; k < 4; k++)
                        {
                            int nx = x + (k == 0 ? 1 : k == 1 ? -1 : 0), ny = y + (k == 2 ? 1 : k == 3 ? -1 : 0);
                            if (nx < 0 || ny < 0 || nx >= w || ny >= h) continue;
                            if (Mathf.Abs(nx - cx) > Window || Mathf.Abs(ny - cy) > Window) continue;
                            int ni = ny * w + nx;
                            if (visited[ni] || Luma(px[ni]) <= 150f) continue;
                            visited[ni] = true; stack.Push(ni);
                        }
                    }
                    diameters[slot].Add(2f * Mathf.Sqrt(count / Mathf.PI));
                    Color.RGBToHSV(new Color((float)(r / count) / 255f, (float)(g / count) / 255f, (float)(b / count) / 255f),
                        out float hue, out _, out _);
                    hues[slot].Add(hue * 360f);
                }
            };

            string Summary(int slot, string label)
            {
                if (diameters[slot].Count == 0) return $"{label}: no blobs measured\n";
                float d = 0f; foreach (float v in diameters[slot]) d += v; d /= diameters[slot].Count;
                // hues sit near magenta (~280-330 deg); average on the circle via unit vectors
                double sx = 0, sy = 0;
                foreach (float hdeg in hues[slot]) { sx += Mathf.Cos(hdeg * Mathf.Deg2Rad); sy += Mathf.Sin(hdeg * Mathf.Deg2Rad); }
                float hue = Mathf.Atan2((float)sy, (float)sx) * Mathf.Rad2Deg; if (hue < 0f) hue += 360f;
                return $"{label}: {diameters[slot].Count} blobs, mean blob diameter={d:F1}px " +
                       $"(per ball: {string.Join(", ", diameters[slot].ConvertAll(v => v.ToString("F1")))}), mean hue={hue:F1} deg\n";
            }

            return new CapturePreset
            {
                Key = "mv1354lightmissilepower",
                LogTag = "[MV1354Capture]",
                Flag = "-mv1354shot",
                ArmFile = "Temp/mv1354.arm",
                HeadlessMarker = "Temp/mv1354.headless",
                DoneFileName = "_mv1354_done.txt",
                Width = 1920,
                Height = 1080,
                QualityLevelName = "Mobile",
                DisableBrain = false,   // the live production camera
                OutputDirs = new[] { outDir },
                TimeoutSeconds = 120,
                BeforeSceneLoad = () =>
                {
                    SaveSlotData data = SaveSystem.Load(0);
                    data.WorldIndex = WorldCatalog.IndexOf(WorldIds.Mothership);
                    SaveSystem.Save(0, data);
                    SaveSystem.ActiveSlot = 0;
                },
                Prepare = Prepare,
                Shots = new List<CaptureShot>
                {
                    new CaptureShot("MV-1354-L1-volley", SetupLevel(1), measure: Measure(0)),
                    new CaptureShot("MV-1354-L8-volley", SetupLevel(8), measure: Measure(1)),
                },
                Cleanup = () => LightMissileBall.DestroyPoolForTests(),
                ExtraReport = () => Summary(0, "POWER 1") + Summary(1, "POWER 8"),
            };
        }

        // ---- Mv1373OrbitalsPowerLook (MV-1373 AC2) --------------------------------------------

        /// <summary>MV-1373 AC2: 8 orbs on the real Max at POWER 1 then POWER 5 through the live production
        /// camera (HDR Mobile tier). Measures each orb's bright blob (connected pixels over 150 luma, same
        /// method as MV-1354) and reports the POWER 5 / POWER 1 mean-diameter ratio. One capture each.</summary>
        private static CapturePreset BuildMv1373OrbitalsPowerLook()
        {
            string outDir = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Logs"));
            var diameters = new[] { new List<float>(), new List<float>() };
            var diag = new[] { "(not sampled)", "(not sampled)" };

            IEnumerator Prepare(Camera cam)
            {
                for (int i = 0; i < 6; i++) yield return null;
                if (!DevModeController.TryJumpToArea("a1"))
                    throw new CaptureAbortException("DevModeController.TryJumpToArea(\"a1\") found no map/player to jump");
                var hud = FindFirstObjectByType<HudController>();
                if (hud != null) hud.gameObject.SetActive(false);
                float until = Time.time + 1f;
                while (Time.time < until) yield return null;
            }

            Func<Camera, IEnumerator> SetupLevel(int slot, int power) => cam => SetupLevelRoutine(slot, power);

            IEnumerator SetupLevelRoutine(int slot, int power)
            {
                RigBoard.UseWorld(WorldCatalog.IndexOf(WorldIds.Mothership));
                WeaponSystemState.SecondaryKind = SecondaryKind.Orbitals;
                RigState.RestoreSnapshot(new Dictionary<string, int> { { "s_orb", 7 }, { "s_rad", 4 }, { "s_odm", power }, { "s_spd", 4 } },
                    new[] { "SECONDARY" });
                float until = Time.time + 3f;   // 0.6 s eased growth + trail build-up
                while (Time.time < until) yield return null;
                var player = GameObject.FindGameObjectWithTag("Player");
                var o = player != null ? player.GetComponent<Orbitals>() : null;
                diag[slot] = o != null ? $"POWER={power} OrbCount={o.OrbCount} Reach={o.Reach:F1}" : "no Orbitals on Player";
            }

            Action<Texture2D> Measure(int slot) => tex =>
            {
                var player = GameObject.FindGameObjectWithTag("Player");
                var o = player != null ? player.GetComponent<Orbitals>() : null;
                if (o == null) return;
                int w = tex.width, h = tex.height;
                Color32[] px = tex.GetPixels32();
                float Luma(Color32 c) => 0.2126f * c.r + 0.7152f * c.g + 0.0722f * c.b;
                var visited = new bool[w * h];
                var stack = new Stack<int>();
                const int Window = 200;
                for (int n = 0; n < o.OrbCount; n++)
                {
                    Vector3 vp = Camera.main.WorldToViewportPoint(o.OrbPosition(n));
                    if (vp.z <= 0f) continue;
                    int cx = Mathf.RoundToInt(vp.x * w), cy = Mathf.RoundToInt(vp.y * h);
                    int seed = -1; float best = 150f;
                    for (int dy = -20; dy <= 20; dy++)
                    for (int dx = -20; dx <= 20; dx++)
                    {
                        int x = cx + dx, y = cy + dy;
                        if (x < 0 || y < 0 || x >= w || y >= h) continue;
                        float l = Luma(px[y * w + x]);
                        if (l > best) { best = l; seed = y * w + x; }
                    }
                    if (seed < 0 || visited[seed]) continue;
                    int count = 0;
                    stack.Clear(); stack.Push(seed); visited[seed] = true;
                    while (stack.Count > 0)
                    {
                        int idx = stack.Pop();
                        int x = idx % w, y = idx / w;
                        count++;
                        for (int k = 0; k < 4; k++)
                        {
                            int nx = x + (k == 0 ? 1 : k == 1 ? -1 : 0), ny = y + (k == 2 ? 1 : k == 3 ? -1 : 0);
                            if (nx < 0 || ny < 0 || nx >= w || ny >= h) continue;
                            if (Mathf.Abs(nx - cx) > Window || Mathf.Abs(ny - cy) > Window) continue;
                            int ni = ny * w + nx;
                            if (visited[ni] || Luma(px[ni]) <= 150f) continue;
                            visited[ni] = true; stack.Push(ni);
                        }
                    }
                    diameters[slot].Add(2f * Mathf.Sqrt(count / Mathf.PI));
                }
            };

            float Mean(int slot)
            {
                if (diameters[slot].Count == 0) return 0f;
                float d = 0f; foreach (float v in diameters[slot]) d += v;
                return d / diameters[slot].Count;
            }

            string Summary(int slot, string label) =>
                $"{label}: {diag[slot]}; {diameters[slot].Count} blobs, mean blob diameter={Mean(slot):F1}px " +
                $"(per orb: {string.Join(", ", diameters[slot].ConvertAll(v => v.ToString("F1")))})\n";

            return new CapturePreset
            {
                Key = "mv1373orbitalspower",
                LogTag = "[MV1373Capture]",
                Flag = "-mv1373shot",
                ArmFile = "Temp/mv1373.arm",
                HeadlessMarker = "Temp/mv1373.headless",
                DoneFileName = "_mv1373_done.txt",
                Width = 1920,
                Height = 1080,
                QualityLevelName = "Mobile",
                DisableBrain = false,   // the live production camera
                OutputDirs = new[] { outDir },
                TimeoutSeconds = 120,
                BeforeSceneLoad = () =>
                {
                    SaveSlotData data = SaveSystem.Load(0);
                    data.WorldIndex = WorldCatalog.IndexOf(WorldIds.Mothership);
                    SaveSystem.Save(0, data);
                    SaveSystem.ActiveSlot = 0;
                },
                Prepare = Prepare,
                Shots = new List<CaptureShot>
                {
                    new CaptureShot("MV-1373-P1-orbs8", SetupLevel(0, 1), measure: Measure(0)),
                    new CaptureShot("MV-1373-P5-orbs8", SetupLevel(1, 5), measure: Measure(1)),
                },
                ExtraReport = () => Summary(0, "POWER 1") + Summary(1, "POWER 5") +
                    $"ratio POWER5/POWER1 blob diameter = {(Mean(0) > 0f ? Mean(1) / Mean(0) : 0f):F3} (AC2: <= 1.3)\n",
            };
        }

        // ---- Mv1375ProjectorLimeLook (MV-1375 AC2) --------------------------------------------

        /// <summary>MV-1375 AC2: World 5 (Mothership) area a4, one Shield Projector with a live dome over four
        /// Rushers, one capture through the live production camera. Reports the mean hue of the Projector's lime
        /// pixels and of the dome's greenish pixels.</summary>
        private static CapturePreset BuildMv1375ProjectorLimeLook()
        {
            string outDir = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Logs"));
            string imagesDir = @"C:\Dev\MaxVsTheWorlds-Images\_screens";
            RobotEnemy projector = null;
            var rushers = new List<RobotEnemy>();
            GameObject spawnerGo = null;
            string report = "(not measured)\n";

            IEnumerator Setup(Camera cam)
            {
                for (int i = 0; i < 6; i++) yield return null;
                if (!DevModeController.TryJumpToArea("a4"))
                    throw new CaptureAbortException("DevModeController.TryJumpToArea(\"a4\") found no map/player to jump");
                var hud = FindFirstObjectByType<HudController>();
                if (hud != null) hud.gameObject.SetActive(false);
                var max = GameObject.FindGameObjectWithTag("Player");
                if (max == null) throw new CaptureAbortException("no Player-tagged Max");
                Vector3 fwd = max.transform.forward; fwd.y = 0f; fwd.Normalize();
                Vector3 right = Vector3.Cross(Vector3.up, fwd);
                Vector3 centre = max.transform.position + fwd * 9f;
                centre.y = 0f;

                spawnerGo = new GameObject("MV1375CaptureSpawner");
                spawnerGo.transform.position = centre;
                var spawner = spawnerGo.AddComponent<EnemySpawner>();
                var pl = spawner.SpawnExact(EnemyKind.Projector, 1);
                if (pl.Count == 0) throw new CaptureAbortException("could not spawn a Projector");
                projector = pl[0];
                projector.transform.position = centre + right * 5f + Vector3.up * EnemyArchetype.Of(EnemyKind.Projector).SpawnHeight;
                Vector3[] offs = { -right * 1.5f, -right * 3f + fwd * 1.5f, -right * 3f - fwd * 1.5f, -right * 4.5f };
                var rl = spawner.SpawnExact(EnemyKind.Rusher, offs.Length);
                for (int i = 0; i < rl.Count; i++)
                {
                    rl[i].transform.position = centre + offs[i] + Vector3.up * EnemyArchetype.Of(EnemyKind.Rusher).SpawnHeight;
                    rushers.Add(rl[i]);
                }
                float until = Time.time + 2f;
                while (Time.time < until) yield return null;
                if (!projector.HasDome) throw new CaptureAbortException("Projector has no live dome after 2 s");
            }

            void Measure(Texture2D tex)
            {
                int w = tex.width, h = tex.height;
                Color32[] px = tex.GetPixels32();
                float MeanHue(Vector3 world, int half, Func<float, float, float, bool> accept, out int n)
                {
                    Vector3 vp = Camera.main.WorldToViewportPoint(world);
                    n = 0; float sum = 0f;
                    int cx = Mathf.RoundToInt(vp.x * w), cy = Mathf.RoundToInt(vp.y * h);
                    for (int y = Mathf.Max(0, cy - half); y < Mathf.Min(h, cy + half); y++)
                    for (int x = Mathf.Max(0, cx - half); x < Mathf.Min(w, cx + half); x++)
                    {
                        Color.RGBToHSV((Color)px[y * w + x], out float hh, out float ss, out float vv);
                        if (!accept(hh, ss, vv)) continue;
                        sum += hh; n++;
                    }
                    return n > 0 ? sum / n * 360f : -1f;
                }
                float projHue = MeanHue(projector.transform.position + Vector3.up * 1.4f, 160,
                    (hh, ss, vv) => hh > 0.2f && hh < 0.4f && ss > 0.5f && vv > 0.6f, out int pn);
                float domeHue = MeanHue(projector.DomeCenter + Vector3.up * 1f, 260,
                    (hh, ss, vv) => hh > 0.2f && hh < 0.4f && ss > 0.3f, out int dn);
                report = $"Projector lime pixels: n={pn} mean hue={projHue:F1} deg (#7CFF3A = 100.3 deg)\n" +
                         $"Dome greenish pixels: n={dn} mean hue={domeHue:F1} deg\n";
            }

            return new CapturePreset
            {
                Key = "mv1375projectorlime",
                LogTag = "[MV1375Capture]",
                Flag = "-mv1375shot",
                ArmFile = "Temp/mv1375.arm",
                HeadlessMarker = "Temp/mv1375.headless",
                DoneFileName = "_mv1375_done.txt",
                Width = 1920,
                Height = 1080,
                QualityLevelName = "Mobile",
                DisableBrain = false,
                OutputDirs = new[] { outDir, imagesDir },
                TimeoutSeconds = 120,
                BeforeSceneLoad = () =>
                {
                    SaveSlotData data = SaveSystem.Load(0);
                    data.WorldIndex = WorldCatalog.IndexOf(WorldIds.Mothership);
                    SaveSystem.Save(0, data);
                    SaveSystem.ActiveSlot = 0;
                },
                Shots = new List<CaptureShot> { new CaptureShot("MV-1375", Setup, measure: Measure) },
                ExtraReport = () => report,
            };
        }

        // ---- Mv1337CradleRingThinCheck (MV-1337 AC2) -----------------------------------------

        /// <summary>MV-1337's own AC2 evidence: a synthetic cradle placed beside Max (same recipe
        /// <see cref="BuildMv1227AssemblyCradle"/> uses), shot at the real play camera
        /// (<c>DisableBrain = false</c>, same convention <see cref="BuildMv1336ShipGlowCapCheck"/>
        /// uses for "at the play camera"). The one saved PNG is the ring-shown frame; the ring-hidden
        /// comparison frame is rendered a second time inside <c>Measure</c> purely for the pixel diff
        /// and is never written to disk — AC4's "ONE capture... no further capture loops" is about
        /// saved files, not about how many times the GPU renders.</summary>
        private static CapturePreset BuildMv1337CradleRingThinCheck()
        {
            const int SuperSample = 2;
            string outDir = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Logs"));

            GameObject cradleGo = null;
            AssemblyCradle cradleRef = null;
            Camera capturedCam = null;
            int farFieldSampleCount = -1;
            float farFieldMeanDelta = -1f;
            float farFieldMaxDelta = -1f;
            string diagnostic = "(not measured)";

            IEnumerator Setup(Camera cam)
            {
                for (int i = 0; i < 6; i++) yield return null;   // let the self-installing systems dress the world first

                var maxGo = GameObject.FindGameObjectWithTag("Player");
                if (maxGo == null) throw new CaptureAbortException("no Player-tagged Max in the scene");

                var hud = FindFirstObjectByType<HudController>();
                if (hud != null) hud.gameObject.SetActive(false);

                // Same synthetic-cradle recipe BuildMv1227AssemblyCradle uses — well clear of any set
                // dressing near Max's own spawn.
                Vector3 focus = maxGo.transform.position + maxGo.transform.forward * 10f;
                cradleGo = GameObject.CreatePrimitive(PrimitiveType.Cube);
                cradleGo.name = "MV1337CaptureAssemblyCradle";
                cradleGo.transform.position = focus;
                cradleGo.transform.localScale = new Vector3(3f, 3f, 3f);
                cradleRef = cradleGo.AddComponent<AssemblyCradle>(); // Awake runs Build() synchronously in Play mode

                var spawner = cradleGo.GetComponent<EnemySpawner>();
                spawner.ConfigureAreaComposition(new WorldComposition { rusher = 1 });
                cradleRef.SetMaxInArea(true);
                cradleRef.Tick(0.1f); // Tick shows the proximity ring unconditionally while alive

                capturedCam = cam;

                // DisableBrain is false below (the ticket's own "at the play camera") — let Cinemachine
                // settle its real follow pose on Max, same settle window BuildMv1266ReefPlayCameraCheck
                // uses, with the cradle already in frame beside him.
                float until = Time.time + 3f;
                while (Time.time < until) yield return null;
            }

            void Measure(Texture2D texShown)
            {
                if (capturedCam == null || cradleRef == null)
                {
                    diagnostic = "no camera/cradle captured -- ring-hidden comparison skipped";
                    return;
                }

                Camera cam = capturedCam;
                int w = texShown.width, h = texShown.height;
                Color32[] shownPx = texShown.GetPixels32();

                DashedGroundRing ring = cradleRef.ProximityRingVisual;
                bool wasVisible = ring != null && ring.Visible;
                ring?.Hide();

                // One extra, UNSAVED render for comparison only — same supersample-then-downsample
                // procedure CaptureDirector.Capture() itself uses, so this second frame's own AA can
                // never masquerade as a ring-caused luminance delta elsewhere in the shot.
                var rt = new RenderTexture(w * SuperSample, h * SuperSample, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
                var small = new RenderTexture(w, h, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
                var texHidden = new Texture2D(w, h, TextureFormat.RGB24, false);
                var prevTarget = cam.targetTexture;
                var prevActive = RenderTexture.active;
                Color32[] hiddenPx;
                try
                {
                    cam.targetTexture = rt;
                    cam.Render();
                    cam.targetTexture = prevTarget;

                    Graphics.Blit(rt, small);
                    RenderTexture.active = small;
                    texHidden.ReadPixels(new Rect(0, 0, w, h), 0, 0);
                    texHidden.Apply();
                    hiddenPx = texHidden.GetPixels32();
                }
                finally
                {
                    RenderTexture.active = prevActive;
                    cam.targetTexture = prevTarget;
                    Destroy(texHidden);
                    rt.Release(); Destroy(rt);
                    small.Release(); Destroy(small);
                    if (wasVisible)
                        ring?.Show(cradleRef.transform.position, GroundRing.GroundLift, AssemblyCradle.ProximityRadius,
                            AssemblyCradle.ProximityRingLineWidth, AssemblyCradle.ProximityRingDashCount);
                }

                float Luma(Color32 c) => 0.2126f * c.r + 0.7152f * c.g + 0.0722f * c.b;

                Vector3 centre = cradleRef.transform.position;
                var ground = new Plane(Vector3.up, centre);

                double sumAbsDelta = 0; float maxAbsDelta = 0f; int count = 0;
                for (int y = 0; y < h; y += 2)
                {
                    for (int x = 0; x < w; x += 2)
                    {
                        // Viewport-space (not screen-space) rays — resolution-independent, so this
                        // matches texShown's own pixel grid regardless of the live camera's actual
                        // pixelWidth/pixelHeight in batchmode.
                        Ray ray = cam.ViewportPointToRay(new Vector3((x + 0.5f) / w, (y + 0.5f) / h, 0f));
                        if (!ground.Raycast(ray, out float enter)) continue;
                        Vector3 world = ray.GetPoint(enter);
                        float distFromRing = Mathf.Abs(
                            Vector2.Distance(new Vector2(world.x, world.z), new Vector2(centre.x, centre.z))
                            - AssemblyCradle.ProximityRadius);
                        if (distFromRing <= 0.3f) continue; // AC2's own exclusion band around the ring itself

                        int idx = y * w + x;
                        float delta = Mathf.Abs(Luma(shownPx[idx]) - Luma(hiddenPx[idx]));
                        sumAbsDelta += delta;
                        if (delta > maxAbsDelta) maxAbsDelta = delta;
                        count++;
                    }
                }

                farFieldSampleCount = count;
                farFieldMeanDelta = count > 0 ? (float)(sumAbsDelta / count) : -1f;
                farFieldMaxDelta = maxAbsDelta;
                diagnostic = $"far-field samples={count}";
            }

            return new CapturePreset
            {
                Key = "mv1337cradleringthin",
                LogTag = "[MV1337Capture]",
                Flag = "-mv1337shot",
                ArmFile = "Temp/mv1337.arm",
                HeadlessMarker = "Temp/mv1337.headless",
                DoneFileName = "_mv1337_done.txt",
                Width = 1920,
                Height = 1080,
                SuperSample = SuperSample,
                QualityLevelName = "Mobile",
                DisableBrain = false,   // the ticket's own "at the play camera"
                OutputDirs = new[] { outDir },
                TimeoutSeconds = 90,
                BeforeSceneLoad = () => { SaveSystem.ActiveSlot = 0; },
                Shots = new List<CaptureShot> { new CaptureShot("MV-1337-cradle-ring-thin", Setup, measure: Measure) },
                Cleanup = () => { if (cradleGo != null) Destroy(cradleGo); },
                ExtraReport = () =>
                    $"AC2 far-field luminance delta (ring shown vs ring hidden, >0.3m from the ring's own " +
                    $"radius): mean={farFieldMeanDelta:F2} max={farFieldMaxDelta:F2} over {farFieldSampleCount} " +
                    $"samples (AC2 ceiling: <=3)\n{diagnostic}\n",
            };
        }

        // ---- Mv1338CradleHueCheck (MV-1338 AC2) -----------------------------------------------

        /// <summary>MV-1338's own AC2 evidence: a synthetic cradle (same recipe
        /// <see cref="BuildMv1227AssemblyCradle"/>/<see cref="BuildMv1337CradleRingThinCheck"/> use)
        /// built in the REAL Mothership deck (area a1, the same lighting <see cref="BuildMv1336ShipGlowCapCheck"/>
        /// exercises) under the Mobile quality tier (HDR on, MV-1273) at the live play camera — the
        /// exact combination the ticket names as the suspected cause ("the deck lighting washing it
        /// out"). A throwaway cradle first proves AC2's own timing half ("one completed robot ... within
        /// 4.5s of a build starting") via the production <see cref="AssemblyCradle.Tick"/> loop alone,
        /// with no camera/texture work in the way; a second cradle then poses mid-build (the Plates
        /// stage, matching <see cref="BuildMv1227AssemblyCradle"/>'s own "a cradle caught mid-build") for
        /// the actual shot, whose median hue <see cref="Measure"/> reads back.</summary>
        private static CapturePreset BuildMv1338CradleHueCheck()
        {
            string outDir = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Logs"));

            float medianHueDeg = -1f;
            bool hueInRedBand = false;
            int sampledPixels = 0;
            bool robotLeftWithinWindow = false;
            float robotLeaveSeconds = -1f;

            GameObject cradleGo = null;

            IEnumerator Prepare(Camera cam)
            {
                for (int i = 0; i < 6; i++) yield return null;

                if (!DevModeController.TryJumpToArea("a1"))
                    throw new CaptureAbortException("DevModeController.TryJumpToArea(\"a1\") found no map/player to jump");

                var hud = FindFirstObjectByType<HudController>();
                if (hud != null) hud.gameObject.SetActive(false);

                float until = Time.time + 2f;
                while (Time.time < until) yield return null;

                var maxGo = GameObject.FindGameObjectWithTag("Player");
                if (maxGo == null) throw new CaptureAbortException("no Player-tagged Max in the scene after the area jump");
                Vector3 focus = maxGo.transform.position + maxGo.transform.forward * 10f;

                // AC2's own timing half, proven first on a throwaway cradle -- no camera work needed,
                // just the production Tick loop driven in small steps so the exact second a robot
                // completes and steps onto the out-pad is captured.
                var timingGo = GameObject.CreatePrimitive(PrimitiveType.Cube);
                timingGo.name = "MV1338TimingAssemblyCradle";
                timingGo.transform.position = focus;
                timingGo.transform.localScale = new Vector3(3f, 3f, 3f);
                var timingCradle = timingGo.AddComponent<AssemblyCradle>();
                var timingSpawner = timingGo.GetComponent<EnemySpawner>();
                timingSpawner.ConfigureAreaComposition(new WorldComposition { rusher = 1 });
                timingCradle.SetMaxInArea(true);

                const float step = 0.05f;
                float elapsed = 0f;
                int lastLive = timingSpawner.LiveCount;
                while (elapsed < 4.5f)
                {
                    timingCradle.Tick(step);
                    elapsed += step;
                    if (timingSpawner.LiveCount > lastLive)
                    {
                        robotLeaveSeconds = elapsed;
                        robotLeftWithinWindow = true;
                        break;
                    }
                    lastLive = timingSpawner.LiveCount;
                }
                Destroy(timingGo);

                // The real shot: a fresh cradle, posed mid-build (Plates stage, 3.0 <= t < 4.0) — the
                // same stage BuildMv1227AssemblyCradle's own "cradle caught mid-build" shot uses.
                cradleGo = GameObject.CreatePrimitive(PrimitiveType.Cube);
                cradleGo.name = "MV1338CaptureAssemblyCradle";
                cradleGo.transform.position = focus;
                cradleGo.transform.localScale = new Vector3(3f, 3f, 3f);
                var cradle = cradleGo.AddComponent<AssemblyCradle>();
                var spawner = cradleGo.GetComponent<EnemySpawner>();
                spawner.ConfigureAreaComposition(new WorldComposition { rusher = 1 });
                cradle.SetMaxInArea(true);
                cradle.Tick(3.2f);

                // DisableBrain stays false (AC2's own "at the play camera") -- Cinemachine keeps
                // following Max untouched, same as BuildMv1336ShipGlowCapCheck, rather than fighting it
                // with a scripted transform a live brain would just overwrite again next frame.
                for (int i = 0; i < 3; i++) yield return null;

                CaptureDirector.WarmUpRender(cam);
                for (int i = 0; i < 3; i++) yield return null;
            }

            void Measure(Texture2D tex)
            {
                int w = tex.width, h = tex.height;
                Color32[] px = tex.GetPixels32();

                // A scene-wide "find the reddest window" search landed on Max's own hit-flash tint, not
                // the cradle, when another enemy damaged him mid-capture -- a false positive no blind
                // pixel search can rule out. The cradle's own post/rail renderers (exactly the ones
                // MV1338CradleMatchesDesignTests reads) are known transforms, so this projects each one
                // straight to screen space via the SAME camera the shot was taken through, and samples
                // only those patches.
                var hues = new List<float>();
                if (cradleGo != null && Camera.main != null)
                {
                    Camera shotCam = Camera.main;
                    foreach (Renderer r in cradleGo.GetComponentsInChildren<Renderer>(includeInactive: false))
                    {
                        if (r.name != "CornerPost" && r.name != "TopRailFront" && r.name != "TopRailBack") continue;

                        Vector3 vp = shotCam.WorldToViewportPoint(r.bounds.center);
                        if (vp.z <= 0f || vp.x < 0f || vp.x > 1f || vp.y < 0f || vp.y > 1f) continue;

                        int cx = Mathf.Clamp(Mathf.RoundToInt(vp.x * w), 0, w - 1);
                        int cy = Mathf.Clamp(Mathf.RoundToInt(vp.y * h), 0, h - 1);
                        const int half = 6;
                        for (int dy = -half; dy <= half; dy++)
                        {
                            int y = cy + dy;
                            if (y < 0 || y >= h) continue;
                            for (int dx = -half; dx <= half; dx++)
                            {
                                int x = cx + dx;
                                if (x < 0 || x >= w) continue;
                                Color32 c32 = px[y * w + x];
                                var c = new Color(c32.r / 255f, c32.g / 255f, c32.b / 255f);
                                Color.RGBToHSV(c, out float hue, out float sat, out float val);
                                if (sat < 0.1f || val < 0.05f) continue; // no stable hue
                                hues.Add(hue * 360f);
                            }
                        }
                    }
                }

                sampledPixels = hues.Count;
                if (hues.Count == 0) { medianHueDeg = -1f; return; }
                hues.Sort();
                medianHueDeg = hues[hues.Count / 2];
                hueInRedBand = medianHueDeg <= 20f || medianHueDeg >= 340f;
            }

            return new CapturePreset
            {
                Key = "mv1338cradlehue",
                LogTag = "[MV1338Capture]",
                Flag = "-mv1338shot",
                ArmFile = "Temp/mv1338.arm",
                HeadlessMarker = "Temp/mv1338.headless",
                DoneFileName = "_mv1338_done.txt",
                Width = 1920,
                Height = 1080,
                QualityLevelName = "Mobile",
                DisableBrain = false,   // the ticket's own "at the play camera"
                OutputDirs = new[] { outDir },
                TimeoutSeconds = 90,
                BeforeSceneLoad = () =>
                {
                    SaveSlotData data = SaveSystem.Load(0);
                    data.WorldIndex = WorldCatalog.IndexOf(WorldIds.Mothership);
                    SaveSystem.Save(0, data);
                    SaveSystem.ActiveSlot = 0;
                },
                Prepare = Prepare,
                Shots = new List<CaptureShot> { new CaptureShot("MV-1338-cradle-hue", NoSetup, measure: Measure) },
                Cleanup = () => { if (cradleGo != null) Destroy(cradleGo); },
                ExtraReport = () =>
                    $"frame median hue={medianHueDeg:F1} deg over {sampledPixels} sampled px (AC2 band: 0-20 or 340-360)\n" +
                    $"hue in red band: {hueInRedBand}\n" +
                    (robotLeftWithinWindow
                        ? $"robot completed and left onto the out-pad at t={robotLeaveSeconds:F2}s (AC2 ceiling: <=4.5s)\n"
                        : "no robot completed within the 4.5s window\n"),
            };
        }

        // ---- MV1251ReefStructureKitCheck (MV-1251 AC2) ----------------------------------------

        /// <summary>MV-1251's own one-shot capture: the real Reef world, the production camera and
        /// look, from the standalone player — same real-world "load the world, frame one zone through
        /// FixedAngleCameraRig" technique as <see cref="BuildMv1250ReefLookCheck"/>. Frames World 3's
        /// area 4 ("Upper Cable Run", <c>reef_config.json</c> <c>"id": "a4"</c>, <c>"index": 4</c> →
        /// zone id <c>"area4"</c>) — the only Reef area carrying a manifold, a console, a pillar AND
        /// wall-mounted planters together; no single World 3 area combines all five structure-kit piece
        /// types the ticket names (confirmed by grepping every area's own dressing/wallDressing entries
        /// in <c>reef_config.json</c> — area4 is the closest at four of five, missing only a drum).
        /// No measurement: this AC is a single human-eye comparison against the design frame, not a
        /// numeric target.</summary>
        private static CapturePreset BuildMv1251ReefStructureKitCheck()
        {
            const string outDir = @"C:\Dev\MaxVsTheWorlds-Images\_screens";

            Vector3? ZoneCenter(string zoneId)
            {
                var path = FindFirstObjectByType<BackyardPath>();
                if (path == null || path.Map == null || path.Map.zones == null) return null;
                foreach (MapZone z in path.Map.zones)
                    if (z != null && z.id == zoneId) return z.Center;
                return null;
            }

            IEnumerator FrameZone(Camera cam, string zoneId)
            {
                Vector3? center = ZoneCenter(zoneId);
                if (center == null) throw new CaptureAbortException($"Reef map carries no zone '{zoneId}'");

                var batchRoot = FindFirstObjectByType<MapStaticBatchRoot>();
                if (batchRoot == null) throw new CaptureAbortException("Reef built no MapStaticBatchRoot");
                batchRoot.ApplyAreaGate(zoneId);   // enable that zone's own combined mesh for the shot

                var hud = FindFirstObjectByType<HudController>();
                if (hud != null) hud.gameObject.SetActive(false);

                var rig = FindFirstObjectByType<FixedAngleCameraRig>();
                float pitch = rig != null ? rig.Pitch : 60f;
                float distance = rig != null ? rig.Distance : 20f;

                Vector3 focus = center.Value + Vector3.up * 1f;
                var rot = Quaternion.Euler(pitch, 0f, 0f);
                cam.transform.SetPositionAndRotation(focus - rot * Vector3.forward * distance, rot);
                for (int i = 0; i < 3; i++) yield return null;   // let the gate + renderer swap settle
            }

            IEnumerator Prepare(Camera cam)
            {
                for (int i = 0; i < 6; i++) yield return null;   // let BackyardPath.Awake + MapStaticBatchRoot.Start finish
                yield return FrameZone(cam, "area4");
            }

            return new CapturePreset
            {
                Key = "mv1251reefstructurekit",
                LogTag = "[MV1251Capture]",
                Flag = "-mv1251shot",
                ArmFile = "Temp/mv1251.arm",
                HeadlessMarker = "Temp/mv1251.headless",
                DoneFileName = "_mv1251_done.txt",
                Width = 1600,
                Height = 1000,
                QualityLevelName = "Mobile",
                OutputDirs = new[] { outDir },
                TimeoutSeconds = 90,
                BeforeSceneLoad = () =>
                {
                    SaveSlotData data = SaveSystem.Load(0);
                    data.WorldIndex = WorldCatalog.IndexOf(WorldIds.Reef);
                    SaveSystem.Save(0, data);
                    SaveSystem.ActiveSlot = 0;
                },
                Prepare = Prepare,
                Shots = new List<CaptureShot> { new CaptureShot("MV-1251-a4", NoSetup) },
            };
        }

        // ---- MV1255ReefWallDetailCheck (MV-1255 AC2) ------------------------------------------

        /// <summary>The ticket's own one-shot capture check: zone a1 (runtime zone id "area1" —
        /// <see cref="MapData.AreaIndexOf"/>'s own convention, same "a3"/"a4" -&gt; "area3"/"area4"
        /// rewrite <see cref="BuildMv1250ReefLookCheck"/>/<see cref="BuildMv1251ReefStructureKitCheck"/>
        /// already document) through the production <see cref="FixedAngleCameraRig"/>, after
        /// <see cref="ReefKit.DressHull"/>'s own upgraded wall dressing has run.
        ///
        /// MV-1263 AC3 ("report the numbers from EACH capture") adds the same median-luminance/dominant-
        /// hue/saturation <see cref="CaptureShot.Measure"/> <see cref="BuildMv1250ReefLookCheck"/> already
        /// uses for a3 — this preset is also this ticket's own required a1 capture, so it needs the same
        /// numeric report, not just the PNG a side-by-side compare would settle for.</summary>
        private static CapturePreset BuildMv1255ReefWallDetailCheck()
        {
            const string outDir = @"C:\Dev\MaxVsTheWorlds-Images\_screens";

            float medianLuminance = -1f;
            float dominantHueDegrees = -1f;
            float dominantSaturation = -1f;

            void Measure(Texture2D tex)
            {
                // Same formula/step as BuildMv1250ReefLookCheck's own Measure — see its own comment for
                // why: sampled every 4th pixel, HSV-bucketed for "most common colour".
                var lumas = new List<float>((tex.width / 4 + 1) * (tex.height / 4 + 1));
                var buckets = new Dictionary<(int h, int s, int v), int>();
                const int hueBuckets = 36;
                const int satValBuckets = 10;

                for (int y = 0; y < tex.height; y += 4)
                {
                    for (int x = 0; x < tex.width; x += 4)
                    {
                        Color c = tex.GetPixel(x, y);
                        lumas.Add((0.2126f * c.r + 0.7152f * c.g + 0.0722f * c.b) * 255f);

                        Color.RGBToHSV(c, out float h, out float s, out float v);
                        var key = (Mathf.Clamp(Mathf.FloorToInt(h * hueBuckets), 0, hueBuckets - 1),
                                   Mathf.Clamp(Mathf.FloorToInt(s * satValBuckets), 0, satValBuckets - 1),
                                   Mathf.Clamp(Mathf.FloorToInt(v * satValBuckets), 0, satValBuckets - 1));
                        buckets.TryGetValue(key, out int count);
                        buckets[key] = count + 1;
                    }
                }

                lumas.Sort();
                medianLuminance = lumas.Count == 0 ? 0f : lumas[lumas.Count / 2];

                (int h, int s, int v) bestKey = (0, 0, 0);
                int bestCount = -1;
                foreach (var kv in buckets)
                    if (kv.Value > bestCount) { bestCount = kv.Value; bestKey = kv.Key; }

                dominantHueDegrees = (bestKey.h + 0.5f) * (360f / hueBuckets);
                dominantSaturation = (bestKey.s + 0.5f) / satValBuckets;
            }

            Vector3? ZoneCenter(string zoneId)
            {
                var path = FindFirstObjectByType<BackyardPath>();
                if (path == null || path.Map == null || path.Map.zones == null) return null;
                foreach (MapZone z in path.Map.zones)
                    if (z != null && z.id == zoneId) return z.Center;
                return null;
            }

            IEnumerator FrameZone(Camera cam, string zoneId)
            {
                Vector3? center = ZoneCenter(zoneId);
                if (center == null) throw new CaptureAbortException($"Reef map carries no zone '{zoneId}'");

                var batchRoot = FindFirstObjectByType<MapStaticBatchRoot>();
                if (batchRoot == null) throw new CaptureAbortException("Reef built no MapStaticBatchRoot");
                batchRoot.ApplyAreaGate(zoneId);   // enable that zone's own combined mesh for the shot

                var hud = FindFirstObjectByType<HudController>();
                if (hud != null) hud.gameObject.SetActive(false);

                var rig = FindFirstObjectByType<FixedAngleCameraRig>();
                float pitch = rig != null ? rig.Pitch : 60f;
                float distance = rig != null ? rig.Distance : 20f;

                Vector3 focus = center.Value + Vector3.up * 1f;
                var rot = Quaternion.Euler(pitch, 0f, 0f);
                cam.transform.SetPositionAndRotation(focus - rot * Vector3.forward * distance, rot);
                for (int i = 0; i < 3; i++) yield return null;   // let the gate + renderer swap settle
            }

            IEnumerator Prepare(Camera cam)
            {
                for (int i = 0; i < 6; i++) yield return null;   // let BackyardPath.Awake + MapStaticBatchRoot.Start finish
                yield return FrameZone(cam, "area1");
            }

            return new CapturePreset
            {
                Key = "mv1255reefwalldetail",
                LogTag = "[MV1255Capture]",
                Flag = "-mv1255shot",
                ArmFile = "Temp/mv1255.arm",
                HeadlessMarker = "Temp/mv1255.headless",
                DoneFileName = "_mv1255_done.txt",
                Width = 1600,
                Height = 1000,
                QualityLevelName = "Mobile",
                OutputDirs = new[] { outDir },
                TimeoutSeconds = 90,
                BeforeSceneLoad = () =>
                {
                    SaveSlotData data = SaveSystem.Load(0);
                    data.WorldIndex = WorldCatalog.IndexOf(WorldIds.Reef);
                    SaveSystem.Save(0, data);
                    SaveSystem.ActiveSlot = 0;
                },
                Prepare = Prepare,
                Shots = new List<CaptureShot> { new CaptureShot("MV-1255-a1", NoSetup, measure: Measure) },
                ExtraReport = () =>
                    $"median luminance={medianLuminance:F1}/255 dominant hue={dominantHueDegrees:F0}deg " +
                    $"dominant saturation={dominantSaturation:F2} " +
                    $"(target: median 25-45, hue 190-225)\n",
            };
        }

        // ---- Mv1256ReefFloorDetailCheck (MV-1256 AC2) -----------------------------------------

        /// <summary>The ticket's own one-shot capture check: zone "a2" ("Flooded Companionway", the
        /// ticket's own pick, since it carries both a flooded-deck rect and dry floor in one room),
        /// framed through the production <see cref="FixedAngleCameraRig"/> under the production
        /// <see cref="BackyardLook.Reef"/>, launched directly against the standalone .exe — same
        /// technique as <see cref="BuildMv1250ReefLookCheck"/>/<see cref="BuildMv1255ReefWallDetailCheck"/>.
        /// No <c>Measure</c>: the ticket's own AC2 is "compare it once and list the differences", not a
        /// numeric gate, so nothing here needs to be machine-measured the way AC3's luminance/hue checks
        /// are elsewhere in this file.</summary>
        private static CapturePreset BuildMv1256ReefFloorDetailCheck()
        {
            const string outDir = @"C:\Dev\MaxVsTheWorlds-Images\_screens";

            Vector3? ZoneCenter(string zoneId)
            {
                var path = FindFirstObjectByType<BackyardPath>();
                if (path == null || path.Map == null || path.Map.zones == null) return null;
                foreach (MapZone z in path.Map.zones)
                    if (z != null && z.id == zoneId) return z.Center;
                return null;
            }

            IEnumerator FrameZone(Camera cam, string zoneId)
            {
                Vector3? center = ZoneCenter(zoneId);
                if (center == null) throw new CaptureAbortException($"Reef map carries no zone '{zoneId}'");

                var batchRoot = FindFirstObjectByType<MapStaticBatchRoot>();
                if (batchRoot == null) throw new CaptureAbortException("Reef built no MapStaticBatchRoot");
                batchRoot.ApplyAreaGate(zoneId);   // enable that zone's own combined mesh for the shot

                var hud = FindFirstObjectByType<HudController>();
                if (hud != null) hud.gameObject.SetActive(false);

                var rig = FindFirstObjectByType<FixedAngleCameraRig>();
                float pitch = rig != null ? rig.Pitch : 60f;
                float distance = rig != null ? rig.Distance : 20f;

                Vector3 focus = center.Value + Vector3.up * 1f;
                var rot = Quaternion.Euler(pitch, 0f, 0f);
                cam.transform.SetPositionAndRotation(focus - rot * Vector3.forward * distance, rot);
                for (int i = 0; i < 3; i++) yield return null;   // let the gate + renderer swap settle
            }

            IEnumerator Prepare(Camera cam)
            {
                for (int i = 0; i < 6; i++) yield return null;   // let BackyardPath.Awake + MapStaticBatchRoot.Start finish
                yield return FrameZone(cam, "area2");
            }

            return new CapturePreset
            {
                Key = "mv1256reeffloordetail",
                LogTag = "[MV1256Capture]",
                Flag = "-mv1256shot",
                ArmFile = "Temp/mv1256.arm",
                HeadlessMarker = "Temp/mv1256.headless",
                DoneFileName = "_mv1256_done.txt",
                Width = 1600,
                Height = 1000,
                QualityLevelName = "Mobile",
                OutputDirs = new[] { outDir },
                TimeoutSeconds = 90,
                BeforeSceneLoad = () =>
                {
                    SaveSlotData data = SaveSystem.Load(0);
                    data.WorldIndex = WorldCatalog.IndexOf(WorldIds.Reef);
                    SaveSystem.Save(0, data);
                    SaveSystem.ActiveSlot = 0;
                },
                Prepare = Prepare,
                Shots = new List<CaptureShot> { new CaptureShot("MV-1256-a2", NoSetup) },
            };
        }

        // ---- MV1257ReefAmbientCheck (MV-1257 AC2) ----------------------------------------------

        /// <summary>MV-1257 AC2: "ONE real-world capture (same technique as MV-1250's) of zone a2,
        /// which has a window wall." Same real-world "load the world, frame it through the production
        /// <see cref="FixedAngleCameraRig"/>" technique as <see cref="BuildMv1250ReefLookCheck"/> and
        /// <see cref="BuildMv1256ReefFloorDetailCheck"/> — but unlike those, the ticket names zone a2
        /// specifically BECAUSE of its window wall, so the focus point here is the nearest
        /// <c>ObservationWindow</c> actually inside area2's bounds, not the zone's bare centroid: a
        /// centroid-framed shot of this room (28x28, window set back on its S/W walls per
        /// <c>reef_config.json</c>) left the window itself outside the frame, which defeats what AC2
        /// asks for — comparing the window/ocean-backdrop dressing against the design reference. A
        /// single still frame still can't show motion (the ticket says so itself: "Motion can't be
        /// judged from one frame; Lee judges it on staging"), so this shot exists to let a comment
        /// compare the static dressing once, not to gate anything numeric.</summary>
        private static CapturePreset BuildMv1257ReefAmbientCheck()
        {
            const string outDir = @"C:\Dev\MaxVsTheWorlds-Images\_screens";

            MapZone FindZone(string zoneId)
            {
                var path = FindFirstObjectByType<BackyardPath>();
                if (path == null || path.Map == null || path.Map.zones == null) return null;
                foreach (MapZone z in path.Map.zones)
                    if (z != null && z.id == zoneId) return z;
                return null;
            }

            IEnumerator FrameZone(Camera cam, string zoneId)
            {
                MapZone zone = FindZone(zoneId);
                if (zone == null) throw new CaptureAbortException($"Reef map carries no zone '{zoneId}'");

                var batchRoot = FindFirstObjectByType<MapStaticBatchRoot>();
                if (batchRoot == null) throw new CaptureAbortException("Reef built no MapStaticBatchRoot");
                batchRoot.ApplyAreaGate(zoneId);   // enable that zone's own combined mesh for the shot

                var hud = FindFirstObjectByType<HudController>();
                if (hud != null) hud.gameObject.SetActive(false);

                // Prefer the window actually inside this zone over the zone's own centroid — see the
                // method doc comment on why a centroid shot misses the one feature AC2 names a2 for.
                Vector3 focusPoint = zone.Center;
                var backyardPath = FindFirstObjectByType<BackyardPath>();
                if (backyardPath != null)
                {
                    float nearestDistSqr = float.MaxValue;
                    foreach (Transform t in backyardPath.transform.GetComponentsInChildren<Transform>(true))
                    {
                        if (t.name != "ObservationWindow") continue;
                        if (!zone.Contains(t.position.x, t.position.z)) continue;
                        float d = (t.position - zone.Center).sqrMagnitude;
                        if (d < nearestDistSqr) { nearestDistSqr = d; focusPoint = t.position; }
                    }
                }

                var rig = FindFirstObjectByType<FixedAngleCameraRig>();
                float pitch = rig != null ? rig.Pitch : 60f;
                float distance = rig != null ? rig.Distance : 20f;

                Vector3 focus = focusPoint + Vector3.up * 1f;
                var rot = Quaternion.Euler(pitch, 0f, 0f);
                cam.transform.SetPositionAndRotation(focus - rot * Vector3.forward * distance, rot);
                for (int i = 0; i < 3; i++) yield return null;   // let the gate + renderer swap settle
            }

            IEnumerator Prepare(Camera cam)
            {
                for (int i = 0; i < 6; i++) yield return null;   // let BackyardPath.Awake + MapStaticBatchRoot.Start finish
                yield return FrameZone(cam, "area2");
            }

            return new CapturePreset
            {
                Key = "mv1257reefambient",
                LogTag = "[MV1257Capture]",
                Flag = "-mv1257shot",
                ArmFile = "Temp/mv1257.arm",
                HeadlessMarker = "Temp/mv1257.headless",
                DoneFileName = "_mv1257_done.txt",
                Width = 1600,
                Height = 1000,
                QualityLevelName = "Mobile",
                OutputDirs = new[] { outDir },
                TimeoutSeconds = 90,
                BeforeSceneLoad = () =>
                {
                    SaveSlotData data = SaveSystem.Load(0);
                    data.WorldIndex = WorldCatalog.IndexOf(WorldIds.Reef);
                    SaveSystem.Save(0, data);
                    SaveSystem.ActiveSlot = 0;
                },
                Prepare = Prepare,
                Shots = new List<CaptureShot> { new CaptureShot("MV-1257-a2", NoSetup) },
            };
        }

        // ---- MV1258ReefSetPiecesCheck (MV-1258 AC2) --------------------------------------------

        /// <summary>MV-1258 AC2: "ONE real-world capture (same technique as MV-1250's) of zone a3.
        /// Compare it once and list the differences." Same real-world "load the world, frame one zone
        /// through the production <see cref="FixedAngleCameraRig"/>" technique as
        /// <see cref="BuildMv1250ReefLookCheck"/> — zone a3 is the reactor-bay area whose own hero set
        /// piece (<see cref="MaxWorlds.Arena.ReefSetPieces"/>'s reactor core) stands in its largest
        /// hull-fill piece's footprint, which <c>reef_config.json</c>'s own "a3 octagon" authors at
        /// the area's own centre — so the zone's bare centroid (same focus <see cref="BuildMv1250ReefLookCheck"/>
        /// already uses for this zone) already frames it. No measurement: this AC is a single human-eye
        /// comparison against the ticket's own design frame, not a numeric target.</summary>
        private static CapturePreset BuildMv1258ReefSetPiecesCheck()
        {
            const string outDir = @"C:\Dev\MaxVsTheWorlds-Images\_screens";

            Vector3? ZoneCenter(string zoneId)
            {
                var path = FindFirstObjectByType<BackyardPath>();
                if (path == null || path.Map == null || path.Map.zones == null) return null;
                foreach (MapZone z in path.Map.zones)
                    if (z != null && z.id == zoneId) return z.Center;
                return null;
            }

            IEnumerator FrameZone(Camera cam, string zoneId)
            {
                Vector3? center = ZoneCenter(zoneId);
                if (center == null) throw new CaptureAbortException($"Reef map carries no zone '{zoneId}'");

                var batchRoot = FindFirstObjectByType<MapStaticBatchRoot>();
                if (batchRoot == null) throw new CaptureAbortException("Reef built no MapStaticBatchRoot");
                batchRoot.ApplyAreaGate(zoneId);   // enable that zone's own combined mesh for the shot

                var hud = FindFirstObjectByType<HudController>();
                if (hud != null) hud.gameObject.SetActive(false);

                var rig = FindFirstObjectByType<FixedAngleCameraRig>();
                float pitch = rig != null ? rig.Pitch : 60f;
                float distance = rig != null ? rig.Distance : 20f;

                Vector3 focus = center.Value + Vector3.up * 1f;
                var rot = Quaternion.Euler(pitch, 0f, 0f);
                cam.transform.SetPositionAndRotation(focus - rot * Vector3.forward * distance, rot);
                for (int i = 0; i < 3; i++) yield return null;   // let the gate + renderer swap settle
            }

            IEnumerator Prepare(Camera cam)
            {
                for (int i = 0; i < 6; i++) yield return null;   // let BackyardPath.Awake + MapStaticBatchRoot.Start finish
                yield return FrameZone(cam, "area3");
            }

            return new CapturePreset
            {
                Key = "mv1258reefsetpieces",
                LogTag = "[MV1258Capture]",
                Flag = "-mv1258shot",
                ArmFile = "Temp/mv1258.arm",
                HeadlessMarker = "Temp/mv1258.headless",
                DoneFileName = "_mv1258_done.txt",
                Width = 1600,
                Height = 1000,
                QualityLevelName = "Mobile",
                OutputDirs = new[] { outDir },
                TimeoutSeconds = 90,
                BeforeSceneLoad = () =>
                {
                    SaveSlotData data = SaveSystem.Load(0);
                    data.WorldIndex = WorldCatalog.IndexOf(WorldIds.Reef);
                    SaveSystem.Save(0, data);
                    SaveSystem.ActiveSlot = 0;
                },
                Prepare = Prepare,
                Shots = new List<CaptureShot> { new CaptureShot("MV-1258-a3", NoSetup) },
            };
        }

        // ---- MV1260ShipWallDressingCheck (MV-1260 AC3) -----------------------------------------

        /// <summary>MV-1260 AC3: "one capture of area 8 near its north wall from the MV-1249 preset."
        /// Same real-world "load the world, frame one zone through the production
        /// <see cref="FixedAngleCameraRig"/>" technique the Reef's own capture checks already use
        /// (<see cref="BuildMv1255ReefWallDetailCheck"/> is the closest precedent — wall-dressing art,
        /// one still frame, no numeric measurement), applied under the Mothership's own production look
        /// (<see cref="MothershipDecks.LookFor"/>, same resolve <see cref="BuildMv1249MothershipLookCheck"/>
        /// already uses) rather than Reef's. The focus point is biased toward area 8's own north edge
        /// (<see cref="MapZone.Footprint"/>'s <c>yMax</c>, a few metres in) rather than its bare centroid
        /// — AC3 asks for "near its north wall" specifically, since that is where this ticket's own
        /// robot rack sits, and area 8 (56 x 34 m) is too large for a centroid shot to also frame its own
        /// edge.</summary>
        private static CapturePreset BuildMv1260ShipWallDressingCheck()
        {
            const string outDir = @"C:\Dev\MaxVsTheWorlds-Images\_screens";

            MapZone FindZone(string zoneId)
            {
                var path = FindFirstObjectByType<BackyardPath>();
                if (path == null || path.Map == null || path.Map.zones == null) return null;
                foreach (MapZone z in path.Map.zones)
                    if (z != null && z.id == zoneId) return z;
                return null;
            }

            IEnumerator FrameNorthWall(Camera cam, int areaIndex, string zoneId)
            {
                MapZone zone = FindZone(zoneId);
                if (zone == null) throw new CaptureAbortException($"Mothership map carries no zone '{zoneId}'");

                var batchRoot = FindFirstObjectByType<MapStaticBatchRoot>();
                if (batchRoot == null) throw new CaptureAbortException("Mothership built no MapStaticBatchRoot");
                batchRoot.ApplyAreaGate(zoneId);   // enable that zone's own combined mesh for the shot

                var lighting = FindFirstObjectByType<BackyardLighting>();
                if (lighting == null) throw new CaptureAbortException("Mothership built no BackyardLighting");
                lighting.Apply(MothershipDecks.LookFor(areaIndex));   // the production look this area's deck resolves to

                var hud = FindFirstObjectByType<HudController>();
                if (hud != null) hud.gameObject.SetActive(false);

                Rect fp = zone.Footprint;
                Vector3 focusPoint = new Vector3(fp.center.x, 0f, fp.yMax - 5f);

                var rig = FindFirstObjectByType<FixedAngleCameraRig>();
                float pitch = rig != null ? rig.Pitch : 60f;
                float distance = rig != null ? rig.Distance : 20f;

                Vector3 focus = focusPoint + Vector3.up * 1f;
                var rot = Quaternion.Euler(pitch, 0f, 0f);
                cam.transform.SetPositionAndRotation(focus - rot * Vector3.forward * distance, rot);
                for (int i = 0; i < 3; i++) yield return null;   // let the gate + relighting + renderer swap settle
            }

            IEnumerator Prepare(Camera cam)
            {
                for (int i = 0; i < 6; i++) yield return null;   // let BackyardPath.Awake + MapStaticBatchRoot.Start finish
                yield return FrameNorthWall(cam, 8, "area8");
            }

            return new CapturePreset
            {
                Key = "mv1260shipwalldressing",
                LogTag = "[MV1260Capture]",
                Flag = "-mv1260shot",
                ArmFile = "Temp/mv1260.arm",
                HeadlessMarker = "Temp/mv1260.headless",
                DoneFileName = "_mv1260_done.txt",
                Width = 1600,
                Height = 1000,
                OutputDirs = new[] { outDir },
                TimeoutSeconds = 90,
                BeforeSceneLoad = () =>
                {
                    SaveSlotData data = SaveSystem.Load(0);
                    data.WorldIndex = WorldCatalog.IndexOf(WorldIds.Mothership);
                    SaveSystem.Save(0, data);
                    SaveSystem.ActiveSlot = 0;
                },
                Prepare = Prepare,
                Shots = new List<CaptureShot> { new CaptureShot("MV-1260-a8", NoSetup) },
            };
        }

        // ---- MV913MissileLauncherCheck (MV-913 AC4) -------------------------------------------

        /// <summary>The ticket's own one-shot capture check: a shed body with four
        /// <see cref="ShedFittingKind.Missile"/> fittings mounted on its roof corners — the exact
        /// <c>MapRuntime.BuildShedFittings</c> corner layout, reproduced directly here rather than
        /// loading a whole <c>WorldConfig</c> through <c>WorldMapLoader</c> for one throwaway shed, the
        /// same "build the one prop this shot needs, standalone" idiom <see cref="BuildMv693Replicator"/>
        /// already uses for a Replicator. <c>ShedFitting.Bind</c> is called with a null <c>MowerHutch</c>
        /// (same as <c>MV547ShedFittingTests</c>'s own EditMode fixture) — this is a cosmetic capture,
        /// not a combat scenario, so the fitting needs no living shed to poll.</summary>
        private static CapturePreset BuildMv913MissileLauncherCheck()
        {
            const float pitch = 60f;
            const float distance = 8.5f;   // MV-913 iteration 1: 6m clipped the far two corner fittings out of frame
            const float fittingSize = 0.5f;
            const float fittingInset = 0.85f;
            const string outDir = @"C:\Dev\MaxVsTheWorlds-Images";

            GameObject shedGo = null;
            var fittings = new List<GameObject>();

            IEnumerator Setup(Camera cam)
            {
                for (int i = 0; i < 4; i++) yield return null;   // let the self-installing systems dress the world first

                Vector3 focus = CaptureDirector.OpenZoneCenter() ?? Vector3.zero;
                Vector3 shedSize = new Vector3(3f, 2.4f, 3f);

                shedGo = GameObject.CreatePrimitive(PrimitiveType.Cube);
                shedGo.name = "MV913CaptureShed";
                shedGo.transform.position = focus + Vector3.up * (shedSize.y * 0.5f);
                shedGo.transform.localScale = shedSize;

                Vector2[] cornerSigns = { new Vector2(-1f, -1f), new Vector2(1f, -1f), new Vector2(1f, 1f), new Vector2(-1f, 1f) };
                float halfW = shedSize.x * 0.5f * fittingInset;
                float halfD = shedSize.z * 0.5f * fittingInset;
                float roofY = shedGo.transform.position.y + shedSize.y * 0.5f + fittingSize * 0.5f;

                for (int i = 0; i < cornerSigns.Length; i++)
                {
                    var go = new GameObject($"MV913CaptureFitting{i + 1}");
                    go.transform.position = new Vector3(shedGo.transform.position.x + cornerSigns[i].x * halfW,
                        roofY, shedGo.transform.position.z + cornerSigns[i].y * halfD);
                    go.transform.SetParent(shedGo.transform, worldPositionStays: true);

                    var fitting = go.AddComponent<ShedFitting>();
                    fitting.Bind(null, ShedFittingKind.Missile);
                    fittings.Add(go);
                }

                for (int i = 0; i < 3; i++) yield return null;   // let the rigs settle and start facing Max

                var rot = Quaternion.Euler(pitch, 0f, 0f);
                Vector3 camFocus = shedGo.transform.position;
                cam.transform.SetPositionAndRotation(camFocus - rot * Vector3.forward * distance, rot);

                yield return null;
            }

            return new CapturePreset
            {
                Key = "mv913missilelauncher",
                LogTag = "[MV913Capture]",
                Flag = "-mv913shot",
                ArmFile = "Temp/mv913.arm",
                HeadlessMarker = "Temp/mv913.headless",
                DoneFileName = "_mv913_done.txt",
                Width = 1600,
                Height = 1000,
                OutputDirs = new[] { outDir },
                TimeoutSeconds = 90,
                Shots = new List<CaptureShot> { new CaptureShot("MV-913", Setup) },
                Cleanup = () =>
                {
                    foreach (var go in fittings) if (go != null) Destroy(go);
                    if (shedGo != null) Destroy(shedGo);
                },
            };
        }

        // ---- Mv965Corridor (MV-965 AC3) --------------------------------------------------------

        /// <summary>Frames the World 1 -> World 2 join corridor's own three segments (the garden, the
        /// kerb + grate, and the culvert) at d = 4, 11 and 22 m from the door — MV-965's own dressing
        /// pass, shot on the real corridor MV-964 built rather than a mock-up. Drives
        /// <see cref="WorldJoinSequence.OpenExitDoor"/> directly (the same call
        /// <see cref="MaxWorlds.VFX.WorldFinaleGate"/> makes once World 1's boss dies) since this is a
        /// design-fidelity check, not a playthrough — the boss fight itself is out of scope for three
        /// still frames. The three shots are composited into one file (MV-965's own AC3) in
        /// <c>Cleanup</c>, after the director has already written each one individually.</summary>
        private static CapturePreset BuildMv965Corridor()
        {
            const string outDir = @"C:\Dev\MaxVsTheWorlds-Images\_screens";
            float[] shotD = { 4f, 11f, 22f };

            Vector2 doorMouth = default;
            Wall wall = Wall.N;

            Vector3 OutwardDir(Wall w) => w switch
            {
                Wall.N => Vector3.forward,
                Wall.S => Vector3.back,
                Wall.E => Vector3.right,
                Wall.W => Vector3.left,
                _ => Vector3.forward,
            };

            IEnumerator Prepare(Camera cam)
            {
                for (int i = 0; i < 6; i++) yield return null;   // let BackyardPath.Awake + WorldMaterials finish

                var path = FindFirstObjectByType<BackyardPath>();
                if (path == null || path.Cfg == null || path.Map == null)
                    throw new CaptureAbortException("World 1 built no BackyardPath to open the corridor from");

                WorldTransitionEntry entry = WorldTransitions.For(0);
                if (entry == null) throw new CaptureAbortException("World 1 has no WorldTransitions entry into World 2");

                WorldJoinSequence.OpenExitDoor(path.Cfg, path.Map, entry, fromWorldIndex: 0, path.ExitGate);
                for (int i = 0; i < 4; i++) yield return null;

                if (FindFirstObjectByType<WorldJoinSequence>() == null)
                    throw new CaptureAbortException("WorldJoinSequence failed to build the exit corridor");

                doorMouth = entry.ExitDoorMouth(path.Cfg);
                wall = entry.ExitWall;
            }

            IEnumerator FrameAt(Camera cam, float d)
            {
                var rig = FindFirstObjectByType<FixedAngleCameraRig>();
                float pitch = rig != null ? rig.Pitch : 60f;
                float distance = rig != null ? rig.Distance : 20f;

                Vector3 pos = new Vector3(doorMouth.x, 1f, doorMouth.y) + OutwardDir(wall) * d;
                var rot = Quaternion.Euler(pitch, 0f, 0f);
                cam.transform.SetPositionAndRotation(pos - rot * Vector3.forward * distance, rot);
                for (int i = 0; i < 2; i++) yield return null;
            }

            Texture2D LoadPng(string path)
            {
                var tex = new Texture2D(2, 2, TextureFormat.RGB24, false);
                tex.LoadImage(File.ReadAllBytes(path));
                return tex;
            }

            void Composite()
            {
                try
                {
                    string p0 = Path.Combine(outDir, "MV-965-corridor-d4.png");
                    string p1 = Path.Combine(outDir, "MV-965-corridor-d11.png");
                    string p2 = Path.Combine(outDir, "MV-965-corridor-d22.png");
                    if (!File.Exists(p0) || !File.Exists(p1) || !File.Exists(p2)) return;

                    Texture2D t0 = LoadPng(p0), t1 = LoadPng(p1), t2 = LoadPng(p2);
                    int w = t0.width, h = t0.height;
                    var combined = new Texture2D(w * 3, h, TextureFormat.RGB24, false);
                    combined.SetPixels(0, 0, w, h, t0.GetPixels());
                    combined.SetPixels(w, 0, w, h, t1.GetPixels());
                    combined.SetPixels(w * 2, 0, w, h, t2.GetPixels());
                    combined.Apply();
                    File.WriteAllBytes(Path.Combine(outDir, "MV-965-corridor.png"), combined.EncodeToPNG());
                    DestroyImmediate(t0); DestroyImmediate(t1); DestroyImmediate(t2); DestroyImmediate(combined);
                }
                catch (Exception e) { Debug.LogWarning("[MV965Capture] composite failed: " + e.Message); }
            }

            return new CapturePreset
            {
                Key = "mv965corridor",
                LogTag = "[MV965Capture]",
                Flag = "-mv965shot",
                ArmFile = "Temp/mv965.arm",
                HeadlessMarker = "Temp/mv965.headless",
                DoneFileName = "_mv965_done.txt",
                Width = 1200,
                Height = 800,
                OutputDirs = new[] { outDir },
                TimeoutSeconds = 90,
                BeforeSceneLoad = () =>
                {
                    SaveSlotData data = SaveSystem.Load(0);
                    data.WorldIndex = 0;
                    SaveSystem.Save(0, data);
                    SaveSystem.ActiveSlot = 0;
                },
                Prepare = Prepare,
                Shots = new List<CaptureShot>
                {
                    new CaptureShot("MV-965-corridor-d4", cam => FrameAt(cam, shotD[0])),
                    new CaptureShot("MV-965-corridor-d11", cam => FrameAt(cam, shotD[1])),
                    new CaptureShot("MV-965-corridor-d22", cam => FrameAt(cam, shotD[2])),
                },
                Cleanup = Composite,
            };
        }

        // ---- Mv1693Transition (MV-1693 AC1) -----------------------------------------------------

        /// <summary>MV-1693 AC1: ONE shot each, from the production camera, of the World 1 -> World 2
        /// transition -- <c>MV-1693-mid.png</c> from the corridor midpoint (World 1 boots, the real
        /// <see cref="WorldJoinSequence.OpenExitDoor"/> builds the corridor) and <c>MV-1693-arrival.png</c>
        /// from just inside World 2's arrival room (World 2 boots, the real
        /// <see cref="WorldJoinSequence.TryPlayArrival"/> builds the shell). Run via
        /// <c>cc-mv1693-capture.bat</c>.</summary>
        private static CapturePreset BuildMv1693Transition(bool arrival)
        {
            const string outDir = @"C:\Dev\MaxVsTheWorlds-Images";
            string shotName = arrival ? "MV-1693-arrival" : "MV-1693-mid";
            string key = arrival ? "mv1693arrival" : "mv1693mid";
            Vector3 Out(Wall w) => w switch { Wall.N => Vector3.forward, Wall.S => Vector3.back, Wall.E => Vector3.right, _ => Vector3.left };
            Vector3 focus = default;

            IEnumerator Prepare(Camera cam)
            {
                for (int i = 0; i < 6; i++) yield return null;
                var path = FindFirstObjectByType<BackyardPath>();
                if (path == null || path.Cfg == null || path.Map == null)
                    throw new CaptureAbortException("the world built no BackyardPath");
                WorldTransitionEntry entry = WorldTransitions.For(0);
                if (entry == null) throw new CaptureAbortException("World 1 has no WorldTransitions entry into World 2");
                var player = FindFirstObjectByType<PlayerController>();
                if (player == null) throw new CaptureAbortException("no Max in the scene");
                var cc = player.GetComponent<CharacterController>();

                Vector2 mouth;
                Vector3 at;
                if (!arrival)
                {
                    WorldJoinSequence.OpenExitDoor(path.Cfg, path.Map, entry, 0, path.ExitGate);
                    for (int i = 0; i < 4; i++) yield return null;
                    if (FindFirstObjectByType<WorldJoinSequence>() == null)
                        throw new CaptureAbortException("WorldJoinSequence failed to build the exit corridor");
                    mouth = entry.ExitDoorMouth(path.Cfg);
                    // BeginCorridorWalk re-teleports Max to d=1 on first crossing: cross once, then place.
                    if (cc != null) cc.enabled = false;
                    player.transform.position = new Vector3(mouth.x, player.transform.position.y, mouth.y) + Out(entry.ExitWall) * 2f;
                    if (cc != null) cc.enabled = true;
                    for (int i = 0; i < 4; i++) yield return null;
                    at = new Vector3(mouth.x, player.transform.position.y, mouth.y) + Out(entry.ExitWall) * (entry.CorridorLength * 0.5f);
                }
                else
                {
                    WorldTransitions.PendingArrivalFrom = 0;
                    if (!WorldJoinSequence.TryPlayArrival() && FindFirstObjectByType<WorldJoinSequence>() == null)
                        throw new CaptureAbortException("WorldJoinSequence failed to build the arrival shell");
                    float until = Time.realtimeSinceStartup + 6f;   // fade-in + title card
                    while (Time.realtimeSinceStartup < until) yield return null;
                    mouth = entry.ArrivalDoorMouth(path.Cfg);
                    at = new Vector3(mouth.x, player.transform.position.y, mouth.y) - Out(entry.ArrivalWall) * 2f;
                }

                var hud = FindFirstObjectByType<HudController>();
                if (hud != null) hud.gameObject.SetActive(false);
                if (cc != null) cc.enabled = false;
                player.transform.position = at;
                if (cc != null) cc.enabled = true;
                focus = at;
                for (int i = 0; i < 4; i++) yield return null;
            }

            IEnumerator Frame(Camera cam)
            {
                var rig = FindFirstObjectByType<FixedAngleCameraRig>();
                float pitch = rig != null ? rig.Pitch : 60f;
                float distance = rig != null ? rig.Distance : 20f;
                var rot = Quaternion.Euler(pitch, 0f, 0f);
                cam.transform.SetPositionAndRotation(new Vector3(focus.x, 1f, focus.z) - rot * Vector3.forward * distance, rot);
                CaptureDirector.WarmUpRender(cam);
                for (int i = 0; i < 3; i++) yield return null;
            }

            return new CapturePreset
            {
                Key = key,
                LogTag = "[MV1693Capture]",
                Flag = "-" + key,
                ArmFile = $"Temp/{key}.arm",
                HeadlessMarker = $"Temp/{key}.headless",
                DoneFileName = $"_{key}_done.txt",
                Width = 1600,
                Height = 1000,
                OutputDirs = new[] { outDir },
                TimeoutSeconds = 120,
                BeforeSceneLoad = () =>
                {
                    SaveSlotData data = SaveSystem.Load(0);
                    data.WorldIndex = arrival ? 1 : 0;
                    SaveSystem.Save(0, data);
                    SaveSystem.ActiveSlot = 0;
                },
                Prepare = Prepare,
                Shots = new List<CaptureShot> { new CaptureShot(shotName, Frame) },
            };
        }

        // ---- Mv1126Ramp (MV-1126 AC2) -----------------------------------------------------------

        /// <summary>One shot, "Max on the ramp" (MV-1126's own AC2 -- "do not iterate on it"): same
        /// real-entry-point idiom <see cref="BuildMv965Corridor"/> already establishes for this exact
        /// corridor (<see cref="WorldJoinSequence.OpenExitDoor"/>, not a scripted play-through), just
        /// also placing the already-booted Max at d=15 (the ramp's own midpoint) before framing him.</summary>
        private static CapturePreset BuildMv1126Ramp()
        {
            const string outDir = @"C:\Dev\MaxVsTheWorlds-Images\_screens";
            const float shotD = 15f;

            Vector2 doorMouth = default;
            Wall wall = Wall.N;

            Vector3 OutwardDir(Wall w) => w switch
            {
                Wall.N => Vector3.forward,
                Wall.S => Vector3.back,
                Wall.E => Vector3.right,
                Wall.W => Vector3.left,
                _ => Vector3.forward,
            };

            IEnumerator Prepare(Camera cam)
            {
                for (int i = 0; i < 6; i++) yield return null;   // let BackyardPath.Awake + WorldMaterials finish

                var path = FindFirstObjectByType<BackyardPath>();
                if (path == null || path.Cfg == null || path.Map == null)
                    throw new CaptureAbortException("World 1 built no BackyardPath to open the corridor from");

                WorldTransitionEntry entry = WorldTransitions.For(0);
                if (entry == null) throw new CaptureAbortException("World 1 has no WorldTransitions entry into World 2");

                WorldJoinSequence.OpenExitDoor(path.Cfg, path.Map, entry, fromWorldIndex: 0, path.ExitGate);
                for (int i = 0; i < 4; i++) yield return null;

                if (FindFirstObjectByType<WorldJoinSequence>() == null)
                    throw new CaptureAbortException("WorldJoinSequence failed to build the exit corridor");

                doorMouth = entry.ExitDoorMouth(path.Cfg);
                wall = entry.ExitWall;

                var player = FindFirstObjectByType<MaxWorlds.Player.PlayerController>();
                if (player == null) throw new CaptureAbortException("no Max in the scene to place on the ramp");
                var cc = player.GetComponent<CharacterController>();

                // WorldJoinSequence's own AwaitingCrossing -> CorridorWalk transition (MV-1123
                // BeginCorridorWalk) re-teleports Max to d=1 itself the instant he's a metre past the
                // door -- so cross that threshold FIRST and let it fire once, rather than fighting it;
                // only once genuinely inside CorridorWalk does placing him further down the ramp stick.
                if (cc != null) cc.enabled = false;
                player.transform.position = new Vector3(doorMouth.x, player.transform.position.y, doorMouth.y) + OutwardDir(wall) * 2f;
                if (cc != null) cc.enabled = true;
                yield return null;   // WorldJoinSequence.Update() -> TickAwaitingCrossing -> BeginCorridorWalk

                Vector3 onRamp = new Vector3(doorMouth.x, player.transform.position.y, doorMouth.y) + OutwardDir(wall) * shotD;
                if (cc != null) cc.enabled = false;
                player.transform.position = onRamp;
                player.transform.rotation = Quaternion.LookRotation(OutwardDir(wall), Vector3.up);
                if (cc != null) cc.enabled = true;

                var rig = FindFirstObjectByType<FixedAngleCameraRig>();
                float pitch = rig != null ? rig.Pitch : 60f;
                float distance = rig != null ? rig.Distance * 0.7f : 14f;
                Vector3 focus = new Vector3(doorMouth.x, 1f, doorMouth.y) + OutwardDir(wall) * shotD;
                var rot = Quaternion.Euler(pitch, 0f, 0f);
                cam.transform.SetPositionAndRotation(focus - rot * Vector3.forward * distance, rot);
                for (int i = 0; i < 2; i++) yield return null;
            }

            IEnumerator NoSetup(Camera cam) { yield break; }

            return new CapturePreset
            {
                Key = "mv1126ramp",
                LogTag = "[MV1126Capture]",
                Flag = "-mv1126ramp",
                ArmFile = "Temp/mv1126ramp.arm",
                HeadlessMarker = "Temp/mv1126ramp.headless",
                DoneFileName = "_mv1126ramp_done.txt",
                Width = 1200,
                Height = 800,
                OutputDirs = new[] { outDir },
                TimeoutSeconds = 90,
                BeforeSceneLoad = () =>
                {
                    SaveSlotData data = SaveSystem.Load(0);
                    data.WorldIndex = 0;
                    SaveSystem.Save(0, data);
                    SaveSystem.ActiveSlot = 0;
                },
                Prepare = Prepare,
                Shots = new List<CaptureShot> { new CaptureShot("MV-1126-ramp", NoSetup) },
            };
        }

        // ---- Mv967Corridor (MV-967 AC3) --------------------------------------------------------

        /// <summary>Frames the World 2 -> World 3 join corridor's own three segments (the outfall, the
        /// breach, and the hull) at d = 5, 13 and 22 m from the door — MV-967's own dressing pass, shot
        /// on the real corridor MV-964 built. Same idiom as <see cref="BuildMv965Corridor"/>: drives
        /// <see cref="WorldJoinSequence.OpenExitDoor"/> directly rather than playing through World 2's
        /// own boss fight, and composites the three shots into one file (MV-967's own AC3) in
        /// <c>Cleanup</c>.</summary>
        private static CapturePreset BuildMv967Corridor()
        {
            const string outDir = @"C:\Dev\MaxVsTheWorlds-Images\_screens";
            float[] shotD = { 5f, 13f, 22f };

            Vector2 doorMouth = default;
            Wall wall = Wall.E;

            Vector3 OutwardDir(Wall w) => w switch
            {
                Wall.N => Vector3.forward,
                Wall.S => Vector3.back,
                Wall.E => Vector3.right,
                Wall.W => Vector3.left,
                _ => Vector3.forward,
            };

            IEnumerator Prepare(Camera cam)
            {
                for (int i = 0; i < 6; i++) yield return null;   // let BackyardPath.Awake + WorldMaterials finish

                var path = FindFirstObjectByType<BackyardPath>();
                if (path == null || path.Cfg == null || path.Map == null)
                    throw new CaptureAbortException("World 2 built no BackyardPath to open the corridor from");

                WorldTransitionEntry entry = WorldTransitions.For(WorldCatalog.IndexOf(WorldIds.Stormdrain));
                if (entry == null) throw new CaptureAbortException("World 2 has no WorldTransitions entry into World 3");

                WorldJoinSequence.OpenExitDoor(path.Cfg, path.Map, entry, fromWorldIndex: WorldCatalog.IndexOf(WorldIds.Stormdrain), path.ExitGate);
                for (int i = 0; i < 4; i++) yield return null;

                if (FindFirstObjectByType<WorldJoinSequence>() == null)
                    throw new CaptureAbortException("WorldJoinSequence failed to build the exit corridor");

                doorMouth = entry.ExitDoorMouth(path.Cfg);
                wall = entry.ExitWall;
            }

            IEnumerator FrameAt(Camera cam, float d)
            {
                var rig = FindFirstObjectByType<FixedAngleCameraRig>();
                float pitch = rig != null ? rig.Pitch : 60f;
                float distance = rig != null ? rig.Distance : 20f;

                Vector3 pos = new Vector3(doorMouth.x, 1f, doorMouth.y) + OutwardDir(wall) * d;
                var rot = Quaternion.Euler(pitch, 0f, 0f);
                cam.transform.SetPositionAndRotation(pos - rot * Vector3.forward * distance, rot);
                for (int i = 0; i < 2; i++) yield return null;
            }

            Texture2D LoadPng(string path)
            {
                var tex = new Texture2D(2, 2, TextureFormat.RGB24, false);
                tex.LoadImage(File.ReadAllBytes(path));
                return tex;
            }

            void Composite()
            {
                try
                {
                    string p0 = Path.Combine(outDir, "MV-967-corridor-d5.png");
                    string p1 = Path.Combine(outDir, "MV-967-corridor-d13.png");
                    string p2 = Path.Combine(outDir, "MV-967-corridor-d22.png");
                    if (!File.Exists(p0) || !File.Exists(p1) || !File.Exists(p2)) return;

                    Texture2D t0 = LoadPng(p0), t1 = LoadPng(p1), t2 = LoadPng(p2);
                    int w = t0.width, h = t0.height;
                    var combined = new Texture2D(w * 3, h, TextureFormat.RGB24, false);
                    combined.SetPixels(0, 0, w, h, t0.GetPixels());
                    combined.SetPixels(w, 0, w, h, t1.GetPixels());
                    combined.SetPixels(w * 2, 0, w, h, t2.GetPixels());
                    combined.Apply();
                    File.WriteAllBytes(Path.Combine(outDir, "MV-967-corridor.png"), combined.EncodeToPNG());
                    DestroyImmediate(t0); DestroyImmediate(t1); DestroyImmediate(t2); DestroyImmediate(combined);
                }
                catch (Exception e) { Debug.LogWarning("[MV967Capture] composite failed: " + e.Message); }
            }

            return new CapturePreset
            {
                Key = "mv967corridor",
                LogTag = "[MV967Capture]",
                Flag = "-mv967shot",
                ArmFile = "Temp/mv967.arm",
                HeadlessMarker = "Temp/mv967.headless",
                DoneFileName = "_mv967_done.txt",
                Width = 1200,
                Height = 800,
                OutputDirs = new[] { outDir },
                TimeoutSeconds = 90,
                BeforeSceneLoad = () =>
                {
                    SaveSlotData data = SaveSystem.Load(0);
                    data.WorldIndex = WorldCatalog.IndexOf(WorldIds.Stormdrain);
                    SaveSystem.Save(0, data);
                    SaveSystem.ActiveSlot = 0;
                },
                Prepare = Prepare,
                Shots = new List<CaptureShot>
                {
                    new CaptureShot("MV-967-corridor-d5", cam => FrameAt(cam, shotD[0])),
                    new CaptureShot("MV-967-corridor-d13", cam => FrameAt(cam, shotD[1])),
                    new CaptureShot("MV-967-corridor-d22", cam => FrameAt(cam, shotD[2])),
                },
                Cleanup = Composite,
            };
        }

        // ---- Mv1229PodLaunch (MV-1229 AC3) -----------------------------------------------------

        /// <summary>One shot, Max standing inside the drop-pod launch tube (d=16, the midpoint of segment
        /// B, 10-22) -- same real-entry-point idiom <see cref="BuildMv1126Ramp"/> already establishes:
        /// drives <see cref="WorldJoinSequence.OpenExitDoor"/> directly on the Reef's own real exit row
        /// rather than playing through its boss fight, then places Max at the pod before framing him.</summary>
        private static CapturePreset BuildMv1229PodLaunch()
        {
            const string outDir = @"C:\Dev\MaxVsTheWorlds-Images\_screens";
            const float shotD = 16f;

            Vector2 doorMouth = default;
            Wall wall = Wall.E;

            Vector3 OutwardDir(Wall w) => w switch
            {
                Wall.N => Vector3.forward,
                Wall.S => Vector3.back,
                Wall.E => Vector3.right,
                Wall.W => Vector3.left,
                _ => Vector3.forward,
            };

            IEnumerator Prepare(Camera cam)
            {
                for (int i = 0; i < 6; i++) yield return null;   // let BackyardPath.Awake + WorldMaterials finish

                var path = FindFirstObjectByType<BackyardPath>();
                if (path == null || path.Cfg == null || path.Map == null)
                    throw new CaptureAbortException("The Reef built no BackyardPath to open the corridor from");

                int reefIndex = WorldCatalog.IndexOf(WorldIds.Reef);
                WorldTransitionEntry entry = WorldTransitions.For(reefIndex);
                if (entry == null) throw new CaptureAbortException("The Reef has no WorldTransitions entry into the Mothership");

                WorldJoinSequence.OpenExitDoor(path.Cfg, path.Map, entry, fromWorldIndex: reefIndex, path.ExitGate);
                for (int i = 0; i < 4; i++) yield return null;

                if (FindFirstObjectByType<WorldJoinSequence>() == null)
                    throw new CaptureAbortException("WorldJoinSequence failed to build the exit corridor");

                doorMouth = entry.ExitDoorMouth(path.Cfg);
                wall = entry.ExitWall;

                var player = FindFirstObjectByType<MaxWorlds.Player.PlayerController>();
                if (player == null) throw new CaptureAbortException("no Max in the scene to place at the pod");
                var cc = player.GetComponent<CharacterController>();

                // WorldJoinSequence's own AwaitingCrossing -> CorridorWalk transition re-teleports Max to
                // d=1 itself the instant he's a metre past the door -- cross that threshold FIRST and let
                // it fire once, rather than fighting it (same sequencing BuildMv1126Ramp establishes).
                if (cc != null) cc.enabled = false;
                player.transform.position = new Vector3(doorMouth.x, player.transform.position.y, doorMouth.y) + OutwardDir(wall) * 2f;
                if (cc != null) cc.enabled = true;
                yield return null;   // WorldJoinSequence.Update() -> TickAwaitingCrossing -> BeginCorridorWalk

                Vector3 atPod = new Vector3(doorMouth.x, player.transform.position.y, doorMouth.y) + OutwardDir(wall) * shotD;
                if (cc != null) cc.enabled = false;
                player.transform.position = atPod;
                player.transform.rotation = Quaternion.LookRotation(OutwardDir(wall), Vector3.up);
                if (cc != null) cc.enabled = true;

                var rig = FindFirstObjectByType<FixedAngleCameraRig>();
                float pitch = rig != null ? rig.Pitch : 60f;
                float distance = rig != null ? rig.Distance * 0.7f : 14f;
                Vector3 focus = new Vector3(doorMouth.x, 1f, doorMouth.y) + OutwardDir(wall) * shotD;
                var rot = Quaternion.Euler(pitch, 0f, 0f);
                cam.transform.SetPositionAndRotation(focus - rot * Vector3.forward * distance, rot);
                for (int i = 0; i < 2; i++) yield return null;
            }

            IEnumerator NoSetup(Camera cam) { yield break; }

            return new CapturePreset
            {
                Key = "mv1229podlaunch",
                LogTag = "[MV1229Capture]",
                Flag = "-mv1229podlaunch",
                ArmFile = "Temp/mv1229podlaunch.arm",
                HeadlessMarker = "Temp/mv1229podlaunch.headless",
                DoneFileName = "_mv1229podlaunch_done.txt",
                Width = 1200,
                Height = 800,
                OutputDirs = new[] { outDir },
                TimeoutSeconds = 90,
                BeforeSceneLoad = () =>
                {
                    SaveSlotData data = SaveSystem.Load(0);
                    data.WorldIndex = WorldCatalog.IndexOf(WorldIds.Reef);
                    SaveSystem.Save(0, data);
                    SaveSystem.ActiveSlot = 0;
                },
                Prepare = Prepare,
                Shots = new List<CaptureShot> { new CaptureShot("MV-1229-pod-launch", NoSetup) },
            };
        }

        // ---- Mv993Crossing (MV-993) ------------------------------------------------------------

        /// <summary>MV-993: reproduces Lee's World 1 a20(Glasshouse)->a21(Seed Store) hard crash
        /// headlessly, run against the WINDOWS STANDALONE build (not the Editor Play Mode every other
        /// preset here uses via CaptureEntryPoint) — the ticket specifically wants release-shaped
        /// memory behaviour, and this whole preset system already arms off either a command-line flag
        /// or the arm file (<see cref="CaptureDirector.Install"/>), neither of which cares which player
        /// is running.
        ///
        /// Jumps straight to area 20 with Big Bermuda alive (a fresh session has never fought it —
        /// nothing here fights or kills it), force-opens the g20 boss gate (Lee had already broken it
        /// before the crash), then teleports Max back and forth across it <see cref="Mv993Crossings"/>
        /// times in <see cref="Mv993StepsPerCrossing"/> steps each way so every Update-driven system
        /// (the gate's own self-heal, <see cref="MaxWorlds.Enemies.AreaAccumulationDirector"/>'s
        /// position-crossing fallback, <see cref="FallSafetyNet"/>) sees Max's real position tick by
        /// tick rather than one instantaneous jump. Per crossing: reservedMB (this ticket's own
        /// PerfTelemetry/PerfSessionRecorder addition), the delta in <see cref="FallEventLog"/>'s count
        /// (MV-955), and any <c>LogType.Exception</c> logged during that crossing, all folded into the
        /// done-marker's <see cref="CapturePreset.ExtraReport"/> as one CSV-shaped table.</summary>
        private const int Mv993Crossings = 20;
        private const float Mv993InsideMetres = 3f;
        private const int Mv993StepsPerCrossing = 10;

        private static CapturePreset BuildMv993Crossing()
        {
            const string outDir = @"C:\Dev\MaxVsTheWorlds-Images\_screens";

            var table = new System.Text.StringBuilder();
            int exceptionCount = 0;

            void OnLog(string condition, string stackTrace, LogType type)
            {
                if (type == LogType.Exception) exceptionCount++;
            }

            IEnumerator Prepare(Camera cam)
            {
                DevMode.Enabled = true;
                DevMode.Invincible = true;
                exceptionCount = 0;
                Application.logMessageReceived += OnLog;

                for (int i = 0; i < 6; i++) yield return null;   // let BackyardPath/world build finish

                if (!DevModeController.TryJumpToArea("20"))
                    throw new CaptureAbortException("could not jump to area 20 (The Glasshouse)");

                for (int i = 0; i < 4; i++) yield return null;   // let the gate self-heal / population settle

                var gateGo = GameObject.Find("g20");
                var gate = gateGo != null ? gateGo.GetComponent<AreaGate>() : null;
                if (gate == null)
                    throw new CaptureAbortException("no 'g20' AreaGate found -- the a20->a21 boss gate is missing");

                gate.ForceOpen();
                for (int i = 0; i < 3; i++) yield return null;   // let the hinge swing / threshold drop settle

                Vector3 dir = gate.AwayFromPlayerDirection.sqrMagnitude > 0.01f
                    ? gate.AwayFromPlayerDirection.normalized : Vector3.right;
                Vector3 mouth = gate.transform.position;

                var playerGo = GameObject.FindGameObjectWithTag("Player");
                if (playerGo == null) throw new CaptureAbortException("no Player-tagged Max in the scene");
                Transform player = playerGo.transform;
                var cc = player.GetComponent<CharacterController>();
                float y = player.position.y;

                Vector3 insideA20 = mouth - dir * Mv993InsideMetres; insideA20.y = y;
                Vector3 insideA21 = mouth + dir * Mv993InsideMetres; insideA21.y = y;

                // Same disable/set/enable shape every other direct position write in this project uses
                // (DevModeController.TryJumpToArea, PlayerController.Recover) -- a live CharacterController
                // caches its own position and would otherwise undo a plain transform.position set.
                void Teleport(Vector3 pos)
                {
                    bool wasEnabled = cc != null && cc.enabled;
                    if (cc != null) cc.enabled = false;
                    player.position = pos;
                    if (cc != null) cc.enabled = wasEnabled;
                }

                Teleport(insideA20);
                for (int i = 0; i < 4; i++) yield return null;

                // MV-993 fix (caught by the verifier subagent, not by eye): exceptions logged during
                // setup -- world build, TryJumpToArea, ForceOpen's own FillArea(21) population burst --
                // land in exceptionCount before the very first "exBefore = exceptionCount" snapshot
                // below, so without this line they're silently absorbed into the baseline and never
                // appear in ANY row, understating the run's real exception count (measured: 53 raw
                // ArgumentNullExceptions logged across the whole capture, only 2 landing inside a
                // crossing window -- the other 51 were exactly this setup-phase gap).
                int setupExceptions = exceptionCount;
                table.Append($"setup,-,-,{setupExceptions}\n");
                table.Append("crossing,reservedMB,fallEvents,exceptions\n");

                for (int crossing = 1; crossing <= Mv993Crossings; crossing++)
                {
                    int fallBefore = FallEventLog.Events.Count;
                    int exBefore = exceptionCount;

                    for (int s = 1; s <= Mv993StepsPerCrossing; s++)
                    {
                        Teleport(Vector3.Lerp(insideA20, insideA21, s / (float)Mv993StepsPerCrossing));
                        yield return null;
                    }
                    for (int settle = 0; settle < 3; settle++) yield return null;   // settle inside a21

                    // Back a21 -> a20. EnterArea's forward-only advance (see its own doc comment) means
                    // this leg never re-fires the area-entry telemetry row -- only the very first forward
                    // crossing into a21 does, which is deliberate, not a gap in this loop.
                    for (int s = 1; s <= Mv993StepsPerCrossing; s++)
                    {
                        Teleport(Vector3.Lerp(insideA21, insideA20, s / (float)Mv993StepsPerCrossing));
                        yield return null;
                    }
                    for (int settle = 0; settle < 3; settle++) yield return null;   // settle inside a20

                    double reservedMB = Profiler.GetTotalReservedMemoryLong() / 1048576.0;
                    int fallEvents = FallEventLog.Events.Count - fallBefore;
                    int exceptions = exceptionCount - exBefore;
                    table.Append($"{crossing},{reservedMB:F1},{fallEvents},{exceptions}\n");
                }

                table.Append($"total exceptions this run: {exceptionCount} (setup: {setupExceptions})\n");

                var rig = FindFirstObjectByType<FixedAngleCameraRig>();
                float pitch = rig != null ? rig.Pitch : 60f;
                float distance = rig != null ? rig.Distance : 12f;
                var rot = Quaternion.Euler(pitch, 0f, 0f);
                Vector3 camFocus = mouth + Vector3.up * 1f;
                cam.transform.SetPositionAndRotation(camFocus - rot * Vector3.forward * distance, rot);
                yield return null;
            }

            return new CapturePreset
            {
                Key = "mv993crossing",
                LogTag = "[MV993Capture]",
                Flag = "-mv993shot",
                ArmFile = "Temp/mv993.arm",
                HeadlessMarker = "Temp/mv993.headless",
                DoneFileName = "_mv993_done.txt",
                Width = 1200,
                Height = 800,
                OutputDirs = new[] { outDir },
                TimeoutSeconds = 180,
                BeforeSceneLoad = () =>
                {
                    SaveSlotData data = SaveSystem.Load(0);
                    data.WorldIndex = 0;
                    SaveSystem.Save(0, data);
                    SaveSystem.ActiveSlot = 0;
                },
                Prepare = Prepare,
                Shots = new List<CaptureShot> { new CaptureShot("MV-993-crossing-gate", NoSetup) },
                Cleanup = () => Application.logMessageReceived -= OnLog,
                ExtraReport = () => table.ToString(),
            };
        }

        // ---- MV1024SentinelColorCheck (MV-1024 AC3) -------------------------------------------

        /// <summary>MV-1024's own capture evidence: one deployed World 2 Sentinel beside two robots,
        /// then a mean-RGB readback of every red-dominant ("body") pixel in a box around the sentinel's
        /// own projected screen position — sampled off the exact <see cref="Texture2D"/>
        /// <see cref="CaptureDirector.Capture"/> encodes to the saved PNG (via <see cref="CaptureShot.Measure"/>),
        /// not a second render. A Tier-3 rendered-pixel measurement (CLAUDE.md's testing policy)
        /// reported through <see cref="CapturePreset.ExtraReport"/> rather than an EditMode test
        /// asserting the authored colour constant, which Tier 1 bans.</summary>
        private static CapturePreset BuildMv1024SentinelColorCheck()
        {
            const float pitch = 60f;
            const float distance = 9f;
            const int sampleBoxHalf = 40; // wide enough to cover the whole body silhouette (dome + skirt) at this framing
            const string outDir = @"C:\Dev\MaxVsTheWorlds-Images\_screens";

            GameObject sentinelGo = null, robotA = null, robotB = null;
            Vector3 sampleWorldPos = Vector3.zero;
            float meanR = -1f, meanG = -1f, meanB = -1f;
            int sampledPixels = 0;

            IEnumerator Setup(Camera cam)
            {
                for (int i = 0; i < 6; i++) yield return null;   // let BackyardPath.Awake + self-installing systems settle

                Vector3 focus = CaptureDirector.OpenZoneCenter() ?? Vector3.zero;
                Vector3 sentinelPos = focus + new Vector3(-1.2f, 0f, 0f);

                sentinelGo = new GameObject("MV1024CaptureSentinel");
                var sentinel = sentinelGo.AddComponent<Sentinel>();
                sentinel.Init(sentinelPos, maxHp: 60f, range: 8f, fireInterval: 0.5f,
                    moveSpeed: 0f, standoffDistance: 2.5f, followTarget: null);

                robotA = BuildClusterRobot(EnemyKind.Rusher, focus + new Vector3(1.0f, 0f, -0.6f));
                robotB = BuildClusterRobot(EnemyKind.Gunner, focus + new Vector3(1.2f, 0f, 0.7f));
                Physics.SyncTransforms();

                for (int i = 0; i < 3; i++) yield return null;   // let the rigs/materials build

                // The body's own vertical centre — half the capsule height Sentinel.BuildBody's own
                // ColliderHeight sets — so the sample lands on the torso, not the legs or dome head.
                sampleWorldPos = sentinelGo.transform.position + Vector3.up * 0.6f;

                var rot = Quaternion.Euler(pitch, 0f, 0f);
                Vector3 camFocus = focus; camFocus.y = 1f;
                cam.transform.SetPositionAndRotation(camFocus - rot * Vector3.forward * distance, rot);

                yield return null;
                yield return null;
            }

            void Measure(Texture2D tex)
            {
                // Camera.main is exactly where Setup left it — Capture() never repositions it between
                // Setup returning and this readback, so this viewport point matches the saved PNG.
                var cam = Camera.main;
                if (cam == null) return;
                Vector3 vp = cam.WorldToViewportPoint(sampleWorldPos);
                int cx = Mathf.RoundToInt(vp.x * tex.width);
                int cy = Mathf.RoundToInt(vp.y * tex.height);

                // Only pixels that are actually BODY (red-dominant) count — the box above is generous
                // enough to also catch the stylised shader's own black silhouette outline, AO-darkened
                // skirt shadow and background floor, none of which are "the sentinel body's pixels" the
                // AC asks for. Red-dominant excludes all three: the outline is r=g=b=0, the Stormdrain
                // floor is a desaturated grey-blue, and the eye/robots beside it are gold/blue/green.
                double sumR = 0, sumG = 0, sumB = 0;
                int count = 0;
                for (int dy = -sampleBoxHalf; dy <= sampleBoxHalf; dy++)
                {
                    int y = cy + dy;
                    if (y < 0 || y >= tex.height) continue;
                    for (int dx = -sampleBoxHalf; dx <= sampleBoxHalf; dx++)
                    {
                        int x = cx + dx;
                        if (x < 0 || x >= tex.width) continue;
                        Color32 c = tex.GetPixel(x, y);
                        if (c.r <= c.g * 1.3f || c.r <= c.b * 1.3f) continue; // not red-dominant -> not body
                        sumR += c.r; sumG += c.g; sumB += c.b;
                        count++;
                    }
                }
                if (count == 0) return;
                meanR = (float)(sumR / count);
                meanG = (float)(sumG / count);
                meanB = (float)(sumB / count);
                sampledPixels = count;
            }

            return new CapturePreset
            {
                Key = "mv1024sentinelcolor",
                LogTag = "[MV1024Capture]",
                Flag = "-mv1024shot",
                ArmFile = "Temp/mv1024.arm",
                HeadlessMarker = "Temp/mv1024.headless",
                DoneFileName = "_mv1024_done.txt",
                Width = 1600,
                Height = 1000,
                OutputDirs = new[] { outDir },
                TimeoutSeconds = 90,
                BeforeSceneLoad = () =>
                {
                    // Same World 2 seeding as BuildMv857MaxWorld2Colors/BuildMv939W2ColorCheck.
                    SaveSlotData data = SaveSystem.Load(0);
                    data.WorldIndex = WorldCatalog.IndexOf(WorldIds.Stormdrain);
                    SaveSystem.Save(0, data);
                    SaveSystem.ActiveSlot = 0;
                },
                Shots = new List<CaptureShot> { new CaptureShot("MV-1024-sentinel", Setup, measure: Measure) },
                Cleanup = () =>
                {
                    if (sentinelGo != null) Destroy(sentinelGo);
                    if (robotA != null) Destroy(robotA);
                    if (robotB != null) Destroy(robotB);
                },
                ExtraReport = () => sampledPixels > 0
                    ? $"sentinel body mean RGB (n={sampledPixels}px): R={meanR:F1} G={meanG:F1} B={meanB:F1}\n"
                    : "sentinel body mean RGB: FAILED TO SAMPLE (viewport projection landed outside frame)\n",
            };
        }

        // ---- MV1018Anchorhead (MV-1018 AC3) ---------------------------------------------------

        /// <summary>Builds a standalone Anchorhead the same way <c>MapRuntime.BuildBoss</c> does for
        /// its own "anchorhead" id (<see cref="BigBermudaBoss"/> + <see cref="AnchorheadBoss"/>,
        /// <see cref="AnchorheadRig"/> for the body) and frames it once it has actually woken --
        /// asleep, its eyes are dark and the design's own "amber eyes" never shows. Same standalone-
        /// boss shape as <see cref="BuildMv699Sludgequeen"/>'s own capture.</summary>
        private static CapturePreset BuildMv1018Anchorhead()
        {
            const float pitch = 60f;
            const float distance = 10f;

            // Primary: the committed CI/verify screenshots folder (this ticket's own AC3), same
            // docs/press/<slug> convention MissileTrail/TeleportCrackle already use. Mirrored to Lee's
            // design-review folder too, same dual-write those two presets' own MirrorPaths use.
            string outDir = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "docs", "press", "mv1018-anchorhead"));
            const string mirrorPath = @"C:\Dev\MaxVsTheWorlds-Images\MV-1018-anchorhead.png";

            GameObject bossGo = null;
            AnchorheadRig rig = null;

            IEnumerator Setup(Camera cam)
            {
                for (int i = 0; i < 4; i++) yield return null;   // let the self-installing systems dress the world first

                Vector3 focus = CaptureDirector.OpenZoneCenter() ?? Vector3.zero;

                bossGo = GameObject.CreatePrimitive(PrimitiveType.Cube);
                bossGo.name = "MV1018CaptureAnchorhead";
                bossGo.transform.position = focus;
                // The camera below approaches from -Z looking toward +Z -- face the rig's own front
                // (the flukes/eyes) back at it, same reasoning BuildMv699Sludgequeen's own 180-degree
                // spin uses for its own front-facing CuratorEye.
                bossGo.transform.rotation = Quaternion.Euler(0f, 180f, 0f);
                var boss = bossGo.AddComponent<BigBermudaBoss>();
                var anchor = bossGo.AddComponent<AnchorheadBoss>();
                rig = AnchorheadRig.CreateFor(boss, anchor);

                float wokeAt = Time.unscaledTime;
                typeof(BigBermudaBoss).GetMethod("Wake", BindingFlags.NonPublic | BindingFlags.Instance)
                    .Invoke(boss, null);
                // Past the boss's own 1.6s intro AND the rig's 0.9s wake-stutter -- a steady, settled
                // amber rather than whatever the Perlin-noise flicker lands on mid-stutter.
                while (Time.unscaledTime - wokeAt < 1.8f) yield return null;

                var rot = Quaternion.Euler(pitch, 0f, 0f);
                Vector3 camFocus = focus + Vector3.up * 1.8f;
                cam.transform.SetPositionAndRotation(camFocus - rot * Vector3.forward * distance, rot);

                // MV-1209: see WarmUpRender's own doc.
                CaptureDirector.WarmUpRender(cam);
                for (int i = 0; i < 3; i++) yield return null;
            }

            return new CapturePreset
            {
                Key = "mv1018anchorhead",
                LogTag = "[MV1018Capture]",
                Flag = "-mv1018shot",
                ArmFile = "Temp/mv1018.arm",
                HeadlessMarker = "Temp/mv1018.headless",
                DoneFileName = "_mv1018_done.txt",
                Width = 1600,
                Height = 1000,
                OutputDirs = new[] { outDir },
                TimeoutSeconds = 90,
                BeforeSceneLoad = () =>
                {
                    // Same clean-profile guard MV616SentinelBeam/MV674TeleportCrackle/MV693Replicator/
                    // MV699Sludgequeen's own presets use: on a fresh profile (no slot picked yet)
                    // HomeScreen's pick-a-slot modal freezes Time.timeScale at 0 and blocks the wake
                    // wait above indefinitely.
                    SaveSystem.ActiveSlot = 0;
                },
                Shots = new List<CaptureShot> { new CaptureShot("MV-1018-anchorhead", Setup, new[] { mirrorPath }) },
                Cleanup = () =>
                {
                    if (rig != null) Destroy(rig.gameObject);
                    if (bossGo != null) Destroy(bossGo);
                },
            };
        }

        // ---- MV1231BreakerLook (MV-1231 AC3) --------------------------------------------------

        /// <summary>AC3's own "one capture of a dormant and a woken Breaker" — one real
        /// <see cref="RobotEnemy"/>/<see cref="RobotRig"/> (via <see cref="BuildClusterRobot"/>, so the
        /// body is the actual production <see cref="RobotBodies.BuildBreaker"/> result, not a scripted
        /// stand-in), put to sleep with the real <see cref="RobotEnemy.BeginDormant"/> for the first
        /// shot, then woken with the real <see cref="RobotEnemy.Activate"/> for the second — the exact
        /// call that fires <see cref="ChainSignals.ChainSnapped"/> in production. Two shots, one capture
        /// pass, never iterated (DECISIONS.md "cap capture loops at one").</summary>
        private static CapturePreset BuildMv1231BreakerLook()
        {
            // MV-1231: pitch=50/distance=5.5, then pitch=50/distance=11 (both measured via the capture
            // itself, not assumed) both read as near-top-down on this kind's own dome-profile torso —
            // the collar, the chain and the Cool/teal lower torso half all sit close enough to the
            // body's own surface that a 50-degree pitch self-occludes them under the dome's overhang.
            // 32 degrees — well under FixedAngleCameraRig.MinPitch (45), a deliberately shallower
            // custom angle for inspection, not the live play camera — reads the collar/chain/teal half
            // the design image's own side view shows.
            const float pitch = 32f;
            const float distance = 8f;
            const string outDir = @"C:\Dev\MaxVsTheWorlds-Images";

            GameObject breakerGo = null;
            RobotEnemy breaker = null;

            IEnumerator Prepare(Camera cam)
            {
                for (int i = 0; i < 4; i++) yield return null;   // let the self-installing systems dress the world first

                Vector3 focus = CaptureDirector.OpenZoneCenter() ?? Vector3.zero;
                breakerGo = BuildClusterRobot(EnemyKind.Breaker, focus);
                breaker = breakerGo.GetComponent<RobotEnemy>();
                breaker.BeginDormant(authoredSlot: true);   // the real dormant path (CountAwakeBreakersInArea exempt)

                for (int i = 0; i < 3; i++) yield return null;   // let the generated body settle

                var rot = Quaternion.Euler(pitch, 0f, 0f);
                Vector3 camFocus = focus + Vector3.up * 1.3f;
                cam.transform.SetPositionAndRotation(camFocus - rot * Vector3.forward * distance, rot);

                CaptureDirector.WarmUpRender(cam);
                for (int i = 0; i < 3; i++) yield return null;
            }

            IEnumerator WakeSetup(Camera cam)
            {
                breaker.Activate();   // the real wake path — fires ChainSignals.ChainSnapped
                for (int i = 0; i < 4; i++) yield return null;   // let the chain-release read
                CaptureDirector.WarmUpRender(cam);
                for (int i = 0; i < 2; i++) yield return null;
            }

            return new CapturePreset
            {
                Key = "mv1231breakerlook",
                LogTag = "[MV1231Capture]",
                Flag = "-mv1231shot",
                ArmFile = "Temp/mv1231.arm",
                HeadlessMarker = "Temp/mv1231.headless",
                DoneFileName = "_mv1231_done.txt",
                Width = 1600,
                Height = 1000,
                OutputDirs = new[] { outDir },
                TimeoutSeconds = 90,
                BeforeSceneLoad = () =>
                {
                    // Same clean-profile guard every other preset in this file uses: on a fresh profile
                    // (no slot picked yet) HomeScreen's pick-a-slot modal freezes Time.timeScale at 0.
                    SaveSystem.ActiveSlot = 0;
                },
                Prepare = Prepare,
                Shots = new List<CaptureShot>
                {
                    new CaptureShot("MV-1231-breaker-dormant", NoSetup),
                    new CaptureShot("MV-1231-breaker-woken", WakeSetup),
                },
                Cleanup = () => { if (breakerGo != null) Destroy(breakerGo); },
            };
        }

        // ---- MV1241OrbitalsLook (MV-1241) -----------------------------------------------------

        /// <summary>The ticket's own AC3: "one capture with ORBS 5 ... compared with the image" —
        /// the design image's own right-most panel (ORBS 5 · REACH 4 · POWER 5). A live
        /// <see cref="Orbitals"/>+<see cref="OrbitalsVisuals"/> pair stands in for Max the same bare-
        /// GameObject way <see cref="BuildMv1025RocketFireEvent"/>'s own rackGo stands in for him, and
        /// one <see cref="BuildClusterRobot"/> sits inside REACH (3.0 m at level 4) so the dashed reach
        /// ring — "only while at least one robot is within it" — actually reads in the one capture,
        /// not just the orbs themselves.</summary>
        private static CapturePreset BuildMv1241OrbitalsLook()
        {
            const float pitch = 75f;
            const float distance = 6f;
            const string outDir = @"C:\Dev\MaxVsTheWorlds-Images";

            GameObject orbGo = null;
            GameObject robotGo = null;
            Orbitals orbitals = null;

            IEnumerator Setup(Camera cam)
            {
                for (int i = 0; i < 4; i++) yield return null;   // let the self-installing systems dress the world first

                // MV-1241 root cause: HomeScreen's own "fresh run start" WeaponSystemState.Reset() fires
                // during this same boot window (after BeforeSceneLoad, before this coroutine resumes) and
                // silently wiped a BeforeSceneLoad-set SecondaryKind/RigState override back to World 1's
                // WaterBalloon defaults — caught by opening the written PNG (SecondaryKind=WaterBalloon,
                // OrbCount=2 in ExtraReport, not the ORBS 5 asked for) rather than any EditMode-visible
                // defect. Setting these here, after the reset has already run, is what makes it stick.
                RigBoard.UseWorld(WorldCatalog.IndexOf(WorldIds.Mothership));   // s_orb/s_rad/s_odm live only on rig_board.ship.json
                WeaponSystemState.SecondaryKind = SecondaryKind.Orbitals;
                RigState.RestoreSnapshot(new Dictionary<string, int> { { "s_orb", 4 }, { "s_rad", 4 }, { "s_odm", 5 } },
                    new[] { "SECONDARY" });

                var hud = FindFirstObjectByType<HudController>();
                if (hud != null) hud.gameObject.SetActive(false);

                var realPlayerGo = GameObject.FindGameObjectWithTag("Player");
                if (realPlayerGo != null) realPlayerGo.SetActive(false);   // same "hide the real Max" dodge BuildMv1025RocketFireEvent uses — avoids a second, off-frame Orbitals rig confusing the shot

                Vector3 focus = CaptureDirector.OpenZoneCenter() ?? Vector3.zero;

                orbGo = new GameObject("MV1241CaptureOrbitals");
                orbGo.transform.position = focus;
                orbGo.AddComponent<CharacterController>();
                orbitals = orbGo.AddComponent<Orbitals>();
                orbGo.AddComponent<OrbitalsVisuals>();

                robotGo = BuildClusterRobot(EnemyKind.Skitter, focus + new Vector3(1.6f, 0f, 1.6f));

                for (int i = 0; i < 10; i++) yield return null;   // let the orbit spin, the trails build, the ring resolve

                var rot = Quaternion.Euler(pitch, 0f, 0f);
                Vector3 camFocus = focus + Vector3.up * Orbitals.OrbitHeight;
                cam.transform.SetPositionAndRotation(camFocus - rot * Vector3.forward * distance, rot);

                CaptureDirector.WarmUpRender(cam);
                for (int i = 0; i < 3; i++) yield return null;
            }

            return new CapturePreset
            {
                Key = "mv1241orbitalslook",
                LogTag = "[MV1241Capture]",
                Flag = "-mv1241shot",
                ArmFile = "Temp/mv1241.arm",
                HeadlessMarker = "Temp/mv1241.headless",
                DoneFileName = "_mv1241_done.txt",
                Width = 1600,
                Height = 1000,
                OutputDirs = new[] { outDir },
                TimeoutSeconds = 90,
                BeforeSceneLoad = () =>
                {
                    // Same WorldIndex seeding idiom as BuildMv1230ShipKitSheet/BuildMv1232HangarBayCheck —
                    // without it Max spawns in whichever world the save defaults to, not the Mothership.
                    // SecondaryKind/RigState are deliberately NOT set here — see Setup's own comment for
                    // why that has to happen after HomeScreen's own run-start reset instead.
                    SaveSlotData data = SaveSystem.Load(0);
                    data.WorldIndex = WorldCatalog.IndexOf(WorldIds.Mothership);
                    SaveSystem.Save(0, data);
                    SaveSystem.ActiveSlot = 0;
                },
                Shots = new List<CaptureShot> { new CaptureShot("MV-1241-orbitals-look", Setup) },
                Cleanup = () =>
                {
                    if (orbGo != null) Destroy(orbGo);
                    if (robotGo != null) Destroy(robotGo);
                },
                // Diagnostic numbers behind the one capture (MV-465 Tier 2) — so a framing mismatch is
                // provably a camera problem, not an "is Orbitals even live" problem, without re-opening
                // the Editor to check by hand.
                ExtraReport = () => orbitals == null ? "orbitals null\n" :
                    $"SecondaryKind={WeaponSystemState.SecondaryKind} OrbCount={orbitals.OrbCount} " +
                    $"Reach={orbitals.Reach:0.00}m camFOV={(Camera.main != null ? Camera.main.fieldOfView : -1f):0.0}\n",
            };
        }

        // ---- MV1242HelmsmanLook (MV-1242 AC3) -------------------------------------------------

        /// <summary>The ticket's own AC3: "one capture of each phase ... compared with the image" — a
        /// live <see cref="HelmsmanBoss"/>+<see cref="HelmsmanRig"/> pair, forced into Phase 1 (seated,
        /// reflection — same idiom <see cref="BuildMv1018Anchorhead"/>'s own Wake-by-reflection uses) for
        /// the first shot, then into Phase 2 for the second. Two shots, one capture pass, never iterated
        /// (DECISIONS.md "cap capture loops at one").</summary>
        private static CapturePreset BuildMv1242HelmsmanLook()
        {
            const float pitch = 55f;
            const string outDir = @"C:\Dev\MaxVsTheWorlds-Images";

            // The Mothership's own shipped a30 boss size (mothership_config.json's "boss":{"size":
            // {"w":4.5}}) — HelmsmanRig's own AuthoredBodyWidth reference, so this capture's body
            // resolves at rigScale 1, same as the real boss does in-game.
            const float authoredBodyWidth = 4.5f;

            GameObject bossGo = null;
            HelmsmanRig rig = null;

            void SetPhase(string phaseName) =>
                typeof(HelmsmanBoss).GetField("_phase", BindingFlags.NonPublic | BindingFlags.Instance)
                    .SetValue(bossGo.GetComponent<HelmsmanBoss>(), Enum.Parse(
                        typeof(HelmsmanBoss).GetNestedType("Phase", BindingFlags.NonPublic), phaseName));

            IEnumerator Prepare(Camera cam)
            {
                for (int i = 0; i < 4; i++) yield return null;   // let the self-installing systems dress the world first

                Vector3 focus = CaptureDirector.OpenZoneCenter() ?? Vector3.zero;

                bossGo = GameObject.CreatePrimitive(PrimitiveType.Cube);
                bossGo.name = "MV1242CaptureHelmsman";
                bossGo.transform.position = focus;
                bossGo.transform.rotation = Quaternion.Euler(0f, 180f, 0f);
                bossGo.transform.localScale = Vector3.one * authoredBodyWidth;
                var boss = bossGo.AddComponent<HelmsmanBoss>();

                rig = HelmsmanRig.CreateFor(boss);
                SetPhase("Seated");

                for (int i = 0; i < 3; i++) yield return null;   // let the generated body settle, the rig re-tick

                var rot = Quaternion.Euler(pitch, 0f, 0f);
                Vector3 camFocus = bossGo.transform.position + Vector3.up * 1.8f;
                cam.transform.SetPositionAndRotation(camFocus - rot * Vector3.forward * 11f, rot);

                CaptureDirector.WarmUpRender(cam);
                for (int i = 0; i < 3; i++) yield return null;
            }

            IEnumerator Phase2Setup(Camera cam)
            {
                SetPhase("Walking");
                for (int i = 0; i < 3; i++) yield return null;   // let the rig's own LateUpdate swap throne for legs

                var rot = Quaternion.Euler(pitch, 0f, 0f);
                Vector3 camFocus = bossGo.transform.position + Vector3.up * 2.2f;   // taller, standing on its legs
                cam.transform.SetPositionAndRotation(camFocus - rot * Vector3.forward * 12f, rot);

                CaptureDirector.WarmUpRender(cam);
                for (int i = 0; i < 2; i++) yield return null;
            }

            return new CapturePreset
            {
                Key = "mv1242helmsmanlook",
                LogTag = "[MV1242Capture]",
                Flag = "-mv1242shot",
                ArmFile = "Temp/mv1242.arm",
                HeadlessMarker = "Temp/mv1242.headless",
                DoneFileName = "_mv1242_done.txt",
                Width = 1600,
                Height = 1000,
                OutputDirs = new[] { outDir },
                TimeoutSeconds = 90,
                BeforeSceneLoad = () =>
                {
                    // Same clean-profile guard every other preset in this file uses: on a fresh profile
                    // (no slot picked yet) HomeScreen's pick-a-slot modal freezes Time.timeScale at 0.
                    SaveSystem.ActiveSlot = 0;
                },
                Prepare = Prepare,
                Shots = new List<CaptureShot>
                {
                    new CaptureShot("MV-1242-phase1-seated", NoSetup),
                    new CaptureShot("MV-1242-phase2-walking", Phase2Setup),
                },
                Cleanup = () =>
                {
                    if (rig != null) Destroy(rig.gameObject);
                    if (bossGo != null) Destroy(bossGo);
                },
            };
        }

        // ---- MV1369HelmsmanBridge (MV-1369 AC2) -----------------------------------------------

        /// <summary>MV-1369 AC2: ONE production-camera capture of the Bridge (a30) with the real seated
        /// Helmsman the map spawned. HUD hidden, Cinemachine brain live, same jump route as
        /// <see cref="BuildMv1249MothershipLookCheck"/>. One shot, never iterated.</summary>
        private static CapturePreset BuildMv1369HelmsmanBridge()
        {
            const string outDir = @"C:\Dev\MaxVsTheWorlds-Images\_screens";

            IEnumerator Prepare(Camera cam)
            {
                for (int i = 0; i < 6; i++) yield return null;

                var hud = FindFirstObjectByType<HudController>();
                if (hud != null) hud.gameObject.SetActive(false);

                if (!DevModeController.TryJumpToArea("a30"))
                    throw new CaptureAbortException("DevModeController.TryJumpToArea(\"a30\") found no map/player to jump");

                float until = Time.time + 3f;
                while (Time.time < until) yield return null;

                var boss = FindFirstObjectByType<HelmsmanBoss>();
                GameObject playerObj = GameObject.FindGameObjectWithTag("Player");
                if (boss != null && playerObj != null)
                {
                    // The jump lands Max at the area's entry; stand him 9 m south of the boss so the
                    // live production camera frames the seated Helmsman.
                    var cc = playerObj.GetComponent<CharacterController>();
                    bool was = cc != null && cc.enabled;
                    if (cc != null) cc.enabled = false;
                    Vector3 bp = boss.transform.position;
                    playerObj.transform.position = new Vector3(bp.x, playerObj.transform.position.y, bp.z - 9f);
                    if (cc != null) cc.enabled = was;
                    float settle = Time.time + 3f;
                    while (Time.time < settle) yield return null;
                }
                Debug.Log("[MV1369Capture] HelmsmanBoss present: " + (boss != null) +
                          (boss != null ? " at " + boss.transform.position + " seated=" + !boss.IsWalking : ""));
            }

            return new CapturePreset
            {
                Key = "mv1369helmsmanbridge",
                LogTag = "[MV1369Capture]",
                Flag = "-mv1369shot",
                ArmFile = "Temp/mv1369.arm",
                HeadlessMarker = "Temp/mv1369.headless",
                DoneFileName = "_mv1369_done.txt",
                Width = 1600,
                Height = 1000,
                DisableBrain = false,
                OutputDirs = new[] { outDir },
                TimeoutSeconds = 90,
                BeforeSceneLoad = () =>
                {
                    SaveSlotData data = SaveSystem.Load(0);
                    data.WorldIndex = WorldCatalog.IndexOf(WorldIds.Mothership);
                    SaveSystem.Save(0, data);
                    SaveSystem.ActiveSlot = 0;
                },
                Prepare = Prepare,
                Shots = new List<CaptureShot> { new CaptureShot("MV-1369", NoSetup) },
            };
        }

        // ---- MV1245EndShotCheck (MV-1245 AC3) ------------------------------------------------

        /// <summary>MV-1245 AC3: one capture of the finale's own end shot. The overlay is a pure
        /// screen-space composition (<see cref="ObservationDeckSequence.EndShotOverlay"/>) with no
        /// dependency on world geometry/camera framing, so this builds it directly rather than replaying
        /// the whole Bridge-to-Observation-Deck finale (kill the Helmsman, collect the Helm Key, walk the
        /// 30 m deck, dwell 1 s) just to reach it.</summary>
        private static CapturePreset BuildMv1245EndShotCheck()
        {
            const string outDir = @"C:\Dev\MaxVsTheWorlds-Images\_screens";

            ObservationDeckSequence.EndShotOverlay overlay = null;

            IEnumerator Prepare(Camera cam)
            {
                for (int i = 0; i < 2; i++) yield return null;

                overlay = ObservationDeckSequence.EndShotOverlay.Create();
                overlay.ShowToBeContinued();

                // The overlay's own ScreenSpaceOverlay canvas draws straight to the display and is
                // invisible to this director's cam.Render()-to-RenderTexture capture -- flip it to
                // ScreenSpaceCamera for the shot, same fix the MV-585/HUD presets already apply to
                // HudController's own canvas.
                Canvas canvas = overlay.Canvas;
                canvas.renderMode = RenderMode.ScreenSpaceCamera;
                canvas.worldCamera = cam;
                canvas.planeDistance = 1f;

                for (int i = 0; i < 2; i++) yield return null;
            }

            return new CapturePreset
            {
                Key = "mv1245endshot",
                LogTag = "[MV1245Capture]",
                Flag = "-mv1245shot",
                ArmFile = "Temp/mv1245.arm",
                HeadlessMarker = "Temp/mv1245.headless",
                DoneFileName = "_mv1245_done.txt",
                Width = 1920,
                Height = 1080,
                OutputDirs = new[] { outDir },
                TimeoutSeconds = 60,
                BeforeSceneLoad = () => { SaveSystem.ActiveSlot = 0; },
                Prepare = Prepare,
                Shots = new List<CaptureShot> { new CaptureShot("MV-1245-end-shot", NoSetup) },
                Cleanup = () => overlay?.DestroySelf(),
            };
        }

        // ---- MV1343ThermalCaptureCheck (MV-1343 AC4) ------------------------------------------

        /// <summary>MV-1343's own AC4 before/after evidence: World 1 (Backyard), area 1, at the live
        /// play camera, under the Mobile quality tier. Two shots in one session, same pose both times
        /// (nothing yields between them) — "before" forces back the pre-ticket defaults (HDR on,
        /// soft shadows on) that <see cref="BackyardLighting.EnablePostProcessingOnCamera"/> and
        /// <see cref="MobileRenderTuning"/> would otherwise have already moved past by the time this
        /// preset's own Prepare finishes; "after" applies this ticket's resolved World 1 HDR choice
        /// (off) plus the candidate AC3 change (soft shadows off) so the comment this capture feeds
        /// can judge, by eye, whether AC3's "no visible loss" condition holds. Written to <c>Logs/</c>
        /// (not <c>_screens</c>) — this is one-shot before/after evidence for the fix comment, same
        /// "no further capture loops" restraint every other preset here already documents.</summary>
        private static CapturePreset BuildMv1343ThermalCaptureCheck()
        {
            string outDir = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Logs"));

            IEnumerator Prepare(Camera cam)
            {
                for (int i = 0; i < 6; i++) yield return null;   // let BackyardPath.Awake finish

                if (!DevModeController.TryJumpToArea("a1"))
                    throw new CaptureAbortException("DevModeController.TryJumpToArea(\"a1\") found no map/player to jump");

                var hud = FindFirstObjectByType<HudController>();
                if (hud != null) hud.gameObject.SetActive(false);

                // Same settle window BuildMv1266ReefPlayCameraCheck/BuildMv1332HangarBloomCheck use --
                // let the camera's own damping/look-ahead reach its settled play pose before the shot.
                float until = Time.time + 3f;
                while (Time.time < until) yield return null;
            }

            IEnumerator SetupBefore(Camera cam)
            {
                cam.allowHDR = true;
                MobileRenderTuning.ApplySoftShadows(true);
                yield break;
            }

            IEnumerator SetupAfter(Camera cam)
            {
                cam.allowHDR = BackyardLighting.ActiveUsesHdr;   // World 1's resolved choice (off, MV-1343)
                MobileRenderTuning.ApplySoftShadows(false);      // the candidate AC3 change under judgement
                yield break;
            }

            return new CapturePreset
            {
                Key = "mv1343thermalcheck",
                LogTag = "[MV1343Capture]",
                Flag = "-mv1343shot",
                ArmFile = "Temp/mv1343.arm",
                HeadlessMarker = "Temp/mv1343.headless",
                DoneFileName = "_mv1343_done.txt",
                Width = 1600,
                Height = 1000,
                DisableBrain = false,   // the live production camera, same route as MV-1274/MV-1332
                QualityLevelName = "Mobile",
                OutputDirs = new[] { outDir },
                TimeoutSeconds = 90,
                BeforeSceneLoad = () =>
                {
                    SaveSlotData data = SaveSystem.Load(0);
                    data.WorldIndex = WorldCatalog.IndexOf(WorldIds.Backyard);
                    SaveSystem.Save(0, data);
                    SaveSystem.ActiveSlot = 0;
                },
                Prepare = Prepare,
                Shots = new List<CaptureShot>
                {
                    new CaptureShot("MV-1343-a1-before-hdr-softshadows", SetupBefore),
                    new CaptureShot("MV-1343-a1-after-ldr-hardshadows", SetupAfter),
                },
                ExtraReport = () =>
                    $"before: allowHDR=true softShadows=true (pre-ticket World 1 defaults)\n" +
                    $"after: allowHDR={BackyardLighting.ActiveUsesHdr} softShadows=false (this ticket's World 1 HDR choice + the candidate AC3 change)\n",
            };
        }

        // ---- Mv1345OrbitalLook (MV-1345 AC3) --------------------------------------------------

        /// <summary>MV-1345 AC3: one shot of World 4's (Reef) area-1 ORBITAL through the LIVE production
        /// camera (brain left on, MV-1266's route). Jumps to "a1" like the Settings jump widget, then stands
        /// Max ~5 m south of the nearest ORBITAL so it faces the camera, and lets the rig settle.</summary>
        private static CapturePreset BuildMv1345OrbitalLook()
        {
            string outDir = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Logs"));
            string found = "no ORBITAL found";

            IEnumerator Prepare(Camera cam)
            {
                for (int i = 0; i < 6; i++) yield return null;

                if (!DevModeController.TryJumpToArea("a1"))
                    throw new CaptureAbortException("DevModeController.TryJumpToArea(\"a1\") found no map/player to jump");

                var hud = FindFirstObjectByType<HudController>();
                if (hud != null) hud.gameObject.SetActive(false);

                var player = FindFirstObjectByType<PlayerController>();
                RobotEnemy orbital = null;
                float best = float.MaxValue;
                foreach (RobotEnemy e in FindObjectsByType<RobotEnemy>(FindObjectsInactive.Include))
                {
                    if (e.Kind != EnemyKind.Orbital) continue;
                    float d = player != null ? (e.transform.position - player.transform.position).sqrMagnitude : 0f;
                    if (d < best) { best = d; orbital = e; }
                }
                if (orbital == null || player == null)
                    throw new CaptureAbortException("MV-1345: no ORBITAL / player after jumping to World 4 a1");

                found = $"ORBITAL at {orbital.transform.position}, area {orbital.AreaIndex}";
                Vector3 p = orbital.transform.position + new Vector3(0f, 0f, -5f);
                CharacterControllerSafety.SafeReposition(player.GetComponent<CharacterController>(), p, "MV1345Capture");

                float until = Time.time + 3f;
                while (Time.time < until) yield return null;
            }

            return new CapturePreset
            {
                Key = "mv1345orbitallook",
                LogTag = "[MV1345Capture]",
                Flag = "-mv1345shot",
                ArmFile = "Temp/mv1345.arm",
                HeadlessMarker = "Temp/mv1345.headless",
                DoneFileName = "_mv1345_done.txt",
                Width = 1600,
                Height = 1000,
                DisableBrain = false,
                QualityLevelName = "Mobile",
                OutputDirs = new[] { outDir },
                TimeoutSeconds = 90,
                BeforeSceneLoad = () =>
                {
                    SaveSlotData data = SaveSystem.Load(0);
                    data.WorldIndex = WorldCatalog.IndexOf(WorldIds.Reef);
                    SaveSystem.Save(0, data);
                    SaveSystem.ActiveSlot = 0;
                },
                Prepare = Prepare,
                Shots = new List<CaptureShot> { new CaptureShot("MV-1345-orbital-w4a1", NoSetup) },
                ExtraReport = () => found + "\n",
            };
        }
    }
}
