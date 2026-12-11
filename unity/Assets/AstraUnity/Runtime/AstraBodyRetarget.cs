using DollFight;
using UnityEngine;

namespace AstraUnity
{
    public sealed partial class AstraLivePlayer
    {
        // These four slots are private to the live rig. Clips and combat keep
        // their original 19-bone layout.
        const int UpperChest = 19, LeftClavicle = 20, RightClavicle = 21, NeckTwist = 22;
        static readonly int[] driven = { 0, 1, 2, UpperChest, 3, NeckTwist, 4,
            LeftClavicle, 5, 6, RightClavicle, 8, 9, 11, 12, 15, 16 };
        readonly Transform[] liveBones = new Transform[23];
        readonly Quaternion[] liveBind = new Quaternion[23];
        readonly RotationOneEuro[] rotations = new RotationOneEuro[23];
        Quaternion pelvisReference, chestReference, pelvisDelta, chestDelta;
        Quaternion pendingPelvisDelta, pendingChestDelta;
        int pelvisFlipCount, chestFlipCount;
        bool visualAligning;
        float visualAlignStartedAt;
        Vector3 alignFromRight, alignToRight;
        Quaternion alignFromPelvisRef, alignFromChestRef, alignToRef;
        const float VisualAlignDuration = .35f;
        const float MaxTorsoDegreesPerSecond = 540f;
        Vector3 headReference;
        float legScale = 1f;

        struct RotationOneEuro
        {
            public Quaternion value;
            Quaternion previousTarget;
            Vector3 angularVelocity;

            public void Reset(Quaternion local)
            {
                value = previousTarget = local;
                angularVelocity = Vector3.zero;
            }

            public void TurnWithArena(Quaternion turn)
            {
                value = turn * value;
                previousTarget = turn * previousTarget;
                angularVelocity = turn * angularVelocity;
            }

            public Quaternion Filter(Quaternion target, float restingHz, float dt)
            {
                if (dt <= 0f) return value;
                if (dt > .2f) { Reset(target); return value; }
                Quaternion delta = target * Quaternion.Inverse(previousTarget);
                previousTarget = target;
                // Use the shortest arc, including when q and -q represent the same target.
                if (delta.w < 0f) delta = new Quaternion(-delta.x, -delta.y, -delta.z, -delta.w);
                Vector3 axis = new Vector3(delta.x, delta.y, delta.z);
                float sinHalf = axis.magnitude;
                float stepRad = sinHalf > 1e-6f ? 2f * Mathf.Atan2(sinHalf, delta.w) : 0f;
                Vector3 speed = sinHalf > 1e-6f ? axis * (stepRad / (sinHalf * dt)) : Vector3.zero;
                // Cap angular speed driving One-Euro cutoff at 18 rad/s (preserving fast 30 deg/frame turns)
                // and damp single-frame >75 deg cross-product inversions so topological flips cannot blow cutoffHz open.
                Vector3 cutoffDrive = Vector3.ClampMagnitude(speed, 18f);
                if (stepRad > 75f * Mathf.Deg2Rad && dt < .1f) cutoffDrive *= .2f;
                angularVelocity = Vector3.Lerp(angularVelocity, cutoffDrive, Alpha(8f, dt));
                // beta in Hz per rad/s. Opposite directions cancel in the derivative
                // low-pass, so alternating stationary jitter barely lifts the cutoff.
                float cutoffHz = restingHz + 1.8f * angularVelocity.magnitude;
                value = Quaternion.Slerp(value, target, Alpha(cutoffHz, dt));
                return value;
            }

            static float Alpha(float hz, float dt) => 1f - Mathf.Exp(-2f * Mathf.PI * hz * dt);
        }

        sealed class Limb
        {
            public readonly int upper;
            public readonly JointType start, middle, end;
            public Quaternion upperOffset, lowerOffset, sensorBind;
            public bool hasSensorBind, hasMeasuredFlex, elbowFromWrist;
            public float upperLength, lowerLength, scale, flex;
            // Stored relative to the chest/pelvis rotation, including arena yaw.
            public Vector3 previousAim, previousNormal, pole, restBend;

            public Limb(int upper, JointType start, JointType middle, JointType end)
            {
                this.upper = upper; this.start = start; this.middle = middle; this.end = end;
            }
        }

        readonly Limb[] limbs = {
            new Limb(5, JointType.LeftShoulder, JointType.LeftElbow, JointType.LeftWrist),
            new Limb(8, JointType.RightShoulder, JointType.RightElbow, JointType.RightWrist),
            new Limb(11, JointType.LeftHip, JointType.LeftKnee, JointType.LeftFoot),
            new Limb(15, JointType.RightHip, JointType.RightKnee, JointType.RightFoot)
        };
        bool hasHeadOrientation;
        Quaternion headOrientationBind;
        readonly HandEntry[] acceptedOpticalWrist = new HandEntry[2];

