using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using DollFight;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

namespace AstraUnity.Editor
{
    public sealed class AstraManifoldRuntimeIntegrationTests
    {
        const BindingFlags Private = BindingFlags.NonPublic | BindingFlags.Instance;
        const int Shoulder = (int)JointType.LeftShoulder;
        const int Elbow = (int)JointType.LeftElbow;
        const int Wrist = (int)JointType.LeftWrist;
        const int Pelvis = (int)JointType.BaseSpine;

        static readonly float[] Identity = { 1, 0, 0, 0, 1, 0, 0, 0, 1 };
        static readonly Vector3[] Offsets =
        {
            new(0, 660, 0), new(0, 480, 0), new(-200, 480, 0), new(-400, 280, 0), new(-650, 280, -250),
            new(200, 480, 0), new(400, 280, 0), new(650, 280, -250), new(0, 250, 0), Vector3.zero,
            new(-130, -30, 0), new(-130, -450, -50), new(-130, -870, 0),
            new(130, -30, 0), new(130, -450, -50), new(130, -870, 0),
            new(-600, 280, -200), new(600, 280, -200), new(0, 565, 0)
        };

        static SkeletonBody MakeBody(Vector3 rootMm, int id = 1)
        {
            var body = new SkeletonBody { id = id, status = 2, joints = new SkeletonJoint[19] };
            for (int i = 0; i < 19; i++)
                body.joints[i] = new SkeletonJoint
                {
                    type = i,
                    status = 2,
                    position = Offsets[i] + rootMm,
                    orientation = Identity
                };
            return body;
        }

        static SkeletonBody MakePunchBody(float reachFraction, int id = 1, bool occludeWrist = false, bool occludeElbow = false)
        {
            var body = MakeBody(new Vector3(0f, 0f, 2200f), id);
            Vector3 shoulder = body.joints[Shoulder].position;
            // Upper arm 280 mm, forearm 260 mm extending cleanly forward toward the Astra lens (-Z).
            Vector3 elbowStart = new Vector3(-110f, -225f, -125f); // ~280 mm
            Vector3 elbowEnd = new Vector3(-35f, -30f, -276f);     // ~280 mm
            Vector3 elbowOffset = Vector3.Lerp(elbowStart, elbowEnd, reachFraction).normalized * 280f;
            Vector3 foreStart = new Vector3(45f, 180f, -183f);     // ~260 mm
            Vector3 foreEnd = new Vector3(15f, -10f, -259f);       // ~260 mm
            Vector3 foreOffset = Vector3.Lerp(foreStart, foreEnd, reachFraction).normalized * 260f;
            body.joints[Elbow].position = shoulder + elbowOffset;
            body.joints[Wrist].position = body.joints[Elbow].position + foreOffset;
            body.joints[4].position = body.joints[Wrist].position + foreOffset.normalized * 70f;
            if (occludeElbow) body.joints[Elbow].status = 0;
            if (occludeWrist)
            {
                body.joints[Wrist].status = 0;
                body.joints[4].status = 0;
            }
            return body;
        }

        static SkeletonFrame WrapFrame(SkeletonBody body, long sequence, long timestampMs, string session = "manifold-test") =>
            new SkeletonFrame
            {
                version = 1,
                session = session,
                sequence = sequence,
                sourceFrame = (int)sequence,
                timestampMs = timestampMs,
                simulated = true,
                units = "mm",
                bodies = body != null ? new[] { body } : Array.Empty<SkeletonBody>()
            };

        [Test]
        public void DefaultWeightsResourceExistsAndValidatesIntegrity()
        {
            var asset = Resources.Load<TextAsset>(PoseResidualMlp.DefaultResourcePath);
            Assert.That(asset, Is.Not.Null, "Missing bundled DCT-Manifold-siMLPe weights in Resources.");
            byte[] bytes = asset.bytes;
            Assert.That(bytes.Length, Is.EqualTo(PoseResidualMlp.ExpectedByteCount));

            var mlp = PoseResidualMlp.TryLoadDefault();
            Assert.That(mlp, Is.Not.Null);

            Assert.Throws<InvalidDataException>(() => new PoseResidualMlp(new byte[bytes.Length - 4]));
            Assert.Throws<InvalidDataException>(() => new PoseResidualMlp(new byte[bytes.Length + 4]));

            byte[] corrupted = (byte[])bytes.Clone();
            byte[] nanBytes = BitConverter.GetBytes(float.NaN);
            Array.Copy(nanBytes, 0, corrupted, 0, 4);
            Assert.Throws<InvalidDataException>(() => new PoseResidualMlp(corrupted));
        }

