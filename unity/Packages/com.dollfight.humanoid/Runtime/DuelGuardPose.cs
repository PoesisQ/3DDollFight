using UnityEngine;

namespace DollFight
{
    public static class DuelGuardPose
    {
        public static bool IsRaised(Vector3 facing, Vector3 leftShoulder, Vector3 leftElbow, Vector3 leftWrist,
            Vector3 rightShoulder, Vector3 rightElbow, Vector3 rightWrist)
        {
            Vector3 across = Vector3.ProjectOnPlane(rightShoulder - leftShoulder, Vector3.up);
            float width = across.magnitude;
            if (width < .12f) return false;
            across /= width;
            Vector3 forward = Vector3.Cross(across, Vector3.up);
            if (Vector3.Dot(forward, facing) < 0) forward = -forward;
            Vector3 chest = (leftShoulder + rightShoulder) * .5f;

            return IsRaisedArm(leftShoulder, leftElbow, leftWrist) &&
                   IsRaisedArm(rightShoulder, rightElbow, rightWrist);

            bool IsRaisedArm(Vector3 shoulder, Vector3 elbow, Vector3 wrist)
            {
                float reach = Vector3.Distance(shoulder, elbow) + Vector3.Distance(elbow, wrist);
                if (reach < .22f || Vector3.Distance(shoulder, wrist) > reach * .91f) return false;
                Vector3 relative = wrist - chest;
                float depth = Vector3.Dot(relative, forward);
                float rise = wrist.y - elbow.y;
                float inward = Vector3.Dot(wrist - shoulder, across) * Mathf.Sign(Vector3.Dot(chest - shoulder, across));
                // An upright forearm or one folded across the chest. The elbow
                // bend and forward depth exclude hanging arms and extended punches.
                return (rise > reach * .12f || (inward > width * .46f && rise > -reach * .09f)) &&
                       depth > reach * .06f && depth < reach * .80f &&
                       relative.y > -reach * .48f && relative.y < reach * .75f &&
                       Mathf.Abs(Vector3.Dot(relative, across)) < width * .96f;
            }
        }
    }
}
