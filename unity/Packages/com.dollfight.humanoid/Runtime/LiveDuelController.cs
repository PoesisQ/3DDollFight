using UnityEngine;

namespace DollFight
{
    public interface ILiveDuelInput
    {
        bool Tracked { get; }
        int BindingVersion { get; }
        float SampleTime { get; }
        LiveSensorPose SensorPose { get; }
        LiveGestureInput Gestures { get; }
        Vector2 StationStep { get; }
        bool ReadSample(float now, bool weakened);
        void ResetSamples();
        void RecenterStation();
        void UpdateCombatView();
    }

    // Astra pose writers run at 12500, first-person mesh copies at 13000.
    [DefaultExecutionOrder(12700)]
    public sealed partial class LiveDuelController : MonoBehaviour
    {
        public LiveRounds Rounds { get; } = new LiveRounds();
        public bool SingleCamera { get; private set; }
        public bool Paused { get; private set; }
        public bool Party => party;
        public bool RingOut => ringOut;
        static bool party, ringOut = true;
        readonly ILiveDuelInput[] inputs = new ILiveDuelInput[2];
        readonly LiveCombatFrame[] poses = { new LiveCombatFrame(), new LiveCombatFrame() };
        readonly LiveHitPresentation[] reactions = new LiveHitPresentation[2];
        readonly int[] versions = { -1, -1 };
        readonly float[] lastLegSeen = new float[2];
        readonly bool[] fresh = new bool[2];
        readonly LiveArena arena = new LiveArena();
        DollFightDemo demo;
        LiveCombat combat;
        bool suspended;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetOptions() { party = false; ringOut = true; }

        float RoundOpeningGap => SingleCamera ? LiveArena.SingleCameraOpeningGap : LiveArena.OpeningGap;

        public void Attach(DollFightDemo owner, int slot, ILiveDuelInput input, bool dual)
        {
            demo = owner;
            inputs[slot] = input;
            SingleCamera = !dual;
            arena.Reset(RoundOpeningGap);
        }

        public void PlaceInitialRig(HumanoidReplay actor, int slot)
        {
            Transform[] bones = actor.Bones;
            Vector3 heading = Vector3.Cross(bones[8].position - bones[5].position, Vector3.up).normalized;
            Vector3 forward = slot == 0 ? Vector3.left : Vector3.right;
            bones[0].rotation = Quaternion.FromToRotation(heading, forward) * bones[0].rotation;
            var position = arena.Horizontal(slot);
            position.y = bones[0].position.y;
            if (actor.SoleContact != null) position.y += actor.transform.position.y - actor.SoleContact.LowestSole();
            bones[0].position = position;
            for (int side = 0; side < 2; side++)
            {
                int shoulder = side == 0 ? 5 : 8;
                float length = Vector3.Distance(bones[shoulder].position, bones[shoulder + 2].position);
                Vector3 outward = Vector3.Cross(Vector3.up, forward) * (side == 0 ? -1 : 1);
                var target = bones[shoulder].position + (.26f * forward + .14f * outward + .75f * Vector3.down) * length;
                HumanoidLimbIK.Solve(bones[shoulder], bones[shoulder + 1], bones[shoulder + 2], target);
            }
        }

        public void Initialize()
        {
            ultimateStage = new DuelUltimateStage(demo.transform);
            for (int i = 0; i < 2; i++)
            {
                var actor = demo.Actors[i];
                reactions[i] = actor.gameObject.AddComponent<LiveHitPresentation>();
                reactions[i].Initialize(actor, i, demo.lineShader);
            }
            Restart();
        }

        void RestorePracticeTargetPose()
        {
            if (!SingleCamera || demo == null) return;
            var target = demo.Actors[1];
            if (target == null || target.ModelRoot == null) return;
            // P2 has no sensor to replace the last frame of a paired performance.
            // Rebuild its standing pose at its current arena position, including knockback.
            target.RestoreBindPose();
            PlaceInitialRig(target, 1);
        }

        public void SetOptions(bool newParty, bool newRingOut)
        {
            if (party == newParty && ringOut == newRingOut) return;
            party = newParty; ringOut = newRingOut;
            demo.Restart();
        }

