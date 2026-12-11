using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using DollFight;
using DollFight.Environments;
using GaussianSplatting.Runtime;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.TestTools;

namespace AstraUnity.Editor
{
    public sealed class ChurchRelightingGpuTests
    {
        const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
        struct ViewPoint { public Vector3 ndc; public uint axis1, axis2, rg, ba; }

        [Test]
        public void FighterConversionPreservesBlendedVrmEyesBelowQueue3000()
        {
            var root = GameObject.CreatePrimitive(PrimitiveType.Quad);
            var actor = root.AddComponent<HumanoidReplay>();
            var shader = Shader.Find("VRM10/MToon10");
            var skin = new Material(shader) { name = "Face_SKIN", renderQueue = 2000 };
            var lash = new Material(shader) { name = "FaceEyeline", renderQueue = 2501 };
            var iris = new Material(shader) { name = "EyeIris", renderQueue = 2450 };
            var clones = new List<Material>();
            try
            {
                lash.SetOverrideTag("RenderType", "Transparent");
                iris.SetOverrideTag("RenderType", "TransparentCutout");
                iris.SetFloat("_Cutoff", .36f);
                iris.SetInt("_M_CullMode", (int)CullMode.Off);
                root.GetComponent<Renderer>().sharedMaterials = new[] { skin, lash, iris };
                typeof(HumanoidReplay).GetField("modelRoot", Private).SetValue(actor, root.transform);
                typeof(DuelFighterVisuals).GetMethod("ApplyLitSurfaces", BindingFlags.Static | BindingFlags.NonPublic)
                    .Invoke(null, new object[] { actor, clones });
                var result = root.GetComponent<Renderer>().sharedMaterials;
                Assert.That(result[0].shader.name, Is.EqualTo("DollFight/Fighter Rim"));
                Assert.That(result[0].GetFloat("_FaceNormalBlend"), Is.EqualTo(.38f));
                Assert.That(result[1], Is.SameAs(lash));
                Assert.That(result[2].renderQueue, Is.EqualTo(2450));
                Assert.That(result[2].GetFloat("_Cutoff"), Is.EqualTo(.36f));
                Assert.That(result[2].GetFloat("_Cull"), Is.Zero);
            }
            finally
            {
                Object.DestroyImmediate(root);
                foreach (var clone in clones) Object.DestroyImmediate(clone);
                Object.DestroyImmediate(skin); Object.DestroyImmediate(lash); Object.DestroyImmediate(iris);
            }
        }

