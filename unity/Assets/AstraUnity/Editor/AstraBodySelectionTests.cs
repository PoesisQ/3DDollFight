using System.Reflection;
using NUnit.Framework;
using UnityEngine;

namespace AstraUnity.Editor
{
    public sealed class AstraBodySelectionTests
    {
        static SkeletonBody Person(int id, int sure, float depth)
        {
            var b = new SkeletonBody { id = id, status = 2, joints = new SkeletonJoint[19] };
            for (int i = 0; i < b.joints.Length; i++)
                b.joints[i] = new SkeletonJoint { type = i, status = i < sure ? 2 : 1, position = Vector3.forward * depth };
            return b;
        }

        [Test]
        public void DepthAndColourPinTheReliablePlayerAcrossADisappearingFrame()
        {
            var station = new GameObject("body selection");
            station.SetActive(false);
            try
            {
                var receiver = station.AddComponent<AstraSkeletonReceiver>();
                var select = typeof(AstraSkeletonReceiver).GetMethod("SelectOneBody", BindingFlags.NonPublic | BindingFlags.Instance);
                var bystander = Person(2, 8, 1650);
                var player = Person(13, 17, 2100);
                var farther = Person(1, 17, 3200);
                var frame = new SkeletonFrame { bodies = new[] { bystander, farther, player } };
                select.Invoke(receiver, new object[] { frame, 0.0 });
                Assert.AreSame(player, frame.bodies[0]);
                frame.bodies = new[] { bystander };
                select.Invoke(receiver, new object[] { frame, .08 });
                Assert.That(frame.bodies, Is.Empty);
                Assert.That(receiver.SelectedBodyId, Is.EqualTo(player.id));
                frame.bodies = new[] { bystander, player };
                select.Invoke(receiver, new object[] { frame, .2 });
                Assert.AreSame(player, frame.bodies[0]);
                frame.bodies = new[] { bystander };
                select.Invoke(receiver, new object[] { frame, .8 });
                Assert.AreSame(bystander, frame.bodies[0]);
            }
            finally { Object.DestroyImmediate(station); }
        }
    }
}
