using UnityEngine;

namespace DollFight
{
    /// <summary>Stable identity-to-screen mapping shared by HUD rails and player-view cameras.</summary>
    public sealed class DuelHudSides
    {
        Camera source;
        Vector3 viewRight;
        bool resolved;
        int leftPlayer;

        public int PlayerAtSide(int side) => side == 0 ? leftPlayer : 1 - leftPlayer;
        public int SideOfPlayer(int player) => player == leftPlayer ? 0 : 1;

        public void Refresh(Camera camera, Vector3 playerOne, Vector3 playerTwo)
        {
            if (camera == null) return;
            // Crossed limbs, motion, seeking and short camera shake keep one stable
            // arrangement. A replacement/reversed main camera establishes a new one.
            if (resolved && source == camera && Vector3.Dot(viewRight, camera.transform.right) > .5f) return;
            Vector3 one = camera.WorldToViewportPoint(playerOne), two = camera.WorldToViewportPoint(playerTwo);
            if (one.z <= 0 || two.z <= 0 || Mathf.Abs(one.x - two.x) < .001f) return;
            leftPlayer = one.x < two.x ? 0 : 1;
            source = camera; viewRight = camera.transform.right; resolved = true;
        }
    }

    /// <summary>Shared anime presentation of live and recorded duel frames.</summary>
    public sealed class DuelHud
    {
        static readonly Color Ink = DuelUiArt.Obsidian;
        static readonly Color PanelInk = new Color(.055f, .045f, .105f, .92f);
        static readonly Color White = DuelUiArt.Ivory;
        static readonly Color Muted = DuelUiArt.LavenderMuted;
        static readonly Color Pink = DuelUiArt.P1Rose;
        static readonly Color Cyan = DuelUiArt.P2Cyan;
        static readonly Color Gold = DuelUiArt.AnimeGold;
        static readonly Color DangerCoral = DuelUiArt.DangerCoral;

        readonly float[] trail = { 100, 100 }, previous = { 100, 100 }, hold = { 0, 0 }, hitFlash = { 0, 0 };
        readonly float[] portraitShake = { 0, 0 };
        readonly DuelHudSides sides = new DuelHudSides();
        readonly DuelUiParticles hudParticles = new DuelUiParticles(6029);
        readonly DuelUiParticles loadingParticles = new DuelUiParticles(9187);

        Font fallback, displayFont, numberFont;
        GUIStyle label, button, slider, thumb;
        GUIStyleState[] buttonStates;
        readonly GUIContent labelContent = new GUIContent();
        DuelArtDirection cachedArt;
        DollFightDemo cachedArtDemo;
        bool debugOpen, wasFinished, loadingPrewarmed;
        float settingsFade, finishAge, powerSparkClock, victoryPetalClock, loadingClock;

        public bool SettingsOpen { get; set; }
        public bool DebugOpen { get => debugOpen; set => debugOpen = value; }

        public int DisplaySide(DollFightDemo demo, int player)
        {
            if (demo != null && demo.Actors != null && demo.Actors.Length >= 2 &&
                demo.Actors[0] != null && demo.Actors[1] != null)
            {
                var one = demo.Actors[0].Bones;
                var two = demo.Actors[1].Bones;
                if (one != null && two != null && one.Length > 0 && two.Length > 0 && one[0] != null && two[0] != null)
                    sides.Refresh(demo.MainCamera, one[0].position, two[0].position);
            }
            return sides.SideOfPlayer(player);
        }

        public void Reset(DuelFrame frame)
        {
            for (int i = 0; i < 2; i++) { trail[i] = previous[i] = Value(frame?.health, i); hold[i] = hitFlash[i] = portraitShake[i] = 0; }
            wasFinished = false; finishAge = 0;
            hudParticles.Clear();
        }

        public void Tick(DuelFrame frame)
        {
            float dt = Mathf.Min(Time.unscaledDeltaTime, .05f);
            for (int i = 0; i < 2; i++)
            {
                float health = Value(frame?.health, i);
                float maxHp = frame?.maxHealth != null && frame.maxHealth.Length > i && frame.maxHealth[i] > 0 ? frame.maxHealth[i] : 100f;
                if (health < previous[i])
                {
                    hold[i] = .52f;
                    hitFlash[i] = .22f;
                    portraitShake[i] = .15f;
                    if (DuelParticleDirector.Enabled)
                    {
                        bool right = sides.SideOfPlayer(i) == 1;
                        float barX = right ? 824f : 116f;
                        float ratio = Mathf.Clamp01(health / maxHp);
                        float tipX = right ? barX + 500f * (1f - ratio) : barX + 500f * ratio;
                        hudParticles.EmitBurst(new Vector2(tipX, 90f), 14, PlayerColor(i), Gold, 190f, .85f);
                    }
                }
                if (health > previous[i]) trail[i] = health;
                hold[i] -= dt;
                hitFlash[i] = Mathf.Max(0f, hitFlash[i] - dt);
                portraitShake[i] = Mathf.Max(0f, portraitShake[i] - dt);
                if (hold[i] <= 0) trail[i] = Mathf.MoveTowards(trail[i], health, 42 * dt);
                previous[i] = health;
            }

            bool finished = frame?.matchState == "finished";
            if (finished && !wasFinished && DuelParticleDirector.Enabled)
            {
                Color winTint = frame.matchWinner >= 0 ? PlayerColor(frame.matchWinner) : Gold;
                hudParticles.EmitBurst(new Vector2(720f, 340f), 34, Gold, winTint, 340f, 1.25f);
            }
            finishAge = finished && wasFinished ? finishAge + Time.unscaledDeltaTime : 0;
            wasFinished = finished;
            settingsFade = Mathf.MoveTowards(settingsFade, SettingsOpen ? 1 : 0, dt * 9);

            if (DuelParticleDirector.Enabled)
            {
                if (frame != null && frame.power != null)
                {
                    powerSparkClock += dt * 10f;
                    while (powerSparkClock >= 1f)
                    {
                        powerSparkClock -= 1f;
                        for (int p = 0; p < 2; p++)
                        {
                            bool ready = frame.power.Length > p && frame.power[p] >= LiveCombat.FullPower &&
                                frame.ultimateUsed != null && frame.ultimateUsed.Length > p && !frame.ultimateUsed[p] &&
                                frame.ultimateCooldown != null && frame.ultimateCooldown.Length > p && frame.ultimateCooldown[p] <= 0f;
                            if (!ready) continue;
                            bool right = sides.SideOfPlayer(p) == 1;
                            float railX = right ? 1202f : 116f;
                            hudParticles.Emit(DuelUiParticles.Kind.Sparkle,
                                new Vector2(railX + hudParticles.Range(0f, 120f), 148f),
                                new Vector2(hudParticles.Range(-10f, 10f), hudParticles.Range(-42f, -18f)),
                                hudParticles.Range(6f, 11f), hudParticles.Range(.55f, 1.0f), Gold);
                        }
                    }
                }
                if (finished && finishAge < 8f)
                {
                    victoryPetalClock += dt * 14f;
                    Color winTint = frame?.matchWinner >= 0 ? PlayerColor(frame.matchWinner) : Gold;
                    while (victoryPetalClock >= 1f)
                    {
                        victoryPetalClock -= 1f;
                        bool petal = hudParticles.Range(0f, 1f) < .58f;
                        hudParticles.Emit(petal ? DuelUiParticles.Kind.Petal : DuelUiParticles.Kind.Sparkle,
                            new Vector2(hudParticles.Range(120f, 1320f), -16f),
                            new Vector2(hudParticles.Range(-28f, 28f), hudParticles.Range(55f, 110f)),
                            hudParticles.Range(7f, 13f), hudParticles.Range(3.2f, 5.5f),
                            Color.Lerp(winTint, Gold, hudParticles.Range(0f, .55f)),
                            spin: hudParticles.Range(-90f, 90f));
                    }
                }
                hudParticles.Update(dt);
            }
        }

        public void Dispose()
        {
            // Resources fonts are shared. Only the OS fallback belongs to this HUD.
            if (fallback != null) Object.Destroy(fallback);
            fallback = null; displayFont = null; numberFont = null; label = null;
        }

        static float Value(float[] values, int index) => values != null && values.Length > index ? values[index] : 100;
        static Color PlayerColor(int player) => player == 0 ? Pink : Cyan;
        static Color PlayerLight(int player) => DuelUiArt.TeamLight(player);
        static Color Alpha(Color color, float alpha) { color.a = alpha; return color; }

        void EnsureStyles()
        {
            if (label != null) return;
            fallback = Font.CreateDynamicFontFromOSFont(new[] { "Microsoft YaHei", "Arial" }, 24);
            displayFont = Resources.Load<Font>("DollFight/Fonts/BarlowCondensed-ExtraBoldItalic");
            numberFont = Resources.Load<Font>("DollFight/Fonts/Rajdhani-SemiBold");
            label = new GUIStyle(GUI.skin.label) { font = fallback, padding = new RectOffset(), clipping = TextClipping.Clip, richText = false };
            button = new GUIStyle(GUI.skin.button)
            {
                font = fallback, fontSize = 14, alignment = TextAnchor.MiddleCenter,
                border = new RectOffset(), padding = new RectOffset()
            };
            buttonStates = new[] { button.normal, button.hover, button.active, button.focused };
            for (int i = 0; i < buttonStates.Length; i++)
            { buttonStates[i].background = null; buttonStates[i].textColor = White; }
            slider = new GUIStyle(GUIStyle.none) { fixedHeight = 24, margin = new RectOffset(), padding = new RectOffset() };
            thumb = new GUIStyle(GUI.skin.horizontalSliderThumb) { fixedWidth = 12, fixedHeight = 21 };
        }

