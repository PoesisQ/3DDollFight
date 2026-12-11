using System;
using System.IO;
using UnityEngine;

namespace AstraUnity
{
    /// <summary>
    /// Real-time C# inference for DCT-Manifold-siMLPe: SO(2) body-centric canonicalization,
    /// bilateral anatomical symmetry, 4-mode causal DCT-II frequency denoising, bias-free odd
    /// equivariant motion basis with biomechanical/depth context gating, and hierarchical S^2
    /// spherical manifold reconstruction. Matches tools/pose_prediction/evaluate.py (&lt; 0.001 mm).
    /// </summary>
    public sealed class PoseResidualMlp
    {
        public const int Frames = 8, Joints = 19, MotDim = 14, CtxDim = 16, Hidden = 32, Horizons = 2, DctModes = 4;
        public const int ParameterCount = MotDim * Hidden + CtxDim * Hidden + Hidden + Hidden * Horizons;
        public const int ExpectedByteCount = sizeof(float) * ParameterCount;
        public const string DefaultResourcePath = "DollFight/PosePrediction/pose-mlp";

        const int RootJoint = 9;
        const float ResidualCap = .30f;

        static readonly int[] Parent = { 18, 8, 1, 2, 16, 1, 5, 17, 9, -1, 9, 10, 11, 9, 13, 14, 3, 6, 1 };
        static readonly int[] ParentSafe = { 18, 8, 1, 2, 16, 1, 5, 17, 9, 9, 9, 10, 11, 9, 13, 14, 3, 6, 1 };
        static readonly int[] RootFirst = { 9, 8, 1, 18, 0, 2, 3, 16, 4, 5, 6, 17, 7, 10, 11, 12, 13, 14, 15 };
        static readonly int[] Mirror = { 0, 1, 5, 6, 7, 2, 3, 4, 8, 9, 13, 14, 15, 10, 11, 12, 17, 16, 18 };
        static readonly int[] LimbRoot = { -1, -1, -1, 2, 2, -1, 5, 5, -1, -1, -1, 10, 10, -1, 13, 13, 2, 5, -1 };
        static readonly float[] RestY = { 1f, 1f, 0f, -1f, -1f, 0f, -1f, -1f, 1f, 0f, 0f, -1f, -1f, 0f, -1f, -1f, -1f, -1f, 1f };
        static readonly float[] DefaultLen = { .10f, .22f, .19f, .28f, .07f, .19f, .28f, .07f, .16f, 0f, .14f, .41f, .40f, .14f, .41f, .40f, .25f, .25f, .11f };
        static readonly float[] GroupTrunk = { 1f, 1f, 0f, 0f, 0f, 0f, 0f, 0f, 1f, 1f, 0f, 0f, 0f, 0f, 0f, 0f, 0f, 0f, 1f };
        static readonly float[] GroupProx = { 0f, 0f, 1f, 0f, 0f, 1f, 0f, 0f, 0f, 0f, 1f, 0f, 0f, 1f, 0f, 0f, 0f, 0f, 0f };
        static readonly float[] GroupMid = { 0f, 0f, 0f, 1f, 0f, 0f, 1f, 0f, 0f, 0f, 0f, 1f, 0f, 0f, 1f, 0f, 0f, 0f, 0f };
        static readonly float[] GroupDist = { 0f, 0f, 0f, 0f, 1f, 0f, 0f, 1f, 0f, 0f, 0f, 0f, 1f, 0f, 0f, 1f, 1f, 1f, 0f };
        static readonly float[,] DctBasis = BuildDctBasis();

        readonly float[] wMot = new float[MotDim * Hidden];
        readonly float[] wCtx = new float[CtxDim * Hidden];
        readonly float[] bCtx = new float[Hidden];
        readonly float[] vOut = new float[Hidden * Horizons];

