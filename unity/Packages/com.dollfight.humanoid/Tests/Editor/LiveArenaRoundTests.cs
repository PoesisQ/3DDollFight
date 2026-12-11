using NUnit.Framework;
using UnityEngine;

namespace DollFight.Tests
{
    public sealed class LiveArenaRoundTests
    {
        [TestCase(0)]
        [TestCase(1)]
        public void TeleportKeepsSideAndAlignsWithOpponentAtSkillRange(int player)
        {
            var arena = new LiveArena();
            arena.SetStep(1 - player, new Vector2(.26f, 0), 1, false, 1);
            arena.Place(.1f, false);
            Vector3 opponent = arena.Horizontal(1 - player);
            Assert.That(arena.TeleportNearOpponent(player), Is.True);
            Assert.That(arena.Horizontal(player).z, Is.EqualTo(opponent.z).Within(.0001f));
            Assert.That(arena.Gap, Is.EqualTo(.8f).Within(.0001f));
            arena.Place(.1f, false);
            Assert.That(arena.Horizontal(1 - player), Is.EqualTo(opponent));
            Assert.That(arena.Horizontal(player).z, Is.EqualTo(opponent.z).Within(.0001f));
            Assert.That(arena.Gap, Is.EqualTo(LiveArena.TeleportGap).Within(.0001f));
        }

        [TestCase(0)]
        [TestCase(1)]
        public void TeleportStaysInPlaceWhenExactLandingWouldBeOutsideArena(int player)
        {
            var arena = new LiveArena();
            int opponent = 1 - player;
            arena.PushBack(player, 2f);
            arena.SetStep(opponent, new Vector2(0, .55f), 4.25f, false, 1f);
            arena.Place(.5f, false);
            Assert.That(arena.Gap, Is.InRange(LiveArena.MinimumGap, .79f));
            Vector3 before = arena.Horizontal(player);
            Vector3 opponentBefore = arena.Horizontal(opponent);

            Assert.That(arena.TeleportNearOpponent(player), Is.False);
            Assert.That(arena.Horizontal(player), Is.EqualTo(before));
            Assert.That(arena.Horizontal(opponent), Is.EqualTo(opponentBefore));
        }

        [Test]
        public void IndependentStationStepsStayOrderedAtTheWall()
        {
            var arena = new LiveArena();
            Assert.That(arena.Gap, Is.EqualTo(1.45f).Within(.0001f));
            var start = arena.Horizontal(0);
            arena.SetStep(0, new Vector2(.029f, .029f), 1.6f, false, 1);
            arena.Place(1, false);
            Assert.That(arena.Horizontal(0), Is.EqualTo(start));
            for (int i = 0; i < 80; i++)
            {
                arena.SetStep(0, new Vector2(2, 2), 1.6f, true, .05f);
                arena.SetStep(1, new Vector2(2, 2), 1.6f, true, .05f);
                if (i % 6 == 0) arena.PushBack(1, .45f);
                arena.Place(.05f, false);
                Assert.That(arena.Gap, Is.GreaterThanOrEqualTo(LiveArena.MinimumGap - .0001f));
                Assert.That(Mathf.Abs(arena.Horizontal(1).x), Is.LessThanOrEqualTo(2.2f));
                Assert.That(Mathf.Abs(arena.Horizontal(0).z), Is.LessThanOrEqualTo(.35f));
                Assert.That(arena.Outside(1), Is.False);
            }
        }

        [TestCase(false)]
        [TestCase(true)]
        public void KnockMovesAStillPlayerAndOnlyAnOpenEdgeAwardsRingOut(bool ringOut)
        {
            var arena = new LiveArena();
            float start = arena.Horizontal(1).x;
            arena.PushBack(1, .45f);
            arena.Place(.25f, ringOut);
            Assert.That(arena.Horizontal(1).x, Is.EqualTo(start - .45f).Within(.0001f));
            arena.Place(.21f, ringOut);
            Assert.That(arena.Horizontal(1).x, Is.LessThan(start));
            for (int i = 0; i < 4; i++) arena.PushBack(1, .45f);
            arena.Place(.25f, ringOut);
            Assert.That(arena.Outside(1), Is.EqualTo(ringOut));
            Assert.That(arena.Horizontal(1).x < -2.2f, Is.EqualTo(ringOut));
        }

