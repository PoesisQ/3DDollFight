using System.Reflection;
using NUnit.Framework;
using UnityEngine;

namespace AstraUnity.Editor
{
    public sealed class AstraGaitTests
    {
        static readonly Vector3 Hip = new Vector3(0, .90f, 2);
        static readonly Vector3 Knee = new Vector3(0, .45f, 2.04f);
        static readonly Vector3 Foot = new Vector3(0, 0, 2);

        [Test]
        public void ExposureTimeIsIndependentOfDeliveryAndHeldFramesDoNotRefreshIt()
        {
            var clock = new AstraGaitClock();
            Assert.That(clock.Advance(1700000123000, 10f), Is.True);
            Assert.That(clock.Advance(1700000123067, 10.018f), Is.True);
            Assert.That(clock.SampleTime, Is.EqualTo(.067f).Within(.00001f));
            Assert.That(clock.Advance(1700000123067, 10.077f), Is.False);
            Assert.That(clock.AtRender(10.118f), Is.EqualTo(.167f).Within(.00001f));
            Assert.That(clock.Discontinuous(1700000123134, 11f), Is.True);
            Assert.That(clock.Discontinuous(100, 10.12f), Is.True);
            Assert.That(clock.Discontinuous(1700000124000, 10.12f), Is.True);
            clock.Reset();
            Assert.That(clock.Advance(0, 10.12f), Is.True);
            Assert.That(clock.Advance(0, 10.18f), Is.True);
            Assert.That(clock.SampleTime, Is.EqualTo(.06f).Within(.00001f));
        }

        [TestCase(true)]
        [TestCase(false)]
        public void OnlyTwoRegisteredShoeExposuresCanReleaseAFixedKneeFromPlant(bool verified)
        {
            var track = new AstraFootTrack();
            track.Reset();
            Vector3 lifted = Knee + new Vector3(-.08f, -.16f, -.41f);
            track.Observe(Hip, Knee, Foot, true, true, .9f, 0, 0);
            track.Observe(Hip, Knee, lifted, true, true, .9f, 0, .034f,
                measuredSupport: true, registeredRange: verified);
            Assert.That(track.Contact, Is.True);
            track.Observe(Hip, Knee, Vector3.zero, true, false, .9f, 0, .067f);
            track.Observe(Hip, Knee, lifted, true, true, .9f, 0, .10f,
                measuredSupport: true, registeredRange: verified);
            Assert.That(track.Contact, Is.EqualTo(!verified));
            Assert.That(track.HasSwingChain, Is.EqualTo(verified));
        }

        [Test]
        public void InterleavedSdkFootCanPreserveButCannotConfirmARegisteredDeparture()
        {
            var track = new AstraFootTrack();
            track.Reset();
            Vector3 lifted = Knee + new Vector3(-.08f, -.16f, -.41f);
            track.Observe(Hip, Knee, Foot, true, true, .9f, 0, 0);
            track.Observe(Hip, Knee, lifted, true, true, .9f, 0, .034f, measuredSupport: true, registeredRange: true);
            track.Observe(Hip, Knee, lifted, true, true, .9f, 0, .067f, measuredSupport: true);
            Assert.That(track.Contact, Is.True);
            track.Observe(Hip, Knee, lifted, true, true, .9f, 0, .100f, measuredSupport: true, registeredRange: true);
            Assert.That(track.HasSwingChain, Is.True);
            Assert.That(track.Contact, Is.False);
        }

        [Test]
        public void LeanOrStationaryForwardKickCannotMoveTheRoot()
        {
            Assert.That(AstraFootTrack.StationTarget(new Vector2(0, .30f), Vector2.zero, .9f),
                Is.EqualTo(Vector2.zero));
            Assert.That(AstraFootTrack.StationTarget(Vector2.zero, new Vector2(0, .20f), .9f),
                Is.EqualTo(Vector2.zero));
            Assert.That(AstraFootTrack.StationTarget(new Vector2(0, -.24f), new Vector2(0, -.23f), .9f).y,
                Is.EqualTo(-.24f).Within(.001f));
        }