        // Visual 360-degree orientation from RGB pose tracking (via HandFrame),
        // used to resolve front vs back and unswap Orbbec's front-assumed limbs.
        const float VisualOrientationHold = .85f;
        static readonly int[] mirroredJointType = {
            0, 1, 5, 6, 7, 2, 3, 4, 8, 9, 13, 14, 15, 10, 11, 12, 17, 16, 18
        };
        SkeletonBody swappedBody;
        bool hasVisualOrientation, visualBackFacing, sidesSwapped, calibratedWithVisual;
        float visualConfidence, visualChestYaw, visualPelvisYaw, visualHeadYaw;
        float lastVisualOrientationAt = -100f;
        string visualOrientationSession;

        void ResetVisualOrientation()
        {
            hasVisualOrientation = visualBackFacing = sidesSwapped = calibratedWithVisual = visualAligning = false;
            visualConfidence = visualChestYaw = visualPelvisYaw = visualHeadYaw = 0f;
            pelvisFlipCount = chestFlipCount = 0;
            lastVisualOrientationAt = -100f;
            visualOrientationSession = null;
        }

        void AlignCalibrationToVisualCamera(float now)
        {
            if (!Calibrated || !hasVisualOrientation || calibratedWithVisual ||
                receiver == null || modelDepth.sqrMagnitude < .5f) return;
            Vector3 cameraRight = receiver.ToWorldPosition(Vector3.right * 1000f) - receiver.ToWorldPosition(Vector3.zero);
            cameraRight.y = 0f;
            alignFromRight = sourceRight.sqrMagnitude > .5f ? sourceRight : Vector3.right;
            alignToRight = cameraRight.sqrMagnitude >= .0001f ? cameraRight.normalized : alignFromRight;
            alignFromPelvisRef = pelvisReference;
            alignFromChestRef = chestReference;
            alignToRef = Quaternion.LookRotation(modelDepth, Vector3.up);
            visualAlignStartedAt = now;
            visualAligning = true;
            calibratedWithVisual = true;
        }

        void StepVisualCalibrationAlignment(float now)
        {
            if (!visualAligning || !Calibrated) return;
            float duration = Application.isPlaying ? VisualAlignDuration : 0f;
            float t = duration > 1e-4f ? Mathf.Clamp01((now - visualAlignStartedAt) / duration) : 1f;
            float smooth = t * t * (3f - 2f * t);
            RebuildSourceBasis(Vector3.Slerp(alignFromRight, alignToRight, smooth), cameraPitchRad);
            pelvisReference = Quaternion.Slerp(alignFromPelvisRef, alignToRef, smooth);
            chestReference = Quaternion.Slerp(alignFromChestRef, alignToRef, smooth);
            if (t >= 1f) visualAligning = false;
        }

        void RefreshVisualOrientation(float now)
        {
            var frame = handReceiver != null && handReceiver.IsReceiving ? handReceiver.LatestFrame : null;
            if (frame != null && frame.hasBodyOrientation)
            {
                hasVisualOrientation = true;
                visualBackFacing = frame.backFacing;
                visualConfidence = frame.bodyConfidence;
                visualChestYaw = frame.chestYaw;
                visualPelvisYaw = frame.pelvisYaw;
                visualHeadYaw = frame.headYaw;
                lastVisualOrientationAt = now - (float)handReceiver.AgeSeconds;
                visualOrientationSession = frame.session;
                AlignCalibrationToVisualCamera(now);
                StepVisualCalibrationAlignment(now);
                return;
            }
            StepVisualCalibrationAlignment(now);
            if (frame != null && !frame.hasBodyOrientation && frame.session != visualOrientationSession)
            {
                hasVisualOrientation = sidesSwapped = false;
                return;
            }
            if (hasVisualOrientation && now - lastVisualOrientationAt > VisualOrientationHold)
                hasVisualOrientation = sidesSwapped = false;
        }

