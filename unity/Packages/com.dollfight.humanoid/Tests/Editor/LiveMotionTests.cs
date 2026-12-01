using NUnit.Framework;
using UnityEngine;

namespace DollFight.Tests
{
    public sealed class LiveMotionTests
    {
        const float Sample = 1f / 30f;

        [Test]
        public void ARealCrossoverAndAnSdkLegSwapHaveDifferentContinuity()
        {
            var pair = new LiveLegIdentity();
            for (int i = 0; i <= 24; i++)
            {
                float x = Mathf.Lerp(-.16f, .15f, i / 24f);
                Vector3 a = new Vector3(x,-.76f,.15f), b = new Vector3(-x,-.76f,-.13f);
                bool swapped = i is >= 10 and < 18;
                Vector3 x0 = swapped ? b : a, x1 = swapped ? a : b;
                pair.Observe(x0*.58f,x0,x1*.58f,x1,Vector3.left*.13f,Vector3.right*.13f,
                    true,Sample,default,false);
                Assert.That(pair.Swapped,Is.EqualTo(swapped), "frame " + i);
            }
        }

        [Test]
        public void FootLeadIsRelativeToTheOtherFootAndExpires()
        {
            var steps = new LiveStepContext();
            for (int i=0;i<10;i++) steps.Observe(i*.024f,i*.024f,true,Sample);
            Assert.That(steps.RecentLead,Is.EqualTo(-1));
            for (int i=0;i<10;i++) steps.Observe(.24f+i*.023f,.24f,true,Sample);
            Assert.That(steps.RecentLead,Is.EqualTo(0));
            for (int i=0;i<20;i++) steps.Observe(0,0,false,Sample);
            Assert.That(steps.RecentLead,Is.EqualTo(-1));
        }

        [Test]
        public void ColourArmNeedsDistinctExposuresAndDirectedExtension()
        {
            var cue = new LiveColourReach(); cue.Reset();
            var compact = new Vector3(.12f,-.2f,.38f);
            Assert.That(cue.Observe(compact,1000),Is.EqualTo(LiveMove.None));
            Assert.That(cue.Observe(Vector3.forward*.91f,1000),Is.EqualTo(LiveMove.None));
            Assert.That(cue.Observe(Vector3.forward*.91f,1070),Is.EqualTo(LiveMove.Straight));
            cue.Reset(); cue.Observe(compact,2000);
            Assert.That(cue.Observe(new Vector3(.1f,.83f,.13f),2070),Is.EqualTo(LiveMove.None));
        }

        [Test]
        public void StationaryShoeNeedsFreshExposuresBelowHip()
        {
            var sole = new LiveSoleWitness(); var uv = new Vector2(.65f,.79f);
            for (int i=0;i<9;i++) sole.Observe(uv,1000,true);
            Assert.That(sole.Planted,Is.False);
            sole.Observe(uv,1067,true); sole.Observe(uv,1134,true);
            Assert.That(sole.Planted,Is.True);
            sole.Observe(uv+Vector2.up*.045f,1201,true);
            Assert.That(sole.Planted,Is.False);
            for (int i=0;i<6;i++) sole.Observe(uv,1300+67*i,false);
            Assert.That(sole.Planted,Is.False);
        }

        [Test]
        public void OneSwappedArmFrameCannotHandOneWristToTheOtherSide()
        {
            var pair=new LiveArmIdentity();
            Vector3 l=new Vector3(.12f,.22f,-.31f),r=new Vector3(-.04f,-.05f,-.19f);
            pair.Observe(l,r,true,Sample,l,r,true);
            pair.Observe(r,l,true,Sample,l,r,true);
            Assert.That(pair.Pending,Is.True);
            Assert.That(pair.Swapped,Is.False);
            pair.Observe(l,r,true,Sample,l,r,true);
            Assert.That(pair.Pending,Is.False);
            Assert.That(pair.ColourContinuous(r,l,Sample),Is.False);
            for(int i=0;i<2;i++) pair.Observe(r,l,true,Sample,l,r,true);
            Assert.That(pair.Swapped,Is.True);
        }

        [Test]
        public void GloveStopsAtNearSurfaceAndKeepsItsGrazingDirection()
        {
            Vector3 a=Vector3.zero,b=Vector3.up,approach=Vector3.back;
            var tip=new Vector3(.06f,.6f,.27f);
            var visible=LiveBodySurface.Outside(tip,a,b,.18f,approach,true);
            Assert.That(visible.x,Is.EqualTo(tip.x).Within(.0001f));
            Assert.That(visible.z,Is.LessThan(-.16f));
            Assert.That(Vector3.Distance(visible,Vector3.up*.6f),Is.EqualTo(.18f).Within(.0001f));
            var bystander=new Vector3(.25f,.6f,.15f);
            Assert.That(LiveBodySurface.Outside(bystander,a,b,.18f,approach,true),Is.EqualTo(bystander));
        }

