using NUnit.Framework;
using UnityEngine;

namespace DollFight.Tests
{
    public sealed class LiveMotionTests
    {
        const float Sample = 1f / 30f;

        [Test]
        public void PunchNeedsAnotherRetractionBeforeItCanFireAgain()
        {
            var stroke = new LivePunchStroke();
            Vector3 guard = new Vector3(.12f, -.12f, .39f);
            int hits = 0;
            for (int n = 0; n < 47; n++)
            {
                float reach = n < 8 ? 0 : n < 15 ? (n-8)/6f : n < 24 ? 1 :
                    n < 30 ? (30-n)/6f : n < 37 ? (n-30)/6f : 1;
                Vector3 wrist = guard + Vector3.forward * (.52f*reach);
                var move = stroke.Observe(wrist, true, Sample, .7f+.24f*reach);
                if (move == LiveMove.None) continue;
                Assert.That(move, Is.EqualTo(LiveMove.Straight));
                stroke.Consume(wrist,move);
                hits++;
            }
            Assert.That(hits,Is.EqualTo(2));
        }

        [Test]
        public void OpticalSweepRequiresBothElbowAndTorsoToAgree()
        {
            for (int condition = 0; condition < 3; condition++)
            {
                var arc = new LiveOpticalPunch();
                arc.Reset();
                arc.Observe(new Vector3(.57f,0,-.06f),new Vector3(.37f,0,.06f),-.22f,.49f,1000);
                var w = new Vector3(-.07f,.14f,.53f);
                var elbow = new Vector3(condition==1 ? .37f : .15f,0,.20f);
                float turn = condition==2 ? -.22f : .27f;
                var move = arc.Observe(w,elbow,turn,.50f,1100);
                Assert.That(move,Is.EqualTo(condition==0 ? LiveMove.Hook : LiveMove.None));
                Assert.That(arc.Observe(w,elbow,turn,.50f,1100),Is.EqualTo(LiveMove.None));
            }
        }

        [Test]
        public void ReappearingOpticalArmRequiresAnImprovingElbowAndTwoFreshConfirmations()
        {
            var stroke=new LiveOpticalPunch(); stroke.Reset();
            Assert.That(stroke.Observe(new Vector3(.36f,.12f,.76f),new Vector3(.31f,.13f,.31f),
                -.24f,.44f,1000,.40f),Is.EqualTo(LiveMove.None));
            Assert.That(stroke.Observe(new Vector3(-.17f,.08f,.67f),new Vector3(.18f,.12f,.32f),
                .13f,.48f,1067,.46f),Is.EqualTo(LiveMove.None));
            var finish=new Vector3(-.60f,-.24f,.67f);
            Assert.That(stroke.Observe(finish,new Vector3(-.34f,-.15f,.25f),.58f,.54f,1067,.52f),
                Is.EqualTo(LiveMove.None));
            Assert.That(stroke.Observe(finish,new Vector3(-.34f,-.15f,.25f),.58f,.54f,1134,.52f),
                Is.EqualTo(LiveMove.Hook));
        }

        [Test]
        public void GaitKeepsAQuietSoleAndFinishesAMovingStepOnTheFloor()
        {
            LiveActionPlayer.Prepare();
            var gait = new LiveGaitStep();
            gait.Reset(Vector3.zero,0);
            for (int i=0;i<40;i++)
                Assert.That(gait.Step(Vector3.right*(i%2==0 ? .018f : -.018f),0,Vector3.forward,
                    .85f,true,false,Sample).magnitude,Is.LessThan(.001f));
            float high = 0;
            Vector3 goal = Vector3.forward*.26f;
            for (int i=0;i<65;i++)
                high = Mathf.Max(high,gait.Step(goal,0,Vector3.forward,.85f,true,false,Sample).y);
            Assert.That(high,Is.GreaterThan(.01f));
            Assert.That(gait.Position.z,Is.EqualTo(goal.z).Within(.045f));
            Assert.That(gait.Position.y,Is.EqualTo(0).Within(.001f));
            Assert.That(gait.Contact,Is.EqualTo(1).Within(.001f));
            Assert.That(LiveActionPlayer.GaitSample(0,.36f).y,Is.GreaterThan(LiveActionPlayer.GaitSample(0,.72f).y));
            Assert.That(LiveActionPlayer.GaitSample(1,.36f).y,Is.LessThan(LiveActionPlayer.GaitSample(1,.62f).y));
        }