        bool DetectRawSideSwap(SkeletonBody raw, bool currentSwapped)
        {
            if (raw == null || !hasVisualOrientation) return false;
            float threshold = currentSwapped ? .15f : -.15f;
            if (sourceRight.sqrMagnitude > .5f && modelRight.sqrMagnitude > .5f)
            {
                var ls = raw.Joint(JointType.LeftShoulder);
                var rs = raw.Joint(JointType.RightShoulder);
                if (ls != null && rs != null && ls.status > 0 && rs.status > 0)
                {
                    Vector3 astraRight = MapSensorOffset(
                        receiver.ToWorldPosition(rs.position) - receiver.ToWorldPosition(ls.position));
                    astraRight.y = 0f;
                    if (astraRight.magnitude >= .09f)
                    {
                        Vector3 expectedRight = Quaternion.AngleAxis(visualChestYaw, Vector3.up) * modelRight;
                        float align = Vector3.Dot(astraRight.normalized, expectedRight);
                        if (currentSwapped ? align <= threshold : align < threshold) return true;
                        if (align > .15f) return false;
                    }
                }
                var lh = raw.Joint(JointType.LeftHip);
                var rh = raw.Joint(JointType.RightHip);
                if (lh != null && rh != null && lh.status > 0 && rh.status > 0)
                {
                    Vector3 astraHipRight = MapSensorOffset(
                        receiver.ToWorldPosition(rh.position) - receiver.ToWorldPosition(lh.position));
                    astraHipRight.y = 0f;
                    if (astraHipRight.magnitude >= .07f)
                    {
                        Vector3 expectedHipRight = Quaternion.AngleAxis(visualPelvisYaw, Vector3.up) * modelRight;
                        float align = Vector3.Dot(astraHipRight.normalized, expectedHipRight);
                        if (currentSwapped ? align <= threshold : align < threshold) return true;
                        if (align > .15f) return false;
                    }
                }
            }
            else if (receiver != null)
            {
                var ls = raw.Joint(JointType.LeftShoulder);
                var rs = raw.Joint(JointType.RightShoulder);
                if (ls != null && rs != null && ls.status > 0 && rs.status > 0)
                {
                    float dx = receiver.ToLocalPosition(rs.position).x - receiver.ToLocalPosition(ls.position).x;
                    if (receiver.mirrorX) dx = -dx;
                    if (Mathf.Abs(dx) >= .09f)
                    {
                        float align = Mathf.Sign(dx) * Mathf.Cos(visualChestYaw * Mathf.Deg2Rad);
                        if (align < -.15f) return true;
                        if (align > .15f) return false;
                    }
                }
            }
            return currentSwapped ? Mathf.Abs(visualChestYaw) >= 82f : visualBackFacing;
        }

        SkeletonBody FillSwappedBody(SkeletonBody raw)
        {
            if (swappedBody == null)
            {
                swappedBody = new SkeletonBody { joints = new SkeletonJoint[19] };
                for (int i = 0; i < 19; i++) swappedBody.joints[i] = new SkeletonJoint { type = i };
            }
            swappedBody.id = raw.id;
            swappedBody.status = raw.status;
            for (int i = 0; i < 19; i++)
            {
                var src = raw.Joint((JointType)mirroredJointType[i]);
                var dst = swappedBody.joints[i];
                dst.type = i;
                if (src != null) { dst.status = src.status; dst.position = src.position; }
                else { dst.status = 0; dst.position = Vector3.zero; }
                // SDK joint matrices assume a front-facing silhouette; suppress
                // them while left/right are swapped so limbs do not roll backwards.
                dst.orientation = null;
            }
            return swappedBody;
        }

        SkeletonBody OrientedBody(SkeletonBody raw)
        {
            if (raw == null || raw == swappedBody) return raw;
            if (!hasVisualOrientation) { sidesSwapped = false; return raw; }
            sidesSwapped = DetectRawSideSwap(raw, sidesSwapped);
            return sidesSwapped ? FillSwappedBody(raw) : raw;
        }

        SkeletonBody PeekOrientedBody(SkeletonBody raw)
        {
            if (raw == null || raw == swappedBody || !hasVisualOrientation) return raw;
            return (sidesSwapped || DetectRawSideSwap(raw, sidesSwapped)) ? FillSwappedBody(raw) : raw;
        }

        void BindLiveSkeleton(SkeletonBody body, bool tPose)
        {
            System.Array.Clear(acceptedOpticalWrist, 0, acceptedOpticalWrist.Length);
            System.Array.Copy(actor.Bones, liveBones, actor.Bones.Length);
            liveBones[UpperChest] = actor.UpperChest;
            liveBones[LeftClavicle] = actor.LeftClavicle;
            liveBones[RightClavicle] = actor.RightClavicle;
            liveBones[NeckTwist] = actor.NeckTwist;
            foreach (int i in driven)
            {
                if (liveBones[i] == null) continue;
                liveBind[i] = liveBones[i].rotation;
                rotations[i].Reset(liveBones[i].localRotation);
            }
            Quaternion neutral = Quaternion.LookRotation(modelDepth, Vector3.up);
            calibratedWithVisual = hasVisualOrientation;
            visualAligning = false;
            if (hasVisualOrientation || !tPose || !TorsoFrame(body, true, out pelvisReference)) pelvisReference = neutral;
            if (hasVisualOrientation || !tPose || !TorsoFrame(body, false, out chestReference)) chestReference = neutral;
            pelvisDelta = chestDelta = Quaternion.identity;
            pelvisFlipCount = chestFlipCount = 0;
            if (!tPose || !Direction(body, (int)JointType.Neck, (int)JointType.Head, out headReference))
                headReference = Vector3.up;
            // SDK deltas are relative to the person's calibration pose. Only
            // the T-pose shares the avatar's imported rotation reference.
            hasHeadOrientation = tPose && JointFrame(body, JointType.Head, out headOrientationBind);

            float avatarLegs = 0f;
            for (int i = 0; i < limbs.Length; i++)
            {
                Limb limb = limbs[i];
                int u = limb.upper;
                Vector3 upper = liveBones[u + 1].position - liveBones[u].position;
                Vector3 lower = liveBones[u + 2].position - liveBones[u + 1].position;
                limb.upperLength = upper.magnitude;
                limb.lowerLength = lower.magnitude;
                float length = limb.upperLength + limb.lowerLength;
                upper.Normalize(); lower.Normalize();
                Vector3 bend = modelDepth;
                if (i >= 2)
                {
                    Vector3 toe = liveBones[u + 3].position - liveBones[u + 2].position;
                    bend = -Vector3.ProjectOnPlane(toe, Vector3.up).normalized;
                    if (bend.sqrMagnitude < .5f) bend = -modelDepth;
                    avatarLegs += length;
                }
                Vector3 normal = Vector3.Cross(upper, bend).normalized;
                if (normal.sqrMagnitude < .5f) normal = Vector3.Cross(upper, Vector3.up).normalized;
                Vector3 restPlane = Vector3.Cross(upper, lower);
                if (restPlane.sqrMagnitude > .01f && Vector3.Dot(restPlane, normal) > 0f)
                    normal = restPlane.normalized;
                limb.upperOffset = Quaternion.Inverse(Quaternion.LookRotation(upper, normal)) * liveBind[u];
                limb.lowerOffset = Quaternion.Inverse(Quaternion.LookRotation(lower, normal)) * liveBind[u + 1];
                limb.previousAim = upper;
                limb.previousNormal = normal;
                limb.restBend = bend;
                limb.pole = -Vector3.Cross(normal, upper);
                limb.flex = Mathf.Clamp(Vector3.SignedAngle(upper, lower, normal), 0f, MaxFlex);
                limb.hasSensorBind = tPose && i < 2 && JointFrame(body, limb.start, out limb.sensorBind);
                limb.hasMeasuredFlex = false;
                limb.elbowFromWrist = false;
                if (i < 2)
                {
                    float humanLength = TryMeasureArm(u, out float measured)
                        ? Mathf.Clamp(measured, MinHumanArmLength, MaxHumanArmLength) : SensorPose.armLength;
                    limb.scale = length / humanLength;
                }
            }
            legScale = avatarLegs * .5f / SensorPose.legLength;
        }

