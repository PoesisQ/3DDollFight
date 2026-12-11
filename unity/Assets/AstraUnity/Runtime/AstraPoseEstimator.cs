using System;
using UnityEngine;

namespace AstraUnity
{
    /// <summary>One filter per camera/person. Observe once per sensor packet, then sample at any render rate.</summary>
    public sealed class AstraPoseEstimator
    {
        public const float Horizon = .38f;
        const float EmptyBodyHorizon = .18f, ContradictedDepthHorizon = .18f;
        const float Recovery = .09f, DisplayDelay = .032f;
        const float SoftBoneTolerance = .05f, AnatomyOutlierRatio = .22f;
        const float MaxDerivativeSpeed = 7f;
        const float Fc0Lateral = 2.6f, Fc0Depth = 1.10f, BetaLateral = 4.5f, BetaDepth = 3.5f, DerivCutoffHz = 9f;
        const int Count = 19, RootJoint = (int)JointType.BaseSpine;
        const float MaxFlex = 145f * Mathf.Deg2Rad;
        const float MlpHorizon1 = 2f / 30f, MlpHorizon2 = 3f / 30f, MlpHorizonStep = 1f / 30f;
        const double MaxManifoldWindowSpan = 1.2;

        // Indexed by protocol joint type. Iterate from the pelvis out when observing or projecting.
        static readonly int[] Parent = { 18, 8, 1, 2, 16, 1, 5, 17, 9, -1, 9, 10, 11, 9, 13, 14, 3, 6, 1 };
        static readonly int[] RootFirstOrder = { 9, 8, 1, 18, 0, 2, 3, 16, 4, 5, 6, 17, 7, 10, 11, 12, 13, 14, 15 };
        static readonly int[] HierarchyOrder = { 8, 1, 18, 0, 2, 3, 16, 4, 5, 6, 17, 7, 10, 11, 12, 13, 14, 15 };
        static readonly int[] Trunk = { 8, 1, 18, 0, 2, 5, 10, 13 };
        static readonly int[] Middle = { 3, 6, 11, 14 };
        static readonly int[] Tip = { 16, 17, 12, 15 };
        readonly Track[] tracks = new Track[Count];
        readonly float[] lengths = new float[Count];
        readonly Vector3[] directions = new Vector3[Count], bendNormals = new Vector3[4], upperAxes = new Vector3[4];
        readonly SkeletonBody combat = NewBody(), display = NewBody();
        PoseResidualMlp manifoldPredictor;
        readonly SkeletonBody[] mlpRing = new SkeletonBody[PoseResidualMlp.Frames];
        readonly double[] mlpRingTimes = new double[PoseResidualMlp.Frames];
        readonly SkeletonBody[] mlpWindow = new SkeletonBody[PoseResidualMlp.Frames];
        readonly double[] mlpWindowTimes = new double[PoseResidualMlp.Frames];
        readonly Vector3[] mlpFutureMm = new Vector3[PoseResidualMlp.Horizons * PoseResidualMlp.Joints];
        readonly Vector3[] mlpAnchorMm = new Vector3[PoseResidualMlp.Joints];
        readonly Vector3[] mlpAnchorRel = new Vector3[Count];
        readonly Vector3[] mlpHorizon1Rel = new Vector3[Count];
        readonly Vector3[] mlpHorizon2Rel = new Vector3[Count];
        readonly bool[] mlpJointAvailable = new bool[Count];
        readonly bool[] usedManifold = new bool[Count];
        int mlpRingHead, mlpRingCount;
        bool mlpForecastValid;
        double mlpAnchorTime;
        double packetTime, lastBodyTime;
        float sampleInterval;
        bool hasInterval;
        int id, bodyStatus;

        public bool HasManifoldPredictor => manifoldPredictor != null;
        public bool HasManifoldForecast => mlpForecastValid;
        public int ManifoldHistoryCount => mlpRingCount;

        // Positions and velocities are stored in sensor metres inside the filter.
        sealed class Track
        {
            public Vector3 p, v, localV, filteredDeriv, measurement, parentAtSeen;
            public Vector3 recoveryOffset, candidate, previousStep, lastRaw;
            public float motionWeight;
            public double seen, depthSeen, recovered, candidateTime;
            public int status, reliableRun;
            public bool ready, missing, hasCandidate, hasLastRaw, hasParentAtSeen, depthContradicted;
            public float[] orientation;
        }

        public bool IsRecovering(JointType type) =>
            (uint)type < Count && tracks[(int)type].ready && packetTime - tracks[(int)type].recovered < Recovery;

        public AstraPoseEstimator(PoseResidualMlp manifoldPredictor = null)
        {
            this.manifoldPredictor = manifoldPredictor;
            for (int t = 0; t < mlpRing.Length; t++) mlpRing[t] = NewBody();
            Reset();
        }

        public void SetManifoldPredictor(PoseResidualMlp predictor)
        {
            manifoldPredictor = predictor;
            if (predictor == null) mlpForecastValid = false;
            else if (mlpRingCount == PoseResidualMlp.Frames && !IsWholeBodyExpired(packetTime))
                UpdateManifoldForecast(packetTime);
        }

