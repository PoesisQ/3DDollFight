using UnityEngine;

namespace DollFight
{
    public enum DuelSkill { None, Combo, Super }
    public enum DuelSkillContact { None, Hit, GuardBreak, Block }

    public sealed partial class LiveCombat
    {
        public const int FullPower = 5, ComboCost = 3, SuperCost = 5;
        public const int ComboDamage = 18, SuperDamage = 35;
        const float ComboCooldown = 5, SuperBlockCooldown = 8;

        public int SkillAttacker { get; private set; } = -1;
        public DuelSkill ActiveSkill { get; private set; }
        bool skillConfirmed, skillDamageApplied;

        void Charge(int player) => Fighters[player].power = Mathf.Min(FullPower, Fighters[player].power + 1);

        public bool TryStartSkill(int player, DuelSkill skill, float now)
        {
            if (ActiveSkill != DuelSkill.None || (uint)player > 1 ||
                skill != DuelSkill.Combo && skill != DuelSkill.Super) return false;
            var fighter = Fighters[player];
            if (fighter.hp <= 0 || Fighters[1 - player].hp <= 0 || fighter.Weakened(now)) return false;
            int cost = skill == DuelSkill.Combo ? ComboCost : SuperCost;
            if (skill == DuelSkill.Combo ? now < fighter.comboReadyAt : now < fighter.ultimateReadyAt) return false;
            if (!SkillTestMode)
            {
                if (fighter.power < cost || skill == DuelSkill.Super && fighter.ultimateUsed) return false;
                fighter.power -= cost;
            }
            SkillAttacker = player;
            ActiveSkill = skill;
            strikes.RemoveAll(strike => strike.command.player == player);
            return true;
        }

        internal DuelSkillContact SweepSkill(LiveCombatFrame sourceFrom, LiveCombatFrame source,
            LiveCombatFrame targetFrom, LiveCombatFrame target, float start, float end,
            float contactStart, float contactEnd, bool legs,
            out Vector3 point, out string zone)
        {
            point = default;
            zone = "";
            float first = Mathf.Max(start, contactStart), last = Mathf.Min(end, contactEnd);
            if (ActiveSkill == DuelSkill.None || skillConfirmed || first > last) return DuelSkillContact.None;
            float travel = LiveCombatGeometry.MaxTravel(sourceFrom, source) + LiveCombatGeometry.MaxTravel(targetFrom, target);
            // Keep the spatial density of the full-frame sweep even when only part of it is active.
            int steps = Mathf.Max(1, Mathf.Max(Mathf.CeilToInt(travel / SweepStep), Mathf.CeilToInt((last - first) / TradeWindow)));
            for (int sample = 0; sample <= steps; sample++)
            {
                float time = Mathf.Lerp(first, last, (float)sample / steps);
                float alpha = start < end ? Mathf.Clamp01((time - start) / (end - start)) : 1f;
                sampled[0].Interpolate(sourceFrom, source, alpha);
                sampled[1].Interpolate(targetFrom, target, alpha);
                int guardMask = Fighters[1 - SkillAttacker].Weakened(time) ? 0 : target.guardMask | target.parryMask;
                bool guard = guardMask != 0 && LiveCombatGeometry.GuardContact(sampled[0], 1, false, false, false,
                    sampled[1], guardMask, out _, out point);
                if (guard && !Obstructed(sampled[0], point))
                {
                    zone = "guard";
                    return ResolveSkillContact(true, time);
                }
                if (LiveCombatGeometry.HurtContact(sampled[0], 1, false, false, false, sampled[1], legs, out _, out zone, out point) &&
                    !Obstructed(sampled[0], point))
                {
                    if (zone == "head") Fighters[SkillAttacker].MatchStats.headshots++;
                    return ResolveSkillContact(false, time);
                }
            }
            return DuelSkillContact.None;
        }

        public DuelSkillContact ResolveSkillContact(bool guarded, float now)
        {
            if (ActiveSkill == DuelSkill.None || skillConfirmed) return DuelSkillContact.None;
            if (guarded && ActiveSkill == DuelSkill.Super)
            {
                var attacker = Fighters[SkillAttacker];
                attacker.power = Mathf.Min(FullPower, attacker.power + SuperCost);
                attacker.ultimateReadyAt = now + SuperBlockCooldown;
                Charge(1 - SkillAttacker);
                ClearSkill();
                return DuelSkillContact.Block;
            }
            skillConfirmed = true;
            if (guarded)
            {
                Fighters[SkillAttacker].MatchStats.guardBreaks++;
                Stagger(1 - SkillAttacker, now, 2);
            }
            return guarded ? DuelSkillContact.GuardBreak : DuelSkillContact.Hit;
        }

        public int FinishSkillDamage(float now)
        {
            if (!skillConfirmed || skillDamageApplied) return 0;
            skillDamageApplied = true;
            int defender = 1 - SkillAttacker;
            int damage = DealDamage(SkillAttacker, ActiveSkill == DuelSkill.Super ? SuperDamage : ComboDamage);
            if (damage > 0)
            {
                Stagger(defender, now, .42f);
                if (ActiveSkill == DuelSkill.Super && !SkillTestMode) Fighters[SkillAttacker].ultimateUsed = true;
            }
            return damage;
        }

        public void EndSkill(float now)
        {
            if (ActiveSkill == DuelSkill.Combo) Fighters[SkillAttacker].comboReadyAt = now + ComboCooldown;
            ClearSkill();
        }

        void ClearSkill()
        {
            ActiveSkill = DuelSkill.None;
            SkillAttacker = -1;
            skillConfirmed = skillDamageApplied = false;
        }
    }
}
