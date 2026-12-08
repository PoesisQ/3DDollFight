using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using DollFight;
using DollFight.Environments;
using GaussianSplatting.Runtime;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.TestTools;

namespace AstraUnity.Editor
{
    public sealed class ScanCombatGpuTests
    {
        const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
        struct ViewPoint
        {
            public Vector3 ndc;
            public uint axis1, axis2, rg, ba;
        }

        [UnityTest]
        public IEnumerator ReflectedScanDeformsSortsRestoresAndBuildsCoverFromItsOwnPoints()
        {
            if (!SystemInfo.supportsComputeShaders || SystemInfo.graphicsDeviceType == GraphicsDeviceType.Direct3D11)
                Assert.Ignore("Run the scan renderer test with -force-d3d12 on Windows. Its compute kernel requires wave operations.");
            var stage = new GameObject("Synthetic scan test");
            string path = Path.Combine(Application.temporaryCachePath, System.Guid.NewGuid() + ".ply");
            try
            {
                var go = new GameObject("Reflected scan");
                go.SetActive(false);
                go.transform.SetParent(stage.transform);
                go.transform.localScale = new Vector3(2, -1, 1);
                go.transform.position = new Vector3(0, 2, 0);
                var scan = go.AddComponent<GaussianSplatRenderer>();
                var points = new List<Vector3> { new(.2f, 1, 0), new(2.4f, 1, 0) };
                for (int x = -20; x <= 20; x++)
                for (int z = -5; z <= 5; z++) points.Add(new Vector3(x * .13f, 0, z * .13f));
                // One wall at x=-1.5, plus a single low band at x=+1.5 (not cover).
                for (int h = 0; h < 30; h++)
                for (int z = -5; z <= 5; z++)
                {
                    points.Add(new Vector3(-1.5f, .1f * h, z * .05f));
                    points.Add(new Vector3(1.5f, .5f, z * .05f));
                }
                WritePly(path, go.transform, points);
                scan.m_SourcePath = path;
                go.SetActive(true);
                double deadline = UnityEditor.EditorApplication.timeSinceStartup + 30;
                while (scan.isLoading && UnityEditor.EditorApplication.timeSinceStartup < deadline) yield return null;
                Assert.That(scan.HasValidRenderSetup, Is.True, scan.loadError);
                var camera = stage.AddComponent<Camera>();
                camera.enabled = false;
                using var view = new GraphicsBuffer(GraphicsBuffer.Target.Structured, points.Count, 28);
                using var depths = new GraphicsBuffer(GraphicsBuffer.Target.Structured, points.Count, 4);
                using var keys = new GraphicsBuffer(GraphicsBuffer.Target.Structured, points.Count, 4);
                using var cmd = new CommandBuffer();
                var prepare = typeof(GaussianSplatRenderer).GetMethod("CalcViewData", Private);
                (ViewPoint[], uint) Read()
                {
                    cmd.Clear();
                    var cameraView = Matrix4x4.Translate(new Vector3(0, -1, -5));
                    prepare.Invoke(scan, new object[] {cmd, camera, view, depths, keys, 0, true,
                        Matrix4x4.Perspective(65, 1.5f, .01f, 20), cameraView, 300, 200});
                    Graphics.ExecuteCommandBuffer(cmd);
                    var result = new ViewPoint[2];
                    var depth = new uint[1];
                    view.GetData(result, 0, 0, 2);
                    depths.GetData(depth, 0, 0, 1);
                    return (result, depth[0]);
                }
                var (rest, restDepth) = Read();
                var demo = stage.AddComponent<DollFightDemo>();
                var feedback = stage.AddComponent<DuelFeedback>();
                feedback.hapticsEnabled = false;
                typeof(DollFightDemo).GetProperty("Feedback").SetValue(demo, feedback);
                typeof(ScanCombatEffects).GetMethod("Bind", BindingFlags.Static | BindingFlags.NonPublic)
                    .Invoke(null, new object[] { scan, demo });
                feedback.TickLive(true);
                var contact = new DuelContact { action = "heavy", outcome = "block", attacker = 1, defender = 0,
                    position = HumanoidReplay.StageToUnity(new Vector3(.1f, 1, 0)) };
                feedback.EmitLive(contact);
                Assert.That(Read().Item1, Is.EqualTo(rest));
                contact.outcome = "hit";
                feedback.EmitLive(contact);
                // Fixed ages keep GPU assertions independent of editor import/render frame time.
                var tints = (Vector4[])typeof(GaussianSplatRenderer).GetField("m_ImpactTints", Private).GetValue(scan);
                Assert.That(tints[0].z, Is.EqualTo(DuelUiArt.P2Cyan.b));
                tints[0].w = Time.unscaledTime - .14f;
                var (hit, hitDepth) = Read();
                Assert.That(hit[0].ndc, Is.Not.EqualTo(rest[0].ndc));
                Assert.That(hit[0].axis1, Is.Not.EqualTo(rest[0].axis1));
                Assert.That(hit[0].rg, Is.Not.EqualTo(rest[0].rg));
                Assert.That(hitDepth, Is.Not.EqualTo(restDepth));
                Assert.That(hit[1], Is.EqualTo(rest[1]));
                tints[0].w = Time.unscaledTime - 1;
                Assert.That(Read().Item1, Is.EqualTo(rest));
                contact.action = "ultimate";
                feedback.EmitLive(contact);
                tints[0].w = Time.unscaledTime - .18f;
                Assert.That(Read().Item1[1].ndc, Is.Not.EqualTo(rest[1].ndc));
                feedback.ResetAt(0, null);
                Assert.That(Read().Item1, Is.EqualTo(rest));

                var live = stage.AddComponent<LiveDuelController>();
                var fitter = typeof(ChurchEnvironment).Assembly.GetType("DollFight.Environments.ChurchScanCover");
                fitter.GetMethod("Build", BindingFlags.Static | BindingFlags.NonPublic).Invoke(null, new object[] {scan, live});
                var cover = new LiveStageCover(Physics.defaultPhysicsScene);
                Assert.That(cover.Trace(Vector3.up, Vector3.up + Vector3.left * 2, out var wall), Is.True);
                Assert.That(wall.point.x, Is.EqualTo(-1.5f).Within(.21f));
                Assert.That(cover.Trace(Vector3.up, Vector3.up + Vector3.right * 2, out _), Is.False);
            }
            finally
            {
                Object.DestroyImmediate(stage);
                File.Delete(path);
            }
        }

        static void WritePly(string path, Transform scan, List<Vector3> world)
        {
            using var file = new BinaryWriter(File.Create(path));
            string header = $"ply\nformat binary_little_endian 1.0\nelement vertex {world.Count}\n";
            foreach (var field in "x y z scale_0 scale_1 scale_2 rot_0 rot_1 rot_2 rot_3 f_dc_0 f_dc_1 f_dc_2 opacity".Split(' '))
                header += $"property float {field}\n";
            file.Write(System.Text.Encoding.ASCII.GetBytes(header + "end_header\n"));
            foreach (var point in world)
            {
                var p = scan.InverseTransformPoint(point);
                foreach (float v in new[] {p.x, p.y, p.z, -3, -3, -3, 1, 0, 0, 0, 0, 0, 0, 4}) file.Write(v);
            }
        }
    }
}
