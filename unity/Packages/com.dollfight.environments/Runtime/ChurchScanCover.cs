using GaussianSplatting.Runtime;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace DollFight.Environments
{
    internal static class ChurchScanCover
    {
        const int Width = 100, Bands = 5;
        const float Cell = .20f;

        internal static void Build(GaussianSplatRenderer scan, LiveDuelController live)
        {
            var sample = Resources.Load<ComputeShader>("ChurchCoverGrid");
            int kernel = sample.FindKernel("SampleChurch");
            var counts = new uint[Width * Width * Bands];
            using (var buffer = new GraphicsBuffer(GraphicsBuffer.Target.Structured, counts.Length, sizeof(uint)))
            {
                buffer.SetData(counts);
                scan.BindGeometry(sample, kernel);
                sample.SetInt("_GridWidth", Width);
                sample.SetFloat("_CellSize", Cell);
                sample.SetBuffer(kernel, "_Counts", buffer);
                sample.Dispatch(kernel, (scan.splatCount + 255) / 256, 1, 1);
                buffer.GetData(counts);
            }
            var solid = new bool[Width, Width];
            var floor = new bool[Width, Width];
            for (int z = 1; z < Width - 1; z++)
            for (int x = 1; x < Width - 1; x++)
            {
                floor[x,z] = Nearby(counts, x, z, 0) >= 3;
                int supported = 0, occupied = 0;
                for (int band = 1; band < Bands; band++)
                {
                    if (Nearby(counts, x, z, band) >= 4) supported++;
                    if (counts[(z * Width + x) * Bands + band] >= 1) occupied++;
                }
                solid[x,z] = supported == 4 && occupied >= 2;
            }

            // Keep the closest flat aisle with cover, two clear starting stances
            // and, where available, a route around the back of a column.
            if (!FindCourt(solid, floor, out var court))
            {
                Debug.LogWarning("Saint Maurice scan has no walkable court beside a tall surface at the combat floor elevation.");
                return;
            }
            var shift = new Vector3((court.x - Width / 2) * Cell, 0, (court.y - Width / 2) * Cell);
            scan.transform.position -= shift;
            var root = new GameObject("Saint Maurice scanned pillars and walls") { layer = LiveStageCover.Layer };
            // The histogram and its proxies share world axes, including for a reflected scan.
            root.transform.SetParent(scan.transform, true);
            int count = 0;
            int minX = Mathf.Max(0, court.x - 30), maxX = Mathf.Min(Width - 1, court.x + 30);
            int minZ = Mathf.Max(0, court.y - 30), maxZ = Mathf.Min(Width - 1, court.y + 30);
            for (int z = minZ; z <= maxZ; z++)
            for (int x = minX; x <= maxX; x++)
            {
                if (!solid[x,z]) continue;
                int end = x + 1;
                while (end <= maxX && solid[end,z]) end++;
                int back = z + 1;
                while (back <= maxZ)
                {
                    int i = x;
                    while (i < end && solid[i,back]) i++;
                    if (i < end) break;
                    back++;
                }
                for (int j = z; j < back; j++)
                for (int i = x; i < end; i++) solid[i,j] = false;
                var box = root.AddComponent<BoxCollider>();
                box.center = new Vector3(((x + end) * .5f - court.x) * Cell, 1.5f, ((z + back) * .5f - court.y) * Cell);
                box.size = new Vector3((end - x) * Cell, 3, (back - z) * Cell);
                count++;
                x = end - 1;
            }
            if (count > 0)
            {
                Physics.SyncTransforms();
                var cover = new LiveStageCover(root.scene.GetPhysicsScene());
                cover.WaveAbsorbed += (owner, point) => scan.AddImpact(point, 1.5f, owner == 0 ? DuelUiArt.P1Rose : DuelUiArt.P2Cyan);
                live.SetCover(cover);
            }
            Debug.Log($"Saint Maurice cover: {count} fitted colliders, court offset {shift}");
        }

        static uint Nearby(uint[] counts, int x, int z, int band)
        {
            uint sum = 0;
            for (int dz = -1; dz <= 1; dz++)
            for (int dx = -1; dx <= 1; dx++)
                sum += counts[((z + dz) * Width + x + dx) * Bands + band];
            return sum;
        }

        static bool FindCourt(bool[,] solid, bool[,] floor, out Vector2Int best)
        {
            best = default;
            float score = float.PositiveInfinity;
            for (int z = 18; z < Width - 18; z++)
            for (int x = 18; x < Width - 18; x++)
            {
                int dx = x - Width / 2, dz = z - Width / 2;
                int distance = dx * dx + dz * dz;
                if (distance >= score || !floor[x,z] || !floor[x-4,z] || !floor[x+4,z]) continue;
                bool clear = true;
                for (int i = -5; i <= 5 && clear; i++)
                for (int j = -2; j <= 1; j++)
                    if (solid[x+i,z+j]) clear = false;
                if (!clear) continue;
                for (int side = -1; side <= 1; side += 2)
                {
                    bool cover = false, leftClear = true, rightClear = true;
                    for (int i = 6; i <= 10; i++)
                    {
                        int col = x + i * side;
                        if (i <= 8)
                            for (int j = -2; j <= 2; j++) cover |= solid[col,z+j];
                        leftClear &= !solid[col,z-4] && !solid[col,z-5];
                        rightClear &= !solid[col,z+4] && !solid[col,z+5];
                    }
                    if (!cover) continue;
                    int behind = x + 10 * side;
                    bool canHide = (leftClear || rightClear) && floor[behind,z] && !solid[behind,z] && !solid[behind-side,z];
                    float cost = distance + (canHide ? 0 : Width * Width);
                    if (cost >= score) continue;
                    score = cost;
                    best = new Vector2Int(x,z);
                }
            }
            return float.IsFinite(score);
        }
    }
}
