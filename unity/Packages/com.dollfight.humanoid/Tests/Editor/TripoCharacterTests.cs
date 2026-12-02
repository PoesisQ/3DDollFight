using System.IO;
using System.Linq;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace DollFight.Tests
{
    public sealed class TripoCharacterTests
    {
        const string PrefabPath = "Assets/Resources/DollFight/Characters/TripoB9E9.prefab";

        [Test]
        public void PreparedPrefabHasAllReplayBonesInMeterScaleTPose()
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);
            Assert.That(prefab, Is.Not.Null, "Run DollFight.Editor.TripoCharacterImport.Prepare first.");
            var instance = Object.Instantiate(prefab);
            try
            {
                var animator = instance.GetComponent<Animator>();
                Assert.That(animator, Is.Not.Null);
                Assert.That(animator.avatar, Is.Not.Null);
                Assert.That(animator.avatar.isHuman && animator.avatar.isValid, Is.True);
                Assert.That(animator.enabled, Is.False, "Replay owns bone transforms.");
                foreach (var bone in HumanoidReplay.BoneOrder)
                    Assert.That(animator.GetBoneTransform(bone), Is.Not.Null, bone.ToString());
                Assert.That(animator.GetBoneTransform(HumanBodyBones.Head).position.y,
                    Is.EqualTo(1.48f).Within(.015f));
                Assert.That(Vector3.Dot(instance.transform.forward, Vector3.forward), Is.GreaterThan(.999f));
                foreach (var side in new[] { HumanBodyBones.LeftUpperArm, HumanBodyBones.RightUpperArm })
                {
                    var upper = animator.GetBoneTransform(side);
                    var hand = animator.GetBoneTransform(side == HumanBodyBones.LeftUpperArm
                        ? HumanBodyBones.LeftHand : HumanBodyBones.RightHand);
                    var direction = (hand.position - upper.position).normalized;
                    Assert.That(Mathf.Abs(direction.y), Is.LessThan(.08f), side + " must be horizontal");
                    Assert.That(Mathf.Abs(direction.z), Is.LessThan(.08f), side + " must lie in the T-pose plane");
                    Assert.That(direction.x * (side == HumanBodyBones.LeftUpperArm ? -1 : 1),
                        Is.GreaterThan(.98f), side + " must match +Z-facing humanoid laterality");
                }
                foreach (var side in new[] { HumanBodyBones.LeftFoot, HumanBodyBones.RightFoot })
                {
                    var toe = animator.GetBoneTransform(side == HumanBodyBones.LeftFoot
                        ? HumanBodyBones.LeftToes : HumanBodyBones.RightToes);
                    Assert.That(toe.position.z - animator.GetBoneTransform(side).position.z,
                        Is.GreaterThan(.01f), side + " toes face +Z");
                }
            }
            finally { Object.DestroyImmediate(instance); }
        }

        [Test]
        public void PreparedPrefabUsesSuppliedAlbedoNormalAndPackedMetallicSmoothness()
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);
            Assert.That(prefab, Is.Not.Null);
            var skins = prefab.GetComponentsInChildren<SkinnedMeshRenderer>();
            Assert.That(skins.Length, Is.GreaterThan(0));
            Assert.That(skins.Sum(s => s.sharedMesh.triangles.Length / 3), Is.GreaterThan(1000));
            foreach (var material in skins.SelectMany(s => s.sharedMaterials))
            {
                Assert.That(material, Is.Not.Null);
                Assert.That(material.shader.name, Is.EqualTo("Standard"));
                foreach (string property in new[] { "_MainTex", "_BumpMap", "_MetallicGlossMap" })
                    Assert.That(material.GetTexture(property), Is.Not.Null, property);
                Assert.That(material.IsKeywordEnabled("_NORMALMAP"), Is.True);
                Assert.That(material.IsKeywordEnabled("_METALLICGLOSSMAP"), Is.True);
            }
        }

        [Test]
        public void PreparedPrefabReplaysRealMotionWithSoleContactAndFiniteSkinnedGeometry()
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);
            Assert.That(prefab, Is.Not.Null);
            var owner = new GameObject("Tripo replay regression");
            try
            {
                var body = Object.Instantiate(prefab, owner.transform);
                var replay = owner.AddComponent<HumanoidReplay>();
                replay.externallyDriven = true;
                replay.existingHumanoid = body.GetComponent<Animator>();
                string motion = Path.Combine(Application.streamingAssetsPath, "DollFight/player-1-motion.json");
                Assert.That(File.Exists(motion), Is.True, "Regression requires the supplied real replay.");
                // existingHumanoid takes the synchronous binding path; this
                // exercises actual weighted shoe sampling and replay/IK.
                replay.LoadAsync(null, File.ReadAllText(motion)).GetAwaiter().GetResult();
                Assert.That(replay.Ready, Is.True);
                for (int sample = 0; sample <= 12; sample++)
                {
                    replay.Apply(replay.Duration * sample / 12);
                    foreach (var bone in replay.Bones)
                    {
                        Assert.That(float.IsNaN(bone.position.sqrMagnitude) || float.IsInfinity(bone.position.sqrMagnitude), Is.False);
                        Assert.That(Vector3.Distance(bone.position, replay.Bones[0].position), Is.LessThan(3));
                        float rotationNorm = Quaternion.Dot(bone.rotation, bone.rotation);
                        Assert.That(float.IsNaN(rotationNorm) || float.IsInfinity(rotationNorm), Is.False);
                    }
                    foreach (var skin in body.GetComponentsInChildren<SkinnedMeshRenderer>())
                    {
                        var baked = new Mesh();
                        try
                        {
                            skin.BakeMesh(baked);
                            foreach (var vertex in baked.vertices)
                            {
                                Vector3 world = skin.transform.TransformPoint(vertex);
                                Assert.That(float.IsNaN(world.sqrMagnitude) || float.IsInfinity(world.sqrMagnitude), Is.False);
                                Assert.That(Vector3.Distance(world, replay.Bones[0].position), Is.LessThan(3),
                                    $"Skinned vertex escaped the body at t={replay.Duration * sample / 12:F2}");
                            }
                        }
                        finally { Object.DestroyImmediate(baked); }
                    }
                }
            }
            finally { Object.DestroyImmediate(owner); }
        }

        [TestCase(true)]
        [TestCase(false)]
        public void PalmTurnSharesForearmTwistAndFingerHingesReturnToRest(bool left)
        {
            var owner = new GameObject("Tracked hand regression");
            try
            {
                var model = Object.Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath), owner.transform);
                var animator = model.GetComponent<Animator>();
                var actor = owner.AddComponent<HumanoidReplay>();
                actor.externallyDriven = true;
                actor.existingHumanoid = animator;
                actor.LoadLiveAsync(null).GetAwaiter().GetResult();
                Assert.AreEqual(30, actor.HandBoneCount);
                Assert.AreEqual(30, actor.CurlBoneCount);
                var fore = actor.Bones[left ? 6 : 9]; var hand = actor.Bones[left ? 7 : 10];
                Quaternion foreRest = fore.rotation, handRest = hand.rotation;
                Vector3 wrist = hand.position, axis = (wrist - fore.position).normalized;
                var mcp = animator.GetBoneTransform(left ? HumanBodyBones.LeftMiddleProximal : HumanBodyBones.RightMiddleProximal);
                var pip = animator.GetBoneTransform(left ? HumanBodyBones.LeftMiddleIntermediate : HumanBodyBones.RightMiddleIntermediate);
                var dip = animator.GetBoneTransform(left ? HumanBodyBones.LeftMiddleDistal : HumanBodyBones.RightMiddleDistal);
                var tip = dip.GetChild(0);
                var index = animator.GetBoneTransform(left ? HumanBodyBones.LeftIndexProximal : HumanBodyBones.RightIndexProximal);
                var little = animator.GetBoneTransform(left ? HumanBodyBones.LeftLittleProximal : HumanBodyBones.RightLittleProximal);
                Vector3 y = (mcp.position - wrist).normalized;
                Vector3 x = Vector3.ProjectOnPlane(little.position - index.position, y).normalized;
                Vector3 z = Vector3.Cross(x, y), palm = left ? -z : z;
                Vector3 Local(Vector3 v) => new Vector3(Vector3.Dot(v,x), Vector3.Dot(v,y), Vector3.Dot(v,z));
                var joints = new Vector3[21];
                joints[10] = Local((pip.position - mcp.position).normalized);
                joints[11] = joints[10] + Local((dip.position - pip.position).normalized);
                joints[12] = joints[11] + Local((tip.position - dip.position).normalized);
                var rest = new[] { mcp.localRotation, pip.localRotation, dip.localRotation };
                Vector3 pipAim = (dip.position - pip.position).normalized;
                Vector3 hinge = Vector3.Cross(pipAim, palm).normalized;
                actor.wristJumpDegrees = 181f;
                actor.handSmoothing = 1000f;
                Quaternion swing = Quaternion.AngleAxis(33f, Vector3.Cross(axis, palm).normalized);
                Quaternion turn = swing * Quaternion.AngleAxis(150f, axis);
                for (int i = 0; i < 12; i++)
                {
                    actor.RemoveForearmRoll();
                    actor.ApplyHandSkeleton(left, joints, turn*x, turn*y, turn*z, 0f, .5f);
                    actor.ApplyHeldForearmRoll();
                }
                Assert.That(Quaternion.Angle(Quaternion.AngleAxis(85f, axis)*foreRest, fore.rotation), Is.LessThan(.1f));
                Assert.That(Quaternion.Angle(swing*Quaternion.AngleAxis(110f, axis)*handRest, hand.rotation), Is.LessThan(.1f));
                Assert.That(Vector3.Distance(wrist, hand.position), Is.LessThan(1e-5f));

                var noisy = (Vector3[])joints.Clone();
                noisy[11] = noisy[10] + Local(Quaternion.AngleAxis(130f, hinge)*pipAim + .3f*hinge);
                for (int i = 0; i < 10; i++)
                    actor.ApplyHandSkeleton(left, noisy, x,y,z, 0f, .5f);
                Assert.That(Quaternion.Angle(pip.localRotation, rest[1]), Is.EqualTo(105f).Within(.15f));
                actor.ApplyHandSkeleton(left, joints, x,y,z, 0f, .5f);
                Assert.That(Quaternion.Angle(mcp.localRotation, rest[0]), Is.LessThan(.15f));
                Assert.That(Quaternion.Angle(pip.localRotation, rest[1]), Is.LessThan(.15f));
                Assert.That(Quaternion.Angle(dip.localRotation, rest[2]), Is.LessThan(.15f));
                var curls = new float[30];
                curls[(left ? 0 : 15) + 7] = 1f;
                actor.ApplyFingerCurls(curls);
                Assert.That(Quaternion.Angle(pip.localRotation, rest[1]), Is.EqualTo(98f).Within(.15f));
                Assert.That(Vector3.Dot((dip.position - pip.position).normalized, palm), Is.GreaterThan(.75f));
            }
            finally { Object.DestroyImmediate(owner); }
        }

        [TestCase(true)]
        [TestCase(false)]
        public void LandmarksUseAnatomicalThumbAndFingerLimits(bool left)
        {
            var owner = new GameObject("Finger range regression");
            try
            {
                var model = Object.Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath), owner.transform);
                var actor = owner.AddComponent<HumanoidReplay>();
                actor.externallyDriven = true;
                var animator = actor.existingHumanoid = model.GetComponent<Animator>();
                actor.LoadLiveAsync(null).GetAwaiter().GetResult();
                actor.handSmoothing = 1000f;
                string side = left ? "Left" : "Right";
                Transform Bone(string name) => animator.GetBoneTransform(
                    (HumanBodyBones)System.Enum.Parse(typeof(HumanBodyBones), side + name));
                var y = (Bone("MiddleProximal").position - Bone("Hand").position).normalized;
                var x = Vector3.ProjectOnPlane(Bone("LittleProximal").position - Bone("IndexProximal").position, y).normalized;
                var z = Vector3.Cross(x, y);
                var palm = left ? -z : z;

                void Check(string joint, int landmark, float flex, float spread, float expectedFlex, float expectedSpread)
                {
                    actor.RestoreBindPose();
                    var bone = Bone(joint);
                    var tip = bone.GetChild(0);
                    var aim = (tip.position - bone.position).normalized;
                    var fold = landmark <= 3 ? Vector3.ProjectOnPlane(y, aim).normalized + .35f * palm : palm;
                    var hinge = Vector3.Cross(aim, fold).normalized;
                    var bend = Vector3.Cross(hinge, aim);
                    Vector3 Direction(float f, float s) => Quaternion.AngleAxis(f, hinge) * (Quaternion.AngleAxis(s, -bend) * aim);
                    var desired = Direction(flex, spread);
                    var points = new Vector3[21];
                    points[landmark + 1] = new Vector3(Vector3.Dot(desired, x), Vector3.Dot(desired, y), Vector3.Dot(desired, z));
                    actor.ApplyHandSkeleton(left, points, Vector3.zero, Vector3.zero, Vector3.zero, 0f, .5f);
                    var actual = tip.position - bone.position;
                    Assert.That(Vector3.Angle(actual, Direction(expectedFlex, expectedSpread)), Is.LessThan(.2f), side + joint);
                }
                Check("ThumbProximal", 1, -30f, 40f, -30f, 40f);
                Check("ThumbProximal", 1, -55f, 60f, -35f, 45f);
                Check("ThumbProximal", 1, 115f, -60f, 90f, -45f);
                Check("ThumbIntermediate", 2, -55f, 30f, -35f, 0f);
                Check("ThumbDistal", 3, 115f, -30f, 90f, 0f);
                Check("MiddleProximal", 9, -40f, 50f, -15f, 20f);
                Check("MiddleProximal", 9, 125f, -50f, 100f, -20f);
                Check("MiddleIntermediate", 10, -35f, 30f, 0f, 0f);
                Check("MiddleDistal", 11, 125f, -30f, 105f, 0f);
            }
            finally { Object.DestroyImmediate(owner); }
        }
    }
}
