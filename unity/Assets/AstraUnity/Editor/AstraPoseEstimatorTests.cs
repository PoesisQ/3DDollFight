using NUnit.Framework;
using UnityEngine;

namespace AstraUnity.Editor
{
    public sealed class AstraPoseEstimatorTests
    {
        const int Shoulder = (int)JointType.LeftShoulder, Elbow = (int)JointType.LeftElbow;
        const int Wrist = (int)JointType.LeftWrist, Pelvis = (int)JointType.BaseSpine;
        static readonly Vector3[] Offsets =
        {
            new(0, 660, 0), new(0, 480, 0), new(-200, 480, 0), new(-400, 280, 0), new(-650, 280, -250),
            new(200, 480, 0), new(400, 280, 0), new(650, 280, -250), new(0, 250, 0), Vector3.zero,
            new(-130, -30, 0), new(-130, -450, -50), new(-130, -870, 0),
            new(130, -30, 0), new(130, -450, -50), new(130, -870, 0),
            new(-600, 280, -200), new(600, 280, -200), new(0, 565, 0)
        };

        static SkeletonBody Body(float x, int id = 1)
        {
            var body = new SkeletonBody { id = id, status = 2, joints = new SkeletonJoint[19] };
            for (int i = 0; i < 19; i++)
                body.joints[i] = new SkeletonJoint { type = i, status = 2,
                    position = Offsets[i] + new Vector3(x, 0, 2200), orientation = new float[9] };
            return body;
        }

        static AstraPoseEstimator History(double interval = 1.0 / 30, float step = 60f)
        {
            var filter = new AstraPoseEstimator();
            for (int i = 0; i < 8; i++) filter.Observe(Body(i * step), i * interval);
            return filter;
        }

        [Test]
        public void TwoIndependentLegRangesCanSpanWeakSdkPacketsAtHalfCadence()
        {
            var filter = History(step: 0);
            var body = Body(0);
            var foot = body.Joint(JointType.LeftFoot);
            Vector3 rest = foot.position;
            Vector3 target = body.Joint(JointType.LeftKnee).position + new Vector3(-100, -160, -360);
            for (int n = 8; n < 24; n++)
            {
                foot.rangeVerified = n % 2 == 0;
                foot.status = foot.rangeVerified ? 2 : 1;
                foot.position = foot.rangeVerified ? target : rest;
                filter.Observe(body, n / 30.0);
                if (n == 8)
                    Assert.That(Vector3.Distance(filter.Sample(0).Joint(JointType.LeftFoot).position, rest), Is.LessThan(20));
            }
            Assert.That(Vector3.Distance(filter.Sample(0).Joint(JointType.LeftFoot).position, target), Is.LessThan(35));
        }

        [Test]
        public void TwoOwnedExposuresReplaceAConfidentWrongFootAndTheNextNativeRepeatIsMissing()
        {
            var actor = Body(0);
            var knee = actor.Joint(JointType.LeftKnee);
            var foot = actor.Joint(JointType.LeftFoot);
            Vector3 floor = foot.position, lifted = knee.position + new Vector3(-100, -160, -360);
            var frame = new SkeletonFrame { session = "station", sequence = 16, timestampMs = 1000 };
            var ray = new PoseRayJoint { type = foot.type, x = lifted.x, y = lifted.y, depthMm = lifted.z };
            var packet = new PoseRayFrame { bodySession = frame.session, bodyId = actor.id,
                bodySequence = 16, bodyTimestampMs = 1000, rangeStampMs = 10000, joints = new[] { ray } };
            var history = new LegRangeHistory();
            long last = 0;
            packet.ApplyLegDepth(frame, actor, ref last, history);
            Assert.That(foot.position, Is.EqualTo(floor));
            packet.rangeStampMs++;
            packet.ApplyLegDepth(frame, actor, ref last, history);
            Assert.That(foot.rangeCorrected, Is.False, "Repeating a single body exposure cannot confirm a lift");
            packet.bodySequence = frame.sequence = 18;
            packet.bodyTimestampMs = frame.timestampMs = 1067;
            packet.rangeStampMs = 10067;
            packet.ApplyLegDepth(frame, actor, ref last, history);
            Assert.That(foot.position, Is.EqualTo(lifted));
            Assert.That(foot.rangeCorrected && foot.rangeVerified, Is.True);
            var next = Body(0);
            frame.timestampMs = 1100;
            history.RejectRepeatedPositions(frame, next);
            Assert.That(next.Joint(JointType.LeftFoot).status, Is.Zero);
            Assert.That(next.Joint(JointType.RightFoot).status, Is.EqualTo(2));
            frame.timestampMs = 1234;
            next = Body(0);
            history.RejectRepeatedPositions(frame, next);
            Assert.That(next.Joint(JointType.LeftFoot).status, Is.EqualTo(2));
            // A new owned floor measurement ends the discrepancy before its timeout.
            packet.bodySequence = frame.sequence = 19;
            packet.bodyTimestampMs = frame.timestampMs = 1100;
            packet.rangeStampMs = 10100;
            ray.x = floor.x; ray.y = floor.y; ray.depthMm = floor.z;
            next = Body(0);
            packet.ApplyLegDepth(frame, next, ref last, history);
            history.RejectRepeatedPositions(frame, next);
            Assert.That(next.Joint(JointType.LeftFoot).status, Is.EqualTo(2));
            Assert.That(next.Joint(JointType.LeftFoot).rangeVerified, Is.False, "standing is not a lift");
            history.Select(frame.session, 2);
            frame.timestampMs = 1110;
            history.RejectRepeatedPositions(frame, next);
            Assert.That(next.Joint(JointType.LeftFoot).status, Is.EqualTo(2));
        }