        [TestCase(15)]
        [TestCase(30)]
        [TestCase(60)]
        public void SwingEndsAtTheObservedLandingAndAStationaryFootHolds(int hz)
        {
            var track = new AstraFootTrack();
            track.Reset();
            float dt = 1f / hz;
            bool sawSwing = false;
            for (int i = 0; i <= hz; i++)
            {
                float t = i * dt;
                float advance = Mathf.Clamp01((t - .15f) / .45f);
                float lift = Mathf.Sin(Mathf.PI * advance) * .09f;
                Vector3 step = Vector3.forward * (.24f * advance);
                track.Observe(Hip + step * .5f, Knee + step * .7f + Vector3.up * lift * .5f,
                    Foot + step + Vector3.up * lift, true, true, .90f, 0, t);
                sawSwing |= !track.Contact;
            }
            Assert.That(sawSwing, Is.True);
            Assert.That(track.Contact, Is.True);
            Assert.That(track.Travel.z, Is.EqualTo(.24f).Within(.018f));
            Vector3 landed = track.Travel;
            for (int i = 1; i <= hz; i++)
                track.Observe(Hip + Vector3.forward * .12f, Knee + Vector3.forward * .17f,
                    Foot + Vector3.forward * (.24f + .008f * Mathf.Sin(i)), true, true, .9f, 0, 1f+i*dt);
            Assert.That(track.Contact, Is.True);
            Assert.That(track.Travel, Is.EqualTo(landed));
        }

        [Test]
        public void RecenterDuringALowStepKeepsContactTimingAndOnlyCountsTheRemainingTravel()
        {
            var original = new AstraFootTrack();
            var recentered = new AstraFootTrack();
            original.Reset();
            recentered.Reset();
            Vector3 progressed = Vector3.zero;
            for (int n = 0; n <= 24; n++)
            {
                float progress = Mathf.Clamp01((n - 3) / 14f);
                Vector3 step = Vector3.forward * (.28f * progress);
                float lift = Mathf.Sin(Mathf.PI * progress) * .08f;
                foreach (var foot in new[] { original, recentered })
                    foot.Observe(Hip + .5f * step, Knee + .7f * step + Vector3.up * (.5f * lift),
                        Foot + step + Vector3.up * lift, true, true, .90f, 0f, n / 30f);
                if (n == 11)
                {
                    progressed = original.Travel;
                    Assert.That(progressed.z, Is.GreaterThan(.08f));
                    Assert.That(original.Contact, Is.False);
                    recentered.RecenterTravel();
                }
                Assert.That(recentered.Contact, Is.EqualTo(original.Contact));
                Assert.That(recentered.LastSeen, Is.EqualTo(original.LastSeen));
                Assert.That((recentered.Travel - (original.Travel - progressed)).magnitude, Is.LessThan(.00001f));
            }
            Assert.That(recentered.Contact, Is.True);
        }

