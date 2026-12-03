using System.Reflection;
using DollFight;
using NUnit.Framework;
using UnityEngine;

namespace AstraUnity.Editor
{
    public sealed class AstraRetargetTests
    {
        const BindingFlags Private = BindingFlags.NonPublic | BindingFlags.Instance;
        GameObject root, station;
        AstraLivePlayer live;
        HumanoidReplay actor;
        SkeletonBody body;

        [SetUp]
        public void SetUp()
        {
            root = new GameObject("Tripo retarget regression");
            var model = Object.Instantiate(Resources.Load<GameObject>("DollFight/Characters/TripoB9E9"), root.transform);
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

        void Pose(Quaternion facing, float now = 1f, float t = 1f, float deltaTime = 1f / 60f) =>
            typeof(AstraLivePlayer).GetMethod("PoseLiveSkeleton", Private).Invoke(live, new object[] { body, facing, t, now, deltaTime });

        void BindStanding()
        {
            var calibrate = typeof(AstraLivePlayer).GetMethod("Calibrate", Private, null,
                new[] { typeof(SkeletonBody), typeof(bool) }, null);
            Assert.That(calibrate.Invoke(live, new object[] { body, false }), Is.True);
        }

        void SetOrientation(JointType kind, Quaternion orientation)
        {
            var sensor = Matrix4x4.Rotate(orientation);
            var m = body.Joint(kind).orientation;
            for (int row = 0; row < 3; row++)
                for (int col = 0; col < 3; col++) m[row * 3 + col] = sensor[row, col];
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
            Pose(newFacing, t: .1f);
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
    }
}