        [Test]
        public void LegSpanPreservesTheHumanBendOnDifferentAvatarProportions()
        {
            Assert.That(LiveBalance.LegSpan(Vector3.down, Vector3.down, .45f, .35f), Is.EqualTo(.80f).Within(.001f));
            Assert.That(LiveBalance.LegSpan(Vector3.down, Vector3.forward, .45f, .35f),
                Is.EqualTo(Mathf.Sqrt(.45f * .45f + .35f * .35f)).Within(.001f));
        }

        [Test]
        public void BearingKneeCannotFoldInwardWhileSwingStillFollowsTheActor()
        {
            var hint = Vector3.left;
            var loaded = LiveStanceKnee.Pole(hint,Vector3.down,Vector3.forward,Vector3.forward,1);
            Assert.That(Vector3.Angle(loaded,Vector3.forward),Is.LessThan(22.1f));
            Assert.That(LiveStanceKnee.Pole(hint,Vector3.down,Vector3.forward,Vector3.forward,0),Is.EqualTo(hint));
        }

        [Test]
        public void LayeringAPerpendicularKickKeepsItsMeasuredExtension()
        {
            Vector3 leg = LiveBalance.SwingLeg(Vector3.right, Vector3.forward * .63f, .25f, .78f);
            Assert.That(leg.magnitude, Is.EqualTo(.78f).Within(.0001f));
            Assert.That(Vector3.Angle(Vector3.right, leg), Is.EqualTo(22.5f).Within(.01f));
        }

        [Test]
        public void CrouchRequiresSupportAndSurvivesBriefFootLoss()
        {
            Assert.That(LiveBalance.PelvisDrop(.49f, 0, false, .024f), Is.EqualTo(.024f));
            Assert.That(LiveBalance.PelvisDrop(.29f, .28f, true, 0), Is.EqualTo(.29f));
            Assert.That(LiveBalance.PelvisDrop(0, 0, false, .29f), Is.Zero);
        }

        [Test]
        public void QuietFloorAdjustmentIgnoresJumpsAndMovingAnkles()
        {
            var ground = new LiveGroundReference();
            for (int i = 0; i < 40; i++) ground.Observe(.075f, .01f, .01f, 0, Sample);
            Assert.That(ground.Offset, Is.EqualTo(.075f).Within(.001f));
            for (int i = 0; i < 40; i++) ground.Observe(.12f, 0, 0, .14f, Sample);
            for (int i = 0; i < 40; i++) ground.Observe(-.05f, .5f, 0, 0, Sample);
            Assert.That(ground.Offset, Is.EqualTo(.075f).Within(.001f));
            ground.Reset();
            Assert.That(ground.Offset, Is.Zero);
        }

        [Test]
        public void WalkingOnATiltedCameraPlaneDoesNotBecomeFlight()
        {
            var floor = new LiveGroundReference();
            var jump = new LiveTakeoff();
            for (int i = 0; i < 160; ++i)
            {
                var travel = Vector3.forward * (i * .009f);
                float height = travel.z * .085f;
                floor.ObserveSlope(travel, height, Sample);
                Assert.That(jump.Step(height, height, height + .015f, true, Sample), Is.False);
            }
            Assert.That(floor.Tilt(Vector3.forward), Is.EqualTo(.085f).Within(.012f));
            jump.Reset();
            jump.Step(0, 0, 0, true, Sample);
            for (int i = 1; i <= 5; ++i) jump.Step(i*.03f, i*.035f, i*.035f+.005f, true, Sample);
            Assert.That(jump.Flying, Is.True);
            Assert.That(jump.Step(.008f, .004f, .025f, true, Sample), Is.False);
        }

        [Test]
        public void FootAnchorStaysReachableWithoutLoweringOrMovingThePelvis()
        {
            var hip = new Vector3(.6f,.94f,.15f);
            var ankle = LiveBalance.ReachableAnchor(new Vector3(-.1f,.14f,.05f),hip,.85f);
            Assert.That(ankle.y, Is.EqualTo(.14f).Within(.0001f));
            Assert.That(Vector3.Distance(hip, ankle), Is.LessThanOrEqualTo(.851f));
        }

        [Test]
        public void StrikeClockKeepsContactTimesAndAcceleratesIntoContact()
        {
            const float hit = .40f, release = .65f, tick = .001f;
            float At(float t) => LiveActionPlayer.SourcePhase(t, hit, release);
            Assert.That(At(hit), Is.EqualTo(hit).Within(.0001f));
            Assert.That(At(release), Is.EqualTo(release).Within(.0001f));
            Assert.That((At(hit+tick)-At(hit-tick))/(2*tick), Is.InRange(1.58f,1.66f));
            Assert.That((At(release+tick)-At(release-tick))/(2*tick), Is.InRange(.58f,.66f));
            for (int i = 1; i <= 100; ++i) Assert.That(At(i*.01f), Is.GreaterThan(At((i-1)*.01f)));
        }

        [Test]
        public void SlowContinuousTravelReleasesAPlantedFoot()
        {
            var foot = new LiveFootPlant();
            foot.Reset(Vector3.zero, true);
            for (int i = 1; i < 81; ++i)
                foot.Observe(Vector3.right * .003f * i, .04f, .09f, true, Sample);
            Assert.That(foot.Planted, Is.False);
        }