        [Test]
        public void BackAndForthAnkleNoiseCannotProvideAStepOrUnpinAStillShoe()
        {
            var travel=new LiveFootTravel();
            var shoe=new LiveGaitStep(); shoe.Reset(Vector3.zero,0);
            for (int i=0;i<18;i++)
                travel.Observe(new Vector3(.018f*Mathf.Sin(1.25f*i),0,.018f*Mathf.Sin(.95f*i)),Sample);
            Assert.That(travel.Still,Is.True);
            for (int i=0;i<20;i++)
                shoe.Step(Vector3.forward*.30f,0,Vector3.forward,.85f,true,travel.Still,Sample,travel.Speed);
            Assert.That(shoe.Position,Is.EqualTo(Vector3.zero));
            for (int i=0;i<6;i++) travel.Observe(Vector3.back*(i*.034f),Sample);
            Assert.That(travel.Speed,Is.GreaterThan(.5f));
            Assert.That(travel.Still,Is.False);
        }

        [Test]
        public void UnloadingAWideTrailingShoeStillConstrainsTheHeightOfItsHip()
        {
            Vector3 hip=Vector3.up*.85f, ankle=Vector3.back*.58f;
            float floor=LiveBalance.PelvisDropForShoe(hip,ankle,.85f);
            float swing=LiveBalance.PelvisDropForShoe(hip,ankle+Vector3.up*.04f,.85f);
            Assert.That(Vector3.Distance(hip-Vector3.up*floor,ankle),Is.EqualTo(.85f).Within(.002f));
            Assert.That(floor-swing,Is.EqualTo(.04f).Within(.001f));
        }

        [Test]
        public void VisibleTravellingShoeKeepsTheMeasuredTimeAndStopsAtTheObservedLanding()
        {
            var gait = new LiveGaitStep();
            gait.Reset(Vector3.zero,0);
            for (int i=1;i<=9;i++)
                gait.Step(Vector3.back*(i*.035f),0,Vector3.forward,.85f,true,false,Sample,1.05f);
            Assert.That(gait.Position.z,Is.LessThan(-.26f));
            for (int i=0;i<23;i++)
                gait.Step(Vector3.back*.315f,0,Vector3.forward,.85f,true,true,Sample,0);
            Assert.That(gait.Position.z,Is.EqualTo(-.315f).Within(.025f));
            Assert.That(gait.Contact,Is.EqualTo(1).Within(.001f));
        }

        [Test]
        public void HandStopsAtFirstCapsuleContactButCanPassBehindWithoutTeleporting()
        {
            Vector3 a=Vector3.down*.25f, b=Vector3.up*.25f;
            var crossing=LiveBodySurface.Slide(Vector3.forward*.4f,Vector3.back*.4f,a,b,.16f,Vector3.forward);
            Assert.That(crossing.z,Is.EqualTo(.16f).Within(.001f));
            Vector3 far= new Vector3(.02f,0,-.23f);
            Assert.That(LiveBodySurface.Slide(new Vector3(.22f,0,-.23f),far,a,b,.16f,Vector3.forward),Is.EqualTo(far));
            Vector3 cap=LiveBodySurface.Slide(Vector3.up*.7f,Vector3.zero,a,b,.16f,Vector3.forward);
            Assert.That(cap.y,Is.EqualTo(.41f).Within(.001f));
        }

        [Test]
        public void AClipChangeStartsAtTheLastVisibleHandAndRejoinsTheNewMotion()
        {
            var join = new LiveHandJoin();
            join.Record(Vector3.right*.20f,1f);
            join.Record(Vector3.right*.22f,1.02f);
            var fresh = new Vector3(0,.04f,.31f);
            Assert.That((join.Apply(fresh,2,1.03f)-Vector3.right*.22f).magnitude,Is.LessThan(.001f));
            join.Apply(fresh,2,1.05f);
            Assert.That((join.Apply(fresh,2,1.16f)-fresh).magnitude,Is.LessThan(.001f));
        }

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
        public void PairedBodyAxesCarryAContinuousTurnAcrossTheBackOfTheCamera()
        {
            float heading = 0;
            for (int i = 0; i <= 200; i += 2)
            {
                float observation = Mathf.DeltaAngle(0, -i);
                heading = LiveAnatomy.Heading(heading, observation, true, observation + 9, true, 255, Sample);
            }
            Assert.That(heading, Is.EqualTo(-200).Within(.01f));
            Assert.That(LiveAnatomy.Heading(heading, -18, true, -201, true, 255, Sample), Is.EqualTo(heading));
            Assert.That(LiveAnatomy.Heading(heading, 0, false, 0, false, 255, Sample), Is.EqualTo(heading));
        }

