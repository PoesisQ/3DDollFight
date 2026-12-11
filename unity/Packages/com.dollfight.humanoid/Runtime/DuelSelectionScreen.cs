using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;

namespace DollFight
{
    /// <summary>Native, resolution-independent anime local-versus lobby. Draft choices never mutate a running match.</summary>
    [DefaultExecutionOrder(14000)]
    public sealed class DuelSelectionScreen : MonoBehaviour
    {
        static readonly Color Paper = DuelUiArt.Ivory;
        static readonly Color Muted = DuelUiArt.LavenderMuted;
        static readonly Color Pink = DuelUiArt.P1Rose;
        static readonly Color Cyan = DuelUiArt.P2Cyan;
        static readonly Color Gold = DuelUiArt.AnimeGold;
        static readonly Color Ink = DuelUiArt.Obsidian;
        const float CanvasWidth = 1920, CanvasHeight = 1080;

        readonly int[] picks = { 0, 1 };
        readonly bool[] confirmed = new bool[2];
        readonly float[] selectionTime = new float[2];
        readonly float[] confirmTime = { -10f, -10f };
        readonly Dictionary<string, Texture> stageImages = new Dictionary<string, Texture>(StringComparer.Ordinal);
        readonly DuelUiParticles bgParticles = new DuelUiParticles(4177);
        readonly DuelUiParticles fgParticles = new DuelUiParticles(8311);

        DollFightDemo demo;
        CharacterCatalog catalog;
        SelectionPortraits portraits;
        Font fallback, display, technical;
        GUIStyle style;
        Texture2D backdrop, fade;
        const int Title = -1;
        int page, activePlayer, stageIndex;
        bool startingMatch;
        float openedAt, stageChangedAt, ambientClock;
        bool initialized, particlesPrewarmed;

        public bool IsOpen { get; private set; }
        public bool TitlePage => page == Title;
        public bool CharactersPage => page == 0;
        public int ActivePlayer => activePlayer;
        public string SelectedStageId => StageCatalog.All[stageIndex].id;
        public bool PortraitsReady => portraits != null && portraits.Ready;
        public string PortraitError => portraits != null ? portraits.Error : null;
        public string SelectedCharacterId(int player) { ValidatePlayer(player); return catalog.Characters[picks[player]].id; }
        public bool PlayerConfirmed(int player) { ValidatePlayer(player); return confirmed[player]; }

        public void Initialize(DollFightDemo owner)
        {
            if (initialized) return;
            demo = owner != null ? owner : throw new ArgumentNullException(nameof(owner));
            catalog = demo.Catalog ?? CharacterCatalog.Load();
            for (int p = 0; p < 2; p++)
            {
                string id = demo.SelectedCharacter(p).id;
                picks[p] = IndexOfCharacter(id);
            }
            SelectStage(demo.SelectedStageId);
            initialized = true;
        }

        void EnsureInitialized()
        {
            if (!initialized) throw new InvalidOperationException("Initialize the selection screen before opening it");
        }

        void BeginPortraits()
        {
            if (portraits == null) portraits = gameObject.AddComponent<SelectionPortraits>();
            portraits.Begin(catalog);
        }

        void EnsurePrewarmed()
        {
            if (particlesPrewarmed || !DuelParticleDirector.Enabled) return;
            particlesPrewarmed = true;
            bgParticles.Clear();
            fgParticles.Clear();
            for (int i = 0; i < 48; i++) SpawnAmbientParticle(true);
        }

        public void ShowTitle()
        {
            EnsureInitialized();
            BeginPortraits();
            IsOpen = true;
            page = Title;
            openedAt = Time.unscaledTime;
        }

        public void ShowCharacters()
        {
            EnsureInitialized(); BeginPortraits();
            IsOpen = true; page = 0; activePlayer = 0;
            confirmed[0] = confirmed[1] = false;
            openedAt = Time.unscaledTime;
            particlesPrewarmed = false;
            EnsurePrewarmed();
        }

        public void ShowStages()
        {
            EnsureInitialized(); BeginPortraits();
            IsOpen = true; page = 1;
            confirmed[0] = confirmed[1] = true;
            openedAt = stageChangedAt = Time.unscaledTime;
            particlesPrewarmed = false;
            EnsurePrewarmed();
            if (DuelParticleDirector.Enabled)
                fgParticles.EmitBurst(new Vector2(960, 520), 22, Gold, Paper, 280f, 1.1f);
        }

        public void Hide() { IsOpen = false; }

        public void FocusPlayer(int player) { ValidatePlayer(player); activePlayer = player; }

        public void SelectCharacter(int player, string id)
        {
            EnsureInitialized(); ValidatePlayer(player);
            picks[player] = IndexOfCharacter(id); activePlayer = player;
            confirmed[player] = false; selectionTime[player] = Time.unscaledTime;
            if (IsOpen) demo.Soundscape?.UiMove();
            if (IsOpen && DuelParticleDirector.Enabled)
            {
                Color accent = player == 0 ? Pink : Cyan;
                fgParticles.EmitBurst(new Vector2(player == 0 ? 360 : 1560, 610), 18, accent, Paper, 230f, 1.05f);
                int idx = picks[player];
                Vector2 cardCenter = new Vector2(789 + (idx % 2) * 180 + 81, 362 + (idx / 2) * 210 + 96);
                fgParticles.EmitBurst(cardCenter, 12, accent, Gold, 175f, .85f);
            }
        }

        public void SelectStage(string id)
        {
            StageCatalog.Get(id);
            for (int i = 0; i < StageCatalog.All.Count; i++) if (StageCatalog.All[i].id == id) stageIndex = i;
            stageChangedAt = Time.unscaledTime;
            if (IsOpen && page == 1) demo.Soundscape?.UiMove();
            if (IsOpen && page == 1 && DuelParticleDirector.Enabled)
            {
                Color tint = id == "cloud" ? DuelUiArt.P1Blush : id == "saint-maurice" ? Gold : Cyan;
                fgParticles.EmitBurst(new Vector2(690, 550), 20, tint, Paper, 250f, 1.05f);
            }
        }

        public void ConfirmSelection()
        {
            EnsureInitialized();
            if (!IsOpen || startingMatch) return;
            if (TitlePage)
            {
                demo.Soundscape?.UiConfirm();
                ShowCharacters();
                return;
            }
            if (page == 1)
            {
                demo.Soundscape?.UiConfirm();
                if (DuelParticleDirector.Enabled)
                    fgParticles.EmitBurst(new Vector2(1615, 757), 28, Gold, Paper, 340f, 1.25f);
                if (demo.Soundscape?.PlayerCallsPending == true)
                    StartCoroutine(StartMatchAfterPlayerCalls(SelectedCharacterId(0), SelectedCharacterId(1), SelectedStageId));
                else
                    demo.StartMatch(SelectedCharacterId(0), SelectedCharacterId(1), SelectedStageId);
                return;
            }
            int justConfirmed = activePlayer;
            if (confirmed[justConfirmed]) return;
            demo.Soundscape?.UiConfirm();
            demo.Soundscape?.AnnouncePlayerConfirmation(justConfirmed);
            confirmed[justConfirmed] = true;
            selectionTime[justConfirmed] = confirmTime[justConfirmed] = Time.unscaledTime;
            if (DuelParticleDirector.Enabled)
            {
                Color accent = justConfirmed == 0 ? Pink : Cyan;
                fgParticles.EmitBurst(new Vector2(justConfirmed == 0 ? 310 : 1610, 355), 26, Gold, accent, 290f, 1.15f);
            }
            if (confirmed[0] && confirmed[1]) ShowStages();
            else activePlayer = 1 - activePlayer;
        }

        IEnumerator StartMatchAfterPlayerCalls(string first, string second, string stage)
        {
            startingMatch = true;
            while (demo.Soundscape.PlayerCallsPending) yield return null;
            startingMatch = false;
            if (IsOpen) demo.StartMatch(first, second, stage);
        }

