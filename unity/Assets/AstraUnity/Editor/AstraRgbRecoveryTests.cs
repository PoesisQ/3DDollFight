using NUnit.Framework;
using UnityEngine;

namespace AstraUnity.Editor
{
    public sealed class AstraRgbRecoveryTests
    {
        static SkeletonBody Body(bool optical, float x)
        {
            var body = new SkeletonBody { id = optical ? 241 : 7, status = 2, rgbRecovered = optical,
                joints = new SkeletonJoint[19] };
            for (int i = 0; i < 19; i++)
                body.joints[i] = new SkeletonJoint { type = i, status = optical ? 1 : 2, orientation = new float[9],
                    position = new Vector3(x + (i == 2 ? -170 : i == 5 ? 170 : 0), i * 12, 2100) };
            body.joints[1].position.y = body.joints[2].position.y = body.joints[5].position.y = 450;
            body.joints[9].position.y = 0;
            return body;
        }

        static SkeletonFrame Frame(int n, params SkeletonBody[] bodies) =>
            new SkeletonFrame { version=1, session="P2", sequence=n, sourceFrame=n, timestampMs=n*30,
                units="mm", bodies=bodies };

        [Test]
        public void RecoveryIsCameraScopedAndOneObservationPerExposure()
        {
            var fusion = new RgbBodyFusion();
            var raw = Frame(8);
            var rgb = Frame(6, Body(true, 10f));
            Assert.That(rgb.IsValid(), Is.True);
            rgb.session = "P1";
            Assert.That(fusion.Select(raw, rgb, .24, out _), Is.Null);
            rgb.session = "P2";
            Assert.That(fusion.Select(raw, rgb, .24, out bool fresh).rgbRecovered, Is.True);
            Assert.That(fresh, Is.True);
            Assert.That(fusion.Select(Frame(9), rgb, .27, out fresh), Is.SameAs(rgb.bodies[0]));
            Assert.That(fresh, Is.False);
            Assert.That(fusion.Select(Frame(13), rgb, .39, out _), Is.Null);
        }

        [Test]
        public void ConsistentNativeTrackTakesBackTheSameStationContinuously()
        {
            var fusion = new RgbBodyFusion();
            var optical = Frame(8, Body(true, 15f));
            var native = Body(false, 95f);
            fusion.Select(Frame(8), optical, .24, out _);
            for (int n = 9; n <= 10; n++)
                Assert.That(fusion.Select(Frame(n,native), optical, .03*n, out _).rgbRecovered, Is.True);
            var transition = fusion.Select(Frame(11,native), optical, .33, out _);
            Assert.That(transition.rgbRecovered, Is.False);
            Assert.That(fusion.SourceChanged, Is.True);
            Assert.That(transition.Joint(JointType.BaseSpine).position.x, Is.EqualTo(15f).Within(.01f));
            Assert.That(fusion.Select(Frame(18,native), null, .54, out _), Is.SameAs(native));
        }

        [Test]
        public void EmptyTorsoFlagCannotSuppressValidatedOpticalBody()
        {
            var fusion = new RgbBodyFusion();
            var weak = Body(false, 15);
            weak.Joint(JointType.BaseSpine).status = 0;
            Assert.That(fusion.Select(Frame(6, weak), null, .18, out _), Is.SameAs(weak));
            var rgb = Frame(7, Body(true, 15));
            Assert.That(fusion.Select(Frame(7, weak), rgb, .21, out _).rgbRecovered, Is.True);
        }

        [Test]
        public void ExpiredRgbPacketDoesNotLetOneNativeBlinkReplaceItsTrack()
        {
            var fusion = new RgbBodyFusion();
            var optical = Frame(8, Body(true, 15f));
            fusion.Select(Frame(8), optical, .24, out _);
            var native = Body(false, 45f);
            Assert.That(fusion.Select(Frame(15, native), optical, .45, out _), Is.Null);
            var weak = Body(false, 45f);
            weak.Joint(JointType.BaseSpine).status = 0;
            Assert.That(fusion.Select(Frame(16, weak), null, .48, out _), Is.Null);
            for (int n = 17; n <= 18; n++)
                Assert.That(fusion.Select(Frame(n, native), null, .03 * n, out _), Is.Null);
            var confirmed = fusion.Select(Frame(19, native), null, .57, out _);
            Assert.That(confirmed.rgbRecovered, Is.False);
            Assert.That(fusion.SourceChanged, Is.True);
        }
    }
}