        public void Reset()
        {
            for (int i = 0; i < Count; i++) tracks[i] = new Track();
            Array.Clear(lengths, 0, Count);
            Array.Clear(directions, 0, Count);
            Array.Clear(bendNormals, 0, bendNormals.Length);
            Array.Clear(upperAxes, 0, upperAxes.Length);
            Array.Clear(mlpJointAvailable, 0, Count);
            Array.Clear(usedManifold, 0, Count);
            mlpRingHead = mlpRingCount = 0;
            mlpForecastValid = false;
            mlpAnchorTime = double.NegativeInfinity;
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
            double prevPacketTime = packetTime;
            float interval = (float)(sampleSeconds - prevPacketTime);
            if (mlpRingCount > 0 && sampleSeconds - prevPacketTime > Horizon)
            {
                mlpRingHead = mlpRingCount = 0;
                mlpForecastValid = false;
                mlpAnchorTime = double.NegativeInfinity;
            }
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
            foreach (int i in RootFirstOrder)
            {
                Track s = tracks[i];
                int pIdx = Parent[i];
                Track parent = pIdx >= 0 ? tracks[pIdx] : null;
                var joint = body?.Joint((JointType)i);
                if (joint != null && joint.status > 0)
                {
                    PoseRayJoint ray = null;
                    if (joint.status == 1 && s.ready && rays != null)
                        foreach (var candidate in rays)
                            if (candidate != null && candidate.type == i) { ray = candidate; break; }
                    if (Assimilate(i, s, parent, joint, sampleSeconds, ray, sampleInterval)) continue;
                }
                s.missing = true;
                s.reliableRun = 0;
            }
            if (body != null) LearnAnatomy();
            RecordManifoldSample(sampleSeconds);
        }

        static void Initialise(Track s, Track parent, Vector3 z)
        {
            s.p = z;
            s.v = s.localV = s.filteredDeriv = s.recoveryOffset = Vector3.zero;
            s.previousStep = Vector3.zero;
            s.motionWeight = 0f;
            s.recovered = double.NegativeInfinity;
            s.reliableRun = 0;
            s.depthContradicted = false;
            if (parent != null && parent.ready)
            {
                s.parentAtSeen = parent.p;
                s.hasParentAtSeen = true;
            }
            else s.hasParentAtSeen = false;
            s.ready = true;
        }

