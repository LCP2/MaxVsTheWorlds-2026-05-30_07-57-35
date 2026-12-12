using System.Collections.Generic;
using UnityEngine;
using MaxWorlds.Bosses;
using MaxWorlds.Core;
using MaxWorlds.Enemies;
using MaxWorlds.Feel;

namespace MaxWorlds.Weapons
{
    /// <summary>
    /// MV-1604: ZERO POINT's numbers. Every stat reads its RIG track level fresh, and each has a
    /// <see cref="DevTuning"/> override like the other abilities.
    /// </summary>
    public static class ZeroPointTuning
    {
        public const string NodeId = "e_zp";
        public const string PowerNodeId = "e_zpp";
        public const string RadiusNodeId = "e_zpr";
        public const string RechargeNodeId = "e_zpc";

        public const float RaiseEnd = 0.30f;
        public const float DrawEnd = 1.00f;     // = the slam point is sampled here
        public const float SlamEnd = 1.12f;     // Max is free again here
        public const float WaveEnd = 1.82f;
        public const float SettleEnd = 2.10f;   // recharge starts here

        /// <summary>Highest vertical gap, metres, between Max and a robot that the ring still reaches.</summary>
        public const float MaxHeightDifference = 1.5f;

        public static float Radius(int radiusLevel) => 6f + 1f * radiusLevel;
        public static float DamagePct(int powerLevel) => 0.25f + 0.10f * powerLevel;
        public static float StunSeconds(int powerLevel) => 2.5f + 0.5f * powerLevel;
        public static float BossDamagePct(int powerLevel) => 0.04f + 0.01f * powerLevel;
        public static float RechargeSeconds(int rechargeLevel) => 20f - 2f * rechargeLevel;

        public static float Radius() => DevTuning.Or(DevTuning.ZeroPointRadius, Radius(RigState.Level(RadiusNodeId)));
        public static float DamagePct() => DevTuning.Or(DevTuning.ZeroPointDamagePct, DamagePct(RigState.Level(PowerNodeId)));
        public static float StunSeconds() => DevTuning.Or(DevTuning.ZeroPointStunSeconds, StunSeconds(RigState.Level(PowerNodeId)));
        public static float BossDamagePct() => BossDamagePct(RigState.Level(PowerNodeId));
        public static float RechargeSeconds() => DevTuning.Or(DevTuning.ZeroPointRechargeSeconds, RechargeSeconds(RigState.Level(RechargeNodeId)));
    }

    /// <summary>The five timed steps of ZERO POINT, in <see cref="ZeroPointSequence.Step"/> order.</summary>
    public enum ZeroPointStep { Raise, Draw, Slam, Wave, Settle, Done }

    /// <summary>
    /// MV-1604: one ZERO POINT run - time (an <see cref="AnimSequence"/>), the ring front and who it has
    /// hit. Plain class, no scene dependency, driven by an explicit dt so it is EditMode-testable. Owns no
    /// Transform, material or sound: the VFX ticket reads <see cref="CurrentStep"/>/<see cref="StepProgress"/>.
    /// </summary>
    public sealed class ZeroPointSequence
    {
        private readonly AnimSequence _seq;
        private readonly HashSet<int> _hit = new HashSet<int>();
        private readonly float _radius, _damagePct, _stunSeconds, _bossDamagePct;
        private float _time;
        private bool _slamSampled;
        private Vector3 _slamPoint;
        private readonly System.Func<Vector3> _maxPosition;

        public ZeroPointSequence(System.Func<Vector3> maxPosition)
        {
            _maxPosition = maxPosition;
            _radius = ZeroPointTuning.Radius();
            _damagePct = ZeroPointTuning.DamagePct();
            _stunSeconds = ZeroPointTuning.StunSeconds();
            _bossDamagePct = ZeroPointTuning.BossDamagePct();
            _seq = new AnimSequence(new[]
            {
                new AnimStep(0f, ZeroPointTuning.RaiseEnd, AnimEase.Linear),
                new AnimStep(ZeroPointTuning.RaiseEnd, ZeroPointTuning.DrawEnd - ZeroPointTuning.RaiseEnd, AnimEase.Linear),
                new AnimStep(ZeroPointTuning.DrawEnd, ZeroPointTuning.SlamEnd - ZeroPointTuning.DrawEnd, AnimEase.Linear),
                new AnimStep(ZeroPointTuning.SlamEnd, ZeroPointTuning.WaveEnd - ZeroPointTuning.SlamEnd, AnimEase.Linear),
                new AnimStep(ZeroPointTuning.WaveEnd, ZeroPointTuning.SettleEnd - ZeroPointTuning.WaveEnd, AnimEase.Linear),
            });
        }

