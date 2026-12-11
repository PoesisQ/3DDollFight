using NUnit.Framework;
using UnityEngine;

namespace DollFight.Tests
{
    public sealed class LiveGestureTests
    {
        LiveGestureInput input;
        LiveSensorPose pose;

        [SetUp]
        public void SetUp()
        {
            input = new LiveGestureInput();
            pose = new LiveSensorPose();
            foreach (int joint in new[] { 0, 2, 4, 5, 7, 8, 10, 12, 13, 16, 17 }) pose.visible[joint] = true;
            pose.joints[2] = Vector3.up * .36f;
            pose.joints[4] = Vector3.up * .78f;
            pose.joints[5] = new Vector3(-.18f, .50f, 0);
            pose.joints[8] = new Vector3(.18f, .50f, 0);
            pose.joints[12] = new Vector3(-.12f, -.43f, .02f);
            pose.joints[16] = new Vector3(.12f, -.43f, .02f);
            pose.joints[13] = new Vector3(-.12f, -.86f, 0);
            pose.joints[17] = new Vector3(.12f, -.86f, 0);
            Reach(0, .12f);
            Reach(1, .12f);
        }

        void Reach(int side, float z, float x = 0, float y = -.09f)
        {
            int shoulder = side == 0 ? 5 : 8;
            pose.joints[shoulder + 2] = pose.joints[shoulder] + new Vector3(x, y, z);
        }

        void Strike(LiveMove move, int side)
        {
            Assert.That(input.Strikes.Count, Is.EqualTo(1));
            Assert.That(input.Strikes[0].move, Is.EqualTo(move));
            Assert.That(input.Strikes[0].side, Is.EqualTo(side));
        }

        [Test]
        public void EachHandHasItsOwnHysteresisAndObservationExpiry()
        {
            input.ObserveHand(0, .58f, 0);
            input.ObserveHand(1, .35f, 0);
            input.ObserveHand(0, .45f, .1f);
            input.ObserveHand(1, .48f, .1f);
            Assert.That(input.Shape(0, .1f), Is.EqualTo(LiveHandShape.Fist));
            Assert.That(input.Shape(1, .1f), Is.EqualTo(LiveHandShape.Open));
            input.ObserveHand(0, .44f, .2f);
            input.ObserveHand(1, .49f, .2f);
            Assert.That(input.Shape(0, .2f), Is.EqualTo(LiveHandShape.Transition));
            Assert.That(input.Shape(1, .2f), Is.EqualTo(LiveHandShape.Transition));
            input.ObserveHand(1, .23f, .5f);
            input.ObserveHand(1, -1f, 1.4f);
            Assert.That(input.Shape(1, 2.0f), Is.EqualTo(LiveHandShape.Open));
            Assert.That(input.Shape(1, 2.001f), Is.EqualTo(LiveHandShape.Untracked));
            input.ObserveHand(1, .42f, 2.1f);
            Assert.That(input.Shape(1, 2.1f), Is.EqualTo(LiveHandShape.Transition));
        }

        [Test]
        public void ATrackedFistCannotGuardAndStationarySkeletonHandCan()
        {
            input.ObserveHand(0, .8f, 0);
            input.Sample(pose, 0);
            Assert.That(input.Guard(0), Is.False);
            Assert.That(input.Guard(1), Is.True);
            Reach(1, .42f);
            input.Sample(pose, .10f);
            Strike(LiveMove.Jab, 1);
            Assert.That(input.Guard(1), Is.False);
            input.ObserveHand(0, .20f, .12f);
            input.Sample(pose, .12f);
            Assert.That(input.Guard(0), Is.True);
            Reach(0, .45f);
            input.Sample(pose, .23f);
            Assert.That(input.Strikes, Is.Empty);
        }

