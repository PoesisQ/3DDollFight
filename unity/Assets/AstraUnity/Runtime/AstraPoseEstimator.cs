using System;
using UnityEngine;

namespace AstraUnity
{
    /// <summary>One filter per camera/person. Observe once per sensor packet, then sample at any render rate.</summary>
    public sealed class AstraPoseEstimator
    {
        public const float Horizon = .18f;
        const float Recovery = .08f, DisplayDelay = .032f;
        const int Count = 19;
        const float MaxFlex = 145f * Mathf.Deg2Rad;

        // Indexed by protocol joint type. Iterate from the pelvis out when projecting a prediction.
        static readonly int[] Parent = { 18, 8, 1, 2, 16, 1, 5, 17, 9, -1, 9, 10, 11, 9, 13, 14, 3, 6, 1 };
        static readonly int[] Trunk = { 8, 1, 18, 0, 2, 5, 10, 13 };
        static readonly int[] Middle = { 3, 6, 11, 14 };
        static readonly int[] Tip = { 16, 17, 12, 15 };
        readonly Track[] tracks = new Track[Count];
        readonly float[] lengths = new float[Count];
        readonly Vector3[] directions = new Vector3[Count], bendNormals = new Vector3[4];
        readonly SkeletonBody combat = NewBody(), display = NewBody();
        double packetTime, lastBodyTime;
        float sampleInterval;
        bool hasInterval;
        int id, bodyStatus;

        // The three spatial axes share the same scalar covariance for [p, v, a].
        // Position, velocity and acceleration are in SI units inside the filter.
        sealed class Track
        {
            public Vector3 p, v, a, measurement, recoveryOffset, candidate, previousStep;
            public float motionWeight;
            public float pp, pv, pa, vv, va, aa;
            public double seen, depthSeen, recovered, candidateTime;
            public int status, reliableRun;
            public bool ready, missing, hasCandidate;
            public float[] orientation;
        }

        public AstraPoseEstimator() { Reset(); }

        public void Reset()
        {
            for (int i = 0; i < Count; i++) tracks[i] = new Track();
            Array.Clear(lengths, 0, Count);
            Array.Clear(directions, 0, Count);
            Array.Clear(bendNormals, 0, bendNormals.Length);
            packetTime = lastBodyTime = double.NegativeInfinity;
            sampleInterval = 1f / 30f;
            hasInterval = false;
            id = bodyStatus = 0;
        }

        static SkeletonBody NewBody()
        {
            var body = new SkeletonBody { joints = new SkeletonJoint[Count] };
            for (int i = 0; i < Count; i++) body.joints[i] = new SkeletonJoint { type = i };
            return body;
        }

        /// <param name="body">The selected SDK body or null for a packet reporting no body.</param>
        /// <param name="sampleSeconds">Monotonic sample timestamp in seconds within the session.</param>
        /// <param name="rays">Time- and identity-matched RGB rays supplied by the receiver.</param>
        public void Observe(SkeletonBody body, double sampleSeconds, PoseRayJoint[] rays = null)
        {
            if (double.IsNaN(sampleSeconds) || double.IsInfinity(sampleSeconds)) return;
            if (body != null && !body.IsTracked) body = null;
            if (body != null && id != 0 && body.id != id) Reset();
            if (sampleSeconds <= packetTime) return;
            float interval = (float)(sampleSeconds - packetTime);
            if (interval >= .005f && interval <= .14f)
            {
                // Cameras captured at 14 Hz routinely have 70 ms between healthy samples.
                // Limit the influence of an isolated dropped packet on the normal cadence.
                sampleInterval = hasInterval
                    ? Mathf.Lerp(sampleInterval, Mathf.Clamp(interval, sampleInterval * .6f, sampleInterval * 1.6f), .18f)
                    : interval;
                hasInterval = true;
            }
            packetTime = sampleSeconds;
            if (body != null)
            {
                id = body.id;
                bodyStatus = body.status;
                lastBodyTime = sampleSeconds;
            }
            for (int i = 0; i < Count; i++)
            {
                Track s = tracks[i];
                var joint = body?.Joint((JointType)i);
                if (joint != null && joint.status > 0)
                {
                    PoseRayJoint ray = null;
                    if (joint.status == 1 && s.ready && rays != null)
                        foreach (var candidate in rays)
                            if (candidate != null && candidate.type == i) { ray = candidate; break; }
                    if (Assimilate(s, joint, sampleSeconds, ray, sampleInterval)) continue;
                }
                s.missing = true;
                s.reliableRun = 0;
            }
            if (body != null) LearnAnatomy();
        }

