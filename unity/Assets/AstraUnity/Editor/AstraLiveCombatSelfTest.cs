using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading.Tasks;
using DollFight;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;
using Stopwatch = System.Diagnostics.Stopwatch;

namespace AstraUnity.Editor
{
    // -batchmode -executeMethod AstraUnity.Editor.AstraLiveCombatSelfTest.Run
    // -dollfightExternalSensors -dollfightSkipSelection (the test exits the editor itself).
    // -dollfightTestPalms exercises the v4 orb and shield. -dollfightTestP2 swaps stations.
    [InitializeOnLoad]
    public static class AstraLiveCombatSelfTest
    {
        const string DeadlineKey = "AstraLiveCombatSelfTest.Deadline";
        static MatchCheck running;

        static AstraLiveCombatSelfTest()
        {
            EditorApplication.playModeStateChanged += PlayModeChanged;
            if (SessionState.GetString(DeadlineKey, "") != "") EditorApplication.update += Watchdog;
        }

        public static void Run()
        {
            if (Array.IndexOf(Environment.GetCommandLineArgs(), "-dollfightExternalSensors") < 0)
                throw new InvalidOperationException("Pass -dollfightExternalSensors so the UDP fixture owns both streams.");
            SessionState.SetString(DeadlineKey, DateTime.UtcNow.AddSeconds(150).Ticks.ToString());
            EditorApplication.update -= Watchdog;
            EditorApplication.update += Watchdog;
            EditorSceneManager.OpenScene(AstraDualGameScene.ScenePath);
            EditorApplication.delayCall += EditorApplication.EnterPlaymode;
        }

        static void Watchdog()
        {
            if (long.TryParse(SessionState.GetString(DeadlineKey, ""), out long deadline) && DateTime.UtcNow.Ticks >= deadline)
                Finish(new TimeoutException("150 s overall limit, including Play mode entry and scene loads."));
        }

        static async void PlayModeChanged(PlayModeStateChange state)
        {
            if (state != PlayModeStateChange.EnteredPlayMode || running != null || SessionState.GetString(DeadlineKey, "") == "") return;
            try
            {
                int attacker = Array.IndexOf(Environment.GetCommandLineArgs(), "-dollfightTestP2") >= 0 ? 1 : 0;
                running = new MatchCheck(attacker);
                await running.Execute();
                Finish(null);
            }
            catch (Exception error) { Finish(error); }
        }

        static void Finish(Exception error)
        {
            if (SessionState.GetString(DeadlineKey, "") == "") return;
            SessionState.EraseString(DeadlineKey);
            EditorApplication.update -= Watchdog;
            string diagnostics = running?.Diagnostics() ?? "Waiting to enter Play mode";
            running?.Dispose();
            running = null;
            if (error == null) Debug.Log("ASTRA_LIVE_COMBAT_TEST_PASS " + diagnostics);
            else Debug.LogError("ASTRA_LIVE_COMBAT_TEST_FAIL " + error + "\n" + diagnostics);
            EditorApplication.Exit(error == null ? 0 : 1);
        }

        // Astra SDK joint order and millimetres, from native/main.cpp::simulate.
        static readonly Vector3[] TPose = {
            new Vector3(0,750,2000), new Vector3(0,500,2000), new Vector3(-230,500,2000),
            new Vector3(-520,500,2000), new Vector3(-870,500,2000), new Vector3(230,500,2000),
            new Vector3(520,500,2000), new Vector3(870,500,2000), new Vector3(0,250,2000),
            new Vector3(0,0,2000), new Vector3(-130,-30,2000), new Vector3(-130,-460,2000),
            new Vector3(-130,-890,2000), new Vector3(130,-30,2000), new Vector3(130,-460,2000),
            new Vector3(130,-890,2000), new Vector3(-790,500,2000), new Vector3(790,500,2000),
            new Vector3(0,600,2000)
        };
        static readonly float[] Identity = { 1,0,0, 0,1,0, 0,0,1 };

