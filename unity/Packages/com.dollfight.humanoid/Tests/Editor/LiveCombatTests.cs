using NUnit.Framework;
using UnityEngine;

namespace DollFight.Tests
{
    public sealed class LiveCombatTests
    {
        LiveCombat combat;
        LiveCombatFrame[] pose;

        [SetUp]
        public void SetUp()
        {
            combat = new LiveCombat(null, null);
            pose = new[] { Body(0), Body(2) };
            Hand(0, 0, -1); Hand(0, 1, -1);
            Hand(1, 0, 3); Hand(1, 1, 3);
        }

        static LiveCombatFrame Body(float x)
        {
            var frame = new LiveCombatFrame();
            for (int i = 0; i < 19; i++) frame.visible[i] = false;
            frame.bones[0] = new Vector3(x, .75f, 0);
            frame.bones[2] = new Vector3(x, 1.25f, 0);
            frame.bones[4] = new Vector3(x, 1.85f, 0);
            frame.visible[0] = frame.visible[2] = frame.visible[4] = true;
            return frame;
        }

        void Hand(int player, int side, float x, float y = 1, float z = 0)
        {
            int wrist = 7 + side * 3;
            Vector3 direction = player == 0 ? Vector3.right : Vector3.left;
            pose[player].bones[wrist] = new Vector3(x, y, z) - direction * .03f;
            pose[player].bones[wrist - 1] = pose[player].bones[wrist] - direction * .24f;
            pose[player].visible[wrist] = pose[player].visible[wrist - 1] = true;
        }

        void Tick(float time, bool legs = true, float regen = 1) => combat.Step(time, pose[0], pose[1], legs, regen);
        LiveCombatEvent One()
        {
            combat.FlushContacts();
            Assert.That(combat.Events.Count, Is.EqualTo(1));
            return combat.Events[0];
        }

        [Test]
        public void TwoMovingBodiesCrossBetweenFramesAndSpendOnlyOnce()
        {
            Hand(0, 0, .6f); Tick(0);
            combat.Submit(0, LiveMove.Jab, 0);
            Hand(0, 0, 2.8f);
            for (int i = 0; i < 19; i++) pose[1].bones[i].x -= .5f;
            Tick(.06f);
            var hit = One();
            Assert.That(hit.zone, Is.EqualTo("torso"));
            Assert.That(hit.contact.time, Is.InRange(.001f, .059f));
            Assert.That(hit.contact.damage, Is.EqualTo(5));
            Assert.That(hit.contact.position.x, Is.LessThan(0), "World contact is reflected into the replay HUD's stage space.");
            Assert.That(combat.Fighters[0].stance, Is.EqualTo(90));
            Tick(.12f);
            Assert.That(combat.Events, Is.Empty);
            Assert.That(combat.Fighters[1].hp, Is.EqualTo(95));
        }

        [Test]
        public void ParryOnTheOtherPalmWinsOverGuardAndHurtOnTheFirst()
        {
            Hand(0, 0, 2); Hand(1, 0, 2);
            Hand(0, 1, 2, 1, 1); Hand(1, 1, 2, 1, 1);
            pose[1].guardMask = 1; pose[1].parryMask = 2;
            combat = new LiveCombat(null, new LiveCombatProfile { counterBonus = .1f });
            combat.Submit(0, LiveMove.PalmPush, 0);
            Tick(0);
            var parry = One();
            Assert.That(parry.contact.outcome, Is.EqualTo("parry"));
            Assert.That(parry.guardSide, Is.EqualTo(1));
            Assert.That(parry.knockPlayer, Is.EqualTo(0));
            Assert.That(parry.knockDistance, Is.EqualTo(.25f));
            Assert.That(combat.Fighters[0].staggerUntil, Is.EqualTo(.65f));
            Assert.That(combat.Fighters[1].power, Is.EqualTo(1));
            Assert.That(combat.Fighters[1].buffMultiplier, Is.EqualTo(1.6f).Within(.001f));
            // The parry still grants the counter state. A punch deals fixed damage in that state.
            Hand(1, 1, 0, 1.85f); pose[0].windingUp = true;
            combat.Submit(1, LiveMove.Jab, 1); Tick(.08f);
            var counter = One().contact;
            Assert.That(counter.counter, Is.True);
            Assert.That(counter.damage, Is.EqualTo(5));
        }