        public void Back()
        {
            if (!IsOpen || TitlePage || startingMatch) return;
            if (page == 1) { ShowCharacters(); return; }
            if (confirmed[0] || confirmed[1])
            {
                confirmed[0] = confirmed[1] = false;
                return;
            }
            if (demo.CanResumeMatch) demo.ResumeFromSelection();
            else if (!demo.LoadFailed) ShowTitle();
        }

        int IndexOfCharacter(string id)
        {
            catalog.Get(id);
            for (int i = 0; i < catalog.Characters.Count; i++) if (catalog.Characters[i].id == id) return i;
            throw new ArgumentException("Unknown character ID: " + id, nameof(id));
        }

        static void ValidatePlayer(int player)
        {
            if (player < 0 || player > 1) throw new ArgumentOutOfRangeException(nameof(player));
        }

        void Update()
        {
            if (!IsOpen || startingMatch) return;
            if (DuelParticleDirector.Enabled)
            {
                EnsurePrewarmed();
                float dt = Mathf.Min(Time.unscaledDeltaTime, .05f);
                ambientClock += dt * 11f;
                int guard = 0;
                while (ambientClock >= 1f && guard++ < 12)
                {
                    ambientClock -= 1f;
                    if (bgParticles.Count + fgParticles.Count < 95) SpawnAmbientParticle(false);
                }
                bgParticles.Update(dt);
                fgParticles.Update(dt);
            }
            if (Input.GetKeyDown(KeyCode.Escape) || Input.GetKeyDown(KeyCode.Backspace)) { Back(); return; }
            if (TitlePage)
            {
                if (Input.GetKeyDown(KeyCode.Return) || Input.GetKeyDown(KeyCode.KeypadEnter) || Input.GetKeyDown(KeyCode.Space))
                    ConfirmSelection();
                return;
            }
            if (page == 1)
            {
                if (Input.GetKeyDown(KeyCode.LeftArrow) || Input.GetKeyDown(KeyCode.A)) StepStage(-1);
                if (Input.GetKeyDown(KeyCode.RightArrow) || Input.GetKeyDown(KeyCode.D)) StepStage(1);
                if (Input.GetKeyDown(KeyCode.Return) || Input.GetKeyDown(KeyCode.KeypadEnter) || Input.GetKeyDown(KeyCode.Space)) ConfirmSelection();
                return;
            }
            if (Input.GetKeyDown(KeyCode.Tab)) activePlayer = 1 - activePlayer;
            if (Input.GetKeyDown(KeyCode.A)) Move(0, -1);
            if (Input.GetKeyDown(KeyCode.D)) Move(0, 1);
            if (Input.GetKeyDown(KeyCode.W) || Input.GetKeyDown(KeyCode.S)) Move(0, 2);
            if (Input.GetKeyDown(KeyCode.LeftArrow)) Move(1, -1);
            if (Input.GetKeyDown(KeyCode.RightArrow)) Move(1, 1);
            if (Input.GetKeyDown(KeyCode.UpArrow) || Input.GetKeyDown(KeyCode.DownArrow)) Move(1, 2);
            if (Input.GetKeyDown(KeyCode.F)) { activePlayer = 0; ConfirmSelection(); }
            else if (Input.GetKeyDown(KeyCode.KeypadEnter)) { activePlayer = 1; ConfirmSelection(); }
            else if (Input.GetKeyDown(KeyCode.Return) || Input.GetKeyDown(KeyCode.Space)) ConfirmSelection();
        }

        void SpawnAmbientParticle(bool prewarm)
        {
            float roll = bgParticles.Range(0f, 1f);
            float x = bgParticles.Range(30f, CanvasWidth - 30f);
            float y = prewarm ? bgParticles.Range(40f, CanvasHeight - 40f) : (roll < .42f ? -24f : CanvasHeight + 24f);
            bool leftSide = x < CanvasWidth * .5f;
            string stage = SelectedStageId;

            if (roll < .38f)
            {
                // Drifting anime blossom petals
                Color petalTint = page == 1 && stage == "saint-maurice"
                    ? new Color(1f, .86f, .55f, .72f)
                    : Color.Lerp(new Color(1f, .58f, .78f, .78f), new Color(.84f, .94f, 1f, .75f), leftSide && page == 0 ? bgParticles.Range(0f, .35f) : bgParticles.Range(.2f, .85f));
                float life = bgParticles.Range(6.5f, 11f);
                var target = bgParticles.Range(0f, 1f) < .32f ? fgParticles : bgParticles;
                target.Emit(DuelUiParticles.Kind.Petal,
                    new Vector2(x, prewarm ? bgParticles.Range(40f, CanvasHeight - 40f) : -20f),
                    new Vector2(bgParticles.Range(14f, 44f), bgParticles.Range(36f, 76f)),
                    bgParticles.Range(7.5f, 14f), life, petalTint,
                    spin: bgParticles.Range(-75f, 75f), age: prewarm ? bgParticles.Range(0f, life * .9f) : 0f);
            }
            else if (roll < .74f)
            {
                // Twinkling 4-point anime starlight sparkles
                Color starTint = Mathf.Abs(x - CanvasWidth * .5f) < 230f
                    ? new Color(1f, .90f, .52f, .85f)
                    : leftSide ? new Color(1f, .55f, .78f, .82f) : new Color(.55f, .92f, 1f, .82f);
                float life = bgParticles.Range(2.2f, 4.4f);
                bgParticles.Emit(DuelUiParticles.Kind.Sparkle,
                    new Vector2(x, bgParticles.Range(80f, CanvasHeight - 100f)),
                    new Vector2(bgParticles.Range(-6f, 6f), bgParticles.Range(-18f, -6f)),
                    bgParticles.Range(7f, 15f), life, starTint,
                    age: prewarm ? bgParticles.Range(0f, life * .9f) : 0f);
            }
            else
            {
                // Soft rising bokeh spirit motes
                Color moteTint = leftSide ? DuelUiArt.WithAlpha(Pink, .36f) : DuelUiArt.WithAlpha(Cyan, .36f);
                float life = bgParticles.Range(5f, 9f);
                bgParticles.Emit(DuelUiParticles.Kind.Mote,
                    new Vector2(x, prewarm ? bgParticles.Range(60f, CanvasHeight - 60f) : CanvasHeight + 18f),
                    new Vector2(bgParticles.Range(-10f, 10f), bgParticles.Range(-48f, -22f)),
                    bgParticles.Range(8f, 20f), life, moteTint,
                    age: prewarm ? bgParticles.Range(0f, life * .9f) : 0f);
            }
        }

        void Move(int player, int step)
        {
            int next = step == 2 ? (picks[player] + 2) % catalog.Characters.Count : picks[player] ^ 1;
            next %= catalog.Characters.Count;
            SelectCharacter(player, catalog.Characters[next].id);
        }

        void StepStage(int step)
        {
            int next = (stageIndex + step + StageCatalog.All.Count) % StageCatalog.All.Count;
            SelectStage(StageCatalog.All[next].id);
        }