        sealed class MatchCheck : IDisposable
        {
            const string Character = "tripo-b9e9ce29";
            readonly Stopwatch clock = Stopwatch.StartNew();
            readonly UdpClient udp = new UdpClient(AddressFamily.InterNetwork);
            readonly SkeletonFrame[] bodies = { MakeBody(0), MakeBody(1) };
            readonly HandEntry openHand = MakeHand(false), closedHand = MakeHand(true);
            readonly HandFrame handFrame = new HandFrame { version = 4, session = "live-check-hand" };
            readonly HandEntry[] cup = { MakeHand(false, "Left"), MakeHand(false) };
            readonly HandFrame shieldFrame = new HandFrame { version = 4, session = "live-shield", hands = new[] { MakeHand(false) } };
            readonly HandEntry[] oneHand = new HandEntry[1];
            readonly AstraLivePlayer[] rigs = new AstraLivePlayer[2];
            readonly float[] stepMm = new float[2];
            readonly HashSet<string> moves = new HashSet<string>(), hits = new HashSet<string>();
            readonly IPEndPoint[] bodyPorts = { Local(7001), Local(7002) };
            readonly IPEndPoint handPort;
            readonly IPEndPoint shieldPort;
            bool testPalms;
            float cupWidth = 60;
            readonly int attacker, defender;
            DollFightDemo game;
            string phase = "loading", lastImpact = "none", undergroundSummary;
            bool feeding, tPose = true, fist, hideLegs, attacking, armsW, occludeAttackerArm;
            float armRise;
            float extension, openingGap, hitHp = float.NaN, closestTorso = float.PositiveInfinity;
            long sequence;
            double nextPacket;

            public MatchCheck(int attacker)
            {
                this.attacker = attacker;
                defender = 1 - attacker;
                handPort = Local(7011 + attacker * 10);
                shieldPort = Local(7011 + defender * 10);
            }

            static IPEndPoint Local(int port) => new IPEndPoint(IPAddress.Loopback, port);
            public void Dispose() { feeding = false; udp.Dispose(); }
            static void Check(bool value, string issue) { if (!value) throw new InvalidOperationException(issue); }