        [Test]
        public void RepeatedStationStepsCanFollowEarnedKnockbackToTheCloudEdge()
        {
            var arena = new LiveArena();
            for (int hit = 0; hit < 8; hit++)
            {
                arena.SetStep(0, new Vector2(0, .58f), 1.45f, false, 1);
                arena.Place(1, true);
                Assert.That(arena.Gap, Is.LessThan(.70f), "The next attack must still be within reach.");
                arena.PushBack(1, .32f);
                arena.Place(.50f, true);
                if (arena.Outside(1)) return;
                float afterKnock = arena.Gap;
                arena.SetStep(0, new Vector2(0, .58f), 1.45f, false, 1);
                arena.Place(1, true);
                Assert.That(arena.Gap, Is.EqualTo(afterKnock).Within(.001f), "A motionless lean cannot auto-pursue.");
                arena.SetStep(0, Vector2.zero, 1.45f, false, 1);
                arena.Place(1, true);
            }
            Assert.Fail("Repeated attacks and deliberate return steps should reach the boundary within one station.");
        }

        [Test]
        public void LeaningStrikeAssistsOnlyWithinReachAndReturnsInPointTwoSeconds()
        {
            var arena = new LiveArena();
            arena.SetStep(0, new Vector2(0, .25f), 1.4f, false, 1);
            arena.Place(1, false);
            float gap = arena.Gap;
            arena.SetStep(0, new Vector2(0, .25f), 1.4f, true, .12f);
            arena.Place(.12f, false);
            Assert.That(arena.Gap, Is.EqualTo(gap - .12f).Within(.001f));
            arena.SetStep(0, new Vector2(0, .25f), 1.4f, false, .20f);
            arena.Place(.20f, false);
            Assert.That(arena.Gap, Is.EqualTo(gap).Within(.001f));
        }

        [Test]
        public void SingleCameraOpeningGapLetsSlowestFighterReachMinimumGapAndCloseLungeAssists()
        {
            var arena = new LiveArena();
            arena.Reset(LiveArena.SingleCameraOpeningGap);
            Assert.That(arena.Gap, Is.EqualTo(LiveArena.SingleCameraOpeningGap).Within(.0001f));
            // Step into close range (0.75 m, below the old 0.85 m lunge cutoff) and verify lunge still assists.
            arena.SetStep(0, new Vector2(0, .39f), 1.25f, false, 1);
            arena.Place(1, false);
            float closeGap = arena.Gap;
            Assert.That(closeGap, Is.InRange(.70f, .80f));
            arena.SetStep(0, new Vector2(0, .39f), 1.25f, true, .12f);
            arena.Place(.12f, false);
            Assert.That(arena.Gap, Is.EqualTo(closeGap - .12f).Within(.001f));
            // Full forward step with Challenger's 1.25 gain reaches MinimumGap against stationary P2.
            arena.SetStep(0, new Vector2(0, .60f), 1.25f, false, 1);
            arena.Place(1, false);
            Assert.That(arena.Gap, Is.EqualTo(LiveArena.MinimumGap).Within(.001f));

            // From standard OpeningGap (1.45 m), active strike lunge + adaptive combat step closes into melee reach (< 0.85 m).
            arena.Reset(LiveArena.OpeningGap);
            Assert.That(arena.Gap, Is.EqualTo(1.45f).Within(.0001f));
            float adaptiveBoost = Mathf.Clamp((arena.Gap - .78f) / 1.4f, 0f, .46f) + .03f;
            arena.SetStep(0, new Vector2(0, adaptiveBoost), 1.4f, true, .24f);
            arena.Place(.24f, false);
            Assert.That(arena.Gap, Is.LessThan(.85f));
        }

