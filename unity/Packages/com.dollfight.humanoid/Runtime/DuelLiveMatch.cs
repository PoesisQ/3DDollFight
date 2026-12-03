using System;
using UnityEngine;

namespace DollFight
{
    sealed class DuelLiveMatch : IDisposable
    {
        readonly DollFightDemo demo;
        readonly int[] liveFrames = { -1, -1 };
        readonly DuelLivePose[] poses = new DuelLivePose[2];
        readonly bool[] returnPending = new bool[2];
        readonly Vector3[] returnPositions = new Vector3[2];
        readonly DuelSkillAnimation animation = new DuelSkillAnimation();
        readonly DuelUltimateStage ultimateStage;
        readonly NormalHit[] hits = new NormalHit[2];
        Vector3? previousSkillFist;
        int nextContact;
        public DuelLiveCombat Combat { get; } = new DuelLiveCombat();
        public bool Cinematic => animation.Cinematic;
        public bool UltimateCinematic => animation.Ultimate;
        public string UltimateName => animation.Ultimate ? animation.UltimateName : null;
        public bool TrackingBoth { get; private set; }
        bool started, ultimateImpact;

        struct NormalHit
        {
            public int limb;
            public Vector3 point;
        }

        public DuelLiveMatch(DollFightDemo demo)
        {
            this.demo = demo;
            ultimateStage = new DuelUltimateStage(demo.transform);
        }

        public bool ControlsPose(int player) => animation.Owns(player);
        public bool HoldsPose(int player) => ControlsPose(player) || returnPending[player];
        public bool TakeReturnPosition(int player, out Vector3 hip)
        {
            hip = returnPositions[player];
            bool available = returnPending[player];
            returnPending[player] = false;
            return available;
        }

        public void ReportPose(int player, DuelLivePose pose)
        {
            liveFrames[player] = Time.frameCount;
            poses[player] = pose;
        }

        public void Reset()
        {
            ultimateStage.End();
            animation.Clear(demo.MainCamera);
            Combat.Reset();
            returnPending[0] = returnPending[1] = false;
            started = false;
            previousSkillFist = null;
            demo.Feedback.ResetAt(0, null);
        }

        public void ProcessPoses(float delta, bool playing)
        {
            if (playing && started) Combat.Advance(delta, demo.RegulationDuration);
            ultimateStage.SyncAudio(playing, demo.Feedback);
            if (animation.Cinematic) animation.PoseCinematic(Combat.Clock);
            else if (animation.Attacker >= 0) animation.PoseLunge(demo.Actors[1 - animation.Attacker], Combat.Clock);
        }

        public void Settle(DuelCollisionRig rig, bool playing)
        {
            TrackingBoth = liveFrames[0] == Time.frameCount && liveFrames[1] == Time.frameCount;
            if (!playing || Combat.Finished) return;
            if (animation.Attacker >= 0)
            {
                ResolveSkill(rig);
                return;
            }
            if (!TrackingBoth)
            {
                Combat.ResetInput();
                return;
            }
            started = true;
            for (int i = 0; i < 2; i++)
            {
                if (!Combat.TrySkillGesture(i, poses[i].Gesture)) continue;
                animation.BeginLunge(demo.Actors, i, Combat.ActiveSkill, Combat.Clock);
                previousSkillFist = null;
                return;
            }
            for (int i = 0; i < 2; i++) hits[i] = FindHit(rig, i);
            for (int i = 0; i < 2; i++)
            {
                int limb = hits[i].limb;
                if (limb < 0) continue;
                bool kick = limb >= 2;
                float damage = Combat.NormalContact(i, kick, poses[1 - i].Guarding, out bool guarded);
                string side = (limb & 1) == 0 ? "left_" : "right_";
                Present(i, side + (kick ? "kick" : "straight"), kick ? "踢击" : "拳击", guarded ? "block" : "hit",
                    damage, hits[i].point);
            }
            Combat.CheckKnockout();
        }