        [TestCase(0)]
        [TestCase(1)]
        [TestCase(2)]
        public void PairedFootSurfaceReachesTheNormalNativeBodyAndFilter(int sdkStatus)
        {
            var actor = Body(0);
            var foot = actor.Joint(JointType.LeftFoot);
            foot.status = sdkStatus;
            Vector3 before = foot.position;
            var point = actor.Joint(JointType.LeftKnee).position + new Vector3(-100, -160, -360);
            var frame = new SkeletonFrame { session = "p1", sequence = 17, timestampMs = 1100 };
            var packet = new PoseRayFrame { bodySession = "p1", bodyId = 1, bodySequence = 16,
                bodyTimestampMs = 1075, rangeStampMs = 88004, rangeSkewMs = 10,
                joints = new[] { new PoseRayJoint { type = (int)JointType.LeftFoot, x = point.x,
                    y = point.y, depthMm = point.z } } };
            long last = 0;
            Assert.That(packet.IsValid(), Is.True);
            packet.ApplyLegDepth(frame, actor, ref last);
            var filter = new AstraPoseEstimator();
            filter.Observe(actor, 1);
            var rendered = filter.Sample(0).Joint(JointType.LeftFoot);
            Assert.That(rendered.status, Is.EqualTo(2));
            Assert.That(Vector3.Distance(rendered.position, sdkStatus == 2 ? before : point), Is.LessThan(.1f));
            foot.status = 0;
            packet.ApplyLegDepth(frame, actor, ref last);
            Assert.That(foot.status, Is.Zero, "one exposure cannot confirm itself twice");
        }

        [Test]
        public void RejectedKneeCannotReintroduceTheRejectedFootOnTheNextPacket()
        {
            var history = new LegRangeHistory();
            var frame = new SkeletonFrame { session = "station" };
            var rays = new PoseRayFrame { bodySession = frame.session, bodyId = 1,
                joints = new[] {
                    new PoseRayJoint { type = (int)JointType.LeftFoot, x = -190, y = 65, depthMm = 1440 },
                    new PoseRayJoint { type = (int)JointType.LeftKnee, x = -130, y = -150, depthMm = 1800 }
                } };
            long last = 0;
            for (int i = 0; i < 3; i++)
            {
                frame.sequence = rays.bodySequence = i + 1;
                frame.timestampMs = rays.bodyTimestampMs = 1000 + 67 * i;
                rays.rangeStampMs = frame.timestampMs + 5000;
                var actor = Body(0);
                rays.ApplyLegDepth(frame, actor, ref last, history);
                if (i == 2) Assert.That(actor.Joint(JointType.LeftFoot).rangeCorrected, Is.True);
            }
            frame.timestampMs += 33;
            var next = Body(40);
            history.RejectRepeatedPositions(frame, next);
            Assert.That(next.Joint(JointType.LeftKnee).status, Is.Zero);
            Assert.That(next.Joint(JointType.LeftFoot).status, Is.Zero);
            var other = Body(40, 2);
            history.RejectRepeatedPositions(frame, other);
            Assert.That(other.Joint(JointType.LeftFoot).status, Is.EqualTo(2));
        }

