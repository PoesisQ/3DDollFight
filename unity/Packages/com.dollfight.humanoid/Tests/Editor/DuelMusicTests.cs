using System.Reflection;
using NUnit.Framework;
using UnityEngine;

namespace DollFight.Tests
{
    public sealed class DuelMusicTests
    {
        [TestCase(-1, true, "bgm-title")]
        [TestCase(0, true, "bgm-character-select")]
        [TestCase(1, true, "bgm-stage-select")]
        [TestCase(1, false, "bgm-battle")]
        public void MusicFollowsTheCurrentScreen(int page, bool selectionOpen, string expected)
        {
            const BindingFlags instance = BindingFlags.Instance | BindingFlags.NonPublic;
            var root = new GameObject("music routing");
            try
            {
                var demo = root.AddComponent<DollFightDemo>();
                demo.enabled = false;
                var screen = root.AddComponent<DuelSelectionScreen>();
                typeof(DollFightDemo).GetProperty(nameof(demo.SelectionScreen)).SetValue(demo, screen);
                typeof(DollFightDemo).GetProperty(nameof(demo.EnvironmentReady)).SetValue(demo, true);
                typeof(DuelSelectionScreen).GetProperty(nameof(screen.IsOpen)).SetValue(screen, selectionOpen);
                typeof(DuelSelectionScreen).GetField("page", instance).SetValue(screen, page);
                var soundscape = root.AddComponent<DuelSoundscape>();
                soundscape.Initialize(demo);
                var frame = new DuelFrame { roundState = "fighting" };
                typeof(DuelSoundscape).GetMethod("UpdateMusic", instance).Invoke(soundscape, new object[] { frame, .3f });
                var loops = (AudioSource[])typeof(DuelSoundscape).GetField("music", instance).GetValue(soundscape);
                foreach (var loop in loops)
                {
                    Assert.That(loop.clip, Is.Not.Null);
                    Assert.That(loop.loop, Is.True);
                    Assert.That(loop.clip.channels, Is.EqualTo(2));
                    if (loop.clip.name == expected) Assert.That(loop.volume, Is.GreaterThan(0));
                    else Assert.That(loop.volume, Is.Zero);
                }
                Assert.That(System.Array.Exists(loops, loop => loop.clip.name == expected), Is.True);
            }
            finally { Object.DestroyImmediate(root); }
        }

        [TestCase("ready")]
        [TestCase("fight")]
        [TestCase("counter")]
        [TestCase("guard-crush")]
        [TestCase("perfect")]
        [TestCase("ko")]
        public void SpokenCueIsAvailableInThePlayerResources(string cue)
        {
            var clip = Resources.Load<AudioClip>("DollFight/Audio/announcer-" + cue);
            Assert.That(clip, Is.Not.Null, cue);
            Assert.That(clip.channels, Is.EqualTo(1));
            Assert.That(clip.length, Is.InRange(.2f, 1.5f));
        }

        [TestCase("underground")]
        [TestCase("saint-maurice")]
        [TestCase("cloud")]
        public void ImportedStageMusicKeepsBothLayersOnTheSameLoop(string stage)
        {
            string path = "DollFight/Audio/bgm-" + stage;
            var bed = Resources.Load<AudioClip>(path);
            var combat = Resources.Load<AudioClip>(path + "-combat");
            Assert.That(bed, Is.Not.Null, path);
            Assert.That(combat, Is.Not.Null, path + "-combat");

            // AudioClip.samples counts frames per channel, so mono and stereo can be compared directly.
            Assert.That(bed.frequency, Is.EqualTo(22050), bed.name);
            Assert.That(bed.samples, Is.EqualTo(16 * bed.frequency), bed.name);
            Assert.That(combat.frequency, Is.EqualTo(bed.frequency), combat.name);
            Assert.That(combat.samples, Is.EqualTo(bed.samples), combat.name);
            Assert.That(combat.channels, Is.EqualTo(2), combat.name);
        }

        [TestCase("sfx-hit-light-01")]
        [TestCase("sfx-hit-light-04")]
        [TestCase("sfx-hit-heavy-01")]
        [TestCase("sfx-hit-heavy-04")]
        [TestCase("sfx-crit-flash-01")]
        [TestCase("sfx-wall-splat-01")]
        [TestCase("sfx-block-01")]
        [TestCase("sfx-parry-01")]
        [TestCase("sfx-clash-01")]
        [TestCase("sfx-guard-break-01")]
        [TestCase("sfx-glancing-01")]
        [TestCase("sfx-dodge-01")]
        [TestCase("whoosh-light")]
        [TestCase("whoosh-light-04")]
        [TestCase("whoosh-heavy")]
        [TestCase("whoosh-heavy-03")]
        [TestCase("ui-move")]
        [TestCase("ui-confirm")]
        [TestCase("power-full")]
        [TestCase("ready")]
        [TestCase("fight")]
        [TestCase("ko-sub")]
        public void ArcadeCombatAndUiCuesAreMasteredAt48kStereo(string cue)
        {
            var clip = Resources.Load<AudioClip>("DollFight/Audio/" + cue);
            Assert.That(clip, Is.Not.Null, cue);
            Assert.That(clip.frequency, Is.EqualTo(48000), cue);
            Assert.That(clip.channels, Is.EqualTo(2), cue);
            Assert.That(clip.length, Is.GreaterThan(0.05f), cue);
        }
    }
}