        [TestCase("take", 7, false, .1f, true)]
        [TestCase("new-take", 7, false, .1f, false)]
        [TestCase("take", 8, false, .1f, false)]
        [TestCase("take", 7, true, .1f, false)]
        [TestCase("take", 7, false, .7f, false)]
        public void StationRecenterKeepsTheFloorAndExposureHistoryOnlyForTheSameLiveSource(
            string session, int person, bool rgbOnly, float age, bool keep)
        {
            var go = new GameObject("recenter test");
            go.SetActive(false);
            try
            {
                var receiver = go.AddComponent<AstraSkeletonReceiver>();
                var player = go.AddComponent<AstraLivePlayer>();
                player.receiver = receiver;
                var type = typeof(AstraLivePlayer);
                const BindingFlags fields = BindingFlags.Instance | BindingFlags.NonPublic;
                void Set(string key, object value) => type.GetField(key, fields).SetValue(player, value);
                object Get(string key) => type.GetField(key, fields).GetValue(player);
                var hip = new SkeletonJoint { type = (int)JointType.BaseSpine, status = 2 };
                var previous = new SkeletonBody { id = 7, status = 2, joints = new[] { hip } };
                var body = new SkeletonBody { id = person, status = 2, rgbRecovered = rgbOnly, joints = new[] { hip } };
                Set("gaitInputBody", previous);
                Set("gaitFrame", new SkeletonFrame { session = "take", bodies = new[] { previous } });
                Set("gaitReceiver", receiver);
                Set("calibratedSession", "take");
                type.GetProperty("CalibratedBodyId").SetValue(player, 7);
                Set("haveMetricRoot", true);
                Set("floorKnown", true);
                Set("sourceFloor", -.25f);
                Set("lastFootAt", .033f);
                var clock = (AstraGaitClock)Get("gaitClock");
                clock.Advance(1000, 1f);
                clock.Advance(1033, 1.033f);
                var frame = new SkeletonFrame { session = session, bodies = new[] { body } };
                type.GetMethod("RecenterGait", fields).Invoke(player, new object[] { Hip, frame, body, 1.033f + age });
                Assert.That((bool)Get("floorKnown"), Is.EqualTo(keep));
                Assert.That(clock.SampleTime, Is.EqualTo(keep ? .033f : 0f).Within(.00001f));
                Assert.That(player.StationStep, Is.EqualTo(Vector2.zero));
                if (keep) Assert.That((float)Get("sourceFloor"), Is.EqualTo(-.25f));
            }
            finally { Object.DestroyImmediate(go); }
        }

        [Test]
        public void HighConfidenceAnkleAtKneeAndMissingObservationsCannotStartAStep()
        {
            var track = new AstraFootTrack();
            track.Reset();
            track.Observe(Hip, Knee, Foot, true, true, .9f, 0, 1);
            for (int i = 1; i <= 5; i++)
                track.Observe(Hip, Knee, Knee + Vector3.up * .001f, true, true, .9f, 0, 1 + i/30f);
            Assert.That(track.LastSeen, Is.EqualTo(1));
            Assert.That(track.Contact, Is.True);
            Assert.That(track.RelativeAnkle, Is.EqualTo(Foot - Hip));
            track.Observe(Hip, Knee, Foot + Vector3.forward*.35f, true, false, .9f, 0, 1.3f);
            Assert.That(track.Fresh(1.3f), Is.False);
            Assert.That(track.Travel, Is.EqualTo(Vector3.zero));
        }

        [Test]
        public void ReappearingAtADifferentFloorPatchDoesNotBankTheOccludedMovement()
        {
            var track = new AstraFootTrack();
            track.Reset();
            track.Observe(Hip, Knee, Foot, true, true, .9f, 0, 1);
            Vector3 displacement = Vector3.forward * .65f;
            for (int i = 0; i < 6; i++)
                track.Observe(Hip + displacement, Knee + displacement, Foot + displacement,
                    true, true, .9f, 0, 2f + i / 30f);
            Assert.That(track.Contact, Is.True);
            Assert.That(track.Travel, Is.EqualTo(Vector3.zero));
        }

        [TestCase(true)]
        [TestCase(false)]
        public void RepeatedPlausibleShinLengthDoesNotLiftAQuietLoadedLeg(bool kneeVisible)
        {
            var track = new AstraFootTrack();
            track.Reset();
            Vector3 plantedKnee = Knee - Vector3.forward * .10f;
            track.Observe(Hip, plantedKnee, Foot, true, true, .9f, 0, 1f);
            for (int i = 1; i <= 6; i++)
                track.Observe(Hip, plantedKnee, Foot + new Vector3(.20f, .52f, .28f),
                    kneeVisible, true, .9f, 0, 1f + i/30f);
            Assert.That(track.LastSeen, Is.EqualTo(1f));
            Assert.That(track.Clearance, Is.Zero);
            Assert.That(track.Contact, Is.True);
        }