            public async Task Execute()
            {
                Application.runInBackground = true;
                await Pump("loading DualCameraGame", 50, _ => FindGame("DualCameraGame"));
                var found = Object.FindObjectsByType<AstraLivePlayer>(FindObjectsSortMode.None);
                Check(found.Length == 2 && game.LiveMode && !game.LiveSingleCamera, "Expected the authored two-player input rig.");
                foreach (var rig in found) rigs[rig.playerIndex] = rig;
                for (int i = 0; i < 2; i++)
                    Check(rigs[i] != null && rigs[i].receiver.port == 7001 + i && rigs[i].handReceiver != null &&
                        rigs[i].handReceiver.port == 7011 + i * 10 && !rigs[i].autoStartPipeline &&
                        rigs[i].receiver.HasManifoldPosePredictor,
                        "Wrong receiver, manifold predictor, or external pipeline configuration for P" + (i + 1));
                var oldDemo = game;
                int p0Receiver = rigs[0].receiver.GetInstanceID(), p1Receiver = rigs[1].receiver.GetInstanceID();
                game.StartMatch(Character, Character, "underground");
                await Pump("loading selected underground match", 50, _ => FindGame("DollFight") && game != oldDemo);
                game.SetLiveSkillTestMode(false);
                Check(game.LiveMode && !game.LiveSingleCamera && !game.SelectionOpen && game.SelectedStageId == "underground" &&
                    game.SelectedCharacter(0).id == Character && game.SelectedCharacter(1).id == Character,
                    "Stage selection did not start the requested live match.");
                Check(rigs[0] != null && rigs[1] != null && rigs[0].receiver.GetInstanceID() == p0Receiver &&
                    rigs[1].receiver.GetInstanceID() == p1Receiver &&
                    Object.FindObjectsByType<AstraLivePlayer>(FindObjectsSortMode.None).Length == 2,
                    "Selection replaced or duplicated a camera receiver.");
                feeding = true;
                await Pump("automatic dual T-pose calibration", 12, _ => rigs[0].Tracked && rigs[1].Tracked &&
                    rigs[0].receiver.LatestFrame.session == bodies[0].session && rigs[1].receiver.LatestFrame.session == bodies[1].session);
                tPose = false;
                await Pump("opening countdown", 8, _ => game.CurrentFrame.roundState == "fighting");
                Check(rigs[0].receiver.ManifoldForecastActive && rigs[1].receiver.ManifoldForecastActive,
                    "Expected DCT-Manifold-siMLPe forecasting to activate on both receivers after live UDP warm-up.");
                var frame = game.CurrentFrame;
                openingGap = frame.distance;
                Check(Mathf.Abs(openingGap - LiveArena.OpeningGap) < .03f && !frame.upperBody &&
                    frame.health[defender] == frame.maxHealth[defender] && frame.roundRemaining > 54f,
                    "Unexpected initial distance, tracking mode, health or round timer.");
                float initialHp = frame.health[defender];
                if (Array.IndexOf(Environment.GetCommandLineArgs(), "-dollfightTestPalms") >= 0)
                {
                    await VerifyPalms(frame);
                    return;
                }
                await VerifyOccludedJabForecast();
                fist = true;
                await Pump("stepping into range before the defender holds position", 4, age => {
                    // Both stations start at 2.40 m. The extra closing step leaves room
                    // for the first jab's knockback. From here the target stays still.
                    float approach = Mathf.Clamp01(age / .65f);
                    stepMm[attacker] = approach * 590;
                    stepMm[defender] = approach * 150;
                    return age > .9f && frame.distance < .75f && rigs[attacker].Gestures.Shape(1, Time.unscaledTime) == LiveHandShape.Fist;
                });
                attacking = true;
                await Pump($"P{attacker + 1} jabs against stationary P{defender + 1}", 8, age => {
                    float beat = Mathf.Repeat(age, 1.0f);
                    extension = beat < .17f ? beat / .17f : beat < .40f ? 1f : Mathf.Clamp01(1f - (beat - .40f) / .25f);
                    return hits.Count >= 2 && frame.health[defender] < initialHp;
                });
                attacking = false;
                extension = 0;
                Check(frame.health[attacker] == frame.maxHealth[attacker] && rigs[defender].Gestures.Shape(1, Time.unscaledTime) == LiveHandShape.Untracked,
                    "The stationary skeleton-only player unexpectedly attacked or received a hand stream.");
                Debug.Log("ASTRA_LIVE_COMBAT_HITS " + Diagnostics());
                await VerifyUltimate(frame);
                hideLegs = true;
                await Pump("half-body fairness after the defender loses both legs", 6, _ => frame.upperBody);
                float frozen = frame.roundRemaining;
                game.TogglePlayback();
                Check(game.LivePaused, "Pause was not routed to the live match.");
                await Pump("sending packets while paused", 2, age => age >= .40f);
                Check(Mathf.Abs(frame.roundRemaining - frozen) < .001f && frame.health[defender] == hitHp, "The live clock or HP advanced during pause.");
                game.TogglePlayback();
                await Pump("resuming live play", 3, _ => !game.LivePaused && frame.roundRemaining < frozen - .10f);
                game.Restart();
                Check(frame.roundState == "waiting" && frame.time == 0 && frame.round == 1 &&
                    frame.health[attacker] == frame.maxHealth[attacker] && frame.health[defender] == initialHp &&
                    game.Feedback.LastContact == null &&
                    !frame.ultimateUsed[attacker] && frame.power[attacker] == 0,
                    "Rematch did not reset live clock, HP, stance and contact feedback.");
                phase = "rematch verified";
                undergroundSummary = Diagnostics();
                long sentBeforeCloud = sequence;
                tPose = true;
                hideLegs = fist = false;
                stepMm[0] = stepMm[1] = extension = 0;
                var underground = game;
                game.StartMatch(Character, Character, "cloud");
                await Pump("loading selected Cloud arena", 45, _ => FindGame(StageCatalog.Get("cloud").sceneName) && game != underground);
                Check(game.SelectedStageId == "cloud" && game.LiveMode && !game.LiveSingleCamera &&
                    !game.SelectionOpen && game.LiveRingOut, "Cloud did not open its two-camera ring-out match.");
                await Pump("Cloud dual calibration and countdown", 15, _ => rigs[0].Tracked && rigs[1].Tracked &&
                    rigs[0].receiver.LatestFrame.sequence > sentBeforeCloud && rigs[1].receiver.LatestFrame.sequence > sentBeforeCloud &&
                    rigs[attacker].handReceiver.LatestFrame?.sequence > sentBeforeCloud && game.CurrentFrame.roundState == "fighting");
                Check(rigs[0].receiver.GetInstanceID() == p0Receiver && rigs[1].receiver.GetInstanceID() == p1Receiver &&
                    rigs[0].receiver.IsListening && rigs[1].receiver.IsListening && rigs[0].handReceiver.IsListening &&
                    rigs[1].handReceiver.IsListening && rigs[0].receiver.HasManifoldPosePredictor &&
                    rigs[1].receiver.HasManifoldPosePredictor && rigs[0].receiver.ManifoldForecastActive &&
                    rigs[1].receiver.ManifoldForecastActive && game.CurrentFrame.round == 1,
                    "Cloud failed to retain its live ports, manifold pose predictors, and start round one.");
                phase = "Cloud ring-out match started";
            }