        void EnsureArt()
        {
            if (style != null) return;
            fallback = Font.CreateDynamicFontFromOSFont(new[] { "Microsoft YaHei", "Arial" }, 28);
            display = Resources.Load<Font>("DollFight/Fonts/BarlowCondensed-ExtraBoldItalic") ?? fallback;
            technical = Resources.Load<Font>("DollFight/Fonts/Rajdhani-SemiBold") ?? fallback;
            style = new GUIStyle { richText = false, wordWrap = false, padding = new RectOffset(), margin = new RectOffset(), clipping = TextClipping.Overflow };
            backdrop = new Texture2D(512, 288, TextureFormat.RGB24, false)
            { name = "Anime twilight duel backdrop", hideFlags = HideFlags.HideAndDontSave, filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp };
            var pixels = new Color[512 * 288];
            var random = new System.Random(2729);
            for (int y = 0; y < 288; y++) for (int x = 0; x < 512; x++)
            {
                float u = x / 511f, v = y / 287f;
                float grain = ((float)random.NextDouble() - .5f) * .010f;
                float cloud = Mathf.PerlinNoise(u * 3.8f, v * 3.0f);
                float leftWash = Mathf.Pow(Mathf.Clamp01(1f - Vector2.Distance(new Vector2(u, v), new Vector2(.18f, .48f)) * 1.45f), 2.1f);
                float rightWash = Mathf.Pow(Mathf.Clamp01(1f - Vector2.Distance(new Vector2(u, v), new Vector2(.82f, .48f)) * 1.45f), 2.1f);
                float coreGlow = Mathf.Pow(Mathf.Clamp01(1f - Vector2.Distance(new Vector2(u, v), new Vector2(.50f, .62f)) * 1.35f), 2.2f);
                Color c = new Color(.032f + cloud * .020f, .036f + cloud * .022f, .092f + v * .042f + cloud * .038f);
                c += new Color(.22f, .025f, .12f) * leftWash;
                c += new Color(.02f, .15f, .26f) * rightWash;
                c += new Color(.09f, .08f, .18f) * coreGlow;
                pixels[y * 512 + x] = new Color(Mathf.Clamp01(c.r + grain), Mathf.Clamp01(c.g + grain), Mathf.Clamp01(c.b + grain));
            }
            backdrop.SetPixels(pixels); backdrop.Apply(false, true);
            fade = new Texture2D(1, 128, TextureFormat.RGBA32, false)
            { name = "Selection dark ink falloff", hideFlags = HideFlags.HideAndDontSave, wrapMode = TextureWrapMode.Clamp };
            var gradient = new Color[128];
            for (int y = 0; y < 128; y++) gradient[y] = new Color(Ink.r, Ink.g, Ink.b, Mathf.Pow(1 - y / 127f, 1.85f) * .97f);
            fade.SetPixels(gradient); fade.Apply(false, true);
        }

        void OnGUI()
        {
            if (!IsOpen || !initialized) return;
            EnsureArt();
            int oldDepth = GUI.depth; GUI.depth = -500;
            var oldMatrix = GUI.matrix; var oldColor = GUI.color;
            GUI.color = Color.white;
            GUI.DrawTexture(new Rect(0, 0, Screen.width, Screen.height), backdrop, ScaleMode.StretchToFill);
            float scale = Mathf.Min(Screen.width / CanvasWidth, Screen.height / CanvasHeight);
            GUI.matrix = Matrix4x4.TRS(new Vector3((Screen.width - CanvasWidth * scale) * .5f, (Screen.height - CanvasHeight * scale) * .5f, 0), Quaternion.identity, new Vector3(scale, scale, 1));
            float entrance = DuelUiArt.EaseOut((Time.unscaledTime - openedAt) / .36f);
            DrawBackdrop();
            if (DuelParticleDirector.Enabled) bgParticles.Draw(.95f);
            var local = GUI.matrix;
            GUI.matrix = local * Matrix4x4.Translate(new Vector3(0, (1 - entrance) * 22, 0));
            if (TitlePage) DrawTitle();
            else if (CharactersPage) DrawCharacters();
            else DrawStages();
            GUI.matrix = local;
            if (!TitlePage) DrawChrome();
            if (DuelParticleDirector.Enabled) fgParticles.Draw(1f);
            GUI.matrix = oldMatrix; GUI.color = oldColor; GUI.depth = oldDepth;
        }

        void DrawTitle()
        {
            GlowHeadline(new Rect(260, 305, 1400, 250), "DOLL // FIGHT", 176, Paper, Gold, Gold, 8f, .46f, TextAnchor.MiddleCenter);
            var start = new Rect(780, 612, 360, 80);
            DrawButton(start, "开始游戏   /   START", Gold, true);
            if (Hit(start)) ConfirmSelection();
            Text(new Rect(780, 710, 360, 42), "Enter / Space", 24, Paper, technical, TextAnchor.MiddleCenter);
        }

        void DrawBackdrop()
        {
            float now = Time.unscaledTime;
            // Subtle screentone corners & soft radial focus rays
            DuelUiArt.Tiled(new Rect(-60, -40, 700, 400), DuelUiArt.Halftone, DuelUiArt.WithAlpha(Pink, .055f), 170f, new Vector2(now * .010f, 0));
            DuelUiArt.Tiled(new Rect(1280, 680, 700, 440), DuelUiArt.Halftone, DuelUiArt.WithAlpha(Cyan, .055f), 170f, new Vector2(-now * .010f, 0));
            DuelUiArt.Rotated(new Rect(220, -200, 1480, 1480), DuelUiArt.SpeedLines, new Color(.88f, .92f, 1f, page == 0 ? .068f : .045f), now * 1.1f);

            // Soft atmospheric center-top nebula light behind VS & roster
            DuelUiArt.Draw(new Rect(520, -60, 880, 560), DuelUiArt.Glow, new Color(.48f, .42f, .86f, .16f));

            // Giant translucent background editorial watermark (SELECT / ARENA / DOLLFIGHT)
            Text(new Rect(-60, 252, 2040, 520), TitlePage ? "DOLLFIGHT" : CharactersPage ? "SELECT" : "ARENA",
                460, new Color(.52f, .58f, .88f, CharactersPage ? .115f : .075f), display, TextAnchor.MiddleCenter);

            // Soft side faction ambient glows (no harsh flat diagonal blocks)
            DuelUiArt.Draw(new Rect(-140, 210, 920, 760), DuelUiArt.Glow, DuelUiArt.WithAlpha(Pink, .16f));
            DuelUiArt.Draw(new Rect(1140, 210, 920, 760), DuelUiArt.Glow, DuelUiArt.WithAlpha(Cyan, .16f));
        }

        void DrawChrome()
        {
            // Top HUD divider hairline + glowing left/right mechanical accent bars & scale ticks
            DuelUiArt.Fill(new Rect(52, 82, 1816, 1.5f), new Color(.72f, .78f, .98f, .24f));
            DuelUiArt.Draw(new Rect(36, 70, 320, 24), DuelUiArt.Glow, DuelUiArt.WithAlpha(Gold, .28f));
            DuelUiArt.SkewFill(new Rect(52, 79, 176, 4.5f), Gold, 10f);
            DuelUiArt.SkewFill(new Rect(236, 79, 32, 4.5f), Color.Lerp(Gold, Pink, .55f), 10f);
            DuelUiArt.SkewFill(new Rect(276, 80, 14, 3.5f), Pink, 10f);
            DuelUiArt.SkewFill(new Rect(298, 80, 10, 3.5f), DuelUiArt.WithAlpha(Pink, .7f), 10f);

            DuelUiArt.Draw(new Rect(1564, 70, 320, 24), DuelUiArt.Glow, DuelUiArt.WithAlpha(Cyan, .28f));
            DuelUiArt.SkewFill(new Rect(1764, 79, 104, 4.5f), Cyan, -10f);
            DuelUiArt.SkewFill(new Rect(1724, 79, 30, 4.5f), DuelUiArt.P2Ice, -10f);
            DuelUiArt.SkewFill(new Rect(1700, 80, 14, 3.5f), DuelUiArt.WithAlpha(Cyan, .75f), -10f);
            DuelUiArt.SkewFill(new Rect(1682, 80, 10, 3.5f), DuelUiArt.WithAlpha(Cyan, .55f), -10f);

            // Top-left brand logo with glowing gradient lettering
            DuelUiArt.Draw(new Rect(42, 16, 62, 62), DuelUiArt.Glow, DuelUiArt.WithAlpha(Gold, .42f));
            DuelUiArt.Draw(new Rect(56, 30, 34, 34), DuelUiArt.Sparkle, DuelUiArt.AnimeGoldHot);
            GlowHeadline(new Rect(96, 18, 440, 54), "DOLL // FIGHT", 40, Paper, new Color(1f, .82f, .44f), Gold, 4.2f, .38f, TextAnchor.MiddleLeft);

            // Top-right frosted-glass chamfered mode status pill
            string mode = demo.LiveMode
                ? (demo.LiveSingleCamera ? "RGB-D CAMERA   ·   SOLO PRACTICE" : "RGB-D DUAL CAMERA   ·   LIVE VERSUS")
                : "MOTION REHEARSAL   ·   2P VERSUS";
            Color modeAccent = demo.LiveMode ? Cyan : Gold;
            var modeRect = new Rect(1366, 20, 502, 46);
            DuelUiArt.HudPanel(modeRect, new Color(.045f, .065f, .14f, .76f), modeAccent, .54f, 22f, true, .12f);
            Text(new Rect(modeRect.x + 18, modeRect.y, modeRect.width - 36, modeRect.height), mode, 20,
                demo.LiveMode ? DuelUiArt.P2Ice : Paper, technical, TextAnchor.MiddleCenter);

            // Grand glowing gradient main title (no heavy solid black outline)
            Color titleBottom = page == 0 ? new Color(1f, .64f, .34f) : Cyan;
            Color titleGlow = page == 0 ? new Color(1f, .62f, .24f) : Cyan;
            GlowHeadline(new Rect(58, 98, 1440, 134), page == 0 ? "CHARACTER SELECT" : "STAGE SELECT", 108,
                Paper, titleBottom, titleGlow, 6.5f, .42f, TextAnchor.MiddleLeft);

            // Top-right glowing frosted step badge
            var stepRect = new Rect(1676, 122, 192, 56);
            DuelUiArt.SkewGlowPanel(stepRect, new Color(.065f, .055f, .135f, .78f), Gold, -14f, .52f, 2f, true);
            Text(new Rect(stepRect.x + 8, stepRect.y, stepRect.width - 16, stepRect.height),
                page == 0 ? "STEP  01 / 02" : "STEP  02 / 02", 25, DuelUiArt.AnimeGoldHot, technical, TextAnchor.MiddleCenter);

            // Clean bottom hairline & centered visual keycap bar (no decorative noise)
            DuelUiArt.Fill(new Rect(52, 1012, 1816, 1.5f), new Color(.70f, .76f, .96f, .22f));
            DrawFooterKeycaps();
        }

