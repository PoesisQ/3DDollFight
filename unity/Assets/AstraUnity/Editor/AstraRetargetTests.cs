using System.Reflection;
using DollFight;
using NUnit.Framework;
using UnityEngine;

namespace AstraUnity.Editor
{
    [TestFixture("DollFight/Characters/TripoB9E9")]
    [TestFixture("TeamCharacter")]
    public sealed class AstraRetargetTests
    {
        readonly string prefabPath;
        public AstraRetargetTests(string prefabPath) { this.prefabPath = prefabPath; }

        const BindingFlags Private = BindingFlags.NonPublic | BindingFlags.Instance;
        GameObject root, station;
        AstraLivePlayer live;
        HumanoidReplay actor;
        SkeletonBody body;

        [SetUp]
        public void SetUp()
        {
            root = new GameObject("Retarget regression " + prefabPath);
            var model = Object.Instantiate(Resources.Load<GameObject>(prefabPath), root.transform);
            actor = root.AddComponent<HumanoidReplay>();
            actor.externallyDriven = true;
            actor.existingHumanoid = model.GetComponent<Animator>();
            actor.LoadLiveAsync(null).GetAwaiter().GetResult();
            station = new GameObject("Offline station");
            station.SetActive(false);
            live = station.AddComponent<AstraLivePlayer>();
            live.receiver = station.AddComponent<AstraSkeletonReceiver>();
            live.handReceiver = station.AddComponent<AstraHandReceiver>();
            typeof(AstraLivePlayer).GetField("actor", Private).SetValue(live, actor);
            typeof(AstraLivePlayer).GetField("initialHip", Private).SetValue(live, actor.Bones[0].position);
            body = new SkeletonBody { status = 2, id = 1, joints = new SkeletonJoint[19] };
            Vector3[] offsets = { new(0,650,0), new(0,480,0), new(-200,480,0), new(-500,480,0),
                new(-840,480,0), new(200,480,0), new(500,480,0), new(840,480,0), new(0,250,0),
                Vector3.zero, new(-130,-30,0), new(-130,-460,0), new(-130,-890,0),
                new(130,-30,0), new(130,-460,0), new(130,-890,0), new(-800,480,0), new(800,480,0), new(0,565,0) };
            for (int i = 0; i < offsets.Length; i++)
                body.joints[i] = new SkeletonJoint { type = i, status = 2, position = offsets[i] + Vector3.forward * 2000f,
                    orientation = new float[] { 1,0,0, 0,1,0, 0,0,1 } };
            typeof(AstraSkeletonReceiver).GetProperty("LatestFrame").SetValue(live.receiver,
                new SkeletonFrame { session = "retarget", bodies = new[] { body } });
            Assert.That(live.Calibrate(body), Is.True);
        }

        [TearDown]
        public void TearDown()
        {
            Object.DestroyImmediate(station);
            Object.DestroyImmediate(root);
        }

        void Pose(Quaternion facing, float now = 1f, float restingHz = float.PositiveInfinity, float deltaTime = 1f / 60f) =>
            typeof(AstraLivePlayer).GetMethod("PoseLiveSkeleton", Private).Invoke(live, new object[] { body, facing, restingHz, now, deltaTime });

        [Test]
        public void CollapsedOrReversedShouldersDoNotTurnTheChestBackwards()
        {
            Pose(Quaternion.identity);
            var torso = actor.UpperChest ?? actor.Bones[2];
            Quaternion straight = torso.rotation;
            var left = body.Joint(JointType.LeftShoulder);
            var right = body.Joint(JointType.RightShoulder);
            Vector3 l = left.position, r = right.position;
            Vector3 centre = .5f * (l + r);
            left.position = centre + 15 * Vector3.right;
            right.position = centre - 15 * Vector3.right;
            Pose(Quaternion.identity, 1.05f);
            Assert.That(Quaternion.Angle(torso.rotation, straight), Is.LessThan(3f));
            left.position = r; right.position = l;
            Pose(Quaternion.identity, 1.10f);
            Assert.That(Quaternion.Angle(torso.rotation, straight), Is.LessThan(3f));
        }

        [Test]
        public void ALongUnobservedReachReturnsToThePlayersObservedGuard()
        {
            var shoulder = body.Joint(JointType.LeftShoulder);
            var elbow = body.Joint(JointType.LeftElbow);
            var wrist = body.Joint(JointType.LeftWrist);
            elbow.position = shoulder.position + new Vector3(-65, -220, -100);
            wrist.position = shoulder.position + new Vector3(20, -80, -220);
            for (int i = 0; i < 40; i++) Pose(Quaternion.identity, i / 60f);
            var bones = actor.Bones;
            Vector3 Reach() => bones[7].position - bones[5].position;
            Vector3 guard = Reach();
            elbow.position = shoulder.position + new Vector3(-60, 0, -290);
            wrist.position = shoulder.position + new Vector3(-120, 0, -570);
            for (int i = 40; i < 70; i++) Pose(Quaternion.identity, i / 60f);
            Vector3 extended = Reach();
            Assert.That(Vector3.Distance(guard, extended), Is.GreaterThan(.12f));
            elbow.status = wrist.status = 0;
            for (int i = 70; i < 82; i++) Pose(Quaternion.identity, i / 60f);
            Assert.That(Vector3.Distance(Reach(), extended), Is.LessThan(.035f));
            for (int i = 82; i < 220; i++) Pose(Quaternion.identity, i / 60f);
            Assert.That(Vector3.Distance(Reach(), guard), Is.LessThan(.05f));
            Assert.That(elbow.status + wrist.status, Is.Zero);
        }

        void BindStanding()
        {
            var calibrate = typeof(AstraLivePlayer).GetMethod("Calibrate", Private, null,
                new[] { typeof(SkeletonBody), typeof(bool) }, null);
            Assert.That(calibrate.Invoke(live, new object[] { body, false }), Is.True);
        }

        [TestCase(true, 0)]
        [TestCase(false, 0)]
        [TestCase(true, 1)]
        [TestCase(false, 1)]
        public void CameraFacingReachWithOccludedElbowFollowsWristOutAndBack(bool left, int confidence)
        {
            int u = left ? 5 : 8;
            var shoulder = body.Joint(left ? JointType.LeftShoulder : JointType.RightShoulder);
            var elbow = body.Joint(left ? JointType.LeftElbow : JointType.RightElbow);
            var wrist = body.Joint(left ? JointType.LeftWrist : JointType.RightWrist);
            var bones = actor.Bones;
            float length = Vector3.Distance(bones[u].position, bones[u+1].position) +
                Vector3.Distance(bones[u+1].position, bones[u+2].position);
            var facing = Quaternion.Euler(0, left ? 80f : -75f, 0);
            elbow.position = shoulder.position + 300f * Vector3.down;
            wrist.position = shoulder.position + 600f * Vector3.down;
            Pose(facing);
            elbow.status = confidence;
            var lastBodyTime = typeof(AstraLivePlayer).GetField("lastBodyAt", Private);
            const float dt = 1f / 30;
            var previous = Quaternion.identity;
            for (int i = 0; i < 32; i++)
            {
                float now = 2f + i * dt;
                float reach = i < 25 ? 595f : 595f - (i - 24) * 26f;
                var raw = new Vector3(i % 2 == 0 ? -2f : 2f, 0, -reach);
                wrist.position = shoulder.position + raw;
                lastBodyTime.SetValue(live, now);
                Pose(facing, now, deltaTime: dt);
                var expected = facing * new Vector3(raw.x, raw.y, -raw.z) * (length / 600f);
                var actual = bones[u+2].position - bones[u].position;
                Assert.That(Vector3.Distance(actual, expected), Is.LessThan(.003f), $"wrist frame {i}");
                if (i > 0 && i < 25)
                    Assert.That(Quaternion.Angle(previous, bones[u].rotation), Is.LessThan(26f), $"roll frame {i}");
                previous = bones[u].rotation;
            }
            // A real side bend replaces the estimate as soon as the elbow is tracked again.
            elbow.status = 2;
            var outward = left ? Vector3.left : Vector3.right;
            elbow.position = shoulder.position + 300f * outward;
            wrist.position = elbow.position + 300f * Vector3.down;
            for (int i = 0; i < 12; i++) Pose(facing, 3.1f + i * dt, deltaTime: dt);
            Assert.That(Vector3.Angle(bones[u+1].position - bones[u].position, facing * outward),
                Is.LessThan(.3f));
            Assert.That(Vector3.Angle(bones[u+2].position - bones[u+1].position, Vector3.down),
                Is.LessThan(.3f));
        }