        [Test]
        public void ScannedWallStopsWalkingAndReboundsOneStrongKnock()
        {
            var pillar = new GameObject("Stone pillar") { layer = LiveStageCover.Layer };
            try
            {
                pillar.transform.position = new Vector3(-1.4f, 1, 0);
                pillar.AddComponent<BoxCollider>().size = new Vector3(.30f, 2, .60f);
                Physics.SyncTransforms();
                var arena = new LiveArena { Cover = new LiveStageCover(Physics.defaultPhysicsScene) };
                int impacts = 0;
                arena.WallSplatted += (player, hit) => {
                    Assert.That(player, Is.EqualTo(1));
                    Assert.That(hit.point.x, Is.EqualTo(-1.25f).Within(.01f));
                    impacts++;
                };
                arena.SetStep(1, new Vector2(0, -.5f), 1.4f, false, .5f);
                arena.Place(.5f, false);
                Assert.That(arena.Horizontal(1).x, Is.GreaterThan(-1.065f));
                Assert.That(impacts, Is.Zero);

                arena.Reset();
                arena.PushBack(1, .7f, wallSplat: true);
                arena.Place(.25f, false);
                float atWall = arena.Horizontal(1).x;
                Assert.That(atWall, Is.EqualTo(-1.056f).Within(.01f));
                arena.Place(.5f, false);
                Assert.That(arena.Horizontal(1).x, Is.GreaterThan(atWall + .1f));
                Assert.That(impacts, Is.EqualTo(1));
                Assert.That(arena.Outside(1), Is.False);
            }
            finally { Object.DestroyImmediate(pillar); }
        }

        static LiveRounds Begin(bool party = false)
        {
            var rounds = new LiveRounds();
            rounds.Restart(party);
            rounds.StartCountdown();
            Assert.That(rounds.AdvanceCountdown(1.9f), Is.False);
            Assert.That(rounds.AdvanceCountdown(.2f), Is.True);
            Assert.That(rounds.AdvanceCountdown(1f), Is.False);
            rounds.Frame.health[0] = rounds.Frame.maxHealth[0] = 90;
            rounds.Frame.health[1] = rounds.Frame.maxHealth[1] = 115;
            return rounds;
        }

        [Test]
        public void StandardUsesHpPercentageAndStopsOnSecondWin()
        {
            var rounds = Begin();
            rounds.Frame.health[0] = 81;
            rounds.Frame.health[1] = 99;
            rounds.AdvanceFight(55, false, false, false, false);
            Assert.That(rounds.Frame.roundWinner, Is.Zero);
            Assert.That(rounds.AdvanceResult(1.99f), Is.False);
            Assert.That(rounds.AdvanceResult(.02f), Is.True);
            rounds.StartCountdown();
            rounds.AdvanceCountdown(3);
            Assert.That(rounds.Frame.round, Is.EqualTo(2));
            rounds.AdvanceFight(.1f, false, false, false, true);
            Assert.That(rounds.Frame.roundReason, Is.EqualTo("ring_out"));
            Assert.That(rounds.Finished, Is.True);
            Assert.That(rounds.Frame.wins, Is.EqualTo(new[] { 2, 0 }));
        }

        [TestCase(true, true)]
        [TestCase(false, false)]
        [TestCase(false, true)]
        public void EqualRatiosGetTenSecondsAndDoubleContactIsADraw(bool p0, bool p1)
        {
            var rounds = Begin();
            rounds.AdvanceFight(55, false, false, false, false);
            Assert.That(rounds.Frame.overtime, Is.True);
            Assert.That(rounds.FightStep(20), Is.EqualTo(10));
            rounds.AdvanceFight(10, p0, p1, false, false);
            Assert.That(rounds.Frame.roundWinner, Is.EqualTo(p0 == p1 ? -1 : 1));
            rounds.StartCountdown();
            Assert.That(rounds.Frame.round, Is.EqualTo(p0 == p1 ? 1 : 2));
        }

        [Test]
        public void PartyOvertimeRunsUntilKoAndRetainsDoubleKo()
        {
            var rounds = Begin(true);
            rounds.Frame.health[1] = 1;
            rounds.AdvanceFight(55, true, false, false, false);
            rounds.AdvanceFight(12, true, true, false, false);
            Assert.That(rounds.Fighting && rounds.Frame.overtime, Is.True);
            rounds.Frame.health[0] = rounds.Frame.health[1] = 0;
            rounds.AdvanceFight(.01f, true, true, false, false);
            Assert.That(rounds.Finished, Is.True);
            Assert.That(rounds.Frame.matchWinner, Is.EqualTo(-1));
            Assert.That(rounds.Frame.roundReason, Is.EqualTo("double_ko"));
        }
    }
}