        bool TorsoFrame(SkeletonBody body, bool pelvis, out Quaternion frame)
        {
            frame = Quaternion.identity;
            if (hasVisualOrientation)
            {
                if (!Direction(body, pelvis ? (int)JointType.BaseSpine : (int)JointType.MidSpine,
                        pelvis ? (int)JointType.MidSpine : (int)JointType.ShoulderSpine, out var up) &&
                    (pelvis || !Direction(body, (int)JointType.BaseSpine, (int)JointType.ShoulderSpine, out up)))
                    up = Vector3.up;
                float spineTilt = Vector3.Angle(Vector3.up, up);
                if (spineTilt > 45f) up = Vector3.Slerp(Vector3.up, up, 45f / spineTilt).normalized;
                float yaw = pelvis ? visualPelvisYaw : visualChestYaw;
                Vector3 forward = Quaternion.AngleAxis(yaw, Vector3.up) * modelDepth;
                var leftJoint = body.Joint(pelvis ? JointType.LeftHip : JointType.LeftShoulder);
                var rightJoint = body.Joint(pelvis ? JointType.RightHip : JointType.RightShoulder);
                if (leftJoint != null && rightJoint != null && leftJoint.status == 2 && rightJoint.status == 2)
                {
                    Vector3 span = MapSensorOffset(
                        receiver.ToWorldPosition(rightJoint.position) - receiver.ToWorldPosition(leftJoint.position));
                    span.y = 0f;
                    float flatSpan = span.magnitude;
                    if (flatSpan > .18f)
                    {
                        Vector3 depthForward = Vector3.ProjectOnPlane(Vector3.Cross(span / flatSpan, up), Vector3.up);
                        if (depthForward.sqrMagnitude > .25f)
                        {
                            depthForward.Normalize();
                            if (Vector3.Angle(forward, depthForward) < 30f)
                            {
                                float weight = .30f * Mathf.InverseLerp(.18f, .30f, flatSpan);
                                forward = Vector3.Slerp(forward, depthForward, weight);
                            }
                        }
                    }
                }
                Vector3 orthoForward = Vector3.ProjectOnPlane(forward, up);
                if (orthoForward.sqrMagnitude < .01f) orthoForward = forward;
                return RetargetRotation.TryFrame(orthoForward, up, out frame);
            }
            // Without visual orientation, freeze cross-product yaw in the side-on degeneracy zone (< 110 mm span)
            // so depth speckle on nearly overlapping shoulders/hips cannot invert torso heading.
            var leftFallback = body.Joint(pelvis ? JointType.LeftHip : JointType.LeftShoulder);
            var rightFallback = body.Joint(pelvis ? JointType.RightHip : JointType.RightShoulder);
            if (leftFallback == null || rightFallback == null || leftFallback.status < 1 || rightFallback.status < 1)
                return false;
            Vector3 horizontalSpan = MapSensorOffset(
                receiver.ToWorldPosition(rightFallback.position) - receiver.ToWorldPosition(leftFallback.position));
            horizontalSpan.y = 0f;
            if (horizontalSpan.magnitude < .11f) return false;

            if (!Direction(body, pelvis ? (int)JointType.LeftHip : (int)JointType.LeftShoulder,
                    pelvis ? (int)JointType.RightHip : (int)JointType.RightShoulder, out var right) ||
                !Direction(body, pelvis ? (int)JointType.BaseSpine : (int)JointType.MidSpine,
                    pelvis ? (int)JointType.MidSpine : (int)JointType.ShoulderSpine, out var spineUp)) return false;
            Vector3 crossForward = Vector3.Cross(right, spineUp);
            return crossForward.sqrMagnitude > .01f && RetargetRotation.TryFrame(crossForward, spineUp, out frame);
        }

