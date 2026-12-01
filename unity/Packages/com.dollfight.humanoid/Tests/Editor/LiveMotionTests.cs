using NUnit.Framework;
using UnityEngine;

namespace DollFight.Tests
{
    public sealed class LiveMotionTests
    {
        const float Sample = 1f / 30f;

        [Test]
        public void TrackedOutlierNeedsCoherentReacquisition()
        {
            var filter = new LiveJointFilter();
            filter.Reset(Vector3.zero, true);
            filter.Update(Vector3.up * .5f, 1, Sample, 3.4f, .055f);
            Assert.That(filter.Measured, Is.False);
            Assert.That(filter.Position, Is.EqualTo(Vector3.zero));
            for (int i = 0; i < 5; i++) filter.Update(Vector3.zero, 0, Sample, 3.4f, .055f);
            Assert.That(filter.Position, Is.EqualTo(Vector3.zero));
            for (int i = 0; i < 12; i++) filter.Update(Vector3.up * .5f, 1, Sample, 3.4f, .055f);
            Assert.That(filter.Measured, Is.True);
            Assert.That(filter.Position.y, Is.EqualTo(.5f).Within(.01f));
        }

        [Test]
        public void FootKeepsItsAnchorDuringJitterAndLossThenReplants()
        {
            var foot = new LiveFootPlant();
            foot.Reset(Vector3.zero, true);
            for (int i = 0; i < 15; i++) foot.Observe(Vector3.right * .025f, .02f, .45f, true, Sample);
            foot.Observe(Vector3.right, .6f, 2f, false, Sample);
            Assert.That(foot.Planted, Is.True);
            Assert.That(foot.Anchor, Is.EqualTo(Vector3.zero));
            for (int i = 0; i < 2; i++) foot.Observe(Vector3.right * .24f, .17f, .5f, true, Sample);
            Assert.That(foot.Planted, Is.False);
            for (int i = 0; i < 3; i++) foot.Observe(Vector3.right * .24f, .02f, .04f, true, Sample);
            Assert.That(foot.Planted, Is.True);
            Assert.That(foot.Anchor.x, Is.EqualTo(.24f));
        }

        [Test]
        public void CenterLineAndSupportKeepCrouchHeight()
        {
            var p1 = LiveBalance.LimitArena(new Vector3(2, .54f, 2), Vector3.left, Vector3.right);
            var p2 = LiveBalance.LimitArena(new Vector3(-2, .54f, 2), Vector3.right, Vector3.left);
            Assert.That(p2.x - p1.x, Is.EqualTo(.56f).Within(.001f));
            Assert.That(LiveBalance.KeepOverSupport(p1, Vector3.zero, Vector3.forward, .65f).y,
                Is.EqualTo(.54f));
        }

        [TestCase(false, false, LiveMove.Straight)]
        [TestCase(false, true, LiveMove.Hook)]
        [TestCase(true, false, LiveMove.FrontKick)]
        [TestCase(true, true, LiveMove.SideKick)]
        public void GestureCanBridgeOneMissingSampleAndFiresOnce(bool leg, bool side, LiveMove move)
        {
            var input = new LiveStrikeIntent();
            var start = leg ? new Vector3(.12f, .31f, .12f) : new Vector3(.31f, -.17f, .33f);
            var step = side ? (leg ? Vector3.right : Vector3.left) : Vector3.forward;
            for (int i = 0; i < 9; i++)
                Assert.That(input.Step(start, true, leg, Sample), Is.EqualTo(LiveMove.None));
            int matches = 0;
            for (int i = 1; i <= 7; i++)
            {
                var result = input.Step(start + step * (.063f * i), i != 2, leg, Sample);
                if (result == LiveMove.None) continue;
                Assert.That(result, Is.EqualTo(move));
                matches++;
            }
            Assert.That(matches, Is.EqualTo(1));
        }

        [Test]
        public void PredictionsOrWholeBodyVerticalMovementCannotFireAnAttack()
        {
            var input = new LiveStrikeIntent();
            var guard = new Vector3(.16f, -.20f, .30f);
            input.Step(guard, true, false, Sample);
            for (int i = 1; i <= 8; i++)
                Assert.That(input.Step(guard + Vector3.forward * (.09f * i), false, false, Sample),
                    Is.EqualTo(LiveMove.None));
            for (int i = 1; i <= 10; i++)
                Assert.That(input.Step(guard - Vector3.up * (.035f * i), true, false, Sample),
                    Is.EqualTo(LiveMove.None));
        }

        [Test]
        public void CalibrationToGuardDoesNotCountAsAnInwardStrike()
        {
            var input = new LiveStrikeIntent();
            for (int i = 0; i < 30; ++i)
                input.Step(new Vector3(1, 0, 0), true, false, Sample);
            for (int i = 0; i <= 15; ++i)
            {
                Vector3 point = Vector3.Lerp(new Vector3(1, 0, 0), new Vector3(.24f, -.17f, .34f),
                    Mathf.SmoothStep(0, 1, i / 15f));
                Assert.That(input.Step(point, true, false, Sample), Is.EqualTo(LiveMove.None));
            }
        }

        [Test]
        public void ColourFallbackRejectsPalmRotationAndCancelsTorsoDepthChange()
        {
            var fallback = new LivePalmDepth();
            Vector2 neutral = new Vector2(20, 28);
            for (int i = 0; i < 8; ++i) fallback.Estimate(neutral, 2.2f, 2.02f, i * Sample, out _);
            Assert.That(fallback.Estimate(new Vector2(27, 28), 2.2f, 0, .27f, out _), Is.False);
            Assert.That(fallback.Estimate(neutral * (2.2f / 2f), 2f, 0, .30f, out float movingBody), Is.True);
            Assert.That(2f - movingBody, Is.EqualTo(.18f).Within(.018f));
            Assert.That(fallback.Estimate(neutral * 1.18f, 2.2f, 0, .34f, out float movingFist), Is.True);
            Assert.That(2.2f - movingFist, Is.GreaterThan(.44f));
        }

        [Test]
        public void HitRequiresProximityToTheRenderedBody()
        {
            Vector3 hip = Vector3.up * .85f, chest = Vector3.up * 1.30f, head = Vector3.up * 1.60f;
            Assert.That(LiveDuel.TouchesBody(chest + Vector3.left * .21f, chest + Vector3.right * .21f,
                hip, chest, head, false), Is.True);
            Assert.That(LiveDuel.TouchesBody(chest + Vector3.forward * .61f, chest + Vector3.forward * .55f,
                hip, chest, head, false), Is.False);
        }
    }
}
