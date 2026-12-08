using System;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;

namespace DollFight.Tests
{
    public sealed class LiveHitPresentationTests
    {
        GameObject root;
        Transform[] bones;
        HumanoidReplay actor;
        LiveHitPresentation presentation;
        double now;

        [SetUp]
        public void SetUp()
        {
            root = new GameObject("live presentation test");
            actor = root.AddComponent<HumanoidReplay>();
            int[] parents = { -1, 0, 1, 2, 3, 2, 5, 6, 2, 8, 9, 0, 11, 12, 13, 0, 15, 16, 17 };
            bones = new Transform[parents.Length];
            for (int i = 0; i < bones.Length; i++)
            {
                bones[i] = new GameObject(HumanoidReplay.BoneOrder[i].ToString()).transform;
                bones[i].SetParent(i == 0 ? root.transform : bones[parents[i]], false);
                bones[i].localPosition = Vector3.up * .15f;
            }
            bones[5].localPosition = Vector3.left * .20f;
            bones[8].localPosition = Vector3.right * .20f;
            typeof(HumanoidReplay).GetField("bones", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(actor, bones);
            presentation = root.AddComponent<LiveHitPresentation>();
            now = 14;
            typeof(LiveHitPresentation).GetField("clock", BindingFlags.Instance | BindingFlags.NonPublic)
                .SetValue(presentation, (Func<double>)(() => now));
            presentation.Initialize(actor, 0, null);
        }

        [TearDown]
        public void TearDown() { UnityEngine.Object.DestroyImmediate(root); }

        [Test]
        public void HeavyHoldsWorldPoseWhileTheSensorAdvancesAndRestoresExactLocalPose()
        {
            Vector3 atImpact = bones[0].position;
            presentation.Impact("hit", "head", 0, Vector3.forward, true, false);
            Render();
            Assert.That(Quaternion.Angle(Quaternion.identity, bones[4].rotation), Is.EqualTo(28).Within(.1f));
            Vector3 frozenHead = bones[4].position;
            presentation.RestorePose();
            Assert.That(Quaternion.Angle(Quaternion.identity, bones[4].rotation), Is.LessThan(.01f));

            Vector3 latest = atImpact + Vector3.right * .40f;
            bones[0].position = latest;
            Quaternion measured = bones[4].localRotation = Quaternion.Euler(5, 12, 4);
            now += .032;
            Render();
            Assert.That(Vector3.Distance(bones[4].position, frozenHead), Is.LessThan(.0001f));
            presentation.RestorePose();
            Assert.That(Vector3.Distance(bones[0].position, latest), Is.LessThan(.0001f));
            Assert.That(Quaternion.Angle(measured, bones[4].localRotation), Is.LessThan(.01f));

            now += .083; // 65 ms hold + 50 ms into a 100 ms convergence.
            Render();
            Assert.That(bones[0].position.x, Is.EqualTo(.20f).Within(.002f));
            presentation.RestorePose();
            now += .15;
            Render();
            Assert.That(Vector3.Distance(latest, bones[0].position), Is.LessThan(.0001f));
            Assert.That(Quaternion.Angle(measured, bones[4].localRotation), Is.LessThan(.01f));
        }

        [Test]
        public void ClashHoldsTheRenderPoseAndRestoresTheAdvancingSensorPose()
        {
            Vector3 origin = bones[0].position;
            presentation.Impact("clash", "hand", 1, Vector3.left, false, false);
            Render();
            presentation.RestorePose();
            bones[0].position = origin + Vector3.left * .12f;
            now += .04;
            Render();
            Assert.That(Vector3.Distance(bones[0].position, origin), Is.LessThan(.0001f));
            presentation.RestorePose();
            now += .15;
            Render();
            Assert.That(Vector3.Distance(bones[0].position, origin + Vector3.left * .12f), Is.LessThan(.0001f));
        }

        [Test]
        public void LightReactsWithoutHoldAndGlancingLeavesPoseAvailable()
        {
            presentation.Impact("hit", "torso", 0, Vector3.forward, false, false);
            Render();
            Assert.That(Quaternion.Angle(Quaternion.identity, bones[2].rotation), Is.EqualTo(12).Within(.1f));
            presentation.RestorePose();
            bones[0].position += Vector3.left;
            now += .02;
            Render();
            Assert.That(bones[0].position.x, Is.EqualTo(-1).Within(.0001f));
            presentation.Clear();
            presentation.Impact("glancing", "head", 0, Vector3.forward, false, false);
            Render();
            Assert.That(Quaternion.Angle(Quaternion.identity, bones[4].rotation), Is.LessThan(.01f));
        }

        [TestCase(0)]
        [TestCase(1)]
        public void LegHitBucklesTheContactedThighAndRestoresThePelvis(int side)
        {
            int hit = side == 0 ? 11 : 15, other = side == 0 ? 15 : 11;
            presentation.Impact("hit", "leg", side, Vector3.forward, false, false);
            Render();
            Assert.That(Quaternion.Angle(Quaternion.identity, bones[0].localRotation), Is.GreaterThan(3));
            Assert.That(Quaternion.Angle(Quaternion.identity, bones[hit].localRotation), Is.GreaterThan(12));
            Assert.That(Quaternion.Angle(Quaternion.identity, bones[other].localRotation), Is.LessThan(.01f));
            presentation.RestorePose();
            Assert.That(Quaternion.Angle(Quaternion.identity, bones[0].localRotation), Is.LessThan(.01f));
            Assert.That(Quaternion.Angle(Quaternion.identity, bones[hit].localRotation), Is.LessThan(.01f));
            now += .26;
            Render();
            Assert.That(Quaternion.Angle(Quaternion.identity, bones[hit].rotation), Is.LessThan(.01f));
        }

        [TestCase("head", 4)]
        [TestCase("torso", 2)]
        [TestCase("leg", 11)]
        public void RoundKoSlowsTheSensorPoseAndSpringAfterHitstopAndCatchesUp(string zone, int bone)
        {
            const float duration = .45f;
            double start = now;
            presentation.Impact("hit", zone, 0, Vector3.forward, true, true);
            for (int step = 0; step <= 15; step++)
            {
                presentation.RestorePose();
                now = start + step * .02;
                bones[0].localPosition = Vector3.right * (float)(now - start);
                presentation.Present(false, false, false, false, false, duration);
            }
            // At 300 ms the ordinary 180 ms freeze, 100 ms blend and 250 ms spring have all expired.
            Assert.That(bones[0].localPosition.x, Is.InRange(.08f, .10f));
            Assert.That(Quaternion.Angle(Quaternion.identity, bones[bone].rotation), Is.GreaterThan(.3f));
            presentation.RestorePose();
            Assert.That(bones[0].localPosition.x, Is.EqualTo(.30f).Within(.0001f));
            Assert.That(Quaternion.Angle(Quaternion.identity, bones[bone].rotation), Is.LessThan(.01f));

            now = start + .46;
            bones[0].localPosition = Vector3.right * .46f;
            presentation.Present(false, false, false, false, false, duration);
            Assert.That(bones[0].localPosition.x, Is.EqualTo(.46f));
            Assert.That(Quaternion.Angle(Quaternion.identity, bones[bone].rotation), Is.LessThan(.01f));
        }

        [Test]
        public void WarningsShareFighterCameraLayerAndClearingCancelsEveryCue()
        {
            var shader = Shader.Find("Unlit/Color");
            Assert.IsNotNull(shader);
            presentation.Initialize(actor, 1, shader);
            presentation.Present(true, false, true, false, true);
            var rings = root.GetComponentsInChildren<LineRenderer>();
            var trails = root.GetComponentsInChildren<TrailRenderer>();
            Assert.That(rings.Length, Is.EqualTo(4));
            Assert.That(trails.Length, Is.EqualTo(2));
            foreach (var ring in rings)
            {
                Assert.That(ring.gameObject.layer, Is.EqualTo(13));
                Assert.IsTrue(ring.enabled);
            }
            foreach (var trail in trails) Assert.IsTrue(trail.emitting);
            presentation.Clear();
            foreach (var ring in rings) Assert.IsFalse(ring.enabled);
            foreach (var trail in trails) Assert.IsFalse(trail.emitting);
        }

        void Render() { presentation.Present(false, false, false, false, false); }
    }
}