        [Test]
        public void MissingOneHandHoldsItsGrantThenFallsBackWhileTheOtherKeepsTracking()
        {
            input.ObserveHand(0, .2f, 0);
            input.ObserveHand(1, .8f, 0);
            input.Sample(pose, 0);
            input.ObserveHand(1, .8f, 1.35f);
            input.Sample(pose, 1.35f);
            Reach(0, .44f);
            input.Sample(pose, 1.48f);
            Assert.That(input.Strikes, Is.Empty);
            Reach(0, .13f);
            input.Sample(pose, 1.55f);
            Reach(0, .44f);
            input.Sample(pose, 1.65f);
            Strike(LiveMove.Jab, 0);
            Assert.That(input.Shape(1, 1.65f), Is.EqualTo(LiveHandShape.Fist));
        }

        [Test]
        public void ArmMustRetractBeforeAnotherFullStrikeAndAnExtendedFlickOnlyGrazesOnce()
        {
            input.ObserveHand(0, .82f, 0);
            input.Sample(pose, 0);
            Reach(0, .23f);
            input.Sample(pose, .06f);
            Assert.That(input.Strikes, Is.Empty);
            Reach(0, .43f);
            input.Sample(pose, .14f);
            Strike(LiveMove.Jab, 0);
            Assert.That(input.Phase(0, .14f), Is.EqualTo(LiveArmPhase.Striking));
            input.EndStrike(0, .15f);
            Reach(0, .45f);
            input.Sample(pose, .17f);
            Assert.That(input.Phase(0, .17f), Is.EqualTo(LiveArmPhase.Cooldown));
            Reach(0, .39f);
            input.Sample(pose, .21f);
            Reach(0, .45f);
            input.Sample(pose, .25f);
            Strike(LiveMove.Glancing, 0);
            Reach(0, .50f);
            input.Sample(pose, .28f);
            Assert.That(input.Strikes, Is.Empty);
            Reach(0, .13f);
            input.Sample(pose, .48f);
            Reach(0, .45f);
            input.Sample(pose, .59f);
            Strike(LiveMove.Jab, 0);
        }

        [Test]
        public void BothArmsCanCommitInOneSampleAndJitterCannotAccumulateStroke()
        {
            input.Sample(pose, 0);
            for (int i = 1; i <= 18; i++)
            {
                Reach(0, .12f + (i % 2) * .04f);
                input.Sample(pose, i * .02f);
                Assert.That(input.Strikes, Is.Empty);
            }
            Reach(0, .44f);
            Reach(1, .44f);
            input.Sample(pose, .47f);
            Assert.That(input.Strikes.Count, Is.EqualTo(2));
            Assert.That(input.Strikes[0].move, Is.EqualTo(LiveMove.Jab));
            Assert.That(input.Strikes[0].side, Is.Zero);
            Assert.That(input.Strikes[1].move, Is.EqualTo(LiveMove.Jab));
            Assert.That(input.Strikes[1].side, Is.EqualTo(1));
        }

        [Test]
        public void ParkingASlowReachInMidairMakesTheNextShortFlickGlance()
        {
            input.ObserveHand(0, .82f, 0);
            input.Sample(pose, 0);
            for (int i = 1; i <= 4; i++)
            {
                Reach(0, .12f + i * .07f);
                input.Sample(pose, i * .10f);
                Assert.That(input.Strikes, Is.Empty);
            }
            input.Sample(pose, .48f);
            input.Sample(pose, .60f);
            Reach(0, .46f);
            input.Sample(pose, .64f);
            Strike(LiveMove.Glancing, 0);
        }

        [Test]
        public void ChargeRequiresContinuousFistThenSurvivesTheForwardRelease()
        {
            input.ObserveHand(1, .8f, 0);
            Reach(1, .035f);
            input.Sample(pose, 0);
            input.Sample(pose, .21f);
            Assert.That(input.Chambering(1), Is.False);
            input.Sample(pose, .23f);
            Assert.That(input.Chambering(1), Is.True);
            Reach(1, .18f);
            input.Sample(pose, .29f);
            Assert.That(input.Chambering(1), Is.True);
            Reach(1, .37f);
            input.Sample(pose, .36f);
            Strike(LiveMove.Heavy, 1);
            Assert.That(input.Chambering(1), Is.False);
        }