        [TestCase(28f, true)]
        [TestCase(200f, false)]
        public void TrackedShoeCorroborationKeepsTheNativeJoint(float depthDifference, bool agrees)
        {
            var actor = Body(0);
            var foot = actor.Joint(JointType.LeftFoot);
            Vector3 before = foot.position = actor.Joint(JointType.LeftKnee).position + new Vector3(-100, -160, -360);
            var frame = new SkeletonFrame { session = "p1", sequence = 16, timestampMs = 1075 };
            var packet = new PoseRayFrame { bodySession = "p1", bodyId = 1, bodySequence = 16,
                bodyTimestampMs = 1075, rangeStampMs = 88004, rangeSkewMs = 10,
                joints = new[] { new PoseRayJoint { type = (int)JointType.LeftFoot, x = before.x,
                    y = before.y, depthMm = before.z + depthDifference } } };
            long last = 0;
            packet.ApplyLegDepth(frame, actor, ref last);
            Assert.That(foot.rangeVerified, Is.EqualTo(agrees));
            Assert.That(foot.position, Is.EqualTo(before));
            foot.rangeVerified = false;
            packet.ApplyLegDepth(frame, actor, ref last);
            Assert.That(foot.rangeVerified, Is.False);
        }

        [TestCase("p2", 1, 1020, 1750)]
        [TestCase("p1", 2, 1020, 1750)]
        [TestCase("p1", 1, 1060, 1750)]
        [TestCase("p1", 1, 1020, 750)]
        public void StaleForeignOrUnreachableNativeSurfaceLeavesTheFootMissing(string session, int id, int time, float depth)
        {
            var actor = Body(0, id);
            actor.Joint(JointType.LeftFoot).status = 0;
            var frame = new SkeletonFrame { session = session, sequence = 6, timestampMs = time };
            var rays = new PoseRayFrame { bodySession = "p1", bodyId = 1, bodySequence = 5,
                bodyTimestampMs = 1000, rangeStampMs = 400, rangeSkewMs = 12,
                joints = new[] { new PoseRayJoint { type = (int)JointType.LeftFoot, x = -135, y = -575, depthMm = depth } } };
            long last = 0;
            rays.ApplyLegDepth(frame, actor, ref last);
            Assert.That(actor.Joint(JointType.LeftFoot).status, Is.Zero);
            rays.joints[0].type = (int)JointType.LeftElbow;
            Assert.That(rays.IsValid(), Is.False);
        }

        static SkeletonBody RgbSwing(float yaw)
        {
            var body = Body(0);
            body.rgbRecovered = true;
            foreach (var joint in body.joints) joint.status = 1;
            var shoulder = body.joints[Shoulder].position;
            var rotation = Quaternion.AngleAxis(yaw, Vector3.up);
            body.joints[Elbow].position = shoulder + rotation * new Vector3(0, -80, -240);
            body.joints[Wrist].position = shoulder + rotation * new Vector3(0, -100, -450);
            body.Joint(JointType.LeftHand).position = body.joints[Wrist].position + rotation * Vector3.back * 45f;
            return body;
        }

        [Test]
        public void RgbArmFollowsSwingPauseAndRecoilAtTwelveHertz()
        {
            var filter = new AstraPoseEstimator();
            int frame = 0;
            for (; frame < 8; frame++) filter.Observe(RgbSwing(0), frame / 12.0);
            foreach (float yaw in new[] { 38f, 38f, -13f, -38f, -38f, 10f })
            {
                var body = RgbSwing(yaw);
                filter.Observe(body, frame++ / 12.0);
                var wrist = filter.Sample(.01, true).joints[Wrist];
                Assert.That(wrist.status, Is.EqualTo(1));
                Assert.That(Vector3.Distance(wrist.position, body.joints[Wrist].position),
                    Is.LessThan(85f), $"Wrist failed to follow yaw {yaw} at frame {frame}");
            }
        }

