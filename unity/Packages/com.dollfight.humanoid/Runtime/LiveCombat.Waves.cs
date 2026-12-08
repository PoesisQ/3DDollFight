using System.Collections.Generic;
using UnityEngine;

namespace DollFight
{
    public sealed class LiveEnergyWave
    {
        public Vector3 Position { get; internal set; }
        public Vector3 Velocity { get; internal set; }
        public float Radius { get; internal set; }
        public int Owner { get; internal set; }
        internal float launchTime, lastTime;
        internal bool launched, continuous;
    }

    public sealed partial class LiveCombat
    {
        const float WaveSpeed = 3.2f, WaveLifetime = 2.5f;
        readonly List<LiveEnergyWave> waves = new List<LiveEnergyWave>(4);
        readonly float[] nextContinuousWave = new float[2];
        public IReadOnlyList<LiveEnergyWave> Waves => waves;
        internal void ClearWaves() => waves.Clear();

        public bool TrySubmitContinuousWave(int player, Vector3 chest, Vector3 direction, float time)
        {
            if ((uint)player > 1 || !float.IsFinite(time) || time < nextContinuousWave[player] ||
                ActiveSkill != DuelSkill.None || Fighters[player].Weakened(time) ||
                Fighters[player].hp <= 0 || Fighters[1 - player].hp <= 0) return false;
            var origin = chest + direction.normalized * .2f;
            if (!SubmitWave(player, origin, direction, .10f, time, continuous: true)) return false;
            nextContinuousWave[player] = time + 1;
            return true;
        }

        // The pose and radius belong to the release sample. Interruptions
        // and all subsequent contacts resolve on the same clock as melee.
        public bool SubmitWave(int player, Vector3 origin, Vector3 direction, float radius, float time) =>
            SubmitWave(player, origin, direction, radius, time, continuous: false);

        bool SubmitWave(int player, Vector3 origin, Vector3 direction, float radius, float time, bool continuous)
        {
            if ((uint)player > 1 || !float.IsFinite(time) || !float.IsFinite(origin.sqrMagnitude) ||
                !float.IsFinite(direction.sqrMagnitude) || direction.sqrMagnitude < .01f ||
                !float.IsFinite(radius) || radius <= 0) return false;
            waves.Add(new LiveEnergyWave { Position = origin, Velocity = WaveSpeed * direction.normalized,
                Radius = Mathf.Clamp(radius, .025f, .22f), Owner = player, launchTime = time, lastTime = time, continuous = continuous });
            return true;
        }

        void SampleWaves(float time, bool legs)
        {
            for (int i = waves.Count - 1; i >= 0; i--)
            {
                var wave = waves[i];
                if (time < wave.launchTime) continue;
                if (!wave.launched)
                {
                    var fighter = Fighters[wave.Owner];
                    if (fighter.Weakened(time) || ActiveSkill != DuelSkill.None)
                    { waves.RemoveAt(i); continue; }
                    wave.launched = true;
                    if (Cover != null && Cover.StopsWave(wave.Owner, sampled[wave.Owner].bones[2], wave.Position, wave.Radius, true))
                    { waves.RemoveAt(i); continue; }
                }
                if (time > wave.launchTime + WaveLifetime) { waves.RemoveAt(i); continue; }
                Vector3 next = wave.Position + wave.Velocity * (time - wave.lastTime);
                if (Cover != null && Cover.StopsWave(wave.Owner, wave.Position, next, wave.Radius, false))
                { waves.RemoveAt(i); continue; }
                wave.Position = next;
                wave.lastTime = time;
                int defender = 1 - wave.Owner;
                var target = sampled[defender];
                if (!Fighters[defender].Weakened(time) && LiveCombatGeometry.ShieldContact(target, wave.Position,
                    wave.Radius, wave.Velocity.normalized, false, out int side, out var point))
                {
                    QueueWave(wave, Result.Reflect, time, point, "shield", side, -1);
                    Vector3 normal = target.shieldNormal[side];
                    wave.Velocity = Vector3.Reflect(wave.Velocity, normal);
                    wave.Owner = defender;
                }
                else if (LiveCombatGeometry.WaveHurt(target, wave.Position, wave.Radius, legs,
                    out point, out var zone, out int leg))
                {
                    QueueWave(wave, Result.Hit, time, point, zone, -1, leg);
                    waves.RemoveAt(i);
                }
            }
        }

        void QueueWave(LiveEnergyWave wave, Result result, float time, Vector3 point, string zone, int side, int leg)
        {
            var fighter = Fighters[wave.Owner];
            fighter.RefreshBuff(time);
            pending.Add(new Contact {
                source = new Command { player = wave.Owner, side = -1, move = LiveMove.EnergyWave },
                move = LiveMove.EnergyWave, result = result, time = time, point = point, zone = zone,
                guardSide = side, legSide = leg, round = round, stateMultiplier = fighter.buffMultiplier,
                buffed = fighter.buffMultiplier > 1, suddenDeath = suddenDeath
            });
        }
    }
}