        void SetOrientation(JointType kind, Quaternion orientation)
        {
            var sensor = Matrix4x4.Rotate(orientation);
            var m = body.Joint(kind).orientation;
            for (int row = 0; row < 3; row++)
                for (int col = 0; col < 3; col++) m[row * 3 + col] = sensor[row, col];
        }

        [TestCase(true, true, false, true)]
        [TestCase(false, true, false, true)]
        [TestCase(true, false, false, false)]
        [TestCase(false, true, true, false)]
        public void HiddenElbowCanUseTheSamePlayersFreshPalmDepth(bool left, bool sameBody, bool held, bool expected)
        {
            int u = left ? 5 : 8;
            var bones = actor.Bones;
            var shoulder = body.Joint(left ? JointType.LeftShoulder : JointType.RightShoulder);
            var elbow = body.Joint(left ? JointType.LeftElbow : JointType.RightElbow);
            var wrist = body.Joint(left ? JointType.LeftWrist : JointType.RightWrist);
            elbow.position = shoulder.position + Vector3.down * 300f;
            wrist.position = shoulder.position + Vector3.down * 600f;
            Pose(Quaternion.identity);
            var hand = OpticalWrist(left);
            wrist.status = 1;
            Vector3 target = shoulder.position + Vector3.back * 600f;
            SeedWristPrediction(wrist, target);
            hand.wrist = new[] { target.x, target.y, target.z };
            hand.wristDepthMeasured = true;
            hand.wristBodyId = sameBody ? body.id : body.id + 1;
            hand.wristBodySession = live.receiver.LatestFrame.session;
            hand.held = held;
            Pose(Quaternion.identity, 2f);
            Vector3 reach = bones[u+2].position - bones[u].position;
            Assert.That(Vector3.Dot(reach.normalized, Vector3.forward) > .98f, Is.EqualTo(expected));
        }

        [Test]
        public void HiddenElbowDoesNotUseAStaleBodyOrAnUnmeasuredWrist()
        {
            var bones = actor.Bones;
            var shoulder = body.Joint(JointType.LeftShoulder);
            var elbow = body.Joint(JointType.LeftElbow);
            var wrist = body.Joint(JointType.LeftWrist);
            elbow.position = shoulder.position + Vector3.down * 300f;
            wrist.position = shoulder.position + Vector3.down * 600f;
            Pose(Quaternion.identity);
            elbow.status = 0;
            wrist.position = shoulder.position + Vector3.back * 600f;
            typeof(AstraLivePlayer).GetField("lastBodyAt", Private).SetValue(live, 1f);
            Pose(Quaternion.identity, 2f);
            Assert.That(Vector3.Angle(bones[7].position - bones[5].position, Vector3.down), Is.LessThan(.3f));
            wrist.status = 1;
            typeof(AstraLivePlayer).GetField("lastBodyAt", Private).SetValue(live, 2f);
            Pose(Quaternion.identity, 2f);
            Assert.That(Vector3.Angle(bones[7].position - bones[5].position, Vector3.down), Is.LessThan(.3f));
        }

        [TestCase(true, 1, 1, 0f, false, true)]
        [TestCase(false, 1, 1, 0f, false, true)]
        [TestCase(true, 0, 1, 0f, false, false)]
        [TestCase(true, 1, 2, 0f, false, false)]
        [TestCase(false, 1, 1, .3f, false, false)]
        [TestCase(true, 1, 1, 0f, true, true)]
        [TestCase(false, 1, 1, 0f, true, true)]
        public void RecoveredArmUsesVisibleWristFromSameFreshExposure(bool left, int wristStatus,
            int exposureId, float age, bool completeArm, bool followsWrist)
        {
            int u = left ? 5 : 8;
            JointType start = left ? JointType.LeftShoulder : JointType.RightShoulder;
            JointType middle = left ? JointType.LeftElbow : JointType.RightElbow;
            JointType end = left ? JointType.LeftWrist : JointType.RightWrist;
            var shoulder = body.Joint(start);
            var elbow = body.Joint(middle);
            var wrist = body.Joint(end);
            elbow.position = shoulder.position + Vector3.down * 300f;
            wrist.position = shoulder.position + Vector3.down * 600f;
            var facing = Quaternion.Euler(0f, 85f, 0f);
            Pose(facing);
            body.rgbRecovered = true;
            elbow.status = wrist.status = 1;
            // The display estimator still holds a dangling elbow. The RGB camera
            // sees the shoulder and wrist in a fresh, translated body frame.
            Vector3 origin = shoulder.position + Vector3.forward * 450f;
            Vector3 offset = new Vector3(left ? 280f : -280f, 90f, -400f);
            Vector3 elbowOffset = new Vector3(left ? -80f : 80f, -75f, -235f);
            if (completeArm)
            {
                elbow.position = shoulder.position + elbowOffset;
                wrist.position = shoulder.position + offset;
            }
            var exposure = new SkeletonBody { id = exposureId, status = 2, rgbRecovered = true,
                joints = new[] {
                    new SkeletonJoint { type = (int)start, status = 1, position = origin },
                    new SkeletonJoint { type = (int)middle, status = completeArm ? 1 : 0, position = origin + elbowOffset },
                    new SkeletonJoint { type = (int)end, status = wristStatus, position = origin + offset }
                } };
            live.receiver.LatestFrame.bodies = new[] { exposure };
            long ticks = System.Diagnostics.Stopwatch.GetTimestamp();
            typeof(AstraSkeletonReceiver).GetField("lastAcceptedTicks", Private).SetValue(live.receiver, ticks);
            typeof(AstraSkeletonReceiver).GetField("lastPoseTicks", Private).SetValue(live.receiver,
                ticks - (long)(age * System.Diagnostics.Stopwatch.Frequency));
            typeof(AstraLivePlayer).GetField("lastBodyAt", Private).SetValue(live, 2f);
            Pose(facing, 2f);
            var bones = actor.Bones;
            float fullLength = Vector3.Distance(bones[u].position, bones[u + 1].position) +
                Vector3.Distance(bones[u + 1].position, bones[u + 2].position);
            Vector3 expected = followsWrist ? facing * new Vector3(offset.x, offset.y, -offset.z) / 600f : Vector3.down;
            var actual = bones[u + 2].position - bones[u].position;
            Assert.That(Vector3.Distance(actual, expected * fullLength), Is.LessThan(.004f));
        }

        static void Rotation(Quaternion expected, Quaternion actual) =>
            Assert.That(Quaternion.Angle(expected, actual), Is.LessThan(.15f));

        void TurnPair(JointType a, JointType b, float degrees)
        {
            var l = body.Joint(a); var r = body.Joint(b);
            Vector3 center = (l.position + r.position) * .5f;
            Quaternion turn = Quaternion.AngleAxis(-degrees, Vector3.up);
            l.position = center + turn * (l.position - center);
            r.position = center + turn * (r.position - center);
        }

        [Test]
        public void HipsSpineHeadAndNeckHelperShareTwistInTheirHierarchy()
        {
            var chain = new[] { actor.Bones[0], actor.Bones[1], actor.Bones[2], actor.UpperChest,
                actor.Bones[3], actor.NeckTwist, actor.Bones[4] };
            Quaternion[] bind = System.Array.ConvertAll(chain, bone => bone.rotation);
            TurnPair(JointType.LeftHip, JointType.RightHip, 20f);
            TurnPair(JointType.LeftShoulder, JointType.RightShoulder, 60f);
            SetOrientation(JointType.Head, Quaternion.Euler(0f, -80f, 0f));
            Pose(Quaternion.identity);
            float[] angles = { 20f, 30f, 44f, 60f, 61.75f, 65.25f, 67f };
            for (int i = 0; i < chain.Length; i++)
                Rotation(Quaternion.Euler(0f, angles[i], 0f) * bind[i], chain[i].rotation);
            Quaternion newFacing = Quaternion.Euler(0f, 100f, 0f);
            Pose(newFacing, restingHz: 2f);
            for (int i = 0; i < chain.Length; i++)
                Rotation(newFacing * Quaternion.Euler(0f, angles[i], 0f) * bind[i], chain[i].rotation);
        }