        static void Fill(Rect rect, Color color) => DuelUiArt.Fill(rect, color);
        static void Slash(Rect rect, Color color, float cut = 10) => DuelUiArt.SkewFill(rect, color, cut);

        void Text(Rect rect, string text, int size = 16, Color? color = null, TextAnchor align = TextAnchor.MiddleLeft, bool bold = false)
        {
            Write(rect, text, size, color ?? White, align, fallback, bold ? FontStyle.Bold : FontStyle.Normal);
        }

        void Display(Rect rect, string text, int size, Color? color = null, TextAnchor align = TextAnchor.MiddleLeft)
        {
            Write(rect, text, size, color ?? White, align, displayFont != null ? displayFont : fallback, FontStyle.Normal);
        }

        void AnimeDisplay(Rect rect, string text, int size, Color top, Color bottom, float outline = 2.6f,
            TextAnchor align = TextAnchor.MiddleLeft, Color? shadow = null)
        {
            label.font = displayFont != null ? displayFont : fallback;
            label.fontSize = size;
            label.fontStyle = FontStyle.Normal;
            label.alignment = align;
            DuelUiArt.Lettering(rect, text, label, top, Ink, outline, bottom,
                shadow ?? new Color(0f, 0f, 0f, .72f), new Vector2(outline + 1.5f, outline + 2f));
        }

        void AnimeChinese(Rect rect, string text, int size, Color top, Color bottom, float outline = 2.2f,
            TextAnchor align = TextAnchor.MiddleCenter)
        {
            label.font = fallback;
            label.fontSize = size;
            label.fontStyle = FontStyle.Bold;
            label.alignment = align;
            DuelUiArt.Lettering(rect, text, label, top, Ink, outline, bottom,
                new Color(0f, 0f, 0f, .72f), new Vector2(outline + 1.2f, outline + 1.8f));
        }

        void Number(Rect rect, string text, int size, Color? color = null, TextAnchor align = TextAnchor.MiddleCenter)
        {
            Write(rect, text, size, color ?? White, align, numberFont != null ? numberFont : fallback, FontStyle.Normal);
        }

        void AnimeNumber(Rect rect, string text, int size, Color top, Color bottom, float outline = 2.6f, TextAnchor align = TextAnchor.MiddleCenter)
        {
            label.font = numberFont != null ? numberFont : fallback;
            label.fontSize = size;
            label.fontStyle = FontStyle.Normal;
            label.alignment = align;
            DuelUiArt.Lettering(rect, text, label, top, Ink, outline, bottom,
                new Color(0f, 0f, 0f, .72f), new Vector2(outline + 1.4f, outline + 2f));
        }

        static bool IsRepaint => Event.current == null || Event.current.type == EventType.Repaint;

        DuelArtDirection ArtDirection(DollFightDemo demo)
        {
            if (cachedArtDemo != demo)
            {
                cachedArtDemo = demo;
                cachedArt = demo != null ? demo.GetComponent<DuelArtDirection>() : null;
            }
            return cachedArt;
        }

        void Write(Rect rect, string text, int size, Color color, TextAnchor align, Font font, FontStyle style)
        {
            if (!IsRepaint) return;
            label.font = font; label.fontSize = size; label.fontStyle = style;
            label.alignment = align; label.normal.textColor = color;
            labelContent.text = text ?? "";
            GUI.Label(rect, labelContent, label);
        }

        bool Button(Rect rect, string text, bool selected = false, bool primary = false)
        {
            string id = "DollFight." + text;
            if (IsRepaint)
            {
                bool hover = GUI.enabled && Event.current != null && rect.Contains(Event.current.mousePosition);
                bool focus = GUI.GetNameOfFocusedControl() == id;
                Color bg = primary
                    ? (hover ? Color.Lerp(Gold, White, .28f) : Gold)
                    : hover || focus
                        ? new Color(.16f, .14f, .28f, .98f)
                        : selected
                            ? new Color(.11f, .13f, .24f, .96f)
                            : new Color(.075f, .065f, .14f, .95f);

                Slash(new Rect(rect.x + 2, rect.y + 2, rect.width, rect.height), new Color(0, 0, 0, .42f), 6f);
                Slash(rect, bg, 6f);
                Slash(new Rect(rect.x, rect.yMax - (hover || focus || selected ? 2.5f : 1.5f), rect.width, hover || focus || selected ? 2.5f : 1.5f),
                    primary ? White : (selected || hover || focus ? (selected ? Cyan : Gold) : new Color(.30f, .27f, .44f)), 6f);
                if (selected && !primary)
                    Slash(new Rect(rect.x, rect.y, 3.5f, rect.height), Cyan, 6f);

                Color textColor = primary ? Ink : (selected ? DuelUiArt.P2Ice : White);
                for (int i = 0; i < buttonStates.Length; i++) buttonStates[i].textColor = textColor;
                button.fontStyle = primary ? FontStyle.Bold : FontStyle.Normal;
            }
            GUI.SetNextControlName(id);
            return GUI.Button(rect, text, button);
        }

        float Slider(Rect rect, float value, float maximum)
        {
            if (IsRepaint)
            {
                float fraction = maximum > 0 ? Mathf.Clamp01(value / maximum) : 0;
                Slash(new Rect(rect.x, rect.y + 9, rect.width, 5), new Color(.20f, .18f, .32f), 3f);
                if (fraction > 0)
                    Slash(new Rect(rect.x, rect.y + 9, rect.width * fraction, 5), Cyan, 3f);
            }
            return GUI.HorizontalSlider(rect, value, 0, maximum, slider, thumb);
        }

        static string Clock(float seconds, bool countdown = true)
        {
            int whole = Mathf.Max(0, countdown ? Mathf.CeilToInt(seconds) : Mathf.FloorToInt(seconds));
            return $"{whole / 60:00}:{whole % 60:00}";
        }

        bool IsRematchVisible(DollFightDemo demo)
        {
            var frame = demo.CurrentFrame;
            bool finished = demo.LiveMode ? frame?.matchState == "finished" : demo.MatchFinished;
            if (!finished || frame == null) return false;
            bool knockout = frame.IsRoundKnockout || (!demo.LiveMode && demo.KnockoutMode);
            return !(knockout && finishAge < 1.15f);
        }

        public void Draw(DollFightDemo demo, Rect arena)
        {
            EnsureStyles();
            bool repaint = IsRepaint;
            if (demo.LoadFailed)
            {
                if (repaint)
                {
                    Fill(arena, Ink);
                    Text(new Rect(arena.x, arena.center.y - 74, arena.width, 30),
                        "对战加载失败", 22, White, TextAnchor.MiddleCenter, true);
                    Text(new Rect(arena.x + 16, arena.center.y - 40, arena.width - 32, 60),
                        demo.status, 15, Muted, TextAnchor.MiddleCenter);
                }
                if (demo.SelectionScreen != null && Button(new Rect(arena.center.x - 100, arena.center.y + 36, 200, 40),
                    "返回选角  [T]", primary: true)) demo.OpenCharacterSelection();
                return;
            }
            if (repaint)
            {
                Fill(new Rect(0, 0, Screen.width, arena.y), Ink);
                Fill(new Rect(0, arena.y, arena.x, arena.height), Ink);
                Fill(new Rect(arena.xMax, arena.y, Screen.width - arena.xMax, arena.height), Ink);
                Fill(new Rect(0, arena.yMax, Screen.width, Screen.height - arena.yMax), Ink);
            }

            Matrix4x4 old = GUI.matrix;
            bool enabled = GUI.enabled;
            if (repaint)
            {
                float scale = arena.width / 1440f;
                GUI.matrix = Matrix4x4.TRS(new Vector3(arena.x, arena.y, 0), Quaternion.identity, new Vector3(scale, scale, 1));
                GUI.enabled = enabled && !SettingsOpen;
                if (demo.Ready) ArenaHud(demo); else Loading(demo);

                if (demo.PlayerViewsVisible && demo.Ready)
                {
                    for (int i = 0; i < 2; i++)
                    {
                        Rect inset = DuelPresentationLayout.PlayerView(new Rect(0, 0, 1440, 810), DisplaySide(demo, i));
                        Color team = PlayerColor(i);
                        DuelUiArt.Frame(new Rect(inset.x - 1, inset.y - 1, inset.width + 2, inset.height + 2), Alpha(Ink, .88f), 2f);
                        DuelUiArt.CornerBrackets(new Rect(inset.x - 3, inset.y - 3, inset.width + 6, inset.height + 6), team, 16f, 2.5f);
                        DuelUiArt.SkewPanel(new Rect(inset.x + 6, inset.y + 6, 162, 24), Alpha(Ink, .90f), team, 8f, 1.5f, Vector2.zero, 0f);
                        Text(new Rect(inset.x + 16, inset.y + 6, 144, 24), $"P{i + 1}  //  PLAYER VIEW", 11, PlayerLight(i), bold: true);
                    }
                }

                if (demo.Ready && DuelParticleDirector.Enabled)
                    hudParticles.Draw(1f);

                GUI.matrix = old;
                GUI.enabled = enabled;
            }
            else if (demo.Ready && IsRematchVisible(demo))
            {
                float scale = arena.width / 1440f;
                GUI.matrix = Matrix4x4.TRS(new Vector3(arena.x, arena.y, 0), Quaternion.identity, new Vector3(scale, scale, 1));
                GUI.enabled = enabled && !SettingsOpen;
                RematchButton(demo);
                GUI.matrix = old;
                GUI.enabled = enabled;
            }

            Toolbar(demo);
            GUI.enabled = enabled;
            if (settingsFade > 0) Settings(demo);
        }

