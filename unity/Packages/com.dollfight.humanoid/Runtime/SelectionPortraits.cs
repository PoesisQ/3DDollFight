using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.Rendering;

namespace DollFight
{
    /// <summary>Selection-only actors. Never re-poses, relayers or changes combat actors or their materials.</summary>
    public sealed class SelectionPortraits : MonoBehaviour
    {
        const int PortraitLayer = 31;
        readonly Dictionary<string, RenderTexture[]> images = new Dictionary<string, RenderTexture[]>(StringComparer.Ordinal);
        readonly Dictionary<string, RenderTexture> rosterImages = new Dictionary<string, RenderTexture>(StringComparer.Ordinal);
        readonly List<Material> materials = new List<Material>();
        GameObject loadingActor;
        bool started, disposed;
        public bool Ready { get; private set; }
        public int LoadedCount => images.Count;
        public string Error { get; private set; }

        public Texture Get(string id, int side = 0) => id != null && images.TryGetValue(id, out var pair) ? pair[Mathf.Clamp(side, 0, 1)] : null;
        public Texture GetRoster(string id) => id != null && rosterImages.TryGetValue(id, out var image) ? image : null;

        public void Begin(CharacterCatalog catalog)
        {
            if (started) return;
            started = true; StartCoroutine(LoadAll(catalog));
        }

        IEnumerator LoadAll(CharacterCatalog catalog)
        {
            string root = Path.Combine(Application.streamingAssetsPath, "DollFight");
            string motion;
            try { motion = File.ReadAllText(Path.Combine(root, "player-1-motion.json")); }
            catch (Exception error) { Error = error.Message; Debug.LogException(error, this); yield break; }
            foreach (var definition in catalog.Characters)
            {
                var task = CreateActor(definition, root, motion);
                while (!task.IsCompleted) yield return null;
                if (disposed) yield break;
                if (task.IsCanceled) yield break;
                if (task.IsFaulted)
                {
                    Error = task.Exception.GetBaseException().Message;
                    Debug.LogException(task.Exception.GetBaseException(), this);
                    if (loadingActor != null) Destroy(loadingActor);
                    loadingActor = null; continue;
                }
                var actor = task.Result;
                // Let skinning see the evaluated fighting pose before the isolated render.
                yield return new WaitForEndOfFrame();
                if (disposed || actor == null) yield break;
                try { Capture(definition.id, actor); }
                catch (Exception error) { Error = error.Message; Debug.LogException(error, this); }
                Destroy(loadingActor); loadingActor = null;
                foreach (var material in materials) if (material != null) Destroy(material);
                materials.Clear();
                yield return null;
            }
            Ready = images.Count == catalog.Characters.Count;
        }

        async Task<HumanoidReplay> CreateActor(CharacterDefinition definition, string root, string motion)
        {
            loadingActor = new GameObject("Selection portrait / " + definition.id);
            loadingActor.transform.SetParent(transform, false);
            // Hidden from every gameplay view, even while an asynchronous VRM is importing.
            loadingActor.transform.position = new Vector3(1000, 0, 0);
            var actor = loadingActor.AddComponent<HumanoidReplay>();
            actor.externallyDriven = true; actor.playing = false;
            if (definition.modelKind == "prefab")
            {
                var prefab = Resources.Load<GameObject>(definition.resourcePath);
                if (prefab == null) throw new FileNotFoundException("Missing selection model: " + definition.id);
                var model = Instantiate(prefab, loadingActor.transform);
                actor.existingHumanoid = model.GetComponent<Animator>();
            }
            await actor.LoadAsync(definition.modelKind == "vrm" ? Path.Combine(root, definition.modelFile) : null, motion);
            if (disposed || actor == null) return null;
            foreach (Transform node in loadingActor.GetComponentsInChildren<Transform>(true)) node.gameObject.layer = PortraitLayer;
            foreach (var renderer in loadingActor.GetComponentsInChildren<Renderer>(true))
            {
                renderer.shadowCastingMode = ShadowCastingMode.Off;
                renderer.receiveShadows = false;
                if (renderer is SkinnedMeshRenderer skin) skin.updateWhenOffscreen = true;
            }
            DuelFighterVisuals.ApplyLitSurfaces(actor,materials);
            actor.Apply(0); actor.ProcessSecondary();
            foreach(var material in materials) material.SetVector("_FaceForward",DuelFighterVisuals.FaceDirection(actor));
            return actor;
        }