        [Test]
        public void ManifoldMlpPreservesZeroStaticDriftSo2EquivarianceAndZeroWarmAllocation()
        {
            var mlp = PoseResidualMlp.TryLoadDefault();
            Assert.That(mlp, Is.Not.Null);

            // 1. Exact algebraic zero drift on any stationary pose at arbitrary yaw.
            var staticHistory = new SkeletonBody[PoseResidualMlp.Frames];
            var times = new double[PoseResidualMlp.Frames];
            var future = new Vector3[PoseResidualMlp.Horizons * PoseResidualMlp.Joints];
            Quaternion yaw37 = Quaternion.Euler(0f, 37f, 0f);
            for (int t = 0; t < PoseResidualMlp.Frames; t++)
            {
                var body = MakeBody(new Vector3(120f, -40f, 2500f));
                Vector3 root = body.joints[Pelvis].position;
                for (int j = 0; j < PoseResidualMlp.Joints; j++)
                    body.joints[j].position = root + yaw37 * (body.joints[j].position - root);
                staticHistory[t] = body;
                times[t] = t / 30.0;
            }
            mlp.Predict(staticHistory, times, future);
            Vector3 rootRef = staticHistory[7].joints[Pelvis].position;
            for (int hz = 0; hz < PoseResidualMlp.Horizons; hz++)
                for (int j = 0; j < PoseResidualMlp.Joints; j++)
                {
                    Vector3 expected = staticHistory[7].joints[j].position - rootRef;
                    Assert.That(Vector3.Distance(future[hz * 19 + j], expected), Is.LessThan(0.002f),
                        $"Static drift at horizon {hz}, joint {j}");
                }

            // 2. Camera-aligned 180-degree yaw equivariance (|ux|, |uz| invariant) & bounded arbitrary yaw.
            var punch0 = new SkeletonBody[PoseResidualMlp.Frames];
            var punch180 = new SkeletonBody[PoseResidualMlp.Frames];
            var punch127 = new SkeletonBody[PoseResidualMlp.Frames];
            var future0 = new Vector3[PoseResidualMlp.Horizons * PoseResidualMlp.Joints];
            var future180 = new Vector3[PoseResidualMlp.Horizons * PoseResidualMlp.Joints];
            var future127 = new Vector3[PoseResidualMlp.Horizons * PoseResidualMlp.Joints];
            Quaternion yaw180 = Quaternion.Euler(0f, 180f, 0f);
            Quaternion yaw127 = Quaternion.Euler(0f, 127f, 0f);
            for (int t = 0; t < PoseResidualMlp.Frames; t++)
            {
                bool occluded = t >= 6;
                var b0 = MakePunchBody(t / 7f, occludeWrist: occluded);
                var b180 = MakePunchBody(t / 7f, occludeWrist: occluded);
                var b127 = MakePunchBody(t / 7f, occludeWrist: occluded);
                Vector3 r180 = b180.joints[Pelvis].position;
                Vector3 r127 = b127.joints[Pelvis].position;
                for (int j = 0; j < PoseResidualMlp.Joints; j++)
                {
                    b180.joints[j].position = r180 + yaw180 * (b180.joints[j].position - r180);
                    b127.joints[j].position = r127 + yaw127 * (b127.joints[j].position - r127);
                }
                punch0[t] = b0;
                punch180[t] = b180;
                punch127[t] = b127;
            }
            mlp.Predict(punch0, times, future0);
            mlp.Predict(punch180, times, future180);
            mlp.Predict(punch127, times, future127);
            for (int hz = 0; hz < PoseResidualMlp.Horizons; hz++)
                for (int j = 0; j < PoseResidualMlp.Joints; j++)
                {
                    Vector3 rotated180 = yaw180 * future0[hz * 19 + j];
                    Assert.That(Vector3.Distance(rotated180, future180[hz * 19 + j]), Is.LessThan(0.05f),
                        $"180-deg SO(2) equivariance error at horizon {hz}, joint {j}");
                    // Arbitrary yaw modulates camera depth-axis anisotropy ctx[10], while staying tightly bounded.
                    Vector3 rotated127 = yaw127 * future0[hz * 19 + j];
                    Assert.That(Vector3.Distance(rotated127, future127[hz * 19 + j]), Is.LessThan(40f),
                        $"Arbitrary yaw camera-anisotropy divergence at horizon {hz}, joint {j}");
                }

            // 3. Zero GC heap allocation on warm inference calls.
            for (int i = 0; i < 8; i++) mlp.Predict(punch0, times, future0);
            long beforeBytes = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 64; i++) mlp.Predict(punch0, times, future0);
            long afterBytes = GC.GetAllocatedBytesForCurrentThread();
            Assert.That(afterBytes - beforeBytes, Is.EqualTo(0L), "Warm DCT-Manifold-siMLPe inference must allocate zero GC memory.");
        }

