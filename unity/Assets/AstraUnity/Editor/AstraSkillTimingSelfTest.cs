using System;
using System.Reflection;
using System.Threading.Tasks;
using DollFight;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace AstraUnity.Editor
{
    // -batchmode -executeMethod AstraUnity.Editor.AstraSkillTimingSelfTest.Run -dollfightExternalSensors
    [InitializeOnLoad]
    public static class AstraSkillTimingSelfTest
    {
        const string Pending = "AstraSkillTimingSelfTest.Pending";
        const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;

        static AstraSkillTimingSelfTest() { EditorApplication.playModeStateChanged += Changed; }

        public static void Run()
        {
            if (Array.IndexOf(Environment.GetCommandLineArgs(), "-dollfightExternalSensors") < 0)
                throw new ArgumentException("Pass -dollfightExternalSensors for this deterministic pose fixture.");
            EditorSceneManager.OpenScene(AstraLiveScene.ScenePath);
            SessionState.SetBool(Pending, true);
            EditorApplication.delayCall += EditorApplication.EnterPlaymode;
        }

        static async void Changed(PlayModeStateChange state)
        {
            if (state != PlayModeStateChange.EnteredPlayMode || !SessionState.GetBool(Pending, false)) return;
            SessionState.EraseBool(Pending);
            try
            {
                DollFightDemo game = null;
                for (int attempt = 0; attempt < 300; attempt++)
                {
                    game = UnityEngine.Object.FindFirstObjectByType<DollFightDemo>();
                    if (game != null && game.Ready && game.EnvironmentReady) break;
                    await Task.Delay(200);
                }
                Check(game != null && game.Ready && game.EnvironmentReady && game.LiveSingleCamera, "Missing practice rigs");
                if (game.SelectionOpen) game.SelectionScreen.Hide();
                var controller = game.GetComponent<LiveDuelController>();
                // Drive the production controller one frame at a time, independently of editor render speed.
                controller.enabled = false;
                CheckSweep(controller, .49f, .40f, .515f, .35f, DuelSkillContact.Hit);
                CheckSweep(controller, .49f, .40f, .55f, .28f, DuelSkillContact.Hit);
                CheckSweep(controller, .17f, .40f, .23f, -.80f, DuelSkillContact.Hit);
                CheckSweep(controller, 0, .90f, .65f, -.70f, DuelSkillContact.Hit);
                CheckSweep(controller, .10f, .10f, .20f, -1f, DuelSkillContact.None);
                CheckSweep(controller, .49f, .60f, .55f, .30f, DuelSkillContact.None);
                CheckSweep(controller, .49f, .40f, .55f, .28f, DuelSkillContact.Block);
                CheckSweep(controller, .25f, .80f, .35f, -.80f, DuelSkillContact.None, pause: true);
                CheckSweep(controller, .25f, .80f, .35f, .10f, DuelSkillContact.Hit, pause: true);
                CheckBuzzer(controller, .85f);
                CheckBuzzer(controller, .05f);
                Debug.Log("ASTRA_SKILL_TIMING_TEST_PASS window entry, tail, whole window, both exclusions, guard and buzzer");
                EditorApplication.Exit(0);
            }
            catch (Exception error) { Debug.LogException(error); EditorApplication.Exit(1); }
        }

        static void CheckSweep(LiveDuelController controller, float firstTime, float firstX, float lastTime,
            float lastX, DuelSkillContact expected, bool pause = false)
        {
            controller.Restart();
            var combat = Field<LiveCombat>(controller, "combat");
            var poses = Field<LiveCombatFrame[]>(controller, "poses");
            foreach (var pose in poses)
            {
                Array.Clear(pose.visible, 0, pose.visible.Length);
                pose.guardMask = pose.parryMask = 0;
            }
            // A right fist at x=0, pointing +X, intersects the head when its centre reaches x=.36.
            poses[0].visible[9] = poses[0].visible[10] = poses[1].visible[4] = true;
            poses[0].bones[9] = new Vector3(-.25f, 1.56f, 0);
            poses[0].bones[10] = new Vector3(0, 1.56f, 0);
            bool guarded = expected == DuelSkillContact.Block;
            if (guarded) { poses[1].visible[7] = true; poses[1].guardMask = 1; }
            PlaceTarget(poses[1], firstX);
            SetStat(combat.Fighters[0], "power", LiveCombat.FullPower);
            Invoke(controller, "StartSkill", 0, DuelSkill.Super);
            Check(combat.ActiveSkill == DuelSkill.Super, "Window fixture did not start the skill");
            Invoke(controller, "ResolveSkillLunge", firstTime);
            if (pause) { controller.SetPaused(true); controller.SetPaused(false); }
            PlaceTarget(poses[1], lastX);
            Invoke(controller, "ResolveSkillLunge", lastTime);
            bool blocked = combat.Fighters[0].power == LiveCombat.FullPower && combat.Fighters[0].ultimateReadyAt > 0;
            var actual = controller.Cinematic ? DuelSkillContact.Hit : blocked ? DuelSkillContact.Block : DuelSkillContact.None;
            Check(actual == expected, $"Sweep {firstTime:F3}–{lastTime:F3} expected {expected}, got {actual}");
        }

        static void PlaceTarget(LiveCombatFrame pose, float x)
        {
            pose.bones[4] = new Vector3(x, 1.50f, 0);
            pose.bones[7] = new Vector3(x - .05f, 1.56f, 0);
        }

        static void CheckBuzzer(LiveDuelController controller, float finalStep)
        {
            controller.Restart();
            var combat = Field<LiveCombat>(controller, "combat");
            var rounds = controller.Rounds;
            var frame = rounds.Frame;
            rounds.StartCountdown();
            rounds.AdvanceCountdown(3f);
            SetStat(combat.Fighters[0], "maxHp", 100);
            SetStat(combat.Fighters[1], "maxHp", 100);
            SetStat(combat.Fighters[0], "hp", 40);
            SetStat(combat.Fighters[1], "hp", 50);
            SetStat(combat.Fighters[0], "power", LiveCombat.ComboCost);
            Invoke(controller, "CopyVitals", rounds.Elapsed);
            rounds.AdvanceFight(rounds.Regulation - .25f, false, false, false, false);
            Invoke(controller, "StartSkill", 0, DuelSkill.Combo);
            float atBuzzer = rounds.Elapsed + frame.roundRemaining;
            Check(combat.ResolveSkillContact(false, atBuzzer) == DuelSkillContact.Hit, "Unconfirmed combo");
            Invoke(controller, "BeginPerformance", atBuzzer);
            rounds.AdvanceFight(frame.roundRemaining, false, false, false, false, controller.Cinematic);
            Invoke(controller, "PresentSkill", 1.4f);
            Check(rounds.Fighting && frame.roundRemaining == 0 && frame.health[0] == 40 && frame.health[1] == 50,
                "The buzzer must await the finisher");
            for (int i = 0; controller.Cinematic && i < 20; i++)
                Invoke(controller, "PresentSkill", finalStep);
            Check(!controller.Cinematic && combat.Fighters[1].hp == 32 && frame.health[1] == 32 &&
                frame.roundWinner == 0 && frame.roundReason == "time", $"Wrong buzzer result at dt={finalStep}");
        }

        static void SetStat(LiveFighterState state, string name, int value) =>
            typeof(LiveFighterState).GetProperty(name).GetSetMethod(true).Invoke(state, new object[] { value });
        static T Field<T>(LiveDuelController controller, string name) =>
            (T)typeof(LiveDuelController).GetField(name, Private).GetValue(controller);
        static void Invoke(LiveDuelController controller, string name, params object[] args) =>
            typeof(LiveDuelController).GetMethod(name, Private).Invoke(controller, args);
        static void Check(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException(message);
        }
    }
}