        [Test]
        public void FootRaisedInPlaceStaysAirborneUntilItsObservedDescent()
        {
            var foot = new LiveGaitStep();
            var anchor = new Vector3(.11f, .08f, .21f);
            foot.Reset(anchor, anchor.y);
            float clearance = LiveAnatomy.LiftEvidence(.13f, .13f, .16f, .83f);
            for (int i = 0; i < 24; i++)
                foot.Step(anchor, anchor.y, Vector3.forward, .83f, true, true, Sample, 0, clearance);
            Assert.That(foot.Position.y - anchor.y, Is.EqualTo(.13f).Within(.001f));
            Assert.That(foot.CanSupport, Is.False);
            Assert.That(LiveAnatomy.LiftEvidence(.013f, .12f, .2f, .83f), Is.Zero);
            for (int i = 0; i < 24; i++)
                foot.Step(anchor, anchor.y, Vector3.forward, .83f, true, true, Sample);
            Assert.That(Vector3.Distance(foot.Position, anchor), Is.LessThan(.001f));
            Assert.That(foot.CanSupport, Is.True);
        }

        [Test]
        public void KneePlaneAndLegReachStayBoundedWhenTheFootPointsAlongThePelvis()
        {
            foreach (float yaw in new[] {0f, 73f, 180f})
            {
                var turn = Quaternion.AngleAxis(yaw, Vector3.up);
                Vector3 forward = turn * Vector3.forward, outside = turn * Vector3.right;
                Vector3 line = LiveAnatomy.LegTarget(forward * 2, forward, outside, .41f, .42f, 0, 0, 1);
                Vector3 hinge = LiveAnatomy.HingePole(line, forward, forward, Vector3.down, -outside, 0, false, Sample);
                Assert.That(line.magnitude, Is.LessThan(.83f));
                Assert.That(Mathf.Abs(Vector3.Dot(hinge, line.normalized)), Is.LessThan(.001f));
                Assert.That(Vector3.Angle(hinge, Vector3.up), Is.LessThanOrEqualTo(50f));
                var target = LiveAnatomy.LegTarget(-outside*.6f + Vector3.down*.7f,
                    forward, outside, .41f, .42f, 1, 0, 0);
                Assert.That(Vector3.Dot(target, outside), Is.GreaterThan(-.09f));
            }
        }

        [Test]
        public void PlantedShoeKeepsItsWorldPatchThroughBriefDepthAndColourDisagreement()
        {
            var pin = new LiveSolePin();
            Vector3 floor = new Vector3(.2f, .08f, -.1f), other = floor + .26f * Vector3.right;
            Vector2 pixel = new Vector2(.4f,.6f);
            for (int i = 0; i < 8; i++) pin.Apply(floor, floor, floor.y, pixel, true, true, false, Sample);
            for (int i = 0; i < 7; i++)
                Assert.That(Vector3.Distance(pin.Apply(other, floor, floor.y, default, false, false, false, Sample),
                    floor), Is.LessThan(.001f));
            for (int i = 0; i < 5; i++)
                pin.Apply(other, floor, floor.y, pixel + .05f*Vector2.right, true, false, true, Sample);
            Assert.That(pin.Weight, Is.Zero);
        }

        [Test]
        public void RestingWristNeedsDistinctExposuresAndImmediatelyStartsReleasingForAPunch()
        {
            var hand = new LiveHandRest();
            Vector3 pose = new Vector3(.08f, .17f, .23f), badDepth = pose + .27f * Vector3.forward;
            hand.Sample(pose, 0, Sample, false);
            for (int n = 0; n < 7; ++n)
            {
                hand.Observe(pose, 1, n * Sample);
                hand.Sample(badDepth, n * Sample, Sample, false);
            }
            Assert.That(Vector3.Distance(hand.Sample(badDepth, .24f, Sample, false), badDepth), Is.LessThan(.01f));
            hand.Reset();
            for (int n = 1; n < 12; ++n)
            {
                hand.Observe(pose, n * 33, n * Sample);
                hand.Sample(pose, n * Sample, Sample, false);
            }
            Assert.That(Vector3.Distance(hand.Sample(badDepth, .40f, Sample, false), pose), Is.LessThan(.012f));
            Assert.That(hand.Sample(badDepth, .43f, Sample, true), Is.EqualTo(badDepth));
            hand.Observe(badDepth, 465, .47f);
            hand.Sample(pose, .47f, Sample, false);
            Assert.That(Vector3.Distance(hand.Sample(pose, .50f, Sample, false), badDepth), Is.GreaterThan(.08f));
        }