        void ArenaHud(DollFightDemo demo)
        {
            var f = demo.CurrentFrame;
            bool live = demo.LiveMode;

            // Sleek anime top header strip with subtle gradient falloff
            DuelUiArt.Gradient(new Rect(0, 0, 1440, 38), new Color(0, 0, 0, 0), Alpha(Ink, .74f));
            Fill(new Rect(0, 0, 1440, 2), Alpha(Gold, .32f));
            Slash(new Rect(0, 0, 240, 2.5f), Pink, 8f);
            Slash(new Rect(1200, 0, 240, 2.5f), Cyan, -8f);

            DuelUiArt.Draw(new Rect(28, 7, 18, 18), DuelUiArt.Sparkle, Gold);
            AnimeDisplay(new Rect(50, 2, 168, 30), "DOLL FIGHT", 25, White, Gold, 1.8f);

            string modeTag = live
                ? (demo.LiveSingleCamera ? "RGB-D  ·  单摄练习 (P2 固定靶)" : "RGB-D  ·  双摄体感对战")
                : "MOTION CAPTURE SHOWCASE";
            Slash(new Rect(208, 6, 236, 21), Alpha(Ink, .65f), 8f);
            Text(new Rect(218, 6, 220, 21), modeTag, live ? 12 : 10, DuelUiArt.P2Ice);

            string venue = StageCatalog.Get(demo.SelectedStageId).displayName;
            string rule = live ? (demo.LivePartyMode ? "派对快打" : "三局两胜") : (demo.KnockoutMode ? "KNOCKOUT DUEL" : "THREE ROUND DUEL");
            Text(new Rect(940, 6, 468, 22), $"✦  {venue}   //   {rule}", live ? 12 : 11, White, TextAnchor.MiddleRight);

            var art = ArtDirection(demo);
            DisplaySide(demo, 0);
            for (int side = 0; side < 2; side++)
            {
                int player = sides.PlayerAtSide(side);
                string name = demo.SelectedCharacter(player).displayName;
                Fighter(f, player, side == 1, name, art != null ? art.Portrait(player) : null,
                    live ? !demo.LivePartyMode : !demo.KnockoutMode, live);
            }

            if (live)
            {
                LiveRoundHud(demo, f);
                if (demo.ActiveUltimateArt != null)
                    DrawUltimateBanner(demo.ActiveUltimateArt);
                return;
            }

            string roundHeader = demo.KnockoutMode ? "KNOCKOUT" : $"ROUND {f?.round ?? 1} / {demo.RoundCount}";
            float remaining = demo.KnockoutMode ? Mathf.Max(0, demo.RegulationDuration - demo.time) : f?.roundRemaining ?? 30;
            float seconds = demo.DisplaySeconds(remaining);
            string clockText = demo.KnockoutMode ? Clock(seconds) : Mathf.CeilToInt(seconds).ToString("00");
            bool urgent = seconds <= 15f || f?.overtime == true;
            string phaseText = f?.overtime == true ? "★ OVERTIME / 加时决胜" : "HP ZERO TO WIN";
            DrawCenterClock(roundHeader, clockText, phaseText, urgent, demo.KnockoutMode);

            Contact(demo);
            if (demo.MatchFinished) Result(demo, art);
            else if (demo.KnockoutMode && demo.time < 1.5f) Intro(demo.time, "READY", "FIGHT!", "单局对决  ·  HP 归零决胜");
            else if (!demo.KnockoutMode && f != null)
            {
                if (f.roundState == "finished")
                {
                    if (!demo.ShowingRoundKnockout) RoundResult(f);
                }
                else if (f.roundRemaining > 28.5f) Intro(30 - f.roundRemaining, $"ROUND {f.round}", "FIGHT!", $"三回合对决  ·  第 {f.round} 回合");
            }

            if (!demo.KnockoutMode && !demo.MatchFinished && !string.IsNullOrEmpty(f?.intent))
            {
                float iy = demo.showPlayerViews ? 566 : 734;
                DuelUiArt.SkewPanel(new Rect(450, iy, 540, 28), PanelInk, Gold, 10f, 1.5f, Vector2.zero, .05f);
                Text(new Rect(460, iy, 520, 28), f.intent, 14, White, TextAnchor.MiddleCenter);
            }

            float leftPillX = demo.PlayerViewsVisible ? 404f : 28f;
            float rightPillX = demo.PlayerViewsVisible ? 808f : 1224f;
            DuelUiArt.SkewPanel(new Rect(leftPillX, 763, 218, 24), Alpha(Ink, .84f), Pink, 8f, 1.5f, Vector2.zero, 0f);
            Text(new Rect(leftPillX + 10f, 763, 200, 24), "动捕动作排练  ·  非实时对战", 11, White, TextAnchor.MiddleCenter);

            string stateLabel = demo.playing ? "● REPLAY IN MOTION" : demo.MatchFinished ? "★ MATCH COMPLETE" : "❚❚ REPLAY PAUSED";
            Color stateAccent = demo.playing ? Cyan : Gold;
            DuelUiArt.SkewPanel(new Rect(rightPillX, 763, 188, 24), Alpha(Ink, .84f), stateAccent, -8f, 1.5f, Vector2.zero, 0f);
            Text(new Rect(rightPillX + 8f, 763, 172, 24), stateLabel, 10, stateAccent, TextAnchor.MiddleCenter, true);
        }

        void DrawCenterClock(string roundTitle, string clockText, string phaseText, bool urgent, bool wideClock)
        {
            // Angled anime crest in the upper center
            DuelUiArt.Draw(new Rect(632, 16, 176, 126), DuelUiArt.Glow, Alpha(urgent ? DangerCoral : Gold, .22f));
            DuelUiArt.SkewPanel(new Rect(644, 34, 152, 76), PanelInk, urgent ? DangerCoral : Gold, 16f, 2f, new Vector2(0, 4), .09f);

            // Top round ribbon
            Slash(new Rect(654, 15, 132, 20), Alpha(Ink, .92f), 8f);
            Slash(new Rect(654, 15, 132, 2), Gold, 8f);
            Text(new Rect(630, 14, 180, 21), roundTitle, 11, Gold, TextAnchor.MiddleCenter, true);

            // Twin star pips flanking the timer
            DuelUiArt.Draw(new Rect(651, 64, 11, 11), DuelUiArt.Diamond, urgent ? DangerCoral : Gold);
            DuelUiArt.Draw(new Rect(778, 64, 11, 11), DuelUiArt.Diamond, urgent ? DangerCoral : Gold);

            Color clockTop = White;
            Color clockLow = urgent ? Color.Lerp(Gold, DangerCoral, .5f + .5f * Mathf.Sin(Time.unscaledTime * 8f)) : Gold;
            AnimeNumber(new Rect(632, 34, 176, 76), clockText, wideClock ? 44 : 52, clockTop, clockLow, 2.8f);

            // Phase badge underneath
            DuelUiArt.SkewPanel(new Rect(648, 113, 144, 23), Alpha(Ink, .90f), urgent ? Gold : new Color(.45f, .42f, .66f), 6f, 1.5f, Vector2.zero, 0f);
            Text(new Rect(630, 113, 180, 23), phaseText, 11, urgent ? Gold : White, TextAnchor.MiddleCenter, urgent);
        }

        void LiveRoundHud(DollFightDemo demo, DuelFrame frame)
        {
            bool waiting = frame == null || frame.roundState == "waiting";
            bool ready = frame?.roundState == "ready", overtime = frame?.overtime == true;
            string roundHeader = demo.LivePartyMode ? "KNOCKOUT" : $"ROUND {frame?.round ?? 1}";
            float remaining = frame?.roundRemaining ?? 0;
            string clock = waiting ? "--" : overtime && demo.LivePartyMode ? "OT" : Mathf.CeilToInt(Mathf.Max(0, remaining)).ToString("00");
            bool urgent = !waiting && (overtime || remaining <= 10f);
            string phase = waiting ? "等待就位" : ready ? "归位准备" : frame?.roundState == "finished" ? "回合结算" :
                overtime ? (demo.LivePartyMode ? "★ KO 加时" : "★ 突然死亡") : "回合剩余";
            DrawCenterClock(roundHeader, clock, phase, urgent, false);

            if (frame?.upperBody == true)
            {
                DuelUiArt.SkewPanel(new Rect(646, 142, 148, 25), Alpha(Ink, .90f), Cyan, 6f, 1.5f, Vector2.zero, 0f);
                DuelUiArt.Draw(new Rect(658, 146, 16, 16), DuelUiArt.Sparkle, Cyan);
                Text(new Rect(676, 142, 112, 25), "上半身模式", 12, DuelUiArt.P2Ice, TextAnchor.MiddleCenter, true);
            }

            Contact(demo);
            var art = ArtDirection(demo);
            if (frame?.matchState == "finished") { Result(demo, art); return; }
            if (frame?.roundState == "finished")
            {
                if (!demo.ShowingRoundKnockout) RoundResult(frame);
                return;
            }

            string hint = frame?.intent;
            if (demo.LivePaused || waiting || ready)
            {
                float pulse = 1f + (ready ? .05f * Mathf.Sin(Time.unscaledTime * 9f) : 0f);
                Matrix4x4 m = GUI.matrix;
                GUI.matrix = m * Matrix4x4.Translate(new Vector3(720, 342, 0)) * Matrix4x4.Scale(new Vector3(pulse, pulse, 1)) * Matrix4x4.Translate(new Vector3(-720, -342, 0));
                DuelUiArt.Rotated(new Rect(420, 120, 600, 440), DuelUiArt.SpeedLines, new Color(1f, .94f, .80f, ready ? .18f : .08f), Time.unscaledTime * 4f);
                DuelUiArt.SkewPanel(new Rect(472, 286, 496, 112), PanelInk, ready ? Gold : Cyan, 26f, 2.5f, new Vector2(5, 5), .09f);
                string title = demo.LivePaused ? "PAUSED" : waiting ? "READY?" : Mathf.CeilToInt(Mathf.Max(1, remaining)).ToString();
                AnimeDisplay(new Rect(480, 276, 480, 88), title, 70, White, ready ? Gold : DuelUiArt.P2Ice, 3.4f, TextAnchor.MiddleCenter);
                string subtitle = demo.LivePaused ? "按 Space 继续对战" : !string.IsNullOrEmpty(hint) ? hint : waiting ? "面向摄像头张开双臂完成校准" : "回到舒适格斗站位";
                Text(new Rect(476, 362, 488, 28), subtitle, 15, ready ? Gold : White, TextAnchor.MiddleCenter, true);
                GUI.matrix = m;
            }
            else if (!string.IsNullOrEmpty(hint))
            {
                float hy = demo.showPlayerViews ? 566 : 736;
                DuelUiArt.SkewPanel(new Rect(380, hy, 680, 28), Alpha(Ink, .84f), Gold, 10f, 1.5f, Vector2.zero, .04f);
                Text(new Rect(392, hy, 656, 28), hint, 14, White, TextAnchor.MiddleCenter);
            }
        }