        bool Assimilate(int jointIndex, Track s, Track parent, SkeletonJoint joint, double now, PoseRayJoint ray, float cadence)
        {
            Vector3 z = joint.position * .001f;
            if (!float.IsFinite(z.x) || !float.IsFinite(z.y) || !float.IsFinite(z.z)) return false;
            bool tracked = joint.status == 2, depthObserved = true;
            // Older bridge recordings repeated the last tracked coordinate verbatim with status=1
            // for up to 1.2 s during occlusion. Treat exact bit-for-bit repeats on unassisted
            // low-confidence frames as missing so frozen holds never corrupt velocity or block decay.
            if (!tracked && ray == null && s.ready && s.hasLastRaw && (z - s.lastRaw).sqrMagnitude == 0f)
                return false;
            s.lastRaw = z;
            s.hasLastRaw = true;
            float dt = (float)(now - s.seen);
            if (!s.ready || dt > Horizon)
            {
                // A lost joint can initialise again at a new location. An inferred flying
                // point by itself cannot relocate an already established track.
                Vector3 priorPos = s.ready ? PredictHierarchy(jointIndex, Mathf.Min(dt, Horizon)) : z;
                if (s.ready && !tracked && (z - priorPos).sqrMagnitude > .16f * .16f)
                    return false;
                bool reconnect = s.ready && dt < .45f;
                Vector3 before = s.ready ? priorPos : z;
                Initialise(s, parent, z);
                if (reconnect) { s.recoveryOffset = before - z; s.recovered = now; }
            }
            else
            {
                bool recovering = s.missing || dt > Mathf.Max(.09f, 2.25f * cadence);
                // Hierarchical prediction: carry coherent parent translation automatically,
                // then advance by the joint's own coherent parent-relative velocity (zero 3rd-order overshoot).
                Vector3 parentCarry = Vector3.zero;
                if (parent != null && parent.ready && s.hasParentAtSeen)
                {
                    Vector3 parentDelta = parent.p - s.parentAtSeen;
                    float parentTrust = !parent.missing && parent.status == 2
                        ? (recovering ? 1f : parent.motionWeight)
                        : parent.motionWeight;
                    parentCarry = parentTrust * parentDelta;
                }
                float localLead = recovering || ray != null ? DecayedHorizon(dt) : dt;
                Vector3 predicted = s.p + parentCarry + s.motionWeight * localLead * s.localV;
                Vector3 manifoldPrior = Vector3.zero;
                bool hasManifoldRecovery = s.missing && TryEvaluateManifoldPrior(jointIndex, now, out manifoldPrior);
                if (hasManifoldRecovery) predicted = manifoldPrior;

                if (ray != null)
                {
                    Vector3 rgb = RayAtDepth(ray, predicted.z);
                    Vector3 sdkRay = RayAtDepth(ray, z.z);
                    if (!float.IsFinite(rgb.x) || !float.IsFinite(rgb.y)) return false;
                    // RGB measures lateral position at a hypothesised depth. Disagreement
                    // gets a bounded lateral update and no SDK depth correction.
                    depthObserved = (sdkRay - z).sqrMagnitude <= .09f * .09f && Mathf.Abs(z.z - predicted.z) <= .14f;
                    if (!depthObserved && now - s.depthSeen > ContradictedDepthHorizon) return false;
                    Vector3 lateral = rgb - predicted;
                    if (lateral.sqrMagnitude > .25f * .25f) return false;
                    rgb = predicted + Vector3.ClampMagnitude(lateral, .10f);
                    z = depthObserved ? Vector3.Lerp(z, rgb, .5f) : rgb;
                }

                Vector3 residual = z - predicted;
                float normalGate = Mathf.Clamp(5.5f * dt, .25f, .42f);
                float gate = tracked ? (recovering ? Mathf.Min(.55f, .25f + 1.2f * dt) : normalGate) : .14f;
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
                    Vector3 prior = (hasManifoldRecovery ? manifoldPrior : PredictHierarchy(jointIndex, dt)) + RecoveryOffset(s, now);
                    Initialise(s, parent, z);
                    s.recoveryOffset = prior - z;
                    s.recovered = now;
                    AcceptMeasurement(s, parent, joint, z, now, true);
                    return true;
                }

                Vector3 before = (hasManifoldRecovery ? manifoldPrior : PredictHierarchy(jointIndex, dt)) + RecoveryOffset(s, now);
                float safeDt = Mathf.Max(dt, .008f);
                Vector3 stepNow = z - s.measurement;
                // 7 m/s hard limit on derivative channel prevents fly points from blowing open cutoff frequencies.
                Vector3 rawStepVel = Vector3.ClampMagnitude(stepNow / safeDt, MaxDerivativeSpeed);
                float currentMotion = s.motionWeight;
                if (tracked && !recovering && s.reliableRun >= 1)
                {
                    float instantCoherence = 0f;
                    if (s.previousStep.sqrMagnitude > 1e-6f && stepNow.sqrMagnitude > 1e-6f)
                    {
                        float dirAgree = Vector3.Dot(stepNow.normalized, s.previousStep.normalized);
                        float twoStepTravel = (stepNow + s.previousStep).magnitude;
                        instantCoherence = Mathf.InverseLerp(.35f, .85f, dirAgree) *
                                           Mathf.InverseLerp(.014f, .04f, twoStepTravel);
                    }
                    // Fast punch onset (> 55 mm non-reversing tracked displacement in one packet) opens the
                    // cutoff on frame 1 so 3-frame snap jabs reach full extension instead of lagging 2 frames.
                    float onsetBoost = Vector3.Dot(stepNow, s.previousStep) >= -1e-5f
                        ? Mathf.InverseLerp(.055f, .12f, stepNow.magnitude) : 0f;
                    currentMotion = Mathf.Max(currentMotion, Mathf.Max(instantCoherence, onsetBoost));
                }

                float alphaD = LowPassAlpha(DerivCutoffHz, safeDt);
                if (tracked && !recovering)
                    s.filteredDeriv = Vector3.Lerp(s.filteredDeriv, rawStepVel, alphaD);
                else
                    s.filteredDeriv *= Mathf.Exp(-7f * safeDt);

                // Anisotropic speed-adaptive One-Euro / critically-damped position update:
                // Depth Z uses a lower resting cutoff than lateral X/Y and scales by min(1, (2.2 / z)^2).
                float depthMetres = Mathf.Max(.6f, z.z);
                float depthRatio = 2.2f / depthMetres;
                float depthScale = Mathf.Min(1f, depthRatio * depthRatio);
                float fcMinXY = Fc0Lateral * Mathf.Lerp(.62f, 1f, depthScale);
                float fcMinZ = Fc0Depth * depthScale;

                Vector3 parentCoherentV = parent != null && parent.ready ? parent.motionWeight * parent.v : Vector3.zero;
                Vector3 relDeriv = Vector3.ClampMagnitude(s.filteredDeriv - parentCoherentV, MaxDerivativeSpeed);
                float driveWeight = .10f + .90f * currentMotion;
                float speedXY = new Vector2(relDeriv.x, relDeriv.y).magnitude * driveWeight;
                float speedZ = Mathf.Abs(relDeriv.z) * (.05f + .95f * currentMotion);

                float confidenceScaleXY = tracked ? 1f : (ray != null ? .55f : .08f);
                float confidenceScaleZ = tracked ? 1f : .05f;
                float alphaXY = recovering && tracked ? 1f : LowPassAlpha((fcMinXY + BetaLateral * speedXY) * confidenceScaleXY, safeDt);
                float alphaZ = recovering && tracked ? 1f : LowPassAlpha((fcMinZ + BetaDepth * speedZ) * confidenceScaleZ, safeDt);

                s.p = new Vector3(
                    predicted.x + alphaXY * residual.x,
                    predicted.y + alphaXY * residual.y,
                    predicted.z + alphaZ * residual.z);

                if (tracked && !recovering)
                {
                    float idleDecay = Mathf.Exp(-Mathf.Lerp(8f, 0f, currentMotion) * safeDt);
                    float alphaV = LowPassAlpha(5.5f + 3.5f * currentMotion, safeDt);
                    s.v = Vector3.ClampMagnitude(Vector3.Lerp(s.v * idleDecay, rawStepVel, alphaV), MaxDerivativeSpeed);
                }
                else if (recovering && tracked)
                {
                    s.v = s.filteredDeriv = Vector3.zero;
                }
                else
                {
                    s.v *= Mathf.Exp(-7f * safeDt);
                }

                Vector3 parentV = parent != null && parent.ready ? parent.v : Vector3.zero;
                s.localV = Vector3.ClampMagnitude(s.v - parentV, MaxDerivativeSpeed);
                if (parent != null && parent.ready)
                {
                    s.parentAtSeen = parent.p;
                    s.hasParentAtSeen = true;
                }
                else s.hasParentAtSeen = false;

                if (recovering)
                {
                    s.recoveryOffset = before - s.p;
                    s.recovered = now;
                }
            }
            AcceptMeasurement(s, parent, joint, z, now, depthObserved);
            return true;
        }

        static float LowPassAlpha(float hz, float dt) => 1f - Mathf.Exp(-2f * Mathf.PI * Mathf.Max(.05f, hz) * dt);

        static float DecayedHorizon(float age, float drag = 7f)
        {
            float clamped = Mathf.Clamp(age, 0f, Horizon);
            return (1f - Mathf.Exp(-drag * clamped)) / drag;
        }

        static int LimbRoot(int index)
        {
            switch (index)
            {
                case 3: case 16: case 4: return 2;   // LeftShoulder
                case 6: case 17: case 7: return 5;   // RightShoulder
                case 11: case 12: return 10;         // LeftHip
                case 14: case 15: return 13;         // RightHip
                default: return -1;
            }
        }