        [Test]
        public void StationaryShoeToleratesSlowAnklePixelDriftButReleasesOnARealStep()
        {
            var pin = new LiveSolePin();
            Vector3 ankle = new Vector3(.1f, .12f, .3f);
            Vector3 next = ankle + Vector3.right * .15f;
            Vector2 start = new Vector2(.38f, .92f);
            for (int i = 0; i < 8; ++i) pin.Apply(ankle, ankle, ankle.y, start, true, true, false, Sample);
            for (int i = 0; i < 60; ++i)
            {
                var pixel = start + Vector2.up * (.032f * i / 60f);
                var result = pin.Apply(next, ankle, ankle.y, pixel, true, false, false, Sample);
                Assert.That(Vector3.Distance(result, ankle), Is.LessThan(.001f));
            }
            for (int i = 0; i < 6; ++i)
                pin.Apply(next, ankle, ankle.y, start + new Vector2(.039f, .020f), true, false, false, Sample);
            Assert.That(pin.Weight, Is.Zero);
        }

        [Test]
        public void LimitingBackwardHipExtensionCarriesTheFootAndKneeTogether()
        {
            Vector3 leg = .73f*Vector3.back + .06f*Vector3.down;
            Vector3 pole = Vector3.ProjectOnPlane(Vector3.up, leg).normalized;
            Quaternion limit = LiveAnatomy.LimitSwingHip(leg, pole, Vector3.forward, Vector3.right, .42f, .40f, false);
            float along = (.42f*.42f + leg.sqrMagnitude - .4f*.4f)/(2*leg.magnitude);
            Vector3 thigh = along*leg.normalized + Mathf.Sqrt(.42f*.42f-along*along)*pole;
            var limited = limit * thigh;
            Assert.That(Mathf.Atan2(limited.z, -limited.y)*Mathf.Rad2Deg, Is.InRange(-34.1f, 122.1f));
            Assert.That(Vector3.Distance(limited,limit*leg), Is.EqualTo(.40f).Within(.001f));
        }

        [Test]
        public void LegPhraseFiresOnceOnDistinctRisingSamplesAndRejectsStepsAndGaps()
        {
            var intent = new LiveLegPhrase();
            Vector3 side = new Vector3(.58f, -.28f, .22f);
            for (int i = 0; i < 5; i++)
                Assert.That(intent.Observe(i*60, .13f, .16f, side, .83f), Is.EqualTo(LiveMove.None));
            Assert.That(intent.Observe(300, .33f, .12f, side, .83f), Is.EqualTo(LiveMove.None));
            Assert.That(intent.Observe(300, .70f, .55f, side, .83f), Is.EqualTo(LiveMove.None));
            Assert.That(intent.Observe(370, .68f, .55f, side, .83f), Is.EqualTo(LiveMove.SideKick));
            Assert.That(intent.Observe(430, .95f, .98f, side, .83f), Is.EqualTo(LiveMove.None));
            intent.Observe(490, .08f, 0, side, .83f);
            intent.Observe(550, .31f, .1f, side, .83f);
            Assert.That(intent.Observe(840, .83f, .8f, side, .83f), Is.EqualTo(LiveMove.None));
            Assert.That(intent.Observe(900, .65f, .57f, side, .83f), Is.EqualTo(LiveMove.SideKick));
            Assert.That(intent.Returning, Is.True);
        }

        [TestCase(.49f, .18f, LiveMove.SideKick)]
        [TestCase(.08f, .52f, LiveMove.FrontKick)]
        public void BehindThePelvisIsPreparationUntilADirectionAppears(float side, float forward, LiveMove expected)
        {
            var phrase = new LiveLegPhrase();
            var folded = new Vector3(.13f, -.4f, -.55f);
            phrase.Observe(0, .02f, 0, folded, .9f);
            phrase.Observe(66, .32f, .30f, folded, .9f);
            Assert.That(phrase.Observe(133, .55f, .55f, folded, .9f), Is.EqualTo(LiveMove.None));
            Assert.That(phrase.Observe(200, .68f, .71f, new Vector3(side, -.3f, forward), .9f),
                Is.EqualTo(expected));
        }