        public void Restart()
        {
            if (!demo.Ready) return;
            ReleaseSkill();
            combat = new LiveCombat(demo.SelectedCharacter(0).combatProfile, demo.SelectedCharacter(1).combatProfile);
            Rounds.Restart(Party);
            Paused = false;
            ResetRound();
            Rounds.Frame.intent = WaitingHint();
        }

        void ResetRound()
        {
            arena.Reset(RoundOpeningGap);
            combat.ResetRound(Rounds.Elapsed, Party);
            Rounds.Frame.distance = arena.Gap;
            Rounds.Frame.lastContactTime = -1;
            Rounds.Frame.hurtCapsules = Rounds.Frame.attackCapsules = null;
            for (int i = 0; i < 2; i++)
            {
                inputs[i]?.ResetSamples();
                reactions[i].Clear();
                SetHorizontal(i);
            }
            RestorePracticeTargetPose();
            demo.Feedback.ResetAt(0, null);
            CopyVitals();
            suspended = false;
        }

        public void RestorePose()
        {
            for (int i = 0; i < 2; i++) reactions[i]?.RestorePose();
        }

        public void SetPaused(bool paused)
        {
            Paused = paused;
            if (paused) Suspend();
        }

        void Suspend()
        {
            if (suspended || combat == null) return;
            combat.ResetTracking();
            lastSkillSample = float.NaN; // Never sweep through motion that occurred while the match was stopped.
            for (int i = 0; i < 2; i++) inputs[i]?.ResetSamples();
            suspended = true;
        }

        void LateUpdate()
        {
            if (combat == null || !demo.Ready) return;
            if (!demo.EnvironmentReady)
            {
                ReleaseSkill();
                Suspend();
                return;
            }
            if (demo.SelectionOpen)
            {
                ultimateStage.SyncAudio(false, demo.Feedback);
                Suspend();
                return;
            }
            float now = Time.unscaledTime, dt = Time.unscaledDeltaTime;
            bool tracking = IsTracked(0) && IsTracked(1);
            var frame = Rounds.Frame;
            demo.Feedback.TickLive(!Paused);
            if (Cinematic)
            {
                PresentSkill(dt);
                return;
            }
            if (Paused || (!tracking && !Rounds.Finished))
            {
                if (!Paused) ReleaseSkill(); // An unconfirmed lunge needs both live poses.
                else if (skillAnimation.Attacker >= 0)
                    skillAnimation.PoseLunge(demo.Actors[1 - skillAnimation.Attacker], Rounds.Elapsed);
                Suspend();
                frame.intent = Paused ? "对战暂停" : WaitingHint();
            }
            else if (!Rounds.Finished)
            {
                suspended = false;
                ReadInputs(now);
                if (frame.roundState == "waiting") Rounds.StartCountdown();
                if (frame.roundState == "finished")
                {
                    if (Rounds.AdvanceResult(dt))
                    {
                        Rounds.StartCountdown();
                        ResetRound();
                    }
                }
                else if (frame.roundState == "ready")
                {
                    frame.intent = "面向摄像头 · 回到舒适站位";
                    if (Rounds.AdvanceCountdown(dt))
                    {
                        for (int i = 0; i < 2; i++) inputs[i]?.RecenterStation();
                        arena.Reset(RoundOpeningGap);
                    }
                    for (int i = 0; i < 2; i++) { SetHorizontal(i); Capture(i, now); }
                    if (Rounds.Fighting) combat.Step(Rounds.Elapsed, poses[0], poses[1], !frame.upperBody, 1f, frame.round);
                }
                else Fight(dt, now);
            }
            if (demo.showHitboxes && frame.roundState != "waiting")
                combat.WriteGeometry(frame, poses[0], poses[1], !frame.upperBody,
                    skillAnimation.IsContactWindow(Rounds.Elapsed));
            frame.distance = arena.Gap;
            for (int i = 0; i < 2; i++)
            {
                var g = inputs[i]?.Gestures;
                var fighter = combat.Fighters[i];
                bool active = tracking && !Paused && Rounds.Fighting && fighter.staggerUntil <= Rounds.Elapsed &&
                    fighter.burnoutUntil <= Rounds.Elapsed;
                reactions[i].Present(active && g?.Chambering(0) == true, active && g?.Chambering(1) == true,
                    active && g?.PalmStartup == true, Rounds.Fighting && fighter.buffUntil > Rounds.Elapsed,
                    active && fighter.power == LiveCombat.FullPower && !fighter.ultimateUsed &&
                    fighter.ultimateReadyAt <= Rounds.Elapsed);
            }
            demo.PresentLiveFrame();
            for (int i = 0; i < 2; i++) inputs[i]?.UpdateCombatView();
        }