        float LimbChainLength(int root)
        {
            switch (root)
            {
                case 2: return lengths[3] + lengths[16];
                case 5: return lengths[6] + lengths[17];
                case 10: return lengths[11] + lengths[12];
                case 13: return lengths[14] + lengths[15];
                default: return 0f;
            }
        }

        float BiomechanicalDrag(int index, bool useParent)
        {
            Track s = tracks[index];
            float drag = useParent ? 16f : 7f;
            int rootIdx = LimbRoot(index);
            if (rootIdx < 0 || !tracks[rootIdx].ready) return drag;
            float chainLen = LimbChainLength(rootIdx);
            if (chainLen < .15f) return drag;
            if (index == 4 || index == 7) chainLen += lengths[index];
            Vector3 span = s.p - tracks[rootIdx].p;
            float dist = span.magnitude;
            if (dist < 1e-4f) return drag;
            Vector3 vel = useParent ? s.localV : (s.v - tracks[rootIdx].v);
            float radialSpeed = Vector3.Dot(vel, span / dist);
            float extRatio = dist / chainLen;
            // Minimum-jerk biomechanical braking wall: as a punch or kick approaches full
            // anatomical extension (> 70% reach) while moving outward, decelerate sharply.
            if (radialSpeed > 0f && extRatio > .70f)
            {
                float wall = Mathf.Clamp01((extRatio - .70f) / .26f);
                drag += (useParent ? 54f : 28f) * wall * wall;
            }
            // If an occluded distal joint's visible parent has already stopped or reversed, brake swing carryover.
            int pIdx = Parent[index];
            if (useParent && pIdx >= 0 && tracks[pIdx].ready && !tracks[pIdx].missing &&
                Vector3.Dot(tracks[pIdx].v, s.localV) < -.05f)
            {
                drag += 24f;
            }
            return drag;
        }

        static Vector3 RayAtDepth(PoseRayJoint ray, float zMetres)
        {
            float dz = zMetres - 1.5f;
            return new Vector3(ray.x * .001f + dz * ray.dx, ray.y * .001f + dz * ray.dy, zMetres);
        }