        [TestCase(0)]
        [TestCase(1)]
        public void SecondHitInAdjacentFrameStillTradesAndCanDoubleKnockOut(int first)
        {
            combat = new LiveCombat(new LiveCombatProfile { hp = 5 }, new LiveCombatProfile { hp = 5 });
            int second = 1 - first;
            float firstTarget = 2 * second, secondTarget = 2 * first;
            Hand(first, 0, firstTarget);
            Hand(second, 0, secondTarget + (first == 0 ? .41f : -.41f));
            combat.Submit(first, LiveMove.Jab, 0); combat.Submit(second, LiveMove.Jab, 0);
            Tick(0);
            Assert.That(combat.HasPendingContacts, Is.True);
            Hand(second, 0, secondTarget);
            Tick(.012f);
            Assert.That(combat.Fighters[0].hp, Is.EqualTo(5));
            Assert.That(combat.Fighters[1].hp, Is.EqualTo(5));
            Tick(.020f);
            Assert.That(combat.Events.Count, Is.EqualTo(2));
            foreach (var evt in combat.Events) Assert.That(evt.knockout && evt.effectiveHit, Is.True);
            Assert.That(combat.Fighters[0].hp + combat.Fighters[1].hp, Is.Zero);
        }

        [Test]
        public void OutsideTradeToleranceAnAlreadySubmittedHeavyBecomesAGlancingContact()
        {
            Hand(0, 0, 2); Hand(1, 0, .60f);
            combat.Submit(0, LiveMove.Jab, 0); combat.Submit(1, LiveMove.Heavy, 0); Tick(0);
            Hand(1, 0, .42f); Tick(.022f);
            Assert.That(One().contact.action, Is.EqualTo("jab"));
            Hand(1, 0, .1f); Tick(.05f);
            var weak = One();
            Assert.That(weak.contact.outcome, Is.EqualTo("glancing"));
            Assert.That(weak.sourceMove, Is.EqualTo(LiveMove.Heavy));
            Assert.That(weak.contact.damage, Is.EqualTo(2));
            Assert.That(weak.contact.comboCount, Is.Zero);
            Assert.That(combat.Fighters[0].staggerUntil, Is.Zero);
            Assert.That(weak.knockDistance, Is.EqualTo(.03f));
        }

        [Test]
        public void ExtendedHandMustActuallyLeaveTheContactBeforeAnotherGlance()
        {
            Hand(0, 0, 2);
            combat.Submit(0, LiveMove.Jab, 0); Tick(0); One();
            combat.Submit(0, LiveMove.Glancing, 0); Hand(0, 0, 1.99f); Tick(.04f);
            combat.FlushContacts(); Assert.That(combat.Events, Is.Empty);
            Hand(0, 0, 1.55f); Tick(.07f);
            Hand(0, 0, 1.95f); Tick(.10f);
            Assert.That(One().contact.outcome, Is.EqualTo("glancing"));
            Tick(.17f); Assert.That(combat.Events, Is.Empty);
            Assert.That(combat.Fighters[1].hp, Is.EqualTo(93));
        }