        [TestCase(true)]
        [TestCase(false)]
        public void MissingWristUsesHumanReachAndCurrentArenaFacing(bool left)
        {
            int upper = left ? 5 : 8;
            var bones = actor.Bones;
            float length = Vector3.Distance(bones[upper].position, bones[upper+1].position) +
                           Vector3.Distance(bones[upper+1].position, bones[upper+2].position);
            var shoulder = body.Joint(left ? JointType.LeftShoulder : JointType.RightShoulder);
            var sample = OpticalWrist(left);
            Quaternion facing = Quaternion.Euler(0f, 90f, 0f);
            foreach (float depth in new[] { 480f, 720f })
            {
                var raw = new Vector3(left ? -90f : 90f, -65f, -depth);
                Vector3 target = shoulder.position + raw;
                sample.wrist = new[] { target.x, target.y, target.z };
                Pose(facing, 2f);
                Pose(facing, 2.25f);
                Vector3 offset = new Vector3(raw.x, raw.y, -raw.z);
                Vector3 wanted = facing * Vector3.ClampMagnitude(offset * (length / 600f), length);
                Vector3 actual = bones[upper+2].position - bones[upper].position;
                Assert.That(Vector3.Distance(actual, wanted), Is.LessThan(.002f));
            }
        }

        [Test]
        public void StandingBindUsesRestGeometryAndLaterAcquiresOccludedLegs()
        {
            var bones = actor.Bones;
            Quaternion restChest = bones[2].rotation;
            bones[2].localRotation *= Quaternion.Euler(14f, 37f, -8f);
            var hip = body.Joint(JointType.LeftHip); var knee = body.Joint(JointType.LeftKnee);
            var foot = body.Joint(JointType.LeftFoot);
            knee.status = foot.status = 0;
            var shoulder = body.Joint(JointType.LeftShoulder);
            var elbow = body.Joint(JointType.LeftElbow);
            elbow.position = shoulder.position + Vector3.down * 300f;
            body.Joint(JointType.LeftWrist).position = elbow.position + Vector3.back * 300f;
            BindStanding();
            Pose(Quaternion.identity);
            Rotation(restChest, bones[2].rotation);
            Assert.That(Vector3.Angle(bones[6].position - bones[5].position, Vector3.down), Is.LessThan(.2f));
            Assert.That(Vector3.Angle(bones[7].position - bones[6].position, Vector3.forward), Is.LessThan(.2f));
            knee.status = foot.status = 2;
            knee.position = hip.position + Vector3.down * 430f;
            foot.position = knee.position + Quaternion.Euler(155f,0,0) * Vector3.down * 430f;
            // Astra depth increases away from the camera. A shin folded back
            // on the model has a positive Z component on the wire.
            foot.position.z = knee.position.z + Mathf.Abs(foot.position.z - knee.position.z);
            Pose(Quaternion.identity);
            Assert.That(Vector3.Angle(bones[12].position-bones[11].position, bones[13].position-bones[12].position),
                Is.EqualTo(145f).Within(.2f));
            foot.position = knee.position + new Vector3(0f,-400f,-120f);
            Pose(Quaternion.identity);
            Assert.That(Vector3.Angle(bones[12].position-bones[11].position, bones[13].position-bones[12].position), Is.LessThan(.2f));
        }

        [TestCase(true, 0, true, false, 30f, true)]
        [TestCase(true, 1, true, false, 30f, true)]
        [TestCase(false, 1, true, false, 30f, true)]
        [TestCase(true, 2, true, false, 30f, false)]
        [TestCase(false, 1, false, false, 30f, false)]
        [TestCase(true, 1, true, true, 30f, false)]
        [TestCase(true, 0, true, false, 230f, false)]
        public void SurfaceDepthIsScopedToTheInferredWristAndItsOwner(bool left, int status,
            bool correctCamera, bool otherPerson, float residualMm, bool expectedSurface)
        {
            int upper = left ? 5 : 8;
            var shoulder = body.Joint(left ? JointType.LeftShoulder : JointType.RightShoulder);
            var elbow = body.Joint(left ? JointType.LeftElbow : JointType.RightElbow);
            var wrist = body.Joint(left ? JointType.LeftWrist : JointType.RightWrist);
            var hand = OpticalWrist(left);
            elbow.status = 2;
            wrist.status = status;
            var target = elbow.position + Vector3.back * 350f;
            SeedWristPrediction(wrist, target + Vector3.up * residualMm);
            hand.wrist = new[] { target.x, target.y, target.z };
            hand.wristDepthMeasured = true;
            hand.wristBodyId = otherPerson ? body.id + 1 : body.id;
            hand.wristBodySession = correctCamera ? live.receiver.LatestFrame.session : "other-camera";
            Pose(Quaternion.identity, 2f);
            Vector3 forearm = actor.Bones[upper + 2].position - actor.Bones[upper + 1].position;
            Assert.That(Vector3.Dot(forearm.normalized, Vector3.forward) > .8f, Is.EqualTo(expectedSurface));

            var samples = (HandEntry[])typeof(AstraLivePlayer).GetField("measuredHands", Private).GetValue(live);
            var times = (float[])typeof(AstraLivePlayer).GetField("wristAt", Private).GetValue(live);
            int side = left ? 0 : 1;
            samples[side] = hand;
            times[side] = 2f;
            typeof(AstraLivePlayer).GetMethod("MapPose", Private).Invoke(live,
                new object[] { body, live.receiver.ToWorldPosition(shoulder.position), 2f });
            Assert.That(live.SensorPose.wristFromHand[side], Is.EqualTo(expectedSurface));
        }

        void SeedWristPrediction(SkeletonJoint wrist, Vector3 position)
        {
            var estimator = (AstraPoseEstimator)typeof(AstraSkeletonReceiver).GetField("poseEstimator", Private).GetValue(live.receiver);
            var savedPosition = wrist.position;
            int savedStatus = wrist.status;
            wrist.status = 2;
            wrist.position = position;
            estimator.Observe(body, 1.0);
            wrist.position = savedPosition;
            wrist.status = savedStatus;
            typeof(AstraSkeletonReceiver).GetField("lastAcceptedTicks", Private)
                .SetValue(live.receiver, System.Diagnostics.Stopwatch.GetTimestamp());
        }

        [TestCase(.6f, .50f, .95f)]
        [TestCase(30f, 0f, .20f)]
        public void RotationFilterRaisesCutoffDuringFastTurns(float turn, float minResidual, float maxResidual)
        {
            var rest = actor.Bones[0].rotation;
            TurnPair(JointType.LeftHip, JointType.RightHip, turn);
            Pose(Quaternion.identity, restingHz: 2f);
            var target = Quaternion.AngleAxis(turn, Vector3.up) * rest;
            float residual = Quaternion.Angle(target, actor.Bones[0].rotation) / turn;
            Assert.That(residual, Is.InRange(minResidual, maxResidual));
        }

        [TestCase(true, false)]
        [TestCase(false, true)]
        public void PalmAndWristUseTheSameCameraAxesAfterStationYaw(bool mirrored, bool flipDepth)
        {
            live.receiver.mirrorX = mirrored;
            live.flipArmDepth = flipDepth;
            station.transform.rotation = Quaternion.Euler(7f, 34f, -3f);
            Assert.That(live.Calibrate(body), Is.True);
            Quaternion facing = Quaternion.Euler(0f, 75f, 0f);
            Pose(facing);
            var hand = new HandEntry { basis = new float[] { 1,0,0, 0,0,-1, 0,1,0 } };
            object[] args = { hand, Vector3.zero, Vector3.zero, Vector3.zero };
            typeof(AstraLivePlayer).GetMethod("HandBasis", Private).Invoke(live, args);
            var physical = live.receiver.ToWorldPosition(Vector3.forward * 1000f) - live.receiver.ToWorldPosition(Vector3.zero);
            var mapped = (Vector3)typeof(AstraLivePlayer).GetMethod("MapSensorOffset", Private).Invoke(live, new object[] { physical });
            Assert.That(Vector3.Angle((Vector3)args[2], facing * mapped), Is.LessThan(.1f));
            Assert.That(Vector3.Dot(Vector3.Cross((Vector3)args[1], (Vector3)args[2]), (Vector3)args[3]), Is.GreaterThan(.999f));
        }

