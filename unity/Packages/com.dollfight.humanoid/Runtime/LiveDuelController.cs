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
        void AfterArenaMove(Vector3 delta);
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
        public bool SkillTestMode => skillTestMode;
        static bool party, ringOut = true, skillTestMode = true;
        readonly ILiveDuelInput[] inputs = new ILiveDuelInput[2];
        readonly LiveCombatFrame[] poses = { new LiveCombatFrame(), new LiveCombatFrame() };
        readonly LiveHitPresentation[] reactions = new LiveHitPresentation[2];
        readonly int[] versions = { -1, -1 };
        readonly float[] lastLegSeen = new float[2];
        readonly bool[] fresh = new bool[2];
        readonly LiveArena arena = new LiveArena();
        DollFightDemo demo;
        DuelArtDirection artDirection;
        LiveCombat combat;
        LivePalmEffects palmEffects;
        bool suspended;

        public DuelMatchStats LiveMatchStats(int player) => combat?.Fighters[player].MatchStats;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetOptions() { party = false; ringOut = true; skillTestMode = true; }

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
            artDirection = demo.GetComponent<DuelArtDirection>();
            arena.WallSplatted -= OnWallSplat;
            arena.WallSplatted += OnWallSplat;
            palmEffects = new LivePalmEffects(transform, demo.lineShader);
            ultimateStage = new DuelUltimateStage(demo.transform);
            for (int i = 0; i < 2; i++)
            {
                var actor = demo.Actors[i];
                reactions[i] = actor.gameObject.AddComponent<LiveHitPresentation>();
                reactions[i].Initialize(actor, i, demo.lineShader, demo.SelectedCharacter(i).ultimate.color);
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
            if (combat != null) combat.StrikeStarted -= OnStrikeStarted;
            combat = new LiveCombat(demo.SelectedCharacter(0).combatProfile,
                demo.SelectedCharacter(1).combatProfile, SkillTestMode) { Cover = arena.Cover };
            combat.StrikeStarted += OnStrikeStarted;
            Rounds.Restart(Party);
            Paused = false;
            ResetRound();
            Rounds.Frame.intent = WaitingHint();
        }

        void OnStrikeStarted(int player, LiveMove move)
        {
            if (move == LiveMove.Glancing) return;
            bool heavy = move == LiveMove.Heavy || move == LiveMove.Kick || move == LiveMove.PalmPush;
            demo.Soundscape?.PlayWhoosh(player, heavy);
        }

        public void SetSkillTestMode(bool enabled)
        {
            if (skillTestMode == enabled) return;
            skillTestMode = enabled;
            demo.Restart();
        }

        void ResetRound()
        {
            palmEffects?.Hide();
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
            palmEffects?.Hide();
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
            if (demo.SelectionOpen || demo.IntroLocked)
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
                if (!Paused && !Rounds.Finished) ReadInputs(now, false);
                frame.intent = Paused ? "对战暂停" : WaitingHint();
            }
            else if (!Rounds.Finished)
            {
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
                    if (Rounds.Fighting) combat.Step(Rounds.Elapsed, poses[0], poses[1], !frame.upperBody, frame.round);
                }
                else Fight(dt, now);
            }
            if (demo.showHitboxes && frame.roundState != "waiting")
                combat.WriteGeometry(frame, poses[0], poses[1], !frame.upperBody,
                    skillAnimation.IsContactWindow(Rounds.Elapsed));
            frame.distance = arena.Gap;
            float knockoutSeconds = frame.roundState == "finished" && frame.IsRoundKnockout
                ? (Rounds.Finished ? DuelCameraDirector.MatchKnockoutSeconds : DuelCameraDirector.RoundKnockoutSeconds) : 0;
            for (int i = 0; i < 2; i++)
            {
                var g = inputs[i]?.Gestures;
                var fighter = combat.Fighters[i];
                bool active = tracking && !Paused && Rounds.Fighting && !fighter.Weakened(Rounds.Elapsed);
                reactions[i].Present(active && g?.Chambering(0) == true, active && g?.Chambering(1) == true,
                    active && g?.PalmStartup == true, Rounds.Fighting && fighter.buffUntil > Rounds.Elapsed,
                    active && fighter.power == LiveCombat.FullPower && !fighter.ultimateUsed &&
                    fighter.ultimateReadyAt <= Rounds.Elapsed, knockoutSeconds);
            }
            DrawPalms(tracking && !Paused && Rounds.Fighting && !Cinematic);
            demo.PresentLiveFrame();
            for (int i = 0; i < 2; i++) inputs[i]?.UpdateCombatView();
        }

        bool IsTracked(int i) => (SingleCamera && i == 1) || inputs[i]?.Tracked == true;
        public bool IsPlayerTracked(int player) => player >= 0 && player < 2 && IsTracked(player);

        string WaitingHint()
        {
            if (!IsTracked(0) && !IsTracked(1)) return "等待双方进入摄像头并完成校准";
            return IsTracked(0) ? "等待 P2 追踪" : "等待 P1 追踪";
        }

        void ReadInputs(float now, bool play = true)
        {
            if (!play)
            {
                // A tracked player can still see their punch while the other station is empty.
                // Do not submit contact, move the arena, or advance either fighter's clock.
                for (int i = 0; i < 2; i++)
                    if (inputs[i]?.Tracked == true) inputs[i].ReadSample(now, false);
                return;
            }
            if (suspended)
            {
                // Rebase both gesture paths at the first playable sample. No charged,
                // committed or partially travelled waiting-room strike enters the match.
                for (int i = 0; i < 2; i++) inputs[i]?.ResetSamples();
                suspended = false;
            }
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
                fresh[i] = input.ReadSample(now, f.Weakened(Rounds.Elapsed));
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
            Vector3 delta = world - hip.position;
            hip.position = world;
            if (delta.sqrMagnitude > 1e-10f) inputs[slot]?.AfterArenaMove(delta);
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
            // Forward punches often occlude the elbow while shoulder and wrist remain tracked;
            // AstraBodyRetarget solves the rig's elbow via IK, so keep the forearm axis visible.
            pose.visible[6] |= pose.visible[5] && pose.visible[7];
            pose.visible[9] |= pose.visible[8] && pose.visible[10];
            pose.visible[14] = pose.visible[13];
            pose.visible[18] = pose.visible[17];
            var g = input.Gestures;
            float window = .25f + demo.SelectedCharacter(i).combatProfile.parryBonus;
            pose.guardMask = (g.Guard(0) ? 1 : 0) | (g.Guard(1) ? 2 : 0);
            pose.parryMask = (g.Parry(0, now, window) ? 1 : 0) | (g.Parry(1, now, window) ? 2 : 0);
            var sensor = input.SensorPose;
            for (int side = 0; side < 2; side++)
            {
                bool valid = sensor.HasPalm(side, now);
                pose.palmCenter[side] = pose.bones[7 + 3 * side] + (valid ? sensor.stationRotation * sensor.palmOffset[side] : Vector3.zero);
                pose.shieldNormal[side] = valid && g.Guard(side) && skillAnimation.Attacker != i
                    ? sensor.stationRotation * sensor.palmNormal[side] : Vector3.zero;
            }
            pose.windingUp = g.WindingUp || g.PalmStartup || g.OrbRadius > 0 || (!Rounds.Frame.upperBody && g.KickStartup);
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
            float end = Rounds.Elapsed + step;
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
                {
                    float sampleTime = end - (cutoff - input.SampleTime);
                    if (!frame.upperBody)
                        for (int side = 0; side < 2; side++)
                            if ((g.FootExtensionMask & (1 << side)) != 0) combat.ExtendKick(i, side, sampleTime);
                    for (int j = 0; j < g.Strikes.Count; j++)
                    {
                        var strike = g.Strikes[j];
                        if (frame.upperBody && strike.move == LiveMove.Kick) continue;
                        combat.Submit(i, strike.move, strike.side, strike.knee, strike.forceGlancing,
                            releaseTime: sampleTime);
                        striking = true;
                    }
                }
                float stepGain = demo.SelectedCharacter(i).combatProfile.stepMultiplier;
                Vector2 combatStep = input.StationStep;
                if (striking && g.ForwardLean && combatStep.y >= -.08f && arena.Gap > .82f && arena.Gap <= 1.55f)
                    combatStep.y += Mathf.Clamp((arena.Gap - .78f) / Mathf.Max(1f, stepGain), 0f, .46f) + .03f;
                arena.SetStep(i, combatStep, stepGain, striking && g.ForwardLean, step, confirmedFootwork: true);
            }
            arena.Place(step, RingOut && demo.SelectedStageId == "cloud");
            float fraction = dt > step ? step / dt : 1;
            for (int i = 0; i < 2; i++)
                SetHorizontal(i);
            int skillAttacker = skillAnimation.Attacker;
            if (skillAttacker >= 0) skillAnimation.PoseLunge(demo.Actors[1 - skillAttacker], end);
            for (int i = 0; i < 2; i++)
                Capture(i, cutoff, fraction, fresh[i] && inputs[i].SampleTime > cutoff);
            for (int i = 0; i < 2; i++)
            {
                var input = inputs[i];
                if (!fresh[i] || input.SampleTime > cutoff) continue;
                var direction = input.SensorPose.stationRotation * Vector3.forward;
                if (input.Gestures.ReleasedOrbRadius > 0 && input.SensorPose.HasPalm(0, cutoff) &&
                    input.SensorPose.HasPalm(1, cutoff))
                {
                    var origin = (poses[i].palmCenter[0] + poses[i].palmCenter[1]) * .5f;
                    combat.SubmitWave(i, origin, direction, input.Gestures.ReleasedOrbRadius, end);
                }
                else if (input.Gestures.ContinuousWave)
                    combat.TrySubmitContinuousWave(i, poses[i].bones[2], direction, end);
            }
            bool deadline = !(Party && frame.overtime) && step >= frame.roundRemaining;
            bool suddenDeath = frame.overtime && !Party;
            combat.Step(end, poses[0], poses[1], !frame.upperBody, frame.round, suddenDeath);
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
            else if (skillAnimation.Attacker < 0)
            {
                for (int i = 0; i < 2; i++)
                {
                    var input = inputs[i];
                    if (!fresh[i] || input.SampleTime > cutoff || !input.Gestures.TeleportGesture ||
                        combat.Fighters[i].Weakened(end) || !arena.TeleportNearOpponent(i)) continue;
                    input.RecenterStation();
                    SetHorizontal(i);
                    Capture(i, cutoff);
                    combat.RebaseAfterTeleport(i, poses[i]);
                }
            }
        }

        void CopyVitals(float now = 0)
        {
            var frame = Rounds.Frame;
            for (int i = 0; i < 2; i++)
            {
                var f = combat.Fighters[i];
                frame.health[i] = f.hp; frame.maxHealth[i] = f.maxHp;
                frame.power[i] = f.power;
                frame.ultimateUsed[i] = f.ultimateUsed;
                frame.comboCooldown[i] = Mathf.Max(0, f.comboReadyAt - now);
                frame.ultimateCooldown[i] = Mathf.Max(0, f.ultimateReadyAt - now);
            }
        }

        void DrawPalms(bool fighting)
        {
            if (palmEffects == null) return;
            palmEffects.BeginFrame();
            if (fighting)
            {
                for (int i = 0; i < 2; i++)
                {
                    if (inputs[i] == null || combat.Fighters[i].Weakened(Rounds.Elapsed) || skillAnimation.Attacker == i) continue;
                    var pose = poses[i];
                    for (int side = 0; side < 2; side++)
                    {
                        if (pose.shieldNormal[side] != Vector3.zero)
                        {
                            Vector3 shieldCenter = pose.ShieldCenter(side);
                            palmEffects.Show(i, shieldCenter, LiveCombatGeometry.ShieldRadius, pose.shieldNormal[side], true);
                            artDirection?.PulsePalmLight(i, shieldCenter, .58f);
                        }
                    }
                    float radius = inputs[i].Gestures.OrbRadius;
                    if (radius > 0)
                    {
                        Vector3 orbCenter = (pose.palmCenter[0] + pose.palmCenter[1]) * .5f;
                        palmEffects.Show(i, orbCenter, radius, Vector3.zero, true);
                        demo.Particles?.EmitPalmCharge(i, pose.palmCenter[0], pose.palmCenter[1], orbCenter, radius);
                        artDirection?.PulsePalmLight(i, orbCenter, Mathf.Lerp(.65f, 2.25f, Mathf.Clamp01(radius / .22f)));
                    }
                }
                foreach (var wave in combat.Waves)
                {
                    if (!wave.launched) continue;
                    palmEffects.ShowWave(wave);
                    demo.Particles?.EmitWaveWake(wave.Owner, wave.Position, wave.Velocity, wave.Radius, wave.continuous);
                    artDirection?.PulsePalmLight(wave.Owner, wave.Position, wave.continuous ? 1.35f : 1.95f);
                }
            }
            palmEffects.EndFrame();
        }

        public void SetCover(LiveStageCover cover)
        {
            arena.Cover = cover;
            if (combat != null) combat.Cover = cover;
        }

        void OnWallSplat(int victim, RaycastHit wall)
        {
            float time = Rounds.Elapsed;
            combat.Stagger(victim, time, .55f);
            inputs[victim]?.Gestures.InterruptWindup();
            reactions[victim].Impact("hit", "torso", -1, wall.normal, true, false);
            demo.Feedback.EmitLive(new DuelContact {
                action = "wall_splat", outcome = "hit", label = "壁咚弹墙", attacker = 1 - victim, defender = victim,
                time = time, round = Rounds.Frame.round, position = HumanoidReplay.StageToUnity(wall.point)
            });
        }

        void Dispatch(LiveCombatEvent result, float now)
        {
            var c = result.contact;
            demo.Feedback.EmitLive(c);
            Rounds.Frame.lastContact = c.outcome;
            Rounds.Frame.lastContactTime = c.time;
            if (c.outcome == "clash")
            {
                for (int player = 0; player < 2; player++)
                {
                    int hand = player == c.attacker ? result.attackSide : result.clashSide;
                    arena.PushBack(player, result.knockDistance);
                    inputs[player]?.Gestures.EndStrike(hand, now);
                    Vector3 away = poses[player].bones[0] - poses[1 - player].bones[0];
                    reactions[player].Impact(c.outcome, result.zone, hand, away.normalized, false, false);
                }
                return;
            }
            if (result.knockPlayer >= 0)
                arena.PushBack(result.knockPlayer, result.knockDistance, result.effectiveHit &&
                    (result.move == LiveMove.Kick || result.move == LiveMove.Heavy || c.outcome == "guard_break"));
            if (result.interrupted) inputs[c.defender]?.Gestures.InterruptWindup();
            if (c.outcome == "perfect_dodge" || c.outcome == "reflect") return;
            if (c.outcome == "deflect")
            {
                inputs[c.attacker]?.Gestures.EndStrike(result.attackSide, now);
                reactions[c.attacker].Impact("deflect", "shield", result.attackSide, result.slide, true, false);
                return;
            }
            var g = inputs[c.attacker]?.Gestures;
            if (result.sourceMove == LiveMove.PalmPush) { g?.EndStrike(0, now); g?.EndStrike(1, now); }
            else if (result.sourceMove != LiveMove.Kick && result.attackSide >= 0) g?.EndStrike(result.attackSide, now);
            int victim = c.outcome == "parry" ? c.attacker : c.defender;
            Vector3 direction = poses[victim].bones[0] - poses[1 - victim].bones[0];
            int side = c.outcome == "parry" ? result.attackSide : result.zone == "leg" ? result.legSide : result.guardSide;
            reactions[victim].Impact(c.outcome, result.zone, side, direction.normalized, result.HeavyImpact, result.knockout);
        }
    }
}
