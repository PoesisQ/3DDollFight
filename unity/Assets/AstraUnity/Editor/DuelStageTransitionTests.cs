using System.Collections;
using DollFight;
using DollFight.Environments;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace AstraUnity.Editor
{
    public sealed class DuelStageTransitionTests
    {
        [UnityTest]
        public IEnumerator MissingScanReleasesIntroAndAllowsAnotherMatch()
        {
            yield return new EnterPlayMode();
            SceneManager.LoadScene("DollFight");
            yield return WaitForReplacement(null);
            var first = Object.FindFirstObjectByType<DollFightDemo>();

            // Exercise the normal transition without depending on optional local scan files.
            void AddMissingScan(Scene scene, LoadSceneMode mode)
            {
                var demo = Object.FindFirstObjectByType<DollFightDemo>();
                demo.createDefaultEnvironment = false;
                demo.gameObject.AddComponent<CloudEnvironment>().duel = demo;
            }

            LogAssert.Expect(LogType.Error, "CLOUD_LOAD_FAILED Cloud scan renderer is missing");
            SceneManager.sceneLoaded += AddMissingScan;
            try
            {
                DuelSceneTransition.Begin(first, "DollFight", "cloud", "P1", "P2");
                yield return WaitForReplacement(first);
            }
            finally { SceneManager.sceneLoaded -= AddMissingScan; }

            var failed = Object.FindFirstObjectByType<DollFightDemo>();
            float deadline = Time.realtimeSinceStartup + 5f;
            while (DuelSceneTransition.IsActive && Time.realtimeSinceStartup < deadline) yield return null;
            Assert.That(DuelSceneTransition.IsActive || failed.IntroLocked, Is.False,
                "The VS screen still covers the failed arena");
            Assert.That(failed.EnvironmentReady || failed.playing, Is.False);

            failed.OpenStageSelection();
            failed.SelectionScreen.SelectStage("underground");
            failed.SelectionScreen.ConfirmSelection();
            yield return WaitForReplacement(failed);
            var recovered = Object.FindFirstObjectByType<DollFightDemo>();
            Assert.That(recovered.SelectedStageId, Is.EqualTo("underground"));
            Assert.That(recovered.EnvironmentReady && !recovered.SelectionOpen && !recovered.IntroLocked, Is.True);
        }

        static IEnumerator WaitForReplacement(DollFightDemo previous)
        {
            float deadline = Time.realtimeSinceStartup + 45f;
            while (Time.realtimeSinceStartup < deadline)
            {
                var demo = Object.FindFirstObjectByType<DollFightDemo>();
                if (demo != null && demo != previous && demo.Ready && demo.SelectionScreen != null) yield break;
                yield return null;
            }
            Assert.Fail("Replacement fighters and selection did not initialize");
        }

        [UnityTearDown]
        public IEnumerator LeavePlayMode()
        {
            if (Application.isPlaying) yield return new ExitPlayMode();
        }
    }
}
