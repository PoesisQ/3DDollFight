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
                Vector2 cardCenter = new Vector2(796 + (idx % 2) * 176 + 80, 358 + (idx / 2) * 204 + 93);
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
                float grain = ((float)random.NextDouble() - .5f) * .012f;
                float cloud = Mathf.PerlinNoise(u * 4.2f, v * 3.4f);
                float leftWash = Mathf.Pow(Mathf.Clamp01(1f - Vector2.Distance(new Vector2(u, v), new Vector2(.16f, .46f)) * 1.35f), 2f);
                float rightWash = Mathf.Pow(Mathf.Clamp01(1f - Vector2.Distance(new Vector2(u, v), new Vector2(.84f, .46f)) * 1.35f), 2f);
                float coreGlow = Mathf.Pow(Mathf.Clamp01(1f - Vector2.Distance(new Vector2(u, v), new Vector2(.50f, .54f)) * 1.4f), 2.2f);
                Color c = new Color(.036f + cloud * .022f, .030f + cloud * .020f, .072f + v * .038f + cloud * .035f);
                c += new Color(.22f, .03f, .11f) * leftWash;
                c += new Color(.02f, .14f, .24f) * rightWash;
                c += new Color(.08f, .06f, .13f) * coreGlow;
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
            Headline(new Rect(260, 305, 1400, 250), "DOLL // FIGHT", 176, Paper, Gold, 5f, TextAnchor.MiddleCenter);
            var start = new Rect(780, 612, 360, 80);
            DrawButton(start, "开始游戏   /   START", Gold, true);
            if (Hit(start)) ConfirmSelection();
            Text(new Rect(780, 710, 360, 42), "Enter / Space", 24, Paper, technical, TextAnchor.MiddleCenter);
        }

        void DrawBackdrop()
        {
            float now = Time.unscaledTime;
            // Subtle manga screentone fields & radial focus lines
            DuelUiArt.Tiled(new Rect(-60, -40, 740, 420), DuelUiArt.Halftone, DuelUiArt.WithAlpha(Pink, .085f), 170f, new Vector2(now * .012f, 0));
            DuelUiArt.Tiled(new Rect(1240, 680, 740, 440), DuelUiArt.Halftone, DuelUiArt.WithAlpha(Cyan, .085f), 170f, new Vector2(-now * .012f, 0));
            DuelUiArt.Rotated(new Rect(260, -160, 1400, 1400), DuelUiArt.SpeedLines, new Color(1f, .94f, .86f, page == 0 ? .075f : .05f), now * 1.4f);

            // Large anime editorial watermark
            Text(new Rect(-40, 265, 2000, 460), TitlePage ? "DOLLFIGHT" : CharactersPage ? "SELECT" : "ARENA", 430, new Color(.62f, .54f, .86f, .065f), display, TextAnchor.MiddleCenter);

            // Sweeping dual-team slash ribbons behind the fighters
            Slash(new Rect(-130, 355, 890, 185), -17, new Color(.42f, .05f, .24f, .52f));
            Slash(new Rect(1160, 360, 890, 185), -17, new Color(.05f, .24f, .44f, .54f));
            Slash(new Rect(-110, 542, 840, 6), -17, DuelUiArt.WithAlpha(Pink, .62f));
            Slash(new Rect(1190, 552, 840, 6), -17, DuelUiArt.WithAlpha(Cyan, .62f));
            Slash(new Rect(-100, 760, 820, 10), -17, DuelUiArt.WithAlpha(Gold, .28f));
            Slash(new Rect(1200, 775, 840, 10), -17, DuelUiArt.WithAlpha(Gold, .28f));
        }

        void DrawChrome()
        {
            // Top bar with anime diamond emblem & crisp divider
            DuelUiArt.Fill(new Rect(60, 84, 1800, 1.5f), new Color(.75f, .70f, .92f, .28f));
            DuelUiArt.SkewFill(new Rect(60, 83, 220, 3.5f), Pink, 8f);
            DuelUiArt.SkewFill(new Rect(1640, 83, 220, 3.5f), Cyan, -8f);

            DuelUiArt.Draw(new Rect(58, 30, 32, 32), DuelUiArt.Sparkle, Gold);
            Headline(new Rect(96, 20, 480, 54), "DOLL // FIGHT", 40, Paper, Gold, 2.2f);

            string mode = demo.LiveMode
                ? (demo.LiveSingleCamera ? "RGB-D CAMERA   ·   SOLO PRACTICE" : "RGB-D DUAL CAMERA   ·   LIVE VERSUS")
                : "MOTION REHEARSAL   ·   2P VERSUS";
            DuelUiArt.SkewPanel(new Rect(1365, 23, 495, 42), new Color(.07f, .055f, .13f, .92f), demo.LiveMode ? Cyan : Gold, -12f, 1.5f, new Vector2(3, 3), .06f);
            Text(new Rect(1382, 24, 462, 40), mode, 21, Paper, technical, TextAnchor.MiddleCenter);

            // Grand anime page title with two-tone fill & ink outline
            Headline(new Rect(64, 100, 1480, 134), page == 0 ? "CHARACTER SELECT" : "STAGE SELECT", 108,
                Paper, page == 0 ? new Color(1f, .86f, .64f) : DuelUiArt.P2Ice, 4.2f, TextAnchor.MiddleLeft, new Color(.18f, .06f, .28f, .85f));

            // Step badge on top right
            DuelUiArt.SkewPanel(new Rect(1686, 126, 174, 58), new Color(.08f, .06f, .15f, .94f), Gold, -14f, 2f, new Vector2(4, 4));
            Text(new Rect(1692, 126, 162, 58), page == 0 ? "STEP  01 / 02" : "STEP  02 / 02", 26, Gold, technical, TextAnchor.MiddleCenter);

            // Bottom command ribbon
            DuelUiArt.Fill(new Rect(60, 1014, 1800, 1.5f), new Color(.75f, .70f, .92f, .28f));
            DuelUiArt.SkewFill(new Rect(60, 1013, 160, 3f), Gold, 6f);
            if (page == 0)
            {
                Text(new Rect(64, 1026, 1380, 34), "P1  WASD 选择 / F 确认      ·      P2  方向键 / 小键盘 Enter      ·      Tab  切换玩家      ·      Enter  确认      ·      Esc  返回", 20, Paper, fallback);
                Text(new Rect(1480, 1026, 380, 34), "★  AWAKEN YOUR FIGHTER", 22, Gold, technical, TextAnchor.MiddleRight);
            }
            else
            {
                Text(new Rect(64, 1026, 1380, 34), "A / D  或  ← / →  切换对战舞台      ·      Enter / Space  开始对战      ·      Esc  返回角色选择", 20, Paper, fallback);
                Text(new Rect(1480, 1026, 380, 34), "★  CHOOSE THE BATTLEFIELD", 22, Gold, technical, TextAnchor.MiddleRight);
            }
        }

        void DrawCharacters()
        {
            DrawFighter(0);
            DrawFighter(1);

            // Central anime VS emblem
            float now = Time.unscaledTime;
            float pulse = 1f + .04f * Mathf.Sin(now * 4.2f);
            var vsCenter = new Vector2(960, 274);
            DuelUiArt.Draw(new Rect(vsCenter.x - 95, vsCenter.y - 95, 190, 190), DuelUiArt.Glow, new Color(1f, .78f, .32f, .32f));
            DuelUiArt.Rotated(new Rect(vsCenter.x - 68 * pulse, vsCenter.y - 68 * pulse, 136 * pulse, 136 * pulse), DuelUiArt.Burst, new Color(.14f, .06f, .22f, .95f), now * 12f);
            DuelUiArt.Rotated(new Rect(vsCenter.x - 62 * pulse, vsCenter.y - 62 * pulse, 124 * pulse, 124 * pulse), DuelUiArt.Burst, DuelUiArt.WithAlpha(Gold, .88f), now * 12f);
            Headline(new Rect(vsCenter.x - 120, vsCenter.y - 54, 240, 108), "VS", 74, Paper, Gold, 3.8f, TextAnchor.MiddleCenter, new Color(.35f, .06f, .22f, .95f));

            // Roster section header
            DuelUiArt.SkewFill(new Rect(790, 326, 340, 24), new Color(.09f, .07f, .17f, .9f), 10f);
            Text(new Rect(790, 325, 340, 26), "✦   FIGHTER ROSTER   ✦", 20, Gold, technical, TextAnchor.MiddleCenter);

            for (int i = 0; i < catalog.Characters.Count; i++)
            {
                var rect = new Rect(792 + i % 2 * 176, 360 + i / 2 * 204, 160, 188);
                DrawRosterCard(rect, i);
            }

            // Active slot selector pills
            Text(new Rect(788, 782, 344, 28), "点击切换当前选角玩家", 18, Muted, fallback, TextAnchor.MiddleCenter);
            for (int p = 0; p < 2; p++)
            {
                var rect = new Rect(792 + p * 176, 816, 160, 54);
                var color = p == 0 ? Pink : Cyan;
                bool active = activePlayer == p;
                DuelUiArt.SkewPanel(rect, active ? color : new Color(.09f, .07f, .16f, .95f),
                    confirmed[p] ? Gold : color, p == 0 ? 10f : -10f, active ? 2.5f : 1.5f, new Vector2(p == 0 ? 3 : -3, 3));
                string slotLabel = "P" + (p + 1) + (confirmed[p] ? "  READY ★" : "  SELECT");
                Text(rect, slotLabel, 23, active ? Ink : (confirmed[p] ? Gold : color), technical, TextAnchor.MiddleCenter);
                if (Hit(rect)) FocusPlayer(p);
            }

            string next = (confirmed[0] || confirmed[1]) && !confirmed[activePlayer]
                ? "确认 P" + (activePlayer + 1) + " 进入选场  →"
                : "确认 P" + (activePlayer + 1) + " 角色   →";
            var buttonRect = new Rect(792, 892, 336, 72);
            DrawButton(buttonRect, next, activePlayer == 0 ? Pink : Cyan, true);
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

            // Rotating arcane anime crest behind the fighter portrait
            var haloCenter = new Vector2(left ? 355 : 1565, 565);
            float haloSize = confirmed[player] ? 610 : 560;
            DuelUiArt.Draw(new Rect(haloCenter.x - haloSize * .58f, haloCenter.y - haloSize * .58f, haloSize * 1.16f, haloSize * 1.16f),
                DuelUiArt.Glow, DuelUiArt.WithAlpha(color, confirmed[player] ? .30f : .20f));
            DuelUiArt.Rotated(new Rect(haloCenter.x - haloSize * .5f, haloCenter.y - haloSize * .5f, haloSize, haloSize),
                DuelUiArt.Ring, DuelUiArt.WithAlpha(confirmed[player] ? Gold : color, confirmed[player] ? .52f : .30f),
                now * (left ? 9f : -9f));
            DuelUiArt.Rotated(new Rect(haloCenter.x - haloSize * .38f, haloCenter.y - haloSize * .38f, haloSize * .76f, haloSize * .76f),
                DuelUiArt.Ring, DuelUiArt.WithAlpha(lightColor, .22f), now * (left ? -14f : 14f));

            var portraitRect = new Rect((left ? -2 : 1172) + offset, 232, 750, 825);
            var texture = portraits != null ? portraits.Get(character.id, player) : null;
            if (texture != null)
            {
                GUI.BeginGroup(new Rect(0, 0, CanvasWidth, 1012));
                // Vivid anime cel offset silhouette + crisp ivory rim cut
                var celShadow = portraitRect; celShadow.x += left ? -12 : 12; celShadow.y += 6;
                GUI.color = DuelUiArt.WithAlpha(confirmed[player] ? Gold : color, .36f);
                GUI.DrawTexture(celShadow, texture, ScaleMode.ScaleToFit, true);
                var rim = portraitRect; rim.x += left ? 3 : -3; rim.y -= 2;
                GUI.color = new Color(1f, .98f, .94f, .22f);
                GUI.DrawTexture(rim, texture, ScaleMode.ScaleToFit, true);
                GUI.color = Color.white;
                GUI.DrawTexture(portraitRect, texture, ScaleMode.ScaleToFit, true);
                GUI.EndGroup();
            }
            else
            {
                Headline(new Rect(left ? 130 : 1290, 440, 500, 180), "D // F", 136, DuelUiArt.WithAlpha(lightColor, .45f), DuelUiArt.WithAlpha(color, .25f), 3f, TextAnchor.MiddleCenter);
                string loading = !string.IsNullOrEmpty(PortraitError)
                    ? "角色立绘暂不可用"
                    : "角色模型渲染中  " + (portraits != null ? portraits.LoadedCount : 0) + " / " + catalog.Characters.Count;
                Text(new Rect(left ? 130 : 1290, 625, 500, 40), loading, 22, Muted, fallback, TextAnchor.MiddleCenter);
            }

            // Sleek slanted P1/P2 player header badge
            var slot = new Rect(left ? 64 : 1416, 250, 440, 56);
            DuelUiArt.SkewPanel(slot, new Color(.06f, .045f, .12f, .90f), color, left ? 16f : -16f, 2.5f, new Vector2(left ? 4 : -4, 4));
            Text(new Rect(slot.x + 22, slot.y, slot.width - 44, slot.height),
                left ? "P1   //   PLAYER ONE" : "PLAYER TWO   //   P2", 26, lightColor, technical,
                left ? TextAnchor.MiddleLeft : TextAnchor.MiddleRight);

            if (activePlayer == player && !confirmed[player])
            {
                float blink = .72f + .28f * Mathf.Sin(now * 6.5f);
                var editRect = new Rect(left ? 68 : 1648, 316, 200, 34);
                DuelUiArt.SkewFill(editRect, DuelUiArt.WithAlpha(color, .24f * blink), left ? 10f : -10f);
                DuelUiArt.SkewFill(new Rect(editRect.x, editRect.yMax - 2.5f, editRect.width, 2.5f), DuelUiArt.WithAlpha(color, blink), left ? 10f : -10f);
                Text(editRect, "▶  正在选择角色", 19, Paper, fallback, TextAnchor.MiddleCenter);
            }
            if (confirmed[player])
            {
                float pop = DuelUiArt.EaseOutBack(Mathf.Clamp01((now - confirmTime[player]) / .26f));
                float w = 176 * Mathf.Lerp(.75f, 1f, pop), h = 42 * Mathf.Lerp(.75f, 1f, pop);
                var readyRect = new Rect(left ? 68 : 1852 - w, 315, w, h);
                DuelUiArt.SkewPanel(readyRect, Gold, Paper, left ? 12f : -12f, 2f, new Vector2(left ? 4 : -4, 4), 0f);
                Text(readyRect, "★  READY!", 26, Ink, technical, TextAnchor.MiddleCenter);
            }
            if (Hit(new Rect(slot.x, slot.y, slot.width, 106))) FocusPlayer(player);

            // Bottom ink falloff & anime character nameplate
            GUI.color = Color.white;
            GUI.DrawTexture(new Rect(left ? 0 : 1170, 735, 750, 277), fade, ScaleMode.StretchToFill, true);
            float nameX = left ? 66 : 1185;
            var align = left ? TextAnchor.MiddleLeft : TextAnchor.MiddleRight;
            int fontSize = character.displayName.Length > 9 ? 82 : 106;
            Headline(new Rect(nameX, 804, 665, 124), character.displayName, fontSize,
                Paper, lightColor, 4.0f, align, DuelUiArt.TeamDeep(player));

            if (demo.LiveMode)
            {
                var profile = character.combatProfile;
                float badgeW = 158f;
                var archRect = new Rect(left ? nameX : nameX + 665 - badgeW, 926, badgeW, 32);
                DuelUiArt.SkewPanel(archRect, DuelUiArt.WithAlpha(color, .22f), color, left ? 10f : -10f, 1.5f, Vector2.zero, 0f);
                Text(archRect, profile.archetype, 18, lightColor, fallback, TextAnchor.MiddleCenter);

                string stats = $"HP {(!demo.LivePartyMode ? profile.hp : 100)}   ·   步法 {profile.stepMultiplier:0.00}×   ·   奥义 {character.ultimate.displayName}";
                Text(new Rect(left ? nameX + badgeW + 16 : nameX, 926, 665 - badgeW - 16, 32), stats, 22, Gold, fallback, align);
                Text(new Rect(nameX, 962, 665, 28), profile.passive, 18, Paper, fallback, align);
            }
            else
            {
                Text(new Rect(nameX, 938, 665, 36), $"NO. 0{picks[player] + 1}    //    {Archetype(character.id)}", 25, lightColor, technical, align);
            }
            DuelUiArt.SkewFill(new Rect(left ? 66 : 1466, 994, 385, 5), color, left ? 10f : -10f);
            DuelUiArt.Draw(new Rect(left ? 444 : 1448, 985, 22, 22), DuelUiArt.Sparkle, Gold);
        }

        static string Archetype(string id)
        {
            switch (id)
            {
                case "tripo-b9e9ce29": return "WILD CARD";
                case "team": return "THE CHALLENGER";
                case "nozomi": return "ASTRAL LANCER";
                case "mizore": return "BLADE DANCER";
                default: return "FIGHTER";
            }
        }

        void DrawRosterCard(Rect rect, int index)
        {
            bool p1 = picks[0] == index, p2 = picks[1] == index;
            var character = catalog.Characters[index];
            bool hovered = rect.Contains(PointerPosition());
            Color border = p1 ? Pink : p2 ? Cyan : hovered ? Paper : new Color(.44f, .36f, .60f, .85f);

            // Hard colored offset shadow on selected or hovered cards
            if (p1 || p2 || hovered)
                Box(new Rect(rect.x + 5, rect.y + 5, rect.width, rect.height), DuelUiArt.WithAlpha(p1 ? Pink : p2 ? Cyan : Gold, .36f));

            Box(rect, hovered ? new Color(.18f, .13f, .29f) : new Color(.09f, .07f, .16f));
            DuelUiArt.Tiled(rect, DuelUiArt.Halftone, DuelUiArt.WithAlpha(border, .10f), 96f);

            var texture = portraits != null ? portraits.GetRoster(character.id) : null;
            var imageRect = new Rect(rect.x + 4, rect.y + 4, rect.width - 8, rect.height - 36);
            if (texture != null)
            {
                DuelUiArt.Draw(imageRect, DuelUiArt.Glow, DuelUiArt.WithAlpha(p1 ? Pink : p2 ? Cyan : Paper, p1 || p2 ? .28f : .08f));
                GUI.DrawTexture(imageRect, texture, ScaleMode.ScaleAndCrop, true);
            }
            else
            {
                Headline(imageRect, "0" + (index + 1), 72, Paper, Muted, 2.5f, TextAnchor.MiddleCenter);
            }

            // Glossy sheen on hover/selected (no matrix shear inside BeginGroup)
            if (hovered || p1 || p2)
            {
                float sweep = Mathf.Repeat(Time.unscaledTime * .65f + index * .23f, 1.6f) - .3f;
                GUI.BeginGroup(imageRect);
                DuelUiArt.Draw(new Rect(sweep * imageRect.width, 0, 56f, imageRect.height), DuelUiArt.Sheen, new Color(1f, 1f, 1f, .18f));
                GUI.EndGroup();
            }

            Box(new Rect(rect.x, rect.yMax - 34, rect.width, 34), new Color(.045f, .032f, .088f, .96f));
            DuelUiArt.Fill(new Rect(rect.x, rect.yMax - 34, rect.width, 1.5f), DuelUiArt.WithAlpha(border, .7f));
            Text(new Rect(rect.x + 6, rect.yMax - 34, rect.width - 12, 34), character.displayName,
                character.displayName.Length > 9 ? 18 : 22, p1 || p2 ? Gold : Paper, technical, TextAnchor.MiddleCenter);

            Frame(rect, border, p1 || p2 ? 3.5f : 1.5f);
            if (p1 && p2) Frame(new Rect(rect.x + 5, rect.y + 5, rect.width - 10, rect.height - 10), Cyan, 3f);
            if (p1) Tag(new Rect(rect.x - 4, rect.y - 11, 54, 28), "P1", Pink, 8f);
            if (p2) Tag(new Rect(rect.xMax - 50, rect.y - 11, 54, 28), "P2", Cyan, -8f);
            if (p1 || p2) DuelUiArt.Draw(new Rect(rect.xMax - 22, rect.yMax - 52, 18, 18), DuelUiArt.Sparkle, Gold);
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
            DuelUiArt.SkewFill(new Rect(rect.x + 7, rect.y + 7, rect.width, rect.height), new Color(0, 0, 0, .52f), 14f);
            Color fill = hover ? Color.Lerp(color, Color.white, .26f) : color;
            DuelUiArt.SkewFill(drawRect, fill, 14f);
            // Animated glossy anime sheen bar (no matrix shear inside BeginGroup)
            float sweep = Mathf.Repeat(Time.unscaledTime * .75f, 1.8f) - .4f;
            GUI.BeginGroup(drawRect);
            DuelUiArt.Draw(new Rect(sweep * drawRect.width, 0, 84f, drawRect.height), DuelUiArt.Sheen, new Color(1f, 1f, 1f, hover ? .40f : .24f));
            GUI.EndGroup();
            DuelUiArt.SkewFill(new Rect(drawRect.x + 10, drawRect.y + 8, 5, drawRect.height - 16), Ink, 14f);
            Text(new Rect(drawRect.x + 20, drawRect.y, drawRect.width - 36, drawRect.height), text,
                chinese ? 27 : 42, Ink, chinese ? fallback : display, TextAnchor.MiddleCenter, true);
        }

        void Tag(Rect rect, string text, Color color, float cut = 8f)
        {
            DuelUiArt.SkewFill(new Rect(rect.x + 3, rect.y + 3, rect.width, rect.height), new Color(0, 0, 0, .45f), cut);
            DuelUiArt.SkewFill(rect, color, cut);
            Text(rect, text, 20, Ink, technical, TextAnchor.MiddleCenter, true);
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

        static void Slash(Rect rect, float angle, Color color)
        {
            var matrix = GUI.matrix;
            GUI.matrix = DuelUiArt.RotateLocal(matrix, rect.center, angle);
            Box(rect, color);
            GUI.matrix = matrix;
        }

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
