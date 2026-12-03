using NUnit.Framework;
using UnityEngine;

namespace DollFight.Tests
{
    public sealed class DuelCollisionRigTests
    {
        [Test]
        public void SweptDiscsPreventACompleteCrossingInOneFrame()
        {
            var old0 = new Vector3(-1, 1, 0);
            var old1 = new Vector3(1, 2, 0);
            var next0 = new Vector3(1, 1, 0);
            var next1 = new Vector3(-1, 2, 0);
            DuelCollisionRig.ResolveStance(old0, old1, ref next0, ref next1, .5f);
            Assert.That(next1.x - next0.x, Is.EqualTo(.5f).Within(1e-5f));
            Assert.That(next0.y, Is.EqualTo(1));
            Assert.That(next1.y, Is.EqualTo(2));
        }

        [Test]
        public void SeparatedPlayersMayWalkPastEachOther()
        {
            var old0 = new Vector3(-1, 1, 0);
            var old1 = new Vector3(1, 1, .8f);
            var next0 = new Vector3(1, 1, 0);
            var next1 = new Vector3(-1, 1, .8f);
            DuelCollisionRig.ResolveStance(old0, old1, ref next0, ref next1, .5f);
            Assert.That(next0.x, Is.EqualTo(1));
            Assert.That(next1.x, Is.EqualTo(-1));
        }

        [Test]
        public void InitialOverlapSeparatesWithoutChangingHeight()
        {
            var hip = new Vector3(0, 1, 0);
            var next0 = hip;
            var next1 = hip;
            DuelCollisionRig.ResolveStance(hip, hip, ref next0, ref next1, .48f);
            Assert.That(Vector3.Distance(next0, next1), Is.EqualTo(.48f).Within(1e-5f));
            Assert.That((next0 + next1) * .5f, Is.EqualTo(hip));
        }

        [Test]
        public void CapsuleDistanceHandlesCrossingAndPointVolumes()
        {
            Assert.That(DuelCollisionRig.SegmentDistanceSquared(Vector3.left, Vector3.right,
                Vector3.down, Vector3.up), Is.EqualTo(0).Within(1e-6f));
            Assert.That(DuelCollisionRig.SegmentDistanceSquared(Vector3.forward, Vector3.forward,
                Vector3.down, Vector3.up), Is.EqualTo(1).Within(1e-6f));
        }
    }
}
