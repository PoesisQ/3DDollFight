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
                game.SetLiveSkillTestMode(false);
                var controller = game.GetComponent<LiveDuelController>();
                // Drive the production controller one frame at a time, independently of editor render speed.
                controller.enabled = false;
                CheckSweep(controller, .49f, .59f, .515f, .54f, DuelSkillContact.Hit);
                CheckSweep(controller, .49f, .59f, .55f, .47f, DuelSkillContact.Hit);
                CheckSweep(controller, .17f, .59f, .23f, -.80f, DuelSkillContact.Hit);
                CheckSweep(controller, 0, .90f, .65f, -.70f, DuelSkillContact.Hit);
                CheckSweep(controller, .10f, .10f, .20f, -1f, DuelSkillContact.None);
                CheckSweep(controller, .49f, .79f, .55f, .49f, DuelSkillContact.None);
                CheckSweep(controller, .49f, .59f, .55f, .47f, DuelSkillContact.Block);
                CheckSweep(controller, .25f, .80f, .35f, -.80f, DuelSkillContact.None, pause: true);
                CheckSweep(controller, .25f, .80f, .35f, .10f, DuelSkillContact.Hit, pause: true);
                CheckBuzzer(controller, .85f);
                CheckBuzzer(controller, .05f);
                if (Array.IndexOf(Environment.GetCommandLineArgs(), "-dollfightUltimateMatrix") >= 0)
                    await CheckSelectedStages(game);
                else
                {
                    CheckUltimatePresentation(controller, game, 0);
                    CheckUltimatePresentation(controller, game, 1);
                }
                Debug.Log("ASTRA_SKILL_TIMING_TEST_PASS contact windows, guard, buzzer, both ultimate meshes and camera handoffs");
                EditorApplication.Exit(0);
            }
            catch (Exception error) { Debug.LogException(error); EditorApplication.Exit(1); }
        }

        static async Task CheckSelectedStages(DollFightDemo game)
        {
            var pairs = new[] { ("tripo-b9e9ce29", "team"), ("team", "tripo-b9e9ce29"),
                ("nozomi", "mizore"), ("mizore", "nozomi") };
            foreach (var stage in StageCatalog.All)
                foreach (var (p1, p2) in pairs)
                {
                    var previous = game;
                    previous.StartMatch(p1, p2, stage.id);
                    for (int wait = 0; wait < 450; wait++)
                    {
                        game = UnityEngine.Object.FindFirstObjectByType<DollFightDemo>();
                        if (game && game != previous && game.Ready && game.EnvironmentReady && !game.IntroLocked) break;
                        await Task.Delay(100);
                    }
                    Check(game && game != previous && game.Ready && game.EnvironmentReady && game.LiveSingleCamera &&
                        game.SelectedStageId == stage.id && game.SelectedCharacter(0).id == p1 &&
                        game.SelectedCharacter(1).id == p2, "Could not start " + stage.id + " with " + p1 + " and " + p2);
                    var controller = game.GetComponent<LiveDuelController>();
                    controller.enabled = false;
                    game.SetLiveSkillTestMode(false);
                    CheckUltimatePresentation(controller, game, 0);
                    CheckUltimatePresentation(controller, game, 1);
                }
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
            // A right fist at x=0, pointing +X, intersects the head when its centre reaches x=.55.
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

        static void CheckUltimatePresentation(LiveDuelController controller, DollFightDemo game, int attacker)
        {
            var camera = game.MainCamera;
            var character = game.SelectedCharacter(attacker);
            var attackerModel=game.Actors[attacker].ModelRoot;
            var defenderModel=game.Actors[1-attacker].ModelRoot;
            controller.Restart();
            var combat = Field<LiveCombat>(controller, "combat");
            var style = character.ultimate.Style;
            bool frost = style == DuelUltimateStyle.Frost;
            bool quake=character.ultimate.Style==DuelUltimateStyle.Quake;
            var liveArena=Field<LiveArena>(controller,"arena");
            void PlacePair()
            {
                Check(liveArena.TeleportNearOpponent(attacker), "Could not set an off-centre start");
                liveArena.SetStep(attacker, new Vector2(.14f, 0), 1, false, .3f);
                liveArena.Place(.3f, false);
                for (int p = 0; p < 2; p++) Invoke(controller, "SetHorizontal", p);
            }
            PlacePair();
            int initialMask = camera.cullingMask;
            var clearFlags = camera.clearFlags;
            var background = camera.backgroundColor;
            var scenery = game.GetComponent<DuelArtDirection>().transform.Find("DollFight authored arena art/Arena architecture");
            Check(scenery != null && scenery.gameObject.activeInHierarchy, "Missing selected match scenery");
            string stageId = game.SelectedStageId;
            var hud = (DuelHud)typeof(DollFightDemo).GetField("hud", Private).GetValue(game);
            void CheckPresentation()
            {
                int opponent = 1 - attacker;
                int shotLayers = (1 << 26) | (1 << (8 + 2 * opponent)) | (1 << (12 + opponent));
                Check(game.SelectedStageId == stageId && scenery.gameObject.activeInHierarchy &&
                    (camera.cullingMask & ~shotLayers) == (initialMask & ~shotLayers) &&
                    (camera.cullingMask & (1 << scenery.gameObject.layer)) != 0 &&
                    (camera.cullingMask & game.ScanLayerMask) == game.ScanLayerMask &&
                    camera.clearFlags == clearFlags && camera.backgroundColor == background,
                    "Cinematic hid or replaced the selected arena at " + stageId);
                Check(hud.DisplaySide(game, 0) == 0 && hud.DisplaySide(game, 1) == 1, "HUD rails swapped");
            }
            Vector3 startA=liveArena.Horizontal(attacker),startB=liveArena.Horizontal(1-attacker);
            float entryScreenOrder=Mathf.Sign(camera.WorldToViewportPoint(startB).x-camera.WorldToViewportPoint(startA).x);
            int hp = combat.Fighters[1 - attacker].hp;
            SetStat(combat.Fighters[attacker], "power", LiveCombat.FullPower);
            Invoke(controller, "StartSkill", attacker, DuelSkill.Super);
            Check(combat.ResolveSkillContact(false, 0) == DuelSkillContact.Hit, "Ultimate fixture missed");
            var position = camera.transform.position;
            var rotation = camera.transform.rotation;
            float fov = camera.fieldOfView;
            Invoke(controller, "BeginPerformance", 0f);
            Check(controller.ActiveUltimate == character.ultimate.displayName,
                $"P{attacker + 1} selected {character.displayName} and activated {controller.ActiveUltimate}");
            Invoke(controller, "PresentSkill", .9f);
            Check(game.Actors[attacker].ModelRoot==attackerModel && game.Actors[1-attacker].ModelRoot==defenderModel &&
                attackerModel!=defenderModel && attackerModel.gameObject.activeInHierarchy && defenderModel.gameObject.activeInHierarchy,
                "Ultimate did not use both models from this match");
            for(int player=0;player<2;player++)
            {
                var selected=game.SelectedCharacter(player);
                if(selected.modelKind=="vrm")
                    Check(game.Actors[player].LoadedModelFile==System.IO.Path.GetFileName(selected.modelFile),
                        "Wrong VRM in ultimate for "+selected.displayName);
            }
            Check(Vector3.Distance(camera.transform.position, position) > .1f, "Ultimate never moved the camera");
            if (SystemInfo.graphicsDeviceType != UnityEngine.Rendering.GraphicsDeviceType.Null)
            {
                var stage = controller.transform.Find("Duel ultimate set");
                Check(stage != null && stage.gameObject.activeInHierarchy, "Ultimate set was not active");
                Check(stage.GetComponentInChildren<Light>().color == character.ultimate.PerformanceLightColor,
                    $"P{attacker + 1} ultimate light did not use {character.displayName}'s palette");
                Check(stage.Find("Architectural set") == null && stage.Find("Distant sky") == null &&
                    stage.GetComponentsInChildren<MeshFilter>().Length == 3, "Cinematic created a second world around the fighters");
                var score = stage.GetComponent<AudioSource>().clip;
                string take = style == DuelUltimateStyle.Stone ? "swing" : style.ToString().ToLowerInvariant();
                Check(score != null && score.name == "performance-" + take && score.channels == 2,
                    "Missing paired performance score");
                CheckPresentation();
                foreach (var filter in stage.GetComponentsInChildren<MeshFilter>())
                {
                    if(filter.sharedMesh.vertexCount==0) continue; // Idle impact batches contain no vertices.
                    using var data=MeshUtility.AcquireReadOnlyMeshData(filter.sharedMesh);
                    using var vertices=new Unity.Collections.NativeArray<Vector3>(data[0].vertexCount,Unity.Collections.Allocator.Temp);
                    data[0].GetVertices(vertices);
                    // The particle batch reserves the rest of its GPU buffer for later frames.
                    var active = data[0].GetSubMesh(0);
                    for (int i = active.firstVertex; i < active.firstVertex + active.vertexCount; i++)
                    {
                        var v = vertices[i];
                        if (!float.IsFinite(v.x) || !float.IsFinite(v.y) || !float.IsFinite(v.z))
                            throw new InvalidOperationException($"P{attacker + 1} ultimate mesh '{filter.name}' has a non-finite vertex at {i}");
                    }
                }
            }

            var performance = Field<object>(controller, "skillAnimation");
            float hitAt = (float)performance.GetType().GetProperty("ImpactAt").GetValue(performance);
            Invoke(controller, "PresentSkill", hitAt - .92f);
            Check(combat.Fighters[1 - attacker].hp == hp, "Ultimate damage preceded the score cue");
            Invoke(controller, "PresentSkill", .04f);
            Invoke(controller, "PresentSkill", .12f);
            Check(combat.Fighters[1 - attacker].hp == hp - LiveCombat.SuperDamage, "Incorrect ultimate damage");

            // Check the saved camera at release before normal live camera tracking runs.
            Invoke(controller, "ReleaseSkill", new object[] { null });
            Check(!controller.Cinematic && Vector3.Distance(camera.transform.position, position) < .001f &&
                Quaternion.Angle(camera.transform.rotation, rotation) < .05f && Mathf.Abs(camera.fieldOfView - fov) < .001f,
                $"P{attacker + 1} ultimate did not restore the camera pose and lens at handoff");
            Check(camera.cullingMask == initialMask, "Interrupted ultimate did not restore the stage camera");
            controller.Restart();
            PlacePair();
            combat=Field<LiveCombat>(controller,"combat");
            SetStat(combat.Fighters[attacker],"power",LiveCombat.FullPower);
            Invoke(controller,"StartSkill",attacker,DuelSkill.Super);
            // Drive the normal contact path with a swept fist after the visible entry lunge.
            performance.GetType().GetMethod("PoseLunge").Invoke(performance,
                new object[] { game.Actors[1-attacker], .36f });
            var poses = Field<LiveCombatFrame[]>(controller, "poses");
            foreach (var pose in poses)
            {
                Array.Clear(pose.visible, 0, pose.visible.Length);
                pose.guardMask = pose.parryMask = 0;
            }
            poses[attacker].visible[9] = poses[attacker].visible[10] = poses[1-attacker].visible[4] = true;
            poses[attacker].bones[9] = new Vector3(-.25f, 1.56f, 0);
            poses[attacker].bones[10] = new Vector3(0, 1.56f, 0);
            PlaceTarget(poses[1-attacker], .59f);
            Invoke(controller,"RememberSkillPose",.35f);
            PlaceTarget(poses[1-attacker], .47f);
            Vector3 contactA=game.Actors[attacker].Bones[0].position, contactB=game.Actors[1-attacker].Bones[0].position;
            Invoke(controller,"ResolveSkillLunge",.40f);
            Check(controller.Cinematic, "Recovery fixture missed");
            Invoke(controller,"PresentSkill",0f);
            float FlatDistance(Vector3 a, Vector3 b) => Vector3.ProjectOnPlane(a-b,Vector3.up).magnitude;
            Check(FlatDistance(game.Actors[attacker].Bones[0].position,contactA)<.002f &&
                FlatDistance(game.Actors[1-attacker].Bones[0].position,contactB)<.002f, "Fighters jumped on the opening frame");
            float ScreenGap() => camera.WorldToViewportPoint(game.Actors[1-attacker].Bones[0].position).x -
                camera.WorldToViewportPoint(game.Actors[attacker].Bones[0].position).x;
            Check(entryScreenOrder*ScreenGap()>0, "Opening shot reversed the two fighters");
            float duration=(float)performance.GetType().GetProperty("Duration").GetValue(performance);
            bool gale=style==DuelUltimateStyle.Gale;
            float checkOrderFrom=frost?(296-23)/30f:gale?(220-28)/30f:hitAt;
            float attackerLanded=quake?9.74f:checkOrderFrom;
            float defenderRecovered=quake?11.39f:frost?checkOrderFrom:gale?(268-28)/30f:9.60f;
            float clock=0;
            int recoveryFrames=0;
            while(controller.Cinematic && clock<duration+.05f)
            {
                const float dt=1/60f;
                Invoke(controller,"PresentSkill",dt);
                clock+=dt;
                CheckPresentation();
                if(clock<checkOrderFrom)continue;
                var a=game.Actors[attacker].Bones[0].position;
                var b=game.Actors[1-attacker].Bones[0].position;
                float gap=Vector3.Dot(b-a,(startB-startA).normalized);
                Check(gap>=LiveArena.MinimumGap-.005f,$"{style} landing crossed at {clock:F3}s, gap={gap:F3}");
                if(clock>=attackerLanded)
                    Check(FlatDistance(a,startA)<.015f,$"{style} attacker missed mark at {clock:F3}s by {FlatDistance(a,startA):F3}m");
                if(clock>=defenderRecovered)
                    Check(FlatDistance(b,startB)<.015f,$"{style} defender missed mark at {clock:F3}s by {FlatDistance(b,startB):F3}m");
                Check(entryScreenOrder*ScreenGap()>.012f,$"{style} exit camera reversed at {clock:F3}s");
                recoveryFrames++;
            }
            Check(!controller.Cinematic && recoveryFrames>=60,"Ultimate did not return both actors to live control");
            liveArena.Place(.3f, false);
            Check(FlatDistance(liveArena.Horizontal(attacker),startA)<.002f && FlatDistance(liveArena.Horizontal(1-attacker),startB)<.002f,
                "A delayed lunge or knockback moved the fighters after handoff");
            Check(camera.cullingMask == initialMask, "Finished ultimate did not restore the stage camera");
            Debug.Log($"ULTIMATE_HANDOFF {stageId} {style} P{attacker+1} attackerSide={(entryScreenOrder>0?"left":"right")} checked={recoveryFrames}");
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