        [TestCase(false)]
        [TestCase(true)]
        public void AFlyingRgbWristNeedsAVisibleElbowAndConsistentSegmentLengths(bool elbowVisible)
        {
            var filter = new AstraPoseEstimator();
            for (int i = 0; i < 8; i++) filter.Observe(RgbSwing(0), i / 12.0);
            var rest = filter.Sample(0).joints[Wrist].position;
            var corrupt = RgbSwing(38f);
            if (elbowVisible)
                corrupt.joints[Wrist].position += Vector3.back * 240f;
            else
                corrupt.joints[Elbow].status = 0;
            filter.Observe(corrupt, 8 / 12.0);
            Assert.That(Vector3.Distance(filter.Sample(0, true).joints[Wrist].position, rest), Is.LessThan(35f));
        }

        [TestCase(1.0 / 30)]
        [TestCase(.071)]
        public void NormalCadenceEnablesBoundedLeadWithoutMutatingCombatSample(double interval)
        {
            var filter = History(interval);
            var sample = filter.Sample(0);
            Vector3 saved = sample.joints[Wrist].position;
            var render = filter.Sample(interval * .8, true);
            Assert.That(render, Is.Not.SameAs(sample));
            Assert.That(render.joints[Wrist].status, Is.EqualTo(2));
            Assert.That((render.joints[Wrist].position - saved).magnitude, Is.InRange(20f, 80.01f));
            Assert.That(render.joints[Shoulder].position.x - sample.joints[Shoulder].position.x,
                Is.InRange(20f, 80.01f), "Both shoulders should advance during translation.");
            Vector3 first = render.joints[Wrist].position;
            Assert.That(filter.Sample(interval * .8, true).joints[Wrist].position, Is.EqualTo(first));
            Assert.That(sample.joints[Wrist].position, Is.EqualTo(saved));
            // Silent UDP beyond 1.5 sensor intervals gets only the occlusion forecast.
            var stale = filter.Sample(1.65 * interval, true).joints[Wrist];
            Assert.That(stale.status, Is.EqualTo(1));
            Assert.That(stale.position, Is.EqualTo(filter.Sample(1.65 * interval).joints[Wrist].position));
        }

        [TestCase(15f)]
        [TestCase(-15f)]
        public void FastTurningTorsoKeepsMeasuredHeadingAcrossAFullRotation(float step)
        {
            var filter = new AstraPoseEstimator();
            for (int i = 0; i < 48; i++)
            {
                var body = Body(0f);
                var rotation = Quaternion.AngleAxis(Mathf.Max(0, i - 10) * step, Vector3.up);
                var origin = new Vector3(10f * i, 0f, 2200f);
                for (int j = 0; j < body.joints.Length; j++)
                    body.joints[j].position = origin + rotation * Offsets[j];
                filter.Observe(body, i / 30.0);
                if (i < 15) continue;
                var render = filter.Sample(.025, true);
                void Check(JointType left, JointType right)
                {
                    var raw = body.Joint(right).position - body.Joint(left).position;
                    var span = render.Joint(right).position - render.Joint(left).position;
                    Assert.That(Vector3.Angle(raw, span), Is.LessThan(10f), $"{left} at frame {i}");
                }
                Check(JointType.LeftShoulder, JointType.RightShoulder);
                Check(JointType.LeftHip, JointType.RightHip);
            }
        }

        [Test]
        public void OnlyRepeatedAnatomicallySupportedRgbCanReacquireALostInferredHip()
        {
            var filter = new AstraPoseEstimator();
            SkeletonBody Visual(float x)
            {
                var body = Body(x);
                body.rgbRecovered = true;
                foreach (var joint in body.joints) joint.status = 1;
                return body;
            }
            for (int i = 0; i < 6; i++) filter.Observe(Visual(0), i * .04);
            filter.Observe(Visual(520), .44);
            Assert.That(filter.Sample(0)?.joints[Pelvis].status ?? 0, Is.Zero);
            // Moving the pelvis alone is a broken skeleton even if the point repeats.
            for (int i = 0; i < 4; i++)
            {
                var broken = Visual(0);
                broken.joints[Pelvis].position.x += 520;
                filter.Observe(broken, .50 + i * .04);
            }
            Assert.That(filter.Sample(0)?.joints[Pelvis].status ?? 0, Is.Zero);
            filter.Observe(Visual(505), .70);
            filter.Observe(Visual(515), .74);
            Assert.That(filter.Sample(0)?.joints[Pelvis].status ?? 0, Is.Zero);
            filter.Observe(Visual(525), .78);
            var recovered = filter.Sample(.085)?.joints[Pelvis];
            Assert.That(recovered?.status, Is.EqualTo(1));
            Assert.That(recovered.position.x, Is.EqualTo(525f).Within(2f));
        }