        [Test]
        public void LoadedToeStaysPutWhilePelvisFollowsTheLegThenReleases()
        {
            var stance = new LiveStanceDrive();
            Vector3 hip = Vector3.up, toe = Vector3.forward * .09f;
            for (int i = 0; i < 10; i++)
                stance.Step(hip, Vector3.up, toe, true, true, false, Sample);
            Assert.That(stance.Weight, Is.EqualTo(1));
            Vector3 travel = Vector3.forward*.22f;
            stance.Step(hip + Vector3.right*.14f, Vector3.up + travel, toe+travel, true, true, false, Sample);
            Assert.That(Vector3.Distance(stance.Root, hip+travel), Is.LessThan(.001f));
            Assert.That(stance.Toe, Is.EqualTo(toe));
            for (int i = 0; i < 8; i++) stance.Step(hip, Vector3.up, toe, false, false, true, Sample);
            Assert.That(stance.Weight, Is.Zero);
        }

        [Test]
        public void AsymmetricKneesMoveOnePelvisAboveTwoFixedSoles()
        {
            Vector3 left = new Vector3(-.16f,.72f,.16f), right = new Vector3(.17f,.72f,.22f);
            Vector3 expected = Vector3.right * .055f;
            float a = (left+expected).magnitude, b = (right+expected).magnitude;
            var shift = LiveAnatomy.ShiftBetweenFeet(left,right,a,b);
            float h0 = LiveAnatomy.HeightFromStance(left+shift,Vector3.zero,a);
            float h1 = LiveAnatomy.HeightFromStance(right+shift,Vector3.zero,b);
            Assert.That(h0, Is.EqualTo(h1).Within(.001f));
            Assert.That(shift.x, Is.GreaterThan(.03f));
            Assert.That(LiveAnatomy.ShiftBetweenFeet(left,left,a,b), Is.EqualTo(Vector3.zero));
        }

        [Test]
        public void AConfirmedJumpSurvivesOneMissingExposureAndReleasesAtTouchdown()
        {
            var jump = new LiveTakeoff();
            jump.Reset();
            jump.Step(-.09f, 0, 0, true, Sample);
            for (int i=1; i<=6; i++) jump.Step(-.09f+.035f*i,.02f*i,.02f*i,true,Sample);
            Assert.That(jump.Flying, Is.True);
            Assert.That(jump.Push, Is.GreaterThan(.4f));
            Assert.That(jump.Step(0,0,0,false,.060f), Is.True);
            Assert.That(jump.Step(0,.007f,.010f,true,Sample), Is.False);
            jump.Reset();
            Assert.That(jump.Step(.15f,.19f,.19f,false,.06f), Is.False);
        }

        [Test]
        public void SingleLegLiftNeedsTheOtherShoeAndPelvisToLeaveTheFloorBeforeFlight()
        {
            var flight = new LiveOpticalTakeoff();
            flight.Observe(0,.85f,.53f,.22f,1f,.50f,2f,0,true);
            flight.Observe(66,.85f,.50f,.22f,1.04f,.50f,2f,0,true);
            flight.Observe(132,.85f,.47f,.22f,1.08f,.50f,2f,0,true);
            Assert.That(flight.Flying, Is.False);
            flight.Observe(198,.79f,.43f,.22f,1.16f,.50f,2f,0,true);
            Assert.That(flight.Flying, Is.True);
            Assert.That(flight.Height, Is.EqualTo(.136f).Within(.005f));
            flight.Observe(198,.85f,.50f,.22f,1f,.50f,2f,0,true);
            Assert.That(flight.Flying, Is.True);
            flight.Observe(264,.85f,.53f,.22f,1f,.50f,2f,0,true);
            Assert.That(flight.Flying, Is.False);
        }

