using NUnit.Framework;
using UnityEngine;

namespace DollFight.Tests
{
    public sealed class DuelLiveCombatTests
    {
        static bool HoldGesture(DuelLiveCombat duel, int player, DuelSkill skill)
        {
            Assert.That(duel.TrySkillGesture(player, skill), Is.False);
            duel.Advance(.23f, 90);
            return duel.TrySkillGesture(player, skill);
        }

        static void ChargeByBlocking(DuelLiveCombat duel, int player, int n = DuelLiveCombat.FullPower)
        {
            for (int i = 0; i < n; i++)
                Assert.That(duel.NormalContact(1 - player, false, true, out _), Is.Zero);
        }

        [Test]
        public void HitsAndBlocksRewardThePlayerWhoSucceeded()
        {
            var duel = new DuelLiveCombat();
            Assert.That(duel.NormalContact(0, false, false, out _), Is.EqualTo(5));
            Assert.That(duel.NormalContact(0, true, false, out _), Is.EqualTo(7));
            Assert.That(duel.Frame.health, Is.EqualTo(new[] { 100f, 88f }));
            Assert.That(duel.Power(0), Is.EqualTo(2));
            Assert.That(duel.Power(1), Is.Zero);
            duel.Advance(1.01f, 90);
            Assert.That(duel.NormalContact(0, true, true, out bool guarded), Is.Zero);
            Assert.That(guarded, Is.True);
            Assert.That(duel.Frame.health[1], Is.EqualTo(88));
            Assert.That(duel.Power(0), Is.EqualTo(2));
            Assert.That(duel.Power(1), Is.EqualTo(1));
            ChargeByBlocking(duel, 0);
            Assert.That(duel.Power(0), Is.EqualTo(5));
            Assert.That(duel.SuperReady(0), Is.True);
        }

        [Test]
        public void MissingSpendsAllPowerAndConfirmedHitDealsDamageExactlyOnce()
        {
            var duel = new DuelLiveCombat();
            Assert.That(HoldGesture(duel, 0, DuelSkill.Super), Is.False);
            duel.TrySkillGesture(0, DuelSkill.None);
            ChargeByBlocking(duel, 0);
            Assert.That(HoldGesture(duel, 0, DuelSkill.Super), Is.True);
            Assert.That(duel.Power(0), Is.Zero);
            Assert.That(duel.FinishSkillDamage(), Is.Zero);
            duel.EndSkill();
            Assert.That(duel.Frame.health[1], Is.EqualTo(100));
            Assert.That(duel.SuperUsed(0), Is.False);
            Assert.That(duel.SuperCooldown(0), Is.Zero);
            duel.TrySkillGesture(0, DuelSkill.None);
            ChargeByBlocking(duel, 0);
            Assert.That(HoldGesture(duel, 0, DuelSkill.Super), Is.True);
            Assert.That(duel.ResolveSkillContact(false), Is.EqualTo(DuelSkillContact.Hit));
            Assert.That(duel.FinishSkillDamage(), Is.EqualTo(30));
            Assert.That(duel.FinishSkillDamage(), Is.Zero);
            duel.EndSkill();
            Assert.That(duel.Frame.health[1], Is.EqualTo(70));
            Assert.That(duel.Power(0), Is.Zero);
            ChargeByBlocking(duel, 0);
            Assert.That(duel.SuperUsed(0), Is.True);
            Assert.That(duel.SuperReady(0), Is.False);
            Assert.That(duel.SuperUsed(1), Is.False);
            Assert.That(duel.ComboReady(0), Is.True);
            duel.Reset();
            Assert.That(duel.SuperUsed(0), Is.False);
        }

        [Test]
        public void BlockRewardsDefenderAndPreventsRecastForEightSeconds()
        {
            var duel = new DuelLiveCombat();
            ChargeByBlocking(duel, 1);
            Assert.That(HoldGesture(duel, 1, DuelSkill.Super), Is.True);
            Assert.That(duel.ResolveSkillContact(true), Is.EqualTo(DuelSkillContact.Block));
            Assert.That(duel.FinishSkillDamage(), Is.Zero);
            Assert.That(duel.Frame.health[0], Is.EqualTo(100));
            Assert.That(duel.Power(0), Is.EqualTo(1));
            Assert.That(duel.Power(1), Is.Zero);
            Assert.That(duel.SuperUsed(1), Is.False);
            Assert.That(duel.SuperCooldown(1), Is.EqualTo(8).Within(.0001f));
            duel.TrySkillGesture(1, DuelSkill.None);
            ChargeByBlocking(duel, 1);
            duel.Advance(7.99f, 90);
            Assert.That(duel.SuperReady(1), Is.False);
            duel.Advance(.02f, 90);
            Assert.That(duel.SuperReady(1), Is.True);
            duel.Reset();
            Assert.That(duel.Power(0) + duel.Power(1), Is.Zero);
            Assert.That(duel.SuperCooldown(1), Is.Zero);
        }

