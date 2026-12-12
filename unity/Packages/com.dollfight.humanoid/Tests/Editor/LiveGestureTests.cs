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

        [TestCase(false, 0f)] // Open-palm forward reach
        [TestCase(true, 1f)]  // Symmetric two-fist extension
        public void PalmOrBilateralGestureDoesNotTurnTorso(bool both, float grip)
        {
            input.ObserveHand(0, grip, 0);
            input.ObserveHand(1, grip, 0);
            input.Sample(pose, 0);
            for (int i = 1; i <= 7; i++)
            {
                Reach(0, .12f + .06f * i);
                if (both) Reach(1, .12f + .06f * i);
                input.Sample(pose, i / 30f);
                Assert.That(input.PunchDrive(i / 30f, pose.armLength), Is.Zero.Within(.001f));
            }
        }

        sealed class WaitingInput : ILiveDuelInput
        {
            public bool Tracked { get; set; }
            public int BindingVersion => 1;
            public float SampleTime { get; private set; }
            public Vector2 StationStep => Vector2.zero;
            public LiveSensorPose SensorPose { get; } = new LiveSensorPose();
            public LiveGestureInput Gestures { get; } = new LiveGestureInput();
            public float forward;
            public int reads;
            public bool ReadSample(float now, bool weakened)
            {
                reads++;
                SampleTime = now;
                SensorPose.visible[5] = SensorPose.visible[7] = true;
                SensorPose.joints[5] = new Vector3(-.18f, .5f, 0);
                SensorPose.joints[7] = SensorPose.joints[5] + Vector3.forward * forward;
                Gestures.ObserveHand(0, 1f, now);
                Gestures.Sample(SensorPose, now, weakened);
                return true;
            }
            public void ResetSamples() => Gestures.Reset();
            public void RecenterStation() { }
            public void AfterArenaMove(Vector3 delta) { }
            public void UpdateCombatView() { }
        }

        [Test]
        public void WaitingPlayerTurnsWithPunchButCannotCarryThatStrikeIntoFight()
        {
            var obj = new GameObject("waiting input test");
            obj.SetActive(false);
            try
            {
                const System.Reflection.BindingFlags fields = System.Reflection.BindingFlags.NonPublic |
                    System.Reflection.BindingFlags.Instance;
                var controller = obj.AddComponent<LiveDuelController>();
                var type = typeof(LiveDuelController);
                type.GetField("combat", fields).SetValue(controller, new LiveCombat(null, null));
                var sources = (ILiveDuelInput[])type.GetField("inputs", fields).GetValue(controller);
                var first = new WaitingInput { Tracked = true, forward = .12f };
                var other = new WaitingInput { Tracked = false };
                sources[0] = first;
                sources[1] = other;
                var sample = type.GetMethod("ReadInputs", fields);
                type.GetMethod("Suspend", fields).Invoke(controller, null);
                sample.Invoke(controller, new object[] { 0f, false });
                first.forward = .45f;
                sample.Invoke(controller, new object[] { .10f, false });
                Assert.That(first.Gestures.PunchDrive(.10f, .56f), Is.GreaterThan(.9f));
                Assert.That(other.reads, Is.Zero);
                Assert.That(controller.Rounds.Elapsed, Is.Zero);
                other.Tracked = true;
                sample.Invoke(controller, new object[] { .12f, true });
                Assert.That(first.Gestures.Strikes, Is.Empty);
                Assert.That(first.Gestures.PunchDrive(.12f, .56f), Is.Zero);
                first.forward = .12f;
                sample.Invoke(controller, new object[] { .20f, true });
                first.forward = .45f;
                sample.Invoke(controller, new object[] { .30f, true });
                Assert.That(first.Gestures.Strikes.Count, Is.EqualTo(1));
                Assert.That(first.Gestures.Strikes[0].move, Is.EqualTo(LiveMove.Jab));
            }
            finally { Object.DestroyImmediate(obj); }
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
            Assert.That(input.FootExtensionMask, Is.EqualTo(knee ? 2 : 0));
            input.Sample(pose, .30f);
            Assert.That(input.FootExtensionMask, Is.Zero);
        }

        [TestCase(0)]
        [TestCase(1)]
        public void ObliqueFootReleaseCanOvertakeAKneeStillLeadingInDepth(int side)
        {
            int k = 12 + side * 4, a = k + 1;
            float outward = side == 0 ? -1f : 1f;
            input.Sample(pose, 0f);
            pose.joints[a] += new Vector3(.16f * outward, .16f, -.24f);
            input.Sample(pose, .083f);
            pose.joints[k] += new Vector3(.10f * outward, .15f, .28f);
            pose.joints[a] += new Vector3(.21f * outward, .35f, .45f);
            input.Sample(pose, .166f);
            Strike(LiveMove.Kick, side);
            Assert.That(input.Strikes[0].knee, Is.False);
            Assert.That(input.FootExtensionMask, Is.Zero);
        }

        [Test]
        public void TwoLateColourPacketsDoNotTurnAnOrdinaryAdvanceIntoAKick()
        {
            input.Sample(pose, 0f);
            pose.joints[17].y += .16f;
            input.Sample(pose, .10f);
            pose.legObservationInterval = 1f / 12f;
            pose.joints[17] += new Vector3(0, .12f, .075f);
            input.Sample(pose, .13f);
            Assert.That(input.Strikes, Is.Empty);
            pose.joints[17].z += .31f;
            input.Sample(pose, .21f);
            Strike(LiveMove.Kick, 1);
        }

        void RightLegSample(float at, float clearance, float kneeForward, float footForward,
            bool grounded = false, bool supported = true, float interval = float.NaN, float kneeY = -.24f)
        {
            pose.visible[15] = true;
            pose.joints[15] = new Vector3(.12f, 0, 0);
            pose.joints[16] = new Vector3(.12f, kneeY, kneeForward);
            pose.joints[17] = new Vector3(.12f, -.86f + clearance, footForward);
            pose.legGroundClearance[1] = clearance;
            pose.legGrounded[1] = grounded;
            pose.legGrounded[0] = supported;
            pose.legSampleInterval[1] = interval;
            input.Sample(pose, at);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void LowForwardThrustReleasesTheFootAfterARealChamber(bool temporarilyHidden)
        {
            RightLegSample(0f, .01f, .025f, .0f, grounded: true);
            RightLegSample(.06f, .13f, .25f, .11f);
            Assert.That(input.Strikes, Is.Empty);
            if (temporarilyHidden)
            {
                pose.visible[17] = false;
                input.Sample(pose, .09f);
                pose.visible[17] = true;
            }
            RightLegSample(.14f, .14f, .26f, .36f, interval: .08f);
            Strike(LiveMove.Kick, 1);
            Assert.That(input.Strikes[0].knee, Is.False);
            RightLegSample(.20f, .15f, .29f, .44f);
            Assert.That(input.Strikes, Is.Empty);
        }

        [TestCase(.03f, .21f, .35f, false, true)] // Heel comes down while stepping.
        [TestCase(.14f, .40f, .35f, false, true)] // Knee and ankle travel together, shin still trails.
        [TestCase(.14f, .26f, .35f, true, true)]  // Sliding planted foot.
        [TestCase(.14f, .26f, .35f, false, false)] // No measured support.
        [TestCase(.14f, .26f, -.15f, false, true)] // Retraction away from the opponent.
        public void LowMotionNeedsSupportAndAFreshForwardUnfolding(float clearance, float knee, float ankle,
            bool grounded, bool supported)
        {
            RightLegSample(0f, .01f, .025f, .0f, grounded: true);
            RightLegSample(.06f, .13f, .25f, .11f);
            RightLegSample(.14f, clearance, knee, ankle, grounded, supported);
            Assert.That(input.Strikes, Is.Empty);
        }

        [Test]
        public void ReplayedOrNewlyAcquiredExtendedFootDoesNotCreateVelocity()
        {
            RightLegSample(0f, .01f, .025f, .0f, grounded: true);
            RightLegSample(.06f, .13f, .25f, .11f);
            RightLegSample(.10f, .14f, .26f, .36f, interval: 0f);
            Assert.That(input.Strikes, Is.Empty);
            RightLegSample(.14f, .14f, .26f, .36f, interval: float.PositiveInfinity);
            Assert.That(input.Strikes, Is.Empty);
            RightLegSample(.18f, .14f, .26f, .365f);
            Assert.That(input.Strikes, Is.Empty);
        }

        [Test]
        public void ForwardStepFromTheCapturedWarmupRemainsARegularStep()
        {
            RightLegSample(0f, .030f, .15f, -.04f, grounded: true);
            RightLegSample(.12f, .072f, .245f, .184f, kneeY: -.401f);
            RightLegSample(.181f, .095f, .281f, .342f, kneeY: -.381f);
            Assert.That(input.Strikes, Is.Empty);
            RightLegSample(.24f, .138f, .308f, .461f, kneeY: -.360f);
            Assert.That(input.Strikes, Is.Empty);
            RightLegSample(.318f, .167f, .319f, .538f, kneeY: -.359f);
            Assert.That(input.Strikes, Is.Empty);
        }

        [Test]
        public void ForwardSpeedAndShinReleaseMayFallOnAdjacentCameraExposures()
        {
            RightLegSample(0f, .01f, .02f, 0f, grounded: true);
            RightLegSample(.10f, .16f, .31f, .21f);
            RightLegSample(.167f, .175f, .343f, .365f);
            Assert.That(input.Strikes, Is.Empty);
            RightLegSample(.267f, .19f, .315f, .52f);
            Strike(LiveMove.Kick, 1);
            Assert.That(input.Strikes[0].knee, Is.False);
        }

        [TestCase(.266f, .375f, -.295f, .206f, .48f, .38f, -.291f, .265f, .048f)]
        [TestCase(-.343f, -.148f, -.456f, .067f, .186f, -.136f, -.467f, .237f, .028f)]
        [TestCase(.058f, .193f, -.455f, .187f, .193f, .263f, -.381f, .227f, .050f)]
        public void UnsupportedHighFootExcursionNeedsIndependentKneeMotion(float previousFoot, float previousKnee,
            float previousKneeY, float previousLift, float nextFoot, float nextKnee, float nextKneeY, float nextLift, float dt)
        {
            RightLegSample(0f, .01f, .02f, 0f, grounded: true);
            RightLegSample(.1f, previousLift, previousKnee, previousFoot, supported: false, kneeY: previousKneeY);
            RightLegSample(.1f + dt, nextLift, nextKnee, nextFoot, supported: false, kneeY: nextKneeY);
            Assert.That(input.Strikes, Is.Empty);
        }

        [Test]
        public void HighKickCanBeConfirmedByTheMovingKneeAfterAnkleOcclusion()
        {
            RightLegSample(0f, .01f, .02f, 0f, grounded: true);
            RightLegSample(.10f, .105f, .126f, .345f, supported: false, kneeY: -.445f);
            pose.visible[17] = false;
            pose.legSampleInterval[1] = 0f;
            input.Sample(pose, .20f);
            pose.visible[17] = true;
            RightLegSample(.279f, .374f, .452f, .365f, supported: false, interval: .179f, kneeY: .042f);
            Strike(LiveMove.Kick, 1);
            Assert.That(input.Strikes[0].knee, Is.True);
        }

        void HideRightAnkle(float at)
        {
            pose.visible[17] = false;
            pose.legSampleInterval[1] = 0f;
            input.Sample(pose, at);
            pose.visible[17] = true;
        }

        [TestCase(true)]
        [TestCase(false)]
        public void AnotherAirborneThrustNeedsAMeasuredFoldAndRelease(bool sustainedFold)
        {
            RightLegSample(0f, .01f, .02f, 0f, grounded: true);
            RightLegSample(.08f, .13f, .25f, .11f);
            RightLegSample(.16f, .25f, .26f, .52f);
            Strike(LiveMove.Kick, 1);
            RightLegSample(.20f, .36f, .27f, .59f);
            RightLegSample(.24f, .36f, .27f, .34f);
            Assert.That(input.Strikes, Is.Empty);
            RightLegSample(.28f, .36f, .27f, sustainedFold ? .31f : .58f);
            Assert.That(input.Strikes, Is.Empty);
            RightLegSample(.32f, .36f, .27f, .55f);
            if (sustainedFold) Strike(LiveMove.Kick, 1);
            else Assert.That(input.Strikes, Is.Empty);
            RightLegSample(.36f, .36f, .27f, .62f);
            Assert.That(input.Strikes, Is.Empty);
        }

        [Test]
        public void ADiscontinuousDepthJumpAfterAMeasuredFoldCannotScoreTwice()
        {
            RightLegSample(0f, .01f, .02f, 0f, grounded: true);
            RightLegSample(.08f, .13f, .25f, .11f);
            RightLegSample(.16f, .25f, .26f, .52f);
            Strike(LiveMove.Kick, 1);
            RightLegSample(.20f, .36f, .27f, .59f);
            RightLegSample(.24f, .36f, .27f, .34f);
            RightLegSample(.28f, .36f, .27f, .31f);
            HideRightAnkle(.313f);
            RightLegSample(.347f, .36f, .27f, .62f, interval: .067f, supported: false);
            Assert.That(input.Strikes, Is.Empty);
            RightLegSample(.38f, .36f, .27f, .61f, supported: false);
            Assert.That(input.Strikes, Is.Empty);
        }

        [Test]
        public void QuietStandingLegRearmsIfTheMeasuredFloorIsSlightlyLow()
        {
            RightLegSample(0f, .01f, .02f, 0f, grounded: true);
            RightLegSample(.08f, .13f, .25f, .11f);
            RightLegSample(.16f, .25f, .26f, .52f);
            Strike(LiveMove.Kick, 1);
            foreach (float t in new[] { .24f, .30f, .38f, .48f })
                RightLegSample(t, .08f, .03f, .01f, kneeY: -.40f);
            RightLegSample(.55f, .13f, .25f, .11f);
            RightLegSample(.63f, .18f, .26f, .36f);
            Strike(LiveMove.Kick, 1);
        }

        [TestCase(.12f, true)]
        [TestCase(-.16f, false)]
        public void FreshShinOpeningCanConfirmAnUnseenTakeoffWhenTheKneeIsAboveTheHip(float kneeY,
            bool confirms)
        {
            RightLegSample(0f, .01f, .02f, 0f, grounded: true, supported: false, kneeY: -.40f);
            HideRightAnkle(.10f);
            RightLegSample(.20f, .61f, .35f, .26f, interval: .20f, supported: false, kneeY: kneeY);
            Assert.That(input.Strikes, Is.Empty);
            RightLegSample(.233f, .67f, .34f, .52f, supported: false, kneeY: kneeY - .02f);
            if (confirms) Strike(LiveMove.Kick, 1);
            else Assert.That(input.Strikes, Is.Empty);
        }

        [TestCase(0f, true, false, true)]
        [TestCase(2.2f, true, false, false)]
        [TestCase(0f, false, false, false)]
        [TestCase(0f, true, true, false)]
        public void ContinuousHighKneeNeedsASeparateFreshUnfoldingForAnUnsupportedKick(
            float rootSpeed, bool openShin, bool delay, bool kick)
        {
            void Sample(float t, float lift, float kneeZ, float footZ, float kneeY)
            {
                pose.stationForward = rootSpeed * t;
                RightLegSample(t, lift, kneeZ, footZ, grounded: t == 0f, supported: false, kneeY: kneeY);
            }
            Sample(0f, .01f, .03f, 0f, -.40f);
            Sample(.10f, .14f, .27f, .20f, -.12f);
            Sample(.167f, .27f, .29f, .28f, .035f);
            Assert.That(input.Strikes, Is.Empty);
            if (delay) Sample(.34f, .27f, .29f, .28f, .035f);
            Sample(delay ? .38f : .21f, .34f, .29f, openShin ? .50f : .29f, .03f);
            if (kick) Strike(LiveMove.Kick, 1);
            else Assert.That(input.Strikes, Is.Empty);
        }

        [TestCase(.17f, false)]
        [TestCase(0f, true)]
        public void UnsupportedStrideCannotBorrowReleaseVelocityAcrossAMissingFoot(float rootTravel,
            bool kick)
        {
            pose.stationForward = 0f;
            RightLegSample(0f, .01f, .02f, 0f, grounded: true, supported: false, kneeY: -.43f);
            pose.stationForward = rootTravel;
            RightLegSample(.10f, .12f, .07f, .04f, supported: false, kneeY: -.40f);
            HideRightAnkle(.133f);
            pose.stationForward += rootTravel;
            RightLegSample(.167f, .43f, .32f, .53f, interval: .067f, supported: false, kneeY: -.05f);
            if (kick) Strike(LiveMove.Kick, 1);
            else Assert.That(input.Strikes, Is.Empty);
            RightLegSample(.20f, .45f, .33f, .54f, supported: false, kneeY: -.04f);
            Assert.That(input.Strikes, Is.Empty);
        }

        [Test]
        public void FootOpeningBeforeClearanceCanReleaseALowKickOnTheFollowingExposure()
        {
            RightLegSample(0f, .01f, .02f, 0f, grounded: true);
            RightLegSample(.10f, .07f, .18f, .14f);
            RightLegSample(.133f, .10f, .20f, .33f);
            Assert.That(input.Strikes, Is.Empty);
            RightLegSample(.166f, .15f, .21f, .383f);
            Strike(LiveMove.Kick, 1);
        }

        [TestCase(2f / 30f)]
        [TestCase(2f / 15f)]
        public void AirborneLegCanReleaseOnFreshMotionAfterAnUncertainRecovery(float gap)
        {
            RightLegSample(0f, .01f, .02f, 0f, grounded: true);
            RightLegSample(.10f, .32f, .25f, .025f);
            Assert.That(input.Strikes, Is.Empty);
            HideRightAnkle(.10f + gap / 2);
            Assert.That(input.KickStartup, Is.False);
            float recovery = .10f + gap;
            RightLegSample(recovery, .40f, .28f, .18f, interval: gap);
            Assert.That(input.Strikes, Is.Empty);
            RightLegSample(recovery + .01f, .42f, .30f, .45f, interval: 0f);
            Assert.That(input.Strikes, Is.Empty);
            RightLegSample(recovery + .04f, .42f, .30f, .45f, interval: .04f);
            Strike(LiveMove.Kick, 1);
            Assert.That(input.Strikes[0].knee, Is.False);
        }

        [Test]
        public void UncertainRecoveryOfAReleasedKneePreservesOnlyItsFootExtension()
        {
            RightLegSample(0f, .01f, .02f, 0f, grounded: true, kneeY: -.43f);
            RightLegSample(.10f, .32f, .30f, .07f, kneeY: -.20f);
            Strike(LiveMove.Kick, 1);
            Assert.That(input.Strikes[0].knee, Is.True);
            HideRightAnkle(.133f);
            RightLegSample(.167f, .36f, .31f, .09f, interval: .067f);
            Assert.That(input.FootExtensionMask, Is.Zero);
            Assert.That(input.Strikes, Is.Empty);
            RightLegSample(.20f, .36f, .32f, .37f);
            Assert.That(input.FootExtensionMask, Is.EqualTo(2));
            Assert.That(input.Strikes, Is.Empty);
            RightLegSample(.24f, .36f, .33f, .52f);
            Assert.That(input.FootExtensionMask, Is.Zero);
            Assert.That(input.Strikes, Is.Empty);
        }

        [TestCase(.067f, false, true)]  // Combat interrupted the hidden windup.
        [TestCase(.34f, false, false)]  // Too much of the swing is unobserved.
        [TestCase(.067f, true, false)]  // The foot came back on another source.
        public void InterruptedOrDiscontinuousLegMustLandBeforeStartingAnotherKick(float gap,
            bool newSource, bool interrupt)
        {
            RightLegSample(0f, .01f, .02f, 0f, grounded: true);
            RightLegSample(.10f, .32f, .25f, .025f);
            HideRightAnkle(.133f);
            if (interrupt) input.InterruptWindup();
            float recovery = .10f + gap;
            RightLegSample(recovery, .40f, .28f, .18f, interval: newSource ? float.PositiveInfinity : gap);
            RightLegSample(recovery + .04f, .42f, .30f, .45f);
            Assert.That(input.Strikes, Is.Empty);
            Assert.That(input.FootExtensionMask, Is.Zero);
            RightLegSample(recovery + .14f, 0f, .02f, 0f, grounded: true);
            RightLegSample(recovery + .20f, .13f, .25f, .11f);
            RightLegSample(recovery + .28f, .14f, .26f, .36f);
            Strike(LiveMove.Kick, 1);
        }

        [Test]
        public void BriefGroundToKickOcclusionCanResumeWhenBothMeasuredJointsAdvance()
        {
            RightLegSample(0f, 0f, .147f, .152f, supported: false, kneeY: -.446f);
            pose.visible[17] = false;
            pose.legSampleInterval[1] = 0f;
            input.Sample(pose, .033f);
            pose.visible[17] = true;
            RightLegSample(.072f, .235f, .423f, .527f, supported: false, interval: .072f, kneeY: -.239f);
            Strike(LiveMove.Kick, 1);
            Assert.That(input.Strikes[0].knee, Is.False);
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