        [Test]
        public void TwoHighExposuresCanConfirmFlightWhenDepthLosesTheSupportShoe()
        {
            var flight = new LiveOpticalTakeoff();
            flight.Observe(0,.87f,.55f,.2f,1f,.50f,2f,0,true);
            flight.Observe(67,.87f,.55f,.2f,1f,.50f,2f,0,true);
            flight.Observe(133,.80f,.46f,.2f,1f,.50f,2f,float.NaN,true);
            Assert.That(flight.Flying, Is.False);
            flight.Observe(200,.80f,.45f,.2f,1f,.50f,2f,float.NaN,true);
            Assert.That(flight.Flying, Is.True);
        }

        [Test]
        public void RecedingFromTheLensWithBothShoesOnTheFloorCannotTriggerAJump()
        {
            var flight = new LiveOpticalTakeoff();
            for (int i=0; i<9; i++)
            {
                float depth = 2f + Mathf.Max(0,i-3)*.1f;
                flight.Observe(66*i, .5f+.72f/depth, .5f+.12f/depth, .44f/depth,
                    1f+.018f*i,.5f,depth,.01f*i,true);
                Assert.That(flight.Flying, Is.False);
            }
        }

        [Test]
        public void ForearmPassesTheAntipodeWithoutRollingTheHandAroundItsAxis()
        {
            var frame = new LiveForearmFrame();
            var previous = Quaternion.identity;
            for (int i = 0; i <= 215; i++)
            {
                Vector3 ray = Quaternion.AngleAxis(i, Vector3.up) * Vector3.right;
                Quaternion rotation = frame.Step(ray, Vector3.right, Quaternion.identity, Sample);
                Assert.That(Vector3.Angle(ray, rotation * Vector3.right), Is.LessThan(.1f));
                Assert.That(Quaternion.Angle(previous, rotation), Is.LessThan(5f));
                previous = rotation;
            }
            Assert.That(Quaternion.Angle(previous, frame.Step(Vector3.zero, Vector3.right,
                Quaternion.identity, Sample)), Is.LessThan(.1f));
            frame.Reset();
            Assert.That(Quaternion.Angle(frame.Step(Vector3.right, Vector3.right,
                Quaternion.identity, Sample), Quaternion.identity), Is.LessThan(.1f));
        }

        [TestCase(-1)]
        [TestCase(1)]
        public void ReachingMovesTheShoulderSocketForwardOnEitherSide(int side)
        {
            Vector3 outward = side * Vector3.right;
            Quaternion rest = LiveAnatomy.ClavicleSwing(outward, outward, Vector3.forward);
            Assert.That(Quaternion.Angle(Quaternion.identity, rest), Is.LessThan(.01f));
            Quaternion reach = LiveAnatomy.ClavicleSwing(Vector3.forward, outward, Vector3.forward);
            Vector3 socket = reach * outward;
            Assert.That(Vector3.Dot(socket, Vector3.forward), Is.EqualTo(Mathf.Sin(15 * Mathf.Deg2Rad)).Within(.001f));
            Assert.That(Vector3.Dot(socket, outward), Is.GreaterThan(.95f));
        }

        [Test]
        public void OpenPalmVetoExpiresAndAClosedPalmReleasesItImmediately()
        {
            var hand = new LivePalmEvidence();
            hand.Observe(.20f, 1); hand.Observe(.45f, 1.04f);
            Assert.IsTrue(hand.OpenAt(1.23f));
            hand.Observe(.9f, 1.02f);
            Assert.IsTrue(hand.OpenAt(1.23f));
            Assert.IsFalse(hand.OpenAt(1.30f));
            hand.Observe(.25f, 2); hand.Observe(.78f, 2.04f);
            Assert.IsFalse(hand.OpenAt(2.04f));
        }

        [Test]
        public void RaisingALowArmNeedsANewPreparationBeforeItCanBeReadAsAHook()
        {
            var cue = new LiveOpticalPunch();
            var low = new Vector3(.25f,-.86f,.12f);
            cue.Observe(low, .5f*low, 0, .9f, 1000);
            cue.Observe(low, .5f*low, 0, .9f, 1060);
            cue.Observe(new Vector3(-.17f,-.33f,.65f), Vector3.down*.3f, .4f, .9f, 1130);
            Assert.IsTrue(cue.RisingFromRest);
            cue.Observe(new Vector3(.2f,-.24f,.30f), Vector3.down*.3f, 0, .9f, 1200);
            Assert.IsFalse(cue.RisingFromRest);
            cue.Observe(low, .5f*low, 0, .9f, 1300);
            cue.Observe(low, .5f*low, 0, .9f, 1300);
            Assert.IsFalse(cue.RisingFromRest);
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