        [Test]
        public void FighterShaderUsesProbeForDiffuseAndForRimWithBlackAlbedo()
        {
            var sphere = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            var camera = new GameObject("Probe material camera").AddComponent<Camera>();
            var atlas = new Texture2D(4, 2, TextureFormat.RGBAFloat, false, true) { filterMode = FilterMode.Point };
            var pixels = new Texture2D(64, 64, TextureFormat.RGBAHalf, false, true);
            var target = new RenderTexture(64, 64, 24, RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear);
            var material = new Material(Resources.Load<Shader>("DollFight/Shaders/FighterRim"));
            var previous = RenderTexture.active;
            bool asyncShaders = ShaderUtil.allowAsyncCompilation, fog = RenderSettings.fog;
            try
            {
                ShaderUtil.allowAsyncCompilation = false;
                RenderSettings.fog = false;
                sphere.layer = 30;
                sphere.transform.position = new Vector3(50, 50, 50);
                sphere.GetComponent<Renderer>().sharedMaterial = material;
                camera.enabled = false; camera.cameraType = CameraType.Preview;
                camera.cullingMask = 1 << sphere.layer;
                camera.transform.position = sphere.transform.position + Vector3.back * 2;
                camera.clearFlags = CameraClearFlags.SolidColor; camera.backgroundColor = Color.black;
                camera.orthographic = true; camera.orthographicSize = .56f;
                camera.renderingPath = RenderingPath.Forward;
                camera.targetTexture = target;
                // Pure red and pure blue isotropic probes, both fully populated.
                var rows = new Color[8];
                rows[0].a = rows[3].a = rows[6].a = rows[7].a = 1;
                atlas.SetPixels(rows); atlas.Apply();
                material.SetTexture("_ScanProbeAtlas", atlas);
                material.EnableKeyword("DOLLFIGHT_SCAN_PROBE");
                Color Read(float row, int x)
                {
                    material.SetFloat("_ScanProbeV", row);
                    camera.Render();
                    RenderTexture.active = target;
                    pixels.ReadPixels(new Rect(0, 0, 64, 64), 0, 0);
                    return pixels.GetPixel(x, 32);
                }
                material.SetFloat("_RimStrength", 0);
                Color diffuseRed = Read(.25f, 32), diffuseBlue = Read(.75f, 32);
                Assert.That(diffuseRed.r - diffuseBlue.r, Is.GreaterThan(.35f));
                Assert.That(diffuseBlue.b - diffuseRed.b, Is.GreaterThan(.35f));
                material.color = Color.black;
                material.SetFloat("_RimStrength", 1); material.SetFloat("_RimPower", 1);
                Color rimRed = Read(.25f, 57), rimBlue = Read(.75f, 57);
                Assert.That(rimRed.r - rimBlue.r, Is.GreaterThan(.15f));
                Assert.That(rimBlue.b - rimRed.b, Is.GreaterThan(.15f));

                // Opposite world-X gradients with the same ambient must flip the lit side.
                rows[0] = new Color(.7f, 0, 0, .75f);
                rows[4] = new Color(-.7f, 0, 0, .75f);
                atlas.SetPixels(rows); atlas.Apply();
                material.color = Color.white; material.SetFloat("_RimStrength", 0);
                Assert.That(Read(.25f, 52).r - Read(.75f, 52).r, Is.GreaterThan(.3f));
                Assert.That(Read(.75f, 12).r - Read(.25f, 12).r, Is.GreaterThan(.3f));
            }
            finally
            {
                ShaderUtil.allowAsyncCompilation = asyncShaders; RenderSettings.fog = fog;
                camera.targetTexture = null; RenderTexture.active = previous;
                Object.DestroyImmediate(camera.gameObject); Object.DestroyImmediate(sphere);
                Object.DestroyImmediate(material); Object.DestroyImmediate(target);
                Object.DestroyImmediate(pixels); Object.DestroyImmediate(atlas);
            }
        }

