using System;
using System.Reflection;
using System.Threading.Tasks;
using DollFight;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace AstraUnity.Editor
{
    // -batchmode -executeMethod AstraUnity.Editor.AstraPracticeTargetSelfTest.Run
    // -dollfightSingleCamera -dollfightExternalSensors -dollfightSkipSelection
    [InitializeOnLoad]
    public static class AstraPracticeTargetSelfTest
    {
        const string Pending = "AstraPracticeTargetSelfTest.Pending";
        const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;

        static AstraPracticeTargetSelfTest() { EditorApplication.playModeStateChanged += Entered; }

        public static void Run()
        {
            EditorSceneManager.OpenScene(AstraLiveScene.ScenePath);
            SessionState.SetBool(Pending, true);
            EditorApplication.delayCall += EditorApplication.EnterPlaymode;
        }

        static async void Entered(PlayModeStateChange state)
        {
            if (state != PlayModeStateChange.EnteredPlayMode || !SessionState.GetBool(Pending, false)) return;
            SessionState.EraseBool(Pending);
            try
            {
                DollFightDemo game = null;
                for (int i = 0; i < 300; i++)
                {
                    game = UnityEngine.Object.FindFirstObjectByType<DollFightDemo>();
                    if (game != null && game.Ready && game.EnvironmentReady) break;
                    await Task.Delay(200);
                }
                Check(game != null && game.Ready && game.EnvironmentReady && game.LiveSingleCamera,
                    "Single-camera practice did not load.");
                if (game.SelectionOpen) game.SelectionScreen.Hide();
                Verify(game);
                Debug.Log("ASTRA_PRACTICE_TARGET_TEST_PASS");
                EditorApplication.Exit(0);
            }
            catch (Exception error)
            {
                Debug.LogException(error);
                EditorApplication.Exit(1);
            }
        }

        static void Verify(DollFightDemo game)
        {
            var controller = game.GetComponent<LiveDuelController>();
            var combat = (LiveCombat)typeof(LiveDuelController).GetField("combat", Private).GetValue(controller);
            var arena = (LiveArena)typeof(LiveDuelController).GetField("arena", Private).GetValue(controller);
            var bones = game.Actors[1].Bones;
            Vector3 initial = bones[0].position;
            var rotations = Array.ConvertAll(bones, bone => bone.localRotation);
            controller.Rounds.StartCountdown();
            controller.Rounds.AdvanceCountdown(3);

            // Give the target an actual non-opening arena position before the first skill.
            arena.PushBack(1, .28f);
            arena.Place(.5f, false);
            Invoke(controller, "SetHorizontal", 1);
            Check(Mathf.Abs(bones[0].position.x - initial.x) > .1f, "Target was not displaced.");
            foreach (var move in new[] { DuelSkill.Combo, DuelSkill.Combo, DuelSkill.Super })
            {
                // Supply a confirmed input; use the real character rigs, performance and release.
                BeginHit(controller, combat, move);
                int hp = combat.Fighters[1].hp;
                for (int i = 0; i < 360 && controller.Cinematic; i++)
                    Invoke(controller, "PresentSkill", 1f / 60f);
                Check(!controller.Cinematic && hp - combat.Fighters[1].hp ==
                    (move == DuelSkill.Super ? LiveCombat.SuperDamage : LiveCombat.ComboDamage), "Skill did not finish.");
                Vector3 expected = arena.Horizontal(1);
                expected.y = initial.y;
                CheckPose(bones, expected, rotations);
                arena.Place(.5f, false);
                Invoke(controller, "SetHorizontal", 1);
                Check(Mathf.Abs(bones[0].position.x - expected.x) > .1f, "Release discarded the skill knockback.");
                controller.Rounds.AdvanceFight(6f, false, false, false, false);
            }

            BeginHit(controller, combat, DuelSkill.Combo);
            Invoke(controller, "PresentSkill", 1.6f);
            controller.Restart();
            CheckPose(bones, initial, rotations);
        }

        static void BeginHit(LiveDuelController controller, LiveCombat combat, DuelSkill move)
        {
            typeof(LiveFighterState).GetProperty("power").GetSetMethod(true).Invoke(combat.Fighters[0],
                new object[] { LiveCombat.FullPower });
            Invoke(controller, "StartSkill", 0, move);
            Check(combat.ResolveSkillContact(false, controller.Rounds.Elapsed) == DuelSkillContact.Hit,
                "Skill setup did not confirm the opening hit.");
            Invoke(controller, "BeginPerformance", controller.Rounds.Elapsed);
        }

        static void CheckPose(Transform[] bones, Vector3 expected, Quaternion[] rotations)
        {
            Check(Vector3.Distance(bones[0].position, expected) < .001f,
                $"Expected practice target hips at {expected:F4}, got {bones[0].position:F4}.");
            for (int i = 0; i < bones.Length; i++)
                Check(Quaternion.Angle(bones[i].localRotation, rotations[i]) < .1f,
                    $"Practice target bone {i} did not recover its standing rotation.");
        }

        static void Invoke(LiveDuelController controller, string method, params object[] parameters) =>
            typeof(LiveDuelController).GetMethod(method, Private).Invoke(controller, parameters);

        static void Check(bool valid, string message)
        {
            if (!valid) throw new InvalidOperationException(message);
        }
    }
}
