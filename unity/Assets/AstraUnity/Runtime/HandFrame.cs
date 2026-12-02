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
        public float scaleMm;
        public float[] joints;
        public float[] curls;
        public float[] basis;
        /// <summary>Wrist position in sensor millimetres: x right, y up, z into the scene.</summary>
        public float[] wrist;
        // Optional v4 fields. Legacy senders continue to use the original wrist.
        public bool estimatedDepth, stale, held;
        // The two camera senders use different v4 names for a repeated observation.
        public bool Repeated => stale || held;
        public float[] palmSpan;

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
        /// carries no curl. It poses nothing - the joints already say where the
        /// fingers are. It says how much the palm's own frame can be believed,
        /// because a closed hand hides the palm the frame is fitted from.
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

    [Serializable]
    public sealed class ColourLeg
    {
        public int bodyId, side;
        public long capturedMs;
        public float lift, score, bendView;
        public float[] thigh, shin;

        public bool Matches(int person, long messageMs, double receivedAge)
        {
            double age = receivedAge + (messageMs - capturedMs) * .001;
            return person == bodyId && bodyId > 0 && side is 0 or 1 && capturedMs >= 0 &&
                capturedMs <= messageMs && age >= 0 && age < .18 && score is >= .58f and <= 1 &&
                lift is >= .18f and <= 1.8f && bendView is >= 0 and <= 1 && Unit(thigh) && Unit(shin);
        }
        static bool Unit(float[] v) => v?.Length == 3 && new Vector3(v[0],v[1],v[2]).sqrMagnitude is > .96f and < 1.04f;
    }

    [Serializable]
    public sealed class ColourPose
    {
        public int bodyId;
        public long capturedMs;
        // Left/right pairs: shoulder, elbow, wrist, hip, knee, ankle.
        public float[] points, score, ankleUV, shoePitch, shoeScore, pelvisUV;
        public float torsoHeight;

        public bool Matches(int person, long packetMs, double age)
        {
            return person == bodyId && person > 0 && capturedMs >= 0 && capturedMs <= packetMs &&
                age + (packetMs - capturedMs) * .001 < .18 && points?.Length == 36 && score?.Length == 12;
        }

        public bool TryVector(int from, int to, float threshold, out Vector3 ray)
        {
            ray = default;
            if (!(score[from] >= threshold && score[to] >= threshold)) return false;
            int a = from * 3, b = to * 3;
            ray = new Vector3(points[b] - points[a], points[b+1] - points[a+1], points[b+2] - points[a+2]);
            // The bilateral shoe span can exceed a single limb's length.
            float maxSquared = from >= 10 && to >= 10 ? 3.24f : 1.5f;
            return ray.sqrMagnitude > .0004f && ray.sqrMagnitude < maxSquared;
        }
    }

    /// <summary>
    /// Hand payload kept deliberately separate from the 19 joint body frame, as
    /// required by docs/contracts.md: fingers extend through a new versioned
    /// message instead of being folded into the body dictionary.
    /// </summary>
    [Serializable]
    public sealed class HandFrame
    {
        public int version;
        public string session;
        public long sequence;
        public long timestampMs;
        public HandEntry[] hands;
        public ColourLeg leg;
        public ColourPose pose;
        public string jointSides;

        public void NormalizeLegacySides(SkeletonFrame frame, SkeletonBody body)
        {
            if (!string.IsNullOrEmpty(jointSides) || !frame.ConvertedAstraSides) return;
            jointSides = "anatomical";
            if (leg != null && leg.side is 0 or 1) leg.side = 1 - leg.side;
            if (hands.Length == 1)
            {
                var h = hands[0];
                var l = body.Joint(JointType.LeftWrist);
                var r = body.Joint(JointType.RightWrist);
                if (h.HasWrist && l?.status == 2 && r?.status == 2)
                {
                    float dl = Vector3.Distance(h.Wrist, l.position), dr = Vector3.Distance(h.Wrist, r.position);
                    if (Mathf.Min(dl, dr) < 170 && Mathf.Abs(dl-dr) > 85)
                    { h.side = dl < dr ? "Left" : "Right"; return; }
                }
                // Historical single palm labels were supplied by the hand
                // detector when the body could not disambiguate them.
                h.stale = true;
                return;
            }
            foreach (var h in hands) h.side = h.IsLeft ? "Right" : "Left";
        }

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
            return true;
        }
    }
}