        [UnityTest]
        public IEnumerator BothSpzOrdersLightIndependentFightersAndShadowOnlyGroundSplats()
        {
            if (!SystemInfo.supportsComputeShaders || SystemInfo.graphicsDeviceType == GraphicsDeviceType.Direct3D11)
                Assert.Ignore("The Gaussian renderer requires compute wave operations. Use -force-d3d12 on Windows.");
            foreach (int order in new[] { 1, 3 })
            {
                var stage = new GameObject("Church lighting test");
                string path = Path.Combine(Application.temporaryCachePath, System.Guid.NewGuid() + ".spz");
                var materials = new Material[2];
                try
                {
                    var go = new GameObject("Reflected scan");
                    go.transform.SetParent(stage.transform);
                    go.SetActive(false);
                    go.transform.position = new Vector3(.4f, 2, -.25f);
                    go.transform.localScale = new Vector3(-1.1f, -1, 1.2f);
                    WriteSpz(path, go.transform, order);
                    var scan = go.AddComponent<GaussianSplatRenderer>();
                    scan.m_SourcePath = path;
                    scan.m_SHOrder = 0; // The probe must still use the stored first or third band.
                    go.SetActive(true);
                    double deadline = EditorApplication.timeSinceStartup + 30;
                    while (scan.isLoading && EditorApplication.timeSinceStartup < deadline) yield return null;
                    Assert.That(scan.HasValidRenderSetup, Is.True, scan.loadError);

                    var demo = stage.AddComponent<DollFightDemo>();
                    stage.AddComponent<DuelArtDirection>();
                    var actors = new HumanoidReplay[2];
                    for (int p = 0; p < 2; p++)
                    {
                        materials[p] = new Material(Resources.Load<Shader>("DollFight/Shaders/FighterRim"));
                        actors[p] = Pose(stage.transform, p * 9, materials[p]);
                    }
                    typeof(DollFightDemo).GetProperty("Actors").SetValue(demo, actors);
                    typeof(DollFightDemo).GetProperty("Ready").SetValue(demo, true);
                    var camera = stage.AddComponent<Camera>();
                    camera.enabled = false;
                    var rest = ReadView(scan, camera);
                    typeof(ChurchFighterLighting).GetMethod("Bind", BindingFlags.NonPublic | BindingFlags.Static)
                        .Invoke(null, new object[] { scan, demo });
                    var lighting = go.GetComponent<ChurchFighterLighting>();
                    Assert.That(lighting, Is.Not.Null);
                    void Tick()
                    {
                        typeof(ChurchFighterLighting).GetField("nextSample", Private).SetValue(lighting, 0f);
                        typeof(ChurchFighterLighting).GetMethod("LateUpdate", Private).Invoke(lighting, null);
                    }
                    Tick();
                    var atlas = (RenderTexture)materials[0].GetTexture("_ScanProbeAtlas");
                    Assert.That(materials[1].GetTexture("_ScanProbeAtlas"), Is.SameAs(atlas));
                    Assert.That(materials[0].GetFloat("_ScanProbeV"), Is.EqualTo(.25f));
                    Assert.That(materials[1].GetFloat("_ScanProbeV"), Is.EqualTo(.75f));
                    var probe = ReadProbe(atlas);
                    Assert.That(probe[0].x, Is.GreaterThan(.04f), $"SH{order} bright side must be world +X");
                    Assert.That(probe[3].x, Is.LessThan(-.2f));
                    Assert.That(probe[3].w, Is.EqualTo(1));
                    Assert.That(probe[6].w, Is.GreaterThan(probe[4].w + .20f), "P2 occupies a blue neighbourhood");
                    Assert.That(Mathf.Abs(probe[6].x), Is.LessThan(.01f), "Uniform radiance has no directional gradient");

                    var shaded = ReadView(scan, camera);
                    Assert.That(shaded[0].rg >> 16, Is.LessThan(rest[0].rg >> 16), "Contact beneath the soles");
                    Assert.That(shaded[0].ba & 0xffff, Is.EqualTo(rest[0].ba & 0xffff), "Opacity");
                    Assert.That(shaded[0].axis1, Is.EqualTo(rest[0].axis1));
                    Assert.That(shaded[0].axis2, Is.EqualTo(rest[0].axis2));
                    Assert.That(shaded[0].ndc, Is.EqualTo(rest[0].ndc));
                    Assert.That(shaded[1], Is.EqualTo(rest[1]), "Airborne splat");
                    Assert.That(shaded[2], Is.EqualTo(rest[2]), "Vertical wall at sole height");
                    Assert.That(shaded[3].rg >> 16, Is.LessThan(rest[3].rg >> 16), "Projected torso on the dark side");
                    Assert.That(shaded[4], Is.EqualTo(rest[4]), "Opposite side of stance");

                    actors[0].transform.position += Vector3.right * .48f;
                    Tick();
                    Assert.That(ReadView(scan, camera)[4].rg >> 16, Is.LessThan(rest[4].rg >> 16), "Moving sole");
                    actors[0].transform.position += Vector3.up * 1.2f;
                    Tick();
                    Assert.That(ReadView(scan, camera), Is.EqualTo(rest), "Airborne fighter releases old footprint");
                    actors[0].transform.position += Vector3.forward * 20;
                    Tick();
                    Assert.That(ReadProbe(atlas)[3].w, Is.Zero, "No samples in range");
                    lighting.enabled = false;
                    // Invoke explicitly in EditMode, where this runtime component has no player loop.
                    typeof(ChurchFighterLighting).GetMethod("OnDisable", Private).Invoke(lighting, null);
                    Assert.That(materials[1].IsKeywordEnabled("DOLLFIGHT_SCAN_PROBE"), Is.False);
                    Assert.That(materials[1].GetTexture("_ScanProbeAtlas"), Is.Null);
                }
                finally
                {
                    Object.DestroyImmediate(stage);
                    foreach (var material in materials) if (material != null) Object.DestroyImmediate(material);
                    File.Delete(path);
                }
            }
        }