        [Test]
        public void CompleteStableChainsCorrectABadFirstBindAndALoneRaisedFootDoesNotLiftTheFloor()
        {
            var calibration = new AstraLegCalibration();
            calibration.Reset();
            float length = .61f;
            float ground = -.62f;
            for (int i = 0; i < 75; i++)
            {
                float now = 1f + i / 30f;
                length = calibration.RefineLength(length, i == 35 ? .52f : .77f, 0f, now);
                ground = calibration.RefineFloor(ground, new Vector3(.10f,-.82f,2.1f), 0f, true, now);
            }
            Assert.That(length, Is.EqualTo(.77f).Within(.002f));
            Assert.That(ground, Is.EqualTo(-.82f).Within(.002f));
            for (int i = 0; i < 45; i++)
                ground = calibration.RefineFloor(ground, new Vector3(.1f,-.72f,2.1f), 0f, false, 3.5f+i/30f);
            Assert.That(ground, Is.EqualTo(-.82f).Within(.002f));
        }

        [Test]
        public void VisibleKneeCanSuggestABoundedSwingWhileTheAnkleIsOutsideTheFrame()
        {
            var track = new AstraFootTrack();
            track.Reset();
            track.Observe(Hip, Knee, Foot, true, true, .9f, 0, 1f);
            for (int i = 1; i <= 8; i++)
            {
                float lift = Mathf.Min(1f, i / 5f);
                var raisedKnee = Knee + new Vector3(0, .11f, -.12f) * lift;
                track.Observe(Hip, raisedKnee, Vector3.zero, true, false, .9f, 0f, 1f+i/30f);
            }
            Assert.That(track.KneeSwing(1.27f), Is.True);
            Assert.That(track.KneeLift, Is.EqualTo(.11f).Within(.005f));
            Assert.That(track.Fresh(1.27f), Is.False);
            Assert.That(track.Travel, Is.EqualTo(Vector3.zero));
            Assert.That(track.KneeSwing(1.5f), Is.False);
        }

        [Test]
        public void BriefRgbAnkleGapCanHoldAnObservedKickOnlyWhileTheKneeAndSupportAgree()
        {
            const float length = .9f, dt = 1f / 12f;
            var swing = new AstraFootTrack();
            var support = new AstraFootTrack();
            swing.Reset();
            support.Reset();
            var raisedKnee = Knee + new Vector3(0f, .13f, -.09f);
            var raisedAnkle = Foot + new Vector3(0f, .20f, -.17f);
            swing.Observe(Hip, Knee, Foot, true, true, length, 0, 0);
            swing.Observe(Hip, raisedKnee, raisedAnkle, true, true, length, 0, dt);
            var observedTravel = swing.Travel;
            for (int i = 2; i <= 3; i++)
            {
                swing.Observe(Hip, raisedKnee, Vector3.zero, true, false, length, 0, i * dt);
                support.Observe(Hip, Knee, Foot, true, true, length, 0, i * dt);
            }
            float now = 3 * dt;
            Assert.That(swing.Fresh(now), Is.False);
            Assert.That(swing.HoldRgbSwing(now, length, support), Is.True);
            Assert.That(swing.LastSeen, Is.EqualTo(dt));
            Assert.That(swing.Travel, Is.EqualTo(observedTravel));

            support.Observe(Hip, raisedKnee, raisedAnkle, true, true, length, 0, 4 * dt);
            Assert.That(swing.HoldRgbSwing(4 * dt, length, support), Is.False);
            support.Observe(Hip, Knee, Foot, true, true, length, 0, 5 * dt);
            swing.Observe(Hip, raisedKnee, Vector3.zero, true, false, length, 0, 5 * dt);
            Assert.That(swing.HoldRgbSwing(5 * dt, length, support), Is.False);
        }

