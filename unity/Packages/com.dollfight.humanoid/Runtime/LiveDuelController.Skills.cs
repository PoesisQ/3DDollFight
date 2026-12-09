using UnityEngine;

namespace DollFight
{
    public sealed partial class LiveDuelController
    {
        readonly DuelSkillAnimation skillAnimation = new DuelSkillAnimation();
        readonly LiveCombatFrame[] previousSkillPose = { new LiveCombatFrame(), new LiveCombatFrame() };
        DuelUltimateStage ultimateStage;
        float skillClock, lastSkillSample;
        bool skillScored, ultimateImpact;
        int skillEvent;

        public bool Cinematic => skillAnimation.Cinematic;
        internal CharacterUltimate ActiveUltimateArt => skillAnimation.Ultimate ? skillAnimation.UltimateArt : null;
        public string ActiveUltimate => ActiveUltimateArt?.displayName;

        void StartSkill(int player, DuelSkill skill)
        {
            if (!combat.TryStartSkill(player, skill, Rounds.Elapsed)) return;
            skillAnimation.BeginLunge(demo.Actors, player, skill, demo.SelectedCharacter(player).ultimate, Rounds.Elapsed, arena.Cover);
            // poses still holds the preceding combat frame, before this frame's lunge is applied.
            RememberSkillPose(Rounds.Elapsed);
        }

        void RememberSkillPose(float time)
        {
            previousSkillPose[0].CopyPose(poses[0]);
            previousSkillPose[1].CopyPose(poses[1]);
            lastSkillSample = time;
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

            // A pause invalidates the preceding sensor sample. A current overlap still counts.
            if (float.IsNaN(lastSkillSample)) RememberSkillPose(end);
            if (skillAnimation.OverlapsContactWindow(lastSkillSample, end))
            {
                DuelSkillContact result = combat.SweepSkill(previousSkillPose[attacker], poses[attacker],
                    previousSkillPose[defender], poses[defender], lastSkillSample, end,
                    skillAnimation.ContactStart, skillAnimation.ContactEnd,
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
                    // A super borrows the fighters for its choreography and hands them back to these arena marks.
                    if (combat.ActiveSkill != DuelSkill.Super)
                        arena.LandLunge(attacker, demo.Actors[attacker].Bones[0].position.x);
                    BeginPerformance(end);
                    return;
                }
            }

            if (end >= skillAnimation.ContactEnd) ReleaseSkill(end);
            else RememberSkillPose(end);
        }

        void BeginPerformance(float end)
        {
            combat.ClearWaves();
            palmEffects?.Hide();
            skillClock = end;
            skillScored = ultimateImpact = false;
            demo.Feedback.RestoreCamera(demo.MainCamera);
            skillAnimation.BeginCinematic(demo.Actors, end, demo.MainCamera, arena);
            foreach (var reaction in reactions) reaction.Clear();
            if (skillAnimation.Ultimate)
                ultimateStage.Begin(demo.MainCamera, demo.Actors, skillAnimation.UltimateArt, skillAnimation.Attacker,
                    skillAnimation.Center, skillAnimation.Direction, skillAnimation.ImpactAt, demo.Feedback, skillAnimation.AlternateCut);
        }

        void PresentSkill(float delta)
        {
            ultimateStage.SyncAudio(!Paused, demo.Feedback);
            if (!Paused) skillClock += delta;
            skillAnimation.PoseCinematic(skillClock);
            float age = skillAnimation.Age(skillClock);
            if (!Paused)
            {
                if (skillAnimation.AlternateCut) ultimateStage.FollowScore(age);
                ProcessSkillImpacts(age);
            }
            int attacker = skillAnimation.Attacker;
            bool finished = age >= skillAnimation.Duration;
            if (finished)
            {
                if (!skillAnimation.Ultimate) arena.PushBack(1 - attacker, .66f, wallSplat: true);
                ReleaseSkill();
                for (int player = 0; player < 2; player++) SetHorizontal(player);
            }
            else
            {
                skillAnimation.PositionCamera(demo.MainCamera, skillClock);
                if (skillAnimation.Ultimate) ultimateStage.Draw(age, demo.Actors, skillAnimation);
            }
            CopyVitals(Rounds.Elapsed);
            if (finished)
            {
                Rounds.AdvanceFight(0, skillScored && attacker == 0, skillScored && attacker == 1, false, false);
                if (!Rounds.Fighting) Rounds.Frame.intent = Rounds.Frame.roundLabel;
            }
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
                EmitSkill(attacker, "ultimate", skillAnimation.UltimateArt.displayName, "hit", damage, point, now);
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
            }, ActiveUltimateArt?.color);
        }

        void ReleaseSkill(float? now = null)
        {
            if (skillAnimation.Attacker < 0) return;
            bool paired = skillAnimation.Cinematic;
            ultimateStage?.End();
            skillAnimation.Clear(demo != null ? demo.MainCamera : null);
            combat?.EndSkill(now ?? Rounds.Elapsed);
            if (!paired) return;
            RestorePracticeTargetPose();
            combat?.ResetTracking();
            foreach (var input in inputs) input?.ResetSamples();
        }

        void OnDestroy()
        {
            palmEffects?.Dispose();
            ReleaseSkill();
            ultimateStage?.Dispose();
        }
    }
}