        [Test]
        public void IntegratedEstimatorActivatesAfterWarmupAndClearsOnStallOrReset()
        {
            var mlp = PoseResidualMlp.TryLoadDefault();
            var filter = new AstraPoseEstimator(mlp);
            Assert.That(filter.HasManifoldPredictor, Is.True);
            Assert.That(filter.HasManifoldForecast, Is.False);

            for (int i = 0; i < PoseResidualMlp.Frames - 1; i++)
            {
                filter.Observe(MakeBody(new Vector3(i * 40f, 0f, 2200f)), i / 30.0);
                Assert.That(filter.ManifoldHistoryCount, Is.EqualTo(i + 1));
                Assert.That(filter.HasManifoldForecast, Is.False);
            }
            filter.Observe(MakeBody(new Vector3(7 * 40f, 0f, 2200f)), 7 / 30.0);
            Assert.That(filter.ManifoldHistoryCount, Is.EqualTo(PoseResidualMlp.Frames));
            Assert.That(filter.HasManifoldForecast, Is.True);

            // Long packet stall (> Horizon) clears stale history window cleanly.
            filter.Observe(MakeBody(new Vector3(8 * 40f, 0f, 2200f)), 7 / 30.0 + 0.60);
            Assert.That(filter.ManifoldHistoryCount, Is.EqualTo(1));
            Assert.That(filter.HasManifoldForecast, Is.False);

            // Re-fill window then verify body ID switch resets manifold forecast cleanly.
            for (int i = 1; i < PoseResidualMlp.Frames; i++)
                filter.Observe(MakeBody(new Vector3((8 + i) * 40f, 0f, 2200f)), 7 / 30.0 + 0.60 + i / 30.0);
            Assert.That(filter.HasManifoldForecast, Is.True);

            filter.Observe(MakeBody(new Vector3(-300f, 0f, 2200f), id: 99), 7 / 30.0 + 0.60 + 8 / 30.0);
            Assert.That(filter.ManifoldHistoryCount, Is.EqualTo(1));
            Assert.That(filter.HasManifoldForecast, Is.False);

            filter.Reset();
            Assert.That(filter.ManifoldHistoryCount, Is.EqualTo(0));
            Assert.That(filter.HasManifoldForecast, Is.False);
        }

        [TestCase(1.0 / 30)]
        [TestCase(.071)]
        public void IntegratedEstimatorPreservesBoundedLeadStaticNoiseGuardAndRayFusion(double interval)
        {
            var mlp = PoseResidualMlp.TryLoadDefault();
            var filter = new AstraPoseEstimator(mlp);
            for (int i = 0; i < 8; i++)
                filter.Observe(MakeBody(new Vector3(i * 60f, 0f, 2200f)), i * interval);
            Assert.That(filter.HasManifoldForecast, Is.True);

            var combat = filter.Sample(0);
            Vector3 saved = combat.joints[Wrist].position;
            var render = filter.Sample(interval * .8, true);
            Assert.That(render.joints[Wrist].status, Is.EqualTo(2));
            Assert.That((render.joints[Wrist].position - saved).magnitude, Is.InRange(20f, 80.01f));
            Assert.That(combat.joints[Wrist].position, Is.EqualTo(saved));

            var staleDisplay = filter.Sample(1.65 * interval, true).joints[Wrist];
            var staleCombat = filter.Sample(1.65 * interval, false).joints[Wrist];
            Assert.That(staleDisplay.status, Is.EqualTo(1));
            Assert.That(staleDisplay.position, Is.EqualTo(staleCombat.position));

            // Alternating static noise must remain completely calm with manifold active.
            var staticFilter = new AstraPoseEstimator(PoseResidualMlp.TryLoadDefault());
            for (int i = 0; i < 10; i++)
                staticFilter.Observe(MakeBody(new Vector3(i % 2 == 0 ? -14f : 14f, 0f, 2200f)), i / 30.0);
            Assert.That(staticFilter.HasManifoldForecast, Is.True);
            Vector3 observed = staticFilter.Sample(0).joints[Pelvis].position;
            Assert.That(Vector3.Distance(observed, staticFilter.Sample(.025, true).joints[Pelvis].position), Is.LessThan(.05f));

            // RGB ray lateral correction on inferred elbow must remain intact without renewing contradicted depth.
            var rayFilter = new AstraPoseEstimator(PoseResidualMlp.TryLoadDefault());
            for (int i = 0; i < 8; i++)
                rayFilter.Observe(MakeBody(new Vector3(0f, 0f, 2200f)), i / 30.0);
            var body = MakeBody(new Vector3(0f, 0f, 2200f));
            Vector3 prevElbow = body.joints[Elbow].position;
            body.joints[Elbow].status = 1;
            body.joints[Elbow].position += new Vector3(190f, 0f, 320f);
            var rays = new[] { new PoseRayJoint { type = Elbow, x = prevElbow.x + 30f, y = prevElbow.y } };
            rayFilter.Observe(body, 8 / 30.0, rays);
            Assert.That(rayFilter.TryPredictPosition(JointType.LeftElbow, 0, out var corrected), Is.True);
            Assert.That(corrected.x, Is.InRange(prevElbow.x + .01f, prevElbow.x + 30f));
            Assert.That(corrected.z, Is.EqualTo(prevElbow.z).Within(.05f));
        }