        [TestCase("Left", 1)]
        [TestCase("Right", -1)]
        public void OpenPalmUsesAnatomicalNormalAndKnuckleCentre(string side, int sensorDepthSign)
        {
            var hand = new HandEntry { side = side, confidence = 1, curls = new float[15], joints = new float[63],
                basis = new float[] { 1,0,0, 0,1,0, 0,0,1 } };
            for (int mcp = 5; mcp <= 17; mcp += 4) hand.joints[mcp * 3 + 1] = 1;
            Assert.That(hand.TryOpenPalm(.08f, out var offset, out var normal), Is.True);
            Assert.That(normal, Is.EqualTo(sensorDepthSign * Vector3.forward));
            Assert.That(offset, Is.EqualTo(.04f * Vector3.up));
            hand.held = true;
            Assert.That(hand.TryOpenPalm(.08f, out _, out _), Is.False);
            hand.held = false;
            for (int i = 3; i < 9; i++) hand.curls[i] = .8f;
            Assert.That(hand.TryOpenPalm(.08f, out _, out _), Is.False);
        }

        [Test]
        public void CrouchScalesOnlyVerticalTravelBeforePlantingShoes()
        {
            typeof(AstraLivePlayer).GetField("game", Private).SetValue(live, station.AddComponent<DollFightDemo>());
            var trackedHip = typeof(AstraLivePlayer).GetField("liveHip", Private);
            Vector3 start = (Vector3)trackedHip.GetValue(live);
            var bones = actor.Bones;
            float modelLeg = 0f;
            foreach (int i in new[] { 11, 15 }) modelLeg += .5f * (Vector3.Distance(bones[i].position, bones[i+1].position) +
                Vector3.Distance(bones[i+1].position, bones[i+2].position));
            foreach (var j in body.joints) j.position += new Vector3(120f,-200f,0f);
            typeof(AstraLivePlayer).GetMethod("ApplyBodyPose", Private).Invoke(live, new object[] { body, 2f });
            Vector3 moved = (Vector3)trackedHip.GetValue(live) - start;
            Assert.That(moved.x, Is.EqualTo(.12f).Within(.001f));
            Assert.That(moved.y, Is.EqualTo(-.20f * modelLeg / .86f).Within(.001f));
        }

        [Test]
        public void MissingOptionalBindingsRedistributeTorsoTwist()
        {
            var extras = (Transform[])typeof(HumanoidReplay).GetField("extraBones", Private).GetValue(actor);
            System.Array.Clear(extras, 0, extras.Length);
            Assert.That(live.Calibrate(body), Is.True);
            Quaternion bind = actor.Bones[2].rotation;
            TurnPair(JointType.LeftShoulder, JointType.RightShoulder, 50f);
            Pose(Quaternion.identity);
            Rotation(Quaternion.Euler(0f, 50f, 0f) * bind, actor.Bones[2].rotation);
        }

        [TestCase(true, 0)]
        [TestCase(false, 1)]
        public void ChestFollowsTheMeasuredHalfWhenTheFarShoulderIsLost(bool loseLeft, int status)
        {
            var chest = actor.UpperChest ?? actor.Bones[2];
            Quaternion bind = chest.rotation;
            var hidden = body.Joint(loseLeft ? JointType.LeftShoulder : JointType.RightShoulder);
            Vector3 held = hidden.position;
            TurnPair(JointType.LeftShoulder, JointType.RightShoulder, 42f);
            hidden.position = held;
            hidden.status = status;
            Pose(Quaternion.identity);
            Rotation(Quaternion.AngleAxis(42f, Vector3.up) * bind, chest.rotation);
        }

        [TestCase(true, 0f)]
        [TestCase(false, 180f)]
        public void UnilateralPunchCarriesChestAndPelvisThenReturns(bool left, float stationYaw)
        {
            int side = left ? 0 : 1;
            float sign = left ? 1f : -1f;
            Quaternion facing = Quaternion.Euler(0f, stationYaw, 0f);
            Transform chest = actor.UpperChest != null ? actor.UpperChest : actor.Bones[2];
            Quaternion chestRest = chest.rotation, hipRest = actor.Bones[0].rotation;
            float Yaw(Quaternion delta) => Vector3.SignedAngle(Vector3.forward,
                Vector3.ProjectOnPlane(Quaternion.Inverse(facing) * delta * Vector3.forward, Vector3.up), Vector3.up);
            var input = live.SensorPose;
            input.armLength = .6f;
            int slot = left ? 5 : 8;
            input.joints[7] = input.joints[5] + new Vector3(0, -.08f, .12f);
            input.joints[10] = input.joints[8] + new Vector3(0, -.08f, .12f);
            live.Gestures.ObserveHand(side, .9f, 1f);
            float chestPeak = 0f, hipPeak = 0f;
            for (int i = 0; i < 36; i++)
            {
                float now = 1f + i / 30f;
                float progress = Mathf.Clamp01(Mathf.Min((i - 2) / 5f, (14 - i) / 4f));
                float reach = Mathf.Lerp(.12f, .54f, progress);
                input.joints[slot + 2] = input.joints[slot] + new Vector3(0f, -.08f, reach);
                var s = body.Joint(left ? JointType.LeftShoulder : JointType.RightShoulder).position;
                Vector3 span = new Vector3(0, -80f, -1000f * reach);
                body.Joint(left ? JointType.LeftWrist : JointType.RightWrist).position = s + span;
                body.Joint(left ? JointType.LeftElbow : JointType.RightElbow).position = s + .5f * span +
                    (left ? Vector3.left : Vector3.right) * Mathf.Sqrt(300f * 300f - .25f * span.sqrMagnitude);
                live.Gestures.Sample(input, now);
                Pose(facing, now, deltaTime: 1f / 30f);
                chestPeak = Mathf.Max(chestPeak, sign * Yaw(chest.rotation * Quaternion.Inverse(chestRest)));
                hipPeak = Mathf.Max(hipPeak, sign * Yaw(actor.Bones[0].rotation * Quaternion.Inverse(hipRest)));
            }
            Assert.That(chestPeak, Is.InRange(10f, 20.2f));
            Assert.That(hipPeak, Is.InRange(2f, 7.4f));
            Assert.That(Mathf.Abs(Yaw(chest.rotation * Quaternion.Inverse(chestRest))), Is.LessThan(.5f));
            Assert.That(Mathf.Abs(Yaw(actor.Bones[0].rotation * Quaternion.Inverse(hipRest))), Is.LessThan(.5f));
        }

        [Test]
        public void ExistingMeasuredPunchRotationIsNotAppliedTwice()
        {
            Transform chest = actor.UpperChest != null ? actor.UpperChest : actor.Bones[2];
            Quaternion chestRest = chest.rotation, hipsRest = actor.Bones[0].rotation;
            var p = live.SensorPose;
            p.joints[7] = p.joints[5] + Vector3.forward * .10f;
            p.joints[10] = p.joints[8] + Vector3.forward * .10f;
            live.Gestures.ObserveHand(0, 1f, 1f);
            live.Gestures.Sample(p, 1f);
            Pose(Quaternion.identity, 1f);
            TurnPair(JointType.LeftHip, JointType.RightHip, 12f);
            TurnPair(JointType.LeftShoulder, JointType.RightShoulder, 36f);
            p.joints[7] = p.joints[5] + Vector3.forward * .52f;
            live.Gestures.Sample(p, 1.10f);
            Assert.That(live.Gestures.PunchDrive(1.10f, p.armLength), Is.GreaterThan(.9f));
            Pose(Quaternion.identity, 1.10f);
            Rotation(Quaternion.AngleAxis(36f, Vector3.up) * chestRest, chest.rotation);
            Rotation(Quaternion.AngleAxis(12f, Vector3.up) * hipsRest, actor.Bones[0].rotation);
        }