        void DrawUltimateBanner(CharacterUltimate art)
        {
            Color accent = art.color;
            var banner = new Rect(350, 678, 740, 62);
            DuelUiArt.Draw(new Rect(280, 650, 880, 120), DuelUiArt.Glow, Alpha(accent, .36f));
            DuelUiArt.SkewPanel(banner, new Color(.05f, .035f, .10f, .95f), Gold, 22f, 2.5f, new Vector2(5, 5), .12f);
            Slash(new Rect(banner.x + 12, banner.y + 6, banner.width - 24, 3), accent, 22f);
            Text(new Rect(banner.x, banner.y + 5, banner.width, 18), "★   ULTIMATE ART   ·   奥义解放   ★", 11, Gold, TextAnchor.MiddleCenter, true);
            AnimeChinese(new Rect(banner.x + 20, banner.y + 20, banner.width - 40, 38), art.displayName, 26, White, art.highlight, 2.2f);
        }

        void Fighter(DuelFrame frame, int player, bool right, string name, Texture portrait, bool showWins, bool live)
        {
            Color accent = PlayerColor(player);
            Color light = PlayerLight(player);
            float hp = Value(frame?.health, player), guard = Mathf.Clamp01(Value(frame?.guardEnergy, player) / 100);
            float maxHealth = live ? Mathf.Max(1, Value(frame?.maxHealth, player)) : 100;
            bool critical = hp > 0 && hp <= maxHealth * .25f;
            bool burned = live && frame?.burnout != null && frame.burnout.Length > player && frame.burnout[player];
            float x = right ? 824 : 116, px = right ? 1340 : 34;
            float cut = right ? -15f : 15f;
            Matrix4x4 matrix = GUI.matrix;
            float shake = Mathf.Clamp01(portraitShake[player] / .15f);
            if (shake > 0)
                GUI.matrix = matrix * Matrix4x4.Translate(new Vector3(
                    Mathf.Sin(Time.unscaledTime * 191 + player) * 4.2f * shake,
                    Mathf.Cos(Time.unscaledTime * 167 + player) * 2.2f * shake, 0));

            // Fighter rail backing with subtle manga screentone
            DuelUiArt.SkewPanel(new Rect(right ? 816 : 108, 36, 516, 94), PanelInk,
                critical ? DangerCoral : accent, cut, 2f, new Vector2(right ? -4 : 4, 4), .08f);

            // Portrait card with cel frame & glowing backdrop
            Rect portraitOuter = new Rect(px - 3, 36, 70, 94);
            Fill(new Rect(portraitOuter.x + (right ? -3 : 3), portraitOuter.y + 3, portraitOuter.width, portraitOuter.height), Alpha(accent, .38f));
            Fill(portraitOuter, critical ? DangerCoral : accent);
            Rect portraitArea = new Rect(px, 39, 64, 88);
            Fill(portraitArea, new Color(.08f, .07f, .15f));
            DuelUiArt.Tiled(portraitArea, DuelUiArt.Halftone, Alpha(accent, .18f), 64f);
            DuelUiArt.Draw(portraitArea, DuelUiArt.Glow, Alpha(accent, .32f));
            if (portrait != null) GUI.DrawTexture(portraitArea, portrait, ScaleMode.ScaleToFit, true);
            else AnimeDisplay(portraitArea, $"{player + 1}", 52, White, light, 2.4f, TextAnchor.MiddleCenter);
            if (hitFlash[player] > 0)
            {
                float hit = Mathf.Clamp01(hitFlash[player] / .22f);
                Fill(portraitArea, Alpha(DangerCoral, .18f * hit));
                DuelUiArt.Draw(new Rect(portraitOuter.x - 9, portraitOuter.y - 9,
                    portraitOuter.width + 18, portraitOuter.height + 18), DuelUiArt.Glow, Alpha(DangerCoral, .62f * hit));
                DuelUiArt.Frame(portraitOuter, Alpha(DangerCoral, hit), 3f);
            }

            Fill(new Rect(px, 106, 64, 21), Alpha(Ink, .92f));
            Fill(new Rect(px, 106, 64, 1.5f), accent);
            Number(new Rect(px, 105, 64, 22), $"P{player + 1}", 19, light);

            // Character name with anime two-tone outline
            AnimeDisplay(new Rect(x + (right ? 96 : 6), 34, 398, 42), name, 32, White, light, 2.4f,
                right ? TextAnchor.MiddleRight : TextAnchor.MiddleLeft);

            // Numeric HP readout + critical pulse badge
            Color hpTextTop = White;
            Color hpTextLow = critical ? DangerCoral : Gold;
            AnimeNumber(new Rect(right ? x + 16 : x + 368, 40, 116, 32),
                live ? $"{hp:0}/{maxHealth:0}" : hp.ToString("000"),
                live ? 23 : 26, hpTextTop, hpTextLow, 2.0f,
                right ? TextAnchor.MiddleLeft : TextAnchor.MiddleRight);

            // Multi-layered slanted anime health bar
            Rect bar = new Rect(x, 76, 500, 26);
            float barCut = right ? -11f : 11f;
            Color frameTint = hitFlash[player] > 0
                ? Color.Lerp(White, Gold, .35f)
                : critical
                    ? Color.Lerp(DangerCoral, Gold, .5f + .5f * Mathf.Sin(Time.unscaledTime * 9f))
                    : new Color(.72f, .70f, .86f, .92f);
            Slash(new Rect(bar.x - 2.5f, bar.y - 2.5f, bar.width + 5f, bar.height + 5f), frameTint, barCut);
            Slash(bar, new Color(.045f, .04f, .09f), barCut);
            DuelUiArt.Tiled(bar, DuelUiArt.Halftone, new Color(1f, 1f, 1f, .06f), 80f);

            // Glowing gold-coral damage trail
            float trailRatio = Mathf.Clamp01(trail[player] / maxHealth);
            if (trailRatio > 0f)
            {
                float tw = bar.width * trailRatio;
                Slash(new Rect(right ? bar.xMax - tw : bar.x, bar.y, tw, bar.height), new Color(1f, .86f, .48f, .90f), barCut);
            }

            // Active anime health fill with two-tone highlight, stripes & moving sheen
            float hpRatio = Mathf.Clamp01(hp / maxHealth);
            Color lifeMain = critical
                ? Color.Lerp(DangerCoral, new Color(1f, .55f, .18f), .45f + .45f * Mathf.Sin(Time.unscaledTime * 8f))
                : accent;
            Color lifeHighlight = critical ? Gold : light;
            Meter(bar, hpRatio, lifeMain, lifeHighlight, right);

            // Six slanted crystal guard segments
            const float gap = 5f, segment = (500f - gap * 5f) / 6f;
            for (int j = 0; j < 6; j++)
            {
                float sx = right ? x + 500 - segment - j * (segment + gap) : x + j * (segment + gap);
                var slot = new Rect(sx, 110, segment, 7);
                float segCut = right ? -4f : 4f;
                if (burned)
                {
                    Color red = Color.Lerp(new Color(.34f, .04f, .08f), DangerCoral, .5f + .5f * Mathf.Sin(Time.unscaledTime * 17 - j));
                    Slash(slot, red, segCut);
                    Slash(new Rect(sx + segment * .44f, 109, 3.5f, 9), Ink, 5);
                    continue;
                }
                Slash(slot, new Color(.16f, .15f, .26f, .95f), segCut);
                float charge = Mathf.Clamp01(guard * 6 - j);
                if (charge > 0)
                {
                    Rect fillSlot = new Rect(right ? slot.xMax - segment * charge : sx, 110, segment * charge, 7);
                    Slash(fillSlot, charge >= .99f ? Color.Lerp(accent, light, .35f) : Alpha(accent, .82f), segCut);
                    Slash(new Rect(fillSlot.x, fillSlot.y, fillSlot.width, 2f), Alpha(White, .48f), segCut);
                }
            }

            // Guard / Danger badge
            Rect tagRect = new Rect(right ? x - 2 : x + 428, 122, 74, 19);
            DuelUiArt.SkewPanel(tagRect, Alpha(Ink, .88f), burned || critical ? DangerCoral : accent, right ? -5f : 5f, 1.2f, Vector2.zero, 0f);
            string meter = live ? (burned ? "力竭破防" : "体势护架") : critical ? "DANGER" : "GUARD";
            Text(tagRect, meter, live ? 11 : 10, burned || critical ? Gold : light, TextAnchor.MiddleCenter, true);

            // Round win star gems
            int wins = frame?.wins != null && frame.wins.Length > player ? frame.wins[player] : 0;
            int maxWins = live ? 2 : 3;
            for (int j = 0; showWins && j < maxWins; j++)
            {
                float gx = right ? x + 482 - j * 24 : x + 4 + j * 24;
                var gemRect = new Rect(gx, 122, 18, 18);
                bool earned = j < wins;
                if (earned)
                {
                    DuelUiArt.Draw(new Rect(gemRect.x - 5, gemRect.y - 5, 28, 28), DuelUiArt.Glow, Alpha(Gold, .55f));
                    DuelUiArt.Draw(gemRect, DuelUiArt.Diamond, Gold);
                    DuelUiArt.Draw(new Rect(gemRect.x + 2, gemRect.y + 2, 14, 14), DuelUiArt.Sparkle, White);
                }
                else
                {
                    DuelUiArt.Draw(gemRect, DuelUiArt.Diamond, new Color(.22f, .20f, .34f, .9f));
                }
            }

            // Live 5-cell fighting spirit / power gauge (斗气)
            if (live && frame?.power != null && frame.power.Length > player)
            {
                int power = frame.power[player];
                bool used = frame.ultimateUsed[player];
                float ultimateCooldown = frame.ultimateCooldown[player];
                float comboCooldown = frame.comboCooldown[player];
                bool ready = power == LiveCombat.FullPower && !used && ultimateCooldown <= 0;
                bool comboReady = power >= LiveCombat.ComboCost && comboCooldown <= 0;
                float rail = right ? x + 380 : x;

                if (ready)
                    DuelUiArt.Draw(new Rect(rail - 10, 136, 140, 28), DuelUiArt.Glow, Alpha(Gold, .42f + .18f * Mathf.Sin(Time.unscaledTime * 8f)));

                for (int i = 0; i < LiveCombat.FullPower; i++)
                {
                    float cellX = rail + (right ? LiveCombat.FullPower - 1 - i : i) * 24;
                    var cellRect = new Rect(cellX, 144, 21, 9);
                    float cellCut = right ? -4f : 4f;
                    Slash(new Rect(cellRect.x - 1, cellRect.y - 1, cellRect.width + 2, cellRect.height + 2), Ink, cellCut);
                    if (i < power)
                    {
                        Color cellFill = ready ? Gold : (comboReady && i < LiveCombat.ComboCost ? Color.Lerp(accent, Gold, .45f) : accent);
                        Slash(cellRect, cellFill, cellCut);
                        Slash(new Rect(cellRect.x, cellRect.y, cellRect.width, 2.5f), Alpha(White, .65f), cellCut);
                    }
                    else
                    {
                        Slash(cellRect, new Color(.14f, .13f, .24f, .92f), cellCut);
                    }
                }

                string hint = ready ? "★ 满气 · 胸前碰拳释放大招" : used ? "大招本场已用" :
                    ultimateCooldown > 0 ? $"大招冷却 {ultimateCooldown:0.0}s" : $"{power}/{LiveCombat.FullPower} 斗气";
                if (comboCooldown > 0) hint += $"  ·  连击 {comboCooldown:0.0}s";
                else if (power >= LiveCombat.ComboCost && !ready) hint += "  ·  双臂交叉连击";

                Rect hintBox = new Rect(right ? rail - 294 : rail + 124, 138, 288, 22);
                Slash(hintBox, Alpha(Ink, .76f), right ? -6f : 6f);
                Text(new Rect(hintBox.x + 8, hintBox.y, hintBox.width - 16, hintBox.height), hint,
                    12, ready ? Gold : (comboReady ? light : White), right ? TextAnchor.MiddleRight : TextAnchor.MiddleLeft, ready);
            }
            GUI.matrix = matrix;
        }

