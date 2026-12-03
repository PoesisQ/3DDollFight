using UnityEngine;
using UnityEngine.Rendering;

namespace DollFight
{
    // Runs after replay and live retargeting so the volumes always use the
    // visible world pose. Draw visibility does not affect stance or hit queries.
    [DefaultExecutionOrder(13000)]
    public sealed class DuelCollisionOverlay : MonoBehaviour
    {
        const int CircleSegments = 20;
        // Eleven capsule/stance volumes per player. Each adds up to four
        // half-circles, two rings and four supporting lines.
        const int MaxVertices = 22 * (4 * CircleSegments + 4) * 2;
        static readonly Vector2[] ArcSteps = CreateArcSteps();
        readonly Vector3[] vertices = new Vector3[MaxVertices];
        readonly Color32[] colors = new Color32[MaxVertices];
        readonly int[] indices = new int[MaxVertices];
        Camera targetCamera;
        Material material;
        Mesh lines;
        int vertexCount;
        DollFightDemo demo;
        readonly int[] liveFrame = { -1, -1 };
        Vector3 previous0, previous1, reviewStart0, reviewStart1;
        bool hasPrevious, reviewStarted;
        public DuelCollisionRig Rig { get; } = new DuelCollisionRig();

        public void Initialize(DollFightDemo owner, Camera camera)
        {
            demo = owner;
            targetCamera = camera;
            var shader = Resources.Load<Shader>("DollFight/Shaders/CollisionLines");
            if (shader == null || !shader.isSupported)
            {
                Debug.LogWarning("DollFight collision line shader unavailable.");
                return;
            }

            material = new Material(shader) { hideFlags = HideFlags.HideAndDontSave };
            lines = new Mesh { name = "Duel collision wireframes", hideFlags = HideFlags.HideAndDontSave };
            lines.MarkDynamic();
            for (int i = 0; i < indices.Length; i++) indices[i] = i;
        }

        public void ReportLivePose(int player)
        {
            if ((uint)player < 2) liveFrame[player] = Time.frameCount;
        }

        void LateUpdate()
        {
            bool ready = demo != null && demo.Ready && demo.EnvironmentReady && !demo.SelectionOpen;
            if (!ready) { hasPrevious = reviewStarted = false; vertexCount = 0; Rig.Refresh(null); return; }
            var left = demo.Actors[0].Bones;
            var right = demo.Actors[1].Bones;
            bool review = demo.CollisionReview && demo.time >= 6;
            bool live = liveFrame[0] == Time.frameCount && liveFrame[1] == Time.frameCount;
            if (review || (live && !demo.SkillCinematic))
            {
                Vector3 p0 = left[0].position, p1 = right[0].position;
                if (review)
                {
                    // A requested crossing in the recording, using the same
                    // resolver as the live players, without camera input.
                    if (!reviewStarted) { reviewStart0 = p0; reviewStart1 = p1; reviewStarted = true; }
                    float progress = Mathf.SmoothStep(0, .82f, Mathf.Clamp01((demo.time - 6) / 3));
                    Vector3 a = Vector3.Lerp(reviewStart0, reviewStart1, progress);
                    Vector3 b = Vector3.Lerp(reviewStart1, reviewStart0, progress);
                    p0.x = a.x; p0.z = a.z; p1.x = b.x; p1.z = b.z;
                }
                if (!hasPrevious) { previous0 = left[0].position; previous1 = right[0].position; }
                DuelCollisionRig.ResolveStance(previous0, previous1, ref p0, ref p1,
                    DuelCollisionRig.StanceRadius(left) + DuelCollisionRig.StanceRadius(right));
                left[0].position = previous0 = p0;
                right[0].position = previous1 = p1;
                hasPrevious = true;
            }
            else { hasPrevious = reviewStarted = false; }
            Rig.Refresh(demo.Actors);
            demo.SettleLiveFrame(Rig);
            if (demo.showHitboxes && lines != null) UpdateLineMesh();
        }

        void OnRenderObject()
        {
            if (demo == null || !demo.showHitboxes || vertexCount == 0 || Camera.current != targetCamera) return;
            if (material.SetPass(0)) Graphics.DrawMeshNow(lines, Matrix4x4.identity);
        }

        public static Color VolumeColor(DuelVolumeKind kind)
        {
            switch (kind)
            {
                case DuelVolumeKind.Head: return new Color(1, .45f, .60f);
                case DuelVolumeKind.Torso: return new Color(.27f, .95f, .98f);
                case DuelVolumeKind.Leg: return new Color(.50f, 1, .42f);
                case DuelVolumeKind.Punch: return new Color(1, .86f, .22f);
                case DuelVolumeKind.Kick: return new Color(1, .49f, .15f);
                default: return new Color(.75f, .54f, 1);
            }
        }

        void UpdateLineMesh()
        {
            vertexCount = 0;
            var volumes = Rig.Volumes;
            for (int i = 0; i < volumes.Count; i++) AddVolume(volumes[i]);
            if (vertexCount == 0) return;
            lines.SetVertices(vertices, 0, vertices.Length, MeshUpdateFlags.DontRecalculateBounds);
            lines.SetColors(colors);
            lines.SetIndices(indices, 0, vertexCount, MeshTopology.Lines, 0, false);
        }

        void AddVolume(DuelCollisionVolume volume)
        {
            Vector3 a = volume.A, b = volume.B, delta = b - a;
            float radius = volume.Radius;
            bool hasLength = delta.sqrMagnitude > 1e-6f;
            Vector3 axis = hasLength ? delta.normalized : Vector3.up;
            Vector3 u = Vector3.Cross(axis, Mathf.Abs(axis.y) < .9f ? Vector3.up : Vector3.right).normalized * radius;
            Vector3 v = Vector3.Cross(axis, u);
            Color32 tint = VolumeColor(volume.Kind);
            Arc(a, u, v, CircleSegments, tint);
            if (hasLength) Arc(b, u, v, CircleSegments, tint);
            Line(a + u, b + u, tint); Line(a - u, b - u, tint);
            Line(a + v, b + v, tint); Line(a - v, b - v, tint);
            if (volume.Kind == DuelVolumeKind.Stance) return;
            Vector3 cap = axis * radius;
            Arc(a, u, -cap, CircleSegments / 2, tint); Arc(a, v, -cap, CircleSegments / 2, tint);
            Arc(b, u, cap, CircleSegments / 2, tint); Arc(b, v, cap, CircleSegments / 2, tint);
        }

        void Line(Vector3 a, Vector3 b, Color32 tint)
        {
            vertices[vertexCount] = a;
            colors[vertexCount++] = tint;
            vertices[vertexCount] = b;
            colors[vertexCount++] = tint;
        }

        void Arc(Vector3 center, Vector3 u, Vector3 v, int count, Color32 tint)
        {
            Vector3 start = center + u;
            for (int i = 1; i <= count; i++)
            {
                Vector2 step = ArcSteps[i];
                Vector3 end = center + step.x * u + step.y * v;
                Line(start, end, tint);
                start = end;
            }
        }

        static Vector2[] CreateArcSteps()
        {
            var steps = new Vector2[CircleSegments + 1];
            for (int i = 0; i < steps.Length; i++)
            {
                float angle = i * (2 * Mathf.PI / CircleSegments);
                steps[i] = new Vector2(Mathf.Cos(angle), Mathf.Sin(angle));
            }
            return steps;
        }

        void OnDestroy()
        {
            if (material != null) Destroy(material);
            if (lines != null) Destroy(lines);
        }
    }
}