        [Test]
        public void StraightArmCrossesTheOppositeBindDirectionWithoutRollingOver()
        {
            Vector3 shoulder = body.Joint(JointType.LeftShoulder).position;
            Quaternion previous = actor.Bones[5].rotation;
            for (int angle = 0; angle <= 200; angle += 2)
            {
                Vector3 heading = Quaternion.Euler(0f, angle, 0f) * Vector3.left;
                Vector3 sensor = new Vector3(heading.x, heading.y, -heading.z);
                body.Joint(JointType.LeftElbow).position = shoulder + 300f * sensor;
                body.Joint(JointType.LeftWrist).position = shoulder + 600f * sensor;
                Pose(Quaternion.identity);
                Assert.That(Quaternion.Angle(previous, actor.Bones[5].rotation), Is.LessThan(4f));
                Assert.That(Vector3.Angle(actor.Bones[6].position - actor.Bones[5].position, heading), Is.LessThan(.2f));
                previous = actor.Bones[5].rotation;
            }
        }

        [TestCase(JointType.Head, 4)]
        [TestCase(JointType.LeftShoulder, 5)]
        [TestCase(JointType.RightShoulder, 8)]
        public void StandingRebindIgnoresSdkTwistFromLoweredArms(JointType kind, int bone)
        {
            var left = body.Joint(JointType.LeftShoulder).position;
            var right = body.Joint(JointType.RightShoulder).position;
            body.Joint(JointType.LeftElbow).position = left + Vector3.down * 300f;
            body.Joint(JointType.LeftWrist).position = left + Vector3.down * 600f;
            body.Joint(JointType.RightElbow).position = right + Vector3.down * 300f;
            body.Joint(JointType.RightWrist).position = right + Vector3.down * 600f;
            Quaternion atBind = Quaternion.Euler(24f, -37f, 55f);
            SetOrientation(kind, atBind);
            BindStanding();
            Pose(Quaternion.identity);
            Quaternion geometric = actor.Bones[bone].rotation;
            SetOrientation(kind, Quaternion.AngleAxis(75f, Vector3.up) * atBind);
            Pose(Quaternion.identity);
            Rotation(geometric, actor.Bones[bone].rotation);
        }

        [TestCase(true)]
        [TestCase(false)]
        public void SubsequentTPoseReenablesShoulderTwist(bool left)
        {
            BindStanding();
            var shoulder = left ? JointType.LeftShoulder : JointType.RightShoulder;
            var upper = actor.Bones[left ? 5 : 8];
            Quaternion atBind = Quaternion.Euler(24f, -37f, 55f);
            SetOrientation(shoulder, atBind);
            Assert.That(live.Calibrate(body), Is.True);
            Pose(Quaternion.identity);
            Quaternion rest = upper.rotation;
            SetOrientation(shoulder, Quaternion.AngleAxis(60f, left ? Vector3.left : Vector3.right) * atBind);
            Pose(Quaternion.identity);
            Assert.That(Quaternion.Angle(rest, upper.rotation), Is.EqualTo(12f).Within(.15f));
        }

        [TestCase(false, .45f)]
        [TestCase(true, .56f)]
        public void OccludedArmUsesCalibratedFallbackForOpticalReach(bool bothMissing, float expectedLength)
        {
            var right = body.Joint(JointType.RightShoulder).position;
            body.Joint(JointType.RightElbow).position = right + 225f * Vector3.right;
            body.Joint(JointType.RightWrist).position = right + 450f * Vector3.right;
            body.Joint(JointType.LeftWrist).status = 0;
            if (bothMissing)
            {
                body.Joint(JointType.RightWrist).status = 0;
                live.SensorPose.joints[7] = Vector3.zero; // First bind. The other case retains the old wrist.
            }
            BindStanding();
            Assert.That(live.SensorPose.armLength, Is.EqualTo(expectedLength).Within(.001f));
            AssertOpticalReach(expectedLength);
        }

        [TestCase(.16f, .28f)]
        [TestCase(1.40f, 1.05f)]
        [TestCase(.08f, .60f)]
        public void NoisyVisibleArmLengthIsClampedForOpticalReach(float measured, float expectedLength)
        {
            var left = body.Joint(JointType.LeftShoulder).position;
            body.Joint(JointType.LeftElbow).position = left + Vector3.left * (500f * measured);
            body.Joint(JointType.LeftWrist).position = left + Vector3.left * (1000f * measured);
            BindStanding();
            AssertOpticalReach(expectedLength);
        }

        void AssertOpticalReach(float humanLength)
        {
            var bones = actor.Bones;
            float avatarLength = Vector3.Distance(bones[5].position, bones[6].position) +
                                 Vector3.Distance(bones[6].position, bones[7].position);
            Vector3 target = body.Joint(JointType.LeftShoulder).position + Vector3.left * (800f * humanLength);
            OpticalWrist(true).wrist = new[] { target.x, target.y, target.z };
            Pose(Quaternion.identity, 2f);
            Pose(Quaternion.identity, 2.25f);
            Vector3 actual = bones[7].position - bones[5].position;
            Assert.That(Vector3.Distance(actual, Vector3.left * (.8f * avatarLength)), Is.LessThan(.002f));
        }

        HandEntry OpticalWrist(bool left)
        {
            body.Joint(left ? JointType.LeftElbow : JointType.RightElbow).status = 0;
            body.Joint(left ? JointType.LeftWrist : JointType.RightWrist).status = 0;
            var hand = new HandEntry { side = left ? "Left" : "Right" };
            typeof(AstraHandReceiver).GetProperty("LatestFrame").SetValue(live.handReceiver, new HandFrame { hands = new[] { hand } });
            typeof(AstraHandReceiver).GetField("lastAcceptedTicks", Private).SetValue(live.handReceiver, System.Diagnostics.Stopwatch.GetTimestamp());
            typeof(AstraLivePlayer).GetField("lastBodyAt", Private).SetValue(live, 2f);
            return hand;
        }

        [TestCase(true, 30)]
        [TestCase(false, 60)]
        public void ReacquiredOppositeElbowPlaneBendsContinuously(bool left, int fps)
        {
            int u = left ? 5 : 8;
            var wrist = body.Joint(left ? JointType.LeftWrist : JointType.RightWrist);
            var elbow = body.Joint(left ? JointType.LeftElbow : JointType.RightElbow).position;
            var axis = left ? Vector3.left : Vector3.right;
            var normal = left ? Vector3.down : Vector3.up;
            body.Joint(left ? JointType.LeftShoulder : JointType.RightShoulder).orientation = null;
            wrist.status = 0;
            Pose(Quaternion.identity);
            wrist.status = 2;
            Quaternion previous = actor.Bones[u].rotation;
            Vector3 wanted = axis;
            float dt = 1f / fps;
            for (int frame = 1; frame <= fps; frame++)
            {
                float bend = Mathf.Min(120f * frame * dt, 36f);
                wanted = Quaternion.AngleAxis(bend, normal) * axis;
                wrist.position = elbow + 300f * new Vector3(wanted.x, wanted.y, -wanted.z);
                Pose(Quaternion.identity, 1f + frame * dt, deltaTime: dt);
                var upper = actor.Bones[u+1].position - actor.Bones[u].position;
                var lower = actor.Bones[u+2].position - actor.Bones[u+1].position;
                Assert.That(Vector3.Angle(upper, lower), Is.EqualTo(bend).Within(.25f), $"bend at frame {frame}");
                Assert.That(Quaternion.Angle(previous, actor.Bones[u].rotation), Is.LessThanOrEqualTo(720f * dt + .15f), $"roll at frame {frame}");
                previous = actor.Bones[u].rotation;
            }
            Assert.That(Vector3.Angle(actor.Bones[u+2].position - actor.Bones[u+1].position, wanted), Is.LessThan(.25f));
        }

        [TestCase(30)]
        [TestCase(60)]
        public void ReturningWristRejoinsElbowFlexWithoutAnInstantFold(int fps)
        {
            var joints = actor.Bones;
            var shoulder = body.Joint(JointType.LeftShoulder);
            var elbow = body.Joint(JointType.LeftElbow);
            var wrist = body.Joint(JointType.LeftWrist);
            shoulder.orientation = null;
            elbow.position = shoulder.position + Vector3.down * 300f;
            wrist.position = elbow.position + Vector3.down * 290f;
            float dt = 1f / fps;
            Pose(Quaternion.identity, 1f, deltaTime: dt);
            wrist.status = 0;
            Pose(Quaternion.identity, 1f + dt, deltaTime: dt);
            wrist.status = 2;
            Vector3 folded = Quaternion.AngleAxis(130f, Vector3.right) * Vector3.down;
            wrist.position = elbow.position + 290f * new Vector3(folded.x, folded.y, -folded.z);
            float before = 0f;
            for (int i = 0; i < fps / 2; i++)
            {
                Pose(Quaternion.identity, 1f + (2 + i) * dt, deltaTime: dt);
                float angle = Vector3.Angle(joints[6].position - joints[5].position, joints[7].position - joints[6].position);
                Assert.That(Mathf.Abs(angle - before), Is.LessThanOrEqualTo(720f * dt + .25f));
                before = angle;
            }
            Assert.That(before, Is.EqualTo(130f).Within(.3f));
        }