            async Task VerifyOccludedJabForecast()
            {
                // Ramp a live jab, then drop RightElbow/RightWrist/RightHand over UDP for ~0.12 s
                // to exercise DCT-Manifold-siMLPe end-to-end inside PlayMode combat and retargeting.
                await Pump($"P{attacker + 1} punch build-up before occlusion", 2, age => {
                    extension = Mathf.Clamp01(age / .18f);
                    return age >= .14f;
                });
                occludeAttackerArm = true;
                bool sawPredictedWrist = false;
                try
                {
                    await Pump($"P{attacker + 1} occluded jab forecast via DCT-Manifold-siMLPe", 2, age => {
                        extension = Mathf.Clamp01(.78f + age * 1.5f);
                        var receiver = rigs[attacker].receiver;
                        var sample = receiver.SampleBody(true);
                        if (sample != null && sample.joints[17].status == 1)
                        {
                            Check(receiver.ManifoldForecastActive, "Manifold forecast dropped during brief arm occlusion.");
                            Check(receiver.TryPredictPosition(JointType.RightWrist, out var predictedWrist),
                                "TryPredictPosition failed during occluded live jab.");
                            Vector3 shoulderPos = sample.joints[5].position;
                            float reachMm = Vector3.Distance(predictedWrist, shoulderPos);
                            Check(float.IsFinite(predictedWrist.x) && float.IsFinite(predictedWrist.y) &&
                                float.IsFinite(predictedWrist.z) && reachMm <= 950f,
                                $"Predicted occluded wrist out of anatomical reach: {reachMm:F1} mm");
                            foreach (var bone in game.Actors[attacker].Bones)
                                if (bone != null)
                                    Check(float.IsFinite(bone.position.x) && float.IsFinite(bone.position.y) && float.IsFinite(bone.position.z),
                                        "Avatar bone became non-finite during occluded jab forecast.");
                            sawPredictedWrist = true;
                        }
                        return age >= .12f && sawPredictedWrist;
                    });
                }
                finally
                {
                    occludeAttackerArm = false;
                    extension = 0f;
                }
                await Pump($"P{attacker + 1} arm recovery after occlusion", 2, age => {
                    var sample = rigs[attacker].receiver.SampleBody(false);
                    return age >= .20f && sample != null && sample.joints[17].status == 2;
                });
            }