        // Pre-allocated scratch buffers so warm inference allocates zero GC memory.
        readonly float[] motBuf = new float[MotDim], ctxBuf = new float[CtxDim], zBuf = new float[Hidden];
        readonly float[,,] rawOut = new float[Horizons, Joints, 3];
        readonly Vector3[] rootMmFrame = new Vector3[Frames];
        readonly Vector3[,] rel = new Vector3[Frames, Joints];
        readonly Vector3[,] carried = new Vector3[Frames, Joints];
        readonly Vector3[,] bodyCarried = new Vector3[Frames, Joints];
        readonly Vector3[,] localBone = new Vector3[Frames, Joints];
        readonly Vector3[,] dctPelvis = new Vector3[DctModes, Joints];
        readonly Vector3[,] dctLocal = new Vector3[DctModes, Joints];
        readonly bool[,] vis = new bool[Frames, Joints];
        readonly Vector3[] anchor = new Vector3[Joints];
        readonly Vector3[] anchorCameraMm = new Vector3[Joints];
        readonly float[] rawBoneLen = new float[Joints], boneLen = new float[Joints], obsGate = new float[Joints];
        readonly int[] firstSeen = new int[Joints], lastSeen = new int[Joints];
        readonly Vector3[,] pred = new Vector3[Horizons, Joints];

        static float[,] BuildDctBasis()
        {
            var basis = new float[DctModes, Frames];
            for (int k = 0; k < DctModes; k++)
            {
                double weight = k == 0 ? Math.Sqrt(1.0 / Frames) : Math.Sqrt(2.0 / Frames);
                for (int t = 0; t < Frames; t++)
                    basis[k, t] = (float)(weight * Math.Cos(Math.PI * (2 * t + 1) * k / (2.0 * Frames)));
            }
            return basis;
        }

        public PoseResidualMlp(string path)
        {
            if (string.IsNullOrEmpty(path))
                throw new ArgumentException("Model weight path must not be empty.", nameof(path));
            using var stream = File.OpenRead(path);
            LoadWeights(stream);
        }

        public PoseResidualMlp(byte[] weights)
        {
            if (weights == null)
                throw new ArgumentNullException(nameof(weights));
            using var stream = new MemoryStream(weights, writable: false);
            LoadWeights(stream);
        }

        public static byte[] TryLoadDefaultWeights()
        {
            var asset = Resources.Load<TextAsset>(DefaultResourcePath);
            return asset != null ? asset.bytes : null;
        }

        public static PoseResidualMlp TryLoadDefault()
        {
            byte[] weights = TryLoadDefaultWeights();
            return weights != null ? new PoseResidualMlp(weights) : null;
        }

        void LoadWeights(Stream stream)
        {
            using var reader = new BinaryReader(stream);
            if (reader.BaseStream.Length != ExpectedByteCount)
                throw new InvalidDataException($"Expected {ExpectedByteCount} bytes in the equivariant manifold MLP.");
            foreach (float[] layer in new[] { wMot, wCtx, bCtx, vOut })
                for (int i = 0; i < layer.Length; i++)
                {
                    layer[i] = reader.ReadSingle();
                    if (!float.IsFinite(layer[i])) throw new InvalidDataException("Non-finite MLP weight.");
                }
        }

        /// <summary>True when joint <paramref name="jointIndex"/> was observed at least once in the last predicted window.</summary>
        public bool WasJointObserved(int jointIndex) =>
            (uint)jointIndex < Joints && firstSeen[jointIndex] >= 0;

        /// <summary>Copies the last window's pelvis-relative anchor pose in camera millimetres.</summary>
        public void CopyAnchorCameraMm(Vector3[] destination)
        {
            if (destination == null || destination.Length < Joints)
                throw new ArgumentException("Expected at least 19 joint slots.", nameof(destination));
            Array.Copy(anchorCameraMm, destination, Joints);
        }

