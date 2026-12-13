using System;
using UnityEngine;

namespace MaxWorlds.VFX
{
    public enum GestureId { None = -1, Wave = 0, Booster = 1, Slam = 2 }

    /// <summary>One row of the gesture data table: which clip, which part of the body, how long it lasts and
    /// the beat (seconds after the start, real time) at which its effect lands.</summary>
    public readonly struct GestureDef
    {
        public readonly GestureId Id;
        public readonly string ClipName;
        public readonly bool FullBody;
        /// <summary>Real seconds the gesture runs; 0 = the clip's own length at normal speed.</summary>
        public readonly float Duration;
        /// <summary>Real seconds after the start at which the effect fires; 0 = none.</summary>
        public readonly float EffectBeat;

        public GestureDef(GestureId id, string clip, bool fullBody, float duration, float effectBeat)
        {
            Id = id; ClipName = clip; FullBody = fullBody; Duration = duration; EffectBeat = effectBeat;
        }
    }

    /// <summary>
    /// MV-1610: every gesture's timing in one place (clip name, mask, duration, effect beat).
    /// </summary>
    public static class GestureTable
    {
        public const float FadeIn = 0.15f;
        public const float FadeOut = 0.20f;

        public const float IdleSeconds = 20f;      // no move/aim/fire input for this long -> the wave
        public const float RepeatSeconds = 45f;    // at most one wave per this long
        public const float TurnSeconds = 0.4f;     // turning to face the camera
        public const float HeadLiftDegrees = 15f;  // chin up toward the camera

        /// <summary>MV-1604's SLAM step runs 1.00-1.12 s; the clip's lowest-hand frame is mapped here.</summary>
        public const float SlamImpactSeconds = 1.06f;

        public static readonly GestureDef Wave = new GestureDef(GestureId.Wave, "Big_Wave_Hello", false, 0f, 0f);
        public static readonly GestureDef Booster = new GestureDef(GestureId.Booster, "Booster_Activate", false, 0.8f, 0.45f);
        public static readonly GestureDef Slam = new GestureDef(GestureId.Slam, "Charged_Ground_Slam", true, 0f, SlamImpactSeconds);

        public static GestureDef Of(GestureId id) =>
            id == GestureId.Wave ? Wave : id == GestureId.Booster ? Booster : Slam;

        public const string ClipsResource = "Models/Max/Max_locomotion";
    }

    /// <summary>
    /// MV-1610: the gesture state, pure (no Transform, no Playables, explicit dt) so EditMode can step it.
    /// Locomotion -> Wave (20 s idle, at most every 45 s), Booster (a booster use; movement is not locked)
    /// or Slam (ZERO POINT; full body). <see cref="MaxGestures"/> turns the state into a pose.
    /// </summary>
    public sealed class MaxGestureMachine
    {
        private readonly float[] _clipLength = { 2.6f, 1.0f, 2.1f };
        private float _slamImpactClipTime = GestureTable.SlamImpactSeconds;
        private float _idle;
        private float _sinceWave = GestureTable.RepeatSeconds;
        private float _time;
        private float _facing;
        private bool _holdFacing;
        private bool _effectFired;
        private Action _effect;
        private float _lastEffectTime = -1f;

        public GestureId Active { get; private set; } = GestureId.None;
        public bool IsPlaying => Active != GestureId.None;
        /// <summary>True from the first gesture frame; the legs keep the locomotion clips either way.</summary>
        public bool IsLocomotion => Active == GestureId.None;
        public float Time => _time;
        public float IdleTime => _idle;
        /// <summary>0..1, how far Max has turned to face the camera (held after the wave until input).</summary>
        public float Facing01 => _facing;
        /// <summary>Seconds after the start at which the last effect fired; -1 before any.</summary>
        public float LastEffectTime => _lastEffectTime;
        /// <summary>Booster pending its effect: a second press is refused until it lands.</summary>
        public bool BoosterPending => Active == GestureId.Booster && !_effectFired;

        /// <summary>Head pitch toward the camera, degrees (negative = chin up), only while waving.</summary>
        public float HeadPitchDegrees => Active == GestureId.Wave
            ? -GestureTable.HeadLiftDegrees * Mathf.Clamp01(_time / GestureTable.TurnSeconds)
            : 0f;

        public void SetClipLength(GestureId id, float seconds) { if (id != GestureId.None && seconds > 0f) _clipLength[(int)id] = seconds; }

        /// <summary>Clip time (seconds into the clip) of the lowest-hand frame; Slam's playback speed maps it to 1.06 s.</summary>
        public void SetSlamImpactClipTime(float clipSeconds) { if (clipSeconds > 0f) _slamImpactClipTime = clipSeconds; }