        void DrawFooterKeycaps()
        {
            const float y = 1028f;
            const float h = 32f;
            const float keyGap = 5f;
            const float groupGap = 10f;

            if (page == 0)
            {
                // [W][A][S][D] / [↑][↓][←][→] 选择  ·  [F] / [↵] 确认  ·  [Tab] 切换玩家  ·  [Esc] 返回
                float wWasd = 32f * 4 + keyGap * 3;
                float wSlash = 22f;
                float wArrows = 32f * 4 + keyGap * 3;
                float wSelect = 52f;
                float wDot = 30f;
                float wF = 32f;
                float wRet = 38f;
                float wConfirm = 52f;
                float wTab = 54f;
                float wSwitch = 92f;
                float wEsc = 52f;
                float wBack = 52f;
                float total = wWasd + wSlash + wArrows + groupGap + wSelect + wDot
                    + wF + wSlash + wRet + groupGap + wConfirm + wDot
                    + wTab + groupGap + wSwitch + wDot
                    + wEsc + groupGap + wBack;

                float x = (CanvasWidth - total) * .5f;
                Color labelCol = new Color(.84f, .88f, .96f, .94f);
                Color sepCol = new Color(.56f, .62f, .80f, .75f);

                x = DrawKeyGroup(x, y, h, keyGap, "W", "A", "S", "D");
                Text(new Rect(x, y, wSlash, h), "/", 20, sepCol, technical, TextAnchor.MiddleCenter); x += wSlash;
                x = DrawIconKeyGroup(x, y, h, keyGap, DuelUiArt.IconArrowUp, DuelUiArt.IconArrowDown, DuelUiArt.IconArrowLeft, DuelUiArt.IconArrowRight);
                x += groupGap;
                Text(new Rect(x, y, wSelect, h), "选择", 20, labelCol, fallback, TextAnchor.MiddleLeft); x += wSelect;
                Text(new Rect(x, y, wDot, h), "·", 22, sepCol, fallback, TextAnchor.MiddleCenter); x += wDot;

                DuelUiArt.Keycap(new Rect(x, y, wF, h), "F", null, style, technical, 19); x += wF;
                Text(new Rect(x, y, wSlash, h), "/", 20, sepCol, technical, TextAnchor.MiddleCenter); x += wSlash;
                DuelUiArt.Keycap(new Rect(x, y, wRet, h), null, DuelUiArt.IconReturn, style, technical, 19); x += wRet + groupGap;
                Text(new Rect(x, y, wConfirm, h), "确认", 20, labelCol, fallback, TextAnchor.MiddleLeft); x += wConfirm;
                Text(new Rect(x, y, wDot, h), "·", 22, sepCol, fallback, TextAnchor.MiddleCenter); x += wDot;

                DuelUiArt.Keycap(new Rect(x, y, wTab, h), "Tab", null, style, technical, 18); x += wTab + groupGap;
                Text(new Rect(x, y, wSwitch, h), "切换玩家", 20, labelCol, fallback, TextAnchor.MiddleLeft); x += wSwitch;
                Text(new Rect(x, y, wDot, h), "·", 22, sepCol, fallback, TextAnchor.MiddleCenter); x += wDot;

                DuelUiArt.Keycap(new Rect(x, y, wEsc, h), "Esc", null, style, technical, 18); x += wEsc + groupGap;
                Text(new Rect(x, y, wBack, h), "返回", 20, labelCol, fallback, TextAnchor.MiddleLeft);
            }
            else
            {
                // [A][D] / [←][→] 切换舞台  ·  [↵] / [Space] 开始对战  ·  [Esc] 返回角色选择
                float wAd = 32f * 2 + keyGap;
                float wSlash = 22f;
                float wLr = 32f * 2 + keyGap;
                float wStage = 92f;
                float wDot = 30f;
                float wRet = 38f;
                float wSpace = 74f;
                float wFight = 92f;
                float wEsc = 52f;
                float wBack = 132f;
                float total = wAd + wSlash + wLr + groupGap + wStage + wDot
                    + wRet + wSlash + wSpace + groupGap + wFight + wDot
                    + wEsc + groupGap + wBack;

                float x = (CanvasWidth - total) * .5f;
                Color labelCol = new Color(.84f, .88f, .96f, .94f);
                Color sepCol = new Color(.56f, .62f, .80f, .75f);

                x = DrawKeyGroup(x, y, h, keyGap, "A", "D");
                Text(new Rect(x, y, wSlash, h), "/", 20, sepCol, technical, TextAnchor.MiddleCenter); x += wSlash;
                x = DrawIconKeyGroup(x, y, h, keyGap, DuelUiArt.IconArrowLeft, DuelUiArt.IconArrowRight);
                x += groupGap;
                Text(new Rect(x, y, wStage, h), "切换舞台", 20, labelCol, fallback, TextAnchor.MiddleLeft); x += wStage;
                Text(new Rect(x, y, wDot, h), "·", 22, sepCol, fallback, TextAnchor.MiddleCenter); x += wDot;

                DuelUiArt.Keycap(new Rect(x, y, wRet, h), null, DuelUiArt.IconReturn, style, technical, 19); x += wRet;
                Text(new Rect(x, y, wSlash, h), "/", 20, sepCol, technical, TextAnchor.MiddleCenter); x += wSlash;
                DuelUiArt.Keycap(new Rect(x, y, wSpace, h), "Space", null, style, technical, 18); x += wSpace + groupGap;
                Text(new Rect(x, y, wFight, h), "开始对战", 20, labelCol, fallback, TextAnchor.MiddleLeft); x += wFight;
                Text(new Rect(x, y, wDot, h), "·", 22, sepCol, fallback, TextAnchor.MiddleCenter); x += wDot;

                DuelUiArt.Keycap(new Rect(x, y, wEsc, h), "Esc", null, style, technical, 18); x += wEsc + groupGap;
                Text(new Rect(x, y, wBack, h), "返回角色选择", 20, labelCol, fallback, TextAnchor.MiddleLeft);
            }
        }

