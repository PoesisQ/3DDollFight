using System;
using UnityEngine;

namespace AstraUnity
{
    [Serializable]
    public sealed class PoseRayJoint
    {
        public int type;
        // Sensor coordinates in mm at z=1500 mm, then lateral mm per mm of depth.
        public float x, y, dx, dy;
        public float depthMm;
    }

    [Serializable]
    public sealed class PoseRayFrame
    {
        public string bodySession;
        public int bodyId;
        public long bodySequence, bodyTimestampMs;
        public long rangeStampMs;
        public int rangeSkewMs;
        public PoseRayJoint[] joints;
        static readonly float[] NoOrientation = new float[9];

        public bool IsValid()
        {
            if (string.IsNullOrEmpty(bodySession) || bodySession.Length > 128 || bodyId < 1 ||
                bodyId > 255 || bodySequence < 0 || bodyTimestampMs < 0 ||
                joints == null || joints.Length == 0 || joints.Length > 6) return false;
            int seen = 0;
            foreach (var joint in joints)
            {
                if (joint == null || (joint.type != (int)JointType.LeftElbow && joint.type != (int)JointType.RightElbow &&
                    joint.type != (int)JointType.LeftKnee && joint.type != (int)JointType.RightKnee &&
                    joint.type != (int)JointType.LeftFoot && joint.type != (int)JointType.RightFoot)) return false;
                int bit = 1 << joint.type;
                if ((seen & bit) != 0 || !float.IsFinite(joint.x) || !float.IsFinite(joint.y) ||
                    !float.IsFinite(joint.dx) || !float.IsFinite(joint.dy)) return false;
                if (joint.depthMm != 0 && (!float.IsFinite(joint.depthMm) || joint.depthMm <= 250 ||
                    joint.depthMm >= 8000 || joint.type < (int)JointType.LeftKnee || rangeStampMs <= 0 ||
                    rangeSkewMs < 0 || rangeSkewMs > 45)) return false;
                seen |= bit;
            }
            return true;
        }

        public bool Matches(SkeletonFrame frame, int id) =>
            frame.session == bodySession && id == bodyId && frame.sequence >= bodySequence &&
            frame.timestampMs >= bodyTimestampMs && frame.timestampMs - bodyTimestampMs <= 100;

        public void ApplyLegDepth(SkeletonFrame frame, SkeletonBody body, ref long lastRangeStamp,
            LegRangeHistory history = null)
        {
            if (rangeStampMs <= lastRangeStamp || body == null || body.rgbRecovered ||
                !Matches(frame, body.id) || frame.timestampMs - bodyTimestampMs + rangeSkewMs > 65 ||
                !RgbBodyFusion.UsableNativeTorso(body)) return;
            lastRangeStamp = rangeStampMs;
            // Resolve the parent first even when the sender lists the ankle first.
            for (int bone = 0; bone < 2; bone++)
                foreach (var ray in joints)
                {
                    int kind = ray.type;
                    if (ray.depthMm <= 0 || (kind != (int)JointType.LeftKnee + bone &&
                        kind != (int)JointType.RightKnee + bone)) continue;
                    var joint = body.Joint((JointType)kind);
                    var parent = body.Joint((JointType)(kind - 1));
                    if (joint == null || parent?.status != 2) continue;
                    float dz = ray.depthMm - 1500;
                    Vector3 point = new Vector3(ray.x + dz * ray.dx, ray.y + dz * ray.dy, ray.depthMm);
                    float length = Vector3.Distance(point, parent.position);
                    if (!float.IsFinite(length) || length < 165 || length > 690) continue;
                    int other = kind < (int)JointType.RightHip ? kind + 3 : kind - 3;
                    var otherEnd = body.Joint((JointType)other);
                    var otherStart = body.Joint((JointType)(other - 1));
                    if (otherEnd?.status == 2 && otherStart?.status == 2)
                    {
                        float reference = Vector3.Distance(otherEnd.position, otherStart.position);
                        if (Mathf.Abs(length - reference) > .24f * reference) continue;
                    }
                    if (joint.status == 2)
                    {
                        float error = Vector3.Distance(joint.position, point);
                        if (error <= Mathf.Min(85f, .18f * length))
                        {
                            joint.rangeVerified = bone == 1 && otherEnd?.status == 2 &&
                                joint.position.y - otherEnd.position.y >= .2f * length;
                            history?.Forget(kind);
                            continue;
                        }
                        if (history == null || otherEnd?.status != 2 || otherStart?.status != 2 ||
                            error < Mathf.Max(130f, .30f * length) ||
                            Vector3.Distance(point, otherEnd.position) < .25f * length ||
                            !history.Confirm(joint, this, frame.timestampMs, point, parent.position,
                                body.Joint(JointType.BaseSpine).position)) continue;
                        joint.rangeCorrected = true;
                    }
                    joint.position = point;
                    joint.status = 2;
                    joint.rangeVerified = true;
                    joint.orientation = NoOrientation;
                    joint.screen = joint.depth = null;
                }
        }
    }