        /// <summary>Clip seconds per real second.</summary>
        public float PlaybackSpeed(GestureId id)
        {
            switch (id)
            {
                case GestureId.Booster: return _clipLength[1] / GestureTable.Booster.Duration;   // sped up or trimmed to 0.8 s
                case GestureId.Slam: return _slamImpactClipTime / GestureTable.SlamImpactSeconds;
                default: return 1f;
            }
        }

        /// <summary>Real seconds the gesture runs.</summary>
        public float DurationOf(GestureId id)
        {
            if (id == GestureId.None) return 0f;
            GestureDef d = GestureTable.Of(id);
            if (d.Duration > 0f) return d.Duration;
            return _clipLength[(int)id] / PlaybackSpeed(id);
        }

        /// <summary>Real seconds, from the start of the slam, at which the lowest-hand frame plays.</summary>
        public float SlamImpactRealSeconds => _slamImpactClipTime / PlaybackSpeed(GestureId.Slam);

        /// <summary>Position in the clip, seconds.</summary>
        public float ClipTime => _time * PlaybackSpeed(Active);

        /// <summary>0..1 blend: fade in 0.15 s, out over the last 0.2 s.</summary>
        public float Weight
        {
            get
            {
                if (Active == GestureId.None) return 0f;
                float inW = Mathf.Clamp01(_time / GestureTable.FadeIn);
                float outW = Mathf.Clamp01((DurationOf(Active) - _time) / GestureTable.FadeOut);
                return Mathf.Min(inW, outW);
            }
        }

        /// <summary>The root's yaw after turning toward <paramref name="cameraYaw"/> by <see cref="Facing01"/>.</summary>
        public float ApplyFacing(float currentYaw, float cameraYaw) =>
            currentYaw + Mathf.DeltaAngle(currentYaw, cameraYaw) * _facing;

        /// <summary>The upper-body aim twist is suspended while a gesture plays (Slam is rooted anyway).</summary>
        public bool SuspendsAim => IsPlaying;

        /// <summary>True if this tick's input cancelled a wave (same frame).</summary>
        public bool Tick(float dt, bool hasInput)
        {
            bool cancelled = false;
            if (hasInput)
            {
                _idle = 0f;
                if (Active == GestureId.Wave) { Active = GestureId.None; cancelled = true; }
                _holdFacing = false;
                _facing = 0f;   // any input cancels the turn instantly
            }

            switch (Active)
            {
                case GestureId.Wave:
                    _time += dt;
                    if (_time >= DurationOf(GestureId.Wave)) { Active = GestureId.None; _holdFacing = true; }
                    break;
                case GestureId.Booster:
                    _time += dt;
                    if (!_effectFired && _time >= GestureTable.Booster.EffectBeat) Fire();
                    if (_time >= GestureTable.Booster.Duration) { if (!_effectFired) Fire(); Active = GestureId.None; }
                    break;
                case GestureId.Slam:
                    _time += dt;
                    if (!_effectFired && _time >= GestureTable.SlamImpactSeconds) Fire();
                    if (_time >= DurationOf(GestureId.Slam)) Active = GestureId.None;
                    break;
                default:
                    _sinceWave += dt;
                    if (!hasInput)
                    {
                        _idle += dt;
                        if (_idle >= GestureTable.IdleSeconds && _sinceWave >= GestureTable.RepeatSeconds)
                            Begin(GestureId.Wave);
                    }
                    break;
            }

            float target = Active == GestureId.Wave || _holdFacing ? 1f : 0f;
            if (!hasInput) _facing = Mathf.MoveTowards(_facing, target, dt / GestureTable.TurnSeconds);
            return cancelled;
        }

        private void Begin(GestureId id)
        {
            Active = id;
            _time = 0f;
            _effectFired = false;
            if (id == GestureId.Wave) { _sinceWave = 0f; _holdFacing = false; }
            else _holdFacing = false;
        }

        private void Fire()
        {
            _effectFired = true;
            _lastEffectTime = _time;
            var e = _effect; _effect = null;
            e?.Invoke();
        }

        /// <summary>Play the booster gesture; <paramref name="effect"/> runs at the 0.45 s beat, not now.
        /// False (nothing happens) while another booster is pending or ZERO POINT's slam holds Max.</summary>
        public bool BeginBooster(Action effect)
        {
            if (BoosterPending || Active == GestureId.Slam) return false;
            _idle = 0f;
            Begin(GestureId.Booster);
            _effect = effect;
            return true;
        }

        /// <summary>ZERO POINT starts: the full-body slam, impact at 1.06 s.</summary>
        public void BeginSlam(Action impact = null)
        {
            _idle = 0f;
            Begin(GestureId.Slam);
            _effect = impact;
        }

        /// <summary>ZERO POINT was cancelled (death): stop the slam.</summary>
        public void EndSlam() { if (Active == GestureId.Slam) Active = GestureId.None; }
    }
}