        float DrawKeyGroup(float x, float y, float h, float gap, params string[] keys)
        {
            for (int i = 0; i < keys.Length; i++)
            {
                DuelUiArt.Keycap(new Rect(x, y, 32f, h), keys[i], null, style, technical, 19);
                x += 32f + (i < keys.Length - 1 ? gap : 0f);
            }
            return x;
        }

        float DrawIconKeyGroup(float x, float y, float h, float gap, params Texture2D[] icons)
        {
            for (int i = 0; i < icons.Length; i++)
            {
                DuelUiArt.Keycap(new Rect(x, y, 32f, h), null, icons[i], style, technical, 19);
                x += 32f + (i < icons.Length - 1 ? gap : 0f);
            }
            return x;
        }

        void DrawCharacters()
        {
            DrawFighter(0);
            DrawFighter(1);

            // Central 3D metallic VS emblem with symmetrical pink/blue energy wings
            float now = Time.unscaledTime;
            float pulse = 1f + .03f * Mathf.Sin(now * 3.6f);
            var vsCenter = new Vector2(960, 266);
            DuelUiArt.Draw(new Rect(vsCenter.x - 190, vsCenter.y - 78, 220, 156), DuelUiArt.Glow, DuelUiArt.WithAlpha(Pink, .28f));
            DuelUiArt.Draw(new Rect(vsCenter.x - 30, vsCenter.y - 78, 220, 156), DuelUiArt.Glow, DuelUiArt.WithAlpha(Cyan, .28f));
            float wingW = 410f * pulse, wingH = 148f * pulse;
            DuelUiArt.Draw(new Rect(vsCenter.x - wingW * .5f, vsCenter.y - wingH * .5f, wingW, wingH), DuelUiArt.VsWings, Color.white);
            DuelUiArt.Draw(new Rect(vsCenter.x - 76, vsCenter.y - 76, 152, 152), DuelUiArt.Glow, new Color(1f, .88f, .48f, .30f));
            GlowHeadline(new Rect(vsCenter.x - 120, vsCenter.y - 54, 240, 108), "VS", 84,
                new Color(1f, .99f, .94f), new Color(.94f, .64f, .18f), Gold, 6f, .46f, TextAnchor.MiddleCenter, true);
            DuelUiArt.Draw(new Rect(vsCenter.x - 42, vsCenter.y - 44, 22, 22), DuelUiArt.Sparkle, DuelUiArt.AnimeGoldHot);
            DuelUiArt.Draw(new Rect(vsCenter.x + 26, vsCenter.y + 16, 18, 18), DuelUiArt.Sparkle, DuelUiArt.P2Ice);

            // Clean glowing Fighter Roster section header
            DuelUiArt.Draw(new Rect(862, 333, 18, 18), DuelUiArt.Sparkle, Gold);
            DuelUiArt.Draw(new Rect(1040, 333, 18, 18), DuelUiArt.Sparkle, Gold);
            Text(new Rect(790, 329, 340, 26), "FIGHTER ROSTER", 20, DuelUiArt.AnimeGoldHot, technical, TextAnchor.MiddleCenter);

            for (int i = 0; i < catalog.Characters.Count; i++)
            {
                var rect = new Rect(789 + i % 2 * 180, 362 + i / 2 * 210, 162, 192);
                DrawRosterCard(rect, i);
            }

            // Active slot selector pills (no redundant gray helper text)
            for (int p = 0; p < 2; p++)
            {
                var rect = new Rect(789 + p * 180, 804, 162, 48);
                var color = p == 0 ? Pink : Cyan;
                bool active = activePlayer == p;
                Color accent = confirmed[p] ? Gold : color;
                Color glass = active
                    ? DuelUiArt.WithAlpha(Color.Lerp(new Color(.08f, .06f, .16f), accent, .34f), .86f)
                    : new Color(.055f, .065f, .145f, .76f);
                DuelUiArt.SkewGlowPanel(rect, glass, accent, p == 0 ? 11f : -11f, active ? .62f : .34f, active ? 2.2f : 1.6f, false);
                string slotLabel = "P" + (p + 1) + (confirmed[p] ? "  READY ★" : "  SELECT");
                Color txtCol = confirmed[p] ? DuelUiArt.AnimeGoldHot : (active ? Paper : DuelUiArt.TeamLight(p));
                Text(rect, slotLabel, 22, txtCol, technical, TextAnchor.MiddleCenter);
                if (Hit(rect)) FocusPlayer(p);
            }

            // Glossy 3D glowing confirm button — concise label, color glow denotes active player
            var buttonRect = new Rect(789, 876, 342, 76);
            DrawButton(buttonRect, "确认选择  →", activePlayer == 0 ? Pink : Cyan, true);
            if (Hit(buttonRect)) ConfirmSelection();
        }