    // Each camera keeps its own evidence. A second colour/depth exposure must support
    // the same side of the discrepancy before it can overrule a tracked SDK joint.
    public sealed class LegRangeHistory
    {
        struct Evidence
        {
            public long rangeTime, bodyTime, sequence;
            public Vector3 measured, rejected;
            public Vector3 parent, pelvis;
            public bool confirmed;
        }

        readonly Evidence[] evidence = new Evidence[19];
        static readonly JointType[] LegJoints = { JointType.LeftKnee, JointType.LeftFoot, JointType.RightKnee, JointType.RightFoot };
        string session;
        int bodyId;

        public void Select(string currentSession, int currentId)
        {
            if (session == currentSession && bodyId == currentId) return;
            Array.Clear(evidence, 0, evidence.Length);
            session = currentSession;
            bodyId = currentId;
        }

        internal void Forget(int kind) => evidence[kind] = default;

        internal bool Confirm(SkeletonJoint joint, PoseRayFrame rays, long frameTime, Vector3 point, Vector3 parent, Vector3 pelvis)
        {
            Select(rays.bodySession, rays.bodyId);
            ref Evidence last = ref evidence[joint.type];
            Vector3 measured = point - parent, rejected = joint.position - parent;
            long gap = rays.rangeStampMs - last.rangeTime;
            if (last.rangeTime > 0 && (gap <= 0 || rays.bodySequence <= last.sequence ||
                rays.bodyTimestampMs <= last.bodyTime)) return false;
            bool same = last.rangeTime > 0 && gap <= 140 && rays.bodyTimestampMs - last.bodyTime <= 140 &&
                Vector3.Distance(measured, last.measured) <= 45f + 3.5f * gap &&
                Vector3.Dot((measured - rejected).normalized, (last.measured - last.rejected).normalized) > .65f;
            if (same)
            {
                joint.previousRangeAgeMs = frameTime - last.bodyTime;
                joint.previousRangePoint = last.parent + last.measured;
                joint.previousRejectedPoint = last.parent + last.rejected;
            }
            last = new Evidence { rangeTime = rays.rangeStampMs, bodyTime = rays.bodyTimestampMs,
                sequence = rays.bodySequence, parent = parent, pelvis = pelvis,
                measured = measured, rejected = rejected, confirmed = same };
            return same;
        }

        public void RejectRepeatedPositions(SkeletonFrame frame, SkeletonBody body)
        {
            if (frame.session != session || body?.id != bodyId || body.rgbRecovered) return;
            var pelvis = body.Joint(JointType.BaseSpine);
            if (pelvis == null || pelvis.status == 0) return;
            foreach (var type in LegJoints)
            {
                var last = evidence[(int)type];
                if (!last.confirmed || frame.timestampMs < last.bodyTime || frame.timestampMs - last.bodyTime > 110) continue;
                var joint = body.Joint(type);
                if (joint == null || joint.status == 0 || joint.rangeVerified) continue;
                // The knee itself may have returned to its rejected SDK pose. Carry the
                // last measured segment origin with the pelvis when checking the foot.
                Vector3 offset = joint.position - (last.parent + pelvis.position - last.pelvis);
                if (Vector3.Distance(offset, last.rejected) + 100f < Vector3.Distance(offset, last.measured))
                {
                    // No new depth exposure. Mark the contradicted branch missing so the
                    // predictor bridges this packet without learning the rejected point.
                    joint.status = 0;
                }
            }
        }
    }
}