        [Test]
        public void AlternatingStaticNoiseDoesNotActivateMotionPrediction()
        {
            var filter = new AstraPoseEstimator();
            for (int i = 0; i < 10; i++) filter.Observe(Body(i % 2 == 0 ? -14f : 14f), i / 30.0);
            Vector3 observed = filter.Sample(0).joints[Pelvis].position;
            Assert.That(Vector3.Distance(observed, filter.Sample(.025, true).joints[Pelvis].position), Is.LessThan(.01f));
            filter.Observe(null, 10 / 30.0);
            Assert.That(Vector3.Distance(observed, filter.Sample(.035).joints[Pelvis].position), Is.LessThan(.01f));
        }

        [Test]
        public void SingleFlyPointThenMissingWristPreservesMotionAndForearmLength()
        {
            var filter = History();
            var last = filter.Sample(0).joints[Wrist].position;
            var spike = Body(8 * 60);
            spike.joints[Wrist].position += Vector3.forward * 700f;
            filter.Observe(spike, 8 / 30.0);
            var guarded = filter.Sample(0).joints[Wrist];
            Assert.That(guarded.status, Is.EqualTo(1));
            Assert.That(guarded.orientation, Is.Null);
            Assert.That(Mathf.Abs(guarded.position.z - last.z), Is.LessThan(15f));
            var missing = Body(9 * 60);
            missing.joints[Wrist].status = missing.joints[Elbow].status = 0;
            filter.Observe(missing, 9 / 30.0);
            var joints = filter.Sample(0).joints;
            Assert.That(joints[Wrist].position.x, Is.GreaterThan(last.x + 55f));
            Vector3 upper = joints[Elbow].position - joints[Shoulder].position;
            Vector3 lower = joints[Wrist].position - joints[Elbow].position;
            Assert.That(upper.magnitude, Is.EqualTo((Offsets[Elbow] - Offsets[Shoulder]).magnitude).Within(.1f));
            Assert.That(lower.magnitude, Is.EqualTo((Offsets[Wrist] - Offsets[Elbow]).magnitude).Within(.1f));
            var initialBend = Vector3.Cross(Offsets[Elbow] - Offsets[Shoulder], Offsets[Wrist] - Offsets[Elbow]);
            Assert.That(Vector3.Dot(initialBend, Vector3.Cross(upper, lower)), Is.GreaterThan(0f));
            Assert.That(Vector3.Angle(upper, lower), Is.LessThanOrEqualTo(145.01f));
            filter.Observe(Body(10 * 60), 10 / 30.0);
            Assert.That(filter.Sample(0).joints[Wrist].status, Is.EqualTo(1));
            for (int i = 11; i <= 13; i++) filter.Observe(Body(i * 60), i / 30.0);
            Assert.That(filter.Sample(0).joints[Wrist].status, Is.EqualTo(2));
        }

        [Test]
        public void ExpiryAndIdentityChangeClearMotion()
        {
            var filter = History();
            for (int i = 8; i <= 12; i++)
            {
                filter.Observe(null, i / 30.0);
                Assert.That(filter.Sample(0).joints[Wrist].status, Is.EqualTo(1));
            }
            filter.Observe(null, 13 / 30.0);
            Assert.That(filter.Sample(0), Is.Null);
            Assert.That(filter.TryPredictPosition(JointType.LeftWrist, 0, out _), Is.False);
            var replacement = Body(-550, 42);
            filter.Observe(replacement, 14 / 30.0);
            var sample = filter.Sample(.025, true);
            Assert.That(sample.id, Is.EqualTo(42));
            Assert.That(Vector3.Distance(sample.joints[Wrist].position, replacement.joints[Wrist].position), Is.LessThan(.01f));
            filter.Reset();
            Assert.That(filter.Sample(0), Is.Null);
        }