        static void AcceptMeasurement(Track s, Track parent, SkeletonJoint joint, Vector3 z, double now, bool depthObserved)
        {
            bool tracked = joint.status == 2;
            if (tracked && s.reliableRun >= 1 && !s.missing && s.recovered != now)
            {
                Vector3 step = z - s.measurement;
                Vector3 direction = step.normalized;
                float velAlign = s.v.sqrMagnitude > 1e-4f ? Vector3.Dot(direction, s.v.normalized) : 1f;
                float agreement = Mathf.Min(Vector3.Dot(direction, s.previousStep.normalized), velAlign);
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
            if (parent != null && parent.ready)
            {
                s.parentAtSeen = parent.p;
                s.hasParentAtSeen = true;
            }
            s.measurement = z;
            s.status = joint.status;
            s.orientation = tracked ? joint.orientation : null;
            s.reliableRun = tracked ? Mathf.Min(3, s.reliableRun + 1) : 0;
            s.hasCandidate = s.missing = false;
            s.seen = now;
            if (depthObserved)
            {
                s.depthSeen = now;
                s.depthContradicted = false;
            }
            else s.depthContradicted = true;
        }

        Vector3 ExtrapolateLocal(int index, bool useParent, float age)
        {
            Track s = tracks[index];
            if (s.motionWeight <= 0f || age <= 0f) return s.p;
            float drag = BiomechanicalDrag(index, useParent);
            float horizon = s.motionWeight * DecayedHorizon(age, drag);
            if (!useParent) return s.p + horizon * s.v;

            // Geodesic extrapolation on the parent-relative 2-sphere S^2: keeps bone length
            // strictly invariant and caps open-loop angular excursion at 32 degrees.
            Vector3 bone = s.p - s.parentAtSeen;
            float radius = bone.magnitude;
            if (radius < .015f) return s.p + Vector3.ClampMagnitude(horizon * s.localV, .12f);
            Vector3 unit = bone / radius;
            Vector3 tangentVel = s.localV - Vector3.Dot(s.localV, unit) * unit;
            float tangentSpeed = tangentVel.magnitude;
            if (tangentSpeed < 1e-5f) return s.p;
            float theta = Mathf.Min(32f * Mathf.Deg2Rad, (horizon * tangentSpeed) / radius);
            Vector3 rotatedBone = Mathf.Cos(theta) * bone + (Mathf.Sin(theta) * radius / tangentSpeed) * tangentVel;
            return s.parentAtSeen + rotatedBone;
        }

        Vector3 PredictHierarchy(int index, float ageAtIndex)
        {
            Track s = tracks[index];
            int pIdx = Parent[index];
            bool useParent = s.missing && pIdx >= 0 && tracks[pIdx].ready && s.hasParentAtSeen;
            Vector3 pos = ExtrapolateLocal(index, useParent, ageAtIndex);
            if (!useParent) return pos;
            double targetNow = s.seen + ageAtIndex;
            float parentAge = Mathf.Max(0f, (float)(targetNow - tracks[pIdx].seen));
            Vector3 parentPos = PredictHierarchy(pIdx, parentAge);
            return pos + (parentPos - s.parentAtSeen);
        }

        static Vector3 RecoveryOffset(Track s, double now)
        {
            float t = Mathf.Clamp01((float)(now - s.recovered) / Recovery);
            return (1f - t * t * (3f - 2f * t)) * s.recoveryOffset;
        }

        static bool IsFinite(Vector3 v) => float.IsFinite(v.x) && float.IsFinite(v.y) && float.IsFinite(v.z);

        void RecordManifoldSample(double sampleSeconds)
        {
            var slot = mlpRing[mlpRingHead];
            slot.id = id;
            slot.status = bodyStatus;
            for (int i = 0; i < Count; i++)
            {
                Track s = tracks[i];
                var dst = slot.joints[i];
                if (!s.missing && s.status == 2 && !s.depthContradicted && IsFinite(s.measurement))
                {
                    dst.status = 2;
                    dst.position = s.measurement * 1000f;
                }
                else
                {
                    dst.status = 0;
                    dst.position = Vector3.zero;
                }
            }
            mlpRingTimes[mlpRingHead] = sampleSeconds;
            mlpRingHead = (mlpRingHead + 1) % PoseResidualMlp.Frames;
            if (mlpRingCount < PoseResidualMlp.Frames) mlpRingCount++;
            UpdateManifoldForecast(sampleSeconds);
        }

        void UpdateManifoldForecast(double sampleSeconds)
        {
            mlpForecastValid = false;
            if (manifoldPredictor == null || mlpRingCount < PoseResidualMlp.Frames || IsWholeBodyExpired(sampleSeconds))
                return;
            int start = mlpRingHead;
            bool anyRoot = false;
            for (int t = 0; t < PoseResidualMlp.Frames; t++)
            {
                int idx = (start + t) % PoseResidualMlp.Frames;
                mlpWindow[t] = mlpRing[idx];
                mlpWindowTimes[t] = mlpRingTimes[idx];
                if (mlpWindow[t].joints[RootJoint].status == 2) anyRoot = true;
            }
            double span = mlpWindowTimes[PoseResidualMlp.Frames - 1] - mlpWindowTimes[0];
            if (!anyRoot || span <= 1e-4 || span > MaxManifoldWindowSpan) return;

            manifoldPredictor.Predict(mlpWindow, mlpWindowTimes, mlpFutureMm);
            manifoldPredictor.CopyAnchorCameraMm(mlpAnchorMm);
            for (int i = 0; i < Count; i++)
            {
                Vector3 anchor = mlpAnchorMm[i] * .001f;
                Vector3 h1 = mlpFutureMm[i] * .001f;
                Vector3 h2 = mlpFutureMm[Count + i] * .001f;
                if (!IsFinite(anchor) || !IsFinite(h1) || !IsFinite(h2))
                {
                    mlpForecastValid = false;
                    return;
                }
                mlpAnchorRel[i] = anchor;
                mlpHorizon1Rel[i] = h1;
                mlpHorizon2Rel[i] = h2;
                mlpJointAvailable[i] = manifoldPredictor.WasJointObserved(i);
            }
            mlpAnchorTime = sampleSeconds;
            mlpForecastValid = true;
        }

        Vector3 EvaluateManifoldRelative(int index, float miss, float dtAfterAnchor)
        {
            Vector3 p0 = mlpAnchorRel[index];
            Vector3 p1 = mlpHorizon1Rel[index];
            Vector3 p2 = mlpHorizon2Rel[index];
            float totalAge = Mathf.Max(0f, miss + dtAfterAnchor);
            float t1 = miss + MlpHorizon1;
            float t2 = miss + MlpHorizon2;
            if (totalAge <= 0f) return p0;
            if (totalAge <= t1) return Vector3.Lerp(p0, p1, totalAge / t1);
            if (totalAge <= t2) return Vector3.Lerp(p1, p2, (totalAge - t1) / MlpHorizonStep);
            Vector3 tailVel = Vector3.ClampMagnitude((p2 - p1) / MlpHorizonStep, MaxDerivativeSpeed);
            float drag = BiomechanicalDrag(index, true);
            return p2 + DecayedHorizon(totalAge - t2, drag) * tailVel;
        }

        bool TryEvaluateManifoldPrior(int jointIndex, double now, out Vector3 position)
        {
            position = Vector3.zero;
            if (jointIndex == RootJoint || !mlpForecastValid || !mlpJointAvailable[jointIndex]) return false;
            Track s = tracks[jointIndex];
            Track root = tracks[RootJoint];
            if (!s.ready || !root.ready || s.depthContradicted) return false;
            float rootAge = Mathf.Max(0f, (float)(now - root.seen));
            if (rootAge > Horizon) return false;
            Vector3 pelvisPos = !root.missing && rootAge == 0f ? root.p : PredictHierarchy(RootJoint, rootAge);
            float miss = Mathf.Max(0f, (float)(mlpAnchorTime - s.seen));
            float dt = Mathf.Max(0f, (float)(now - mlpAnchorTime));
            Vector3 rel = EvaluateManifoldRelative(jointIndex, miss, dt);
            if (!IsFinite(rel)) return false;
            position = pelvisPos + rel;
            return true;
        }

        int Estimate(int index, double now, bool displayLead, bool hasPelvis, Vector3 pelvisPos,
            Vector3 pelvisFreshPos, out Vector3 position, out bool manifoldUsed)
        {
            manifoldUsed = false;
            Track s = tracks[index];
            float age = (float)(now - s.seen);
            double depthHorizon = s.depthContradicted ? ContradictedDepthHorizon : Horizon;
            if (!s.ready || age > Horizon || now - s.depthSeen > depthHorizon) { position = Vector3.zero; return 0; }
            float fresh = Mathf.Clamp(1.5f * sampleInterval, .035f, .125f);
            bool reliable = !s.missing && age <= fresh && s.status == 2 && now - s.recovered >= Recovery;

            if (index != RootJoint && hasPelvis && mlpForecastValid && mlpJointAvailable[index] && !s.depthContradicted)
            {
                float dtAfterPacket = Mathf.Max(0f, (float)(now - packetTime));
                if (s.missing)
                {
                    float miss = Mathf.Max(0f, (float)(packetTime - s.seen));
                    position = pelvisPos + EvaluateManifoldRelative(index, miss, dtAfterPacket) + RecoveryOffset(s, now);
                    manifoldUsed = true;
                    return 1;
                }
                if (s.status == 2 && (dtAfterPacket > 0f || (displayLead && reliable)))
                {
                    Vector3 pelvisBase = tracks[RootJoint].p;
                    bool canLead = s.reliableRun >= 3 && now - s.recovered >= Recovery;
                    if (age <= fresh)
                    {
                        if (displayLead)
                        {
                            if (canLead)
                            {
                                float lead = reliable
                                    ? DisplayDelay * Mathf.Clamp01((fresh - age) / (.5f * sampleInterval)) : 0f;
                                Vector3 advance = (pelvisPos - pelvisBase) +
                                    s.motionWeight * (EvaluateManifoldRelative(index, 0f, age + lead) - mlpAnchorRel[index]);
                                position = s.p + Vector3.ClampMagnitude(advance, .08f) + RecoveryOffset(s, now);
                                manifoldUsed = true;
                                return reliable ? 2 : 1;
                            }
                        }
                        else if (dtAfterPacket > 0f)
                        {
                            float alpha = Mathf.Clamp01(dtAfterPacket / MlpHorizon1);
                            Vector3 carried = s.p + (pelvisPos - pelvisBase);
                            Vector3 manifoldTarget = pelvisPos + EvaluateManifoldRelative(index, 0f, age);
                            position = Vector3.Lerp(carried, manifoldTarget, alpha) + RecoveryOffset(s, now);
                            manifoldUsed = true;
                            return reliable ? 2 : 1;
                        }
                    }
                    else
                    {
                        Vector3 posAtFresh = s.p;
                        if (canLead)
                        {
                            Vector3 freshDelta = EvaluateManifoldRelative(index, 0f, fresh) - mlpAnchorRel[index];
                            posAtFresh = s.p + Vector3.ClampMagnitude(
                                (pelvisFreshPos - pelvisBase) + s.motionWeight * freshDelta, .08f);
                        }
                        float blendWindow = Mathf.Max(.015f, MlpHorizon1 - fresh);
                        float alpha = Mathf.Clamp01((age - fresh) / blendWindow);
                        Vector3 carried = posAtFresh + (pelvisPos - pelvisFreshPos);
                        Vector3 manifoldTarget = pelvisPos + EvaluateManifoldRelative(index, 0f, age);
                        position = Vector3.Lerp(carried, manifoldTarget, alpha) + RecoveryOffset(s, now);
                        manifoldUsed = true;
                        return 1;
                    }
                }
            }

            int pIdx = Parent[index];
            bool useParent = s.missing && pIdx >= 0 && tracks[pIdx].ready && s.hasParentAtSeen;
            position = ExtrapolateLocal(index, useParent, age);
            if (!s.missing && s.reliableRun >= 3 && now - s.recovered >= Recovery && s.motionWeight > 0f)
            {
                float freshAge = Mathf.Min(age, fresh);
                // Fade anticipation to zero at expiry. Both consumers then continue the
                // same bounded trajectory, including when the next datagram never arrives.
                float lead = displayLead && reliable
                    ? DisplayDelay * Mathf.Clamp01((fresh - age) / (.5f * sampleInterval)) : 0f;
                var advance = ExtrapolateLocal(index, false, freshAge + lead) - s.p;
                position = s.p + Vector3.ClampMagnitude(advance, .08f);
                if (age > fresh) position += ExtrapolateLocal(index, false, age) - ExtrapolateLocal(index, false, fresh);
            }
            position += RecoveryOffset(s, now);
            return reliable ? 2 : 1;
        }

        bool IsWholeBodyExpired(double now) =>
            id == 0 || double.IsNaN(now) || packetTime - lastBodyTime > EmptyBodyHorizon || now - lastBodyTime > Horizon;

        /// <summary>Returns sensor millimetres in a buffer belonging to this mode. Null after whole-body expiry.</summary>
        public SkeletonBody Sample(double secondsAfterPacket, bool displayLead = false)
        {
            double now = packetTime + Math.Max(0, secondsAfterPacket);
            if (IsWholeBodyExpired(now)) return null;
            SkeletonBody result = displayLead ? display : combat;
            result.id = id;
            result.status = bodyStatus;

            var rootDst = result.joints[RootJoint];
            rootDst.status = Estimate(RootJoint, now, displayLead, false, Vector3.zero, Vector3.zero,
                out rootDst.position, out usedManifold[RootJoint]);
            rootDst.orientation = rootDst.status == 2 ? tracks[RootJoint].orientation : null;
            bool hasPelvis = rootDst.status != 0;
            Vector3 pelvisPos = rootDst.position;
            Vector3 pelvisFreshPos = pelvisPos;
            if (hasPelvis && mlpForecastValid && !tracks[RootJoint].missing)
            {
                float fresh = Mathf.Clamp(1.5f * sampleInterval, .035f, .125f);
                if ((float)(now - tracks[RootJoint].seen) > fresh)
                    Estimate(RootJoint, tracks[RootJoint].seen + fresh, false, false, Vector3.zero, Vector3.zero,
                        out pelvisFreshPos, out _);
            }

            bool hasPosition = hasPelvis;
            for (int i = 0; i < Count; i++)
            {
                if (i == RootJoint) continue;
                var dst = result.joints[i];
                dst.status = Estimate(i, now, displayLead, hasPelvis, pelvisPos, pelvisFreshPos,
                    out dst.position, out usedManifold[i]);
                dst.orientation = dst.status == 2 ? tracks[i].orientation : null;
                hasPosition |= dst.status != 0;
            }
            if (!hasPosition) return null;
            // Apply hierarchical parent translation from pelvis outward for biomechanical
            // fallback joints; manifold forecasts already carry parent and pelvis motion.
            ApplyParentTranslation(result.joints);
            bool withinManifoldHorizon = mlpForecastValid && now - packetTime <= MlpHorizon2 + 1e-4;
            foreach (int i in Trunk)
                if (!(withinManifoldHorizon && usedManifold[i])) ProjectBone(result.joints, i);
            for (int armOrLeg = 0; armOrLeg < Middle.Length; armOrLeg++)
                ProjectLimb(result.joints, armOrLeg, withinManifoldHorizon);
            if (!(withinManifoldHorizon && usedManifold[(int)JointType.LeftHand]))
                ProjectBone(result.joints, (int)JointType.LeftHand);
            if (!(withinManifoldHorizon && usedManifold[(int)JointType.RightHand]))
                ProjectBone(result.joints, (int)JointType.RightHand);
            foreach (var joint in result.joints) joint.position *= 1000f;
            return result;
        }

        void ApplyParentTranslation(SkeletonJoint[] joints)
        {
            foreach (int i in HierarchyOrder)
            {
                if (usedManifold[i]) continue;
                Track child = tracks[i];
                int p = Parent[i];
                if (!child.missing || joints[i].status == 0 || p < 0 || joints[p].status == 0 || !tracks[p].ready || !child.hasParentAtSeen)
                    continue;
                joints[i].position += joints[p].position - child.parentAtSeen;
            }
        }

        /// <summary>Independent pre-fusion wrist estimate in sensor millimetres, with no render lead.</summary>
        public bool TryPredictPosition(JointType type, double secondsAfterPacket, out Vector3 millimeters)
        {
            millimeters = Vector3.zero;
            double now = packetTime + Math.Max(0, secondsAfterPacket);
            int idx = (int)type;
            if ((uint)idx >= Count || IsWholeBodyExpired(now)) return false;
            bool hasPelvis = false;
            Vector3 pelvisPos = Vector3.zero, pelvisFreshPos = Vector3.zero;
            if (idx != RootJoint && Estimate(RootJoint, now, false, false, Vector3.zero, Vector3.zero, out pelvisPos, out _) != 0)
            {
                hasPelvis = true;
                pelvisFreshPos = pelvisPos;
                if (mlpForecastValid && !tracks[RootJoint].missing)
                {
                    float fresh = Mathf.Clamp(1.5f * sampleInterval, .035f, .125f);
                    if ((float)(now - tracks[RootJoint].seen) > fresh)
                        Estimate(RootJoint, tracks[RootJoint].seen + fresh, false, false, Vector3.zero, Vector3.zero,
                            out pelvisFreshPos, out _);
                }
            }
            if (Estimate(idx, now, false, hasPelvis, pelvisPos, pelvisFreshPos, out var point, out bool usedMlp) == 0)
                return false;
            int pIdx = Parent[idx];
            if (!usedMlp && tracks[idx].missing && pIdx >= 0 && tracks[pIdx].ready && tracks[idx].hasParentAtSeen)
            {
                float parentAge = Mathf.Max(0f, (float)(now - tracks[pIdx].seen));
                if (parentAge <= Horizon)
                    point += PredictHierarchy(pIdx, parentAge) - tracks[idx].parentAtSeen;
            }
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
                if (lengths[i] > 0f && Mathf.Abs(length - lengths[i]) > AnatomyOutlierRatio * lengths[i]) continue;
                lengths[i] = lengths[i] == 0f ? length : lengths[i] + .035f * Mathf.Clamp(length - lengths[i], -.035f, .035f);
                directions[i] = delta / length;
            }
            for (int i = 0; i < Middle.Length; i++)
            {
                int mid = Middle[i], tip = Tip[i];
                if (Measured(Parent[mid]) && Measured(mid))
                    TransportBendNormal(i, directions[mid]);
                if (!Measured(Parent[mid]) || !Measured(mid) || !Measured(tip)) continue;
                Vector3 normal = Vector3.Cross(directions[mid], directions[tip]);
                if (normal.sqrMagnitude > .04f)
                {
                    Vector3 unit = normal.normalized;
                    bendNormals[i] = bendNormals[i].sqrMagnitude > .25f
                        ? SlerpUnit(bendNormals[i], unit, .35f) : unit;
                    upperAxes[i] = directions[mid];
                }
            }
        }