        [Test]
        public void StandingBindKeepsNeutralHeadAndClampsNoisyNeckTilt()
        {
            Quaternion neutralHead = actor.Bones[4].rotation;
            BindStanding();
            Pose(Quaternion.identity);
            Rotation(neutralHead, actor.Bones[4].rotation);

            // A severe noisy depth spike on Neck->Head (~80 deg backward) stays clamped to anatomical range.
            var neck = body.Joint(JointType.Neck).position;
            body.Joint(JointType.Head).position = neck + Quaternion.Euler(80f, 0f, 0f) * Vector3.up * 85f;
            Pose(Quaternion.identity);
            float headTilt = Quaternion.Angle(neutralHead, actor.Bones[4].rotation);
            Assert.That(headTilt, Is.EqualTo(45f).Within(.5f));
        }

        void SetVisualOrientation(float chestYaw, float pelvisYaw, float headYaw, bool backFacing, float confidence = .92f)
        {
            var frame = new HandFrame
            {
                version = 4,
                session = "visual-pose",
                sequence = 1,
                timestampMs = 1000,
                hands = System.Array.Empty<HandEntry>(),
                hasBodyOrientation = true,
                backFacing = backFacing,
                bodyConfidence = confidence,
                chestYaw = chestYaw,
                pelvisYaw = pelvisYaw,
                headYaw = headYaw
            };
            typeof(AstraHandReceiver).GetProperty("LatestFrame").SetValue(live.handReceiver, frame);
            typeof(AstraHandReceiver).GetField("lastAcceptedTicks", Private).SetValue(
                live.handReceiver, System.Diagnostics.Stopwatch.GetTimestamp());
        }

        [Test]
        public void Full360SpinRotatesAvatarContinuouslyAndUnswapsBackFacingAstraLimbs()
        {
            Quaternion bindPelvis = actor.Bones[0].rotation;
            Quaternion bindChest = (actor.UpperChest ?? actor.Bones[2]).rotation;
            Quaternion bindHead = actor.Bones[4].rotation;

            float[] checkpoints = { 0f, 45f, 90f, 135f, 180f, -135f, -90f, -45f, 0f };
            for (int step = 0; step < checkpoints.Length; step++)
            {
                float yaw = checkpoints[step];
                bool back = Mathf.Abs(yaw) > 95f;
                float headYaw = Mathf.Repeat(yaw + 20f + 180f, 360f) - 180f;
                SetVisualOrientation(yaw, yaw, headYaw, back);

                // Simulate Orbbec Astra's front-assumed skeleton: LeftShoulder stays at -200,
                // RightShoulder stays at +200 even when the player's back faces the camera!
                // When back-facing (180 deg), the player's physical LEFT arm is on +X (which
                // Astra mislabels as RightShoulder/RightElbow/RightWrist).
                Vector3 leftShTrue = Quaternion.AngleAxis(-yaw, Vector3.up) * new Vector3(-200f, 0f, 0f);
                Vector3 rightShTrue = Quaternion.AngleAxis(-yaw, Vector3.up) * new Vector3(200f, 0f, 0f);
                Vector3 shoulderMid = new Vector3(0f, 480f, 2000f);

                // Player raises their physical LEFT arm straight UP and keeps RIGHT arm DOWN,
                // and bends their physical LEFT knee backwards relative to their own body.
                Vector3 physLeftArmEnd = shoulderMid + leftShTrue + Vector3.up * 580f;
                Vector3 physLeftElbow = shoulderMid + leftShTrue + Vector3.up * 290f;
                Vector3 physRightArmEnd = shoulderMid + rightShTrue + Vector3.down * 580f;
                Vector3 physRightElbow = shoulderMid + rightShTrue + Vector3.down * 290f;

                Vector3 leftHipTrue = Quaternion.AngleAxis(-yaw, Vector3.up) * new Vector3(-130f, 0f, 0f) + new Vector3(0f, -30f, 2000f);
                Vector3 rightHipTrue = Quaternion.AngleAxis(-yaw, Vector3.up) * new Vector3(130f, 0f, 0f) + new Vector3(0f, -30f, 2000f);
                Vector3 backInSensor = Quaternion.AngleAxis(-yaw, Vector3.up) * Vector3.forward;
                Vector3 physLeftKnee = leftHipTrue + Vector3.down * 430f;
                Vector3 physLeftFoot = physLeftKnee + (Vector3.down * 300f + backInSensor * 300f);
                Vector3 physRightKnee = rightHipTrue + Vector3.down * 430f;
                Vector3 physRightFoot = physRightKnee + Vector3.down * 430f;

                if (!back)
                {
                    body.Joint(JointType.LeftShoulder).position = shoulderMid + leftShTrue;
                    body.Joint(JointType.LeftElbow).position = physLeftElbow;
                    body.Joint(JointType.LeftWrist).position = physLeftArmEnd;
                    body.Joint(JointType.RightShoulder).position = shoulderMid + rightShTrue;
                    body.Joint(JointType.RightElbow).position = physRightElbow;
                    body.Joint(JointType.RightWrist).position = physRightArmEnd;
                    body.Joint(JointType.LeftHip).position = leftHipTrue;
                    body.Joint(JointType.LeftKnee).position = physLeftKnee;
                    body.Joint(JointType.LeftFoot).position = physLeftFoot;
                    body.Joint(JointType.RightHip).position = rightHipTrue;
                    body.Joint(JointType.RightKnee).position = physRightKnee;
                    body.Joint(JointType.RightFoot).position = physRightFoot;
                }
                else
                {
                    // Astra swaps Left and Right labels when back-facing!
                    body.Joint(JointType.LeftShoulder).position = shoulderMid + rightShTrue;
                    body.Joint(JointType.LeftElbow).position = physRightElbow;
                    body.Joint(JointType.LeftWrist).position = physRightArmEnd;
                    body.Joint(JointType.RightShoulder).position = shoulderMid + leftShTrue;
                    body.Joint(JointType.RightElbow).position = physLeftElbow;
                    body.Joint(JointType.RightWrist).position = physLeftArmEnd;
                    body.Joint(JointType.LeftHip).position = rightHipTrue;
                    body.Joint(JointType.LeftKnee).position = physRightKnee;
                    body.Joint(JointType.LeftFoot).position = physRightFoot;
                    body.Joint(JointType.RightHip).position = leftHipTrue;
                    body.Joint(JointType.RightKnee).position = physLeftKnee;
                    body.Joint(JointType.RightFoot).position = physLeftFoot;
                }

                // Near 90 deg profile, simulate far-shoulder occlusion (status = 1) so depth
                // shoulder span is collapsed while RGB visual orientation carries the turn.
                bool profile = Mathf.Abs(Mathf.Abs(yaw) - 90f) < 5f;
                body.Joint(JointType.LeftShoulder).status = profile ? 1 : 2;
                body.Joint(JointType.RightShoulder).status = profile ? 1 : 2;
                body.Joint(JointType.LeftHip).status = profile ? 1 : 2;
                body.Joint(JointType.RightHip).status = profile ? 1 : 2;

                Pose(Quaternion.identity, 1f + step * .05f);

                Quaternion expectedTurn = Quaternion.AngleAxis(yaw, Vector3.up);
                Assert.That(Quaternion.Angle(expectedTurn * bindPelvis, actor.Bones[0].rotation),
                    Is.LessThan(2f), $"pelvis yaw at {yaw}");
                Assert.That(Quaternion.Angle(expectedTurn * bindChest, (actor.UpperChest ?? actor.Bones[2]).rotation),
                    Is.LessThan(2f), $"chest yaw at {yaw}");
                Quaternion expectedHead = Quaternion.AngleAxis(headYaw, Vector3.up) * bindHead;
                Assert.That(Quaternion.Angle(expectedHead, actor.Bones[4].rotation),
                    Is.LessThan(2f), $"head yaw at {yaw}");

                // Avatar's LEFT arm must always be raised up, and RIGHT arm down!
                Vector3 leftArmDir = (actor.Bones[7].position - actor.Bones[5].position).normalized;
                Vector3 rightArmDir = (actor.Bones[10].position - actor.Bones[8].position).normalized;
                Assert.That(Vector3.Dot(leftArmDir, Vector3.up), Is.GreaterThan(.95f), $"left arm up at {yaw}");
                Assert.That(Vector3.Dot(rightArmDir, Vector3.down), Is.GreaterThan(.95f), $"right arm down at {yaw}");

                // Avatar's LEFT knee must bend ~45 deg backwards relative to its rotated pelvis!
                float leftKneeFlex = Vector3.Angle(
                    actor.Bones[12].position - actor.Bones[11].position,
                    actor.Bones[13].position - actor.Bones[12].position);
                Assert.That(leftKneeFlex, Is.EqualTo(45f).Within(2f), $"left knee flex at {yaw}");
            }
        }

