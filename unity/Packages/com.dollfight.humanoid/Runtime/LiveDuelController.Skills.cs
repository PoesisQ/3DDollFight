using UnityEngine;

namespace DollFight
{
    public sealed partial class LiveDuelController
    {
        readonly DuelSkillAnimation skillAnimation = new DuelSkillAnimation();
        readonly LiveCombatFrame[] previousSkillPose = { new LiveCombatFrame(), new LiveCombatFrame() };
        DuelUltimateStage ultimateStage;
        float skillClock, lastSkillSample;
        bool sweepingSkill, skillScored, ultimateImpact;
        int skillEvent;

        public bool Cinematic => skillAnimation.Cinematic;
        public string ActiveUltimate => skillAnimation.Ultimate ? skillAnimation.UltimateName : null;

        void StartSkill(int player, DuelSkill skill)
        {
            if (!combat.TryStartSkill(player, skill, Rounds.Elapsed)) return;
            skillAnimation.BeginLunge(demo.Actors, player, skill, Rounds.Elapsed);
            sweepingSkill = false;
        }

        void ResolveSkillLunge(float end)
        {
            int attacker = skillAnimation.Attacker, defender = 1 - attacker;
            if (combat.Fighters[attacker].hp == 0 || combat.Fighters[defender].hp == 0 ||
                combat.Fighters[attacker].Weakened(end))
            {
                ReleaseSkill(end);
                return;
            }

            if (skillAnimation.IsContactWindow(end))
            {
                if (!sweepingSkill)
                {
                    previousSkillPose[0].CopyPose(poses[0]);
                    previousSkillPose[1].CopyPose(poses[1]);
                    lastSkillSample = end;
                    sweepingSkill = true;
                }
                DuelSkillContact result = combat.SweepSkill(previousSkillPose[attacker], poses[attacker],
                    previousSkillPose[defender], poses[defender], lastSkillSample, end,
                    !Rounds.Frame.upperBody, out Vector3 point, out _);
                if (result == DuelSkillContact.Block)
                {
                    EmitSkill(attacker, "super_punch", "大招被格挡", "block", 0, point, end);
                    ReleaseSkill(end);
                    return;
                }
                if (result == DuelSkillContact.Hit || result == DuelSkillContact.GuardBreak)
                {
                    if (result == DuelSkillContact.GuardBreak)
                        EmitSkill(attacker, "combo_punch", "裂影连击 · 破盾", "guard_break", 0, point, end);
                    arena.LandLunge(attacker, demo.Actors[attacker].Bones[0].position.x);
                    BeginPerformance(end);
                    return;
                }
                previousSkillPose[0].CopyPose(poses[0]);
                previousSkillPose[1].CopyPose(poses[1]);
                lastSkillSample = end;
            }

            if (skillAnimation.Age(end) >= DuelSkillAnimation.LungeDuration) ReleaseSkill(end);
        }

        void BeginPerformance(float end)
        {
            skillClock = end;
            skillScored = ultimateImpact = false;
            demo.Feedback.RestoreCamera(demo.MainCamera);
            skillAnimation.BeginCinematic(demo.Actors, end, demo.MainCamera);
            foreach (var reaction in reactions) reaction.Clear();
            if (skillAnimation.Ultimate)
                ultimateStage.Begin(demo.MainCamera, demo.Actors, skillAnimation.Style, skillAnimation.Attacker,
                    skillAnimation.Center, skillAnimation.Direction, skillAnimation.ImpactAt, demo.Feedback);
        }

        void PresentSkill(float delta)
        {
            ultimateStage.SyncAudio(!Paused, demo.Feedback);
            if (!Paused) skillClock += delta;
            skillAnimation.PoseCinematic(skillClock);
            float age = skillAnimation.Age(skillClock);
            if (!Paused) ProcessSkillImpacts(age);
            if (age >= skillAnimation.Duration)
            {
                int attacker = skillAnimation.Attacker;
                arena.PushBack(1 - attacker, skillAnimation.Ultimate ? .52f : .66f);
                ReleaseSkill();
                for (int player = 0; player < 2; player++) SetHorizontal(player);
                Rounds.AdvanceFight(0, skillScored && attacker == 0, skillScored && attacker == 1, false, false);
                if (!Rounds.Fighting) Rounds.Frame.intent = Rounds.Frame.roundLabel;
            }
            else
            {
                skillAnimation.PositionCamera(demo.MainCamera, skillClock);
                if (skillAnimation.Ultimate) ultimateStage.Draw(age, demo.Actors);
            }
            CopyVitals(Rounds.Elapsed);
            demo.PresentLiveFrame();
            foreach (var input in inputs) input?.UpdateCombatView();
        }

        void ProcessSkillImpacts(float age)
        {
            int attacker = skillAnimation.Attacker;
            float now = Rounds.Elapsed;
            if (skillAnimation.Ultimate)
            {
                if (ultimateImpact || age < skillAnimation.ImpactAt) return;
                ultimateImpact = true;
                Vector3 point = skillAnimation.UltimateContactPoint;
                ultimateStage.RecordImpact(point);
                int damage = combat.FinishSkillDamage(now);
                skillScored = damage > 0;
                EmitSkill(attacker, "ultimate", skillAnimation.UltimateName, "hit", damage, point, now);
                return;
            }

            while (skillAnimation.TakeBeat(skillClock, out int beat))
            {
                bool finish = DuelSkillAnimation.IsFinisher(beat);
                int damage = finish ? combat.FinishSkillDamage(now) : 0;
                skillScored |= damage > 0;
                EmitSkill(attacker, finish ? "combo_kick" : "combo_punch", "裂影连击", "hit",
                    damage, skillAnimation.ContactPoint(beat), now);
            }
        }

        void EmitSkill(int attacker, string action, string label, string outcome, int damage, Vector3 worldPoint, float now)
        {
            var frame = Rounds.Frame;
            frame.lastContact = outcome;
            frame.lastContactTime = now;
            demo.Feedback.EmitLive(new DuelContact
            {
                id = "skill-" + (++skillEvent), attacker = attacker, defender = 1 - attacker,
                action = action, label = label, outcome = outcome, damage = damage,
                time = now, round = frame.round, position = HumanoidReplay.StageToUnity(worldPoint)
            });
        }

        void ReleaseSkill(float? now = null)
        {
            if (skillAnimation.Attacker < 0) return;
            bool paired = skillAnimation.Cinematic;
            ultimateStage?.End();
            skillAnimation.Clear(demo != null ? demo.MainCamera : null);
            combat?.EndSkill(now ?? Rounds.Elapsed);
            if (!paired) return;
            combat?.ResetTracking();
            foreach (var input in inputs) input?.ResetSamples();
        }

        void OnDestroy()
        {
            ReleaseSkill();
            ultimateStage?.Dispose();
        }
    }
}