        [Test]
        public void ComboBreaksGuardSpendsOnlyThreeAndStartsCooldownOnCompletion()
        {
            var duel = new DuelLiveCombat();
            ChargeByBlocking(duel, 0);
            Assert.That(HoldGesture(duel, 0, DuelSkill.Combo), Is.True);
            Assert.That(duel.Power(0), Is.EqualTo(2));
            Assert.That(duel.ResolveSkillContact(true), Is.EqualTo(DuelSkillContact.GuardBreak));
            Assert.That(duel.Power(1), Is.Zero);
            Assert.That(duel.ComboCooldown(0), Is.Zero);
            duel.Advance(1.44f, 90);
            Assert.That(duel.FinishSkillDamage(), Is.EqualTo(18));
            Assert.That(duel.FinishSkillDamage(), Is.Zero);
            Assert.That(duel.Frame.health[1], Is.EqualTo(82));
            Assert.That(duel.GuardLock(1), Is.EqualTo(1).Within(.0001f));
            duel.Advance(.78f, 90);
            duel.EndSkill();
            Assert.That(duel.ComboCooldown(0), Is.EqualTo(5).Within(.0001f));
            Assert.That(duel.SuperUsed(0), Is.False);
            duel.TrySkillGesture(0, DuelSkill.None);
            ChargeByBlocking(duel, 0, 1);
            duel.Advance(4.98f, 90);
            Assert.That(duel.ComboReady(0), Is.False);
            duel.Advance(.022f, 90);
            Assert.That(HoldGesture(duel, 0, DuelSkill.Combo), Is.True);
            Assert.That(duel.ResolveSkillContact(false), Is.EqualTo(DuelSkillContact.Hit));
            Assert.That(duel.FinishSkillDamage(), Is.EqualTo(18));
            duel.EndSkill();
            Assert.That(duel.Frame.health[1], Is.EqualTo(64));
        }

        [Test]
        public void EachDamageHitRenewsTheDefendersOneSecondGuardLock()
        {
            var duel = new DuelLiveCombat();
            Assert.That(duel.NormalContact(0, false, false, out _), Is.EqualTo(5));
            duel.Advance(.70f, 90);
            Assert.That(duel.NormalContact(0, true, true, out bool guarded), Is.EqualTo(7));
            Assert.That(guarded, Is.False);
            Assert.That(duel.Power(1), Is.Zero);
            Assert.That(duel.GuardLock(1), Is.EqualTo(1).Within(.0001f));
            Assert.That(duel.GuardLock(0), Is.Zero);
            duel.Advance(.99f, 90);
            Assert.That(duel.GuardLock(1), Is.GreaterThan(0));
            duel.Advance(.012f, 90);
            Assert.That(duel.NormalContact(0, false, true, out guarded), Is.Zero);
            Assert.That(guarded, Is.True);
            Assert.That(duel.Power(1), Is.EqualTo(1));
        }

        [Test]
        public void LethalSuperFinishesWhenActorsAreReleased()
        {
            var duel = new DuelLiveCombat();
            for (int i = 0; i < 10; i++) duel.NormalContact(0, true, false, out _);
            Assert.That(HoldGesture(duel, 0, DuelSkill.Super), Is.True);
            duel.ResolveSkillContact(true);
            Assert.That(duel.FinishSkillDamage(), Is.EqualTo(30));
            duel.CheckKnockout();
            Assert.That(duel.Finished, Is.False);
            duel.EndSkill();
            duel.CheckKnockout();
            Assert.That(duel.Finished, Is.True);
            Assert.That(duel.Frame.matchWinner, Is.Zero);
        }

        [Test]
        public void HeldStrikeCountsOnceAndMustWithdrawBeforeTheNextHit()
        {
            var duel = new DuelLiveCombat();
            Assert.That(duel.StrikeActive(0, 1, .85f, false), Is.False);
            Assert.That(duel.StrikeActive(0, 1, .3f, false), Is.False);
            Assert.That(duel.StrikeActive(0, 1, .85f, false), Is.True);
            duel.SpendStrike(0, 1);
            duel.Advance(.6f, 90);
            Assert.That(duel.StrikeActive(0, 1, .85f, false), Is.False);
            duel.StrikeActive(0, 1, .3f, false);
            Assert.That(duel.StrikeActive(0, 1, .85f, false), Is.True);
            Assert.That(duel.StrikeActive(0, 1, .85f, true), Is.False);
        }

        [Test]
        public void CrossedArmsRequireOppositeWristsInFrontOfTheChest()
        {
            var leftShoulder = new Vector3(-.20f, 1.4f, 0);
            var rightShoulder = new Vector3(.20f, 1.4f, 0);
            var leftElbow = new Vector3(-.24f, 1.15f, .10f);
            var rightElbow = new Vector3(.24f, 1.15f, .10f);
            var leftWrist = new Vector3(.095f, 1.35f, .22f);
            var rightWrist = new Vector3(-.095f, 1.3f, .26f);
            Assert.That(DuelLivePose.ArmsCrossed(Vector3.forward,
                leftShoulder, leftElbow, leftWrist, rightShoulder, rightElbow, rightWrist), Is.True);
            Assert.That(DuelLivePose.ArmsCrossed(Vector3.forward,
                leftShoulder, leftElbow, rightWrist, rightShoulder, rightElbow, leftWrist), Is.False);
            Assert.That(DuelLivePose.ArmsCrossed(Vector3.back,
                leftShoulder, leftElbow, leftWrist, rightShoulder, rightElbow, rightWrist), Is.False);
        }

        [Test]
        public void SuperRequiresBothHandsAboveTheHeadAndApart()
        {
            var head = new Vector3(0, 1.68f, 0);
            var leftShoulder = new Vector3(-.20f, 1.40f, 0);
            var rightShoulder = new Vector3(.20f, 1.40f, 0);
            var leftUp = new Vector3(-.19f, 1.94f, .10f);
            var rightUp = new Vector3(.19f, 1.92f, .10f);
            Assert.That(DuelLivePose.HandsRaised(head, leftShoulder, leftUp, rightShoulder, rightUp), Is.True);
            Assert.That(DuelLivePose.HandsRaised(head, leftShoulder, leftUp, rightShoulder, rightShoulder), Is.False);
            Assert.That(DuelLivePose.HandsRaised(head, leftShoulder, rightUp, rightShoulder, leftUp), Is.False);
        }
    }
}