        [Test]
        public void SideOnCalibrationAndMidSpinBodyIdSwitchPreserveTracking()
        {
            // Collapse shoulder horizontal span to 0 (90 deg side-on) while visual pose is active.
            SetVisualOrientation(90f, 90f, 90f, false);
            Vector3 mid = new Vector3(0f, 480f, 2000f);
            body.Joint(JointType.LeftShoulder).position = mid + new Vector3(0f, 0f, -200f);
            body.Joint(JointType.RightShoulder).position = mid + new Vector3(0f, 0f, 200f);
            BindStanding();
            Assert.That(live.Calibrated, Is.True);

            // A nearby body with a newly assigned SDK body.id mid-spin is adopted; a distant person is rejected.
            var canAdopt = typeof(AstraLivePlayer).GetMethod("CanAdoptSpunBody", Private);
            var spunSamePlayer = new SkeletonBody
            {
                id = 7,
                status = 2,
                joints = new[] { new SkeletonJoint { type = (int)JointType.BaseSpine, status = 2, position = new Vector3(120f, 20f, 2050f) } }
            };
            var otherPersonFarAway = new SkeletonBody
            {
                id = 8,
                status = 2,
                joints = new[] { new SkeletonJoint { type = (int)JointType.BaseSpine, status = 2, position = new Vector3(1400f, 0f, 2000f) } }
            };
            Assert.That(canAdopt.Invoke(live, new object[] { spunSamePlayer }), Is.True);
            Assert.That(canAdopt.Invoke(live, new object[] { otherPersonFarAway }), Is.False);
        }

        [Test]
        public void AngledCalibrationBeforeVisualOrientationRealignsWithoutYawOffset()
        {
            Quaternion bindPelvis = actor.Bones[0].rotation;
            Quaternion bindChest = (actor.UpperChest ?? actor.Bones[2]).rotation;

            // Player calibrates while turned +30 deg BEFORE run.py finishes booting MediaPipe Pose.
            TurnPair(JointType.LeftShoulder, JointType.RightShoulder, 30f);
            TurnPair(JointType.LeftHip, JointType.RightHip, 30f);
            Assert.That(live.Calibrate(body), Is.True);

            // Once visual 360-degree orientation arrives, camera axes and neutral references realign
            // so +30 deg visual yaw produces +30 deg avatar yaw with zero double-counting or drift.
            SetVisualOrientation(30f, 30f, 30f, false);
            Vector3 leftSh = body.Joint(JointType.LeftShoulder).position;
            body.Joint(JointType.LeftElbow).position = leftSh + Vector3.up * 290f;
            body.Joint(JointType.LeftWrist).position = leftSh + Vector3.up * 580f;
            Pose(Quaternion.identity, 2f);
            // The first RGB heading starts a 350 ms calibration transition.
            Pose(Quaternion.identity, 2.18f);
            Pose(Quaternion.identity, 2.36f);

            Quaternion expectedTurn = Quaternion.AngleAxis(30f, Vector3.up);
            Assert.That(Quaternion.Angle(expectedTurn * bindPelvis, actor.Bones[0].rotation), Is.LessThan(2f));
            Assert.That(Quaternion.Angle(expectedTurn * bindChest, (actor.UpperChest ?? actor.Bones[2]).rotation), Is.LessThan(2f));
            Assert.That(Vector3.Dot((actor.Bones[7].position - actor.Bones[5].position).normalized, Vector3.up), Is.GreaterThan(.98f));

            // A noisy low-confidence spine collapse during a fast spin is clamped to <= 45 deg tilt.
            body.Joint(JointType.MidSpine).status = 1;
            body.Joint(JointType.MidSpine).position = body.Joint(JointType.BaseSpine).position + new Vector3(260f, 20f, 0f);
            Pose(Quaternion.identity, 2.40f);
            Assert.That(Vector3.Angle(Vector3.up, actor.Bones[0].rotation * Quaternion.Inverse(bindPelvis) * Vector3.up), Is.LessThanOrEqualTo(46f));
        }

        [TestCase(-600f, false)]
        [TestCase(-1100f, true)]
        public void LargeHipDropNeverSinksCharacterBelowFloor(float dropMillimetres, bool hideLegs)
        {
            var demo = station.AddComponent<DollFightDemo>();
            typeof(AstraLivePlayer).GetField("game", Private).SetValue(live, demo);
            if (hideLegs)
            {
                body.Joint(JointType.LeftKnee).status = body.Joint(JointType.LeftFoot).status = 0;
                body.Joint(JointType.RightKnee).status = body.Joint(JointType.RightFoot).status = 0;
            }
            foreach (var joint in body.joints) joint.position.y += dropMillimetres;
            typeof(AstraLivePlayer).GetMethod("ApplyBodyPose", Private).Invoke(live, new object[] { body, 2f });
            Assert.That(actor.SoleContact.LowestSole(), Is.GreaterThanOrEqualTo(-0.002f));
            Assert.That(Mathf.Min(actor.Bones[12].position.y, actor.Bones[16].position.y), Is.GreaterThanOrEqualTo(0.048f));
            Assert.That(actor.Bones[0].position.y, Is.GreaterThanOrEqualTo(0.118f));
        }

        [Test]
        public void DeepKneelWithFoldedShinsKeepsKneesAndHipsAboveFloor()
        {
            var demo = station.AddComponent<DollFightDemo>();
            typeof(AstraLivePlayer).GetField("game", Private).SetValue(live, demo);
            foreach (var joint in body.joints) joint.position.y -= 750f;
            foreach (var pair in new[] {
                (JointType.LeftHip, JointType.LeftKnee, JointType.LeftFoot),
                (JointType.RightHip, JointType.RightKnee, JointType.RightFoot) })
            {
                var hip = body.Joint(pair.Item1).position;
                var knee = hip + Vector3.down * 430f;
                body.Joint(pair.Item2).position = knee;
                body.Joint(pair.Item3).position = knee + new Vector3(0f, 300f, 300f);
            }
            typeof(AstraLivePlayer).GetMethod("ApplyBodyPose", Private).Invoke(live, new object[] { body, 2f });
            Assert.That(actor.SoleContact.LowestSole(), Is.GreaterThanOrEqualTo(-0.002f));
            Assert.That(Mathf.Min(actor.Bones[12].position.y, actor.Bones[16].position.y), Is.GreaterThanOrEqualTo(0.048f));
            Assert.That(actor.Bones[0].position.y, Is.GreaterThanOrEqualTo(0.118f));
        }

        [Test]
        public void RecalibrationAfterDeepHipDropStillGroundsAvatarOnFloor()
        {
            var trackedHip = typeof(AstraLivePlayer).GetField("liveHip", Private);
            Vector3 buried = (Vector3)trackedHip.GetValue(live);
            buried.y -= 0.75f;
            trackedHip.SetValue(live, buried);
            actor.Bones[0].position = buried;
            Assert.That(live.Calibrate(body), Is.True);
            Assert.That(actor.SoleContact.LowestSole(), Is.EqualTo(0f).Within(0.002f));
        }