        [Test]
        public void ForcedGlancingPalmKeepsBothPhysicalWeapons()
        {
            Hand(0, 1, 2); // only the right wrist touches
            combat.Submit(0, LiveMove.PalmPush, 0, forceGlancing: true); Tick(0);
            var e = One();
            Assert.That(e.sourceMove, Is.EqualTo(LiveMove.PalmPush));
            Assert.That(e.contact.outcome, Is.EqualTo("glancing"));
            Assert.That(combat.Fighters[0].stance, Is.EqualTo(95));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void SuddenDeathAllowsOnlyAnEffectiveHitToFinish(bool blocking)
        {
            combat = new LiveCombat(null, new LiveCombatProfile { hp = 2 });
            Hand(0, 0, 2); Hand(0, 1, 2); Hand(1, 0, 2);
            pose[1].guardMask = blocking ? 1 : 0;
            var attack = blocking ? LiveMove.Heavy : LiveMove.Glancing;
            for (int hand = 0; hand < 2; hand++)
            {
                combat.Submit(0, attack, hand);
                combat.Step(hand * .04f, pose[0], pose[1], suddenDeath: true);
                var chip = One();
                Assert.That(chip.contact.damage, Is.EqualTo(1 - hand));
                Assert.That(chip.knockout || chip.effectiveHit, Is.False);
                Assert.That(combat.Fighters[1].hp, Is.EqualTo(1));
            }
            pose[1].guardMask = 0;
            combat.Submit(0, LiveMove.Jab, 0);
            combat.Step(.08f, pose[0], pose[1], suddenDeath: true);
            Assert.That(One().knockout, Is.True);
        }

        [Test]
        public void DeskModeSuppressesBothLegCommandsAndRestoringLegsUsesTheFootCapsule()
        {
            // Both foot endpoints miss the torso sphere; the segment through it connects.
            pose[0].visible[13] = pose[0].visible[14] = true;
            pose[0].bones[13] = new Vector3(2, 1, -.5f);
            pose[0].bones[14] = new Vector3(2, 1, .5f);
            combat.Submit(0, LiveMove.Kick, 0); combat.Submit(1, LiveMove.Kick, 1);
            Tick(0, false); combat.FlushContacts();
            Assert.That(combat.Events, Is.Empty);
            Assert.That(combat.Fighters[0].stance + combat.Fighters[1].stance, Is.EqualTo(200));
            combat.Submit(0, LiveMove.Kick, 0); Tick(.04f); var kick = One();
            Assert.That(kick.contact.action, Is.EqualTo("kick"));
            Assert.That(kick.contact.damage, Is.EqualTo(7));
            combat.ResetRound(.05f);
            pose[0].visible[12] = true;
            pose[0].bones[12] = new Vector3(2, 1.85f, 0);
            combat.Submit(0, LiveMove.Kick, 0, knee: true); Tick(.05f);
            Assert.That(One().zone, Is.EqualTo("head"));
        }

        [Test]
        public void GuardAtExactlyZeroHoldsThenNextGuardBreakStartsOneFiniteBurnout()
        {
            Hand(1, 0, 1.55f);
            for (int n = 0; n < 3; n++) combat.Submit(1, LiveMove.Heavy, n % 2);
            combat.Submit(1, LiveMove.PalmPush, 0);
            Tick(0);
            Assert.That(combat.Fighters[1].stance, Is.EqualTo(14));
            Hand(0, 0, 2); pose[1].guardMask = 1;
            combat.Submit(0, LiveMove.Jab, 0); Tick(.05f); var blocked = One();
            Assert.That(blocked.contact.outcome, Is.EqualTo("block"));
            Assert.That(combat.Fighters[1].stance, Is.Zero);
            Assert.That(combat.Fighters[1].burnoutUntil, Is.Zero);
            // A second independent hand connects against the same guard before regen starts.
            Hand(0, 1, 2); combat.Submit(0, LiveMove.Jab, 1); Tick(.10f);
            var broken = One(); float start = broken.contact.time;
            Assert.That(broken.contact.outcome, Is.EqualTo("guard_break"));
            Assert.That(broken.contact.damage, Is.EqualTo(5));
            Assert.That(combat.Fighters[1].staggerUntil, Is.EqualTo(start + .8f).Within(.001));
            Assert.That(combat.Fighters[1].burnoutUntil, Is.EqualTo(start + 2).Within(.001));
            combat.Submit(1, LiveMove.Heavy, 1); Tick(start + 1.9f);
            Assert.That(combat.Fighters[1].burnoutUntil, Is.EqualTo(start + 2).Within(.001));
            Tick(start + 2);
            Assert.That(combat.Fighters[1].stance, Is.EqualTo(50).Within(.001));
        }

        [Test]
        public void AttackExhaustionDisablesGuardAndParryAndDoesNotEatTheStrike()
        {
            Hand(1, 0, 2); Hand(0, 0, 2);
            for (int n = 0; n < 9; n++) combat.Submit(1, LiveMove.Jab, 0);
            combat.Submit(1, LiveMove.Jab, 1);
            Tick(0);
            Assert.That(combat.Fighters[1].stance, Is.Zero);
            Assert.That(combat.Fighters[1].burnoutUntil, Is.EqualTo(2));
            pose[1].guardMask = pose[1].parryMask = 1;
            Hand(1, 0, 2); combat.Submit(0, LiveMove.Heavy, 0); Tick(.04f);
            var impact = One();
            Assert.That(impact.contact.outcome, Is.EqualTo("hit"));
            Assert.That(impact.contact.damage, Is.EqualTo(5));
            Hand(1, 1, 0); combat.Submit(1, LiveMove.Jab, 1); Tick(.08f);
            Assert.That(One().contact.outcome, Is.EqualTo("glancing"));
        }

        [TestCase(true, true)]
        [TestCase(false, true)]
        [TestCase(true, false)]
        public void PerfectDodgeRequiresTheStaticCounterfactualAndWaitsForWindowEnd(bool overlap, bool dodge)
        {
            combat = new LiveCombat(null, null);
            Hand(0, 0, .5f, 1.85f);
            if (!overlap) pose[1].bones[4].z = 1;
            combat.Submit(0, LiveMove.Jab, 0); Tick(0);
            pose[1].bones[4].z = 1; pose[1].dodging = dodge; Tick(.04f);
            Hand(0, 0, 2, 1.85f); Tick(.12f); Tick(.23f);
            Assert.That(combat.Events, Is.Empty); Assert.That(combat.Fighters[1].power, Is.Zero);
            Tick(.26f); combat.FlushContacts();
            if (!overlap || !dodge) { Assert.That(combat.Events, Is.Empty); return; }
            var evaded = combat.Events[0];
            Assert.That(evaded.contact.outcome, Is.EqualTo("perfect_dodge"));
            Assert.That(evaded.contact.time, Is.EqualTo(.24f).Within(.001));
            Assert.That(combat.Fighters[1].buffMultiplier, Is.EqualTo(1.4f));
            Assert.That(combat.Fighters[1].power, Is.Zero);
            Tick(.28f); Assert.That(combat.Events, Is.Empty);
        }

        [Test]
        public void DodgingAVisibleChargeBeforeReleaseUsesThatHandsOriginalTarget()
        {
            Hand(0, 0, .4f, 1.85f); pose[0].windupMask = 1; Tick(0);
            pose[1].dodging = true; pose[1].bones[4].z = .9f; Tick(.15f);
            Tick(.28f);
            // The defender is already clear in the immediate previous frame.
            pose[0].windupMask = 0;
            combat.Submit(0, LiveMove.Heavy, 0);
            Hand(0, 0, 2, 1.85f); Tick(.34f); Tick(.60f);
            var dodge = One();
            Assert.That(dodge.contact.outcome, Is.EqualTo("perfect_dodge"));
            Assert.That(dodge.contact.time, Is.EqualTo(.58f).Within(.001));
        }

        [Test]
        public void CharacterCostsOpenAndGuardRegenRespectDelayAndOvertimeRate()
        {
            combat = new LiveCombat(new LiveCombatProfile { jabCostMultiplier = .8f, openRegenBonus = 2.5f }, null);
            combat.Submit(0, LiveMove.Jab, 0); Tick(0); Tick(.40f);
            Assert.That(combat.Fighters[0].stance, Is.EqualTo(92));
            Tick(.55f);
            Assert.That(combat.Fighters[0].stance, Is.EqualTo(93.65f).Within(.001));
            pose[0].guardMask = 1; Tick(.80f, regen: 2);
            Assert.That(combat.Fighters[0].stance, Is.EqualTo(95.65f).Within(.001));
        }

        [TestCase(false, 3, 3)]
        [TestCase(true, 4, 4)]
        public void PalmPushComboProtectionAndKnockbackFollowTheSelectedProfile(bool agile, int third, int fourth)
        {
            combat = new LiveCombat(new LiveCombatProfile { lateComboMultiplier = agile ? .95f : 0 }, null);
            Hand(0, 0, 2);
            for (int i = 0; i < 4; i++)
            {
                combat.Submit(0, LiveMove.PalmPush, 0); Tick(i * .56f);
                var hit = One();
                Assert.That(hit.contact.comboCount, Is.EqualTo(i + 1));
                Assert.That(hit.contact.damage, Is.EqualTo(i < 2 ? 4 : i == 2 ? third : fourth));
                Assert.That(hit.knockDistance, Is.EqualTo(i < 2 ? .45f : .72f).Within(.001));
            }
        }

        [Test]
        public void ReleaseArmorProtectsFromJabStaggerAndHeavyAppliesProfileGuardCost()
        {
            combat = new LiveCombat(null, new LiveCombatProfile { hp = 115, heavyArmor = true, heavyGuardMultiplier = 1.25f });
            Hand(0, 0, 2); combat.Submit(0, LiveMove.Jab, 0); combat.Submit(1, LiveMove.Heavy, 0); Tick(0); One();
            Assert.That(combat.Fighters[1].hp, Is.EqualTo(110));
            Assert.That(combat.Fighters[1].staggerUntil, Is.Zero);
            combat.ResetRound();
            Hand(0, 1, 0); pose[0].guardMask = 2; Hand(1, 0, 0);
            combat.Submit(1, LiveMove.Heavy, 0); Tick(0);
            Assert.That(One().contact.outcome, Is.EqualTo("block"));
            Assert.That(combat.Fighters[0].hp, Is.EqualTo(98));
            Assert.That(combat.Fighters[0].stance, Is.EqualTo(52.5f));
        }

        [Test]
        public void EffectiveUltimateIsLimitedPerPlayerForTheWholeMatch()
        {
            ChargeByHitting(0, 0, 6);
            Assert.That(combat.Fighters[0].power, Is.EqualTo(5));
            Assert.That(combat.Fighters[1].power, Is.Zero);
            Assert.That(combat.TryStartSkill(0, DuelSkill.Super, 4), Is.True);
            Assert.That(combat.ResolveSkillContact(false, 4), Is.EqualTo(DuelSkillContact.Hit));
            Assert.That(combat.FinishSkillDamage(4), Is.EqualTo(35));
            Assert.That(combat.FinishSkillDamage(4), Is.Zero);
            Assert.That(combat.Fighters[0].power, Is.Zero);
            Assert.That(combat.Fighters[1].hp, Is.EqualTo(35));
            combat.EndSkill(4);

            for (int round = 2; round <= 3; round++)
            {
                float start = 55 * (round - 1);
                combat.ResetRound(start);
                Assert.That(combat.Fighters[0].power, Is.Zero);
                ChargeByHitting(0, start, 5);
                Assert.That(combat.TryStartSkill(0, DuelSkill.Super, start + 3), Is.False);
            }
            ChargeByHitting(1, 114, 5);
            Assert.That(combat.TryStartSkill(1, DuelSkill.Super, 117), Is.True);
            Assert.That(combat.Fighters[1].ultimateUsed, Is.False);
            Assert.That(new LiveCombat(null, null).Fighters[0].ultimateUsed, Is.False);
        }

        [Test]
        public void BlockedUltimateRefundsPowerAndAppliesCooldownWithoutUsingMatchLimit()
        {
            ChargeByHitting(0, 0, 5);
            Assert.That(combat.TryStartSkill(0, DuelSkill.Super, 3), Is.True);
            Assert.That(combat.ResolveSkillContact(true, 3.1f), Is.EqualTo(DuelSkillContact.Block));
            Assert.That(combat.Fighters[0].power, Is.EqualTo(LiveCombat.FullPower));
            Assert.That(combat.Fighters[0].ultimateUsed, Is.False);
            Assert.That(combat.Fighters[1].power, Is.EqualTo(1));
            Assert.That(combat.Fighters[1].hp, Is.EqualTo(75));
            Assert.That(combat.TryStartSkill(0, DuelSkill.Super, 11.09f), Is.False);
            Assert.That(combat.Fighters[0].power, Is.EqualTo(LiveCombat.FullPower));
            Assert.That(combat.TryStartSkill(0, DuelSkill.Super, 11.1f), Is.True);
            combat.EndSkill(11.8f);
            Assert.That(combat.Fighters[0].power, Is.Zero);
            Assert.That(combat.Fighters[0].ultimateUsed, Is.False);
        }

        [Test]
        public void ComboBreaksGuardCostsThreePowerAndCanBeUsedAgainAfterCooldown()
        {
            ChargeByHitting(0, 0, 3);
            Assert.That(combat.TryStartSkill(0, DuelSkill.Combo, 2), Is.True);
            Assert.That(combat.ResolveSkillContact(true, 2.25f), Is.EqualTo(DuelSkillContact.GuardBreak));
            Assert.That(combat.Fighters[1].stance, Is.Zero);
            Assert.That(combat.FinishSkillDamage(2.25f), Is.EqualTo(18));
            Assert.That(combat.Fighters[0].power, Is.Zero);
            Assert.That(combat.Fighters[1].hp, Is.EqualTo(67));
            combat.EndSkill(2.25f);
            ChargeByHitting(0, 3, 3);
            Assert.That(combat.TryStartSkill(0, DuelSkill.Combo, 7.24f), Is.False);
            Assert.That(combat.TryStartSkill(0, DuelSkill.Combo, 7.25f), Is.True);
        }

        [TestCase(0, DuelSkill.Combo)]
        [TestCase(1, DuelSkill.Super)]
        public void SkillOverlayShowsTheAttackingRightHandOnlyDuringContact(int attacker, DuelSkill skill)
        {
            ChargeByHitting(attacker, 0, 5);
            Assert.That(combat.TryStartSkill(attacker, skill, 3), Is.True);
            var frame = new DuelFrame();
            combat.WriteGeometry(frame, pose[0], pose[1], true);
            Assert.That(frame.attackCapsules, Is.Empty);

            combat.WriteGeometry(frame, pose[0], pose[1], true, true);
            Assert.That(frame.attackCapsules.Length, Is.EqualTo(1));
            var fist = frame.attackCapsules[0];
            Assert.That(fist.player, Is.EqualTo(attacker));
            Assert.That(fist.a, Is.EqualTo(HumanoidReplay.StageToUnity(pose[attacker].bones[10])));
            Assert.That(Vector3.Distance(fist.a, fist.b), Is.EqualTo(.10f).Within(.0001f));

            combat.ResolveSkillContact(false, 3.25f);
            combat.WriteGeometry(frame, pose[0], pose[1], true, true);
            Assert.That(frame.attackCapsules, Is.Empty);
        }

        void ChargeByHitting(int player, float time, int hits)
        {
            Hand(player, 0, 2 * (1 - player));
            for (int n = 0; n < hits; n++)
            {
                combat.Submit(player, LiveMove.Jab, 0);
                Tick(time + n * .6f);
                Assert.That(One().effectiveHit, Is.True);
            }
        }

        [Test]
        public void HeadCapsuleCoversVisualFaceAndCrownWithoutStealingChestHits()
        {
            pose[1].bones[3] = new Vector3(2, 1.75f, 0);
            pose[1].visible[3] = true;
            // Forehead height (+18 cm above Head bone, outside the old 14 cm skull-base sphere) hits head.
            Hand(0, 0, 2, 2.03f);
            combat.Submit(0, LiveMove.Jab, 0);
            Tick(0);
            var headHit = One();
            Assert.That(headHit.zone, Is.EqualTo("head"));
            Assert.That(headHit.contact.damage, Is.EqualTo(5));
            // Chest height still resolves to torso rather than head.
            Hand(0, 1, 2, 1.25f);
            combat.Submit(0, LiveMove.Jab, 1);
            Tick(.06f);
            Assert.That(One().zone, Is.EqualTo("torso"));
        }

        [TestCase(.398f, 1.352f, -.022f, .097f)] // TripoB9E9 vs Challenger
        [TestCase(.417f, 1.275f, -.027f, .104f)] // Nozomi/Mizore vs Challenger
        public void ShortArmStylizedAvatarsCanPunchTallOpponentFaceAtFightingRange(
            float armLength, float shoulderY, float shoulderForward, float shoulderSide)
        {
            // P0 at x=0 faces +X; P1 (Challenger) at x=MinimumGap has head recessed 5.1 cm behind hips.
            float gap = LiveArena.MinimumGap;
            pose[0] = new LiveCombatFrame();
            pose[1] = new LiveCombatFrame();
            for (int i = 0; i < 19; i++) pose[0].visible[i] = pose[1].visible[i] = false;
            pose[1].bones[0] = new Vector3(gap, .971f, 0);
            pose[1].bones[2] = new Vector3(gap - .008f, 1.149f, 0);
            pose[1].bones[3] = new Vector3(gap + .059f, 1.395f, 0);
            pose[1].bones[4] = new Vector3(gap + .051f, 1.480f, 0);
            pose[1].visible[0] = pose[1].visible[2] = pose[1].visible[3] = pose[1].visible[4] = true;

            Vector3 shoulder = new Vector3(shoulderForward, shoulderY, -shoulderSide);
            Vector3 face = pose[1].bones[4] + Vector3.up * .08f;
            Vector3 aim = (face - shoulder).normalized;
            // Realistic 92% extension (slight natural elbow bend, not hyperextended).
            pose[0].bones[6] = shoulder + aim * (armLength * .48f);
            pose[0].bones[7] = shoulder + aim * (armLength * .92f);
            pose[0].visible[6] = pose[0].visible[7] = true;

            combat.Submit(0, LiveMove.Jab, 0);
            Tick(0);
            var hit = One();
            Assert.That(hit.zone, Is.EqualTo("head"));
            Assert.That(hit.contact.outcome, Is.EqualTo("hit"));
        }
    }
}
