using System.Reflection;
using NUnit.Framework;
using UnityEngine;

namespace DollFight.Tests
{
    public sealed class FirstPersonBodyTests
    {
        [Test]
        public void ReenabledViewSkinsMixedWeightsWithPrivateArmAndSharedLeg()
        {
            var stage = new GameObject("View rig test");
            var mesh = new Mesh();
            var worldPose = new Mesh();
            var viewPose = new Mesh();
            try
            {
                var model = Child(stage.transform, "Model");
                var actor = model.gameObject.AddComponent<HumanoidReplay>();
                var bones = new Transform[HumanoidReplay.BoneOrder.Length];
                int[] parents = { -1, 0, 1, 2, 3, 2, 5, 6, 2, 8, 9, 0, 11, 12, 13, 0, 15, 16, 17 };
                for (int i = 0; i < bones.Length; i++)
                    bones[i] = Child(parents[i] < 0 ? model : bones[parents[i]], HumanoidReplay.BoneOrder[i].ToString());
                const BindingFlags fields = BindingFlags.Instance | BindingFlags.NonPublic;
                typeof(HumanoidReplay).GetField("modelRoot", fields).SetValue(actor, model);
                typeof(HumanoidReplay).GetField("bones", fields).SetValue(actor, bones);
                typeof(HumanoidReplay).GetField("ready", fields).SetValue(actor, true);

                var finger = Child(bones[7], "Weighted finger");
                var leg = bones[13];
                var world = Child(model, "Skin").gameObject.AddComponent<SkinnedMeshRenderer>();
                mesh.vertices = new[] { Vector3.zero, Vector3.right, Vector3.up };
                mesh.bindposes = new[] { Matrix4x4.identity, Matrix4x4.identity };
                mesh.boneWeights = new[] {
                    new BoneWeight { boneIndex0 = 0, weight0 = 1 },
                    new BoneWeight { boneIndex0 = 1, weight0 = 1 },
                    new BoneWeight { boneIndex0 = 1, weight0 = .75f, boneIndex1 = 0, weight1 = .25f }
                };
                mesh.triangles = new[] { 0, 1, 2 };
                world.bones = new[] { finger, leg };
                world.rootBone = bones[0];
                world.sharedMesh = mesh;

                var camera = Child(stage.transform, "Camera").gameObject.AddComponent<Camera>();
                camera.transform.position = Vector3.back * 5;
                camera.enabled = false;
                var mirror = Child(stage.transform, "Mirror").gameObject.AddComponent<FirstPersonBody>();
                var offset = new Vector2(.15f, .08f);
                mirror.Initialize(actor, camera, 8, 9, offset);
                var rig = stage.transform.Find("Own view rig (pose copy only)");
                var view = rig.GetComponentInChildren<SkinnedMeshRenderer>(true);
                Assert.That(rig.gameObject.activeSelf, Is.False);
                Assert.That(view.bones[0], Is.Not.SameAs(finger));
                Assert.That(view.bones[1], Is.SameAs(leg));

                finger.localPosition = new Vector3(.35f, -.1f, .42f);
                leg.localPosition = Vector3.down;
                camera.enabled = true;
                typeof(FirstPersonBody).GetMethod("LateUpdate", BindingFlags.Instance | BindingFlags.NonPublic)
                    .Invoke(mirror, null);
                Assert.That(view.enabled && rig.gameObject.activeSelf, Is.True);
                world.BakeMesh(worldPose);
                view.BakeMesh(viewPose);
                var original = worldPose.vertices;
                var actual = viewPose.vertices;
                Vector3 shift = -camera.transform.forward * offset.x - Vector3.up * offset.y;
                Assert.That(Vector3.Distance(original[0], finger.localPosition), Is.LessThan(1e-5f));
                Assert.That(Vector3.Distance(actual[0], original[0] + shift), Is.LessThan(1e-5f));
                Assert.That(Vector3.Distance(actual[1], original[1]), Is.LessThan(1e-5f));
                // Unity may quantize stored skin weights to 16-bit precision.
                Assert.That(Vector3.Distance(actual[2], original[2] + .25f * shift), Is.LessThan(1e-4f));
            }
            finally
            {
                var rig = stage.transform.Find("Own view rig (pose copy only)");
                if (rig != null)
                {
                    foreach (var view in rig.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                        if (view.sharedMesh != null) Object.DestroyImmediate(view.sharedMesh);
                    Object.DestroyImmediate(rig.gameObject);
                }
                Object.DestroyImmediate(stage);
                Object.DestroyImmediate(mesh);
                Object.DestroyImmediate(worldPose);
                Object.DestroyImmediate(viewPose);
            }
        }

        static Transform Child(Transform parent, string name)
        {
            var child = new GameObject(name).transform;
            child.SetParent(parent, false);
            return child;
        }
    }
}
