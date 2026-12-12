using System;
using UnityEngine;

namespace AstraUnity
{
    /// <summary>Merge a camera's original and RGB observations into a single body timeline.</summary>
    public sealed class RgbBodyFusion
    {
        const double HandoffSeconds = .18;
        static readonly float[] NoObservedRotation = new float[9];
        SkeletonFrame lastRgb;
        SkeletonBody lastBody, from;
        double lastSeen, switchedAt;
        int pendingNativeId, nativeRun;
        bool swapFrom;
        public bool SourceChanged { get; private set; }

        public void Reset()
        {
            lastRgb = null;
            lastBody = from = null;
            nativeRun = 0;
        }

        public SkeletonBody Select(SkeletonFrame sdk, SkeletonFrame rgb, double now, out bool observe)
        {
            observe = true;
            SourceChanged = false;
            var native = sdk.bodies.Length > 0 ? sdk.bodies[0] : null;
            var optical = Matches(sdk, rgb) ? rgb.bodies[0] : null;
            // A claimed body with no usable torso cannot drive or calibrate an avatar.
            // Keep native observations during a blink until validated optical evidence arrives.
            bool recovering = lastBody != null && lastBody.rgbRecovered && now - lastSeen <= .4;
            if (native != null && (optical != null || recovering) && !UsableNativeTorso(native)) native = null;
            // One blink of the old SDK must not reset a stable RGB track or select a bystander.
            if (native == null) nativeRun = 0;
            else if (recovering)
            {
                nativeRun = pendingNativeId == native.id ? nativeRun + 1 : 1;
                pendingNativeId = native.id;
                if (nativeRun < 3) native = null;
            }
            var current = native ?? optical;
            if (current == null) return null;
            if (native == null)
            {
                if (rgb == lastRgb)
                {
                    observe = false;
                    return lastBody != null && lastBody.rgbRecovered ? lastBody : null;
                }
                lastRgb = rgb;
            }
            if (lastBody != null && lastBody.rgbRecovered != current.rgbRecovered)
            {
                SourceChanged = true;
                var prior = lastBody.Joint(JointType.BaseSpine);
                var hip = current.Joint(JointType.BaseSpine);
                from = now - lastSeen < .4 && prior != null && hip != null && prior.status > 0 && hip.status > 0 &&
                    (prior.position - hip.position).sqrMagnitude < 600f * 600f ? lastBody : null;
                switchedAt = now;
                var oldLeft = lastBody.Joint(JointType.LeftShoulder);
                var oldRight = lastBody.Joint(JointType.RightShoulder);
                var left = current.Joint(JointType.LeftShoulder);
                var right = current.Joint(JointType.RightShoulder);
                swapFrom = oldLeft?.status > 0 && oldRight?.status > 0 && left?.status > 0 && right?.status > 0 &&
                    Vector3.Dot(oldRight.position - oldLeft.position, right.position - left.position) < 0;
            }
            float fraction = Mathf.Clamp01((float)((now - switchedAt) / HandoffSeconds));
            if (from != null && fraction < 1f)
            {
                var blended = new SkeletonJoint[current.joints.Length];
                for (int i = 0; i < blended.Length; i++)
                {
                    var joint = current.joints[i];
                    var old = from.Joint((JointType)(swapFrom ? OtherSide(joint.type) : joint.type));
                    if (joint.status == 0 || old == null || old.status == 0)
                    {
                        blended[i] = joint;
                        continue;
                    }
                    blended[i] = new SkeletonJoint { type = joint.type, status = 1, orientation = NoObservedRotation, depth = joint.depth,
                        position = Vector3.Lerp(old.position, joint.position, fraction) };
                }
                current = new SkeletonBody { id = current.id, status = current.status,
                    rgbRecovered = current.rgbRecovered, rootDepthMeasured = current.rootDepthMeasured, joints = blended };
            }
            else from = null;
            lastBody = current;
            lastSeen = now;
            return current;
        }

        static int OtherSide(int joint)
        {
            if ((joint >= 2 && joint <= 4) || (joint >= 10 && joint <= 12)) return joint + 3;
            if ((joint >= 5 && joint <= 7) || (joint >= 13 && joint <= 15)) return joint - 3;
            return joint == 16 ? 17 : joint == 17 ? 16 : joint;
        }

        static readonly JointType[] Torso = { JointType.ShoulderSpine, JointType.LeftShoulder,
            JointType.RightShoulder, JointType.MidSpine, JointType.BaseSpine, JointType.LeftHip, JointType.RightHip };

        public static bool UsableNativeTorso(SkeletonBody body)
        {
            if (body == null || !body.IsTracked) return false;
            bool Visible(SkeletonJoint j) => j != null && j.status > 0 && j.position.z > 250 &&
                j.position.z < 8000 && float.IsFinite(j.position.sqrMagnitude);
            var chest = body.Joint(JointType.ShoulderSpine);
            var hip = body.Joint(JointType.BaseSpine);
            if (!Visible(chest) || !Visible(hip)) return false;
            float trunk = Vector3.Distance(chest.position, hip.position);
            if (trunk < 140 || trunk > 900) return false;
            int reliable = 0;
            foreach (JointType type in Torso)
            {
                var joint = body.Joint(type);
                if (Visible(joint) && joint.status == 2) reliable++;
            }
            if (reliable < 2) return false;
            var left = body.Joint(JointType.LeftShoulder);
            var right = body.Joint(JointType.RightShoulder);
            if (Visible(left) && Visible(right))
            {
                float span = Vector3.Distance(left.position, right.position);
                return span >= 105 && span <= 680;
            }
            var side = Visible(left) ? left : right;
            if (!Visible(side)) return false;
            float offset = Vector3.Distance(chest.position, side.position);
            return offset >= 45 && offset <= 360;
        }

        static bool Matches(SkeletonFrame sdk, SkeletonFrame rgb)
        {
            return rgb != null && !sdk.simulated && !rgb.simulated && rgb.session == sdk.session &&
                rgb.sequence <= sdk.sequence && rgb.timestampMs <= sdk.timestampMs &&
                sdk.timestampMs - rgb.timestampMs <= 180 && rgb.bodies.Length == 1 &&
                rgb.bodies[0].IsTracked && rgb.bodies[0].rgbRecovered;
        }
    }
}
