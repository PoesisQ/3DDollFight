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