        [Test]
        public void WindupMaskTracksOnlyThePreparingArmAndLeg()
        {
            input.ObserveHand(0, .86f, 0);
            input.ObserveHand(1, .23f, 0);
            Reach(0, .04f);
            input.Sample(pose, 0);
            Assert.That(input.WindupMask, Is.EqualTo(1));
            pose.joints[17] += Vector3.up * .13f;
            input.Sample(pose, .12f);
            Assert.That(input.WindupMask, Is.EqualTo(1 | 8));
            input.InterruptWindup();
            Assert.That(input.WindupMask, Is.Zero);
        }

        [Test]
        public void ChangingToOpenOrBeingInterruptedClearsTheChargedWindup()
        {
            input.ObserveHand(0, .8f, 0);
            Reach(0, .04f);
            input.Sample(pose, 0);
            input.Sample(pose, .24f);
            Assert.That(input.Chambering(0), Is.True);
            input.InterruptWindup();
            input.Sample(pose, .48f);
            Assert.That(input.WindingUp, Is.False);
            Reach(0, .13f);
            input.Sample(pose, .54f);
            Reach(0, .03f);
            input.Sample(pose, .62f);
            input.Sample(pose, .86f);
            Assert.That(input.Chambering(0), Is.True);
            input.ObserveHand(0, .22f, .87f);
            input.Sample(pose, .88f);
            Assert.That(input.Chambering(0), Is.False);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void DirectionAndStartHeightDistinguishHookAndUppercut(bool upper)
        {
            input.ObserveHand(0, .8f, 0);
            Reach(0, .19f, upper ? 0 : -.26f, upper ? -.30f : -.10f);
            input.Sample(pose, 0);
            Reach(0, .21f, upper ? 0 : -.08f, upper ? -.14f : -.10f);
            input.Sample(pose, .08f);
            Reach(0, .22f, upper ? 0 : .11f, upper ? .04f : -.10f);
            input.Sample(pose, .16f);
            Strike(upper ? LiveMove.Uppercut : LiveMove.Hook, 0);
        }

        [TestCase(.10f, true)]
        [TestCase(.16f, false)]
        public void PalmPushRequiresTwoOpenHandsCrossingTheSpeedThresholdTogether(float lag, bool expected)
        {
            input.ObserveHand(0, .2f, 0);
            input.ObserveHand(1, .2f, 0);
            input.Sample(pose, 0);
            Reach(0, .28f);
            Reach(1, .17f);
            input.Sample(pose, .10f);
            Assert.That(input.PalmStartup, Is.True);
            Assert.That(input.WindupMask, Is.EqualTo(3));
            Assert.That(input.Guard(0) || input.Parry(0, .10f), Is.False);
            Reach(1, .17f + lag * 1.6f);
            input.Sample(pose, .10f + lag);
            if (expected)
            {
                Strike(LiveMove.PalmPush, 0);
                Assert.That(input.Parry(0, .10f + lag), Is.False);
            }
            else Assert.That(input.Strikes, Is.Empty);
            input.Sample(pose, .13f + lag);
            Assert.That(input.Strikes, Is.Empty);
        }

        [Test]
        public void OutwardOpenParryUsesProfileWindowAndFighterWideCooldown()
        {
            input.ObserveHand(0, .2f, 0);
            input.ObserveHand(1, .2f, 0);
            input.Sample(pose, 0);
            Reach(0, .12f, -.06f);
            input.Sample(pose, .06f);
            Assert.That(input.Parry(0, .30f), Is.True);
            Assert.That(input.WindupMask, Is.Zero);
            Assert.That(input.Parry(0, .32f), Is.False);
            Assert.That(input.Parry(0, .32f, .30f), Is.True);
            input.Sample(pose, .34f);
            Reach(1, .12f, .07f);
            input.Sample(pose, .40f);
            Assert.That(input.Parry(1, .40f), Is.False);
            input.Sample(pose, .58f);
            Reach(1, .12f, .14f);
            input.Sample(pose, .64f);
            Assert.That(input.Parry(1, .64f), Is.True);
        }

        [Test]
        public void RepeatedUnretractedPalmPushKeepsBothWeaponVolumesForItsGlancingContact()
        {
            input.ObserveHand(0, .1f, 0);
            input.ObserveHand(1, .1f, 0);
            input.Sample(pose, 0);
            Reach(0, .40f);
            Reach(1, .40f);
            input.Sample(pose, .12f);
            Strike(LiveMove.PalmPush, 0);
            Assert.That(input.Strikes[0].forceGlancing, Is.False);
            Reach(0, .36f);
            Reach(1, .36f);
            input.Sample(pose, .21f);
            Reach(0, .45f);
            Reach(1, .45f);
            input.Sample(pose, .27f);
            Strike(LiveMove.PalmPush, 0);
            Assert.That(input.Strikes[0].forceGlancing, Is.True);
            Assert.That(input.Phase(0, .27f), Is.EqualTo(LiveArmPhase.Glancing));
            Assert.That(input.Phase(1, .27f), Is.EqualTo(LiveArmPhase.Glancing));
        }

        [Test]
        public void EarlierPalmCanRearmWhenItWasStationaryAtPairedRelease()
        {
            input.ObserveHand(0, .1f, 0);
            input.ObserveHand(1, .1f, 0);
            input.Sample(pose, 0);
            Reach(0, .36f);
            input.Sample(pose, .10f);
            Reach(1, .40f);
            input.Sample(pose, .18f);
            Strike(LiveMove.PalmPush, 0);
            input.EndStrike(0, .19f);
            input.EndStrike(1, .19f);
            Reach(0, .12f);
            Reach(1, .12f);
            input.Sample(pose, .40f);
            Reach(0, .40f);
            Reach(1, .40f);
            input.Sample(pose, .52f);
            Strike(LiveMove.PalmPush, 0);
            Assert.That(input.Strikes[0].forceGlancing, Is.False);
        }

        [Test]
        public void AFirstPairedPushCanStartFromAnAlreadyOpenGuard()
        {
            input.ObserveHand(0, .1f, 0);
            input.ObserveHand(1, .1f, 0);
            Reach(0, .31f);
            Reach(1, .31f);
            input.Sample(pose, 0);
            input.Sample(pose, .18f);
            Assert.That(input.Guard(0) && input.Guard(1), Is.True);
            Reach(0, .49f);
            Reach(1, .49f);
            input.Sample(pose, .26f);
            Strike(LiveMove.PalmPush, 0);
            Assert.That(input.Strikes[0].forceGlancing, Is.False);
        }

        [Test]
        public void AShortHighSpeedStrikeWhileWeakenedGrazesWithoutAFullStroke()
        {
            input.ObserveHand(1, .84f, 0);
            input.Sample(pose, 0, true);
            Reach(1, .19f);
            input.Sample(pose, .04f, true);
            Strike(LiveMove.Glancing, 1);
            Reach(1, .26f);
            input.Sample(pose, .08f, true);
            Assert.That(input.Strikes, Is.Empty);
        }

        [Test]
        public void LostWristOrLongGapDoesNotSweepBetweenUnrelatedMeasurements()
        {
            input.Sample(pose, 0);
            pose.visible[7] = false;
            input.Sample(pose, .05f);
            Reach(0, .47f);
            pose.visible[7] = true;
            input.Sample(pose, .10f);
            Assert.That(input.Strikes, Is.Empty);
            Reach(1, .47f);
            input.Sample(pose, .60f);
            Assert.That(input.Strikes, Is.Empty);
            Assert.That(input.Guard(0), Is.True);
        }

        [Test]
        public void HeldOpticalWristUsesItsOwnCadenceAndSourceChangePrimesAZeroVelocitySample()
        {
            pose.wristFromHand[0] = true;
            pose.wristTime[0] = .10f;
            input.Sample(pose, .10f, true);
            input.Sample(pose, .18f, true);
            input.Sample(pose, .23f, true);
            Reach(0, .25f);
            pose.wristTime[0] = .25f; // .13 m in .15 s, across multiple body packets.
            input.Sample(pose, .25f, true);
            Assert.That(input.Strikes, Is.Empty);
            pose.wristFromHand[0] = false;
            Reach(0, .45f);
            input.Sample(pose, .27f, true);
            Assert.That(input.Strikes, Is.Empty);
            Reach(0, .52f);
            input.Sample(pose, .31f, true);
            Strike(LiveMove.Glancing, 0);
        }

        [Test]
        public void VerifiedOpticalHandoffCompletesTheExistingPunchWithoutCountingTheSensorOffset()
        {
            input.ObserveHand(0, .8f, 0);
            input.Sample(pose, 0);
            Reach(0, .30f);
            input.Sample(pose, .06f);
            Assert.That(input.Strikes, Is.Empty);
            pose.wristFromHand[0] = true;
            pose.wristTime[0] = .09f;
            Reach(0, .43f);
            input.Sample(pose, .09f);
            Assert.That(input.Strikes, Is.Empty);
            pose.wristTime[0] = .13f;
            Reach(0, .55f);
            input.Sample(pose, .13f);
            Strike(LiveMove.Jab, 0);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void ATrackedLiftCanUseTheAnkleOrKneeAndStaysSpentUntilLowered(bool knee)
        {
            input.Sample(pose, 0);
            pose.joints[17] += Vector3.up * .13f;
            input.Sample(pose, .08f);
            Assert.That(input.KickStartup, Is.True);
            pose.joints[17] += new Vector3(0, .14f, knee ? .02f : .20f);
            pose.joints[16] += Vector3.forward * (knee ? .20f : .03f);
            input.Sample(pose, .17f);
            Strike(LiveMove.Kick, 1);
            Assert.That(input.Strikes[0].knee, Is.EqualTo(knee));
            pose.joints[17] += Vector3.forward * .18f;
            input.Sample(pose, .25f);
            Assert.That(input.Strikes, Is.Empty);
        }

        [Test]
        public void CrouchingDoesNotRaiseAPlantedFootAndLateralTiltUsesHeight()
        {
            input.Sample(pose, 0);
            pose.hipDrop = .28f;
            pose.joints[17] += new Vector3(0, .28f, .20f);
            input.Sample(pose, .10f);
            Assert.That(input.Crouching && input.Dodging, Is.True);
            Assert.That(input.KickStartup, Is.False);
            Assert.That(input.Strikes, Is.Empty);
            pose.hipDrop = 0;
            pose.joints[4] = new Vector3(.32f, .76f, .09f);
            input.Sample(pose, .18f);
            Assert.That(input.Dodging && input.ForwardLean, Is.True);
            Assert.That(input.Crouching, Is.False);
        }

        [Test]
        public void OrbUsesDepthSeparationAndReleasesOnlyOnThePairedPush()
        {
            Vector3 across = new Vector3(1, 0, 1).normalized;
            void Cup(float time, float depth)
            {
                pose.joints[7] = new Vector3(-.025f, .40f, .15f);
                pose.joints[10] = new Vector3(.025f, .40f, .15f + depth);
                for (int side = 0; side < 2; side++)
                {
                    input.ObserveHand(side, .12f, time);
                    pose.palmTime[side] = time;
                    pose.palmNormal[side] = side == 0 ? across : -across;
                }
                input.Sample(pose, time);
            }
            Cup(0, .05f);
            float initial = input.OrbRadius;
            Assert.That(initial, Is.GreaterThan(0));
            Cup(.12f, .17f);
            float expanded = input.OrbRadius;
            Assert.That(expanded, Is.GreaterThan(initial * 2));
            Assert.That(input.ReleasedOrbRadius, Is.Zero);
            Assert.That(input.Guard(0) || input.Guard(1), Is.False);
            pose.joints[7].z += .12f;
            pose.palmNormal[0] = pose.palmNormal[1] = Vector3.forward;
            input.Sample(pose, .18f);
            Assert.That(input.ReleasedOrbRadius, Is.Zero);
            pose.joints[10].z += .12f;
            input.Sample(pose, .23f);
            Assert.That(input.ReleasedOrbRadius, Is.EqualTo(expanded));
            Assert.That(input.OrbRadius, Is.Zero);
            Assert.That(input.Strikes, Is.Empty);
            input.Sample(pose, .25f);
            Assert.That(input.ReleasedOrbRadius, Is.Zero);
            Assert.That(input.Strikes, Is.Empty);
        }

        [Test]
        public void BacksParallelPalmsAndExpiredObservationsCannotCharge()
        {
            for (int side = 0; side < 2; side++)
            {
                input.ObserveHand(side, .2f, 0);
                pose.palmTime[side] = 0;
                pose.palmNormal[side] = side == 0 ? Vector3.left : Vector3.right;
            }
            input.Sample(pose, 0);
            Assert.That(input.OrbRadius, Is.Zero);
            pose.palmNormal[0] = Vector3.right;
            input.Sample(pose, .03f);
            Assert.That(input.OrbRadius, Is.Zero);
            pose.palmNormal[1] = Vector3.left;
            input.Sample(pose, .06f);
            Assert.That(input.OrbRadius, Is.Positive);
            input.Sample(pose, .16f);
            Assert.That(input.OrbRadius, Is.Zero);
        }

        void MakeW()
        {
            pose.visible[6] = pose.visible[9] = true;
            pose.joints[6] = new Vector3(-.39f, .42f, .04f);
            pose.joints[9] = new Vector3(.39f, .42f, .04f);
            Reach(0, .06f, -.20f, .18f);
            Reach(1, .06f, .20f, .18f);
        }

        [Test]
        public void OverheadTeleportFiresOnceAndDoesNotTriggerUltimate()
        {
            MakeW();
            pose.joints[6].y = pose.joints[9].y = .80f;
            pose.joints[7].y = pose.joints[10].y = 1.05f;
            input.Sample(pose, 0);
            input.Sample(pose, .24f);
            input.Sample(pose, .39f);
            Assert.That(input.TeleportGesture, Is.False);
            input.Sample(pose, .41f);
            Assert.That(input.TeleportGesture, Is.True);
            Assert.That(input.ContinuousWave, Is.False);
            input.Sample(pose, .59f);
            Assert.That(input.TeleportGesture, Is.False);
            Assert.That(input.SkillGesture, Is.EqualTo(DuelSkill.None));
        }

        [TestCase(0)]
        [TestCase(1)]
        public void OneRaisedHandFiresWithoutFingerTrackingAndStopsWhenLowered(int raised)
        {
            Reach(raised, .06f, y: .50f);
            Reach(1 - raised, .02f, y: -.48f);
            foreach (float time in new[] { 0f, .16f, .31f })
            {
                input.Sample(pose, time);
                Assert.That(input.ContinuousWave, Is.EqualTo(time >= .30f));
                Assert.That(input.Guard(0) || input.Guard(1), Is.False);
            }
            Assert.That(input.OrbRadius, Is.Zero);
            Reach(raised, .06f, y: .05f);
            input.Sample(pose, .38f);
            Assert.That(input.ContinuousWave, Is.False);
        }

        [Test]
        public void LosingTheLoweredWristRestartsTheWaveHold()
        {
            Reach(0, .06f, y: .50f);
            Reach(1, .02f, y: -.48f);
            input.Sample(pose, 0);
            input.Sample(pose, .2f);
            pose.visible[10] = false;
            input.Sample(pose, .25f);
            pose.visible[10] = true;
            input.Sample(pose, .3f);
            input.Sample(pose, .5f);
            Assert.That(input.ContinuousWave, Is.False);
            input.Sample(pose, .61f);
            Assert.That(input.ContinuousWave, Is.True);
        }

        [TestCase(.21f)]
        [TestCase(.51f)]
        public void GuardAndTwoForwardPalmsDoNotFireContinuousWaves(float reach)
        {
            Reach(0, reach);
            Reach(1, reach);
            pose.palmNormal[0] = pose.palmNormal[1] = Vector3.forward;
            foreach (float time in new[] { 0f, .16f, .31f })
            {
                pose.palmTime[0] = pose.palmTime[1] = time;
                input.ObserveHand(0, .2f, time);
                input.ObserveHand(1, .2f, time);
                input.Sample(pose, time);
                Assert.That(input.ContinuousWave, Is.False);
                Assert.That(input.Guard(0) && input.Guard(1), Is.True);
            }
        }

        [Test]
        public void WHoldEmitsOneUltimateWithoutHandObservations()
        {
            MakeW();
            input.Sample(pose, 0);
            input.Sample(pose, .25f);
            input.Sample(pose, .49f);
            Assert.That(input.SkillGesture, Is.EqualTo(DuelSkill.None));
            input.Sample(pose, .51f);
            Assert.That(input.SkillGesture, Is.EqualTo(DuelSkill.Super));
            Assert.That(input.ContinuousWave, Is.False);
            input.Sample(pose, .65f);
            Assert.That(input.SkillGesture, Is.EqualTo(DuelSkill.None));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void GuardAndFullyRaisedArmsDoNotTriggerW(bool overhead)
        {
            MakeW();
            if (overhead)
            {
                pose.joints[6].y = pose.joints[9].y = .81f;
                pose.joints[7].y = pose.joints[10].y = 1.08f;
            }
            else
            {
                pose.joints[6].x = -.21f;
                pose.joints[9].x = .21f;
                Reach(0, .22f, -.04f, .09f);
                Reach(1, .22f, .04f, .09f);
                input.ObserveHand(0, .2f, 0);
                input.ObserveHand(1, .2f, 0);
            }
            input.Sample(pose, 0);
            input.Sample(pose, .28f);
            input.Sample(pose, .52f);
            Assert.That(input.SkillGesture, Is.EqualTo(DuelSkill.None));
        }

        [Test]
        public void LosingOneElbowRestartsTheWHold()
        {
            MakeW();
            input.Sample(pose, 0);
            input.Sample(pose, .27f);
            pose.visible[6] = false;
            input.Sample(pose, .32f);
            pose.visible[6] = true;
            input.Sample(pose, .40f);
            input.Sample(pose, .52f);
            Assert.That(input.SkillGesture, Is.EqualTo(DuelSkill.None));
            input.Sample(pose, .72f);
            input.Sample(pose, .91f);
            Assert.That(input.SkillGesture, Is.EqualTo(DuelSkill.Super));
        }

        [Test]
        public void HandsOnHipsTriggerComboOnceUntilReleased()
        {
            pose.visible[6] = pose.visible[9] = true;
            pose.joints[6] = new Vector3(-.37f, .27f, 0);
            pose.joints[9] = new Vector3(.37f, .27f, 0);
            Reach(0, .04f, -.02f, -.40f);
            Reach(1, .04f, .02f, -.40f);
            input.Sample(pose, 0);
            input.Sample(pose, .21f);
            Assert.That(input.SkillGesture, Is.EqualTo(DuelSkill.None));
            input.Sample(pose, .23f);
            Assert.That(input.SkillGesture, Is.EqualTo(DuelSkill.Combo));
            input.Sample(pose, .32f);
            Assert.That(input.SkillGesture, Is.EqualTo(DuelSkill.None));

            Reach(0, .04f, -.02f, -.55f);
            input.Sample(pose, .38f);
            Reach(0, .04f, -.02f, -.40f);
            input.Sample(pose, .43f);
            input.Sample(pose, .67f);
            Assert.That(input.SkillGesture, Is.EqualTo(DuelSkill.Combo));
        }

        [Test]
        public void CrossedArmsNoLongerTriggerCombo()
        {
            pose.visible[6] = pose.visible[9] = true;
            pose.joints[6] = new Vector3(-.27f, .34f, .12f);
            pose.joints[9] = new Vector3(.27f, .34f, .12f);
            Reach(0, .18f, .29f);
            Reach(1, .18f, -.29f);
            input.Sample(pose, 0);
            input.Sample(pose, .21f);
            Assert.That(input.SkillGesture, Is.EqualTo(DuelSkill.None));
            input.Sample(pose, .23f);
            Assert.That(input.SkillGesture, Is.EqualTo(DuelSkill.None));
        }

        [Test]
        public void DiagonalUpwardHeadPunchFromGuardCommitsJabWhilePureLiftDoesNot()
        {
            input.ObserveHand(0, .8f, 0);
            // Guard at chest height (-0.10 m) punching forward-upward to head (+0.18 m, vy > vz).
            Reach(0, .12f, 0, -.10f);
            input.Sample(pose, 0);
            Reach(0, .25f, 0, .04f);
            input.Sample(pose, .10f);
            Reach(0, .38f, 0, .18f);
            input.Sample(pose, .20f);
            Strike(LiveMove.Jab, 0);

            // Pure vertical raise with no forward drive must not fire a punch.
            input.ObserveHand(1, .8f, .25f);
            Reach(1, .12f, 0, -.10f);
            input.Sample(pose, .25f);
            Reach(1, .12f, 0, .25f);
            input.Sample(pose, .40f);
            Assert.That(input.Strikes, Is.Empty);
        }

        [Test]
        public void UsbStallAround330MsPreservesChargeAndRecoveryEaseDoesNotManufactureStrike()
        {
            // A 335 ms USB packet stall (observed on P2 in dual-camera captures) must preserve charge.
            input.ObserveHand(1, .85f, 0);
            Reach(1, .035f);
            input.Sample(pose, 0);
            input.Sample(pose, .24f);
            Assert.That(input.Chambering(1), Is.True);
            input.ObserveHand(1, .85f, .575f);
            input.Sample(pose, .575f); // dt = 0.335 s <= MaxSampleGap (0.42 s)
            Assert.That(input.Chambering(1), Is.True);

            // 1. Post-occlusion estimator recovery ease (wristRecovering = true) shifts reach without firing.
            input.ObserveHand(0, .85f, .58f);
            Reach(0, .12f);
            input.Sample(pose, .58f);
            pose.wristRecovering[0] = true;
            Reach(0, .28f);
            input.Sample(pose, .61f);
            Reach(0, .44f);
            input.Sample(pose, .64f);
            Assert.That(input.Strikes, Is.Empty);
            pose.wristRecovering[0] = false;

            // 2. Returning from status < 2 (wristDepthEstimated: true -> false) isolates the first 2 frames (~66 ms).
            Reach(0, .12f);
            pose.wristDepthEstimated[0] = true;
            input.Sample(pose, .70f);
            pose.wristDepthEstimated[0] = false;
            Reach(0, .28f);
            input.Sample(pose, .733f); // Frame 1 after status < 2 recovery
            Reach(0, .44f);
            input.Sample(pose, .766f); // Frame 2 after status < 2 recovery
            Assert.That(input.Strikes, Is.Empty);

            // 3. Single-frame 30 Hz depth spike from rest cannot trigger a false punch; 2nd coherent frame commits.
            Reach(0, .12f);
            input.Sample(pose, .85f);
            Reach(0, .43f); // +310 mm single-frame depth glitch in 33 ms (~9.4 m/s)
            input.Sample(pose, .883f);
            Assert.That(input.Strikes, Is.Empty);
            Reach(0, .51f); // 2nd coherent 33 ms frame confirms real forward punch
            input.Sample(pose, .916f);
            Strike(LiveMove.Jab, 0);
        }

        [Test]
        public void AngledPunchWithBlurredTransitionHandAndHighBoxingGuardCommitsAndRearms()
        {
            // Half-curled/foreshortened knuckles (Transition, grip = 0.46) during a 45-deg angled punch toward a shared screen.
            input.ObserveHand(0, .46f, 0);
            Assert.That(input.Shape(0, 0), Is.EqualTo(LiveHandShape.Transition));
            Reach(0, .28f, -.04f, -.06f); // High boxing guard at 0.50 * armLength (previously > 0.48 * armLength)
            input.Sample(pose, 0);
            Reach(0, .38f, -.14f, -.05f);
            input.Sample(pose, .08f);
            Reach(0, .48f, -.24f, -.04f); // 45-deg diagonal forward-outward stroke (vx = -1.25, vz = +1.25, speed = 1.77 m/s)
            input.Sample(pose, .16f);
            Strike(LiveMove.Jab, 0);

            // Retract back to high chin guard (0.29 m = 0.52 * armLength < 0.56 * armLength) and punch again.
            input.EndStrike(0, .18f);
            Reach(0, .29f, -.05f, -.06f);
            input.Sample(pose, .36f);
            Reach(0, .54f, -.05f, -.05f);
            input.Sample(pose, .46f);
            Strike(LiveMove.Jab, 0);
        }
    }
}
