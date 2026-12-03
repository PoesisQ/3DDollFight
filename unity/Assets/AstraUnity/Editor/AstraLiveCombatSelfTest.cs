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
                running = new MatchCheck();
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
            readonly HandEntry openHand = MakeHand(false), closedHand = MakeHand(true), closedLeft = MakeHand(true, "Left");
            readonly HandFrame handFrame = new HandFrame { version = 4, session = "live-check-hand" };
            readonly HandEntry[] oneHand = new HandEntry[1], bothHands = new HandEntry[2];
            readonly AstraLivePlayer[] rigs = new AstraLivePlayer[2];
            readonly float[] stepMm = new float[2];
            readonly HashSet<string> moves = new HashSet<string>(), hits = new HashSet<string>();
            readonly IPEndPoint[] ports = { Local(7001), Local(7002), Local(7011) };
            DollFightDemo game;
            string phase = "loading", lastImpact = "none", undergroundSummary;
            bool feeding, tPose = true, fist, hideLegs, attacking, chestFists;
            float extension, openingGap, hitHp = float.NaN, minimumStance = 100, closestTorso = float.PositiveInfinity;
            long sequence;
            double nextPacket;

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
                        rigs[i].handReceiver.port == 7011 + i * 10 && !rigs[i].autoStartPipeline,
                        "Wrong receiver or external pipeline configuration for P" + (i + 1));
                var oldDemo = game;
                int p0Receiver = rigs[0].receiver.GetInstanceID(), p1Receiver = rigs[1].receiver.GetInstanceID();
                game.StartMatch(Character, Character, "underground");
                await Pump("loading selected underground match", 50, _ => FindGame("DollFight") && game != oldDemo);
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
                var frame = game.CurrentFrame;
                openingGap = frame.distance;
                Check(Mathf.Abs(openingGap - LiveArena.OpeningGap) < .03f && !frame.upperBody &&
                    frame.health[1] == frame.maxHealth[1] && frame.roundRemaining > 54f,
                    "Unexpected initial distance, tracking mode, health or round timer.");
                float initialHp = frame.health[1];
                fist = true;
                await Pump("stepping into range before P2 holds position", 4, age => {
                    // Both stations start at 2.40 m. The extra closing step leaves room
                    // for the first jab's knockback. From here the target stays still.
                    float approach = Mathf.Clamp01(age / .65f);
                    stepMm[0] = approach * 590;
                    stepMm[1] = approach * 150;
                    return age > .9f && frame.distance < .75f && rigs[0].Gestures.Shape(1, Time.unscaledTime) == LiveHandShape.Fist;
                });
                attacking = true;
                await Pump("retracted P1 jabs against stationary P2", 8, age => {
                    float beat = Mathf.Repeat(age, 1.0f);
                    extension = beat < .17f ? beat / .17f : beat < .40f ? 1f : Mathf.Clamp01(1f - (beat - .40f) / .25f);
                    return hits.Count >= 2 && minimumStance < 100 && frame.health[1] < initialHp;
                });
                attacking = false;
                extension = 0;
                Check(frame.health[0] == frame.maxHealth[0] && rigs[1].Gestures.Shape(1, Time.unscaledTime) == LiveHandShape.Untracked,
                    "The stationary skeleton-only player unexpectedly attacked or received a hand stream.");
                Debug.Log("ASTRA_LIVE_COMBAT_HITS " + Diagnostics());
                await VerifyUltimate(frame);
                hideLegs = true;
                await Pump("half-body fairness after P2 loses both legs", 6, _ => frame.upperBody);
                float frozen = frame.roundRemaining;
                game.TogglePlayback();
                Check(game.LivePaused, "Pause was not routed to the live match.");
                await Pump("sending packets while paused", 2, age => age >= .40f);
                Check(Mathf.Abs(frame.roundRemaining - frozen) < .001f && frame.health[1] == hitHp, "The live clock or HP advanced during pause.");
                game.TogglePlayback();
                await Pump("resuming live play", 3, _ => !game.LivePaused && frame.roundRemaining < frozen - .10f);
                game.Restart();
                Check(frame.roundState == "waiting" && frame.time == 0 && frame.round == 1 &&
                    frame.health[0] == frame.maxHealth[0] && frame.health[1] == initialHp &&
                    frame.guardEnergy[0] == 100 && frame.guardEnergy[1] == 100 && game.Feedback.LastContact == null &&
                    !frame.ultimateUsed[0] && frame.power[0] == 0,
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
                    rigs[0].handReceiver.LatestFrame?.sequence > sentBeforeCloud && game.CurrentFrame.roundState == "fighting");
                Check(rigs[0].receiver.GetInstanceID() == p0Receiver && rigs[1].receiver.GetInstanceID() == p1Receiver &&
                    rigs[0].receiver.IsListening && rigs[1].receiver.IsListening && rigs[0].handReceiver.IsListening &&
                    rigs[1].handReceiver.IsListening && game.CurrentFrame.round == 1,
                    "Cloud failed to retain its live ports and start round one.");
                phase = "Cloud ring-out match started";
            }

            async Task VerifyUltimate(DuelFrame frame)
            {
                attacking = true;
                await Pump("charge P1 from five live hits", 10, age => {
                    float beat = Mathf.Repeat(age, 1.0f);
                    extension = beat < .17f ? beat / .17f : beat < .40f ? 1f : Mathf.Clamp01(1f - (beat - .40f) / .25f);
                    stepMm[1] = 150 + Mathf.Min(hits.Count, 5) * 68;
                    return frame.power[0] == LiveCombat.FullPower;
                });
                attacking = false;
                extension = 0;
                chestFists = true;
                var camera = game.MainCamera;
                game.Feedback.RestoreCamera(camera);
                int mask = camera.cullingMask;
                float fov = camera.fieldOfView;
                Vector3 position = camera.transform.position;
                float hp = frame.health[1];
                await Pump("chest fists accepted and ultimate started", 5, _ => game.ActiveUltimate == "焰环");
                Check(frame.power[0] == 0, "Ultimate did not consume all five gauges.");
                if (SystemInfo.graphicsDeviceType != UnityEngine.Rendering.GraphicsDeviceType.Null)
                    Check(camera.cullingMask != mask, "Ultimate stage did not change the main camera's layers.");
                chestFists = false;
                await Pump("ultimate deducts 35 HP", 6, _ => frame.ultimateUsed[0]);
                Check(frame.health[1] == hp - LiveCombat.SuperDamage, "Ultimate damage was not applied once.");
                await Pump("ultimate restores the main camera", 6, _ => game.ActiveUltimate == null);
                Check(frame.health[1] == hp - LiveCombat.SuperDamage && frame.ultimateUsed[0] &&
                    camera.cullingMask == mask && Mathf.Abs(camera.fieldOfView - fov) < .001f &&
                    Vector3.Distance(camera.transform.position, position) < .01f && frame.roundState == "fighting",
                    $"Unexpected return from ultimate. HP={frame.health[1]}, mask={camera.cullingMask}/{mask}, " +
                    $"FOV={camera.fieldOfView}/{fov}, camera offset={Vector3.Distance(camera.transform.position, position)}, " +
                    $"round={frame.roundState}, used={frame.ultimateUsed[0]}.");
                hitHp = frame.health[1];
                Debug.Log("ASTRA_LIVE_ULTIMATE_TEST_PASS");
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
                minimumStance = Mathf.Min(minimumStance, frame.guardEnergy[0]);
                foreach (var strike in rigs[0].Gestures.Strikes) moves.Add(strike.move.ToString());
                var contact = game.Feedback.LastContact;
                if (contact != null)
                {
                    lastImpact = $"{contact.id}/{contact.attacker}/{contact.action}/{contact.outcome}/{contact.damage}";
                    if (contact.attacker == 0 && contact.defender == 1 && contact.action == "jab" &&
                        contact.outcome == "hit" && contact.damage > 0 && hits.Add(contact.id)) hitHp = frame.health[1];
                }
                var a = game.Actors[0].Bones; var b = game.Actors[1].Bones;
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
                        $"tracked={rig.Tracked}, step={rig.StationStep}, arm={rig.Gestures.Phase(1, Time.unscaledTime)}, " +
                        $"reachZ={rig.SensorPose.joints[10].z - rig.SensorPose.joints[8].z:F3}, status={rig.status}, error={rig.receiver.LastError})";
                }
                return $"phase={phase} scene={SceneManager.GetActiveScene().name} elapsed={clock.Elapsed.TotalSeconds:F1} " +
                    $"round={frame?.roundState} openingGap={openingGap:F3} gap={frame?.distance:F3} minWristTorso={closestTorso:F3} " +
                    $"jabHits={hits.Count} moves={string.Join(",", moves)} lastImpact={lastImpact} hitHP={(float.IsNaN(hitHp) ? "none" : hitHp.ToString("F0"))} " +
                    $"currentHP={frame?.health?[1]} minStance={minimumStance:F1} upperBody={frame?.upperBody}{portsText}" +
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
                        joints[j].status = i == 1 && hideLegs && leg ? 0 : 2;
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
                        if (i == 0)
                        {
                            if (chestFists)
                            {
                                joints[3].position = new Vector3(-254, 225, 1940) + depth;
                                joints[6].position = new Vector3(254, 225, 1940) + depth;
                                joints[16].position = new Vector3(-40, 397, 1800) + depth;
                                joints[17].position = new Vector3(40, 397, 1800) + depth;
                                joints[4].position = joints[16].position + (joints[16].position - joints[3].position).normalized * 70;
                            }
                            else
                            {
                                joints[6].position = Vector3.Lerp(new Vector3(340, 255, 2030), new Vector3(155, 410, 1750), extension) + depth;
                                joints[17].position = Vector3.Lerp(new Vector3(150, 365, 1870), new Vector3(40, 365, 1470), extension) + depth;
                            }
                            joints[7].position = joints[17].position + (joints[17].position - joints[6].position).normalized * 70;
                        }
                    }
                    Transmit(body, ports[i]);
                }
                handFrame.sequence = sequence; handFrame.timestampMs = clock.ElapsedMilliseconds;
                var hand = fist ? closedHand : openHand;
                UpdateWrist(hand, 17);
                handFrame.hands = chestFists ? bothHands : oneHand;
                handFrame.hands[0] = hand;
                if (chestFists)
                {
                    UpdateWrist(closedLeft, 16);
                    handFrame.hands[1] = closedLeft;
                }
                Transmit(handFrame, ports[2]);
            }

            void UpdateWrist(HandEntry hand, int index)
            {
                Vector3 wrist = bodies[0].bodies[0].joints[index].position;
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