        void Capture(string id, HumanoidReplay actor)
        {
            var go = new GameObject("Selection studio capture");
            var camera = go.AddComponent<Camera>(); camera.enabled = false;
            camera.cameraType = CameraType.Preview; camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = Color.clear; camera.cullingMask = 1 << PortraitLayer;
            camera.nearClipPlane = .02f; camera.farClipPlane = 15;
            camera.allowHDR = true; camera.allowMSAA = true; camera.orthographic = true;
            var oldActive = RenderTexture.active;
            using var studio = new PortraitStudio(go.transform,1<<PortraitLayer);
            try
            {
                Vector3 hip = actor.Bones[0].position, head = actor.Bones[4].position;
                float floor = Mathf.Min(actor.Bones[13].position.y, actor.Bones[17].position.y);
                float height = Mathf.Max(.8f, head.y - floor);
                float bottom = hip.y - height * .38f;
                // SkinnedMeshRenderer.bounds can retain the imported animation envelope. Use the
                // evaluated four-weight world-space vertices, just like the native sole probe.
                var silhouette = UpperBodyVertices(actor.ModelRoot, bottom);
                if (silhouette.Count == 0) throw new InvalidOperationException("Portrait model has no upper-body surface: " + id);
                float top = head.y;
                foreach (var point in silhouette) top = Mathf.Max(top, point.y);
                Vector3 target = Vector3.Lerp(hip, head, .36f); target.y = (top + bottom) * .5f;
                camera.aspect = .75f;
                var pair = new RenderTexture[2];
                for (int side = 0; side < 2; side++)
                {
                    // Both views face the actual replay pose, with opposing three-quarter angles.
                    camera.transform.position = target + new Vector3(-3.5f, .04f, side == 0 ? 1.5f : -1.5f);
                    camera.transform.LookAt(target);
                    // Fit the exact posed upper-body silhouette, including the complete hat.
                    float minX = float.PositiveInfinity, maxX = float.NegativeInfinity;
                    float maxY = float.NegativeInfinity;
                    foreach (var point in silhouette)
                    {
                        float x = Vector3.Dot(point - target, camera.transform.right);
                        minX = Mathf.Min(minX, x); maxX = Mathf.Max(maxX, x);
                        maxY = Mathf.Max(maxY, Vector3.Dot(point - target, camera.transform.up));
                    }
                    float horizontalShift = (minX + maxX) * .5f;
                    float halfWidth = (maxX - minX) * .5f;
                    float bottomY = Vector3.Dot(new Vector3(target.x, bottom, target.z) - target, camera.transform.up);
                    float verticalShift = (maxY + bottomY) * .5f;
                    camera.transform.position += camera.transform.right * horizontalShift;
                    camera.transform.position += camera.transform.up * verticalShift;
                    float padding = height * .022f;
                    camera.orthographicSize = Mathf.Max((maxY - bottomY) * .5f + padding, (halfWidth + padding) / camera.aspect);
                    Debug.Log(FormattableString.Invariant($"DOLLFIGHT_SELECTION_FRAME id={id} side={side} upperHeight={maxY - bottomY:F3} upperWidth={halfWidth * 2:F3} frameHeight={camera.orthographicSize * 2:F3} upperFill={(maxY - bottomY) / (camera.orthographicSize * 2):F3} vertices={silhouette.Count}"));

                    pair[side] = new RenderTexture(720, 960, 24, RenderTextureFormat.ARGB32) {
                        name = id + " selection portrait " + side, antiAliasing = 4,
                        filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp
                    };
                    pair[side].Create(); studio.Render(camera,pair[side]);
                }
                images[id] = pair;
                // The small roster has its own face/shoulder composition. A wide hat must not
                // shrink the identifiable face just because the large poster fits its silhouette.
                camera.aspect = 1;
                camera.orthographicSize = height * .31f;
                Vector3 faceTarget = head - Vector3.up * height * .13f;
                camera.transform.position = faceTarget + new Vector3(-3.5f, .04f, 1.5f);
                camera.transform.LookAt(faceTarget);

                var roster = new RenderTexture(400, 400, 24, RenderTextureFormat.ARGB32) {
                    name = id + " roster face", antiAliasing = 4, filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp
                };
                roster.Create(); studio.Render(camera,roster);
                rosterImages[id] = roster;
            }
            finally
            {
                camera.targetTexture = null; RenderTexture.active = oldActive;
                Destroy(go);
            }
        }