        [Test]
        public void SupportAnklesStayOnTheirWorldPatchesWhenArenaMovesTheHips()
        {
            typeof(AstraLivePlayer).GetMethod("ObserveGait", Private).Invoke(live,
                new object[] { live.receiver.LatestFrame, Time.unscaledTime });
            typeof(AstraLivePlayer).GetMethod("PrepareGaitPose", Private).Invoke(live,
                new object[] { Time.unscaledTime, 1f / 30f });
            var bones = actor.Bones;
            var left = bones[13].position;
            var right = bones[17].position;
            Vector3 advance = Vector3.right * .09f;
            bones[0].position += advance;
            live.AfterArenaMove(advance);
            Assert.That(Vector3.Distance(left, bones[13].position), Is.LessThan(.005f));
            Assert.That(Vector3.Distance(right, bones[17].position), Is.LessThan(.005f));
        }

        [Test]
        public void SerializedRgbLandmarkWithNoNativePixelStillDrivesRelativeGait()
        {
            var joint = JsonUtility.FromJson<SkeletonJoint>(
                "{\"type\":15,\"status\":1,\"position\":{\"x\":-90,\"y\":-362,\"z\":2216}}");
            TestContext.WriteLine("Absent depth pixel decoded as " + (joint.depth == null ? "null" : "an inline object"));
            var observed = typeof(AstraLivePlayer).GetMethod("IsObservedLegJoint", BindingFlags.Static | BindingFlags.NonPublic);
            Assert.That(observed.Invoke(null, new object[]{joint, true, null}), Is.EqualTo(true));
            Assert.That(observed.Invoke(null, new object[]{joint, false, null}), Is.EqualTo(false));
            joint.status = 2;
            Assert.That(observed.Invoke(null, new object[]{joint, false, null}), Is.EqualTo(true),
                "Legacy sender with no pixel metadata");
            joint.screen = new DepthPixel {ok=true, x=800, y=550};
            Assert.That(observed.Invoke(null, new object[]{joint, false, new SkeletonImageSize {width=1280,height=720}}),
                Is.EqualTo(true), "Use the sender's declared image size");
            Assert.That(observed.Invoke(null, new object[]{joint, false, new SkeletonImageSize {width=640,height=480}}),
                Is.EqualTo(false), "Explicitly out-of-frame screen coordinate");
        }

        [Test]
        public void CroppedAnklesCannotCreateArenaTravelEvenWhenSdkLabelsThemTracked()
        {
            foreach (var ankle in new[] {JointType.LeftFoot, JointType.RightFoot})
                body.Joint(ankle).depth = new DepthPixel { ok = true, x = 320, y = 510 };
            var observe = typeof(AstraLivePlayer).GetMethod("ObserveGait", Private);
            for (int i = 0; i < 20; i++)
            {
                foreach (var joint in body.joints) joint.position.z += 10;
                var frame = new SkeletonFrame { sequence=i, session="retarget", bodies=new[] {body} };
                observe.Invoke(live, new object[] { frame, 1f+i/30f });
            }
            Assert.That(live.StationStep, Is.EqualTo(Vector2.zero));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void RaisedLegLandsThroughLongOcclusionAndTheOtherShoeKeepsSupporting(bool rgbOnly)
        {
            var observe = typeof(AstraLivePlayer).GetMethod("ObserveGait", Private);
            var solve = typeof(AstraLivePlayer).GetMethod("PrepareGaitPose", Private);
            var bones = actor.Bones;
            Vector3 restKnee = body.Joint(JointType.LeftKnee).position;
            Vector3 restAnkle = body.Joint(JointType.LeftFoot).position;
            float raised = 0f, grounded = 0f, support = 0f;
            for (int i = 0; i <= 75; i++)
            {
                float phase = Mathf.Clamp01(i / 15f);
                float now = 1f + i / 30f;
                body.Joint(JointType.LeftKnee).position = restKnee + new Vector3(0, 140, -210) * phase;
                body.Joint(JointType.LeftFoot).position = restAnkle + new Vector3(0, 250, -250) * phase;
                // Each RGB exposure has an independent observation; during the
                // visual-only phase its entire guessed root wanders in range.
                var exposure = new SkeletonBody { id=body.id, status=2, rgbRecovered=rgbOnly,
                    rootDepthMeasured=false, joints=new SkeletonJoint[19] };
                for (int j = 0; j < 19; j++)
                {
                    var source = body.joints[j];
                    bool hidden = i > 28 && (j == (int)JointType.LeftKnee || j == (int)JointType.LeftFoot);
                    exposure.joints[j] = new SkeletonJoint { type=j, status=hidden ? 0 : rgbOnly ? 1 : 2,
                        depth=rgbOnly ? new DepthPixel() : null,
                        position=source.position + (rgbOnly ? Vector3.forward * i * 6f : Vector3.zero) };
                }
                var frame = new SkeletonFrame { sequence=i, session="retarget", bodies=new[] {exposure} };
                observe.Invoke(live, new object[] { frame, now });
                solve.Invoke(live, new object[] { now, 1f/30f });
                if (i == 0) { grounded = bones[13].position.y; support = bones[17].position.y; }
                if (i == 28) raised = bones[13].position.y;
                Assert.That(Mathf.Abs(bones[17].position.y - support), Is.LessThan(.035f));
            }
            Assert.That(raised - grounded, Is.GreaterThan(.09f));
            Assert.That(Mathf.Abs(bones[13].position.y - grounded), Is.LessThan(.035f));
            Assert.That(live.StationStep, Is.EqualTo(Vector2.zero));
        }

        [Test]
        public void MeasuredTakeoffReleasesBothAvatarFeetOnTheFirstAirborneExposure()
        {
            var observe = typeof(AstraLivePlayer).GetMethod("ObserveGait", Private);
            var prepare = typeof(AstraLivePlayer).GetMethod("PrepareGaitPose", Private);
            const float dt = 1f / 12f;
            void Sample(int index)
            {
                var frame = new SkeletonFrame { sequence=index, session="retarget", bodies=new[] { body } };
                float now = 1f + index * dt;
                observe.Invoke(live, new object[] { frame, now });
                prepare.Invoke(live, new object[] { now, dt });
            }
            Sample(0);
            Sample(1);
            float left = actor.Bones[13].position.y, right = actor.Bones[17].position.y;
            foreach (var joint in body.joints) joint.position.y += 160f;
            for (int side = 0; side < 2; side++)
            {
                var hip = body.joints[10 + 3 * side].position;
                var knee = body.joints[11 + 3 * side];
                var ankle = body.joints[12 + 3 * side];
                // Opposing leg directions exercise the case where neither ankle
                // can be corroborated by a planted shoe on the other side.
                var rotation = Quaternion.AngleAxis(side == 0 ? 68f : -58f, Vector3.right);
                knee.position = hip + rotation * (knee.position - hip);
                ankle.position = hip + rotation * (ankle.position - hip);
            }
            Sample(2);
            Assert.That(actor.Bones[13].position.y - left, Is.GreaterThan(.12f));
            Assert.That(actor.Bones[17].position.y - right, Is.GreaterThan(.12f));
        }

        [Test]
        public void RaisedFootWhileHipDipsBelowFloorRemainsAirborneAndStandingFootStaysGrounded()
        {
            var demo = station.AddComponent<DollFightDemo>();
            typeof(AstraLivePlayer).GetField("game", Private).SetValue(live, demo);
            foreach (var joint in body.joints) joint.position.y -= 300f;
            var leftHip = body.Joint(JointType.LeftHip).position;
            body.Joint(JointType.LeftKnee).position = leftHip + new Vector3(0f, -120f, -400f);
            body.Joint(JointType.LeftFoot).position = leftHip + new Vector3(0f, -240f, -450f);
            typeof(AstraLivePlayer).GetMethod("ApplyBodyPose", Private).Invoke(live, new object[] { body, 2f });
            Assert.That(actor.SoleContact.LowestSole(), Is.GreaterThanOrEqualTo(-0.002f));
            Assert.That((bool)typeof(AstraLivePlayer).GetField("soleAirLeft", Private).GetValue(live), Is.True);
            Assert.That((bool)typeof(AstraLivePlayer).GetField("soleAirRight", Private).GetValue(live), Is.False);
        }
    }
}
