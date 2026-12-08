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
        readonly Material material;
        readonly MaterialPropertyBlock properties = new MaterialPropertyBlock();
        readonly List<MeshRenderer> meshes = new List<MeshRenderer>(8);
        static readonly int Tint = Shader.PropertyToID("_Tint"), Shield = Shader.PropertyToID("_Shield");
        int used;

        public LivePalmEffects(Transform parent)
        {
            this.parent = parent;
            var shader = Resources.Load<Shader>("DollFight/Shaders/PalmEnergy");
            if (shader != null) material = new Material(shader) { hideFlags = HideFlags.HideAndDontSave };
        }

        public void BeginFrame() => used = 0;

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
            properties.SetColor(Tint, owner == 0 ? new Color(1, .13f, .56f) : new Color(.12f, .79f, 1));
            properties.SetFloat(Shield, shield ? 1 : 0);
            mesh.SetPropertyBlock(properties);
        }

        public void EndFrame()
        {
            for (int i = used; i < meshes.Count; i++) meshes[i].enabled = false;
        }

        public void Hide() { BeginFrame(); EndFrame(); }

        public void Dispose()
        {
            foreach (var mesh in meshes) if (mesh != null) Destroy(mesh.gameObject);
            if (material != null) Destroy(material);
        }

        static void Destroy(Object value)
        {
            if (Application.isPlaying) Object.Destroy(value);
            else Object.DestroyImmediate(value);
        }
    }
}