        bool IsTracked(int i) => (SingleCamera && i == 1) || inputs[i]?.Tracked == true;

        string WaitingHint()
        {
            if (!IsTracked(0) && !IsTracked(1)) return "等待双方进入摄像头并完成校准";
            return IsTracked(0) ? "等待 P2 追踪" : "等待 P1 追踪";
        }

        void ReadInputs(float now)
        {
            bool upper = false;
            for (int i = 0; i < 2; i++)
            {
                var input = inputs[i];
                fresh[i] = false;
                if (input == null) continue;
                if (versions[i] != input.BindingVersion)
                {
                    versions[i] = input.BindingVersion;
                    lastLegSeen[i] = now;
                    combat.ResetTracking();
                    lastSkillSample = float.NaN;
                }
                var f = combat.Fighters[i];
                fresh[i] = input.ReadSample(now, f.staggerUntil > Rounds.Elapsed || f.burnoutUntil > Rounds.Elapsed);
                var visible = input.SensorPose.visible;
                if (fresh[i] && (visible[12] || visible[13] || visible[16] || visible[17])) lastLegSeen[i] = now;
                upper |= now - lastLegSeen[i] >= 3;
            }
            Rounds.Frame.upperBody = upper;
        }

        void SetHorizontal(int slot)
        {
            var hip = demo.Actors[slot].Bones[0];
            var world = arena.Horizontal(slot);
            world.y = hip.position.y;
            hip.position = world;
        }

        void Capture(int i, float now, float fraction = 1, bool preserveInput = false)
        {
            var pose = poses[i];
            var bones = demo.Actors[i].Bones;
            for (int b = 0; b < bones.Length; b++)
                pose.bones[b] = fraction >= 1 ? bones[b].position : Vector3.Lerp(pose.bones[b], bones[b].position, fraction);
            var input = inputs[i];
            if (input == null) return; // A single camera supplies P1 and a standing target.
            if (preserveInput) return;
            System.Array.Copy(input.SensorPose.visible, pose.visible, pose.visible.Length);
            pose.visible[14] = pose.visible[13];
            pose.visible[18] = pose.visible[17];
            var g = input.Gestures;
            float window = .25f + demo.SelectedCharacter(i).combatProfile.parryBonus;
            pose.guardMask = (g.Guard(0) ? 1 : 0) | (g.Guard(1) ? 2 : 0);
            pose.parryMask = (g.Parry(0, now, window) ? 1 : 0) | (g.Parry(1, now, window) ? 2 : 0);
            pose.windingUp = g.WindingUp || g.PalmStartup || (!Rounds.Frame.upperBody && g.KickStartup);
            pose.windupMask = g.WindupMask & (Rounds.Frame.upperBody ? 3 : 15);
            pose.crouching = g.Crouching;
            pose.dodging = g.Dodging;
        }