        static void Initialise(Track s, Vector3 z, bool tracked)
        {
            s.p = z;
            s.v = s.a = s.recoveryOffset = Vector3.zero;
            s.pp = tracked ? .000196f : .0064f;
            s.vv = 4f;
            s.aa = 300f;
            s.pv = s.pa = s.va = 0f;
            s.previousStep = Vector3.zero;
            s.motionWeight = 0f;
            s.recovered = double.NegativeInfinity;
            s.reliableRun = 0;
            s.ready = true;
        }

        static bool Assimilate(Track s, SkeletonJoint joint, double now, PoseRayJoint ray, float cadence)
        {
            Vector3 z = joint.position * .001f;
            if (!float.IsFinite(z.x) || !float.IsFinite(z.y) || !float.IsFinite(z.z)) return false;
            bool tracked = joint.status == 2, depthObserved = true;
            float dt = (float)(now - s.seen);
            if (!s.ready || dt > Horizon)
            {
                // A lost joint can initialise again at a new location. An inferred flying
                // point by itself cannot relocate an already established track.
                if (s.ready && !tracked && (z - Extrapolate(s, Horizon)).sqrMagnitude > .16f * .16f)
                    return false;
                bool reconnect = s.ready && dt < .45f;
                Vector3 before = s.ready ? Extrapolate(s, dt) : z;
                Initialise(s, z, tracked);
                if (reconnect) { s.recoveryOffset = before - z; s.recovered = now; }
            }
            else
            {
                // Integrate the damped-acceleration transition exactly. Missing observations
                // also apply velocity drag, so successive empty packets cannot compound drift.
                bool recovering = s.missing || dt > Mathf.Max(.09f, 2.25f * cadence);
                Transition(dt, recovering || ray != null, out float vDecay, out float aDecay,
                    out float pvStep, out float vaStep, out float paStep);
                if (recovering || ray != null) { pvStep *= s.motionWeight; paStep *= s.motionWeight; }
                Vector3 predicted = s.p + pvStep * s.v + paStep * s.a;
                if (ray != null)
                {
                    Vector3 rgb = RayAtDepth(ray, predicted.z);
                    Vector3 sdkRay = RayAtDepth(ray, z.z);
                    if (!float.IsFinite(rgb.x) || !float.IsFinite(rgb.y)) return false;
                    // RGB measures lateral position at a hypothesised depth. Disagreement
                    // gets a bounded lateral update and no SDK depth correction.
                    depthObserved = (sdkRay - z).sqrMagnitude <= .09f * .09f && Mathf.Abs(z.z - predicted.z) <= .14f;
                    if (!depthObserved && now - s.depthSeen > Horizon) return false;
                    Vector3 lateral = rgb - predicted;
                    if (lateral.sqrMagnitude > .25f * .25f) return false;
                    rgb = predicted + Vector3.ClampMagnitude(lateral, .10f);
                    z = depthObserved ? Vector3.Lerp(z, rgb, .5f) : rgb;
                }
                Vector3 residual = z - predicted;
                float gate = tracked ? .25f : .14f;
                if (residual.sqrMagnitude > gate * gate)
                {
                    // A genuine abrupt displacement can be confirmed by the next tracked
                    // packet. The first isolated point never updates position or derivatives.
                    bool confirmed = tracked && s.hasCandidate && now - s.candidateTime < .09 &&
                        (z - s.candidate).magnitude <= .04f + 5f * (float)(now - s.candidateTime);
                    s.candidate = z;
                    s.candidateTime = now;
                    s.hasCandidate = tracked;
                    if (!confirmed) return false;
                    // Reacquire at the confirmed location without interpreting the jump as speed.
                    Vector3 prior = Extrapolate(s, dt) + RecoveryOffset(s, now);
                    Initialise(s, z, tracked);
                    s.recoveryOffset = prior - z;
                    s.recovered = now;
                    AcceptMeasurement(s, joint, z, now, true);
                    return true;
                }
                Vector3 before = Extrapolate(s, dt) + RecoveryOffset(s, now);
                Vector3 priorVelocity = vDecay * s.v + vaStep * s.a;
                Vector3 priorAcceleration = aDecay * s.a;
                // F P F' for a triangular position/velocity/acceleration transition.
                float pv = s.pv + pvStep * s.vv + paStep * s.va;
                float pa = s.pa + pvStep * s.va + paStep * s.aa;
                float pp = s.pp + pvStep * s.pv + paStep * s.pa + pvStep * pv + paStep * pa;
                pv = vDecay * pv + vaStep * pa;
                pa *= aDecay;
                float vv = vDecay * vDecay * s.vv + 2f * vDecay * vaStep * s.va + vaStep * vaStep * s.aa;
                float va = aDecay * (vDecay * s.va + vaStep * s.aa);
                float aa = aDecay * aDecay * s.aa;
                // A discrete acceleration disturbance G = [dt²/2, dt, 1]. Fast motion
                // permits larger manoeuvres, while static depth noise receives less gain.
                float q = dt * (450f + 1500f * Mathf.Min(6f, s.v.magnitude + residual.magnitude / Mathf.Max(dt, .004f)));
                float h = .5f * dt * dt;
                pp += q * h * h; pv += q * h * dt; pa += q * h;
                vv += q * dt * dt; va += q * dt; aa += q;
                float variance = tracked ? .000196f : .0064f;
                float inv = 1f / (pp + variance);
                float kp = pp * inv, kv = pv * inv, ka = pa * inv;
                s.p = predicted + kp * residual;
                s.v = Vector3.ClampMagnitude(priorVelocity + kv * residual, 12f);
                s.a = Vector3.ClampMagnitude(priorAcceleration + ka * residual, 65f);
                s.pp = kp * variance; s.pv = kv * variance; s.pa = ka * variance;
                s.vv = Mathf.Max(0f, vv - kv * pv);
                s.va = va - kv * pa;
                s.aa = Mathf.Max(0f, aa - ka * pa);
                if (recovering)
                {
                    s.recoveryOffset = before - s.p;
                    s.recovered = now;
                }
            }
            AcceptMeasurement(s, joint, z, now, depthObserved);
            return true;
        }