        [Test]
        public void OccludedFastPunchAdvancesContinuouslyWithoutSawtoothAndRecoversSmoothly()
        {
            var mlp = PoseResidualMlp.TryLoadDefault();
            var filter = new AstraPoseEstimator(mlp);

            // 8-frame mid-punch acceleration (0 -> 0.56 reach) so occlusion begins during peak speed.
            for (int i = 0; i < 8; i++)
                filter.Observe(MakePunchBody(i * 0.08f), i / 30.0);
            Assert.That(filter.HasManifoldForecast, Is.True);

            Vector3 lastObservedWrist = filter.Sample(0).joints[Wrist].position;
            Vector3 prevRenderedWrist = lastObservedWrist;
            float maxBacktrackMm = 0f;

            // Occlude LeftWrist for 3 consecutive packets while elbow/shoulder continue moving forward.
            for (int i = 8; i <= 10; i++)
            {
                float reach = Mathf.Min(1f, i * 0.08f);
                filter.Observe(MakePunchBody(reach, occludeWrist: true), i / 30.0);
                Assert.That(filter.HasManifoldForecast, Is.True);

                var atPacket = filter.Sample(0, false);
                var midFrame = filter.Sample(0.016, true);
                Assert.That(atPacket.joints[Wrist].status, Is.EqualTo(1));
                Assert.That(midFrame.joints[Wrist].status, Is.EqualTo(1));

                // Wrist moving toward -Z must not suffer a sawtooth snap back to anchor on packet arrival.
                float packetBacktrack = atPacket.joints[Wrist].position.z - prevRenderedWrist.z;
                if (packetBacktrack > maxBacktrackMm) maxBacktrackMm = packetBacktrack;
                prevRenderedWrist = midFrame.joints[Wrist].position;

                // Anatomical forearm length stays invariant under manifold + limb projection.
                float forearmLen = Vector3.Distance(atPacket.joints[Wrist].position, atPacket.joints[Elbow].position);
                Assert.That(forearmLen, Is.EqualTo(260f).Within(1.0f), $"Forearm length at occluded frame {i}");

                // TryPredictPosition must remain available and consistent (no parent double-counting).
                Assert.That(filter.TryPredictPosition(JointType.LeftWrist, 0, out var predictedWrist), Is.True);
                Assert.That(Vector3.Distance(predictedWrist, atPacket.joints[Wrist].position), Is.LessThan(35f),
                    $"Pre-projection TryPredictPosition diverged from Sample at frame {i}");
            }

            Assert.That(maxBacktrackMm, Is.LessThan(25f), "Occluded wrist snapped backward on packet arrival.");
            var occludedFinal = filter.Sample(0).joints[Wrist].position;
            Assert.That(occludedFinal.z, Is.LessThan(lastObservedWrist.z - 25f),
                "Occluded wrist failed to continue forward along the punch trajectory.");

            // Reacquire wrist at frame 11 and confirm smooth recovery without a sudden teleport.
            var beforeRecovery = filter.Sample(1.0 / 30.0, false).joints[Wrist].position;
            filter.Observe(MakePunchBody(0.88f, occludeWrist: false), 11 / 30.0);
            Assert.That(filter.IsRecovering(JointType.LeftWrist), Is.True);
            var justRecovered = filter.Sample(0, false).joints[Wrist].position;
            Assert.That(Vector3.Distance(beforeRecovery, justRecovered), Is.LessThan(35f),
                "Recovery from DCT-Manifold-siMLPe forecast caused a visual snap.");
        }