        Quaternion TorsoDelta(SkeletonBody body, bool pelvis, Quaternion reference, Quaternion previous, float deltaTime)
        {
            if (TorsoFrame(body, pelvis, out var frame))
            {
                Quaternion candidate = frame * Quaternion.Inverse(reference);
                // Require 2-frame confirmation on >75 deg single-frame jumps when RGB visual yaw is absent.
                if (!hasVisualOrientation && Quaternion.Angle(previous, candidate) > 75f)
                {
                    int count = pelvis ? pelvisFlipCount : chestFlipCount;
                    Quaternion pending = pelvis ? pendingPelvisDelta : pendingChestDelta;
                    if (count > 0 && Quaternion.Angle(pending, candidate) < 45f)
                    {
                        if (pelvis) pelvisFlipCount = 0; else chestFlipCount = 0;
                    }
                    else
                    {
                        if (pelvis) { pendingPelvisDelta = candidate; pelvisFlipCount = 1; }
                        else { pendingChestDelta = candidate; chestFlipCount = 1; }
                        return previous;
                    }
                }
                else
                {
                    if (pelvis) pelvisFlipCount = 0; else chestFlipCount = 0;
                }
                if (Application.isPlaying && deltaTime > 0f)
                {
                    float maxStep = MaxTorsoDegreesPerSecond * Mathf.Clamp(deltaTime, .005f, .1f);
                    candidate = Quaternion.RotateTowards(previous, candidate, maxStep);
                }
                return candidate;
            }
            // A desk or side-on stance (< 110 mm span) hides the lateral axis while the spine still measures lean.
            // Keep the last heading and fit the surviving vertical segment.
            if (!Direction(body, pelvis ? (int)JointType.BaseSpine : (int)JointType.MidSpine,
                    pelvis ? (int)JointType.MidSpine : (int)JointType.ShoulderSpine, out var up)) return previous;
            Vector3 heldRight = previous * (reference * Vector3.right);
            if (!RetargetRotation.TryFrame(Vector3.Cross(heldRight, up), up, out frame)) return previous;
            Quaternion leanCandidate = frame * Quaternion.Inverse(reference);
            if (Application.isPlaying && deltaTime > 0f)
            {
                float maxStep = MaxTorsoDegreesPerSecond * Mathf.Clamp(deltaTime, .005f, .1f);
                leanCandidate = Quaternion.RotateTowards(previous, leanCandidate, maxStep);
            }
            return leanCandidate;
        }

        bool JointFrame(SkeletonBody body, JointType kind, out Quaternion frame)
        {
            frame = Quaternion.identity;
            var joint = body.Joint(kind);
            if (joint == null || joint.status != 2 || receiver.LatestFrame?.simulated == true) return false;
            var m = joint.orientation;
            if (m == null || m.Length != 9) return false;
            // Row-major rotation: the columns are the images of the local axes.
            Vector3 x = new Vector3(m[0], m[3], m[6]), y = new Vector3(m[1], m[4], m[7]);
            Vector3 z = new Vector3(m[2], m[5], m[8]);
            if (Mathf.Abs(x.sqrMagnitude - 1f) > .12f || Mathf.Abs(y.sqrMagnitude - 1f) > .12f ||
                Mathf.Abs(z.sqrMagnitude - 1f) > .12f || Mathf.Abs(Vector3.Dot(x, y)) > .1f ||
                Vector3.Dot(Vector3.Cross(x, y), z) < .9f) return false;
            // Two polar axes reconstruct a proper frame on either side of a
            // reflection. Only its delta from this joint's calibration is used.
            return RetargetRotation.TryFrame(SensorAxis(z), SensorAxis(y), out frame);
        }

        Vector3 SensorAxis(Vector3 axis) =>
            MapSensorOffset(receiver.transform.TransformVector(receiver.ToLocalDirection(axis)));

