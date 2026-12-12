using System;
using UnityEngine;

namespace AstraUnity
{
    /// <summary>
    /// One hand from a ``dollfight-hands-*`` datagram.
    ///
    /// Version 4 adds where the wrist is, in the sensor's millimetres. The 21
    /// joints live *inside* the hand frame, so they cannot say where the hand
    /// sits in the room; the body tracker answers that, and it drops both wrists
    /// for as long as the hands are held in front of the chest. Without this
    /// field the arm had nothing to aim at and froze mid-pose while the fingers
    /// kept moving.
    ///
    /// Version 3 carries the hand skeleton plus the hand's own axes. They supply
    /// the turn around the forearm that the joints cannot, so a raised palm does
    /// not render edge-on; ``basis`` is what drives the wrist in three degrees of
    /// freedom. ``curls`` is kept so version 1 senders still drive the fingers.
    /// </summary>
    [Serializable]
    public sealed class HandEntry
    {
        public const int JointCount = 21;
        public const int CoordinateCount = JointCount * 3;
        public const int CurlCount = 15;
        public const int AxisCount = 9;

        public string side;
        public float confidence;
        public string gesture;
        /// <summary>The sender repeated a previous observation during a tracking gap.</summary>
        public bool held;
        public float scaleMm;
        public float[] joints;
        public float[] curls;
        public float[] basis;
        /// <summary>Wrist position in sensor millimetres: x right, y up, z into the scene.</summary>
        public float[] wrist;
        public bool wristDepthMeasured;
        public int wristBodyId;
        public string wristBodySession;
        [NonSerialized] internal long receivedTicks;
        [NonSerialized] internal string handSession;

        public bool DepthMatches(string session, int bodyId) =>
            wristDepthMeasured && !held && bodyId > 0 && wristBodyId == bodyId &&
            !string.IsNullOrEmpty(session) && session == wristBodySession && HasWrist;

        public bool IsLeft { get { return side == "Left"; } }

        public bool HasSkeleton { get { return joints != null && joints.Length == CoordinateCount; } }

        public bool HasBasis { get { return basis != null && basis.Length == AxisCount; } }

        public bool HasWrist
        {
            get
            {
                if (wrist == null || wrist.Length != 3) return false;
                foreach (float value in wrist) if (!Finite(value)) return false;
                return wrist[2] > 200f && wrist[2] < 8000f;
            }
        }

        /// <summary>
        /// How closed the fingers are: 0 open, 1 a fist, -1 when the packet
        /// carries no curl. The live recognizer uses it for attack and defense
        /// permissions. Wrist aiming also uses it to account for how much a
        /// closed hand hides the palm the frame is fitted from.
        /// </summary>
        public float Grip
        {
            get
            {
                if (curls == null || curls.Length == 0) return -1f;
                float sum = 0f;
                int count = 0;
                foreach (float curl in curls)
                {
                    if (curl < 0f || curl > 1.5f) continue;
                    sum += curl;
                    count++;
                }
                return count == 0 ? -1f : sum / count;
            }
        }

        public Vector3 Wrist { get { return HasWrist ? new Vector3(wrist[0], wrist[1], wrist[2]) : Vector3.zero; } }

        /// <summary>Wrist -> middle knuckle, the axis the fingers extend along.</summary>
        public Vector3 BaseY { get { return HasBasis ? new Vector3(basis[3], basis[4], basis[5]) : Vector3.up; } }

        /// <summary>Across the palm, index knuckle towards the little finger.</summary>
        public Vector3 BaseX { get { return HasBasis ? new Vector3(basis[0], basis[1], basis[2]) : Vector3.right; } }

        /// <summary>
        /// x cross y, the axis the wrist is aimed by: the palm normal on a right
        /// hand, the back of the hand on a left hand. That asymmetry is not a
        /// bug and must not be "fixed" per side - the avatar's frame is built the
        /// same way from its own little/index knuckles, so the two agree. What
        /// has to be right is its sign in depth, which is why the sender derives
        /// that from the 2D landmarks rather than from continuity.
        /// </summary>
        public Vector3 BaseZ { get { return HasBasis ? new Vector3(basis[6], basis[7], basis[8]) : Vector3.forward; } }