        void DrawFighter(int player)
        {
            var character = catalog.Characters[picks[player]];
            var color = player == 0 ? Pink : Cyan;
            var lightColor = DuelUiArt.TeamLight(player);
            bool left = player == 0;
            float now = Time.unscaledTime;
            float change = DuelUiArt.EaseOut((now - selectionTime[player]) / .28f);
            float offset = (1 - change) * 32 * (left ? -1 : 1);

            // Soft layered concentric neon halos behind the fighter portrait
            var haloCenter = new Vector2(left ? 368 : 1552, 548);
            float haloSize = confirmed[player] ? 640 : 590;
            DuelUiArt.Draw(new Rect(haloCenter.x - haloSize * .66f, haloCenter.y - haloSize * .66f, haloSize * 1.32f, haloSize * 1.32f),
                DuelUiArt.Glow, DuelUiArt.WithAlpha(color, confirmed[player] ? .34f : .24f));
            DuelUiArt.Rotated(new Rect(haloCenter.x - haloSize * .52f, haloCenter.y - haloSize * .52f, haloSize * 1.04f, haloSize * 1.04f),
                DuelUiArt.TechHalo, DuelUiArt.WithAlpha(confirmed[player] ? Gold : color, confirmed[player] ? .62f : .44f),
                now * (left ? 7f : -7f));
            DuelUiArt.Rotated(new Rect(haloCenter.x - haloSize * .36f, haloCenter.y - haloSize * .36f, haloSize * .72f, haloSize * .72f),
                DuelUiArt.Ring, DuelUiArt.WithAlpha(lightColor, .30f), now * (left ? -12f : 12f));

            var portraitRect = new Rect((left ? -6 : 1176) + offset, 224, 750, 825);
            var texture = portraits != null ? portraits.Get(character.id, player) : null;
            if (texture != null)
            {
                GUI.BeginGroup(new Rect(0, 0, CanvasWidth, 1012));
                var celShadow = portraitRect; celShadow.x += left ? -10 : 10; celShadow.y += 4;
                GUI.color = DuelUiArt.WithAlpha(confirmed[player] ? Gold : color, .28f);
                GUI.DrawTexture(celShadow, texture, ScaleMode.ScaleToFit, true);
                var rim = portraitRect; rim.x += left ? 3 : -3; rim.y -= 2;
                GUI.color = new Color(1f, .98f, .96f, .18f);
                GUI.DrawTexture(rim, texture, ScaleMode.ScaleToFit, true);
                GUI.color = Color.white;
                GUI.DrawTexture(portraitRect, texture, ScaleMode.ScaleToFit, true);
                GUI.EndGroup();
            }
            else
            {
                GlowHeadline(new Rect(left ? 130 : 1290, 440, 500, 180), "D // F", 136,
                    DuelUiArt.WithAlpha(lightColor, .55f), DuelUiArt.WithAlpha(color, .35f), color, 6f, .30f, TextAnchor.MiddleCenter);
                string loading = !string.IsNullOrEmpty(PortraitError)
                    ? "角色立绘暂不可用"
                    : "角色模型渲染中  " + (portraits != null ? portraits.LoadedCount : 0) + " / " + catalog.Characters.Count;
                Text(new Rect(left ? 130 : 1290, 625, 500, 40), loading, 22, Muted, fallback, TextAnchor.MiddleCenter);
            }

            // Glowing frosted-glass P1/P2 player header banner
            var slot = new Rect(left ? 54 : 1406, 248, 460, 54);
            DuelUiArt.SkewGlowPanel(slot, new Color(.05f, .055f, .14f, .76f), color, left ? 16f : -16f, .54f, 2f, true);
            Text(new Rect(slot.x + 24, slot.y, slot.width - 48, slot.height),
                left ? "P1   //   PLAYER ONE" : "PLAYER TWO   //   P2", 25, lightColor, technical,
                left ? TextAnchor.MiddleLeft : TextAnchor.MiddleRight);

            if (activePlayer == player && !confirmed[player])
            {
                float blink = .74f + .26f * Mathf.Sin(now * 6.0f);
                var editRect = new Rect(left ? 68 : 1648, 312, 204, 34);
                DuelUiArt.SkewGlowPanel(editRect, DuelUiArt.WithAlpha(color, .22f * blink), DuelUiArt.WithAlpha(color, .85f * blink), left ? 10f : -10f, .32f * blink, 1.4f, false);
                Text(editRect, "▶  正在选择角色", 19, Paper, fallback, TextAnchor.MiddleCenter);
            }
            if (confirmed[player])
            {
                float pop = DuelUiArt.EaseOutBack(Mathf.Clamp01((now - confirmTime[player]) / .26f));
                float w = 178 * Mathf.Lerp(.75f, 1f, pop), h = 40 * Mathf.Lerp(.75f, 1f, pop);
                var readyRect = new Rect(left ? 68 : 1852 - w, 312, w, h);
                DuelUiArt.SkewGlowPanel(readyRect, DuelUiArt.WithAlpha(Gold, .92f), DuelUiArt.AnimeGoldHot, left ? 12f : -12f, .65f, 2f, false);
                Text(readyRect, "★  READY!", 25, Ink, technical, TextAnchor.MiddleCenter);
            }
            if (Hit(new Rect(slot.x, slot.y, slot.width, 106))) FocusPlayer(player);

            // Subtle bottom contrast fade so portrait legs softly blend behind frosted HUD panel
            GUI.color = new Color(1f, 1f, 1f, .46f);
            GUI.DrawTexture(new Rect(left ? 0 : 1170, 815, 750, 197), fade, ScaleMode.StretchToFill, true);
            GUI.color = Color.white;

            // Independent glowing sci-fi HUD container panel
            var panelRect = new Rect(left ? 46 : 1222, 876, 652, 114);
            DuelUiArt.HudPanel(panelRect, new Color(.045f, .058f, .135f, .80f), color, .62f, 26f, true, .12f);
            // Outer-edge glowing vertical energy accent bar
            float edgeBarX = left ? panelRect.x - 1f : panelRect.xMax - 3.5f;
            DuelUiArt.Draw(new Rect(edgeBarX - 10, panelRect.y + 18, 24, panelRect.height - 36), DuelUiArt.Glow, DuelUiArt.WithAlpha(color, .65f));
            DuelUiArt.Fill(new Rect(edgeBarX, panelRect.y + 26, 4.5f, panelRect.height - 52), Color.Lerp(color, Color.white, .45f));

            // Glowing gradient character nameplate perched cleanly along the HUD top edge
            float nameX = left ? 68 : 1242;
            var align = left ? TextAnchor.MiddleLeft : TextAnchor.MiddleRight;
            int fontSize = character.displayName.Length > 11 ? 68 : character.displayName.Length > 8 ? 82 : 96;
            GlowHeadline(new Rect(nameX, 796, 610, 92), character.displayName, fontSize,
                Paper, lightColor, color, 6f, .48f, align);

            // Row 1 inside HUD box: Archetype badge + segmented Stamina & Mobility energy bars + Ultimate
            var profile = character.combatProfile ?? new LiveCombatProfile();
            int effectiveHp = demo.LiveMode && demo.LivePartyMode ? 100 : (profile.hp > 0 ? profile.hp : 100);
            int staminaSegs = StaminaSegments(effectiveHp);
            int mobilitySegs = MobilitySegments(profile.stepMultiplier);
            string archetype = !string.IsNullOrWhiteSpace(profile.archetype) ? profile.archetype : Archetype(character.id);
            string ultimateName = character.ultimate != null ? character.ultimate.displayName : "震地投";
            string trait = PassiveTrait(character);

            const float row1Y = 894f;
            const float row1H = 36f;
            if (left)
            {
                DrawArchetypeBadge(new Rect(70, row1Y + 2, 122, 32), archetype, color, lightColor, 8f);
                DrawStatMeter(206, row1Y, row1H, DuelUiArt.IconHeart, "体力", staminaSegs, color, lightColor);
                DrawStatMeter(362, row1Y, row1H, DuelUiArt.IconBoot, "机动", mobilitySegs, color, lightColor);
                DrawUltimateTag(518, row1Y, row1H, 158, ultimateName, color);
            }
            else
            {
                DrawStatMeter(1246, row1Y, row1H, DuelUiArt.IconHeart, "体力", staminaSegs, color, lightColor);
                DrawStatMeter(1402, row1Y, row1H, DuelUiArt.IconBoot, "机动", mobilitySegs, color, lightColor);
                DrawUltimateTag(1558, row1Y, row1H, 160, ultimateName, color);
                DrawArchetypeBadge(new Rect(1728, row1Y + 2, 122, 32), archetype, color, lightColor, -8f);
            }

            // Inner glass hairline & condensed 4-character trait line
            DuelUiArt.Fill(new Rect(panelRect.x + 24, 939, panelRect.width - 48, 1f), DuelUiArt.WithAlpha(lightColor, .18f));
            Text(new Rect(panelRect.x + 26, 945, panelRect.width - 52, 32), "特性：" + trait,
                19, new Color(.86f, .90f, .98f, .96f), fallback, align);
        }

        void DrawArchetypeBadge(Rect rect, string label, Color accent, Color textColor, float cut)
        {
            DuelUiArt.SkewGlowPanel(rect, DuelUiArt.WithAlpha(Color.Lerp(Ink, accent, .28f), .76f), accent, cut, .30f, 1.4f, false);
            Text(rect, label, 18, textColor, fallback, TextAnchor.MiddleCenter);
        }

        void DrawStatMeter(float x, float y, float h, Texture2D icon, string label, int segments, Color accent, Color highlight)
        {
            DuelUiArt.Draw(new Rect(x - 3, y + (h - 26f) * .5f, 26f, 26f), DuelUiArt.Glow, DuelUiArt.WithAlpha(accent, .38f));
            DuelUiArt.Draw(new Rect(x, y + (h - 20f) * .5f, 20f, 20f), icon, highlight);
            Text(new Rect(x + 23f, y, 42f, h), label, 19, Paper, fallback, TextAnchor.MiddleLeft);
            DuelUiArt.SegmentedBar(new Rect(x + 68f, y + (h - 15f) * .5f, 72f, 15f), segments, 5, accent, highlight);
        }

        void DrawUltimateTag(float x, float y, float h, float w, string ultimateName, Color accent)
        {
            Color iconCol = Color.Lerp(accent, Gold, .32f);
            DuelUiArt.Draw(new Rect(x - 3, y + (h - 26f) * .5f, 26f, 26f), DuelUiArt.Glow, DuelUiArt.WithAlpha(iconCol, .38f));
            DuelUiArt.Draw(new Rect(x, y + (h - 20f) * .5f, 20f, 20f), DuelUiArt.IconFlame, iconCol);
            Text(new Rect(x + 23f, y, w - 23f, h), "奥义：" + ultimateName, 19, Paper, fallback, TextAnchor.MiddleLeft);
        }

        static int StaminaSegments(int hp)
        {
            if (hp >= 120) return 5;
            if (hp >= 110) return 4;
            if (hp >= 98) return 3;
            if (hp >= 85) return 2;
            return 1;
        }