        void TransportBendNormal(int limbIndex, Vector3 currentUpper)
        {
            if (currentUpper.sqrMagnitude < .25f || bendNormals[limbIndex].sqrMagnitude < .25f) return;
            Vector3 prevUpper = upperAxes[limbIndex];
            float dot = Vector3.Dot(prevUpper, currentUpper);
            if (prevUpper.sqrMagnitude > .25f && dot > -.999f)
            {
                // Exact minimal-arc parallel transport for n perp prevUpper: zero native ECall overhead.
                Vector3 n = bendNormals[limbIndex];
                Vector3 transported = n - (Vector3.Dot(n, currentUpper) / (1f + dot)) * (prevUpper + currentUpper);
                transported = Vector3.ProjectOnPlane(transported, currentUpper);
                if (transported.sqrMagnitude > 1e-6f) bendNormals[limbIndex] = transported.normalized;
            }
            upperAxes[limbIndex] = currentUpper;
        }

        static Vector3 SlerpUnit(Vector3 a, Vector3 b, float t)
        {
            float dot = Mathf.Clamp(Vector3.Dot(a, b), -1f, 1f);
            if (dot > .9995f) return Vector3.Lerp(a, b, t).normalized;
            if (dot < -.9995f) return Vector3.Lerp(a, Perpendicular(a, Vector3.zero), t).normalized;
            float theta = Mathf.Acos(dot) * t;
            Vector3 tangent = (b - a * dot).normalized;
            return (a * Mathf.Cos(theta) + tangent * Mathf.Sin(theta)).normalized;
        }