        static HumanoidReplay Pose(Transform root, float x, Material material)
        {
            var actor = new GameObject("Test fighter").AddComponent<HumanoidReplay>();
            actor.transform.SetParent(root);
            actor.transform.position = Vector3.right * x;
            var model = new GameObject("Body");
            model.transform.SetParent(actor.transform, false);
            model.AddComponent<MeshRenderer>().sharedMaterial = material;
            var bones = new Transform[19];
            foreach (int slot in new[] { 2, 13, 14, 17, 18 })
            {
                bones[slot] = new GameObject("Joint " + slot).transform;
                bones[slot].SetParent(model.transform, false);
                bones[slot].localPosition = slot == 2 ? Vector3.up * 1.3f :
                    new Vector3(slot < 17 ? -.08f : .08f, slot == 13 || slot == 17 ? .07f : .025f, 0);
            }
            typeof(HumanoidReplay).GetField("modelRoot", Private).SetValue(actor, model.transform);
            typeof(HumanoidReplay).GetField("bones", Private).SetValue(actor, bones);
            typeof(HumanoidReplay).GetField("ready", Private).SetValue(actor, true);
            return actor;
        }

        static Vector4[] ReadProbe(RenderTexture atlas)
        {
            var request = AsyncGPUReadback.Request(atlas);
            request.WaitForCompletion();
            Assert.That(request.hasError, Is.False);
            return request.GetData<Vector4>().ToArray();
        }

        static ViewPoint[] ReadView(GaussianSplatRenderer scan, Camera camera)
        {
            using var view = new GraphicsBuffer(GraphicsBuffer.Target.Structured, scan.splatCount, 28);
            using var depths = new GraphicsBuffer(GraphicsBuffer.Target.Structured, scan.splatCount, 4);
            using var keys = new GraphicsBuffer(GraphicsBuffer.Target.Structured, scan.splatCount, 4);
            using var cmd = new CommandBuffer();
            typeof(GaussianSplatRenderer).GetMethod("CalcViewData", Private).Invoke(scan, new object[] {
                cmd, camera, view, depths, keys, 0, true, Matrix4x4.Perspective(65, 1.5f, .01f, 20),
                Matrix4x4.Translate(new Vector3(0, -.6f, -4)), 300, 200 });
            Graphics.ExecuteCommandBuffer(cmd);
            var result = new ViewPoint[5];
            view.GetData(result, 0, 0, result.Length);
            return result;
        }

        static void WriteSpz(string path, Transform scan, int order)
        {
            var world = new List<Vector3> { Vector3.zero, Vector3.up * .6f, Vector3.zero,
                Vector3.left * .48f, Vector3.right * .48f };
            // The SH1 file exceeds the runtime sampling budget; the SH3 file fits in it.
            int raysPerSide = order == 1 ? 33000 : 40;
            for (int p = 0; p < 2; p++)
            for (int side = -1; side <= 1; side += 2)
            for (int i = 0; i < raysPerSide; i++)
                world.Add(new Vector3(p * 9 + side * 2, i % 2 == 0 ? .18f : 1.3f, (i % 5 - 2) * .03f));

            using var file = File.Create(path);
            using var gzip = new GZipStream(file, CompressionMode.Compress);
            using var writer = new BinaryWriter(new BufferedStream(gzip));
            writer.Write(0x5053474e); writer.Write(2); writer.Write(world.Count);
            writer.Write((byte)order); writer.Write((byte)12); writer.Write((ushort)0);
            foreach (var point in world)
            {
                Vector3 local = scan.InverseTransformPoint(point);
                for (int k = 0; k < 3; k++)
                {
                    int v = Mathf.RoundToInt(local[k] * 4096);
                    writer.Write((byte)v); writer.Write((byte)(v >> 8)); writer.Write((byte)(v >> 16));
                }
            }
            foreach (var point in world) writer.Write((byte)255);
            foreach (var point in world)
            {
                bool blue = point.x > 5;
                writer.Write((byte)(blue ? 96 : 128)); writer.Write((byte)128); writer.Write((byte)(blue ? 180 : 128));
            }
            for (int i = 0; i < world.Count; i++)
            {
                writer.Write((byte)102); writer.Write((byte)(i == 2 ? 102 : 50)); writer.Write((byte)(i == 2 ? 50 : 102));
            }
            foreach (var point in world) for (int k = 0; k < 3; k++) writer.Write((byte)128);
            int coefficients = (order + 1) * (order + 1) - 1;
            for (int i = 0; i < world.Count; i++)
            for (int c = 0; c < coefficients; c++)
            {
                // First-order X or third-order X(X²-3Y²), written only to P1's environment.
                byte value = (byte)(i >= 5 && world[i].x < 5 && c == coefficients - 1 ? 244 : 128);
                writer.Write(value); writer.Write(value); writer.Write(value);
            }
        }
    }
}