        [TestCase(true, true, true)]
        [TestCase(false, true, false)]
        [TestCase(true, false, false)]
        public void FastRgbLandingRequiresTheReturningKneeAndVisibleOppositeSupport(
            bool supportVisible, bool kneeReturned, bool accepted)
        {
            const float length = .9f, dt = 1f / 12f;
            var track = new AstraFootTrack();
            track.Reset();
            var kneeRise = new Vector3(.12f, .23f, -.22f);
            for (int i = 0; i <= 4; i++)
            {
                float phase = i / 4f;
                track.Observe(Hip, Knee + phase * kneeRise, Foot + phase * new Vector3(.24f, .4f, -.2f),
                    true, true, length, 0, i * dt, true);
            }
            Assert.That(track.Contact, Is.False);
            track.Observe(Hip, kneeReturned ? Knee : Knee + kneeRise, Foot + Vector3.forward * .10f,
                true, true, length, 0, 5 * dt, supportVisible);
            Assert.That(track.LastSeen, Is.EqualTo((accepted ? 5 : 4) * dt));
        }

        [TestCase(true, true, true)]
        [TestCase(false, true, false)]
        [TestCase(true, false, false)]
        public void AMeasuredShinCanUnfoldFasterThanItsRaisedThigh(bool support, bool kneeMoves, bool accepted)
        {
            const float length = .82f, dt = 1f / 12f;
            var track = new AstraFootTrack();
            track.Reset();
            Vector3 Segment(float degrees) =>
                Quaternion.AngleAxis(degrees, Vector3.left) * Vector3.down * (length * .5f);
            void Observe(int sample, float thigh, float shin, bool grounded)
            {
                Vector3 k = Hip + Segment(thigh);
                track.Observe(Hip, k, k + Segment(shin), true, true, length, 0f,
                    1f + sample * dt, measuredSupport: grounded);
            }
            Observe(0, 52f, -50f, true);
            Observe(1, 72f, -60f, true);
            Observe(2, kneeMoves ? 80f : 72f, 43f, support);
            Assert.That(track.LastSeen, Is.EqualTo(1f + (accepted ? 2 : 1) * dt).Within(.001f));
            Assert.That(track.Contact, Is.False);
        }