        void Fight(float dt, float now)
        {
            var frame = Rounds.Frame;
            frame.intent = frame.overtime ? (Party ? "加时 · KO 决胜" : "突然死亡 · 首次有效命中决胜") :
                SingleCamera ? "单摄练习 · P2 固定靶" : "";
            float step = Rounds.FightStep(dt);
            float cutoff = now - (dt - step);
            for (int i = 0; i < 2; i++)
            {
                var input = inputs[i];
                if (input == null) continue;
                var g = input.Gestures;
                if (fresh[i] && input.SampleTime <= cutoff && g.SkillGesture != DuelSkill.None)
                    StartSkill(i, g.SkillGesture);
                if (skillAnimation.Attacker == i) continue;
                bool striking = combat.IsStriking(i);
                if (fresh[i] && input.SampleTime <= cutoff)
                    for (int j = 0; j < g.Strikes.Count; j++)
                    {
                        var strike = g.Strikes[j];
                        if (frame.upperBody && strike.move == LiveMove.Kick) continue;
                        combat.Submit(i, strike.move, strike.side, strike.knee, strike.forceGlancing);
                        striking = true;
                    }
                arena.SetStep(i, input.StationStep, demo.SelectedCharacter(i).combatProfile.stepMultiplier,
                    striking && g.ForwardLean, step);
            }
            arena.Place(step, RingOut && demo.SelectedStageId == "cloud");
            float fraction = dt > step ? step / dt : 1;
            for (int i = 0; i < 2; i++)
                SetHorizontal(i);
            float end = Rounds.Elapsed + step;
            int skillAttacker = skillAnimation.Attacker;
            if (skillAttacker >= 0) skillAnimation.PoseLunge(demo.Actors[1 - skillAttacker], end);
            for (int i = 0; i < 2; i++)
                Capture(i, cutoff, fraction, fresh[i] && inputs[i].SampleTime > cutoff);
            bool deadline = !(Party && frame.overtime) && step >= frame.roundRemaining;
            bool suddenDeath = frame.overtime && !Party;
            combat.Step(end, poses[0], poses[1], !frame.upperBody, suddenDeath ? 2f : 1f, frame.round, suddenDeath);
            if (deadline || arena.Outside(0) || arena.Outside(1) ||
                skillAttacker >= 0 && skillAnimation.OverlapsContactWindow(
                    float.IsNaN(lastSkillSample) ? end : lastSkillSample, end)) combat.FlushContacts();
            float first = float.PositiveInfinity, second = float.PositiveInfinity;
            for (int i = 0; i < combat.Events.Count; i++)
            {
                var result = combat.Events[i];
                Dispatch(result, now);
                if (!result.effectiveHit) continue;
                if (result.contact.attacker == 0) first = Mathf.Min(first, result.contact.time);
                else second = Mathf.Min(second, result.contact.time);
            }
            bool p0 = first < float.PositiveInfinity && first < second + .015f;
            bool p1 = second < float.PositiveInfinity && second < first + .015f;
            if (skillAttacker >= 0 && !arena.Outside(0) && !arena.Outside(1) &&
                !(suddenDeath && (p0 || p1)))
                ResolveSkillLunge(end);
            CopyVitals(end);
            Rounds.AdvanceFight(step, p0, p1, arena.Outside(0), arena.Outside(1), Cinematic);
            if (!Rounds.Fighting)
            {
                ReleaseSkill();
                frame.intent = frame.roundLabel;
                combat.ResetTracking();
            }
        }

        void CopyVitals(float now = 0)
        {
            var frame = Rounds.Frame;
            for (int i = 0; i < 2; i++)
            {
                var f = combat.Fighters[i];
                frame.health[i] = f.hp; frame.maxHealth[i] = f.maxHp;
                frame.guardEnergy[i] = f.stance; frame.burnout[i] = f.burnoutUntil > now;
                frame.power[i] = f.power;
                frame.ultimateUsed[i] = f.ultimateUsed;
                frame.comboCooldown[i] = Mathf.Max(0, f.comboReadyAt - now);
                frame.ultimateCooldown[i] = Mathf.Max(0, f.ultimateReadyAt - now);
            }
        }

        void Dispatch(LiveCombatEvent result, float now)
        {
            var c = result.contact;
            demo.Feedback.EmitLive(c);
            Rounds.Frame.lastContact = c.outcome;
            Rounds.Frame.lastContactTime = c.time;
            if (result.knockPlayer >= 0) arena.PushBack(result.knockPlayer, result.knockDistance);
            if (result.interrupted) inputs[c.defender]?.Gestures.InterruptWindup();
            if (c.outcome == "perfect_dodge") return;
            var g = inputs[c.attacker]?.Gestures;
            if (result.sourceMove == LiveMove.PalmPush) { g?.EndStrike(0, now); g?.EndStrike(1, now); }
            else if (result.sourceMove != LiveMove.Kick && result.attackSide >= 0) g?.EndStrike(result.attackSide, now);
            int victim = c.outcome == "parry" ? c.attacker : c.defender;
            Vector3 direction = poses[victim].bones[0] - poses[1 - victim].bones[0];
            reactions[victim].Impact(c.outcome, result.zone, c.outcome == "parry" ? result.attackSide : result.guardSide,
                direction.normalized, result.move == LiveMove.Heavy, result.knockout);
        }
    }
}