        public float Time => _time;
        public bool IsComplete => _seq.IsComplete;
        public float Radius => _radius;
        /// <summary>True while Max is locked: from 0.00 until the slam ends at 1.12.</summary>
        public bool LocksMax => _time < ZeroPointTuning.SlamEnd;
        public Vector3 SlamPoint => _slamPoint;

        public ZeroPointStep CurrentStep =>
            _time < ZeroPointTuning.RaiseEnd ? ZeroPointStep.Raise :
            _time < ZeroPointTuning.DrawEnd ? ZeroPointStep.Draw :
            _time < ZeroPointTuning.SlamEnd ? ZeroPointStep.Slam :
            _time < ZeroPointTuning.WaveEnd ? ZeroPointStep.Wave :
            _time < ZeroPointTuning.SettleEnd ? ZeroPointStep.Settle : ZeroPointStep.Done;

        /// <summary>0..1 through the current step (linear).</summary>
        public float StepProgress => CurrentStep == ZeroPointStep.Done ? 1f : _seq.Progress((int)CurrentStep);

        /// <summary>Ring front radius now, metres: 0 until the wave starts, R at its end.</summary>
        public float FrontRadius => _radius * _seq.Progress((int)ZeroPointStep.Wave);

        public void Tick(float dt)
        {
            _seq.Tick(dt);
            _time += dt;
            if (!_slamSampled && _time >= ZeroPointTuning.DrawEnd)
            {
                _slamSampled = true;
                _slamPoint = _maxPosition();
            }
            if (_time >= ZeroPointTuning.SlamEnd && _slamSampled) ApplyRing(FrontRadius);
        }

        private void ApplyRing(float front)
        {
            float frontSq = front * front;
            IReadOnlyList<RobotEnemy> active = RobotEnemy.Active;
            for (int i = 0; i < active.Count; i++)
            {
                RobotEnemy r = active[i];
                if (r == null || !r.IsAlive || r.Team != Team.Enemy || r.IsTrapHeld) continue;
                if (_hit.Contains(r.GetInstanceID())) continue;
                if (!InReach(r.transform.position, frontSq)) continue;
                _hit.Add(r.GetInstanceID());

                float damage = _damagePct * r.MaxHealth;
                // Direction up: never counts as a front-arc hit, so a Shielded elite's plate does not block.
                if (damage > 0f) r.TakeDamage(new DamageInfo(damage, _slamPoint, Vector3.up, Team.Player, source: DamageSource.Ability));
                r.StunZeroPoint(_stunSeconds);
            }

            if (_time >= ZeroPointTuning.SlamEnd && !_bossesCollected) CollectBosses();
            for (int i = 0; i < _bosses.Count; i++)
            {
                MonoBehaviour b = _bosses[i];
                if (b == null) continue;
                var d = (IDamageable)b;
                if (!d.IsAlive || _hit.Contains(b.GetInstanceID())) continue;
                if (!InReach(b.transform.position, frontSq)) continue;
                _hit.Add(b.GetInstanceID());
                float max = ((IBossMaxHealth)b).MaxHealthPoints;
                if (max > 0f) d.TakeDamage(new DamageInfo(_bossDamagePct * max, _slamPoint, Vector3.up, Team.Player, source: DamageSource.Ability));
            }
        }

        private readonly List<MonoBehaviour> _bosses = new List<MonoBehaviour>();
        private bool _bossesCollected;

        private void CollectBosses()
        {
            _bossesCollected = true;
            foreach (var b in Object.FindObjectsByType<BigBermudaBoss>(FindObjectsSortMode.None)) _bosses.Add(b);
            foreach (var b in Object.FindObjectsByType<GridlockBoss>(FindObjectsSortMode.None)) _bosses.Add(b);
            foreach (var b in Object.FindObjectsByType<HelmsmanBoss>(FindObjectsSortMode.None)) _bosses.Add(b);
            foreach (var b in Object.FindObjectsByType<SludgequeenBoss>(FindObjectsSortMode.None)) _bosses.Add(b);
        }

        private bool InReach(Vector3 p, float frontSq)
        {
            if (Mathf.Abs(p.y - _slamPoint.y) > ZeroPointTuning.MaxHeightDifference) return false;
            float dx = p.x - _slamPoint.x, dz = p.z - _slamPoint.z;
            return dx * dx + dz * dz <= frontSq;
        }
    }
}
