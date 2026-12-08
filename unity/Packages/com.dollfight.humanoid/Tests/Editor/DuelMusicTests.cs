using NUnit.Framework;
using UnityEngine;

namespace DollFight.Tests
{
    public sealed class DuelMusicTests
    {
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
    }
}