            async Task VerifyUltimate(DuelFrame frame)
            {
                string ultimateName = game.SelectedCharacter(attacker).ultimate.displayName;
                attacking = true;
                await Pump($"charge P{attacker + 1} from five live hits", 10, age => {
                    float beat = Mathf.Repeat(age, 1.0f);
                    extension = beat < .17f ? beat / .17f : beat < .40f ? 1f : Mathf.Clamp01(1f - (beat - .40f) / .25f);
                    stepMm[defender] = 150 + Mathf.Min(hits.Count, 5) * 68;
                    return frame.power[attacker] == LiveCombat.FullPower;
                });
                attacking = false;
                extension = 0;
                fist = false;
                await Pump("return to an open-hand neutral pose", 3, age => age >= .60f);
                armsW = true;
                await Pump("raise both forearms into W", 3, age =>
                {
                    armRise = Mathf.Clamp01(age / .85f);
                    return armRise >= 1;
                });
                var camera = game.MainCamera;
                game.Feedback.RestoreCamera(camera);
                int mask = camera.cullingMask;
                var clearFlags = camera.clearFlags;
                var background = camera.backgroundColor;
                var arenaDirection = camera.transform.forward;
                float hp = frame.health[defender];
                await Pump("W pose spends five gauges on the opening lunge", 5, _ => frame.power[attacker] == 0);
                Check(game.ActiveUltimate == null && !frame.ultimateUsed[attacker] && frame.health[defender] == hp,
                    "Expected the paid lunge before contact and damage.");
                armsW = false;
                game.TogglePlayback();
                float frozen = frame.roundRemaining;
                await Pump("pause the paid lunge past its normal duration", 3, age => age >= .70f);
                Check(game.LivePaused && game.ActiveUltimate == null && frame.health[defender] == hp &&
                    frame.roundRemaining == frozen, "The lunge or round clock advanced during pause.");
                game.TogglePlayback();
                await Pump("resumed lunge hits and starts " + ultimateName, 5, _ => game.ActiveUltimate == ultimateName);
                if (SystemInfo.graphicsDeviceType != UnityEngine.Rendering.GraphicsDeviceType.Null)
                    Check(camera.cullingMask != mask, "Ultimate stage did not change the main camera's layers.");
                Check(rigs[0].Calibrated && rigs[1].Calibrated, "Both stations must be calibrated before opening selection.");
                string[] statusBeforeSelection = { rigs[0].status, rigs[1].status };
                game.OpenCharacterSelection();
                Check(game.SelectionOpen && game.CanResumeMatch, "Expected to be able to return to the active match.");
                int opened = Time.frameCount;
                await Pump("hold character selection past the ultimate impact time", 8,
                    age => age >= 3.1f && Time.frameCount >= opened + 2);
                Check(game.ActiveUltimate == ultimateName && !frame.ultimateUsed[attacker] && frame.health[defender] == hp,
                    "Entering selection cancelled or advanced the confirmed ultimate.");
                game.SelectionScreen.Back();
                Check(!game.SelectionOpen && ReferenceEquals(game.CurrentFrame, frame),
                    "Cancelling selection did not resume the same match.");
                await Pump("ultimate deducts 35 HP", 14, _ => frame.ultimateUsed[attacker]);
                var contact = game.Feedback.LastContact;
                Check(frame.health[defender] == hp - LiveCombat.SuperDamage && !frame.ultimateUsed[defender] &&
                    contact != null && contact.action == "ultimate" && contact.label == ultimateName &&
                    contact.attacker == attacker && contact.defender == defender && contact.damage == LiveCombat.SuperDamage,
                    "Ultimate damage or feedback was attributed to the wrong player.");
                await Pump("ultimate restores the main camera", 8, _ => game.ActiveUltimate == null);
                Check(frame.health[defender] == hp - LiveCombat.SuperDamage && frame.ultimateUsed[attacker] &&
                    camera.cullingMask == mask && camera.clearFlags == clearFlags && camera.backgroundColor == background &&
                    Vector3.Dot(camera.transform.forward, arenaDirection) > .98f && frame.roundState == "fighting",
                    $"Unexpected return from ultimate. HP={frame.health[defender]}, mask={camera.cullingMask}/{mask}, " +
                    $"round={frame.roundState}, used={frame.ultimateUsed[attacker]}.");
                foreach (var actor in game.Actors)
                {
                    var chest = camera.WorldToViewportPoint(actor.Bones[2].position);
                    Check(chest.z > 0 && chest.x > 0 && chest.x < 1 && chest.y > 0 && chest.y < 1,
                        $"Arena camera lost {actor.name} after the ultimate: {chest}");
                }
                for (int slot = 0; slot < rigs.Length; slot++)
                    Check(rigs[slot].Calibrated && rigs[slot].status == statusBeforeSelection[slot],
                        $"P{slot + 1} calibration status changed after returning from selection: " +
                        $"'{statusBeforeSelection[slot]}' -> '{rigs[slot].status}'.");
                hitHp = frame.health[defender];
                Debug.Log($"ASTRA_LIVE_ULTIMATE_TEST_PASS attacker=P{attacker + 1} defender=P{defender + 1} ultimate={ultimateName} damage={hp - hitHp}");
            }