        [Test]
        public void SingleLegSupportPinsTheShoeThroughSmallAnkleHeightDrift()
        {
            var foot = new LiveFootPlant();
            foot.Reset(Vector3.right * .1f, false);
            Assert.That(LiveBalance.SingleSupport(.086f,.67f,.71f,.82f,true,false), Is.True);
            Assert.That(LiveBalance.SingleSupport(.14f,.17f,.71f,.82f,true,true), Is.False);
            for(int i=0;i<8;i++)
            {
                foot.BearWeight(Vector3.right * (.12f + .004f * i));
                foot.Blend(Sample);
            }
            Assert.That(foot.Weight, Is.EqualTo(1f));
            Assert.That(foot.Anchor.x, Is.EqualTo(.12f).Within(.0001f));
        }

        [Test]
        public void ExtendedArmJoinsLaterInTheClipWithTimeLeftForContact()
        {
            float[] length = { .2f, .3f, .55f, .78f, .89f, .96f, .95f, .86f, .72f, .58f, .3f };
            float early = LiveActionPlayer.MatchLead(length, .32f, .50f, 1, .80f);
            float later = LiveActionPlayer.MatchLead(length, .90f, .50f, 1, .80f);
            Assert.That(later, Is.GreaterThan(early + .10f));
            Assert.That(later, Is.LessThanOrEqualTo(.4f - .045f));
        }

        [TestCase(false, "hit")]
        [TestCase(true, "block")]
        public void OnlyAConfirmedContactProducesOneDirectionalReaction(bool guard, string outcome)
        {
            var root = new GameObject("contact targets");
            try
            {
                Transform[] Make(Vector3 home)
                {
                    var bones = new Transform[19];
                    for (int i=0; i<bones.Length; i++)
                    {
                        bones[i] = new GameObject().transform;
                        bones[i].SetParent(root.transform);
                        bones[i].position = home + Vector3.up * (i == 0 ? .8f : i == 4 ? 1.6f : 1.3f);
                    }
                    return bones;
                }
                var first = Make(Vector3.left * .35f);
                var second = Make(Vector3.right * .35f);
                var duel = new LiveDuel();
                duel.SetTracking(0,true); duel.SetTracking(1,true);
                duel.SetDefense(1,guard,false);
                int count = 0; DuelContact contact = null;
                duel.Impact += value => { count++; contact = value; };
                duel.SampleStrike(0,1,false,Vector3.zero,Vector3.zero);
                duel.Tick(first, second, .9f);
                Assert.That(count, Is.Zero);
                for (int i=0; i<2; i++)
                {
                    duel.SampleStrike(0,1,false,second[5].position,second[5].position);
                    duel.Tick(first, second, 1 + i * Sample);
                }
                Assert.That(count, Is.EqualTo(1)); Assert.That(contact.outcome, Is.EqualTo(outcome));
                Assert.That(HumanoidReplay.StageToUnity(contact.position), Is.EqualTo(second[5].position));
                Assert.That(duel.Reaction(1, 1.07f).x, Is.GreaterThan(guard ? 3 : 6));
                Assert.That(duel.Reaction(0, 1.07f), Is.EqualTo(Vector3.zero));
                Assert.That(duel.Reaction(1, 2), Is.EqualTo(Vector3.zero));
            }
            finally { Object.DestroyImmediate(root); }
        }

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

        [TestCase(true, 1)]
        [TestCase(false, 0)]
        public void ContinuousLateralLiftNeedsAnIndependentKneeWitness(bool knee, int expected)
        {
            var input = new LiveStrikeIntent();
            input.Reset();
            for (int i=0; i<6; i++) input.Step(Vector3.zero, true, true, Sample, liftedKnee:false);
            int matches = 0;
            for (int i=1; i<15; i++)
            {
                var point = new Vector3(.046f*i,.064f*i,.012f*i);
                if (input.Step(point,true,true,Sample,liftedKnee:knee) == LiveMove.SideKick) matches++;
            }
            Assert.That(matches, Is.EqualTo(expected));
        }

        [TestCase(.96f, 0)]
        [TestCase(.76f, 1)]
        [TestCase(-1f, 1)]
        public void AnOpenArmedSweepCannotPrepareAStraightWhenTheElbowIsVisible(float earlyReach, int expected)
        {
            var intent = new LiveStrikeIntent();
            Vector3 start = new Vector3(.46f,-.20f,.23f);
            for (int i=0;i<9;i++) intent.Step(start,true,false,Sample,elbowReach:earlyReach);
            int moves = 0;
            for (int i=1;i<8;i++)
            {
                Vector3 point = start + new Vector3(-.018f,.035f,.078f)*i;
                if (intent.Step(point,true,false,Sample,elbowReach:.96f-i*.016f)==LiveMove.Straight) moves++;
            }
            Assert.That(moves, Is.EqualTo(expected));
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