        void PoseLiveSkeleton(SkeletonBody body, Quaternion facing, float restingHz, float now, float deltaTime)
        {
            RefreshVisualOrientation(now);
            body = OrientedBody(body);
            var parent = liveBones[0].parent.rotation;
            rotations[0].TurnWithArena(Quaternion.Inverse(parent) * facing * Quaternion.Inverse(liveFacing) * parent);
            liveFacing = facing;
            foreach (int i in driven)
                if (liveBones[i] != null) liveBones[i].localRotation = rotations[i].value;

            pelvisDelta = TorsoDelta(body, true, pelvisReference, pelvisDelta, deltaTime);
            chestDelta = TorsoDelta(body, false, chestReference, chestDelta, deltaTime);
            Drive(0, pelvisDelta);
            bool upperChest = liveBones[UpperChest] != null;
            Drive(1, Quaternion.Slerp(pelvisDelta, chestDelta, upperChest ? .25f : .25f / .60f));
            Drive(2, Quaternion.Slerp(pelvisDelta, chestDelta, upperChest ? .60f : 1f));
            Drive(UpperChest, chestDelta);
            PoseHead(body);

            float maxArmRoll = ArmRollDegreesPerSecond * Mathf.Clamp(deltaTime, 0f, .05f);
            for (int i = 0; i < limbs.Length; i++) PoseLimb(body, i, now, maxArmRoll);
            // The target hierarchy is now complete. Its local rotations stay
            // valid as parents are filtered, including intervening unmapped bones.
            foreach (int i in driven)
            {
                var bone = liveBones[i];
                if (bone == null) continue;
                bone.localRotation = rotations[i].Filter(bone.localRotation, restingHz, deltaTime);
            }
        }

        void Drive(int slot, Quaternion delta)
        {
            if (liveBones[slot] != null) liveBones[slot].rotation = liveFacing * delta * liveBind[slot];
        }

        void PoseHead(SkeletonBody body)
        {
            Vector3 axis = chestDelta * headReference;
            if (!Direction(body, (int)JointType.Neck, (int)JointType.Head, out var current)) current = axis;
            Quaternion swing = Quaternion.FromToRotation(axis, current);
            float swingAngle = Quaternion.Angle(Quaternion.identity, swing);
            if (swingAngle > 45f) swing = Quaternion.Slerp(Quaternion.identity, swing, 45f / swingAngle);
            Quaternion fullSwing = swing * chestDelta;
            float twist = 0f;
            if (hasVisualOrientation)
                twist = Mathf.Clamp(Mathf.DeltaAngle(visualChestYaw, visualHeadYaw), -75f, 75f);
            else if (hasHeadOrientation && JointFrame(body, JointType.Head, out var head))
            {
                Quaternion residual = head * Quaternion.Inverse(headOrientationBind) * Quaternion.Inverse(fullSwing);
                twist = .35f * Mathf.Clamp(RetargetRotation.TwistDegrees(residual, current), -85f, 85f);
            }
            Quaternion neck = Quaternion.Slerp(Quaternion.identity, swing, .5f) * chestDelta;
            Vector3 neckAxis = neck * headReference;
            float neckShare = liveBones[NeckTwist] != null ? .25f : .5f;
            Drive(3, Quaternion.AngleAxis(twist * neckShare, neckAxis) * neck);
            // Tripo's twist helper and Head are siblings. An in-chain helper
            // also works because the head receives its absolute target last.
            Drive(NeckTwist, Quaternion.AngleAxis(twist * .75f, neckAxis) * neck);
            Drive(4, Quaternion.AngleAxis(twist, current) * fullSwing);
        }

        const float MaxFlex = 145f;
        const float ArmRollDegreesPerSecond = 720f;