        static void Meter(Rect rect, float value, Color main, Color highlight, bool right)
        {
            if (value <= 0) return;
            float width = rect.width * value;
            float cut = right ? -10f : 10f;
            var fill = new Rect(right ? rect.xMax - width : rect.x, rect.y, width, rect.height);
            Slash(fill, main, cut);
            if (width > 12f)
            {
                // Top cel specular highlight
                Slash(new Rect(fill.x + (right ? 1 : 2), fill.y + 2, width - 3, rect.height * .36f), Alpha(highlight, .52f), cut);
                // Subtle animated anime diagonal sheen
                GUI.BeginGroup(fill);
                DuelUiArt.Tiled(new Rect(0, 0, fill.width, fill.height), DuelUiArt.Stripes, new Color(1f, 1f, 1f, .07f), 28f,
                    new Vector2(Time.unscaledTime * (right ? .18f : -.18f), 0));
                float sweep = Mathf.Repeat(Time.unscaledTime * .55f, 1.8f) - .4f;
                DuelUiArt.Draw(new Rect(sweep * rect.width, 0, 72f, fill.height), DuelUiArt.Sheen, new Color(1f, 1f, 1f, .24f));
                GUI.EndGroup();
            }
            // Crisp white-hot leading edge at current HP
            float edgeX = right ? fill.x : fill.xMax - 3.5f;
            Slash(new Rect(edgeX, fill.y, 3.5f, fill.height), White, cut);
        }

        void Contact(DollFightDemo demo)
        {
            var feedback = demo.Feedback;
            if (feedback == null || demo.MatchFinished) return;
            if (demo.LiveMode)
            {
                for (int player = 0; player < 2; player++)
                {
                    var contact = feedback.LiveContact(player, out float age);
                    ContactRail(contact, age, player);
                }
            }
            else if (feedback.LastContact != null)
                ContactRail(feedback.LastContact, feedback.ContactAge, feedback.LastContact.attacker);
        }

        void ContactRail(DuelContact contact, float age, int player)
        {
            if (contact == null || age >= 1.55f) return;
            float alpha = Mathf.Clamp01((1.55f - age) * 4);
            bool right = sides.SideOfPlayer(player) == 1;
            float enter = DuelUiArt.EaseOutBack(Mathf.Clamp01(age / .20f));
            float x = right ? 1094 + (1 - enter) * 38 : 34 - (1 - enter) * 38;
            Color accent = PlayerColor(player);
            Color light = PlayerLight(player);
            bool hasCombo = contact.comboCount > 1;
            float cardH = hasCombo ? 110f : 62f;

            Color old = GUI.color;
            GUI.color = old * new Color(1, 1, 1, alpha);

            var card = new Rect(x, 182, 312, cardH);
            DuelUiArt.SkewPanel(card, PanelInk, accent, right ? -12f : 12f, 2f, new Vector2(right ? -4 : 4, 4), .11f);
            DuelUiArt.Draw(new Rect(right ? card.x + 8 : card.xMax - 32, card.y + 8, 22, 22), DuelUiArt.Sparkle, Gold);

            string moveTitle = contact.outcome == "perfect_dodge" ? "完美闪避 · 反击强化" : contact.label;
            string detail = contact.outcome == "perfect_dodge" ? "★ STANCE +20"
                : contact.outcome == "clash" ? "CLASH"
                : contact.outcome == "reflect" ? "REFLECT"
                : contact.outcome == "deflect" ? "DEFLECT"
                : contact.outcome == "parry" ? "★ PERFECT PARRY"
                : contact.critical ? $"暴击 · {contact.damage:0.#} DAMAGE"
                : contact.outcome == "guard_break" ? "★ GUARD CRUSH!"
                : contact.damage > 0 ? $"{contact.damage:0.#} DAMAGE" : "GUARDED";

            var align = right ? TextAnchor.MiddleRight : TextAnchor.MiddleLeft;
            Text(new Rect(x + 18, 188, 276, 30), moveTitle, 19, White, align, true);
            Text(new Rect(x + 18, 216, 276, 22), detail, 12, contact.critical || contact.damage >= 12 || contact.outcome == "parry" ? Gold : light, align, true);

            if (hasCombo)
            {
                float pop = Mathf.Lerp(.55f, 1f, DuelUiArt.EaseOutBack(Mathf.Clamp01(age / .28f)));
                Rect comboRect = new Rect(x + 18, 238, 276, 50);
                Matrix4x4 comboMatrix = GUI.matrix;
                Vector2 centre = comboRect.center;
                GUI.matrix = comboMatrix * Matrix4x4.Translate(new Vector3(centre.x, centre.y, 0)) *
                    Matrix4x4.Scale(new Vector3(pop, pop, 1)) * Matrix4x4.Translate(new Vector3(-centre.x, -centre.y, 0));
                AnimeDisplay(comboRect, $"{contact.comboCount} HIT COMBO!", 35,
                    White, Gold, 2.8f, align, accent);
                GUI.matrix = comboMatrix;
            }
            GUI.color = old;
        }