        [Test]
        public void FlyPointSpikeIsGatedBeforeEnteringManifoldHistory()
        {
            var filter = new AstraPoseEstimator(PoseResidualMlp.TryLoadDefault());
            for (int i = 0; i < 8; i++)
                filter.Observe(MakeBody(new Vector3(i * 40f, 0f, 2200f)), i / 30.0);
            Vector3 before = filter.Sample(0).joints[Wrist].position;

            var spike = MakeBody(new Vector3(8 * 40f, 0f, 2200f));
            spike.joints[Wrist].position += Vector3.forward * 750f;
            filter.Observe(spike, 8 / 30.0);

            var atPacket = filter.Sample(0).joints[Wrist];
            var atHorizon = filter.Sample(2.0 / 30.0).joints[Wrist];
            Assert.That(atPacket.status, Is.EqualTo(1));
            Assert.That(Mathf.Abs(atPacket.position.z - before.z), Is.LessThan(20f),
                "Fly-point spike corrupted immediate sample.");
            Assert.That(Mathf.Abs(atHorizon.position.z - before.z), Is.LessThan(35f),
                "Fly-point spike poisoned DCT-Manifold-siMLPe history buffer.");
        }

        [Test]
        public void ReceiverAutoLoadsManifoldAndDrivesFullRetargetAndCombatPipeline()
        {
            var root = new GameObject("Manifold integration avatar");
            var station = new GameObject("Manifold integration station");
            try
            {
                var model = Object.Instantiate(Resources.Load<GameObject>("DollFight/Characters/TripoB9E9"), root.transform);
                var actor = root.AddComponent<HumanoidReplay>();
                actor.externallyDriven = true;
                actor.existingHumanoid = model.GetComponent<Animator>();
                actor.LoadLiveAsync(null).GetAwaiter().GetResult();

                station.SetActive(false);
                var live = station.AddComponent<AstraLivePlayer>();
                live.receiver = station.AddComponent<AstraSkeletonReceiver>();
                live.handReceiver = station.AddComponent<AstraHandReceiver>();
                typeof(AstraLivePlayer).GetField("actor", Private).SetValue(live, actor);
                typeof(AstraLivePlayer).GetField("initialHip", Private).SetValue(live, actor.Bones[0].position);

                Assert.That(live.receiver.ConfigureManifoldPosePredictor(), Is.True,
                    "AstraSkeletonReceiver failed to auto-load default DCT-Manifold-siMLPe weights.");
                Assert.That(live.receiver.HasManifoldPosePredictor, Is.True);

                long nowTicks = Stopwatch.GetTimestamp();
                // 8 frames warm-up + calibration in T-pose / punch build-up.
                for (int i = 0; i < 8; i++)
                {
                    var b = MakePunchBody(i * 0.08f);
                    Assert.That(live.receiver.IngestFrame(WrapFrame(b, i + 1, (i + 1) * 33), nowTicks), Is.True);
                }
                Assert.That(live.receiver.ManifoldForecastActive, Is.True,
                    "Receiver did not activate DCT-Manifold-siMLPe after 8 valid packets.");
                Assert.That(live.Calibrate(live.receiver.SampleBody(false)), Is.True);

                // Inject occluded wrist punch packet through AstraSkeletonReceiver production path.
                var occluded = MakePunchBody(0.80f, occludeWrist: true);
                Assert.That(live.receiver.IngestFrame(WrapFrame(occluded, 9, 9 * 33), Stopwatch.GetTimestamp()), Is.True);
                Assert.That(live.receiver.ManifoldForecastActive, Is.True);

                var combatBody = live.receiver.SampleBody(false);
                var displayBody = live.receiver.SampleBody(true);
                Assert.That(combatBody, Is.Not.Null);
                Assert.That(displayBody, Is.Not.Null);
                Assert.That(combatBody.joints[Wrist].status, Is.EqualTo(1));
                Assert.That(displayBody.joints[Wrist].status, Is.EqualTo(1));

                // Exercise real retargeting on TripoB9E9 with the manifold-predicted display body.
                typeof(AstraLivePlayer).GetField("lastBodyAt", Private).SetValue(live, 1f);
                typeof(AstraLivePlayer).GetMethod("PoseLiveSkeleton", Private).Invoke(
                    live, new object[] { displayBody, Quaternion.identity, 12f, 1f, 1f / 60f });
                for (int b = 0; b < actor.Bones.Length; b++)
                {
                    if (actor.Bones[b] == null) continue;
                    Vector3 pos = actor.Bones[b].position;
                    Assert.That(float.IsFinite(pos.x) && float.IsFinite(pos.y) && float.IsFinite(pos.z), Is.True,
                        $"Bone {b} became non-finite under DCT-Manifold-siMLPe.");
                }

                // Verify TryPredictPosition gates optical palm depth fusion accurately (accept near, reject far).
                Assert.That(live.receiver.TryPredictPosition(JointType.LeftWrist, out var predictedWrist), Is.True);
                var nearHand = new HandEntry
                {
                    side = "Left",
                    confidence = 0.95f,
                    wrist = new[] { predictedWrist.x + 25f, predictedWrist.y, predictedWrist.z - 20f },
                    wristDepthMeasured = true,
                    wristBodyId = 1,
                    wristBodySession = "manifold-test"
                };
                var farHand = new HandEntry
                {
                    side = "Left",
                    confidence = 0.95f,
                    wrist = new[] { predictedWrist.x + 320f, predictedWrist.y, predictedWrist.z },
                    wristDepthMeasured = true,
                    wristBodyId = 1,
                    wristBodySession = "manifold-test"
                };
                var matchMethod = typeof(AstraLivePlayer).GetMethod("MatchesPredictedWrist", Private);
                Assert.That(matchMethod.Invoke(live, new object[] { farHand, 0, combatBody }), Is.False,
                    "Far optical hand should be rejected by manifold wrist prediction gate.");
                Assert.That(matchMethod.Invoke(live, new object[] { nearHand, 0, combatBody }), Is.True,
                    "Near optical hand should match manifold wrist prediction gate.");

                // Exercise MapPose combat input projection with the manifold-estimated body.
                typeof(AstraLivePlayer).GetMethod("MapPose", Private).Invoke(
                    live, new object[] { combatBody, live.receiver.ToWorldPosition(combatBody.joints[Pelvis].position), 1f });
                Assert.That(live.SensorPose.visible[7], Is.True);
                Assert.That(live.SensorPose.wristDepthEstimated[0], Is.True);
            }
            finally
            {
                Object.DestroyImmediate(station);
                Object.DestroyImmediate(root);
            }
        }