            async Task VerifyPalms(DuelFrame frame)
            {
                testPalms = true;
                // BaseZ is -X on both hands: the left palm points right and the right palm points left.
                foreach (var hand in cup) hand.basis = new float[] { 0,0,1, 0,1,0, -1,0,0 };
                var gesture = rigs[attacker].Gestures;
                await Pump("v4 cupped hands and opposing open shield", 5, _ =>
                    gesture.OrbRadius > 0 && rigs[defender].Gestures.Guard(1));
                float small = gesture.OrbRadius;
                await Pump("grow between retargeted palms", 4, age => {
                    cupWidth = Mathf.Lerp(60, 190, age / .4f);
                    return gesture.OrbRadius > small + .09f;
                });
                bool sawOrb = false, sawShield = false;
                var sensor = rigs[defender].SensorPose;
                Vector3 normal = sensor.stationRotation * sensor.palmNormal[1];
                foreach (var mesh in game.GetComponentsInChildren<MeshRenderer>())
                {
                    if (!mesh.enabled || mesh.sharedMaterial == null ||
                        mesh.sharedMaterial.shader.name != "DollFight/Palm Energy") continue;
                    Vector3 scale = mesh.transform.lossyScale;
                    sawOrb |= mesh.gameObject.layer == 12 + attacker && Mathf.Abs(scale.z * .5f - gesture.OrbRadius) < .002f;
                    sawShield |= mesh.gameObject.layer == 12 + defender && scale.z < .03f &&
                        Vector3.Dot(mesh.transform.forward, normal) > .99f;
                }
                Check(sawOrb && sawShield, "Expected a growing orb and a visible shield aligned to the measured palm.");
                await Pump("push the wave into the live shield", 4, age => {
                    extension = Mathf.Clamp01(age / .14f);
                    return game.Feedback.LastContact?.outcome == "reflect";
                });
                await Pump("reflected wave hits original sender", 4, _ => frame.health[attacker] < frame.maxHealth[attacker]);
                var hit = game.Feedback.LastContact;
                Check(frame.health[defender] == frame.maxHealth[defender] && hit.action == "energy_wave" &&
                    hit.attacker == defender && hit.outcome == "hit", "The reflected wave was credited to the wrong fighter.");
                Debug.Log($"ASTRA_PALM_RETURN P{attacker + 1} HP={frame.health[attacker]}, P{defender + 1} HP={frame.health[defender]}, damage={hit.damage}");
            }

            bool FindGame(string scene)
            {
                if (SceneManager.GetActiveScene().name != scene) return false;
                game = Object.FindFirstObjectByType<DollFightDemo>();
                return game != null && game.Ready && game.EnvironmentReady && game.SelectionScreen != null;
            }

            async Task Pump(string stage, float budget, Func<float, bool> done)
            {
                phase = stage;
                double start = clock.Elapsed.TotalSeconds;
                while (true)
                {
                    float age = (float)(clock.Elapsed.TotalSeconds - start);
                    if (age > budget || clock.Elapsed.TotalSeconds > 145) throw new TimeoutException(stage);
                    bool finished = done(age);
                    if (feeding && clock.Elapsed.TotalSeconds >= nextPacket)
                    {
                        Send();
                        nextPacket = clock.Elapsed.TotalSeconds + 1.0 / 40.0;
                    }
                    if (attacking) ObserveFight();
                    if (finished) return;
                    await Task.Delay(8);
                }
            }