        void PoseLimb(SkeletonBody body, int index, float now, float maxArmRoll)
        {
            Limb limb = limbs[index];
            bool arm = index < 2;
            Quaternion torso = liveFacing * (arm ? chestDelta : pelvisDelta);
            bool upperSeen = Direction(body, (int)limb.start, (int)limb.middle, out var upper);
            bool lowerSeen = Direction(body, (int)limb.middle, (int)limb.end, out var lower);
            bool measuredArmPlane = arm && lowerSeen;
            if (arm && upperSeen && body.Joint(limb.middle).status == 1)
                upper = BesideHand(body, limb.upper, upper);
            upper = liveFacing * upper;
            lower = liveFacing * lower;
            if (!arm && upperSeen)
            {
                if (lowerSeen) limb.hasMeasuredFlex = true;
                else if (!limb.hasMeasuredFlex) { lower = Vector3.down; lowerSeen = true; }
            }
            if (arm)
            {
                if (AimArm(body, index, torso, now, upperSeen, ref upper, ref lower))
                {
                    upperSeen = lowerSeen = true;
                    measuredArmPlane = false;
                }
                else if (upperSeen && lowerSeen && body.Joint(limb.middle).status == 2 &&
                         body.Joint(limb.end).status == 2) RememberBend(body, limb, torso);
                if (upperSeen) PoseClavicle(index, upper, torso);
            }
            if (!upperSeen) return;
            // Parallel transport the previous plane with the upper segment.
            // Near an antipode its own normal supplies the missing rotation axis.
            Vector3 previous = torso * limb.previousAim;
            Vector3 normal = torso * limb.previousNormal;
            if (Vector3.Dot(previous, upper) > -.999f)
                normal = Quaternion.FromToRotation(previous, upper) * normal;
            normal = Vector3.ProjectOnPlane(normal, upper).normalized;
            float planeWeight = 0f;
            if (lowerSeen)
            {
                Vector3 plane = Vector3.Cross(upper, lower);
                planeWeight = Mathf.InverseLerp(.07f, .30f, plane.magnitude);
                if (!arm)
                {
                    Vector3 preferred = Vector3.Cross(upper, torso * limb.restBend);
                    if (preferred.sqrMagnitude < .04f) preferred = normal;
                    if (Vector3.Dot(plane, preferred) < 0f) plane = -plane;
                }
                if (planeWeight > 0f)
                {
                    float turn = Vector3.SignedAngle(normal, plane, upper);
                    // Blend measured roll back after extension or occlusion. An
                    // optical IK solution already has a pole and a wrist target.
                    if (measuredArmPlane || limb.elbowFromWrist) turn = Mathf.Clamp(turn, -maxArmRoll, maxArmRoll);
                    normal = Quaternion.AngleAxis(planeWeight * turn, upper) * normal;
                }
                // Elbow flexion is observable even while its roll is catching up.
                float flex = arm ? Vector3.Angle(upper, lower) : Vector3.SignedAngle(upper, lower, normal);
                limb.flex = Mathf.Clamp(flex, 0f, MaxFlex);
            }
            Quaternion upperWorld = Quaternion.LookRotation(upper, normal) * limb.upperOffset;
            Quaternion prior = Quaternion.identity;
            if (!limb.elbowFromWrist && limb.hasSensorBind && planeWeight < 1f && JointFrame(body, limb.start, out var orientation))
            {
                Quaternion sdkWorld = liveFacing * orientation * Quaternion.Inverse(limb.sensorBind) * liveBind[limb.upper];
                float twist = RetargetRotation.TwistDegrees(sdkWorld * Quaternion.Inverse(upperWorld), upper);
                prior = Quaternion.AngleAxis(.2f * (1f - planeWeight) * Mathf.Clamp(twist, -85f, 85f), upper);
            }
            liveBones[limb.upper].rotation = prior * upperWorld;
            Vector3 hinge = prior * normal;
            // During elbow occlusion the endpoint is measured; twist about the
            // arm is not. Keep the wrist on target while transporting its roll.
            Quaternion lowerFrame = limb.elbowFromWrist
                ? Quaternion.FromToRotation(upper, lower) * Quaternion.LookRotation(upper, hinge)
                : Quaternion.LookRotation(Quaternion.AngleAxis(limb.flex, hinge) * upper, hinge);
            liveBones[limb.upper + 1].rotation = lowerFrame * limb.lowerOffset;
            // Do not feed the sensor prior back into the next sample's plane.
            limb.previousAim = Quaternion.Inverse(torso) * upper;
            limb.previousNormal = Quaternion.Inverse(torso) * normal;
        }

        void PoseClavicle(int side, Vector3 upper, Quaternion torso)
        {
            int slot = side == 0 ? LeftClavicle : RightClavicle;
            if (liveBones[slot] == null) return;
            Vector3 lateral = side == 0 ? -modelRight : modelRight;
            Vector3 relative = Quaternion.Inverse(torso) * upper;
            float elevation = Mathf.Asin(Mathf.Clamp(relative.y, -1f, 1f)) * Mathf.Rad2Deg;
            float forward = Mathf.Asin(Mathf.Clamp(Vector3.Dot(relative, modelDepth), -1f, 1f)) * Mathf.Rad2Deg;
            Quaternion lift = Quaternion.AngleAxis(Mathf.Clamp(.25f * elevation, -10f, 25f), Vector3.Cross(lateral, Vector3.up));
            Quaternion reach = Quaternion.AngleAxis(Mathf.Clamp(.25f * forward, 0f, 15f), Vector3.Cross(lateral, modelDepth));
            liveBones[slot].rotation = torso * reach * lift * liveBind[slot];
        }

        void RememberBend(SkeletonBody body, Limb limb, Quaternion torso)
        {
            Vector3 shoulder = receiver.ToWorldPosition(body.Joint(limb.start).position);
            Vector3 elbow = liveFacing * MapSensorOffset(receiver.ToWorldPosition(body.Joint(limb.middle).position) - shoulder);
            Vector3 span = liveFacing * MapSensorOffset(receiver.ToWorldPosition(body.Joint(limb.end).position) - shoulder);
            Vector3 pole = Vector3.ProjectOnPlane(elbow, span);
            if (span.sqrMagnitude > 1e-6f && pole.magnitude > .08f * elbow.magnitude)
                limb.pole = Quaternion.Inverse(torso) * pole.normalized;
        }

        bool MatchesPredictedWrist(HandEntry hand, int side, SkeletonBody body)
        {
            if (hand == null || !hand.DepthMatches(receiver.LatestFrame?.session, body.id)) return false;
            var previous = acceptedOpticalWrist[side];
            if (previous == hand) return true;
            JointType type = limbs[side].end;
            if (sidesSwapped) type = (JointType)mirroredJointType[(int)type];
            if (!receiver.TryPredictPosition(type, out var predicted))
            {
                // A continuing, depth-verified palm can outlast the SDK prediction horizon.
                // Scope the chain to this body and hand stream and use distinct arrival times.
                if (previous == null || previous.handSession != hand.handSession ||
                    !previous.DepthMatches(hand.wristBodySession, body.id)) return false;
                double elapsed = (hand.receivedTicks - previous.receivedTicks) /
                    (double)System.Diagnostics.Stopwatch.Frequency;
                if (elapsed <= 0 || elapsed > .15) return false;
                predicted = previous.Wrist;
            }
            if ((hand.Wrist - predicted).sqrMagnitude >= 180f * 180f) return false;
            acceptedOpticalWrist[side] = hand;
            return true;
        }