        [Test]
        public void ReceiverGracefullyFallsBackWhenManifoldDisabledOrWeightsInvalid()
        {
            var holder = new GameObject("Manifold fallback receiver");
            try
            {
                holder.SetActive(false);
                var receiver = holder.AddComponent<AstraSkeletonReceiver>();

                // 1. Explicit opt-out keeps pure biomechanical S2 estimator running.
                receiver.useManifoldPosePredictor = false;
                Assert.That(receiver.ConfigureManifoldPosePredictor(), Is.False);
                Assert.That(receiver.HasManifoldPosePredictor, Is.False);
                long nowTicks = Stopwatch.GetTimestamp();
                for (int i = 0; i < 8; i++)
                    Assert.That(receiver.IngestFrame(WrapFrame(MakeBody(new Vector3(0f, 0f, 2200f)), i + 1, (i + 1) * 33), nowTicks), Is.True);
                Assert.That(receiver.ManifoldForecastActive, Is.False);
                Assert.That(receiver.SampleBody(false), Is.Not.Null);

                // 2. Corrupted override weights log a warning and fall back without crashing.
                receiver.useManifoldPosePredictor = true;
                receiver.manifoldPoseWeights = new TextAsset("corrupted-weights");
                LogAssert.Expect(LogType.Warning, new System.Text.RegularExpressions.Regex("Failed to load DCT-Manifold-siMLPe weights"));
                Assert.That(receiver.ConfigureManifoldPosePredictor(), Is.False);
                Assert.That(receiver.HasManifoldPosePredictor, Is.False);
                Assert.That(receiver.SampleBody(false), Is.Not.Null);

                // 3. Clearing override restores default bundled weights cleanly.
                receiver.manifoldPoseWeights = null;
                Assert.That(receiver.ConfigureManifoldPosePredictor(), Is.True);
                Assert.That(receiver.HasManifoldPosePredictor, Is.True);
                Assert.That(receiver.ManifoldForecastActive, Is.True);
            }
            finally
            {
                Object.DestroyImmediate(holder);
            }
        }
    }
}