            void ObserveFight()
            {
                var frame = game.CurrentFrame;
                foreach (var strike in rigs[attacker].Gestures.Strikes) moves.Add(strike.move.ToString());
                var contact = game.Feedback.LastContact;
                if (contact != null)
                {
                    lastImpact = $"{contact.id}/{contact.attacker}/{contact.action}/{contact.outcome}/{contact.damage}";
                    if (contact.attacker == attacker && contact.defender == defender && contact.action == "jab" &&
                        contact.outcome == "hit" && contact.damage > 0 && hits.Add(contact.id)) hitHp = frame.health[defender];
                }
                var a = game.Actors[attacker].Bones; var b = game.Actors[defender].Bones;
                Vector3 tip = a[10].position + (a[10].position - a[9].position).normalized * .03f;
                Vector3 trunk = b[2].position - b[0].position;
                float u = Mathf.Clamp01(Vector3.Dot(tip - b[0].position, trunk) / Mathf.Max(.0001f, trunk.sqrMagnitude));
                closestTorso = Mathf.Min(closestTorso, Vector3.Distance(tip, b[0].position + u * trunk));
            }

            public string Diagnostics()
            {
                var frame = game != null && game.Ready ? game.CurrentFrame : null;
                string portsText = "";
                for (int i = 0; i < 2; i++)
                {
                    var rig = rigs[i];
                    if (rig == null) continue;
                    portsText += $" P{i + 1}(body={rig.receiver.AcceptedFrames}, hand={rig.handReceiver?.AcceptedFrames}, " +
                        $"tracked={rig.Tracked}, mlp={rig.receiver.HasManifoldPosePredictor}/{rig.receiver.ManifoldForecastActive}, " +
                        $"step={rig.StationStep}, arm={rig.Gestures.Phase(1, Time.unscaledTime)}, " +
                        $"reachZ={rig.SensorPose.joints[10].z - rig.SensorPose.joints[8].z:F3}, status={rig.status}, error={rig.receiver.LastError})";
                }
                return $"phase={phase} scene={SceneManager.GetActiveScene().name} elapsed={clock.Elapsed.TotalSeconds:F1} " +
                    $"round={frame?.roundState} openingGap={openingGap:F3} gap={frame?.distance:F3} minWristTorso={closestTorso:F3} " +
                    $"jabHits={hits.Count} moves={string.Join(",", moves)} lastImpact={lastImpact} hitHP={(float.IsNaN(hitHp) ? "none" : hitHp.ToString("F0"))} " +
                    $"attacker=P{attacker + 1} defenderHP={frame?.health?[defender]} upperBody={frame?.upperBody}{portsText}" +
                    (undergroundSummary == null ? "" : " underground=[" + undergroundSummary + "]");
            }