        static Vector3 RayAtDepth(PoseRayJoint ray, float zMetres)
        {
            float dz = zMetres - 1.5f;
            return new Vector3(ray.x * .001f + dz * ray.dx, ray.y * .001f + dz * ray.dy, zMetres);
        }

        static void AcceptMeasurement(Track s, SkeletonJoint joint, Vector3 z, double now, bool depthObserved)
        {
            bool tracked = joint.status == 2;
            if (tracked && s.reliableRun >= 1 && !s.missing && s.recovered != now)
            {
                Vector3 step = z - s.measurement;
                Vector3 direction = step.normalized;
                float agreement = Mathf.Min(Vector3.Dot(direction, s.previousStep.normalized),
                    Vector3.Dot(direction, s.v.normalized));
                // Two successive observed steps must agree with one another and the
                // velocity estimate. Travel below the SDK noise scale has little evidence.
                float travel = (step + s.previousStep).magnitude;
                s.motionWeight = Mathf.InverseLerp(.35f, .85f, agreement) * Mathf.InverseLerp(.014f, .04f, travel);
                s.previousStep = step;
            }
            else
            {
                s.previousStep = Vector3.zero;
                s.motionWeight = tracked ? 0f : .7f * s.motionWeight;
            }
            s.measurement = z;
            s.status = joint.status;
            s.orientation = tracked ? joint.orientation : null;
            s.reliableRun = tracked ? Mathf.Min(3, s.reliableRun + 1) : 0;
            s.hasCandidate = s.missing = false;
            s.seen = now;
            if (depthObserved) s.depthSeen = now;
        }

