using UnityEngine;
using UnityEngine.Rendering;

namespace DollFight
{
    // Both players share a curved mesh and material. Per-renderer properties let
    // simultaneous guards keep independent tints, opacity and impact origins.
    sealed class DuelGuardShield
    {
        static readonly int Tint = Shader.PropertyToID("_Tint");
        static readonly int Opacity = Shader.PropertyToID("_Opacity");
        static readonly int Impact = Shader.PropertyToID("_Impact");
        static readonly int Ripple = Shader.PropertyToID("_Ripple");
        readonly Mesh mesh;
        readonly Material material;
        readonly MeshRenderer[] renderers = new MeshRenderer[2];
        readonly MaterialPropertyBlock properties = new MaterialPropertyBlock();

        public DuelGuardShield(Transform parent, Shader shader)
        {
            mesh = BuildCap();
            material = new Material(shader) { hideFlags = HideFlags.HideAndDontSave };
            for (int player = 0; player < renderers.Length; player++)
            {
                var shield = new GameObject($"P{player + 1} Guard shield");
                shield.transform.SetParent(parent, false);
                shield.AddComponent<MeshFilter>().sharedMesh = mesh;
                var renderer = shield.AddComponent<MeshRenderer>();
                renderer.sharedMaterial = material;
                renderer.shadowCastingMode = ShadowCastingMode.Off;
                renderer.receiveShadows = false;
                renderer.lightProbeUsage = LightProbeUsage.Off;
                renderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
                renderer.enabled = false;
                renderers[player] = renderer;
            }
        }

        public void Draw(int player, Transform[] defender, Transform opponentHip, float opacity, Color tint,
            DuelContact contact, float rippleProgress)
        {
            var renderer = renderers[player];
            Vector3 hip = defender[0].position;
            Vector3 forward = Vector3.ProjectOnPlane(opponentHip.position - hip, Vector3.up);
            renderer.enabled = opacity > 0.01f && forward.sqrMagnitude > 0.0001f;
            if (!renderer.enabled) return;

            forward.Normalize();
            Vector3 neck = defender[3].position;
            float torso = Mathf.Clamp(Vector3.Distance(hip, neck), .37f, .65f);
            float width = torso * .98f;
            float height = torso * 1.22f;
            Vector3 center = Vector3.Lerp(hip, neck, .66f) + forward * (torso * .61f);
            Quaternion rotation = Quaternion.LookRotation(forward, Vector3.up);
            renderer.transform.SetPositionAndRotation(center, rotation);
            renderer.transform.localScale = new Vector3(width, height, width);

            Vector2 impact = Vector2.zero;
            if (contact != null)
            {
                Vector3 local = Quaternion.Inverse(rotation) * (HumanoidReplay.StageToUnity(contact.position) - center);
                impact = Vector2.ClampMagnitude(new Vector2(local.x / width, local.y / height), .76f);
            }
            properties.SetColor(Tint, tint);
            properties.SetFloat(Opacity, opacity);
            properties.SetVector(Impact, new Vector4(impact.x, impact.y, 0, 0));
            properties.SetFloat(Ripple, rippleProgress);
            renderer.SetPropertyBlock(properties);
        }

        public void Hide()
        {
            foreach (var renderer in renderers)
                if (renderer != null) renderer.enabled = false;
        }

        public void Dispose()
        {
            Hide();
            foreach (var renderer in renderers)
                if (renderer != null) Object.Destroy(renderer.gameObject);
            Object.Destroy(mesh);
            Object.Destroy(material);
        }

        static Mesh BuildCap()
        {
            const int rings = 9, slices = 64;
            const float depth = .20f;
            var vertices = new Vector3[1 + rings * slices];
            var uv = new Vector2[vertices.Length];
            var triangles = new int[slices * 3 * (2 * rings - 1)];
            vertices[0] = new Vector3(0, 0, depth);
            uv[0] = Vector2.one * .5f;
            int index = 0;
            for (int ring = 0; ring < rings; ring++)
            {
                float radius = (ring + 1f) / rings;
                for (int slice = 0; slice < slices; slice++)
                {
                    float angle = slice * (2f * Mathf.PI / slices);
                    var disk = new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)) * radius;
                    int vertex = 1 + ring * slices + slice;
                    int next = 1 + ring * slices + (slice + 1) % slices;
                    vertices[vertex] = new Vector3(disk.x, disk.y, depth * (1 - radius * radius));
                    uv[vertex] = (disk + Vector2.one) * .5f;
                    if (ring == 0)
                    {
                        triangles[index++] = 0;
                        triangles[index++] = vertex;
                        triangles[index++] = next;
                    }
                    else
                    {
                        triangles[index++] = vertex - slices;
                        triangles[index++] = vertex;
                        triangles[index++] = next;
                        triangles[index++] = vertex - slices;
                        triangles[index++] = next;
                        triangles[index++] = next - slices;
                    }
                }
            }
            var mesh = new Mesh { name = "Duel guard cap", hideFlags = HideFlags.HideAndDontSave };
            mesh.vertices = vertices;
            mesh.uv = uv;
            mesh.triangles = triangles;
            return mesh;
        }
    }
}