            void Send()
            {
                sequence++;
                for (int i = 0; i < 2; i++)
                {
                    var body = bodies[i];
                    body.sequence = sequence; body.sourceFrame = (int)sequence; body.timestampMs = clock.ElapsedMilliseconds;
                    var joints = body.bodies[0].joints;
                    var depth = new Vector3(0, 0, 400 - stepMm[i]);
                    for (int j = 0; j < joints.Length; j++)
                    {
                        joints[j].position = TPose[j] + depth;
                        bool leg = j == 11 || j == 12 || j == 14 || j == 15;
                        joints[j].status = i == defender && hideLegs && leg ? 0 : 2;
                    }
                    if (!tPose)
                    {
                        for (int side = 0; side < 2; side++)
                        {
                            int elbow = side == 0 ? 3 : 6, wrist = side == 0 ? 16 : 17;
                            float sign = side == 0 ? -1 : 1;
                            joints[elbow].position = new Vector3(sign * 280, 220, 2010) + depth;
                            joints[wrist].position = new Vector3(sign * 270, -35, 2000) + depth;
                            joints[elbow + 1].position = joints[wrist].position + Vector3.down * 75;
                        }
                        if (i == attacker)
                        {
                            if (armsW)
                            {
                                joints[3].position = Vector3.Lerp(new Vector3(-280, 220, 2010), new Vector3(-510, 380, 1970), armRise) + depth;
                                joints[6].position = Vector3.Lerp(new Vector3(340, 255, 2030), new Vector3(510, 380, 1970), armRise) + depth;
                                joints[16].position = Vector3.Lerp(new Vector3(-270, -35, 2000), new Vector3(-505, 696, 1940), armRise) + depth;
                                joints[17].position = Vector3.Lerp(new Vector3(150, 365, 1870), new Vector3(505, 696, 1940), armRise) + depth;
                                joints[4].position = joints[16].position + (joints[16].position - joints[3].position).normalized * 70;
                            }
                            else
                            {
                                joints[6].position = Vector3.Lerp(new Vector3(340, 255, 2030), new Vector3(155, 410, 1750), extension) + depth;
                                joints[17].position = Vector3.Lerp(new Vector3(150, 365, 1870), new Vector3(40, 365, 1470), extension) + depth;
                            }
                            joints[7].position = joints[17].position + (joints[17].position - joints[6].position).normalized * 70;
                            if (occludeAttackerArm)
                            {
                                joints[6].status = 0;
                                joints[17].status = 0;
                                joints[7].status = 0;
                            }
                        }
                        if (testPalms)
                        {
                            for (int side = i == attacker ? 0 : 1; side < 2; side++)
                            {
                                int elbow = side == 0 ? 3 : 6, wrist = 16 + side;
                                float sign = side == 0 ? -1 : 1;
                                float reach = i == attacker ? Mathf.Lerp(180, 530, extension) : 310;
                                joints[wrist].position = depth + new Vector3(i == attacker ? sign * cupWidth : 0, 390, 2000 - reach);
                                joints[elbow].position = depth + new Vector3(sign * 270, 252, 1990 - reach * .45f);
                                joints[elbow + 1].position = joints[wrist].position + Vector3.up * 70;
                            }
                        }
                    }
                    Transmit(body, bodyPorts[i]);
                }
                handFrame.sequence = sequence; handFrame.timestampMs = clock.ElapsedMilliseconds;
                if (testPalms)
                {
                    UpdateWrist(cup[0], 16);
                    UpdateWrist(cup[1], 17);
                    handFrame.hands = cup;
                    Transmit(handFrame, handPort);
                    shieldFrame.sequence = sequence; shieldFrame.timestampMs = handFrame.timestampMs;
                    shieldFrame.hands[0].wrist = null; // The defender's 3D wrist comes from the body stream.
                    Transmit(shieldFrame, shieldPort);
                    return;
                }
                if (armsW) return;
                var hand = fist ? closedHand : openHand;
                UpdateWrist(hand, 17);
                handFrame.hands = oneHand;
                handFrame.hands[0] = hand;
                Transmit(handFrame, handPort);
            }

            void UpdateWrist(HandEntry hand, int index)
            {
                Vector3 wrist = bodies[attacker].bodies[0].joints[index].position;
                hand.wrist[0] = wrist.x; hand.wrist[1] = wrist.y; hand.wrist[2] = wrist.z;
            }

            void Transmit(object packet, IPEndPoint endpoint)
            {
                byte[] data = Encoding.UTF8.GetBytes(JsonUtility.ToJson(packet));
                udp.Send(data, data.Length, endpoint);
            }

            static SkeletonFrame MakeBody(int slot)
            {
                var joints = new SkeletonJoint[19];
                for (int j = 0; j < joints.Length; j++) joints[j] = new SkeletonJoint { type = j, status = 2, orientation = Identity };
                return new SkeletonFrame { version = 1, simulated = true, units = "mm", session = "live-check-body-" + slot,
                    bodies = new[] { new SkeletonBody { id = 1, status = 2, joints = joints } } };
            }

            static HandEntry MakeHand(bool clenched, string side = "Right")
            {
                var hand = new HandEntry { side = side, confidence = .98f, gesture = clenched ? "fist" : "open", scaleMm = 82,
                    joints = new float[63], curls = new float[15], basis = Identity, wrist = new float[3] };
                for (int finger = 0; finger < 5; finger++)
                {
                    for (int link = 0; link < 4; link++)
                    {
                        int index = (1 + finger * 4 + link) * 3;
                        hand.joints[index] = -.46f + finger * .20f;
                        hand.joints[index + 1] = (finger == 0 ? .28f : .80f) +
                            (clenched ? .16f * Mathf.Sin(link * 1.30f) : link * .22f);
                        hand.joints[index + 2] = clenched ? -.10f * link : 0;
                    }
                }
                for (int i = 0; i < hand.curls.Length; ++i) hand.curls[i] = clenched ? .84f : .12f;
                return hand;
            }
        }
    }
}