        void Intro(float time, string ready, string fight, string subtitle)
        {
            bool attack = time >= .7f;
            float local = attack ? time - .7f : time;
            float enter = Mathf.Clamp01(local / .18f), alpha = Mathf.Clamp01((1.5f - time) / .22f);
            float zoom = Mathf.Lerp(attack ? 1.34f : .84f, 1, DuelUiArt.EaseOutBack(enter));

            Matrix4x4 matrix = GUI.matrix; Color color = GUI.color;
            GUI.color = color * new Color(1, 1, 1, alpha);
            GUI.matrix = matrix * Matrix4x4.Translate(new Vector3(720, 325, 0)) * Matrix4x4.Scale(new Vector3(zoom, zoom, 1)) * Matrix4x4.Translate(new Vector3(-720, -325, 0));

            if (attack)
            {
                DuelUiArt.Rotated(new Rect(210, -90, 1020, 840), DuelUiArt.SpeedLines, new Color(1f, .92f, .68f, .28f), time * 18f);
                DuelUiArt.Rotated(new Rect(560, 165, 320, 320), DuelUiArt.Burst, Alpha(Gold, .34f), -8f);
            }

            DuelUiArt.SkewPanel(new Rect(attack ? 446 : 422, 272, attack ? 548 : 596, 104),
                new Color(.045f, .035f, .095f, .90f), attack ? Gold : Pink, 38f, 3f, new Vector2(6, 6), .12f);
            Slash(new Rect(440, 372, 560, 4), attack ? Cyan : Gold, 12f);

            AnimeDisplay(new Rect(260, 218, 920, 184), attack ? fight : ready, attack ? 148 : 136,
                White, attack ? Gold : DuelUiArt.P1Blush, 4.5f, TextAnchor.MiddleCenter,
                attack ? new Color(.55f, .12f, .24f, .95f) : new Color(.12f, .20f, .45f, .95f));

            DuelUiArt.SkewPanel(new Rect(470, 398, 500, 32), Alpha(Ink, .88f), Gold, 12f, 1.5f, Vector2.zero, 0f);
            Text(new Rect(480, 398, 480, 32), "✦  " + subtitle + "  ✦", 16, Gold, TextAnchor.MiddleCenter, true);

            GUI.matrix = matrix; GUI.color = color;
        }

        void Result(DollFightDemo demo, DuelArtDirection art)
        {
            var frame = demo.CurrentFrame;
            Color accent = frame.matchWinner < 0 ? Gold : PlayerColor(frame.matchWinner);
            Color light = frame.matchWinner < 0 ? DuelUiArt.AnimeGoldHot : PlayerLight(frame.matchWinner);
            bool knockout = frame.IsRoundKnockout || (!demo.LiveMode && demo.KnockoutMode);

            if (knockout && finishAge < 1.15f)
            {
                float enter = Mathf.Clamp01(finishAge / .22f), outAlpha = Mathf.Clamp01((1.15f - finishAge) / .20f);
                float zoom = Mathf.Lerp(1.85f, 1, DuelUiArt.EaseOutBack(enter));
                Matrix4x4 matrix = GUI.matrix; Color color = GUI.color;
                GUI.color = color * new Color(1, 1, 1, outAlpha);
                GUI.matrix = matrix * Matrix4x4.Translate(new Vector3(720, 355, 0)) * Matrix4x4.Scale(new Vector3(zoom, zoom, 1)) * Matrix4x4.Translate(new Vector3(-720, -355, 0));

                DuelUiArt.Rotated(new Rect(180, -80, 1080, 880), DuelUiArt.SpeedLines, new Color(1f, .92f, .76f, .36f), finishAge * 20f);
                DuelUiArt.Rotated(new Rect(470, 105, 500, 500), DuelUiArt.Burst, Alpha(accent, .48f), -6f);
                DuelUiArt.SkewPanel(new Rect(320, 268, 800, 164), new Color(.04f, .03f, .085f, .92f), Gold, 68f, 3.5f, new Vector2(8, 8), .14f);

                string result = frame.roundReason == "double_ko" ? "DOUBLE K.O." : "K.O.";
                int size = frame.roundReason == "double_ko" ? 148 : 264;
                AnimeDisplay(new Rect(240, 168, 960, 320), result, size, White, Gold, 5.2f, TextAnchor.MiddleCenter, accent);

                GUI.matrix = matrix; GUI.color = color;
                return;
            }

            int leftPlayer = sides.PlayerAtSide(0);
            var left = demo.MatchStats(leftPlayer);
            var right = demo.MatchStats(1 - leftPlayer);
            if (left != null && right != null)
            {
                MatchReport(demo, art, frame, leftPlayer, left, right);
                RematchButton(demo);
                return;
            }

            // Archived recordings without the match ledger retain their original victory card.
            DuelUiArt.Draw(new Rect(340, 170, 760, 400), DuelUiArt.Glow, Alpha(accent, .28f));
            var card = new Rect(400, 218, 640, 298);
            DuelUiArt.SkewPanel(card, new Color(.045f, .038f, .098f, .96f), accent, 26f, 3f, new Vector2(7, 7), .10f);
            Slash(new Rect(card.x + 18, card.y + 6, card.width - 36, 3), Gold, 26f);

            Texture winPortrait = frame.matchWinner >= 0 && art != null ? art.Portrait(frame.matchWinner) : null;
            if (winPortrait != null)
            {
                var pRect = new Rect(card.x + 34, card.y + 48, 96, 128);
                Fill(new Rect(pRect.x + 3, pRect.y + 3, pRect.width, pRect.height), Alpha(accent, .45f));
                Fill(pRect, new Color(.09f, .08f, .18f));
                DuelUiArt.Draw(pRect, DuelUiArt.Glow, Alpha(accent, .38f));
                GUI.DrawTexture(pRect, winPortrait, ScaleMode.ScaleToFit, true);
                DuelUiArt.Frame(pRect, Gold, 2f);
            }

            float textX = winPortrait != null ? card.x + 146 : card.x + 30;
            float textW = winPortrait != null ? card.width - 176 : card.width - 60;
            var align = winPortrait != null ? TextAnchor.MiddleLeft : TextAnchor.MiddleCenter;

            Text(new Rect(textX, 240, textW, 24), knockout ? "★  KNOCKOUT FINISH  ·  决胜终局  ★" : "★  MATCH RESULT  ·  对局结算  ★",
                12, Gold, align, true);
            AnimeDisplay(new Rect(textX, 266, textW, 92),
                frame.matchWinner < 0 ? "DRAW GAME" : $"PLAYER {frame.matchWinner + 1} WINS!",
                winPortrait != null ? 64 : 74, White, Gold, 3.6f, align, accent);

            string name = frame.matchWinner < 0 ? "" : demo.SelectedCharacter(frame.matchWinner).displayName;
            Text(new Rect(textX, 358, textW, 30),
                frame.matchWinner < 0 ? frame.matchLabel : $"✦  {name}   //   {frame.matchLabel}", 17, light, align, true);

            RematchButton(demo);
            Text(new Rect(480, 476, 480, 22), "R  重新开始     ·     T  返回选角     ·     Esc  演出设置", 12, Muted, TextAnchor.MiddleCenter);
        }

        void RematchButton(DollFightDemo demo)
        {
            bool report = demo.MatchStats(0) != null && demo.MatchStats(1) != null;
            if (Button(new Rect(575, report ? 621 : 418, 290, 48), "★  再战一局   /   REMATCH", primary: true))
                demo.Restart();
        }

        void MatchReport(DollFightDemo demo, DuelArtDirection art, DuelFrame frame, int leftPlayer,
            DuelMatchStats left, DuelMatchStats right)
        {
            int rightPlayer = 1 - leftPlayer;
            Color accent = frame.matchWinner >= 0 ? PlayerColor(frame.matchWinner) : Gold;
            DuelUiArt.SkewPanel(new Rect(352, 169, 736, 538), Alpha(Ink, .97f), accent, 16f, 2f, new Vector2(5, 5), .06f);

            string verdict = frame.matchWinner < 0 ? "DRAW GAME" : $"P{frame.matchWinner + 1} WINS!";
            AnimeDisplay(new Rect(610, 181, 220, 46), verdict, 39, White, Gold, 2f, TextAnchor.MiddleCenter);
            if (frame.wins?.Length == 2)
                Number(new Rect(630, 221, 180, 47), $"{frame.wins[leftPlayer]}  –  {frame.wins[rightPlayer]}", 39);
            Text(new Rect(608, 269, 224, 23), string.IsNullOrEmpty(frame.roundLabel) ? "全场战绩" : frame.roundLabel,
                15, Muted, TextAnchor.MiddleCenter);
            ReportPlayer(demo, art, leftPlayer, false, left, frame.matchWinner);
            ReportPlayer(demo, art, rightPlayer, true, right, frame.matchWinner);
            Fill(new Rect(393, 302, 654, 1), Alpha(White, .23f));

            ComparisonRow(316, "最高连击", left.MaxCombo, right.MaxCombo, leftPlayer);
            ComparisonRow(358, "精准拨挡", left.Parries, right.Parries, leftPlayer);
            ComparisonRow(400, "完美闪避", left.PerfectDodges, right.PerfectDodges, leftPlayer);
            ComparisonRow(442, "爆头次数", left.Headshots, right.Headshots, leftPlayer);
            ComparisonRow(484, "破防次数", left.GuardBreaks, right.GuardBreaks, leftPlayer);
            ComparisonRow(526, "总伤害", left.TotalDamage, right.TotalDamage, leftPlayer);
            ComparisonRow(568, "出拳命中率", left.PunchAccuracy, right.PunchAccuracy, leftPlayer,
                AccuracyLabel(left), AccuracyLabel(right), 1f);

            Text(new Rect(500, 677, 440, 21), "R  再战     ·     T  返回选角     ·     Esc  演出设置", 13, Muted, TextAnchor.MiddleCenter);
        }

