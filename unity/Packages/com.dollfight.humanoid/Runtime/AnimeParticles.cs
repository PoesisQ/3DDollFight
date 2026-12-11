using System;
using System.Runtime.InteropServices;
using UnityEngine;
using UnityEngine.Rendering;

namespace DollFight
{
    /// <summary>Shape ids understood by the DollFight/AnimeParticle shader.</summary>
    public enum AnimeParticleShape
    {
        Glow = 0, SlashCross = 1, Streak = 2, ShockDisc = 3, Ring = 4,
        Shard = 5, Puff = 6, Burst = 7, Ribbon = 8, GuardArc = 9
    }

    /// <summary>One particle request. Sizes are world-space half extents in metres.</summary>
    public struct AnimeParticle
    {
        public Vector3 position, velocity;
        public Color color;
        public AnimeParticleShape shape;
        public float size, endSize, life, gravity, drag, rotation, spin, stretch, fadeIn;
        public float turbulence, bounce;
        // A ribbon runs from the preceding pose sample to position. A zero
        // incoming tangent pinches the first endpoint into a painted tip.
        // For ShockDisc, ribbonStart stores the 3D world-space plane normal.
        public Vector3 ribbonStart, ribbonStartTangent;
        public float ribbonSampleTime;
        /// <summary>Initial age, used to prewarm ambient fields without a synchronized fade-in.</summary>
        public float age;
    }

    /// <summary>
    /// Each layer simulates once and draws one batch across the arena and player cameras.
    /// The vertex shader expands one shared record per particle on supported devices.
    /// It never touches physics, gameplay state or the shared fighter skeleton.
    /// </summary>
    public sealed class AnimeParticleLayer : IDisposable
    {
        static readonly Vector2[] Corners = { new Vector2(-1, -1), new Vector2(1, -1), new Vector2(1, 1), new Vector2(-1, 1) };
        readonly int capacity;
        readonly AnimeParticle[] items;
        readonly float[] ages, seeds;
        readonly Vector3[] vertices, normals;
        readonly Color[] colors;
        readonly Vector4[] uv0, uv1;
        readonly int[] indices;
        readonly GraphicsBuffer particleBuffer;
        readonly DrawParticle[] drawParticles;
        static readonly Bounds DrawBounds = new Bounds(Vector3.zero, Vector3.one * 400);
        int drawnCount = -1;
        readonly Mesh mesh;
        readonly Material material;
        readonly GameObject host;
        int count;
        uint random = 0x9E3779B9u;

        // Keep the six float4s in sync with DrawParticle in AnimeParticle.shader.
        [StructLayout(LayoutKind.Sequential)]
        struct DrawParticle
        {
            public Vector4 positionAge, directionRotation, color, ribbonStartSize, lifeStyle, timing;
        }

        public int Count => count;
        public int Capacity => capacity;
        public bool Visible { get => host != null && host.activeSelf; set { if (host != null) host.SetActive(value); } }
        public float Boost { set { if (material != null) material.SetFloat("_Boost", value); } }

