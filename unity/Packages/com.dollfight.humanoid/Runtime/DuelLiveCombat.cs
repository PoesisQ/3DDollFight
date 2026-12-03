using System;
using UnityEngine;

namespace DollFight
{
    public enum DuelSkill { None, Combo, Super }
    public enum DuelSkillContact { None, Hit, GuardBreak, Block }

    public readonly struct DuelLivePose
    {
        public readonly Vector4 Extension;
        public readonly bool Guarding;
        public readonly DuelSkill Gesture;

        public DuelLivePose(Vector4 extension, bool guarding, DuelSkill gesture)
        {
            Extension = extension;
            Guarding = guarding && gesture == DuelSkill.None;
            Gesture = gesture;
        }

        public static bool ArmsCrossed(Vector3 towardCamera, Vector3 leftShoulder, Vector3 leftElbow,
            Vector3 leftWrist, Vector3 rightShoulder, Vector3 rightElbow, Vector3 rightWrist)
        {
            Vector3 across = Vector3.ProjectOnPlane(rightShoulder - leftShoulder, Vector3.up);
            float width = across.magnitude;
            if (width < .12f) return false;
            across /= width;
            Vector3 forward = Vector3.Cross(across, Vector3.up);
            if (Vector3.Dot(forward, towardCamera) < 0) forward = -forward;
            Vector3 chest = (leftShoulder + rightShoulder) * .5f;
            return Crossed(leftShoulder, leftElbow, leftWrist, 1) &&
                   Crossed(rightShoulder, rightElbow, rightWrist, -1);

            bool Crossed(Vector3 shoulder, Vector3 elbow, Vector3 wrist, int side)
            {
                Vector3 relative = wrist - chest;
                float depth = Vector3.Dot(relative, forward) / width;
                float reach = Vector3.Distance(shoulder, elbow) + Vector3.Distance(elbow, wrist);
                return Vector3.Dot(relative, across) * side > .14f * width &&
                    relative.y > -.55f * width && relative.y < .65f * width &&
                    depth > .12f && depth < 1.15f && Vector3.Distance(shoulder, wrist) < .9f * reach;
            }
        }

        public static bool HandsRaised(Vector3 head, Vector3 leftShoulder, Vector3 leftWrist,
            Vector3 rightShoulder, Vector3 rightWrist)
        {
            Vector3 across = Vector3.ProjectOnPlane(rightShoulder - leftShoulder, Vector3.up);
            float width = across.magnitude;
            return width >= .12f && Mathf.Min(leftWrist.y, rightWrist.y) > head.y + .14f * width &&
                Vector3.Dot(rightWrist - leftWrist, across / width) > .40f * width;
        }
    }

    public sealed class DuelLiveCombat
    {
        public const int FullPower = 5, ComboCost = 3, SuperCost = 5;
        public const float MaxHealth = 100, PunchDamage = 5, KickDamage = 7, ComboDamage = 18, SuperDamage = 30;
        public const float ComboCooldownDuration = 5, SuperBlockCooldown = 8, GuardLockDuration = 1;
        const float GestureHold = .22f;
        const float AttackTime = .22f, RecoveryTime = .20f;
        readonly int[] power = new int[2];
        readonly float[] comboReadyAt = new float[2], superReadyAt = new float[2], guardReadyAt = new float[2];
        readonly bool[] superUsed = new bool[2];
        readonly DuelSkill[] heldGesture = new DuelSkill[2];
        readonly float[] gestureSince = { -1, -1 };
        readonly bool[] gestureConsumed = new bool[2];
        readonly Strike[,] strikes = new Strike[2, 4];
        public DuelFrame Frame { get; } = new DuelFrame
        {
            health = new float[2], guardEnergy = new float[2], wins = new int[2], round = 1
        };
        public float Clock { get; private set; }
        public DuelSkill ActiveSkill { get; private set; }
        public int SkillAttacker { get; private set; } = -1;
        bool skillConfirmed, skillDamageApplied;
        public bool Finished => Frame.matchState == "finished";
        public int Power(int player) => power[player];
        public float ComboCooldown(int player) => Mathf.Max(0, comboReadyAt[player] - Clock);
        public float SuperCooldown(int player) => Mathf.Max(0, superReadyAt[player] - Clock);
        public float GuardLock(int player) => Mathf.Max(0, guardReadyAt[player] - Clock);
        public bool SuperUsed(int player) => superUsed[player];
        public bool ComboReady(int player) => CanStartSkill(player) && power[player] >= ComboCost && ComboCooldown(player) <= 0;
        public bool SuperReady(int player) => CanStartSkill(player) && power[player] >= SuperCost &&
            SuperCooldown(player) <= 0 && !superUsed[player];
        bool CanStartSkill(int player) => !Finished && Frame.health[player] > 0 && ActiveSkill == DuelSkill.None;

        struct Strike
        {
            public bool armed;
            public float until, next;
        }

        public DuelLiveCombat() { Reset(); }

