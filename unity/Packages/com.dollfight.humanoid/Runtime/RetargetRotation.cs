using UnityEngine;

namespace DollFight
{
    public static class RetargetRotation
    {
        public static bool TryFrame(Vector3 forward, Vector3 up, out Quaternion frame)
        {
            frame = Quaternion.identity;
            if (forward.sqrMagnitude < 1e-8f || up.sqrMagnitude < 1e-8f) return false;
            forward.Normalize();
            up = Vector3.ProjectOnPlane(up.normalized, forward);
            if (up.sqrMagnitude < .0025f) return false;
            frame = Quaternion.LookRotation(forward, up);
            return true;
        }

        // q = swing * twist. Project the quaternion's vector part onto the
        // unit axis in the same space as q. A 180-degree pure swing has no
        // observable twist, so keep the caller's previous value there.
        public static float TwistDegrees(Quaternion q, Vector3 axis, float previous = 0f)
        {
            float along = q.x * axis.x + q.y * axis.y + q.z * axis.z;
            if (along * along + q.w * q.w < 1e-8f) return previous;
            float angle = 2f * Mathf.Atan2(along, q.w) * Mathf.Rad2Deg;
            return previous + Mathf.DeltaAngle(previous, angle);
        }
    }
}