        public AnimeParticleLayer(string name, Transform parent, Shader shader, int capacity, int layer, bool overlay, int queueOffset = 0)
        {
            if (shader == null) throw new ArgumentNullException(nameof(shader));
            this.capacity = Mathf.Max(16, capacity);
            items = new AnimeParticle[this.capacity];
            ages = new float[this.capacity];
            seeds = new float[this.capacity];
            indices = new int[this.capacity * 6];
            for (int i = 0; i < this.capacity; i++)
            {
                int v = i * 4, t = i * 6;
                indices[t] = v; indices[t + 1] = v + 1; indices[t + 2] = v + 2;
                indices[t + 3] = v; indices[t + 4] = v + 2; indices[t + 5] = v + 3;
            }
            mesh = new Mesh { name = name + " particles", hideFlags = HideFlags.HideAndDontSave };
            material = new Material(shader) { name = name + " material", hideFlags = HideFlags.HideAndDontSave };
            int vertexCount = this.capacity * 4;
            if (vertexCount > ushort.MaxValue) mesh.indexFormat = IndexFormat.UInt32;
            if (SystemInfo.graphicsShaderLevel >= 45 && SystemInfo.supportsComputeShaders && SystemInfo.maxComputeBufferInputsVertex > 0)
            {
                drawParticles = new DrawParticle[this.capacity];
                particleBuffer = new GraphicsBuffer(GraphicsBuffer.Target.Structured, this.capacity, Marshal.SizeOf<DrawParticle>());
                material.EnableKeyword("DOLLFIGHT_PARTICLE_BUFFER");
                material.SetBuffer("_DrawParticles", particleBuffer);
                // Only SV_VertexID is used. Keep the quad topology resident when particles expire.
                mesh.SetVertices(new Vector3[vertexCount]);
                mesh.SetIndices(indices, MeshTopology.Triangles, 0, false);
                mesh.bounds = DrawBounds;
                SetDrawCount(0);
            }
            else
            {
                mesh.MarkDynamic();
                vertices = new Vector3[vertexCount];
                normals = new Vector3[vertexCount];
                colors = new Color[vertexCount];
                uv0 = new Vector4[vertexCount];
                uv1 = new Vector4[vertexCount];
            }
            material.SetFloat("_ZTest", (float)(overlay ? CompareFunction.Always : CompareFunction.LessEqual));
            material.renderQueue = (int)RenderQueue.Transparent + (overlay ? 80 : 40) + queueOffset;
            host = new GameObject(name) { layer = layer };
            host.transform.SetParent(parent, false);
            // Particle centres are already world positions; keep the host at identity.
            host.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
            host.transform.localScale = Vector3.one;
            host.AddComponent<MeshFilter>().sharedMesh = mesh;
            var renderer = host.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            renderer.lightProbeUsage = LightProbeUsage.Off;
            renderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
            renderer.motionVectorGenerationMode = MotionVectorGenerationMode.ForceNoMotion;
        }

        public float Random01()
        {
            random ^= random << 13; random ^= random >> 17; random ^= random << 5;
            return (random & 0xFFFFFF) / 16777216f;
        }

        public float Range(float min, float max) => min + (max - min) * Random01();

        public Vector3 InsideSphere()
        {
            for (int guard = 0; guard < 8; guard++)
            {
                var v = new Vector3(Range(-1, 1), Range(-1, 1), Range(-1, 1));
                if (v.sqrMagnitude <= 1) return v;
            }
            return Vector3.zero;
        }

        public Vector3 OnSphere()
        {
            var v = InsideSphere();
            return v.sqrMagnitude < 1e-6f ? Vector3.up : v.normalized;
        }

        public bool Emit(in AnimeParticle particle)
        {
            if (count >= capacity || particle.life <= 0 || !float.IsFinite(particle.position.x) ||
                !float.IsFinite(particle.position.y) || !float.IsFinite(particle.position.z)) return false;
            items[count] = particle;
            if (items[count].endSize < 0) items[count].endSize = particle.size;
            ages[count] = Mathf.Clamp(particle.age, 0, particle.life * .95f);
            seeds[count] = Random01();
            count++;
            return true;
        }

        public void Clear()
        {
            count = 0;
            if (particleBuffer != null) SetDrawCount(0);
            else mesh.Clear(true);
        }

        /// <summary>Advance with real time; hitstop and pause never freeze presentation particles.</summary>
        public void Simulate(float dt, Vector3 wind)
        {
            dt = Mathf.Clamp(dt, 0, 1f / 20);
            float time = Time.realtimeSinceStartup;
            for (int i = 0; i < count; i++)
            {
                ages[i] += dt;
                if (ages[i] >= items[i].life)
                {
                    count--;
                    items[i] = items[count]; ages[i] = ages[count]; seeds[i] = seeds[count];
                    i--;
                    continue;
                }
                ref var p = ref items[i];
                p.velocity.y -= p.gravity * dt;
                if (p.turbulence > 0)
                {
                    float s = seeds[i] * 31;
                    p.velocity += new Vector3(Mathf.Sin(time * 1.7f + s), Mathf.Sin(time * 1.3f + s * 1.7f) * .5f,
                        Mathf.Cos(time * 1.9f + s * .7f)) * (p.turbulence * dt);
                    p.velocity += wind * dt;
                }
                if (p.drag > 0) p.velocity *= Mathf.Exp(-p.drag * dt);
                p.position += p.velocity * dt;
                if (p.bounce > 0 && p.position.y <= .018f && p.velocity.y < 0)
                {
                    p.position.y = .018f;
                    p.velocity.y = -p.velocity.y * p.bounce;
                    p.velocity.x *= .72f;
                    p.velocity.z *= .72f;
                }
                p.rotation += p.spin * dt;
            }
        }

