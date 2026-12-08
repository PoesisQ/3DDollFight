using System;

namespace AstraUnity
{
    [Serializable]
    public sealed class PoseRayJoint
    {
        public int type;
        // Sensor coordinates in mm at z=1500 mm, then lateral mm per mm of depth.
        public float x, y, dx, dy;
    }

    [Serializable]
    public sealed class PoseRayFrame
    {
        public string bodySession;
        public int bodyId;
        public long bodySequence, bodyTimestampMs;
        public PoseRayJoint[] joints;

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
                seen |= bit;
            }
            return true;
        }

        public bool Matches(SkeletonFrame frame, int id) =>
            frame.session == bodySession && id == bodyId && frame.sequence >= bodySequence &&
            frame.timestampMs >= bodyTimestampMs && frame.timestampMs - bodyTimestampMs <= 100;
    }
}