        void ReportPlayer(DollFightDemo demo, DuelArtDirection art, int player, bool right, DuelMatchStats stats, int winner)
        {
            Color team = PlayerColor(player);
            var align = right ? TextAnchor.MiddleRight : TextAnchor.MiddleLeft;
            var portrait = art != null ? art.Portrait(player) : null;
            float x = right ? 829 : 395;
            float width = 216;
            if (portrait != null)
            {
                var rect = new Rect(right ? 976 : x, 193, 69, 90);
                Fill(rect, DuelUiArt.TeamDeep(player));
                GUI.DrawTexture(rect, portrait, ScaleMode.ScaleToFit, true);
                Fill(new Rect(rect.x, rect.yMax - 3, rect.width, 3), team);
                if (!right) x += 78;
                width -= 78;
            }
            Display(new Rect(x, 190, width, 24), $"P{player + 1}", 22, team, align);
            Text(new Rect(x, 219, width, 28), demo.SelectedCharacter(player).displayName, 18, White, align, true);
            Text(new Rect(x, 254, width, 30), stats.Title(player == winner), 22, PlayerLight(player), align, true);
        }

        static string AccuracyLabel(DuelMatchStats stats) => stats.PunchAttempts == 0
            ? "未出拳"
            : $"{Mathf.RoundToInt(stats.PunchAccuracy * 100f)}% ({stats.PunchHits}/{stats.PunchAttempts})";

        void ComparisonRow(float y, string name, float left, float right, int leftPlayer,
            string leftLabel = null, string rightLabel = null, float scale = 0)
        {
            float maximum = scale > 0 ? scale : Mathf.Max(1f, Mathf.Max(left, right));
            float leftWidth = 154f * Mathf.Clamp01(left / maximum);
            float rightWidth = 154f * Mathf.Clamp01(right / maximum);
            float barY = y + 14;
            Fill(new Rect(500, barY, 154, 6), Alpha(White, .14f));
            Fill(new Rect(786, barY, 154, 6), Alpha(White, .14f));
            if (leftWidth > 0) Fill(new Rect(654 - leftWidth, barY, leftWidth, 6), PlayerColor(leftPlayer));
            if (rightWidth > 0) Fill(new Rect(786, barY, rightWidth, 6), PlayerColor(1 - leftPlayer));
            Text(new Rect(655, y, 130, 33), name, 17, White, TextAnchor.MiddleCenter);
            Text(new Rect(375, y, 115, 33), leftLabel ?? left.ToString("0"), leftLabel == null ? 21 : 15,
                PlayerLight(leftPlayer), TextAnchor.MiddleRight, true);
            Text(new Rect(950, y, 115, 33), rightLabel ?? right.ToString("0"), rightLabel == null ? 21 : 15,
                PlayerLight(1 - leftPlayer), TextAnchor.MiddleLeft, true);
        }

        void RoundResult(DuelFrame frame)
        {
            Color accent = frame.roundWinner < 0 ? Gold : PlayerColor(frame.roundWinner);
            DuelUiArt.SkewPanel(new Rect(415, 264, 610, 134), PanelInk, accent, 26f, 2.5f, new Vector2(5, 5), .10f);
            string result = frame.roundReason == "double_ko" ? "DOUBLE K.O." : frame.roundWinner < 0 ? "ROUND DRAW" : $"PLAYER {frame.roundWinner + 1} TAKES IT!";
            AnimeDisplay(new Rect(425, 268, 590, 78), result, 52, White, Gold, 3.0f, TextAnchor.MiddleCenter, accent);
            Text(new Rect(445, 348, 550, 30), "✦  " + frame.roundLabel + "  ✦", 17, Gold, TextAnchor.MiddleCenter, true);
        }

        void Loading(DollFightDemo demo)
        {
            if (DuelParticleDirector.Enabled)
            {
                if (!loadingPrewarmed)
                {
                    loadingPrewarmed = true;
                    for (int i = 0; i < 32; i++)
                        loadingParticles.Emit(i % 2 == 0 ? DuelUiParticles.Kind.Sparkle : DuelUiParticles.Kind.Petal,
                            new Vector2(loadingParticles.Range(80, 1360), loadingParticles.Range(60, 750)),
                            new Vector2(loadingParticles.Range(-16, 24), loadingParticles.Range(-28, 36)),
                            loadingParticles.Range(7, 13), loadingParticles.Range(3f, 6f),
                            i % 3 == 0 ? Gold : i % 2 == 0 ? DuelUiArt.P1Blush : DuelUiArt.P2Ice,
                            age: loadingParticles.Range(0f, 2.5f));
                }
                float dt = Mathf.Min(Time.unscaledDeltaTime, .05f);
                loadingClock += dt * 6f;
                while (loadingClock >= 1f)
                {
                    loadingClock -= 1f;
                    loadingParticles.Emit(DuelUiParticles.Kind.Sparkle,
                        new Vector2(loadingParticles.Range(120, 1320), loadingParticles.Range(100, 700)),
                        new Vector2(0, loadingParticles.Range(-20, -8)),
                        loadingParticles.Range(7, 13), loadingParticles.Range(2f, 3.8f), Gold);
                }
                loadingParticles.Update(dt);
            }

            Fill(new Rect(0, 0, 1440, 810), Ink);
            DuelUiArt.Tiled(new Rect(0, 0, 1440, 810), DuelUiArt.Halftone, new Color(.55f, .45f, .85f, .06f), 150f);
            Slash(new Rect(-90, 170, 560, 520), Alpha(Pink, .11f), 220);
            Slash(new Rect(1030, 60, 520, 560), Alpha(Cyan, .11f), 220);
            DuelUiArt.Rotated(new Rect(420, 105, 600, 600), DuelUiArt.Ring, Alpha(Gold, .18f), Time.unscaledTime * 10f);

            if (DuelParticleDirector.Enabled) loadingParticles.Draw(.9f);

            Text(new Rect(100, 182, 1240, 30), demo.LiveMode ? "✦   LIVE RGB-D DUEL   ✦" : "✦   ANIME MOTION SHOWCASE   ✦", 14, Gold, TextAnchor.MiddleCenter, true);
            AnimeDisplay(new Rect(100, 224, 1240, 164), "DOLL // FIGHT", 128, White, Gold, 4.4f, TextAnchor.MiddleCenter, new Color(.35f, .06f, .24f, .9f));
            Slash(new Rect(590, 392, 260, 5), Gold, 8);
            Text(new Rect(100, 422, 1240, 35), "正在唤醒角色与舞台特效…", 21, White, TextAnchor.MiddleCenter, true);
            Text(new Rect(200, 468, 1040, 55), demo.status, 14, Muted, TextAnchor.MiddleCenter);

            Slash(new Rect(500, 552, 440, 6), new Color(.16f, .15f, .28f), 4f);
            float barX = 500 + Mathf.PingPong(Time.unscaledTime * 220, 340);
            Slash(new Rect(barX, 552, 100, 6), Gold, 4f);
            DuelUiArt.Draw(new Rect(barX + 86, 543, 24, 24), DuelUiArt.Sparkle, White);

            if (!demo.LiveMode)
                Text(new Rect(100, 719, 1240, 28), "LOCAL AVATARS   ·   ANIME SHADERS & PARTICLES   ·   NATIVE UNITY", 11, Muted, TextAnchor.MiddleCenter);
        }

        void Toolbar(DollFightDemo demo)
        {
            Matrix4x4 old = GUI.matrix;
            float scale = Screen.width / 1440f, height = DuelPresentationLayout.ToolbarHeight(Screen.width) / scale;
            GUI.matrix = Matrix4x4.TRS(new Vector3(0, Screen.height - height * scale, 0), Quaternion.identity, new Vector3(scale, scale, 1));
            Fill(new Rect(0, 0, 1440, height), new Color(.038f, .032f, .072f, 1f));
            Fill(new Rect(0, 0, 1440, 1.5f), new Color(.32f, .28f, .48f));
            Slash(new Rect(0, 0, 260, 2f), Pink, 6f);
            Slash(new Rect(1180, 0, 260, 2f), Cyan, -6f);

            float y = (height - 34) * .5f;
            bool enabled = GUI.enabled;
            GUI.enabled = enabled && demo.Ready;
            bool running = demo.LiveMode ? !demo.LivePaused : demo.playing;
            string playLabel = running ? "暂停  Ⅱ" : demo.LiveMode ? "继续  ▶" : "播放  ▶";
            if (Button(new Rect(24, y, 106, 34), playLabel, running)) demo.TogglePlayback();
            if (Button(new Rect(138, y, 96, 34), "重新开始")) demo.Restart();

            if (demo.LiveMode)
            {
                Text(new Rect(248, y, 590, 34), demo.LivePartyMode ? "✦  派对快打 · 单局 55 秒" : "✦  标准竞技 · 三局两胜 · 每局 55 秒",
                    14, Muted, TextAnchor.MiddleCenter);
            }
            else
            {
                Number(new Rect(250, y, 196, 34), $"{Clock(demo.DisplaySeconds(demo.time), false)} / {Clock(demo.DisplaySeconds(demo.RegulationDuration))}", 19, Gold, TextAnchor.MiddleLeft);
                float regulationSeconds = demo.DisplaySeconds(demo.RegulationDuration);
                string regulationLabel = (regulationSeconds <= 60 ? "展示短局 " : "常规对决 ") + Clock(regulationSeconds);
                Text(new Rect(454, y, 384, 34), demo.KnockoutMode ? (demo.CurrentFrame?.overtime == true ? "★ 加时 · HP 归零决胜" : regulationLabel + " · HP 归零决胜") : "三回合对决", 13, Muted, TextAnchor.MiddleCenter);
            }

            if (Button(new Rect(852, y, 114, 34), "粒子  P", DuelParticleDirector.Enabled))
                DuelParticleDirector.Enabled = !DuelParticleDirector.Enabled;
            if (Button(new Rect(974, y, 130, 34), "玩家视角  V", demo.showPlayerViews))
                demo.TogglePlayerViews();
            GUI.enabled = enabled;
            if (Button(new Rect(1112, y, 120, 34), "设置  Esc", SettingsOpen))
                SettingsOpen = !SettingsOpen;

            Number(new Rect(1244, y, 172, 34), demo.Ready ? (demo.LiveMode ? $"{demo.Fps:0} FPS" : $"{demo.Fps:0} FPS  /  {demo.speed:0.##}×") : "LOADING", 17, Muted, TextAnchor.MiddleRight);
            GUI.matrix = old; GUI.enabled = enabled;
        }