        bool OpticalWrist(SkeletonBody body, int side, bool requireDepth, out Vector3 target, out bool measured)
        {
            target = Vector3.zero; measured = false;
            if (handReceiver == null || !handReceiver.IsReceiving || handReceiver.AgeSeconds > .15) return false;
            foreach (var hand in handReceiver.LatestFrame.hands)
            {
                if (hand.IsLeft != (side == 0) || !hand.HasWrist || hand.held) continue;
                if ((requireDepth || hand.wristDepthMeasured) && !MatchesPredictedWrist(hand, side, body)) continue;
                target = hand.Wrist;
                measured = hand.wristDepthMeasured;
                return true;
            }
            return false;
        }

        bool AimArm(SkeletonBody body, int side, Quaternion torso, float now, bool elbowSeen,
            ref Vector3 upper, ref Vector3 lower)
        {
            Limb limb = limbs[side];
            limb.elbowFromWrist = false;
            var shoulder = body.Joint(limb.start);
            var wrist = body.Joint(limb.end);
            int wristStatus = wrist?.status ?? 0;
            if (shoulder == null || shoulder.status == 0 || now - lastBodyAt > .45f) return false;

            Vector3 target;
            bool sdkWrist = wristStatus == 2, measured = sdkWrist;
            bool elbowTracked = elbowSeen && body.Joint(limb.middle).status == 2;
            if (sdkWrist)
            {
                if (shoulder.status != 2) return false;
                target = wrist.position;
                if (target.z < 200f || target.z > 8000f || shoulder.position.z < 200f || shoulder.position.z > 8000f)
                    return false;
            }
            else
            {
                if (!OpticalWrist(body, side, wristStatus == 1, out target, out measured)) return false;
            }
            Vector3 delta = target - shoulder.position; // Sensor millimetres; negative Z is towards the lens.
            Vector3 span = liveFacing * MapSensorOffset(receiver.ToWorldPosition(target) -
                receiver.ToWorldPosition(shoulder.position)) * limb.scale;
            float a = limb.upperLength, b = limb.lowerLength, distance = span.magnitude;
            if (distance < .0001f || a <= .001f || b <= .001f) return false;
            if (sdkWrist && distance > 1.3f * (a + b)) return false;
            if (sdkWrist && elbowTracked)
            {
                // During a straight forward punch toward the lens, the forearm/fist occludes the elbow
                // and the SDK biases elbow depth toward the torso even while reporting status == 2.
                // Override with wrist-driven IK only when that bias shortens forward punch reach by > 6%.
                float rawLen = delta.magnitude;
                bool forwardPunch = rawLen > 1f && -delta.z >= .62f * rawLen && distance >= .68f * (a + b);
                float posedReach = (upper * a + lower * b).magnitude;
                if (!forwardPunch || posedReach >= Mathf.Min(distance, a + b) * .94f) return false;
            }
            else if (elbowSeen)
            {
                Vector3 toWrist = span - upper * a;
                // A low-confidence elbow can still be the previous dangling elbow.
                // Discard it only if a measured forward reach makes that forearm length impossible.
                float rawDistance = delta.magnitude;
                bool inconsistent = measured && shoulder.status == 2 && body.Joint(limb.middle).status == 1 &&
                    -delta.z >= .75f * rawDistance && Mathf.Abs(delta.y) <= .35f * rawDistance &&
                    distance >= .35f * (a + b) && Mathf.Abs(toWrist.magnitude - b) > .2f * b;
                if (!inconsistent)
                {
                    if (sdkWrist || toWrist.sqrMagnitude < 1e-8f) return false;
                    lower = toWrist.normalized;
                    return true;
                }
            }
            Vector3 axis = span / distance;
            float shortest = Mathf.Sqrt(a * a + b * b + 2f * a * b * Mathf.Cos(MaxFlex * Mathf.Deg2Rad));
            float reach = Mathf.Clamp(distance, shortest, a + b);
            Vector3 pole = Vector3.ProjectOnPlane(torso * limb.pole, axis);
            // A near-parallel pole changes sign with millimetres of wrist noise.
            if (pole.sqrMagnitude < .04f) pole = Vector3.Cross(axis, torso * limb.previousNormal);
            if (pole.sqrMagnitude < .04f) pole = Vector3.ProjectOnPlane(torso * limb.previousAim, axis);
            Vector3 elbow = HumanoidLimbIK.BendOffset(axis, reach, pole, a, b);
            upper = elbow.normalized;
            lower = (axis * reach - elbow).normalized;
            limb.elbowFromWrist = measured;
            return true;
        }
    }
}
