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
        internal bool launched;
    }

    public sealed partial class LiveCombat
    {
        const float WaveSpeed = 3.2f, WaveLifetime = 2.5f;
        readonly List<LiveEnergyWave> waves = new List<LiveEnergyWave>(4);
        public IReadOnlyList<LiveEnergyWave> Waves => waves;
        internal void ClearWaves() => waves.Clear();

        // The pose and radius belong to the release sample. Stance, interruptions
        // and all subsequent contacts resolve on the same clock as melee.
        public void SubmitWave(int player, Vector3 origin, Vector3 direction, float radius, float time)
        {
            if ((uint)player > 1 || !float.IsFinite(time) || !float.IsFinite(origin.sqrMagnitude) ||
                !float.IsFinite(direction.sqrMagnitude) || direction.sqrMagnitude < .01f ||
                !float.IsFinite(radius) || radius <= 0) return;
            waves.Add(new LiveEnergyWave { Position = origin, Velocity = WaveSpeed * direction.normalized,
                Radius = Mathf.Clamp(radius, .025f, .22f), Owner = player, launchTime = time, lastTime = time });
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
                    int cost = LiveCombatMoves.Get(LiveMove.EnergyWave).cost;
                    if (fighter.Weakened(time) || ActiveSkill != DuelSkill.None || fighter.stance < cost)
                    { waves.RemoveAt(i); continue; }
                    fighter.stance -= cost;
                    fighter.lastAttack = time;
                    if (fighter.stance == 0) Burnout(wave.Owner, time);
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
