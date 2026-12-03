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
        readonly Quaternion[] liveBind = new Quaternion[23], filteredLocal = new Quaternion[23];
        Quaternion pelvisReference, chestReference, pelvisDelta, chestDelta;
        Vector3 headReference;
        float legScale = 1f;

        sealed class Limb
        {
            public readonly int upper;
            public readonly JointType start, middle, end;
            public Quaternion upperOffset, lowerOffset, sensorBind;
            public bool hasSensorBind, hasMeasuredFlex;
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

        void BindLiveSkeleton(SkeletonBody body, bool tPose)
        {
            System.Array.Copy(actor.Bones, liveBones, actor.Bones.Length);
            liveBones[UpperChest] = actor.UpperChest;
            liveBones[LeftClavicle] = actor.LeftClavicle;
            liveBones[RightClavicle] = actor.RightClavicle;
            liveBones[NeckTwist] = actor.NeckTwist;
            foreach (int i in driven)
            {
                if (liveBones[i] == null) continue;
                liveBind[i] = liveBones[i].rotation;
                filteredLocal[i] = liveBones[i].localRotation;
            }
            Quaternion neutral = Quaternion.LookRotation(modelDepth, Vector3.up);
            if (!tPose || !TorsoFrame(body, true, out pelvisReference)) pelvisReference = neutral;
            if (!tPose || !TorsoFrame(body, false, out chestReference)) chestReference = neutral;
            pelvisDelta = chestDelta = Quaternion.identity;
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
            if (!Direction(body, pelvis ? (int)JointType.LeftHip : (int)JointType.LeftShoulder,
                    pelvis ? (int)JointType.RightHip : (int)JointType.RightShoulder, out var right) ||
                !Direction(body, pelvis ? (int)JointType.BaseSpine : (int)JointType.MidSpine,
                    pelvis ? (int)JointType.MidSpine : (int)JointType.ShoulderSpine, out var up)) return false;
            Vector3 forward = Vector3.Cross(right, up);
            return forward.sqrMagnitude > .01f && RetargetRotation.TryFrame(forward, up, out frame);
        }

        Quaternion TorsoDelta(SkeletonBody body, bool pelvis, Quaternion reference, Quaternion previous)
        {
            if (TorsoFrame(body, pelvis, out var frame)) return frame * Quaternion.Inverse(reference);
            // A desk can hide both hips while the lower spine still measures lean.
            // Keep the last heading and fit the surviving vertical segment.
            if (!Direction(body, pelvis ? (int)JointType.BaseSpine : (int)JointType.MidSpine,
                    pelvis ? (int)JointType.MidSpine : (int)JointType.ShoulderSpine, out var up)) return previous;
            Vector3 right = previous * (reference * Vector3.right);
            return RetargetRotation.TryFrame(Vector3.Cross(right, up), up, out frame)
                ? frame * Quaternion.Inverse(reference) : previous;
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

        void PoseLiveSkeleton(SkeletonBody body, Quaternion facing, float t, float now, float deltaTime)
        {
            var parent = liveBones[0].parent.rotation;
            filteredLocal[0] = Quaternion.Inverse(parent) * facing * Quaternion.Inverse(liveFacing) * parent * filteredLocal[0];
            liveFacing = facing;
            foreach (int i in driven)
                if (liveBones[i] != null) liveBones[i].localRotation = filteredLocal[i];

            pelvisDelta = TorsoDelta(body, true, pelvisReference, pelvisDelta);
            chestDelta = TorsoDelta(body, false, chestReference, chestDelta);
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
                filteredLocal[i] = Quaternion.Slerp(filteredLocal[i], bone.localRotation, t);
                bone.localRotation = filteredLocal[i];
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
            if (hasHeadOrientation && JointFrame(body, JointType.Head, out var head))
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
                if (upperSeen) PoseClavicle(index, upper, torso);
                if (body.Joint(limb.end)?.status > 0)
                {
                    wristMissingSince[index] = -1f;
                    if (upperSeen && lowerSeen) RememberBend(body, limb, torso);
                }
                else
                {
                    if (wristMissingSince[index] < 0f) wristMissingSince[index] = now;
                    if (now - lastBodyAt <= .3f && now - wristMissingSince[index] >= .15f &&
                        AimArm(body, index, torso, upperSeen, ref upper, ref lower))
                    {
                        if (!upperSeen) PoseClavicle(index, upper, torso);
                        upperSeen = lowerSeen = true;
                    }
                }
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
                    if (measuredArmPlane) turn = Mathf.Clamp(turn, -maxArmRoll, maxArmRoll);
                    normal = Quaternion.AngleAxis(planeWeight * turn, upper) * normal;
                }
                // Elbow flexion is observable even while its roll is catching up.
                float flex = arm ? Vector3.Angle(upper, lower) : Vector3.SignedAngle(upper, lower, normal);
                limb.flex = Mathf.Clamp(flex, 0f, MaxFlex);
            }
            Quaternion upperWorld = Quaternion.LookRotation(upper, normal) * limb.upperOffset;
            Quaternion prior = Quaternion.identity;
            if (limb.hasSensorBind && planeWeight < 1f && JointFrame(body, limb.start, out var orientation))
            {
                Quaternion sdkWorld = liveFacing * orientation * Quaternion.Inverse(limb.sensorBind) * liveBind[limb.upper];
                float twist = RetargetRotation.TwistDegrees(sdkWorld * Quaternion.Inverse(upperWorld), upper);
                prior = Quaternion.AngleAxis(.2f * (1f - planeWeight) * Mathf.Clamp(twist, -85f, 85f), upper);
            }
            liveBones[limb.upper].rotation = prior * upperWorld;
            Vector3 hinge = prior * normal;
            Vector3 constrained = Quaternion.AngleAxis(limb.flex, hinge) * upper;
            liveBones[limb.upper + 1].rotation = Quaternion.LookRotation(constrained, hinge) * limb.lowerOffset;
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

        bool AimArm(SkeletonBody body, int side, Quaternion torso, bool elbowSeen, ref Vector3 upper, ref Vector3 lower)
        {
            var limb = limbs[side];
            var shoulder = body.Joint(limb.start);
            if (shoulder == null || shoulder.status == 0 || handReceiver == null || !handReceiver.IsReceiving) return false;
            var hands = handReceiver.LatestFrame.hands;
            foreach (var hand in hands)
            {
                if (hand.IsLeft != (side == 0) || !hand.HasWrist || hand.held) continue;
                Vector3 span = liveFacing * MapSensorOffset(receiver.ToWorldPosition(hand.Wrist) -
                    receiver.ToWorldPosition(shoulder.position)) * limb.scale;
                float a = limb.upperLength, b = limb.lowerLength;
                if (span.sqrMagnitude < 1e-8f || a <= .001f || b <= .001f) return false;
                if (elbowSeen)
                {
                    lower = (span - upper * a).normalized;
                    return lower.sqrMagnitude > .5f;
                }
                Vector3 axis = span.normalized;
                float shortest = Mathf.Sqrt(a * a + b * b + 2f * a * b * Mathf.Cos(MaxFlex * Mathf.Deg2Rad));
                float reach = Mathf.Clamp(span.magnitude, shortest, a + b);
                Vector3 pole = Vector3.ProjectOnPlane(torso * limb.pole, axis).normalized;
                if (pole.sqrMagnitude < .5f) pole = Vector3.Cross(axis, torso * limb.previousNormal).normalized;
                if (pole.sqrMagnitude < .5f) pole = Vector3.ProjectOnPlane(torso * limb.previousAim, axis).normalized;
                Vector3 elbow = HumanoidLimbIK.BendOffset(axis, reach, pole, a, b);
                upper = elbow.normalized;
                lower = (axis * reach - elbow).normalized;
                return true;
            }
            return false;
        }
    }
}