        static int MobilitySegments(float stepMultiplier)
        {
            if (stepMultiplier <= 0f) return 3;
            if (stepMultiplier >= 1.54f) return 5;
            if (stepMultiplier >= 1.43f) return 4;
            if (stepMultiplier >= 1.33f) return 3;
            if (stepMultiplier >= 1.20f) return 2;
            return 1;
        }

        static string PassiveTrait(CharacterDefinition character)
        {
            if (!string.IsNullOrWhiteSpace(character.combatProfile?.trait))
                return character.combatProfile.trait;
            switch (character.id)
            {
                case "tripo-b9e9ce29": return "精准防反";
                case "team": return "霸体抗击";
                case "nozomi": return "强力击退";
                case "mizore": return "连段强化";
                default: return string.IsNullOrWhiteSpace(character.combatProfile?.passive) ? "均衡应对" : character.combatProfile.passive;
            }
        }

        static string Archetype(string id)
        {
            switch (id)
            {
                case "tripo-b9e9ce29": return "均衡反击型";
                case "team": return "重装压制型";
                case "nozomi": return "控距技巧型";
                case "mizore": return "敏捷连击型";
                default: return "全能格斗型";
            }
        }

        void DrawRosterCard(Rect rect, int index)
        {
            bool p1 = picks[0] == index, p2 = picks[1] == index;
            var character = catalog.Characters[index];
            bool hovered = rect.Contains(PointerPosition());
            bool selected = p1 || p2;

            Color accent = p1 ? Pink : p2 ? Cyan : hovered ? new Color(.78f, .84f, 1f, .95f) : new Color(.54f, .60f, .82f, .68f);
            Color glassBody = selected
                ? Color.Lerp(new Color(.07f, .08f, .18f, .86f), accent, .12f)
                : hovered ? new Color(.11f, .125f, .25f, .84f) : new Color(.065f, .078f, .175f, .78f);

            // Chamfered metallic / glowing HUD card frame
            DuelUiArt.HudPanel(rect, glassBody, accent, selected ? .78f : hovered ? .38f : .18f, 18f, selected, selected ? .16f : .10f);

            var texture = portraits != null ? portraits.GetRoster(character.id) : null;
            var imageRect = new Rect(rect.x + 6, rect.y + 6, rect.width - 12, rect.height - 42);
            if (texture != null)
            {
                DuelUiArt.Draw(imageRect, DuelUiArt.Glow, DuelUiArt.WithAlpha(p1 ? Pink : p2 ? Cyan : new Color(.72f, .80f, 1f), selected ? .36f : .12f));
                GUI.DrawTexture(imageRect, texture, ScaleMode.ScaleAndCrop, true);
            }
            else
            {
                GlowHeadline(imageRect, "0" + (index + 1), 68, Paper, Muted, accent, 4f, .25f, TextAnchor.MiddleCenter);
            }

            // Glossy sheen on hover or selected
            if (hovered || selected)
            {
                float sweep = Mathf.Repeat(Time.unscaledTime * .62f + index * .23f, 1.8f) - .35f;
                GUI.BeginGroup(imageRect);
                DuelUiArt.Draw(new Rect(sweep * imageRect.width, 0, 56f, imageRect.height), DuelUiArt.Sheen, new Color(1f, 1f, 1f, .20f));
                GUI.EndGroup();
            }

            // Frosted bottom nameplate inside card
            var nameBand = new Rect(rect.x + 4, rect.yMax - 35, rect.width - 8, 31);
            Box(nameBand, new Color(.035f, .045f, .11f, .88f));
            DuelUiArt.Fill(new Rect(nameBand.x + 4, nameBand.y, nameBand.width - 8, 1.2f), DuelUiArt.WithAlpha(accent, selected ? .82f : .38f));
            Text(new Rect(rect.x + 6, rect.yMax - 35, rect.width - 12, 31), character.displayName,
                character.displayName.Length > 10 ? 16 : character.displayName.Length > 8 ? 18 : 21,
                selected ? Paper : new Color(.84f, .88f, .96f, .92f), technical, TextAnchor.MiddleCenter);

            // Dual-pick inner cyan glow line when both P1 & P2 pick the same fighter
            if (p1 && p2)
                DuelUiArt.HudPanel(new Rect(rect.x + 5, rect.y + 5, rect.width - 10, rect.height - 10), Color.clear, Cyan, .45f, 14f, false, 0f);

            // Luminous chamfered P1 / P2 corner badge tags
            if (p1) Tag(new Rect(rect.x - 4, rect.y - 10, 52, 26), "P1", Pink, 8f);
            if (p2) Tag(new Rect(rect.xMax - 48, rect.y - 10, 52, 26), "P2", Cyan, -8f);
            if (Hit(rect)) SelectCharacter(activePlayer, character.id);
        }

        void DrawStages()
        {
            var stage = StageCatalog.All[stageIndex];
            float now = Time.unscaledTime;
            Text(new Rect(68, 242, 720, 38), "✦  选择决战舞台   /   SELECT BATTLE ARENA", 22, Gold, fallback);

            var hero = new Rect(68, 294, 1244, 502);
            Box(new Rect(hero.x + 7, hero.y + 7, hero.width, hero.height), new Color(0f, 0f, 0f, .45f));
            Texture image = StageImage(stage);
            float reveal = DuelUiArt.EaseOut((now - stageChangedAt) / .30f);
            Box(hero, new Color(.08f, .06f, .15f));
            if (image != null)
            {
                GUI.color = new Color(1, 1, 1, .68f + reveal * .32f);
                GUI.DrawTexture(hero, image, ScaleMode.ScaleAndCrop, true);
                GUI.color = Color.white;
            }
            else
            {
                DuelUiArt.DrawStageArtwork(hero, stage.id, now);
            }

            GUI.DrawTexture(new Rect(hero.x, hero.y + hero.height * .36f, hero.width, hero.height * .64f), fade, ScaleMode.StretchToFill, true);
            DuelUiArt.Tiled(new Rect(hero.x, hero.yMax - 120, hero.width, 120), DuelUiArt.Halftone, DuelUiArt.WithAlpha(Gold, .08f), 130f);
            Frame(hero, new Color(.72f, .64f, .92f, .55f), 2f);
            DuelUiArt.CornerBrackets(new Rect(hero.x - 5, hero.y - 5, hero.width + 10, hero.height + 10), Gold, 28f, 3f);

            Tag(new Rect(hero.x + 24, hero.y + 22, 214, 36), "STAGE  //  0" + (stageIndex + 1), Gold, 10f);
            Headline(new Rect(hero.x + 30, hero.yMax - 118, hero.width - 60, 82), stage.displayName, 68, Paper, Gold, 3.2f);
            Text(new Rect(hero.x + 34, hero.yMax - 44, 520, 32), stage.subtitle + "   ·   " + StageAtmosphereNote(stage.id), 20, DuelUiArt.P2Ice, fallback);
            DuelUiArt.SkewFill(new Rect(hero.x, hero.yMax - 4, hero.width, 4), Gold, 6f);

            // Right-side stage dossier & matchup card
            Headline(new Rect(1366, 278, 220, 150), "0" + (stageIndex + 1), 138, DuelUiArt.WithAlpha(Gold, .92f), new Color(1f, .58f, .30f, .85f), 3.4f);
            string stageName = stage.displayName.Replace(" ", "\n");
            Headline(new Rect(1372, 428, 480, 172), stageName, 70, Paper, DuelUiArt.P2Ice, 3f, TextAnchor.UpperLeft);
            Text(new Rect(1376, 608, 470, 36), stage.subtitle, 25, Gold, fallback);

            var fight = new Rect(1372, 668, 480, 82);
            DrawButton(fight, "开始对战   /   FIGHT  →", Gold, true);
            if (Hit(fight)) ConfirmSelection();

            // Confirmed P1 vs P2 fighter cards on bottom right
            for (int p = 0; p < 2; p++)
            {
                Color color = p == 0 ? Pink : Cyan;
                var card = new Rect(1372, 778 + p * 106, 480, 92);
                DuelUiArt.SkewPanel(card, new Color(.075f, .058f, .14f, .94f), color, p == 0 ? 12f : -12f, 2f, new Vector2(3, 3), .07f);
                var face = portraits != null ? portraits.GetRoster(catalog.Characters[picks[p]].id) : null;
                if (face != null)
                {
                    var faceRect = new Rect(card.x + 14, card.y + 8, 76, 76);
                    Box(faceRect, new Color(.12f, .10f, .22f));
                    GUI.DrawTexture(faceRect, face, ScaleMode.ScaleAndCrop, true);
                    Frame(faceRect, color, 1.5f);
                }
                Text(new Rect(card.x + 104, card.y + 10, 90, 34), "P" + (p + 1) + "  ★", 24, color, technical);
                Text(new Rect(card.x + 104, card.y + 38, 356, 44), catalog.Characters[picks[p]].displayName, 34, Paper, display);
            }

            const float cardGap = 12;
            float cardWidth = (hero.width - cardGap * (StageCatalog.All.Count - 1)) / StageCatalog.All.Count;
            for (int i = 0; i < StageCatalog.All.Count; i++)
                DrawStageCard(new Rect(hero.x + i * (cardWidth + cardGap), 826, cardWidth, 162), i);
        }