        [TestCase(true)]
        [TestCase(false)]
        public void TrackedButImpossibleArmSegmentKeepsItsValidAnchor(bool collapsedWrist)
        {
            var filter = History(step: 0f);
            var body = Body(0);
            if (collapsedWrist)
                body.joints[Wrist].position = body.joints[Elbow].position +
                    .35f * (body.joints[Wrist].position - body.joints[Elbow].position);
            else
                body.joints[Elbow].position = body.joints[Shoulder].position +
                    .32f * (body.joints[Elbow].position - body.joints[Shoulder].position);
            filter.Observe(body, 8 / 30.0);
            var joints = filter.Sample(0).joints;
            int rejected = collapsedWrist ? Wrist : Elbow;
            int anchor = collapsedWrist ? Elbow : Wrist;
            Assert.That(joints[rejected].status, Is.EqualTo(1));
            Assert.That(joints[anchor].status, Is.EqualTo(2));
            Assert.That(Vector3.Distance(joints[anchor].position, body.joints[anchor].position), Is.LessThan(.1f));
            Assert.That(Vector3.Distance(joints[Wrist].position, joints[Elbow].position), Is.EqualTo(
                Vector3.Distance(Offsets[Elbow], Offsets[Wrist])).Within(.5f));
            Assert.That(body.joints[rejected].status, Is.EqualTo(2), "keep original sensor confidence for diagnosis");
        }

        [Test]
        public void RecentlyStraightWristFollowsVisibleElbowThroughShortOutOfFrameGap()
        {
            var filter = new AstraPoseEstimator();
            var body = Body(0);
            var upper = body.joints[Shoulder].position;
            body.joints[Elbow].position = upper + Vector3.left * 270f;
            body.joints[Wrist].position = upper + Vector3.left * 510f;
            for (int i = 0; i < 8; i++) filter.Observe(body, i / 30.0);
            body.joints[Wrist].status = 0;
            for (int i = 1; i <= 7; i++)
            {
                float angle = i * 5f * Mathf.Deg2Rad;
                body.joints[Elbow].position = upper + 270f * new Vector3(-Mathf.Cos(angle), Mathf.Sin(angle), 0);
                filter.Observe(body, (7 + i) / 30.0);
            }
            var rendered = filter.Sample(0, true).joints;
            Assert.That(rendered[Wrist].status, Is.EqualTo(1));
            Vector3 a = rendered[Elbow].position - rendered[Shoulder].position;
            Vector3 b = rendered[Wrist].position - rendered[Elbow].position;
            Assert.That(Vector3.Angle(a, b), Is.LessThan(1f));
            Assert.That(b.magnitude, Is.EqualTo(240f).Within(.5f));
            Assert.That(filter.Sample(0).joints[Wrist].status, Is.Zero, "bounded visual completion cannot create a punch");
            for (int i = 15; i <= 20; i++) filter.Observe(body, i / 30.0);
            Assert.That(filter.Sample(0, true).joints[Wrist].status, Is.Zero);
        }

        [Test]
        public void SuddenReversalOfBentElbowBehindAFixedWristIsTreatedAsOcclusion()
        {
            var filter = new AstraPoseEstimator();
            var body = Body(0);
            var s = body.joints[Shoulder].position;
            body.joints[Wrist].position = s + Vector3.back * 360f;
            body.joints[Elbow].position = s + new Vector3(-90, 0, -180);
            for (int i = 0; i < 8; i++) filter.Observe(body, i / 30.0);
            body.joints[Elbow].position = s + new Vector3(90, 0, -180);
            filter.Observe(body, 8 / 30.0);
            var posed = filter.Sample(0).joints;
            Assert.That(posed[Elbow].status, Is.EqualTo(1));
            Assert.That(posed[Elbow].position.x, Is.LessThan(s.x - 70f));
            Assert.That(posed[Wrist].status, Is.EqualTo(2));
            Assert.That(Vector3.Distance(posed[Wrist].position, body.joints[Wrist].position), Is.LessThan(.5f));
        }

        [Test]
        public void SustainedMeasuredReachCanLocateNearlyStraightElbowPastThePredictionHorizon()
        {
            var filter = new AstraPoseEstimator();
            var b = Body(0);
            Vector3 shoulder = b.joints[Shoulder].position;
            b.joints[Elbow].position = shoulder + Vector3.back * 260f;
            b.joints[Wrist].position = shoulder + Vector3.back * 509f;
            for (int i = 0; i < 10; i++) filter.Observe(b, i / 30.0);
            b.joints[Elbow].status = 0;
            b.joints[Wrist].position = shoulder + Vector3.back * 498f;
            for (int i = 10; i <= 29; i++) filter.Observe(b, i / 30.0);
            var joints = filter.Sample(0, true).joints;
            Assert.That(joints[Elbow].status, Is.EqualTo(1));
            Assert.That(joints[Elbow].position.x, Is.LessThan(shoulder.x), "left elbow bends outwards");
            Assert.That((joints[Elbow].position - shoulder).magnitude, Is.EqualTo(260f).Within(1f));
            Assert.That((joints[Wrist].position - joints[Elbow].position).magnitude, Is.EqualTo(249f).Within(1f));
            Assert.That(filter.Sample(0).joints[Elbow].status, Is.Zero);
        }