        static void Transition(float dt, bool missing, out float velocityDecay, out float accelerationDecay,
            out float pv, out float va, out float pa)
        {
            const float accelerationDrag = 14f;
            float velocityDrag = missing ? 7f : 0f;
            velocityDecay = missing ? Mathf.Exp(-velocityDrag * dt) : 1f;
            accelerationDecay = Mathf.Exp(-accelerationDrag * dt);
            pv = missing ? (1f - velocityDecay) / velocityDrag : dt;
            va = (velocityDecay - accelerationDecay) / (accelerationDrag - velocityDrag);
            pa = (pv - (1f - accelerationDecay) / accelerationDrag) / (accelerationDrag - velocityDrag);
        }

        static Vector3 Extrapolate(Track s, float age)
        {
            Transition(Mathf.Clamp(age, 0f, Horizon), true, out _, out _, out var pv, out _, out var pa);
            return s.p + s.motionWeight * (pv * s.v + pa * s.a);
        }

        static Vector3 RecoveryOffset(Track s, double now)
        {
            float t = Mathf.Clamp01((float)(now - s.recovered) / Recovery);
            return (1f - t * t * (3f - 2f * t)) * s.recoveryOffset;
        }

        int Estimate(Track s, double now, bool displayLead, out Vector3 position)
        {
            float age = (float)(now - s.seen);
            if (!s.ready || age > Horizon || now - s.depthSeen > Horizon) { position = Vector3.zero; return 0; }
            float fresh = Mathf.Clamp(1.5f * sampleInterval, .035f, .125f);
            bool reliable = !s.missing && age <= fresh && s.status == 2 && now - s.recovered >= Recovery;
            position = Extrapolate(s, age);
            if (!s.missing && s.reliableRun >= 3 && now - s.recovered >= Recovery && s.motionWeight > 0f)
            {
                float freshAge = Mathf.Min(age, fresh);
                // Fade anticipation to zero at expiry. Both consumers then continue the
                // same bounded trajectory, including when the next datagram never arrives.
                float lead = displayLead && reliable
                    ? DisplayDelay * Mathf.Clamp01((fresh - age) / (.5f * sampleInterval)) : 0f;
                var advance = Extrapolate(s, freshAge + lead) - s.p;
                position = s.p + Vector3.ClampMagnitude(advance, .08f);
                if (age > fresh) position += Extrapolate(s, age) - Extrapolate(s, fresh);
            }
            position += RecoveryOffset(s, now);
            return reliable ? 2 : 1;
        }

        /// <summary>Returns sensor millimetres in a buffer belonging to this mode. Null after whole-body expiry.</summary>
        public SkeletonBody Sample(double secondsAfterPacket, bool displayLead = false)
        {
            double now = packetTime + Math.Max(0, secondsAfterPacket);
            if (id == 0 || double.IsNaN(now) || now - lastBodyTime > Horizon) return null;
            SkeletonBody result = displayLead ? display : combat;
            result.id = id;
            result.status = bodyStatus;
            bool hasPosition = false;
            for (int i = 0; i < Count; i++)
            {
                var dst = result.joints[i];
                dst.status = Estimate(tracks[i], now, displayLead, out dst.position);
                dst.orientation = dst.status == 2 ? tracks[i].orientation : null;
                hasPosition |= dst.status != 0;
            }
            if (!hasPosition) return null;
            foreach (int i in Trunk) ProjectBone(result.joints, i);
            for (int armOrLeg = 0; armOrLeg < Middle.Length; armOrLeg++) ProjectLimb(result.joints, armOrLeg);
            ProjectBone(result.joints, (int)JointType.LeftHand);
            ProjectBone(result.joints, (int)JointType.RightHand);
            foreach (var joint in result.joints) joint.position *= 1000f;
            return result;
        }

        /// <summary>Independent pre-fusion wrist estimate in sensor millimetres, with no render lead.</summary>
        public bool TryPredictPosition(JointType type, double secondsAfterPacket, out Vector3 millimeters)
        {
            millimeters = Vector3.zero;
            double now = packetTime + Math.Max(0, secondsAfterPacket);
            if ((uint)type >= Count || id == 0 || double.IsNaN(now) || now - lastBodyTime > Horizon) return false;
            if (Estimate(tracks[(int)type], now, false, out var point) == 0) return false;
            millimeters = point * 1000f;
            return true;
        }