        bool Measured(int i) => !tracks[i].missing && tracks[i].status == 2;

        void ProjectBone(SkeletonJoint[] joints, int i)
        {
            var child = joints[i];
            var parent = joints[Parent[i]];
            if (child.status == 0 || parent.status == 0 || lengths[i] <= 0f) return;
            Vector3 delta = child.position - parent.position;
            if (child.status == 2)
            {
                float dist = delta.magnitude;
                if (dist > 1e-6f)
                {
                    float clamped = Mathf.Clamp(dist, (1f - SoftBoneTolerance) * lengths[i], (1f + SoftBoneTolerance) * lengths[i]);
                    if (Mathf.Abs(clamped - dist) > 1e-6f) child.position = parent.position + (clamped / dist) * delta;
                }
                return;
            }
            child.position = parent.position + lengths[i] * (delta.sqrMagnitude > 1e-8f ? delta.normalized : directions[i]);
        }

        void ProjectLimb(SkeletonJoint[] joints, int index, bool withinManifoldHorizon)
        {
            int m = Middle[index], e = Tip[index];
            var start = joints[Parent[m]];
            var mid = joints[m];
            var end = joints[e];
            if (mid.status == 2 && end.status == 2)
            {
                if (!(withinManifoldHorizon && usedManifold[m])) ProjectBone(joints, m);
                if (!(withinManifoldHorizon && usedManifold[e])) ProjectBone(joints, e);
                return;
            }
            if (usedManifold[m] && usedManifold[e] && start.status != 0 && mid.status != 0 && end.status != 0 &&
                lengths[m] > 0f && lengths[e] > 0f)
            {
                if (!withinManifoldHorizon)
                {
                    ProjectBone(joints, m);
                    ProjectBone(joints, e);
                }
                Vector3 u = (mid.position - start.position).normalized;
                Vector3 l = (end.position - mid.position).normalized;
                if (u.sqrMagnitude > .5f && l.sqrMagnitude > .5f && Vector3.Angle(u, l) * Mathf.Deg2Rad > MaxFlex)
                {
                    float lowerLen = Vector3.Distance(end.position, mid.position);
                    if (lowerLen < 1e-4f) lowerLen = lengths[e];
                    Vector3 bend = Vector3.ProjectOnPlane(l, u);
                    Vector3 dir = bend.sqrMagnitude > 1e-6f ? bend.normalized
                        : Perpendicular(u, Vector3.Cross(bendNormals[index], u));
                    end.position = mid.position + lowerLen * (Mathf.Cos(MaxFlex) * u + Mathf.Sin(MaxFlex) * dir);
                }
                return;
            }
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
                ProjectBone(joints, m);
                upper = mid.position - start.position;
                // Keep the measured elbow/knee as the pivot of the inferred distal bone,
                // parallel-transporting the previous bend normal instead of snapping flex to 0.
                upper = upper.sqrMagnitude > 1e-8f ? upper.normalized : directions[m];
                TransportBendNormal(index, upper);
                lower = lower.sqrMagnitude > 1e-8f ? lower.normalized : directions[e];
                float flex = Mathf.Min(MaxFlex, Vector3.Angle(upper, lower) * Mathf.Deg2Rad);
                Vector3 bend = Vector3.ProjectOnPlane(lower, upper);
                Vector3 remembered = Vector3.Cross(bendNormals[index], upper);
                float bendMag = bend.magnitude;
                if (bendMag > 1e-4f)
                {
                    Vector3 bendDir = bend / bendMag;
                    // Only blend with the parallel-transported plane near collinearity (flex < ~3 deg)
                    // so inferred joints do not whip sideways when toggling status 2 <-> 1.
                    if (remembered.sqrMagnitude > 1e-4f && bendMag < .05f)
                    {
                        float weight = Mathf.InverseLerp(.002f, .05f, bendMag);
                        bendDir = SlerpUnit(remembered.normalized, bendDir, weight);
                    }
                    if (bendMag > .08f)
                    {
                        Vector3 updatedNormal = Vector3.Cross(upper, bendDir);
                        if (updatedNormal.sqrMagnitude > 1e-4f)
                            bendNormals[index] = bendNormals[index].sqrMagnitude > .25f
                                ? SlerpUnit(bendNormals[index], updatedNormal.normalized, .25f)
                                : updatedNormal.normalized;
                    }
                    bend = bendDir;
                }
                else
                {
                    bend = Perpendicular(upper, remembered);
                }
                end.position = mid.position + b * (Mathf.Cos(flex) * upper + Mathf.Sin(flex) * bend);
                return;
            }
            // Two-bone IK keeps a visible wrist/ankle as the target. During a full
            // dropout its predicted endpoint drives the same constrained triangle.
            Vector3 span = end.position - start.position;
            Vector3 axis = span.sqrMagnitude > 1e-8f ? span.normalized : directions[m];
            TransportBendNormal(index, axis);
            float minReach = Mathf.Sqrt(a * a + b * b + 2f * a * b * Mathf.Cos(MaxFlex));
            float reach = Mathf.Clamp(span.magnitude, minReach, a + b);
            float along = (a * a - b * b + reach * reach) / (2f * reach);
            Vector3 pole = Vector3.ProjectOnPlane(upper, axis);
            Vector3 previous = Vector3.Cross(axis, bendNormals[index]);
            if (pole.sqrMagnitude < 1e-6f || (index >= 2 && Vector3.Dot(pole, previous) < 0f))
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