        [Test]
        public void EstimatedBodyRetainsRecoveryAndRootProvenance()
        {
            var filter = new AstraPoseEstimator();
            var recovered = Body(0);
            recovered.rgbRecovered = true;
            recovered.rootDepthMeasured = false;
            filter.Observe(recovered, 1);
            Assert.That(filter.Sample(0, true).rgbRecovered, Is.True);
            Assert.That(filter.Sample(0).rootDepthMeasured, Is.False);
            recovered.rgbRecovered = false;
            recovered.rootDepthMeasured = true;
            filter.Observe(recovered, 1.04);
            Assert.That(filter.Sample(0).rgbRecovered, Is.False);
            Assert.That(filter.Sample(0, true).rootDepthMeasured, Is.True);
        }

        [Test]
        public void CalibratedRayCorrectsInferredLateralErrorWithoutRenewingContradictedDepth()
        {
            var filter = History(step: 0);
            var body = Body(0);
            Vector3 previous = body.joints[Elbow].position;
            body.joints[Elbow].status = 1;
            body.joints[Elbow].position += new Vector3(190, 0, 320);
            var rays = new[] { new PoseRayJoint { type = Elbow, x = previous.x + 30f, y = previous.y } };
            filter.Observe(body, 8 / 30.0, rays);
            Assert.That(filter.TryPredictPosition(JointType.LeftElbow, 0, out var corrected), Is.True);
            Assert.That(corrected.x, Is.InRange(previous.x + .01f, previous.x + 30f));
            Assert.That(corrected.z, Is.EqualTo(previous.z).Within(.05f));
            Assert.That(filter.Sample(0).joints[Elbow].status, Is.EqualTo(1));
            for (int i = 9; i <= 13; i++) filter.Observe(body, i / 30.0, rays);
            Assert.That(filter.TryPredictPosition(JointType.LeftElbow, 0, out _), Is.False);
        }

