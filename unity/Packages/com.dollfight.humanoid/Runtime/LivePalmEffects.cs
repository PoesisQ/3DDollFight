using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace DollFight
{
    // A few reusable meshes serve all three cameras. Their transforms come
    // straight from the collision poses, including a shot's new owner on return.
    internal sealed class LivePalmEffects
    {
        readonly Transform parent;
        readonly Material material, crystalMaterial, trailMaterial;
        readonly Mesh crystalMesh;
        readonly MaterialPropertyBlock properties = new MaterialPropertyBlock();
        readonly List<MeshRenderer> meshes = new List<MeshRenderer>(8);
        readonly List<CrystalShot> crystals = new List<CrystalShot>(6);
        static readonly int Tint = Shader.PropertyToID("_Tint"), Shield = Shader.PropertyToID("_Shield");
        static readonly int MainTex = Shader.PropertyToID("_MainTex"), ColorId = Shader.PropertyToID("_Color");
        int used, crystalsUsed;

        struct CrystalShot
        {
            public MeshRenderer body;
            public LineRenderer trail;
        }

        public LivePalmEffects(Transform parent, Shader lineShader)
        {
            this.parent = parent;
            var shader = Resources.Load<Shader>("DollFight/Shaders/PalmEnergy");
            if (shader != null) material = new Material(shader) { hideFlags = HideFlags.HideAndDontSave };
            var crystal = Resources.Load<GameObject>("DollFight/IceCrystal");
            var filter = crystal == null ? null : crystal.GetComponentInChildren<MeshFilter>(true);
            var crystalShader = Resources.Load<Shader>("DollFight/Shaders/IceCrystal");
            if (filter == null || filter.sharedMesh == null || crystalShader == null) return;
            crystalMesh = filter.sharedMesh;
            crystalMaterial = new Material(crystalShader) { hideFlags = HideFlags.HideAndDontSave };
            var source = filter.GetComponent<MeshRenderer>()?.sharedMaterial;
            if (source != null && source.mainTexture != null) crystalMaterial.SetTexture(MainTex, source.mainTexture);
            if (lineShader != null) trailMaterial = new Material(lineShader) { hideFlags = HideFlags.HideAndDontSave };
        }

        public void BeginFrame() => used = crystalsUsed = 0;

        public void Show(int owner, Vector3 center, float radius, Vector3 normal, bool attached)
        {
            if (material == null) return;
            if (used == meshes.Count)
            {
                var obj = GameObject.CreatePrimitive(PrimitiveType.Sphere);
                obj.name = "Palm energy";
                obj.transform.SetParent(parent, false);
                var collider = obj.GetComponent<Collider>();
                collider.enabled = false;
                Destroy(collider);
                var renderer = obj.GetComponent<MeshRenderer>();
                renderer.sharedMaterial = material;
                renderer.shadowCastingMode = ShadowCastingMode.Off;
                renderer.receiveShadows = false;
                meshes.Add(renderer);
            }
            var mesh = meshes[used++];
            bool shield = normal != Vector3.zero;
            mesh.enabled = true;
            mesh.gameObject.layer = attached ? 12 + owner : 0;
            mesh.transform.SetPositionAndRotation(center, shield ? Quaternion.FromToRotation(Vector3.forward, normal) : Quaternion.identity);
            mesh.transform.localScale = new Vector3(2 * radius, 2 * radius, shield ? .018f : 2 * radius);
            properties.Clear();
            properties.SetColor(Tint, PlayerTint(owner));
            properties.SetFloat(Shield, shield ? 1 : 0);
            mesh.SetPropertyBlock(properties);
        }

        static Color PlayerTint(int owner) => owner == 0 ? new Color(1, .13f, .56f) : new Color(.12f, .79f, 1);

        public void ShowWave(LiveEnergyWave wave)
        {
            if (!wave.continuous || crystalMesh == null)
            {
                Show(wave.Owner, wave.Position, wave.Radius, Vector3.zero, false);
                return;
            }
            if (crystalsUsed == crystals.Count) crystals.Add(CreateCrystal());
            CrystalShot shot = crystals[crystalsUsed++];
            Color tint = PlayerTint(wave.Owner);
            Vector3 forward = wave.Velocity.normalized;
            float size = 2.55f * wave.Radius / crystalMesh.bounds.size.y;
            Quaternion rotation = Quaternion.FromToRotation(Vector3.up, forward) *
                Quaternion.AngleAxis(240f * (wave.lastTime - wave.launchTime), Vector3.up);
            var body = shot.body;
            body.transform.SetPositionAndRotation(wave.Position - rotation * (crystalMesh.bounds.center * size), rotation);
            body.transform.localScale = Vector3.one * size;
            properties.Clear();
            properties.SetColor(Tint, tint);
            body.SetPropertyBlock(properties);
            body.enabled = true;

            var trail = shot.trail;
            if (trail == null) return;
            float length = Mathf.Min(.48f, wave.Velocity.magnitude * (wave.lastTime - wave.launchTime));
            trail.enabled = length > .01f;
            if (!trail.enabled) return;
            Vector3 start = wave.Position - forward * wave.Radius;
            trail.SetPosition(0, start);
            trail.SetPosition(1, start - forward * length);
            properties.Clear();
            properties.SetColor(ColorId, tint);
            trail.SetPropertyBlock(properties);
        }

        CrystalShot CreateCrystal()
        {
            var body = new GameObject("Ice crystal projectile");
            body.transform.SetParent(parent, false);
            body.AddComponent<MeshFilter>().sharedMesh = crystalMesh;
            var renderer = body.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = crystalMaterial;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            if (trailMaterial == null) return new CrystalShot { body = renderer };

            var tail = new GameObject("Ice crystal tail");
            tail.transform.SetParent(body.transform, false);
            var trail = tail.AddComponent<LineRenderer>();
            trail.sharedMaterial = trailMaterial;
            trail.shadowCastingMode = ShadowCastingMode.Off;
            trail.receiveShadows = false;
            trail.useWorldSpace = true;
            trail.positionCount = 2;
            trail.startWidth = .074f;
            trail.endWidth = .004f;
            trail.startColor = new Color(1, 1, 1, .78f);
            trail.endColor = new Color(1, 1, 1, 0);
            return new CrystalShot { body = renderer, trail = trail };
        }

        public void EndFrame()
        {
            for (int i = used; i < meshes.Count; i++) meshes[i].enabled = false;
            for (int i = crystalsUsed; i < crystals.Count; i++)
            {
                crystals[i].body.enabled = false;
                if (crystals[i].trail != null) crystals[i].trail.enabled = false;
            }
        }

        public void Hide() { BeginFrame(); EndFrame(); }

        public void Dispose()
        {
            foreach (var mesh in meshes) if (mesh != null) Destroy(mesh.gameObject);
            foreach (var shot in crystals) if (shot.body != null) Destroy(shot.body.gameObject);
            if (material != null) Destroy(material);
            if (crystalMaterial != null) Destroy(crystalMaterial);
            if (trailMaterial != null) Destroy(trailMaterial);
        }

        static void Destroy(Object value)
        {
            if (Application.isPlaying) Object.Destroy(value);
            else Object.DestroyImmediate(value);
        }
    }
}
