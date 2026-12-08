using System.Reflection;
using NUnit.Framework;
using UnityEngine;

namespace DollFight.Tests
{
    public sealed class DuelCameraDirectorTests
    {
        [Test]
        public void KnockoutsSlowOncePerRoundAndRetainTheLongerFinalHold()
        {
            var root = new GameObject("round camera test");
            float originalScale = Time.timeScale;
            try
            {
                var demo = root.AddComponent<DollFightDemo>();
                demo.enabled = false;
                typeof(DollFightDemo).GetProperty(nameof(demo.MainCamera)).SetValue(demo, root.AddComponent<Camera>());
                typeof(DollFightDemo).GetProperty(nameof(demo.Ready)).SetValue(demo, true);
                var frame = new DuelFrame { round = 1, roundState = "finished", roundReason = "time", matchState = "active" };
                var timeline = new DuelTimeline { frames = new[] { frame } };
                const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
                typeof(DollFightDemo).GetField("timeline", flags).SetValue(demo, timeline);
                using var director = new DuelCameraDirector(demo, null);
                var update = typeof(DuelCameraDirector).GetMethod("UpdateKnockout", flags);
                void Step(float seconds) => update.Invoke(director, new object[] { seconds });

                Time.timeScale = .8f;
                Step(0);
                Assert.That(Time.timeScale, Is.EqualTo(.8f));
                frame.roundReason = "knockout";
                Step(0);
                Assert.That(Time.timeScale, Is.EqualTo(.28f));
                Step(.39f);
                Assert.That(Time.timeScale, Is.InRange(.29f, .79f));
                Step(.07f);
                Step(.1f);
                Assert.That(Time.timeScale, Is.EqualTo(.8f));

                frame.round = 2;
                frame.roundReason = "double_ko";
                frame.roundWinner = -1;
                Step(0);
                Assert.That(Time.timeScale, Is.EqualTo(.28f));
                frame.roundState = "ready"; // Double KO replays the same round number.
                Step(0);
                Assert.That(Time.timeScale, Is.EqualTo(.8f));
                frame.roundState = frame.matchState = "finished";
                frame.roundReason = "ko";
                Step(0);
                Step(.46f);
                Assert.That(Time.timeScale, Is.EqualTo(.28f));
                Step(.34f);
                Assert.That(Time.timeScale, Is.EqualTo(.8f));

                // Live retargeting reads Time.deltaTime; only the rendered skeleton should slow down.
                demo.RegisterLiveInput(0, null, true);
                var liveFrame = demo.CurrentFrame;
                liveFrame.roundState = "finished";
                liveFrame.roundReason = "knockout";
                liveFrame.round = 1;
                Step(0);
                Assert.That(Time.timeScale, Is.EqualTo(.8f));
            }
            finally
            {
                Time.timeScale = originalScale;
                Object.DestroyImmediate(root);
            }
        }
    }
}
