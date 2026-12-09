using System.Reflection;
using NUnit.Framework;
using UnityEngine;

namespace DollFight.Tests
{
    public sealed class DuelAnnouncerTests
    {
        const BindingFlags Private = BindingFlags.NonPublic | BindingFlags.Instance;
        GameObject root;
        DuelFeedback feedback;
        DuelSoundscape soundscape;
        DuelFrame frame;
        AudioSource announcer;

        [SetUp]
        public void SetUp()
        {
            root = new GameObject("arcade announcer");
            var demo = root.AddComponent<DollFightDemo>();
            demo.enabled = false;
            feedback = root.AddComponent<DuelFeedback>();
            feedback.intensity = 0;
            feedback.hapticsEnabled = false;
            frame = new DuelFrame { round = 1, roundState = "active", roundRemaining = 15,
                matchState = "active", health = new[] { 86f, 15f }, roundWinner = -1 };
            typeof(DollFightDemo).GetField("timeline", Private).SetValue(demo, new DuelTimeline { frames = new[] { frame } });
            typeof(DollFightDemo).GetProperty(nameof(demo.Feedback)).SetValue(demo, feedback);
            typeof(DollFightDemo).GetProperty(nameof(demo.Ready)).SetValue(demo, true);
            typeof(DollFightDemo).GetProperty(nameof(demo.EnvironmentReady)).SetValue(demo, true);
            soundscape = root.AddComponent<DuelSoundscape>();
            soundscape.Initialize(demo);
            announcer = (AudioSource)typeof(DuelSoundscape).GetField("announcer", Private).GetValue(soundscape);
        }

        [TearDown]
        public void TearDown() => Object.DestroyImmediate(root);

        void Tick() => typeof(DuelSoundscape).GetMethod("Update", Private).Invoke(soundscape, null);

        void EndClip()
        {
            // Simulate DSP completion in batch mode and expose any subsequent Play as a fresh clip.
            announcer.Stop();
            announcer.clip = null;
            typeof(DuelSoundscape).GetField("announcerUntil", Private).SetValue(soundscape, 0d);
        }

        void Impact(string outcome, bool counter = false)
        {
            feedback.TickLive(true);
            feedback.EmitLive(new DuelContact { id = outcome, outcome = outcome, attacker = 0, defender = 1, counter = counter });
        }

        [TestCase("hit", true, "counter")]
        [TestCase("guard_break", true, "guard-crush")]
        [TestCase("parry", false, "perfect")]
        [TestCase("perfect_dodge", false, "perfect")]
        public void ConsumedContactSelectsItsSpokenCue(string outcome, bool counter, string expected)
        {
            Impact(outcome, counter);
            Tick();
            Assert.That(announcer.clip?.name, Is.EqualTo("announcer-" + expected));
        }

        [TestCase(1, "round-1", "round-fight")]
        [TestCase(2, "round-2", "round-fight")]
        [TestCase(3, "final-round", "final-fight")]
        public void LiveCountdownCallsTheRoundAndFight(int round, string announcement, string fight)
        {
            root.GetComponent<DollFightDemo>().RegisterLiveInput(0, null, true);
            var rounds = root.GetComponent<LiveDuelController>().Rounds;
            rounds.Restart(false);
            rounds.Frame.round = round;
            rounds.StartCountdown();
            Tick();
            Assert.That(announcer.clip?.name, Is.EqualTo("announcer-" + announcement));
            EndClip();
            feedback.ResetAt(0, null);
            Tick();
            Assert.That(announcer.clip, Is.Null, "Resuming the same countdown should not repeat the round call.");
            rounds.AdvanceCountdown(3f);
            Tick();
            Assert.That(announcer.clip?.name, Is.EqualTo("announcer-" + fight));
        }

        [Test]
        public void QuickConfirmationsFinishBothPlayerCallsInOrder()
        {
            var screen = root.AddComponent<DuelSelectionScreen>();
            typeof(DollFightDemo).GetProperty("SelectionScreen").SetValue(root.GetComponent<DollFightDemo>(), screen);
            typeof(DuelSelectionScreen).GetProperty("IsOpen").SetValue(screen, true);
            soundscape.AnnouncePlayerConfirmation(0);
            soundscape.AnnouncePlayerConfirmation(1);
            Assert.That(soundscape.PlayerCallsPending, Is.True);
            Assert.That(announcer.clip?.name, Is.EqualTo("announcer-player-one"));
            EndClip();
            Tick();
            Assert.That(announcer.clip?.name, Is.EqualTo("announcer-player-two"));
            EndClip();
            Tick();
            Assert.That(soundscape.PlayerCallsPending, Is.False);
        }

        [Test]
        public void RoundKnockoutOverridesFinishingCounterAndPerfectFollowsOnlyOnce()
        {
            Impact("hit", true);
            frame.roundState = "finished"; // The match is still active after this KO.
            frame.roundReason = "ko";
            frame.roundWinner = 0;
            frame.health = new[] { 100f, 0f };
            Tick();
            Assert.That(announcer.clip?.name, Is.EqualTo("announcer-ko"));
            Tick();
            Assert.That(announcer.clip?.name, Is.EqualTo("announcer-ko"));
            EndClip();
            Tick();
            Assert.That(announcer.clip?.name, Is.EqualTo("announcer-perfect"));
            EndClip();
            Tick();
            Assert.That(announcer.clip, Is.Null);

            frame.roundState = "active";
            frame.round++;
            Tick();
            Assert.That(announcer.clip, Is.Null, "The KO's counter did not survive into the next round.");
            frame.roundState = frame.matchState = "finished";
            frame.health[0] = 48;
            Tick();
            Assert.That(announcer.clip?.name, Is.EqualTo("announcer-ko"));
            EndClip();
            Tick();
            Assert.That(announcer.clip, Is.Null);
        }

        [Test]
        public void SeekAndMuteDiscardPendingAndAlreadyPassedCalls()
        {
            Impact("parry");
            feedback.ResetAt(0, null);
            Tick();
            Assert.That(announcer.clip, Is.Null);
            feedback.soundEnabled = false;
            Impact("guard_break");
            frame.roundState = "finished";
            frame.roundReason = "ko";
            frame.roundWinner = 0;
            Tick();
            feedback.soundEnabled = true;
            Tick();
            Assert.That(announcer.clip, Is.Null, "Unmuting should not replay the KO.");
            frame.round++;
            feedback.ResetAt(0, null); // Seek directly to another round's finished snapshot.
            Tick();
            Assert.That(announcer.clip, Is.Null);
        }
    }
}