        static List<Vector3> UpperBodyVertices(Transform modelRoot, float bottom)
        {
            var points = new List<Vector3>();
            foreach (var renderer in modelRoot.GetComponentsInChildren<SkinnedMeshRenderer>())
            {
                if (!renderer.enabled || !renderer.gameObject.activeInHierarchy || renderer.sharedMesh == null) continue;
                var mesh = renderer.sharedMesh;
                var vertices = mesh.vertices; var weights = mesh.boneWeights;
                var binds = mesh.bindposes; var bones = renderer.bones;
                var palette = new Matrix4x4[bones.Length];
                for (int i = 0; i < bones.Length && i < binds.Length; i++)
                    if (bones[i] != null) palette[i] = bones[i].localToWorldMatrix * binds[i];
                for (int i = 0; i < vertices.Length && i < weights.Length; i++)
                {
                    var weight = weights[i]; var vertex = vertices[i];
                    Vector3 point = WeightedPoint(palette, weight.boneIndex0, weight.weight0, vertex) +
                        WeightedPoint(palette, weight.boneIndex1, weight.weight1, vertex) +
                        WeightedPoint(palette, weight.boneIndex2, weight.weight2, vertex) +
                        WeightedPoint(palette, weight.boneIndex3, weight.weight3, vertex);
                    if (point.y >= bottom) points.Add(point);
                }
            }
            foreach (var renderer in modelRoot.GetComponentsInChildren<MeshRenderer>())
            {
                if (!renderer.enabled || !renderer.gameObject.activeInHierarchy) continue;
                var filter = renderer.GetComponent<MeshFilter>();
                if (filter == null || filter.sharedMesh == null) continue;
                foreach (var vertex in filter.sharedMesh.vertices)
                {
                    var point = renderer.transform.TransformPoint(vertex);
                    if (point.y >= bottom) points.Add(point);
                }
            }
            return points;
        }

        static Vector3 WeightedPoint(Matrix4x4[] palette, int index, float weight, Vector3 vertex) =>
            weight > 0 && index >= 0 && index < palette.Length ? palette[index].MultiplyPoint3x4(vertex) * weight : Vector3.zero;

        void OnDestroy()
        {
            disposed = true; StopAllCoroutines();
            if (loadingActor != null) Destroy(loadingActor);
            foreach (var pair in images.Values) foreach (var texture in pair)
                if (texture != null) { texture.Release(); Destroy(texture); }
            foreach (var texture in rosterImages.Values) if (texture != null) { texture.Release(); Destroy(texture); }
            foreach (var material in materials) if (material != null) Destroy(material);
            images.Clear(); rosterImages.Clear(); materials.Clear();
        }
    }

