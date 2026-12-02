using System;
using System.IO;
using DollFight;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace AstraUnity
{
    public sealed partial class AstraLivePlayer : ILiveDuelInput
    {
        // In the body protocol "Foot" is the measured ankle. Toes exist on the rig only.
        static readonly int[] sensorBone = { 9, 8, 1, 18, 0, 2, 3, 16, 5, 6, 17, 10, 11, 12, -1, 13, 14, 15, -1 };
        public LiveSensorPose SensorPose { get; } = new LiveSensorPose();
        public LiveGestureInput Gestures { get; } = new LiveGestureInput();
        public int BindingVersion { get; private set; }
        public float SampleTime { get; private set; }
        public Vector2 StationStep { get; private set; }
        public bool Tracked => isActiveAndEnabled && Calibrated && lastBody != null &&
            lastBody.id == CalibratedBodyId && lastBody.Joint(JointType.BaseSpine)?.status > 0 &&
            Time.unscaledTime - lastBodyAt <= .3f;
        float lastHipHeight;
        SkeletonFrame sampledBody;
        HandFrame sampledHands;
        readonly HandEntry[] measuredHands = new HandEntry[2];
        readonly float[] wristAt = new float[2];

        void OnGameSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            if (mode == LoadSceneMode.Single) ConnectGame();
        }

        void ConnectGame()
        {
            var next = FindFirstObjectByType<DollFightDemo>();
            if (next == null || game == next) return;
            game = next;
            actor = null;
            Calibrated = false;
            lastBody = null;
            nextCalibrationAt = bodySeenSince = -1;
            game.RegisterLiveInput(Slot, this, dualCamera);
        }

        Vector3 ToStation(Vector3 delta) => new Vector3(Vector3.Dot(delta, sourceRight), delta.y,
            Vector3.Dot(delta, sourceDepth) * (flipArmDepth ? 1 : -1));

        const float MinHumanArmLength = .28f, MaxHumanArmLength = 1.05f;

        bool TryMeasureArm(int shoulder, out float length)
        {
            length = 0f;
            var pose = SensorPose;
            if (!pose.visible[shoulder] || !pose.visible[shoulder + 1] || !pose.visible[shoulder + 2]) return false;
            var p = pose.joints;
            length = Vector3.Distance(p[shoulder], p[shoulder + 1]) + Vector3.Distance(p[shoulder + 1], p[shoulder + 2]);
            return length > .1f;
        }

        void CalibrateCombatPose(SkeletonBody body)
        {
            ResetSamples();
            lastHipHeight = baseHip.y;
            MapPose(body, sensorHip, Time.unscaledTime);
            var pose = SensorPose;
            var p = pose.joints;
            float arms = 0;
            int armCount = 0;
            for (int shoulder = 5; shoulder <= 8; shoulder += 3)
            {
                if (!TryMeasureArm(shoulder, out float measured)) continue;
                arms += measured;
                armCount++;
            }
            pose.armLength = armCount > 0 ? Mathf.Clamp(arms / armCount, MinHumanArmLength, MaxHumanArmLength) : .56f;
            float legs = 0;
            int count = 0;
            for (int side = 0; side < 2; side++)
            {
                int hip = side == 0 ? 11 : 15;
                pose.standingAnkleY[side] = pose.visible[hip + 2] ? p[hip + 2].y : float.NaN;
                if (!pose.visible[hip] || !pose.visible[hip + 1] || !pose.visible[hip + 2]) continue;
                legs += Vector3.Distance(p[hip], p[hip + 1]) + Vector3.Distance(p[hip + 1], p[hip + 2]);
                count++;
            }
            pose.legLength = count > 0 ? Mathf.Clamp(legs / count, .35f, 1.4f) : pose.armLength * 1.45f;
            float floor = pose.visible[13] ? p[13].y : pose.visible[17] ? p[17].y : -pose.legLength;
            pose.height = Mathf.Clamp(p[4].y - floor + .18f, .85f, 2.45f);
            BindingVersion++;
        }

        public void RecenterStation()
        {
            if (!Tracked) return;
            var hip = lastBody.Joint(JointType.BaseSpine);
            if (hip == null || hip.status == 0) return;
            var world = receiver.ToWorldPosition(hip.position);
            sensorHip.x = world.x;
            sensorHip.z = world.z;
            StationStep = Vector2.zero;
        }

        public void ResetSamples()
        {
            sampledBody = null;
            sampledHands = null;
            Array.Clear(measuredHands, 0, 2);
            Gestures.Reset();
        }

        public bool ReadSample(float now, bool weakened)
        {
            if (!Tracked) return false;
            var hands = handReceiver != null && handReceiver.IsReceiving ? handReceiver.LatestFrame : null;
            if (hands != null && hands != sampledHands)
            {
                sampledHands = hands;
                foreach (var hand in hands.hands)
                {
                    if (hand.held || hand.confidence < .5f) continue;
                    int side = hand.IsLeft ? 0 : 1;
                    float stamp = now - (float)handReceiver.AgeSeconds;
                    float grip = hand.Grip;
                    if (grip < 0 && hand.gesture == "open") grip = 0;
                    if (grip < 0 && hand.gesture == "fist") grip = 1;
                    if (grip >= 0) Gestures.ObserveHand(side, grip, stamp);
                    if (hand.HasWrist) { measuredHands[side] = hand; wristAt[side] = stamp; }
                }
            }
            var frame = receiver.LatestFrame;
            if (frame == null || frame == sampledBody || frame.session != calibratedSession ||
                frame.bodies.Length == 0 || frame.bodies[0].id != CalibratedBodyId) return false;
            sampledBody = frame;
            var body = frame.bodies[0];
            var hip = body.Joint(JointType.BaseSpine);
            if (hip == null || hip.status == 0) return false;
            Vector3 origin = receiver.ToWorldPosition(hip.position);
            Vector3 step = ToStation(origin - sensorHip);
            StationStep = new Vector2(step.x, step.z);
            SensorPose.hipDrop = -step.y;
            MapPose(body, origin, now);
            // Use packet arrival time, so two sensor samples separated by 33 ms
            // stay 33 ms apart even if the render loop runs at 120 Hz.
            SampleTime = now - (float)receiver.AgeSeconds;
            Gestures.Sample(SensorPose, SampleTime, weakened);
            return true;
        }

        void MapPose(SkeletonBody body, Vector3 origin, float now)
        {
            for (int i = 0; i < sensorBone.Length; i++)
            {
                var joint = sensorBone[i] < 0 ? null : body.Joint((JointType)sensorBone[i]);
                SensorPose.visible[i] = joint != null && joint.status > 0;
                if (SensorPose.visible[i]) SensorPose.joints[i] = ToStation(receiver.ToWorldPosition(joint.position) - origin);
            }
            for (int side = 0; side < 2; side++)
            {
                int wrist = side == 0 ? 7 : 10;
                SensorPose.wristFromHand[side] = false;
                SensorPose.wristTime[side] = float.NaN;
                var hand = measuredHands[side];
                if (SensorPose.visible[wrist] || hand == null || now - wristAt[side] > .15f) continue;
                SensorPose.joints[wrist] = ToStation(receiver.ToWorldPosition(hand.Wrist) - origin);
                SensorPose.visible[wrist] = true;
                SensorPose.wristFromHand[side] = true;
                SensorPose.wristTime[side] = wristAt[side];
            }
        }

        public void UpdateCombatView()
        {
            if (Tracked && game.showPlayerViews) UpdatePlayerView(lastBody);
        }

        // The editor and an in-repository Windows build live at different depths.
        static string ProjectRoot()
        {
            for (var dir = new DirectoryInfo(Application.dataPath); dir != null; dir = dir.Parent)
                if (File.Exists(Path.Combine(dir.FullName, "tools", "hand_tracking", "run.py"))) return dir.FullName;
            return Path.GetFullPath(Path.Combine(Application.dataPath, "../.."));
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void StartRequestedCameras()
        {
            var args = Environment.GetCommandLineArgs();
            bool single = Array.IndexOf(args, "-dollfightSingleCamera") >= 0;
            bool dual = Array.IndexOf(args, "-dollfightDualCamera") >= 0 && !single;
            if ((!dual && !single) || Array.IndexOf(args, "-dollfightReplay") >= 0 ||
                FindFirstObjectByType<AstraLivePlayer>() != null) return;
            // Replay capture/benchmark launchers may use the ordinary Windows launcher too.
            foreach (var option in args)
                if (option == "-dollfightRecordReview" || option == "-dollfightPresentationReview" || option == "-dollfightCapture" ||
                    option == "-dollfightBenchmark" || option == "-dollfightGeometryAudit" ||
                    option == "-dollfightSelectionReview" || option == "-dollfightStagePreview") return;
            // Load the authored rig, including its per-camera UVC pairing and calibration.
            var bootstrap = FindFirstObjectByType<DollFightDemo>();
            if (bootstrap != null) bootstrap.enabled = false;
            SceneManager.LoadScene(dual ? "DualCameraGame" : "SingleCameraGame");
        }
    }
}