        void Settings(DollFightDemo demo)
        {
            Matrix4x4 old = GUI.matrix; Color oldColor = GUI.color; bool enabled = GUI.enabled;
            float width = 456, height = demo.LiveMode ? 700 : debugOpen ? 862 : 550;
            float available = Screen.height - DuelPresentationLayout.ToolbarHeight(Screen.width) - 30;
            float scale = Mathf.Min(1, (Screen.width - 32) / width, available / height);
            GUI.color = oldColor * new Color(1, 1, 1, settingsFade);
            Fill(new Rect(0, 0, Screen.width, Screen.height - DuelPresentationLayout.ToolbarHeight(Screen.width)), Alpha(Ink, .36f));

            float slide = (1 - settingsFade) * 28;
            GUI.matrix = Matrix4x4.TRS(new Vector3(Screen.width - (width + 20 - slide) * scale,
                Screen.height - DuelPresentationLayout.ToolbarHeight(Screen.width) - (height + 15) * scale, 0), Quaternion.identity, new Vector3(scale, scale, 1));
            GUI.enabled = enabled && SettingsOpen;

            Fill(new Rect(6, 6, width, height), new Color(0, 0, 0, .5f));
            Fill(new Rect(0, 0, width, height), new Color(.048f, .040f, .098f, .99f));
            DuelUiArt.Tiled(new Rect(0, 0, width, 84), DuelUiArt.Halftone, Alpha(Cyan, .10f), 110f);
            Fill(new Rect(0, 0, 4, height), Gold);
            Fill(new Rect(0, 0, width, 2), Cyan);

            Text(new Rect(26, 16, 330, 32), "选角与动漫演出设置", 22, White, bold: true);
            Text(new Rect(27, 48, 330, 20), "CHARACTERS  //  ANIME PRESENTATION", 10, Gold);
            if (Button(new Rect(390, 20, 40, 36), "×")) SettingsOpen = false;

            var feedback = demo.Feedback;
            if (feedback != null)
            {
                if (Button(new Rect(26, 84, 196, 36), "声音  M    " + (feedback.soundEnabled ? "开" : "关"), feedback.soundEnabled))
                    feedback.soundEnabled = !feedback.soundEnabled;
                if (Button(new Rect(234, 84, 196, 36), "震屏  N    " + (feedback.shakeEnabled ? "开" : "关"), feedback.shakeEnabled))
                    feedback.shakeEnabled = !feedback.shakeEnabled;
                if (Button(new Rect(26, 128, 196, 36), "粒子  P    " + (DuelParticleDirector.Enabled ? "开" : "关"), DuelParticleDirector.Enabled))
                    DuelParticleDirector.Enabled = !DuelParticleDirector.Enabled;
                if (Button(new Rect(234, 128, 196, 36), "动漫后期  G    " + (DuelScreenEffects.Enabled ? "开" : "关"), DuelScreenEffects.Enabled))
                    DuelScreenEffects.Enabled = !DuelScreenEffects.Enabled;

                Text(new Rect(26, 169, 112, 26), "总音量", 14, Muted);
                Number(new Rect(366, 169, 64, 26), $"{feedback.volume * 100:0}%", 19, White, TextAnchor.MiddleRight);
                feedback.volume = Slider(new Rect(144, 172, 206, 24), feedback.volume, 1);

                Text(new Rect(26, 201, 112, 26), "背景音乐", 14, Muted);
                Number(new Rect(366, 201, 64, 26), $"{DuelSoundscape.MusicLevel * 100:0}%", 19, White, TextAnchor.MiddleRight);
                DuelSoundscape.MusicLevel = Slider(new Rect(144, 204, 206, 24), DuelSoundscape.MusicLevel, 1);

                Text(new Rect(26, 233, 112, 26), "打击与粒子强度", 14, Muted);
                Number(new Rect(366, 233, 64, 26), $"{feedback.intensity:0.0}×", 19, Gold, TextAnchor.MiddleRight);
                feedback.intensity = Slider(new Rect(144, 236, 206, 24), feedback.intensity, 1.5f);
            }

            Fill(new Rect(26, 268, 404, 1), new Color(.28f, .25f, .44f));
            if (demo.Ready)
            {
                if (Button(new Rect(26, 284, 404, 44), "★  角色选择   /   CHARACTER SELECT", primary: true))
                    demo.OpenCharacterSelection();
                if (Button(new Rect(26, 338, 404, 42), "场地选择   /   STAGE SELECT"))
                    demo.OpenStageSelection();
                Text(new Rect(26, 386, 404, 24), "T  返回角色选择  ·  支持双方选择同一角色镜像对战", 12, Muted);
            }

            Fill(new Rect(26, 422, 404, 1), new Color(.28f, .25f, .44f));
            if (demo.LiveMode)
            {
                Text(new Rect(26, 434, 404, 24), "赛制与规则  ·  修改后自动重新开局", 13, Gold);
                if (Button(new Rect(26, 466, 196, 38), "标准 · 三局两胜", !demo.LivePartyMode) && demo.LivePartyMode)
                    demo.SetLiveOptions(false, demo.LiveRingOut);
                if (Button(new Rect(234, 466, 196, 38), "派对 · 单局快打", demo.LivePartyMode) && !demo.LivePartyMode)
                    demo.SetLiveOptions(true, demo.LiveRingOut);

                bool canEdit = GUI.enabled, cloud = demo.SelectedStageId == "cloud";
                GUI.enabled = canEdit && cloud;
                if (Button(new Rect(26, 514, 196, 38), cloud ? "推落出界    " + (demo.LiveRingOut ? "开" : "关") : "推落出界 · 云台专用", cloud && demo.LiveRingOut))
                    demo.SetLiveOptions(demo.LivePartyMode, !demo.LiveRingOut);
                GUI.enabled = canEdit;

                if (Button(new Rect(26, 574, 196, 38), "判定体  B", demo.showHitboxes)) demo.showHitboxes = !demo.showHitboxes;
                if (Button(new Rect(234, 574, 196, 38), "自身手脚  H", demo.showSelf)) demo.showSelf = !demo.showSelf;
            }
            else if (Button(new Rect(26, 438, 404, 38), debugOpen ? "排练工具    −" : "排练工具    +", debugOpen))
            {
                debugOpen = !debugOpen;
            }

            if (!demo.LiveMode && debugOpen)
            {
                if (Button(new Rect(26, 492, 196, 36), "下一次交锋")) demo.SkipToNextContact();
                if (Button(new Rect(234, 492, 196, 36), "下一次命中")) demo.SkipToNextContact(true);
                if (Button(new Rect(26, 538, 404, 36), "跳至终局")) demo.SkipToFinish();
                if (Button(new Rect(26, 584, 196, 36), "判定体  B", demo.showHitboxes)) demo.showHitboxes = !demo.showHitboxes;
                if (Button(new Rect(234, 584, 196, 36), "自身手脚  H", demo.showSelf)) demo.showSelf = !demo.showSelf;
                if (Button(new Rect(26, 630, 196, 36), "播放速度  " + demo.speed.ToString("0.##") + "×")) demo.CycleSpeed();
                if (feedback != null && Button(new Rect(234, 630, 196, 36), "手柄震动  " + (feedback.hapticsEnabled ? "开" : "关"), feedback.hapticsEnabled))
                    feedback.hapticsEnabled = !feedback.hapticsEnabled;

                Text(new Rect(26, 682, 404, 26), $"调试时间轴   {demo.DisplaySeconds(demo.time):0.0} / {demo.DisplaySeconds(demo.Duration):0.0}s", 14, Muted);
                float next = Slider(new Rect(26, 718, 404, 24), demo.time, demo.Duration);
                if (Mathf.Abs(next - demo.time) > .001f) demo.Seek(next);
                Text(new Rect(26, 750, 404, 28), demo.CurrentFrame?.intent, 12, Muted);
            }

            Text(new Rect(26, height - 34, 404, 24),
                demo.LiveMode ? "Space 暂停  ·  R 重开  ·  P 粒子  ·  G 后期  ·  V 视角  ·  Esc 关闭" : "Space 播放  ·  R 重开  ·  P 粒子  ·  G 后期  ·  V 视角  ·  Esc 关闭",
                12, Muted);
            GUI.color = oldColor; GUI.matrix = old; GUI.enabled = enabled;
        }
    }
}