        [Test]
        public void FrozenLowConfidenceRepeatsAndDistantStretchStayBoundedWithoutSnappingArmPlane()
        {
            var filter = History(step: 0);
            float expectedForearm = (Offsets[Wrist] - Offsets[Elbow]).magnitude;

            // 1. Distant status==2 depth stretch (+180 mm) is clamped within +/-5% physiological bone length.
            var stretched = Body(0);
            stretched.joints[Wrist].position += (Offsets[Wrist] - Offsets[Elbow]).normalized * 180f;
            filter.Observe(stretched, 8 / 30.0);
            var clampedJoints = filter.Sample(0).joints;
            float clampedForearm = (clampedJoints[Wrist].position - clampedJoints[Elbow].position).magnitude;
            Assert.That(clampedForearm, Is.LessThanOrEqualTo(expectedForearm * 1.051f));

            // 2. Repeated exact-zero low-confidence hold from legacy bridge recordings is treated as missing:
            // held via parent-following up to Horizon (0.38 s), then expires cleanly past 0.38 s.
            var frozen = Body(0);
            frozen.joints[Wrist].status = 1;
            frozen.joints[Wrist].position = Offsets[Wrist] + new Vector3(-40, 20, 2200);
            filter.Observe(frozen, 9 / 30.0);
            for (int i = 10; i <= 19; i++) filter.Observe(frozen, i / 30.0); // 10/30 = 0.333 s <= 0.38 s
            Assert.That(filter.Sample(0).joints[Wrist].status, Is.EqualTo(1));
            for (int i = 20; i <= 22; i++) filter.Observe(frozen, i / 30.0); // 13/30 = 0.433 s > 0.38 s
            Assert.That(filter.Sample(0).joints[Wrist].status, Is.EqualTo(0));

            // 3. Re-establish arm and verify opposite elbow bend plane on status==1 wrist does not snap flex to 0.
            filter = History(step: 0);
            var rotated = Body(0);
            rotated.joints[Wrist].status = 1;
            Vector3 upper = (Offsets[Elbow] - Offsets[Shoulder]).normalized;
            Vector3 oldLower = (Offsets[Wrist] - Offsets[Elbow]).normalized;
            Vector3 flippedLower = Vector3.Reflect(oldLower, upper);
            rotated.joints[Wrist].position = rotated.joints[Elbow].position + flippedLower * expectedForearm;
            filter.Observe(rotated, 8 / 30.0);
            var posed = filter.Sample(0).joints;
            float flexDeg = Vector3.Angle(posed[Elbow].position - posed[Shoulder].position,
                posed[Wrist].position - posed[Elbow].position);
            Assert.That(flexDeg, Is.GreaterThan(8f));

            // 4. Anisotropic Z-axis scaling at 3.6 m crushes structured-light depth noise more strongly than lateral X/Y.
            filter = new AstraPoseEstimator();
            for (int i = 0; i < 16; i++)
            {
                var far = Body(0);
                float sign = i % 2 == 0 ? 1f : -1f;
                for (int j = 0; j < 19; j++) far.joints[j].position += new Vector3(sign * 20f, 0f, 1400f + sign * 20f);
                filter.Observe(far, i / 30.0);
            }
            Vector3 a = filter.Sample(0).joints[Wrist].position;
            var nextFar = Body(0);
            for (int j = 0; j < 19; j++) nextFar.joints[j].position += new Vector3(20f, 0f, 1400f + 20f);
            filter.Observe(nextFar, 16 / 30.0);
            Vector3 b = filter.Sample(0).joints[Wrist].position;
            Assert.That(Mathf.Abs(b.z - a.z), Is.LessThan(Mathf.Abs(b.x - a.x)));
            Assert.That(Mathf.Abs(b.z - a.z), Is.LessThan(6f));

            // 5. A 3-frame fast forward snap-jab at 2.8 m preserves > 88% of full wrist reach without lag collapse.
            filter = new AstraPoseEstimator();
            Vector3 guardElbow = new Vector3(-90f, -220f, -150f); // |upper| = 281 mm
            Vector3 guardFore = new Vector3(30f, 110f, -235f);    // |lower| = 261 mm (total arm = 542 mm)
            for (int i = 0; i < 6; i++)
            {
                var guard = Body(0);
                for (int j = 0; j < 19; j++) guard.joints[j].position.z += 600f; // z ~ 2.8 m
                guard.joints[Elbow].position = guard.joints[Shoulder].position + guardElbow;
                guard.joints[Wrist].position = guard.joints[Elbow].position + guardFore;
                filter.Observe(guard, i / 30.0);
            }
            float startZ = filter.Sample(0).joints[Wrist].position.z;
            // Extend from z_rel = -385 mm out to -530 mm (+145 mm) or from retracted chamber (-195 mm) to -525 mm (+330 mm):
            // start from a chambered guard (z_rel = -195 mm) with the same 542 mm bone lengths.
            Vector3 chamberElbow = new Vector3(-110f, -235f, -110f); // 281.5 mm
            Vector3 chamberFore = new Vector3(40f, 242f, -85f);      // 259.6 mm (wrist z_rel = -195 mm)
            for (int i = 6; i < 10; i++)
            {
                var chamber = Body(0);
                for (int j = 0; j < 19; j++) chamber.joints[j].position.z += 600f;
                chamber.joints[Elbow].position = chamber.joints[Shoulder].position + chamberElbow;
                chamber.joints[Wrist].position = chamber.joints[Elbow].position + chamberFore;
                filter.Observe(chamber, i / 30.0);
            }
            startZ = filter.Sample(0).joints[Wrist].position.z;
            float[] jabSteps = { -110f, -220f, -330f };
            for (int k = 0; k < jabSteps.Length; k++)
            {
                var punch = Body(0);
                for (int j = 0; j < 19; j++) punch.joints[j].position.z += 600f;
                float frac = (k + 1) / 3f;
                punch.joints[Elbow].position = punch.joints[Shoulder].position +
                    Vector3.Lerp(chamberElbow, new Vector3(-40f, -20f, -275f), frac);
                punch.joints[Wrist].position = punch.joints[Shoulder].position +
                    new Vector3(Mathf.Lerp(-70f, -40f, frac), Mathf.Lerp(7f, -15f, frac), -195f + jabSteps[k]);
                filter.Observe(punch, (10 + k) / 30.0);
            }
            float peakExtension = startZ - filter.Sample(0).joints[Wrist].position.z;
            Assert.That(peakExtension, Is.GreaterThan(290f));
        }
    }
}