        NormalHit FindHit(DuelCollisionRig rig, int player)
        {
            var pose = poses[player];
            var hit = new NormalHit { limb = -1 };
            for (int limb = 0; limb < 4; limb++)
            {
                bool active = Combat.StrikeActive(player, limb, pose.Extension[limb],
                    pose.Guarding || pose.Gesture != DuelSkill.None);
                if (!active || hit.limb >= 0) continue;
                var kind = limb < 2 ? DuelVolumeKind.Punch : DuelVolumeKind.Kick;
                if (!rig.TryHit(player, kind, (limb & 1) == 0, out var target)) continue;
                Combat.SpendStrike(player, limb);
                hit = new NormalHit { limb = limb, point = (target.A + target.B) * .5f };
            }
            return hit;
        }

        void ResolveSkill(DuelCollisionRig rig)
        {
            int attacker = animation.Attacker;
            if (animation.Cinematic)
            {
                if (animation.Ultimate)
                {
                    if (!ultimateImpact && animation.Age(Combat.Clock) >= animation.ImpactAt)
                    {
                        ultimateImpact = true;
                        Vector3 point = animation.UltimateContactPoint;
                        ultimateStage.RecordImpact(point);
                        Present(attacker, "ultimate", animation.UltimateName, "hit", Combat.FinishSkillDamage(), point);
                    }
                }
                else
                {
                    while (animation.TakeBeat(Combat.Clock, out int beat))
                    {
                        bool final = DuelSkillAnimation.IsFinisher(beat);
                        float damage = final ? Combat.FinishSkillDamage() : 0;
                        Present(attacker, final ? "right_kick" : "combo_punch", "裂影连击", "hit", damage,
                            animation.ContactPoint(beat), beat + 1);
                    }
                }
                if (animation.Age(Combat.Clock) >= animation.Duration) ReleaseSkill();
                return;
            }
            bool inWindow = TrackingBoth && animation.IsContactWindow(Combat.Clock);
            if (inWindow && rig.TryHit(attacker, DuelVolumeKind.Punch, false, previousSkillFist, out var target))
            {
                bool combo = Combat.ActiveSkill == DuelSkill.Combo;
                DuelSkillContact contact = Combat.ResolveSkillContact(poses[1 - attacker].Guarding);
                Vector3 point = (target.A + target.B) * .5f;
                if (contact == DuelSkillContact.Block)
                {
                    Present(attacker, "super_punch", "大招被格挡", "block", 0, point);
                    ReleaseSkill();
                }
                else if (combo)
                {
                    if (contact == DuelSkillContact.GuardBreak)
                        Present(attacker, "combo_punch", "裂影连击 · 破盾", "guard_break", 0, point);
                    animation.BeginCinematic(demo.Actors, Combat.Clock, demo.MainCamera);
                }
                else if (contact == DuelSkillContact.Hit)
                {
                    ultimateImpact = false;
                    animation.BeginCinematic(demo.Actors, Combat.Clock, demo.MainCamera);
                    ultimateStage.Begin(demo.MainCamera, demo.Actors, animation.Style, attacker,
                        animation.Center, animation.Direction, animation.ImpactAt, demo.Feedback);
                }
                return;
            }
            previousSkillFist = inWindow ? rig.Fist(attacker, false) : null;
            if (animation.Age(Combat.Clock) >= DuelSkillAnimation.LungeDuration) ReleaseSkill();
        }

        void ReleaseSkill()
        {
            for (int i = 0; i < 2; i++)
            {
                if (!ControlsPose(i)) continue;
                returnPositions[i] = demo.Actors[i].Bones[0].position;
                returnPending[i] = true;
            }
            ultimateStage.End();
            animation.Clear(demo.MainCamera);
            Combat.EndSkill();
            Combat.CheckKnockout();
        }

        public void PositionCamera()
        {
            if (Cinematic) animation.PositionCamera(demo.MainCamera, Combat.Clock);
            if (UltimateCinematic) ultimateStage.Draw(animation.Age(Combat.Clock), demo.Actors);
        }

        public void PauseAudio() => ultimateStage.SyncAudio(false, demo.Feedback);
        public void Dispose() => ultimateStage.Dispose();

        void Present(int attacker, string action, string label, string outcome, float damage, Vector3 point, int combo = 0)
        {
            demo.Feedback.PresentLiveContact(new DuelContact
            {
                id = "live-" + (++nextContact),
                time = Combat.Clock, round = 1, attacker = attacker, defender = 1 - attacker,
                action = action, label = label, outcome = outcome, damage = damage,
                comboCount = combo, position = HumanoidReplay.StageToUnity(point)
            });
        }
    }
}