        // Local landmarks are in palm lengths. Use the wrist and all four MCPs
        // for the palm centre; scaleMm shrinks when the palm turns edge-on.
        public bool TryOpenPalm(float palmLength, out Vector3 offset, out Vector3 normal)
        {
            offset = normal = Vector3.zero;
            if (held || confidence < .5f || !HasSkeleton || !HasBasis ||
                Vector3.Dot(Vector3.Cross(BaseX, BaseY), BaseZ) < .85f) return false;
            Vector3 wristJoint = Landmark(0), knuckles = Vector3.zero;
            int extended = 0;
            for (int finger = 1; finger <= 4; finger++)
            {
                int mcp = 1 + 4 * finger;
                knuckles += Landmark(mcp) - wristJoint;
                bool straight = curls != null && curls.Length == CurlCount
                    ? (curls[finger * 3] + curls[finger * 3 + 1] + curls[finger * 3 + 2]) / 3 <= .42f
                    : Landmark(mcp + 3).y - Landmark(mcp).y > .42f;
                if (straight) extended++;
            }
            if (extended < 3) return false;
            Vector3 local = knuckles * (.125f * palmLength);
            offset = BaseX * local.x + BaseY * local.y + BaseZ * local.z;
            normal = IsLeft ? -BaseZ : BaseZ;
            // wire_axes uses -image.z. Sensor wrist positions use +depth.
            offset.z = -offset.z;
            normal.z = -normal.z;
            return true;
        }

        Vector3 Landmark(int index) =>
            new Vector3(joints[3 * index], joints[3 * index + 1], joints[3 * index + 2]);

        public bool IsValid(int version)
        {
            if (side != "Left" && side != "Right") return false;
            if (!Finite(confidence) || confidence < 0f || confidence > 1f) return false;
            if (version >= 2)
            {
                if (!HasSkeleton) return false;
                // ScaleMm is diagnostic only: it comes from MediaPipe's world
                // landmarks, which shrink to a third of their true value once
                // the palm turns away from the camera. The joints above are
                // rebuilt from the 2D landmarks, so this only has to catch
                // nonsense rather than measure the hand.
                if (!Finite(scaleMm) || scaleMm < 12f || scaleMm > 250f) return false;
                foreach (float value in joints)
                    if (!Finite(value) || value < -2.5f || value > 2.5f) return false;
            }
            if (version >= 3)
            {
                if (!HasBasis) return false;
                foreach (float value in basis)
                    if (!Finite(value) || value < -1.0001f || value > 1.0001f) return false;
            }
            if (curls == null) return version >= 2;
            if (curls.Length != CurlCount) return false;
            foreach (float value in curls)
                if (!Finite(value) || value < -0.0001f || value > 1.0001f) return false;
            return true;
        }

        private static bool Finite(float value) { return !float.IsNaN(value) && !float.IsInfinity(value); }
    }

    /// <summary>
    /// Hand payload kept deliberately separate from the 19 joint body frame, as
    /// required by docs/contracts.md: fingers extend through a new versioned
    /// message instead of being folded into the body dictionary.
    /// </summary>
    [Serializable]
    public sealed class HandFrame
    {
        // Optional monotonic host times for measuring the local UVC pipeline.
        public double captureHostMs, sendHostMs, processingMs;
        public int version;
        public string session;
        public long sequence;
        public long timestampMs;
        public HandEntry[] hands;
        public PoseRayFrame poseRays;
        public SkeletonFrame recoveredBody;
        public bool hasBodyOrientation;
        public bool backFacing;
        public float bodyConfidence;
        public float chestYaw;
        public float pelvisYaw;
        public float headYaw;

        public bool IsValid()
        {
            if (version < 1 || version > 4) return false;
            if (string.IsNullOrEmpty(session) || session.Length > 128) return false;
            if (sequence < 0 || timestampMs < 0) return false;
            if (hands == null || hands.Length > 2) return false;
            bool left = false, right = false;
            foreach (var hand in hands)
            {
                if (hand == null || !hand.IsValid(version)) return false;
                if (hand.IsLeft) { if (left) return false; left = true; }
                else { if (right) return false; right = true; }
            }
            if (hasBodyOrientation)
            {
                if (!Finite(bodyConfidence) || bodyConfidence < 0f || bodyConfidence > 1f ||
                    !Finite(chestYaw) || Mathf.Abs(chestYaw) > 180.01f ||
                    !Finite(pelvisYaw) || Mathf.Abs(pelvisYaw) > 180.01f ||
                    !Finite(headYaw) || Mathf.Abs(headYaw) > 180.01f) return false;
            }
            return true;
        }

        private static bool Finite(float value) { return !float.IsNaN(value) && !float.IsInfinity(value); }
    }
}