        public void Upload()
        {
            if (particleBuffer != null)
            {
                for (int i = 0; i < count; i++)
                {
                    ref var p = ref items[i];
                    var direction = p.shape == AnimeParticleShape.Ribbon ? p.ribbonStartTangent : p.velocity;
                    drawParticles[i] = new DrawParticle {
                        positionAge = new Vector4(p.position.x, p.position.y, p.position.z, ages[i]),
                        directionRotation = new Vector4(direction.x, direction.y, direction.z, p.rotation),
                        color = p.color,
                        ribbonStartSize = new Vector4(p.ribbonStart.x, p.ribbonStart.y, p.ribbonStart.z, p.size),
                        lifeStyle = new Vector4(p.life, p.endSize, p.stretch, (float)p.shape),
                        timing = new Vector4(p.fadeIn, p.ribbonSampleTime, seeds[i], 0)
                    };
                }
                if (count > 0) particleBuffer.SetData(drawParticles, 0, 0, count);
                SetDrawCount(count);
                return;
            }

            mesh.Clear(true);
            if (count == 0) return;
            for (int i = 0; i < count; i++)
            {
                ref var p = ref items[i];
                float t = Mathf.Clamp01(ages[i] / p.life);
                float fadeIn = p.fadeIn > 0 ? Mathf.Clamp01(ages[i] / p.fadeIn) : 1;
                bool disc = p.shape == AnimeParticleShape.ShockDisc;
                bool wave = disc || p.shape == AnimeParticleShape.Ring || p.shape == AnimeParticleShape.GuardArc;
                float fadeOut = (wave || p.shape == AnimeParticleShape.Burst || p.shape == AnimeParticleShape.SlashCross)
                    ? 1 - t : 1 - t * t * t;
                float size = Mathf.Lerp(p.size, p.endSize, wave ? 1 - (1 - t) * (1 - t) : t);
                var color = p.color;
                color.a *= fadeIn * fadeOut;
                var data = new Vector4((float)p.shape, p.stretch, t, seeds[i]);
                bool ribbon = p.shape == AnimeParticleShape.Ribbon;
                Vector3 segment = p.position - p.ribbonStart;
                for (int c = 0; c < 4; c++)
                {
                    int v = i * 4 + c;
                    bool start = ribbon && Corners[c].x < 0;
                    vertices[v] = start ? p.ribbonStart : p.position;
                    normals[v] = disc ? p.ribbonStart : (ribbon ? (start ? p.ribbonStartTangent : segment) : p.velocity);
                    colors[v] = color;
                    float extent = size;
                    if (ribbon)
                    {
                        // Neighbouring segments meet at the same age and width even at low frame rates.
                        float remaining = Mathf.Clamp01(1 - (ages[i] + (start ? p.ribbonSampleTime : 0)) / p.life);
                        extent = p.size * (.25f + .75f * remaining);
                        colors[v].a = p.color.a * remaining * remaining;
                    }
                    uv0[v] = new Vector4(Corners[c].x, Corners[c].y, extent, p.rotation);
                    uv1[v] = data;
                }
            }
            int vertexCount = count * 4;
            mesh.SetVertices(vertices, 0, vertexCount);
            mesh.SetNormals(normals, 0, vertexCount);
            mesh.SetColors(colors, 0, vertexCount);
            mesh.SetUVs(0, uv0, 0, vertexCount);
            mesh.SetUVs(1, uv1, 0, vertexCount);
            mesh.SetIndices(indices, 0, count * 6, MeshTopology.Triangles, 0, false);
            // Billboards extend beyond their centres; a generous fixed volume avoids popping.
            mesh.bounds = DrawBounds;
        }

        void SetDrawCount(int visibleCount)
        {
            if (drawnCount == visibleCount) return;
            mesh.SetSubMesh(0, new SubMeshDescriptor(0, visibleCount * 6)
            {
                bounds = DrawBounds, vertexCount = visibleCount * 4
            }, MeshUpdateFlags.DontRecalculateBounds | MeshUpdateFlags.DontValidateIndices);
            drawnCount = visibleCount;
        }

        public void Dispose()
        {
            particleBuffer?.Dispose();
            if (host != null) { if (Application.isPlaying) UnityEngine.Object.Destroy(host); else UnityEngine.Object.DestroyImmediate(host); }
            if (mesh != null) { if (Application.isPlaying) UnityEngine.Object.Destroy(mesh); else UnityEngine.Object.DestroyImmediate(mesh); }
            if (material != null) { if (Application.isPlaying) UnityEngine.Object.Destroy(material); else UnityEngine.Object.DestroyImmediate(material); }
        }
    }
}