        /// <summary>Eight chronological SDK samples in mm. Output is pelvis-relative mm in SDK order,
        /// first 19 joints at 2/30 s then 19 at 3/30 s. Reuses all internal buffers.</summary>
        public void Predict(SkeletonBody[] history, double[] seconds, Vector3[] future)
        {
            if (history == null || seconds == null || future == null ||
                history.Length != Frames || seconds.Length != Frames || future.Length != Horizons * Joints)
                throw new ArgumentException("Expected 8 body samples, 8 times, and 38 output positions.");

            // 1. Extract pelvis-relative observations in metres & sensor depth context.
            for (int j = 0; j < Joints; j++) { firstSeen[j] = -1; lastSeen[j] = -1; }
            double zSum = 0.0;
            int zCount = 0;
            for (int t = 0; t < Frames; t++)
            {
                var body = history[t];
                var root = body?.Joint(JointType.BaseSpine);
                bool rootOk = Visible(root);
                Vector3 rootMm = rootOk ? root.position : Vector3.zero;
                rootMmFrame[t] = rootMm;
                if (rootOk) { zSum += (double)(rootMm.z * .001f); zCount++; }
                for (int j = 0; j < Joints; j++)
                {
                    var joint = body?.Joint((JointType)j);
                    bool ok = rootOk && Visible(joint);
                    vis[t, j] = ok;
                    rel[t, j] = ok ? (joint.position - rootMm) * .001f : Vector3.zero;
                    if (ok)
                    {
                        if (firstSeen[j] < 0) firstSeen[j] = t;
                        lastSeen[j] = t;
                    }
                }
            }
            double zRoot = zCount > 0 ? Math.Clamp(zSum / zCount, 1.2, 4.5) : 2.2;
            float depthFactor = (float)Math.Clamp((zRoot / 2.2) * (zRoot / 2.2) - 1.0, -0.6, 2.5);

            // 2. Causal window bone-length estimation with contralateral anatomical symmetry.
            rawBoneLen[RootJoint] = 0f;
            for (int j = 0; j < Joints; j++)
            {
                if (j == RootJoint) continue;
                int p = Parent[j];
                double sum = 0.0;
                int count = 0;
                for (int t = 0; t < Frames; t++)
                {
                    if (!vis[t, j] || !vis[t, p]) continue;
                    float d = Norm(rel[t, j] - rel[t, p]);
                    if (d > .015f && d < .95f) { sum += d; count++; }
                }
                rawBoneLen[j] = count > 0 ? (float)(sum / count) : 0f;
            }
            for (int j = 0; j < Joints; j++)
                boneLen[j] = rawBoneLen[j] > 0f ? rawBoneLen[j] : rawBoneLen[Mirror[j]];

            // 3. Causal kinematic-tree carry-forward (forward + early backfill without startup jumps).
            bool anyRoot = firstSeen[RootJoint] >= 0;
            for (int idx = 0; idx < Joints; idx++)
            {
                int j = RootFirst[idx];
                if (j == RootJoint || firstSeen[j] < 0)
                {
                    for (int t = 0; t < Frames; t++) carried[t, j] = Vector3.zero;
                    continue;
                }
                int p = Parent[j];
                bool parentSeen = firstSeen[p] >= 0;
                float L = boneLen[j];
                int tFirst = firstSeen[j];
                carried[tFirst, j] = rel[tFirst, j];
                for (int t = tFirst + 1; t < Frames; t++)
                {
                    if (vis[t, j]) { carried[t, j] = rel[t, j]; continue; }
                    Vector3 cur = parentSeen ? carried[t - 1, j] + (carried[t, p] - carried[t - 1, p]) : carried[t - 1, j];
                    if (parentSeen && L > .015f)
                    {
                        Vector3 bone = cur - carried[t, p];
                        float norm = Norm(bone);
                        if (norm > 1e-6f) cur = carried[t, p] + bone * (L / norm);
                    }
                    carried[t, j] = cur;
                }
                for (int t = tFirst - 1; t >= 0; t--)
                {
                    Vector3 cur = parentSeen ? carried[t + 1, j] + (carried[t, p] - carried[t + 1, p]) : carried[t + 1, j];
                    if (parentSeen && L > .015f)
                    {
                        Vector3 bone = cur - carried[t, p];
                        float norm = Norm(bone);
                        if (norm > 1e-6f) cur = carried[t, p] + bone * (L / norm);
                    }
                    carried[t, j] = cur;
                }
            }

            // 4. SO(2) gravity-aligned body-centric canonicalization & bilateral mirror fallback.
            double latX = 0.0, latZ = 0.0;
            if (firstSeen[2] >= 0 && firstSeen[5] >= 0)
                for (int t = 0; t < Frames; t++)
                {
                    latX += (double)carried[t, 2].x - carried[t, 5].x;
                    latZ += (double)carried[t, 2].z - carried[t, 5].z;
                }
            if (firstSeen[10] >= 0 && firstSeen[13] >= 0)
                for (int t = 0; t < Frames; t++)
                {
                    latX += (double)carried[t, 10].x - carried[t, 13].x;
                    latZ += (double)carried[t, 10].z - carried[t, 13].z;
                }
            double latNorm = Math.Sqrt(latX * latX + latZ * latZ);
            float ux = latNorm > 1e-4 ? (float)(latX / latNorm) : 1f;
            float uz = latNorm > 1e-4 ? (float)(latZ / latNorm) : 0f;

            for (int t = 0; t < Frames; t++)
                for (int j = 0; j < Joints; j++)
                    bodyCarried[t, j] = firstSeen[j] >= 0 ? ToBody(carried[t, j], ux, uz) : Vector3.zero;

            for (int idx = 1; idx < Joints; idx++)
            {
                int j = RootFirst[idx];
                if (firstSeen[j] >= 0) continue;
                if (!anyRoot)
                {
                    for (int t = 0; t < Frames; t++) bodyCarried[t, j] = Vector3.zero;
                    continue;
                }
                int p = Parent[j], m = Mirror[j], mp = Parent[m];
                float L = boneLen[j] > .015f ? boneLen[j] : DefaultLen[j];
                Vector3 grav = new Vector3(0f, RestY[j] * L, 0f);
                bool canMirror = m != j && firstSeen[m] >= 0 && mp >= 0 && firstSeen[mp] >= 0;
                for (int t = 0; t < Frames; t++)
                {
                    if (canMirror)
                    {
                        Vector3 bm = bodyCarried[t, m] - bodyCarried[t, mp];
                        Vector3 refl = new Vector3(-bm.x, bm.y, bm.z);
                        Vector3 blend = RestY[j] != 0f ? .65f * refl + .35f * grav : refl;
                        float n = Norm(blend);
                        bodyCarried[t, j] = bodyCarried[t, p] + (n > 1e-6f ? blend * (L / n) : grav);
                    }
                    else bodyCarried[t, j] = bodyCarried[t, p] + grav;
                }
            }
            for (int j = 0; j < Joints; j++)
            {
                anchor[j] = bodyCarried[Frames - 1, j];
                anchorCameraMm[j] = FromBody(anchor[j], ux, uz) * 1000f;
            }

            // 5. Local bone trajectories & 4-mode causal DCT-II coefficients.
            for (int t = 0; t < Frames; t++)
            {
                localBone[t, RootJoint] = Vector3.zero;
                for (int j = 0; j < Joints; j++)
                    if (j != RootJoint) localBone[t, j] = bodyCarried[t, j] - bodyCarried[t, Parent[j]];
            }
            for (int k = 0; k < DctModes; k++)
            {
                for (int j = 0; j < Joints; j++)
                {
                    double px = 0.0, py = 0.0, pz = 0.0;
                    double lx = 0.0, ly = 0.0, lz = 0.0;
                    Vector3 ancP = anchor[j], ancL = localBone[Frames - 1, j];
                    for (int t = 0; t < Frames; t++)
                    {
                        double basis = DctBasis[k, t];
                        Vector3 dp = bodyCarried[t, j] - ancP;
                        Vector3 dl = localBone[t, j] - ancL;
                        px += basis * dp.x; py += basis * dp.y; pz += basis * dp.z;
                        lx += basis * dl.x; ly += basis * dl.y; lz += basis * dl.z;
                    }
                    dctPelvis[k, j] = new Vector3((float)px, (float)py, (float)pz);
                    dctLocal[k, j] = new Vector3((float)lx, (float)ly, (float)lz);
                }
            }

            // 6. Per-(joint, axis) equivariant motion & context-gated forward pass.
            float tEnd = (float)seconds[Frames - 1];
            float cadence = (float)Math.Clamp(((seconds[Frames - 1] - seconds[0]) / (7.0 / 30.0)) - 1.0, -0.5, 1.5);
            float camX = Math.Abs(uz), camZ = Math.Abs(ux);

            for (int j = 0; j < Joints; j++)
            {
                int p = Parent[j];
                int ps = ParentSafe[j];
                float cf = 0f;
                if (j != RootJoint && p != RootJoint)
                {
                    Vector3 b1 = localBone[Frames - 1, j], b0 = localBone[Frames - 1, p];
                    float n1 = Norm(b1), n0 = Norm(b0);
                    if (n1 > 1e-4f && n0 > 1e-4f)
                    {
                        double dot = (double)b1.x * b0.x + (double)b1.y * b0.y + (double)b1.z * b0.z;
                        cf = Mathf.Clamp((float)(dot / ((double)n1 * n0)), -1f, 1f);
                    }
                }

                int lr = LimbRoot[j];
                float extRatio = 0f, radOut = 0f;
                if (lr >= 0)
                {
                    double clen = lr == 2 ? (double)boneLen[3] + boneLen[16] + (j == 4 ? boneLen[4] : 0f)
                                : lr == 5 ? (double)boneLen[6] + boneLen[17] + (j == 7 ? boneLen[7] : 0f)
                                : lr == 10 ? (double)boneLen[11] + boneLen[12]
                                : (double)boneLen[14] + boneLen[15];
                    Vector3 span = anchor[j] - anchor[lr];
                    double dist = Norm(span);
                    if (clen > 0.10 && dist > 1e-4)
                    {
                        extRatio = (float)Math.Clamp(dist / clen, 0.0, 1.2);
                        Vector3 vTr = -dctPelvis[1, j];
                        double radDot = ((double)vTr.x * span.x + (double)vTr.y * span.y + (double)vTr.z * span.z) / dist;
                        radOut = (float)Math.Clamp(radDot * 12.0, -2.0, 2.0);
                    }
                }

                float miss;
                if (lastSeen[j] >= 0)
                {
                    miss = Mathf.Clamp(tEnd - (float)seconds[lastSeen[j]], 0f, .5f);
                    obsGate[j] = j == RootJoint ? 0f : Mathf.Clamp01(1f - (miss - .10f) / .22f);
                }
                else
                {
                    miss = .5f;
                    obsGate[j] = 0f;
                }

                float lf = (float)Math.Clamp((double)Norm(dctPelvis[1, j]) * 12.0, 0.0, 3.0);
                Vector3 accel = bodyCarried[7, j] - 2f * bodyCarried[6, j] + bodyCarried[5, j];
                float hf = (float)Math.Clamp((double)Norm(accel) * 15.0, 0.0, 3.0);

                ctxBuf[0] = 1f;
                ctxBuf[1] = vis[7, j] ? 1f : 0f;
                ctxBuf[2] = vis[6, j] ? 1f : 0f;
                ctxBuf[3] = miss * 4f;
                ctxBuf[4] = cf;
                ctxBuf[5] = extRatio;
                ctxBuf[6] = radOut;
                ctxBuf[7] = lf;
                ctxBuf[8] = hf;
                ctxBuf[9] = depthFactor;
                ctxBuf[11] = cadence;
                ctxBuf[12] = GroupTrunk[j];
                ctxBuf[13] = GroupProx[j];
                ctxBuf[14] = GroupMid[j];
                ctxBuf[15] = GroupDist[j];

                for (int c = 0; c < 3; c++)
                {
                    ctxBuf[10] = c == 0 ? camX : (c == 1 ? 0f : camZ);
                    for (int k = 0; k < DctModes; k++)
                    {
                        motBuf[k] = GetAxis(dctPelvis[k, j], c) * 10f;
                        motBuf[4 + k] = GetAxis(dctLocal[k, j], c) * 10f;
                        motBuf[8 + k] = GetAxis(dctPelvis[k, ps], c) * 10f;
                    }
                    motBuf[12] = (GetAxis(bodyCarried[6, j], c) - GetAxis(anchor[j], c)) * 15f;
                    motBuf[13] = (GetAxis(bodyCarried[5, j], c) - GetAxis(anchor[j], c)) * 10f;

                    for (int hIdx = 0; hIdx < Hidden; hIdx++)
                    {
                        double sumM = 0.0;
                        for (int i = 0; i < MotDim; i++) sumM += (double)motBuf[i] * wMot[i * Hidden + hIdx];
                        float hm = (float)Math.Tanh((float)sumM);

                        double sumC = bCtx[hIdx];
                        for (int i = 0; i < CtxDim; i++) sumC += (double)ctxBuf[i] * wCtx[i * Hidden + hIdx];
                        float preC = .5f * (float)sumC;
                        float gc = 1f + (float)Math.Tanh(preC);
                        zBuf[hIdx] = hm * gc;
                    }
                    for (int hz = 0; hz < Horizons; hz++)
                    {
                        double sumO = 0.0;
                        for (int hIdx = 0; hIdx < Hidden; hIdx++) sumO += (double)zBuf[hIdx] * vOut[hIdx * Horizons + hz];
                        rawOut[hz, j, c] = (float)sumO;
                    }
                }
            }

            // 7. Hierarchical S^2 spherical manifold reconstruction & inverse SO(2) transform to camera mm.
            for (int hz = 0; hz < Horizons; hz++)
            {
                pred[hz, RootJoint] = Vector3.zero;
                for (int idx = 1; idx < Joints; idx++)
                {
                    int j = RootFirst[idx];
                    int p = Parent[j];
                    Vector3 bAnc = anchor[j] - anchor[p];
                    float g = obsGate[j];
                    Vector3 res = g > 0f
                        ? new Vector3(
                            ResidualCap * (float)Math.Tanh(rawOut[hz, j, 0] / ResidualCap) * g,
                            ResidualCap * (float)Math.Tanh(rawOut[hz, j, 1] / ResidualCap) * g,
                            ResidualCap * (float)Math.Tanh(rawOut[hz, j, 2] / ResidualCap) * g)
                        : Vector3.zero;
                    Vector3 bNew = bAnc + res;
                    float L = boneLen[j];
                    if (L > .015f && firstSeen[j] >= 0 && firstSeen[p] >= 0)
                    {
                        float norm = Norm(bNew);
                        if (norm > 1e-6f)
                        {
                            float targetLen = !vis[Frames - 1, j] ? L : Mathf.Clamp(norm, .95f * L, 1.05f * L);
                            bNew *= targetLen / norm;
                        }
                    }
                    pred[hz, j] = pred[hz, p] + bNew;
                }
                for (int j = 0; j < Joints; j++)
                    future[hz * Joints + j] = FromBody(pred[hz, j], ux, uz) * 1000f;
            }
        }

        static float GetAxis(Vector3 v, int c) => c == 0 ? v.x : (c == 1 ? v.y : v.z);

        static Vector3 ToBody(Vector3 v, float ux, float uz) =>
            new Vector3((float)((double)v.x * ux + (double)v.z * uz), v.y, (float)(-(double)v.x * uz + (double)v.z * ux));

        static Vector3 FromBody(Vector3 v, float ux, float uz) =>
            new Vector3((float)((double)v.x * ux - (double)v.z * uz), v.y, (float)((double)v.x * uz + (double)v.z * ux));

        static float Norm(Vector3 v) => (float)Math.Sqrt((double)v.x * v.x + (double)v.y * v.y + (double)v.z * v.z);

        static bool Visible(SkeletonJoint joint) => joint != null && joint.status == 2 &&
            float.IsFinite(joint.position.x) && float.IsFinite(joint.position.y) && float.IsFinite(joint.position.z);
    }
}
