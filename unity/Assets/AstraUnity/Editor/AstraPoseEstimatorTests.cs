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
            Vector3 first = render.joints[Wrist].position;
            Assert.That(filter.Sample(interval * .8, true).joints[Wrist].position, Is.EqualTo(first));
            Assert.That(sample.joints[Wrist].position, Is.EqualTo(saved));
            // Silent UDP beyond 1.5 sensor intervals gets only the occlusion forecast.
            var stale = filter.Sample(1.65 * interval, true).joints[Wrist];
            Assert.That(stale.status, Is.EqualTo(1));
            Assert.That(stale.position, Is.EqualTo(filter.Sample(1.65 * interval).joints[Wrist].position));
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
    }
}
