using UnityEngine;
using UnityEngine.SceneManagement;

namespace DollFight
{
    /// <summary>Persistent diagonal wipe and ready-gated VS hold for local match entry.</summary>
    [DefaultExecutionOrder(20000)]
    public sealed class DuelSceneTransition : MonoBehaviour
    {
        static DuelSceneTransition instance;
        public static bool IsActive => instance != null;
        DollFightDemo owner;
        AsyncOperation loading;
        string sceneName, stageId, firstName, secondName;
        float elapsed, totalElapsed, readyHold;
        int phase, previousOwnerId;
        bool unlocked = true;
        GUIStyle label, display;
        Font fallback;

        public static void Begin(DollFightDemo demo, string targetScene, string targetStage, string playerOne, string playerTwo)
        {
            if (demo == null) return;
            if (instance != null)
            {
                if (instance.phase < 2) return;
                var previous = instance;
                instance = null;
                previous.unlocked = true;
                Destroy(previous.gameObject);
            }
            var go = new GameObject("DollFight match transition");
            DontDestroyOnLoad(go);
            instance = go.AddComponent<DuelSceneTransition>();
            instance.owner = demo;
            instance.previousOwnerId = demo.GetInstanceID();
            instance.sceneName = targetScene;
            instance.stageId = targetStage;
            instance.firstName = playerOne;
            instance.secondName = playerTwo;
            demo.SelectionScreen?.Hide();
            demo.SetIntroLocked(true);
            instance.unlocked = false;
            instance.loading = SceneManager.LoadSceneAsync(targetScene);
            if (instance.loading != null) instance.loading.allowSceneActivation = false;
            else
            {
                demo.SetIntroLocked(false);
                instance.unlocked = true;
                demo.SelectionScreen?.ShowStages();
                Debug.LogError("Unable to load duel scene: " + targetScene);
                var failed = instance.gameObject;
                instance = null;
                Destroy(failed);
            }
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics() { instance = null; }

        void Update()
        {
            float dt = Mathf.Min(Time.unscaledDeltaTime, .05f);
            elapsed += dt;
            totalElapsed += dt;
            if (phase == 0)
            {
                if (elapsed >= .3f && loading != null)
                {
                    loading.allowSceneActivation = true;
                    owner = null;
                    phase = 1;
                    elapsed = 0;
                }
                return;
            }
            if (phase == 1)
            {
                if (loading != null && !loading.isDone) return;
                var candidate = FindFirstObjectByType<DollFightDemo>();
                if (candidate != null && candidate.GetInstanceID() != previousOwnerId &&
                    SceneManager.GetActiveScene().name == sceneName)
                {
                    owner = candidate;
                    owner.SetIntroLocked(true);
                    unlocked = false;
                    phase = 2;
                    elapsed = 0;
                    readyHold = 0;
                }
                else if (elapsed >= 2f)
                {
                    Debug.LogError("Duel scene transition timed out waiting for scene: " + sceneName);
                    Destroy(gameObject);
                }
                return;
            }
            if (owner == null || owner.LoadFailed) { Destroy(gameObject); return; }
            owner.SetIntroLocked(true);
            unlocked = false;
            if (!owner.Ready || !owner.EnvironmentReady) return;
            readyHold += dt;
            if (phase == 2 && readyHold >= .72f) { phase = 3; elapsed = 0; }
            if (phase == 3 && elapsed >= .3f)
            {
                owner.SetIntroLocked(false);
                unlocked = true;
                Destroy(gameObject);
            }
        }

        void EnsureStyles()
        {
            if (label != null) return;
            fallback = Font.CreateDynamicFontFromOSFont(new[] { "Microsoft YaHei", "Arial" }, 28);
            display = new GUIStyle(GUI.skin.label) { font = Resources.Load<Font>("DollFight/Fonts/BarlowCondensed-ExtraBoldItalic") ?? fallback,
                fontSize = 86, alignment = TextAnchor.MiddleCenter, richText = false };
            label = new GUIStyle(GUI.skin.label) { font = fallback, fontSize = 24, alignment = TextAnchor.MiddleCenter, richText = false };
        }

        void OnGUI()
        {
            if (Event.current != null && Event.current.type != EventType.Repaint) return;
            EnsureStyles();
            GUI.depth = -1000;
            bool arenaReady = phase >= 2 && owner != null && owner.Ready && owner.EnvironmentReady;
            float vsAlpha = phase == 0 ? Mathf.Clamp01((elapsed - .08f) / .20f) : 1;
            Matrix4x4 matrix = GUI.matrix;
            Color oldColor = GUI.color;
            Color curtain = new Color(.018f, .014f, .035f, .995f);
            float scale = Mathf.Min(Screen.width / 1920f, Screen.height / 1080f);
            Vector2 offset = new Vector2((Screen.width - 1920 * scale) * .5f, (Screen.height - 1080 * scale) * .5f);
            if (phase == 1 || (phase == 2 && !arenaReady))
            {
                DuelUiArt.Fill(new Rect(0, 0, Screen.width, Screen.height), curtain);
            }
            else if (phase == 2)
            {
                float alpha = Mathf.Lerp(.995f, .58f, Mathf.Clamp01(readyHold / .22f));
                DuelUiArt.Fill(new Rect(0, 0, Screen.width, Screen.height), new Color(curtain.r, curtain.g, curtain.b, alpha));
            }
            GUI.matrix = Matrix4x4.Translate(new Vector3(offset.x, offset.y, 0)) * Matrix4x4.Scale(new Vector3(scale, scale, 1));
            if (phase == 0)
            {
                float wipe = Mathf.SmoothStep(0, 1, Mathf.Clamp01(elapsed / .3f));
                if (wipe > .001f)
                    DuelUiArt.SkewFill(new Rect(-420, -260, 2860 * wipe, 1600), curtain, 170);
            }
            else if (phase == 3)
            {
                float reveal = Mathf.SmoothStep(0, 1, Mathf.Clamp01(elapsed / .3f));
                vsAlpha = 1 - reveal;
                float rem = 1 - reveal;
                if (rem > .001f)
                    DuelUiArt.SkewFill(new Rect(-420 + 2860 * reveal, -260, 2860 * rem, 1600),
                        new Color(curtain.r, curtain.g, curtain.b, .58f * rem), 170);
            }
            if (vsAlpha > .001f)
            {
                GUI.color = new Color(1, 1, 1, vsAlpha);
                DuelUiArt.Draw(new Rect(500, 260, 920, 560), DuelUiArt.Glow, new Color(.45f, .25f, .7f, .22f * vsAlpha));
                DuelUiArt.SkewPanel(new Rect(110, 348, 660, 270), new Color(.055f, .04f, .10f, .93f), DuelUiArt.P1Rose, 34, 3, new Vector2(5, 5), .1f);
                DuelUiArt.SkewPanel(new Rect(1150, 348, 660, 270), new Color(.055f, .04f, .10f, .93f), DuelUiArt.P2Cyan, -34, 3, new Vector2(-5, 5), .1f);
                Label(new Rect(140, 372, 600, 48), "P1  //  PLAYER ONE", 25, DuelUiArt.P1Rose);
                Label(new Rect(1180, 372, 600, 48), "PLAYER TWO  //  P2", 25, DuelUiArt.P2Cyan);
                Display(new Rect(140, 438, 600, 118), firstName, 64, DuelUiArt.Ivory);
                Display(new Rect(1180, 438, 600, 118), secondName, 64, DuelUiArt.Ivory);
                DuelUiArt.Rotated(new Rect(770, 260, 380, 380), DuelUiArt.Burst, new Color(1f, .78f, .28f, .52f * vsAlpha), totalElapsed * 9);
                Display(new Rect(760, 356, 400, 210), "VS", 142, DuelUiArt.AnimeGold);
                var stage = StageCatalog.Get(stageId);
                Label(new Rect(610, 682, 700, 44), stage.displayName + "  ·  " + stage.subtitle, 27, DuelUiArt.Ivory);
                Label(new Rect(660, 738, 600, 34), arenaReady ? "FIGHTERS READY" : "LOADING ARENA", 19, DuelUiArt.LavenderMuted);
            }
            GUI.matrix = matrix;
            GUI.color = oldColor;
        }

        void Label(Rect rect, string text, int size, Color color)
        {
            label.fontSize = size; label.normal.textColor = color;
            GUI.Label(rect, text, label);
        }

        void Display(Rect rect, string text, int size, Color color)
        {
            display.fontSize = size; display.normal.textColor = color;
            GUI.Label(rect, text, display);
        }

        void OnDestroy()
        {
            if (fallback != null) Destroy(fallback);
            if (!unlocked && owner != null) owner.SetIntroLocked(false);
            if (instance == this) instance = null;
        }
    }
}