    // The capture is synchronous. Restore all scene lighting before another camera renders.
    internal sealed class PortraitStudio : IDisposable
    {
        readonly AmbientMode mode = RenderSettings.ambientMode;
        readonly Color ambient = RenderSettings.ambientLight;
        readonly Color sky = RenderSettings.ambientSkyColor, equator = RenderSettings.ambientEquatorColor, ground = RenderSettings.ambientGroundColor;
        readonly Light sun = RenderSettings.sun;
        readonly Vector4 rim = Shader.GetGlobalVector("_DuelRimDir");
        readonly Color shadow = Shader.GetGlobalColor("_DuelShadowColor");
        readonly Dictionary<Light,int> sceneMasks = new Dictionary<Light,int>();
        readonly Light key, fill, back;
        readonly Transform parent;
        readonly Material grade;

        public PortraitStudio(Transform parent,int mask)
        {
            this.parent=parent;
            var shader=Resources.Load<Shader>("DollFight/Shaders/ScreenEffects");
            if (shader!=null && shader.isSupported && SystemInfo.SupportsRenderTextureFormat(RenderTextureFormat.ARGBHalf))
                grade=new Material(shader) { hideFlags=HideFlags.HideAndDontSave };
            foreach(var light in UnityEngine.Object.FindObjectsByType<Light>(FindObjectsSortMode.None))
                if((light.cullingMask&mask)!=0) { sceneMasks[light]=light.cullingMask; light.cullingMask&=~mask; }
            key=Light("Portrait key",new Color(1,.96f,.92f),.96f,mask);
            fill=Light("Portrait fill",new Color(.76f,.88f,1),.26f,mask);
            back=Light("Portrait backlight",new Color(.86f,.96f,1),.88f,mask);
            RenderSettings.sun=key;
            RenderSettings.ambientMode=AmbientMode.Flat; RenderSettings.ambientLight=new Color(.36f,.40f,.52f);
            Shader.SetGlobalColor("_DuelShadowColor",new Color(.54f,.60f,.82f));
        }

        Light Light(string name,Color tint,float strength,int mask)
        {
            var light=new GameObject(name).AddComponent<Light>(); light.transform.SetParent(parent,false);
            light.type=LightType.Directional; light.color=tint; light.intensity=strength;
            light.renderMode=LightRenderMode.ForcePixel; light.cullingMask=mask; light.shadows=LightShadows.None;
            return light;
        }

        public void Render(Camera camera, RenderTexture target)
        {
            var rotation=camera.transform.rotation;
            key.transform.rotation=rotation*Quaternion.Euler(21,-30,0);
            fill.transform.rotation=rotation*Quaternion.Euler(8,48,0);
            back.transform.rotation=rotation*Quaternion.Euler(15,155,0);
            Shader.SetGlobalVector("_DuelRimDir",-back.transform.forward);
            var previous=camera.targetTexture;
            var active=RenderTexture.active;
            var hdr=grade==null ? null : RenderTexture.GetTemporary(target.width,target.height,24,
                RenderTextureFormat.ARGBHalf,RenderTextureReadWrite.Linear,target.antiAliasing);
            try
            {
                camera.targetTexture=hdr!=null?hdr:target;
                camera.Render();
                if (hdr!=null) Graphics.Blit(hdr,target,grade,4);
            }
            finally
            {
                camera.targetTexture=previous;
                RenderTexture.active=active;
                if (hdr!=null) RenderTexture.ReleaseTemporary(hdr);
            }
        }

        public void Dispose()
        {
            key.enabled=fill.enabled=back.enabled=false;
            if (grade!=null) UnityEngine.Object.Destroy(grade);
            foreach(var pair in sceneMasks) if(pair.Key!=null) pair.Key.cullingMask=pair.Value;
            RenderSettings.sun=sun;
            RenderSettings.ambientLight=ambient;
            RenderSettings.ambientSkyColor=sky; RenderSettings.ambientEquatorColor=equator; RenderSettings.ambientGroundColor=ground;
            RenderSettings.ambientMode=mode;
            Shader.SetGlobalVector("_DuelRimDir",rim); Shader.SetGlobalColor("_DuelShadowColor",shadow);
        }
    }
}
