using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace DollFight
{
    sealed class DuelKickTrails
    {
        const int MaxSamples = 28;
        const double Lifetime = .185;
        const double SampleInterval = 1.0 / 118;
        static readonly int Opacity = Shader.PropertyToID("_Fade");
        readonly FootTrail[] feet = new FootTrail[4];
        readonly KickWindow[] windows;
        readonly MaterialPropertyBlock properties = new MaterialPropertyBlock();
        readonly int[] indices;
        public int TrailCount { get; private set; }

        readonly struct KickWindow
        {
            public readonly float Start, End;
            public readonly int Bit;

            public KickWindow(DuelContact contact)
            {
                Start = contact.time - .23f;
                End = contact.time + .055f;
                int side = contact.action.StartsWith("left", StringComparison.OrdinalIgnoreCase) ? 0 : 1;
                Bit = 1 << (2 * contact.attacker + side);
            }
        }

        readonly struct Sample
        {
            public readonly double Time;
            public readonly Vector3 Heel, Toe;

            public Sample(double time, Vector3 heel, Vector3 toe)
            {
                Time = time;
                Heel = heel;
                Toe = toe;
            }
        }

        sealed class FootTrail
        {
            public readonly Sample[] Samples = new Sample[MaxSamples];
            public readonly Vector3[] Vertices = new Vector3[MaxSamples * 3];
            public readonly Vector2[] Uv = new Vector2[MaxSamples * 3];
            public Mesh Mesh;
            public MeshRenderer Renderer;
            public int Head, Count;
        }

        public DuelKickTrails(Transform parent, DuelContact[] contacts)
        {
            var material = Resources.Load<Material>("DollFight/CombatFX/Materials/Foot Air Trail");
            if (material == null)
            {
                Debug.LogWarning("DollFight foot trail material unavailable.");
                return;
            }

            var kicks = new List<KickWindow>();
            foreach (var contact in contacts ?? Array.Empty<DuelContact>())
                if (contact != null && (uint)contact.attacker < 2 && float.IsFinite(contact.time) && IsKick(contact.action))
                    kicks.Add(new KickWindow(contact));
            windows = kicks.ToArray();
            indices = TrailIndices();
            for (int i = 0; i < feet.Length; i++)
            {
                var obj = new GameObject($"Kick trail P{i / 2 + 1} {(i % 2 == 0 ? "left" : "right")}");
                obj.transform.SetParent(parent, false);
                var mesh = new Mesh { name = obj.name };
                mesh.MarkDynamic();
                obj.AddComponent<MeshFilter>().sharedMesh = mesh;
                var renderer = obj.AddComponent<MeshRenderer>();
                renderer.sharedMaterial = material;
                renderer.shadowCastingMode = ShadowCastingMode.Off;
                renderer.receiveShadows = false;
                renderer.lightProbeUsage = LightProbeUsage.Off;
                renderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
                renderer.enabled = false;
                feet[i] = new FootTrail { Mesh = mesh, Renderer = renderer };
            }
        }

        internal static bool IsKick(string action)
            => action != null && action.IndexOf("kick", StringComparison.OrdinalIgnoreCase) >= 0;

        public void Tick(HumanoidReplay[] actors, float replayTime, bool playing, double now, float intensity)
        {
            if (windows == null) return;
            int active = 0;
            if (playing)
                foreach (var window in windows)
                    if (replayTime >= window.Start && replayTime <= window.End) active |= window.Bit;

            for (int i = 0; i < feet.Length; i++)
            {
                FootTrail trail = feet[i];
                while (trail.Count > 0 && now - trail.Samples[trail.Head].Time >= Lifetime)
                {
                    trail.Head = (trail.Head + 1) % MaxSamples;
                    trail.Count--;
                }

                if ((active & (1 << i)) != 0)
                {
                    int ankle = (i % 2 == 0 ? 13 : 17);
                    Transform[] bones = actors[i / 2].Bones;
                    Vector3 foot = bones[ankle].position;
                    Vector3 toes = bones[ankle + 1].position;
                    Vector3 axis = toes - foot;
                    if (axis.sqrMagnitude < .001f)
                    {
                        axis = actors[1 - i / 2].Bones[0].position - bones[0].position;
                        axis.y = 0;
                        toes = foot + axis.normalized * .13f;
                    }
                    axis.Normalize();
                    AddSample(trail, new Sample(now,
                        foot - .106f * axis + .066f * Vector3.up,
                        toes + .039f * axis - .045f * Vector3.up));
                }

                if (trail.Count < 2)
                {
                    trail.Renderer.enabled = false;
                    continue;
                }

                double age = now - trail.Samples[(trail.Head + trail.Count - 1) % MaxSamples].Time;
                float fade = 1 - Mathf.SmoothStep(0, 1, Mathf.Clamp01((float)(age / Lifetime)));
                Draw(trail, fade * Mathf.Min(1, intensity));
            }
        }

        static void AddSample(FootTrail trail, Sample sample)
        {
            if (trail.Count > 0)
            {
                Sample previous = trail.Samples[(trail.Head + trail.Count - 1) % MaxSamples];
                if (sample.Time - previous.Time < SampleInterval ||
                    (sample.Heel - previous.Heel).sqrMagnitude + (sample.Toe - previous.Toe).sqrMagnitude < .000038f)
                    return;
            }

            if (trail.Count == MaxSamples)
            {
                trail.Head = (trail.Head + 1) % MaxSamples;
                trail.Count--;
            }
            trail.Samples[(trail.Head + trail.Count) % MaxSamples] = sample;
            trail.Count++;
        }

        void Draw(FootTrail trail, float fade)
        {
            Matrix4x4 toLocal = trail.Renderer.transform.worldToLocalMatrix;
            Vector3 min = Vector3.one * float.PositiveInfinity;
            Vector3 max = Vector3.one * float.NegativeInfinity;
            for (int i = 0; i < trail.Count; i++)
            {
                Sample point = trail.Samples[(trail.Head + i) % MaxSamples];
                int vertex = 3 * i;
                float u = 1 - (float)i / (trail.Count - 1);
                // Samples are world space while our renderer is parented to the
                // duel root. Convert once per point to keep moved scene roots valid.
                Vector3 heel = toLocal.MultiplyPoint3x4(point.Heel), toe = toLocal.MultiplyPoint3x4(point.Toe);
                min = Vector3.Min(min, Vector3.Min(heel, toe));
                max = Vector3.Max(max, Vector3.Max(heel, toe));
                trail.Vertices[vertex] = heel;
                trail.Vertices[vertex + 1] = (heel + toe) * .5f;
                trail.Vertices[vertex + 2] = toe;
                trail.Uv[vertex] = new Vector2(u, 0);
                trail.Uv[vertex + 1] = new Vector2(u, .5f);
                trail.Uv[vertex + 2] = new Vector2(u, 1);
            }
            // Keep vertex capacity constant when old trail sections expire.
            // Shrinking it first would invalidate the previous frame's indices.
            trail.Mesh.SetVertices(trail.Vertices, 0, trail.Vertices.Length, MeshUpdateFlags.DontRecalculateBounds);
            trail.Mesh.SetUVs(0, trail.Uv);
            trail.Mesh.SetIndices(indices, 0, 12 * (trail.Count - 1), MeshTopology.Triangles, 0, false);
            trail.Mesh.bounds = new Bounds((min + max) * .5f, max - min + Vector3.one * .024f);
            properties.SetFloat(Opacity, fade);
            trail.Renderer.SetPropertyBlock(properties);
            if (!trail.Renderer.enabled) TrailCount++;
            trail.Renderer.enabled = true;
        }

        static int[] TrailIndices()
        {
            var result = new int[12 * (MaxSamples - 1)];
            int index = 0;
            for (int segment = 0; segment < MaxSamples - 1; segment++)
            {
                for (int side = 0; side < 2; side++)
                {
                    int a = segment * 3 + side;
                    result[index++] = a;
                    result[index++] = a + 1;
                    result[index++] = a + 4;
                    result[index++] = a + 4;
                    result[index++] = a + 3;
                    result[index++] = a;
                }
            }
            return result;
        }

        public void Clear()
        {
            foreach (var trail in feet)
            {
                if (trail == null) continue;
                trail.Head = trail.Count = 0;
                trail.Renderer.enabled = false;
            }
        }

        public void Dispose()
        {
            foreach (var trail in feet)
            {
                if (trail == null) continue;
                UnityEngine.Object.Destroy(trail.Renderer.gameObject);
                UnityEngine.Object.Destroy(trail.Mesh);
            }
        }
    }
}