        static string StageAtmosphereNote(string id)
        {
            switch (id)
            {
                case "cloud": return "山巅星仪 · 支持推落规则";
                case "saint-maurice": return "铸钟长廊 · 烛光与花窗";
                case "dohyo": return "木台与结绳 · 临港擂台";
                case "orrery": return "悬钟与齿轮 · 石砌星盘";
                default: return "雨夜船坞 · 货港吊机";
            }
        }

        void DrawStageCard(Rect rect, int index)
        {
            bool selected = stageIndex == index;
            bool hovered = rect.Contains(PointerPosition());
            var stage = StageCatalog.All[index];
            var image = StageImage(stage);

            if (selected || hovered)
                Box(new Rect(rect.x + 5, rect.y + 5, rect.width, rect.height), DuelUiArt.WithAlpha(selected ? Gold : Paper, .32f));

            Box(rect, new Color(.09f, .07f, .16f));
            if (image != null)
            {
                GUI.color = selected ? Color.white : new Color(.74f, .70f, .82f);
                GUI.DrawTexture(rect, image, ScaleMode.ScaleAndCrop, true);
                GUI.color = Color.white;
            }
            else
            {
                DuelUiArt.DrawStageArtwork(rect, stage.id, Time.unscaledTime * (selected ? 1f : .35f));
            }
            GUI.DrawTexture(rect, fade, ScaleMode.StretchToFill, true);
            Frame(rect, selected ? Gold : hovered ? Paper : new Color(.44f, .35f, .58f), selected ? 3.5f : 1.5f);
            Headline(new Rect(rect.x + 16, rect.y + 6, 84, 48), "0" + (index + 1), 38, selected ? Gold : Paper, selected ? Paper : Muted, 2f);
            Text(new Rect(rect.x + 18, rect.yMax - 64, rect.width - 36, 38), stage.displayName, 25, Paper, display);
            Text(new Rect(rect.x + 18, rect.yMax - 30, rect.width - 36, 24), stage.subtitle, 16, selected ? Gold : Muted, fallback);
            if (selected) Tag(new Rect(rect.xMax - 126, rect.y + 12, 112, 28), "★ SELECTED", Gold, -8f);
            if (!startingMatch && Hit(rect)) SelectStage(stage.id);
        }

        Texture StageImage(StageDefinition stage)
        {
            if (!stageImages.TryGetValue(stage.id, out var image) || image == null)
            {
                image = Resources.Load<Texture2D>(stage.previewResource);
                if (image != null) stageImages[stage.id] = image;
            }
            return image;
        }

        void DrawButton(Rect rect, string text, Color color, bool chinese)
        {
            bool hover = rect.Contains(PointerPosition());
            float lift = hover ? -2f : 0f;
            var drawRect = new Rect(rect.x, rect.y + lift, rect.width, rect.height);
            DuelUiArt.GlossyActionButton(drawRect, color, 14f, hover, Time.unscaledTime);
            bool lightSurface = color.r > .85f && color.g > .70f;
            Color textColor = lightSurface ? Ink : Paper;
            if (!lightSurface)
                Text(new Rect(drawRect.x + 12, drawRect.y + 2f, drawRect.width - 24, drawRect.height), text,
                    chinese ? 28 : 42, new Color(.08f, .02f, .12f, .62f), chinese ? fallback : display, TextAnchor.MiddleCenter, true);
            Text(new Rect(drawRect.x + 12, drawRect.y, drawRect.width - 24, drawRect.height), text,
                chinese ? 28 : 42, textColor, chinese ? fallback : display, TextAnchor.MiddleCenter, true);
        }

        void Tag(Rect rect, string text, Color color, float cut = 8f)
        {
            DuelUiArt.Draw(new Rect(rect.x - 10, rect.y - 8, rect.width + 20, rect.height + 16), DuelUiArt.Glow, DuelUiArt.WithAlpha(color, .55f));
            DuelUiArt.SkewFill(new Rect(rect.x + 2, rect.y + 3, rect.width, rect.height), new Color(0, 0, 0, .48f), cut);
            DuelUiArt.SkewFill(rect, color, cut);
            DuelUiArt.SkewFill(new Rect(rect.x + 1, rect.y + 1, rect.width - 2, rect.height * .38f), new Color(1f, 1f, 1f, .24f), cut);
            Text(rect, text, 19, Ink, technical, TextAnchor.MiddleCenter, true);
        }

        void GlowHeadline(Rect rect, string text, int size, Color top, Color bottom, Color glow,
            float glowRadius = 5.5f, float glowAlpha = .42f, TextAnchor alignment = TextAnchor.MiddleLeft, bool metallicBevel = false)
        {
            style.font = display;
            style.fontSize = size;
            style.fontStyle = FontStyle.Normal;
            style.alignment = alignment;
            DuelUiArt.GlowGradientLettering(rect, text, style, top, bottom, glow, glowRadius, glowAlpha, metallicBevel);
        }

        void Headline(Rect rect, string text, int size, Color top, Color bottom, float outline = 3f,
            TextAnchor alignment = TextAnchor.MiddleLeft, Color? shadow = null)
        {
            style.font = display;
            style.fontSize = size;
            style.fontStyle = FontStyle.Normal;
            style.alignment = alignment;
            DuelUiArt.Lettering(rect, text, style, top, Ink, outline, bottom,
                shadow ?? new Color(0f, 0f, 0f, .7f), new Vector2(outline + 2f, outline + 2.5f));
        }

        void Text(Rect rect, string text, int size, Color color, Font font, TextAnchor alignment = TextAnchor.MiddleLeft, bool bold = false)
        {
            style.font = font;
            style.fontSize = size;
            style.fontStyle = bold && font == fallback ? FontStyle.Bold : FontStyle.Normal;
            style.alignment = alignment;
            style.normal.textColor = color;
            GUI.Label(rect, text ?? "", style);
        }

        static void Box(Rect rect, Color color)
        {
            Color old = GUI.color;
            GUI.color = old * color;
            GUI.DrawTexture(rect, Texture2D.whiteTexture);
            GUI.color = old;
        }

        static void Frame(Rect rect, Color color, float width) => DuelUiArt.Frame(rect, color, width);

        static bool Hit(Rect rect)
        {
            var current = Event.current;
            if (current.type != EventType.MouseDown || current.button != 0 || !rect.Contains(PointerPosition())) return false;
            current.Use();
            return true;
        }

        static Vector2 PointerPosition()
        {
            var pointer = Input.mousePosition;
            return GUI.matrix.inverse.MultiplyPoint3x4(new Vector3(pointer.x, Screen.height - pointer.y, 0));
        }

        void OnDestroy()
        {
            if (portraits != null) Destroy(portraits);
            if (fallback != null) Destroy(fallback);
            if (backdrop != null) Destroy(backdrop);
            if (fade != null) Destroy(fade);
        }
    }
}