        [TestCase(0f, true, true, true)]
        [TestCase(90f, true, true, true)]
        [TestCase(0f, false, true, false)]
        [TestCase(0f, true, false, false)]
        public void MovingRgbSwingUsesTheObservedChainAtColourCadence(
            float yaw, bool kneeFollows, bool otherGrounded, bool accepted)
        {
            const float length = .79f, dt = 1f / 12f;
            var track = new AstraFootTrack();
            track.Reset();
            var turn = Quaternion.AngleAxis(yaw, Vector3.up);
            var knee0 = turn * new Vector3(.18f, -.20f, .05f);
            var ankle0 = turn * new Vector3(.49f, -.30f, -.07f);
            var knee1 = kneeFollows ? turn * new Vector3(.26f, -.11f, .18f) : knee0;
            var ankle1 = turn * new Vector3(.59f, -.18f, .19f);
            track.Observe(Hip, Hip + knee0, Hip + ankle0, true, true, length, 0f, 1f, true);
            track.Observe(Hip, Hip + knee1, Hip + ankle1, true, true, length, 0f, 1f + dt, otherGrounded);
            Assert.That(track.LastSeen, Is.EqualTo(accepted ? 1f + dt : 1f));
            Assert.That(track.Travel, Is.EqualTo(Vector3.zero));
            if (!accepted) return;
            Assert.That(track.HasSwingChain, Is.True);
            Vector3 upper = knee1.normalized * .42f;
            Vector3 lower = track.SwingOffset(.42f, .39f) - upper;
            Assert.That(lower.magnitude, Is.EqualTo(.39f).Within(.0001f));
            Assert.That(Vector3.Angle(-upper, lower),
                Is.EqualTo(Vector3.Angle(-knee1, ankle1 - knee1)).Within(.02f));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void DisplayLagDoesNotRejectTheNextSupportedAnkle(bool measured)
        {
            const float dt = 1f / 12f;
            var track = new AstraFootTrack();
            track.Reset();
            void Sample(int frame, float thighAngle, float shinAngle)
            {
                var thigh = Quaternion.AngleAxis(thighAngle, Vector3.right) * Vector3.down * .405f;
                var shin = Quaternion.AngleAxis(shinAngle, Vector3.right) * Vector3.down * .415f;
                track.Observe(Hip, Hip + thigh, Hip + thigh + shin, true, true, .82f, 0f,
                    frame * dt, rgbSupport: !measured, measuredSupport: measured);
                Assert.That(track.LastSeen, Is.EqualTo(frame * dt));
            }
            Sample(0, 47f, -44f);
            Sample(1, 57f, -22f);
            Sample(2, 78f, 38f);
            Sample(3, 82f, 63f);
            Assert.That(-track.SwingOffset(.405f, .415f).z, Is.GreaterThan(.76f));
            Assert.That(track.Travel, Is.EqualTo(Vector3.zero));
        }

        [TestCase(true, true, false, true)]
        [TestCase(true, true, true, true)]
        [TestCase(false, true, false, false)]
        [TestCase(true, false, false, false)]
        public void ARecoveredShoeCanContinueItsObservedKneeThroughAForwardExtension(
            bool supportingLeg, bool matchingShin, bool lowKick, bool accepted)
        {
            const float leg = .9f;
            var track = new AstraFootTrack();
            track.Reset();
            Vector3 Segment(float angle) => Quaternion.AngleAxis(angle, Vector3.right) * (Vector3.down * .45f);
            track.Observe(Hip, Hip + Segment(0), Foot, true, true, leg, 0, 0);
            for (int i = 1; i <= 3; i++)
                track.Observe(Hip, Hip + Segment(i * 18f), Vector3.zero,
                    true, false, leg, 0, i * .04f, measuredSupport: false);
            Assert.That(track.LastSeen, Is.Zero);
            Assert.That(track.Contact, Is.True);
            Vector3 upper = Segment(70);
            Vector3 shin = Segment(lowKick ? 25 : 63) * (matchingShin ? 1f : 1.3f);
            Vector3 hip = Hip;
            if (lowKick) hip.y = .046f - upper.y - shin.y;
            var ankle = hip + upper + shin;
            track.Observe(hip, hip + upper, ankle, true, true, leg, 0f, .16f, measuredSupport: supportingLeg);
            Assert.That(track.LastSeen, Is.EqualTo(accepted ? .16f : 0f));
            Assert.That(track.HasMeasuredSwing, Is.EqualTo(accepted));
            Assert.That(track.Contact, Is.EqualTo(!accepted));
            Assert.That(track.Travel, Is.EqualTo(Vector3.zero));
            if (accepted)
            {
                Assert.That(-track.SwingOffset(.45f, .45f).z, Is.GreaterThan(.60f));
                Assert.That(track.Fresh(.34f), Is.False);
                track.Observe(Hip, Hip + Segment(22), Vector3.zero, true, false, leg, 0, .22f);
                Assert.That(track.HasKneeRetraction(.22f), Is.True);
                Assert.That(track.RetractionEndpoint.y, Is.LessThan(track.ObservedAnkle.y - .20f));
                Assert.That(track.LastSeen, Is.EqualTo(.16f));
                Assert.That(track.HasKneeRetraction(.35f), Is.False);
            }
        }

        [TestCase(true)]
        [TestCase(false)]
        public void AReturningShoeUsesItsObservedTargetWithoutClaimingGroundContact(bool support)
        {
            const float leg = .9f;
            Vector3 Segment(float angle) => Quaternion.AngleAxis(angle, Vector3.right) * (Vector3.down * .45f);
            var track = new AstraFootTrack();
            track.Reset();
            track.Observe(Hip, Hip + Segment(0), Foot, true, true, leg, 0, 0);
            track.Observe(Hip, Hip + Segment(35), Vector3.zero, true, false, leg, 0, .04f);
            track.Observe(Hip, Hip + Segment(55), Vector3.zero, true, false, leg, 0, .08f);
            Vector3 top = Hip + Segment(70);
            track.Observe(Hip, top, top + Segment(63), true, true, leg, 0f, .12f, measuredSupport: true);
            Assert.That(track.HasMeasuredSwing, Is.True);
            Vector3 hip = Hip + Vector3.up * .13f;
            Vector3 returningKnee = hip + Segment(18);
            var returningAnkle = returningKnee + Segment(5);
            track.Observe(hip, returningKnee, returningAnkle, true, true, leg, 0, .22f, measuredSupport: support);
            Assert.That(track.HasMeasuredReturn(.22f), Is.EqualTo(support));
            Assert.That(track.Contact, Is.False);
            Assert.That(track.LastSeen, Is.EqualTo(support ? .22f : .12f));
            Assert.That(track.HasMeasuredReturn(.35f), Is.False);
        }

        [Test]
        public void BothObservedFeetAndPelvisCanTakeOffAndLandTogether()
        {
            var flight = new AstraTakeoff();
            flight.Reset();
            flight.Observe(true, .85f, .03f, .02f, .85f, 1f);
            flight.Observe(true, .87f, .05f, .04f, .85f, 1.03f);
            flight.Observe(true, .93f, .13f, .12f, .85f, 1.09f);
            Assert.That(flight.Flying, Is.True);
            flight.Observe(true, 1.02f, .18f, .19f, .85f, 1.19f);
            Assert.That(flight.Flying, Is.True);
            flight.Observe(true, .86f, .035f, .12f, .85f, 1.29f);
            Assert.That(flight.Flying, Is.False);
        }

        [TestCase(.93f, .25f, .02f, true)]  // one kick, supporting foot still
        [TestCase(.93f, .46f, .13f, true)]  // one kick, support shoe rolling onto its toe
        [TestCase(.85f, .25f, .25f, true)]  // both ankles jump, pelvis still
        [TestCase(1.05f, .25f, .25f, false)] // stale or reconstructed endpoints
        public void OneKickOrUncorroboratedAnklesCannotCreateFlight(float hip, float left, float right, bool observed)
        {
            var flight = new AstraTakeoff();
            flight.Reset();
            flight.Observe(true, .85f, .02f, .02f, .85f, 1f);
            flight.Observe(observed, hip, left, right, .85f, 1.10f);
            Assert.That(flight.Flying, Is.False);
        }

        [Test]
        public void FeetCanExchangeHeightDuringOneMeasuredFlight()
        {
            var flight = new AstraTakeoff();
            flight.Reset();
            flight.Observe(true, .80f, .28f, .02f, .9f, 0f, 0f);
            flight.Observe(true, .96f, .46f, .16f, .9f, .09f, 0f);
            Assert.That(flight.Flying, Is.True);
            flight.Observe(true, 1.04f, .18f, .57f, .9f, .18f, 0f);
            Assert.That(flight.Flying, Is.True);
            flight.Observe(true, .87f, .025f, .36f, .9f, .27f, 0f);
            Assert.That(flight.Flying, Is.False);
        }

        [TestCase(true)]
        [TestCase(false)]
        public void RapidLegRotationCanUseIndependentlyMeasuredFlight(bool flight)
        {
            var track = new AstraFootTrack();
            track.Reset();
            track.Observe(Hip, Knee, Foot, true, true, .90f, 0, 1f);
            Vector3 knee = Hip + Quaternion.AngleAxis(67f, Vector3.left) * (Knee - Hip);
            Vector3 ankle = knee + Quaternion.AngleAxis(80f, Vector3.left) * (Foot - Knee);
            float now = 1f + 1f / 12f;
            track.Observe(Hip, knee, ankle, true, true, .90f, 0, now, measuredFlight: flight);
            Assert.That(track.LastSeen == now, Is.EqualTo(flight));
            Assert.That(track.HasSwingChain, Is.EqualTo(flight));
        }

    }
}