        public void Reset()
        {
            Clock = 0;
            EndSkill();
            Array.Clear(power, 0, power.Length);
            Array.Clear(comboReadyAt, 0, comboReadyAt.Length);
            Array.Clear(superReadyAt, 0, superReadyAt.Length);
            Array.Clear(guardReadyAt, 0, guardReadyAt.Length);
            Array.Clear(superUsed, 0, superUsed.Length);
            ResetInput();
            Frame.health[0] = Frame.health[1] = MaxHealth;
            Frame.matchState = Frame.roundState = "active";
            Frame.matchWinner = Frame.roundWinner = -1;
            Frame.matchLabel = string.Empty;
            Frame.overtime = false;
        }

        public void ResetInput()
        {
            for (int p = 0; p < 2; p++)
            {
                gestureSince[p] = -1;
                gestureConsumed[p] = false;
                heldGesture[p] = DuelSkill.None;
            }
            Array.Clear(strikes, 0, strikes.Length);
        }

        public void Advance(float delta, float regulationDuration)
        {
            if (Finished) return;
            Clock += delta;
            Frame.overtime = Clock >= regulationDuration;
        }

        public bool TrySkillGesture(int player, DuelSkill gesture)
        {
            if (gesture != heldGesture[player])
            {
                heldGesture[player] = gesture;
                gestureSince[player] = -1;
                gestureConsumed[player] = false;
            }
            bool ready = gesture == DuelSkill.Combo ? ComboReady(player) :
                gesture == DuelSkill.Super && SuperReady(player);
            if (gestureConsumed[player] || !ready)
            {
                gestureSince[player] = -1;
                return false;
            }
            if (gestureSince[player] < 0) gestureSince[player] = Clock;
            if (Clock - gestureSince[player] < GestureHold) return false;
            gestureConsumed[player] = true;
            power[player] -= gesture == DuelSkill.Combo ? ComboCost : SuperCost;
            ActiveSkill = gesture;
            SkillAttacker = player;
            ClearStrikes();
            return true;
        }

        public bool StrikeActive(int player, int limb, float extension, bool suppressed)
        {
            ref Strike strike = ref strikes[player, limb];
            bool kick = limb >= 2;
            if (suppressed)
            {
                strike = default;
                return false;
            }
            if (extension < (kick ? .24f : .44f))
            {
                strike.armed = true;
                strike.until = 0;
            }
            if (strike.armed && Clock >= strike.next && extension >= (kick ? .44f : .70f))
            {
                strike.armed = false;
                strike.until = Clock + AttackTime;
                strike.next = strike.until + RecoveryTime;
            }
            return Clock < strike.until;
        }

        public void SpendStrike(int player, int limb) => strikes[player, limb].until = 0;
        public void ClearStrikes() => Array.Clear(strikes, 0, strikes.Length);

        public float NormalContact(int attacker, bool kick, bool guardRequested, out bool guarded)
        {
            int defender = 1 - attacker;
            guarded = guardRequested && GuardLock(defender) <= 0;
            if (guarded)
            {
                Charge(defender);
                return 0;
            }
            float damage = Damage(defender, kick ? KickDamage : PunchDamage);
            if (damage > 0) Charge(attacker);
            return damage;
        }

        public DuelSkillContact ResolveSkillContact(bool guardRequested)
        {
            if (ActiveSkill == DuelSkill.None || skillConfirmed) return DuelSkillContact.None;
            int defender = 1 - SkillAttacker;
            bool guarded = guardRequested && GuardLock(defender) <= 0;
            if (ActiveSkill == DuelSkill.Super && guarded)
            {
                Charge(defender);
                superReadyAt[SkillAttacker] = Clock + SuperBlockCooldown;
                EndSkill();
                return DuelSkillContact.Block;
            }
            skillConfirmed = true;
            return guarded ? DuelSkillContact.GuardBreak : DuelSkillContact.Hit;
        }

        public float FinishSkillDamage()
        {
            if (!skillConfirmed || skillDamageApplied) return 0;
            skillDamageApplied = true;
            float damage = Damage(1 - SkillAttacker, ActiveSkill == DuelSkill.Combo ? ComboDamage : SuperDamage);
            if (damage > 0 && ActiveSkill == DuelSkill.Super) superUsed[SkillAttacker] = true;
            return damage;
        }

        public void EndSkill()
        {
            if (ActiveSkill == DuelSkill.Combo) comboReadyAt[SkillAttacker] = Clock + ComboCooldownDuration;
            ActiveSkill = DuelSkill.None;
            SkillAttacker = -1;
            skillConfirmed = skillDamageApplied = false;
        }

        public void CheckKnockout()
        {
            if (ActiveSkill != DuelSkill.None || Finished || (Frame.health[0] > 0 && Frame.health[1] > 0)) return;
            Frame.matchState = Frame.roundState = "finished";
            Frame.matchWinner = Frame.roundWinner = Frame.health[0] > 0 ? 0 : Frame.health[1] > 0 ? 1 : -1;
            Frame.matchLabel = Frame.matchWinner < 0 ? "DOUBLE K.O." : "KNOCKOUT";
        }

        void Charge(int player) => power[player] = Mathf.Min(FullPower, power[player] + 1);

        float Damage(int defender, float amount)
        {
            float dealt = Mathf.Min(Frame.health[defender], amount);
            Frame.health[defender] -= dealt;
            if (dealt > 0) guardReadyAt[defender] = Clock + GuardLockDuration;
            return dealt;
        }
    }
}