        void LearnAnatomy()
        {
            for (int i = 0; i < Count; i++)
            {
                int p = Parent[i];
                if (p < 0 || !Measured(i) || !Measured(p)) continue;
                Vector3 delta = tracks[i].measurement - tracks[p].measurement;
                float length = delta.magnitude;
                if (length < .015f || length > .85f) continue;
                lengths[i] = lengths[i] == 0f ? length : lengths[i] + .04f * Mathf.Clamp(length - lengths[i], -.05f, .05f);
                directions[i] = delta / length;
            }
            for (int i = 0; i < Middle.Length; i++)
            {
                int mid = Middle[i], tip = Tip[i];
                if (!Measured(Parent[mid]) || !Measured(mid) || !Measured(tip)) continue;
                Vector3 normal = Vector3.Cross(directions[mid], directions[tip]);
                if (normal.sqrMagnitude > .04f) bendNormals[i] = normal.normalized;
            }
        }

        bool Measured(int i) => !tracks[i].missing && tracks[i].status == 2;

        void ProjectBone(SkeletonJoint[] joints, int i)
        {
            var child = joints[i];
            var parent = joints[Parent[i]];
            if (child.status != 1 || parent.status == 0 || lengths[i] <= 0f) return;
            Vector3 delta = child.position - parent.position;
            child.position = parent.position + lengths[i] * (delta.sqrMagnitude > 1e-8f ? delta.normalized : directions[i]);
        }

        void ProjectLimb(SkeletonJoint[] joints, int index)
        {
            int m = Middle[index], e = Tip[index];
            var start = joints[Parent[m]];
            var mid = joints[m];
            var end = joints[e];
            if (mid.status == 2 && end.status == 2) return;
            float a = lengths[m], b = lengths[e];
            if (start.status == 0 || mid.status == 0 || end.status == 0 || a <= 0f || b <= 0f)
            {
                ProjectBone(joints, m);
                ProjectBone(joints, e);
                return;
            }
            Vector3 upper = mid.position - start.position, lower = end.position - mid.position;
            if (mid.status == 2)
            {
                // Keep the measured elbow/knee as the pivot of the inferred distal bone.
                upper = upper.sqrMagnitude > 1e-8f ? upper.normalized : directions[m];
                lower = lower.sqrMagnitude > 1e-8f ? lower.normalized : directions[e];
                float flex = Mathf.Min(MaxFlex, Vector3.Angle(upper, lower) * Mathf.Deg2Rad);
                Vector3 bend = Vector3.ProjectOnPlane(lower, upper);
                Vector3 remembered = Vector3.Cross(bendNormals[index], upper);
                if (Vector3.Dot(bend, remembered) < 0f) flex = 0f;
                bend = bend.sqrMagnitude > 1e-8f ? bend.normalized : Perpendicular(upper, remembered);
                end.position = mid.position + b * (Mathf.Cos(flex) * upper + Mathf.Sin(flex) * bend);
                return;
            }
            // Two-bone IK keeps a visible wrist/ankle as the target. During a full
            // dropout its predicted endpoint drives the same constrained triangle.
            Vector3 span = end.position - start.position;
            Vector3 axis = span.sqrMagnitude > 1e-8f ? span.normalized : directions[m];
            float minReach = Mathf.Sqrt(a * a + b * b + 2f * a * b * Mathf.Cos(MaxFlex));
            float reach = Mathf.Clamp(span.magnitude, minReach, a + b);
            float along = (a * a - b * b + reach * reach) / (2f * reach);
            Vector3 pole = Vector3.ProjectOnPlane(upper, axis);
            Vector3 previous = Vector3.Cross(axis, bendNormals[index]);
            if (pole.sqrMagnitude < 1e-8f || Vector3.Dot(pole, previous) < 0f)
                pole = Perpendicular(axis, previous);
            mid.position = start.position + along * axis + Mathf.Sqrt(Mathf.Max(0f, a * a - along * along)) * pole.normalized;
            end.position = start.position + reach * axis;
        }

        static Vector3 Perpendicular(Vector3 axis, Vector3 preferred)
        {
            if (preferred.sqrMagnitude > 1e-8f) return preferred.normalized;
            return Vector3.Cross(axis, Mathf.Abs(axis.y) < .9f ? Vector3.up : Vector3.right).normalized;
        }
    }
}
