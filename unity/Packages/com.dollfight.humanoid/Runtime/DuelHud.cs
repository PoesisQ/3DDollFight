using UnityEngine;

namespace DollFight
{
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

        // Rails, portraits and first-person windows follow the player slots throughout the match.
        public int DisplaySide(DollFightDemo demo, int player) => player;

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
                        bool right = i == 1;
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
                            bool right = p == 1;
                            float railX = right ? 1204f : 108f;
                            hudParticles.Emit(hudParticles.Range(0f, 1f) < .55f ? DuelUiParticles.Kind.Spark : DuelUiParticles.Kind.Sparkle,
                                new Vector2(railX + hudParticles.Range(4f, 122f), 124f),
                                new Vector2(hudParticles.Range(-14f, 14f), hudParticles.Range(-56f, -22f)),
                                hudParticles.Range(4.5f, 9f), hudParticles.Range(.40f, .82f),
                                Color.Lerp(Gold, new Color(1f, .52f, .14f), hudParticles.Range(0f, .45f)));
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

        void GlowDisplay(Rect rect, string text, int size, Color top, Color bottom, Color glow,
            float glowRadius = 4.2f, float glowAlpha = .40f, TextAnchor align = TextAnchor.MiddleLeft, bool metallicBevel = false)
        {
            label.font = displayFont != null ? displayFont : fallback;
            label.fontSize = size;
            label.fontStyle = FontStyle.Normal;
            label.alignment = align;
            DuelUiArt.GlowGradientLettering(rect, text, label, top, bottom, glow, glowRadius, glowAlpha, metallicBevel);
        }

        void GlowNumber(Rect rect, string text, int size, Color top, Color bottom, Color glow,
            float glowRadius = 3.8f, float glowAlpha = .38f, TextAnchor align = TextAnchor.MiddleCenter, bool metallicBevel = false)
        {
            label.font = numberFont != null ? numberFont : fallback;
            label.fontSize = size;
            label.fontStyle = FontStyle.Normal;
            label.alignment = align;
            DuelUiArt.GlowGradientLettering(rect, text, label, top, bottom, glow, glowRadius, glowAlpha, metallicBevel);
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
            // Borderless fullscreen HUD — no opaque letterbox bars or bottom engineering toolbar.
            Matrix4x4 old = GUI.matrix;
            bool enabled = GUI.enabled;
            float scale = Mathf.Min(arena.width / 1440f, arena.height / 810f);
            float viewH = arena.height / Mathf.Max(.001f, scale);
            float offsetX = arena.x + (arena.width - 1440f * scale) * .5f;
            if (repaint)
            {
                GUI.matrix = Matrix4x4.TRS(new Vector3(offsetX, arena.y, 0), Quaternion.identity, new Vector3(scale, scale, 1));
                GUI.enabled = enabled && !SettingsOpen;
                if (demo.Ready) ArenaHud(demo, viewH); else Loading(demo, viewH);

                if (demo.PlayerViewsVisible && demo.Ready)
                {
                    Rect viewBounds = new Rect(0, 0, 1440f, viewH);
                    for (int i = 0; i < 2; i++)
                    {
                        Rect inset = DuelPresentationLayout.PlayerView(viewBounds, DisplaySide(demo, i));
                        Color team = PlayerColor(i);
                        DuelUiArt.Frame(new Rect(inset.x - 1, inset.y - 1, inset.width + 2, inset.height + 2), Alpha(Ink, .88f), 2f);
                        DuelUiArt.CornerBrackets(new Rect(inset.x - 3, inset.y - 3, inset.width + 6, inset.height + 6), team, 16f, 2.5f);
                        DuelUiArt.SkewGlowPanel(new Rect(inset.x + 6, inset.y + 6, 162, 24), Alpha(Ink, .74f), team, 8f, .35f, 1.4f, false);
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
                GUI.matrix = Matrix4x4.TRS(new Vector3(offsetX, arena.y, 0), Quaternion.identity, new Vector3(scale, scale, 1));
                GUI.enabled = enabled && !SettingsOpen;
                RematchButton(demo);
                GUI.matrix = old;
                GUI.enabled = enabled;
            }

            GUI.enabled = enabled;
            if (settingsFade > 0) Settings(demo);
        }

        void ArenaHud(DollFightDemo demo, float viewH)
        {
            var f = demo.CurrentFrame;
            bool live = demo.LiveMode;

            // Transparent floating top chrome — open night sky & cranes extend to the top edge
            DuelUiArt.Fill(new Rect(20, 31, 560, 1f), new Color(1f, .82f, .62f, .20f));
            DuelUiArt.Fill(new Rect(860, 31, 560, 1f), new Color(.55f, .86f, 1f, .20f));

            DuelUiArt.Draw(new Rect(18, 5, 28, 28), DuelUiArt.Glow, Alpha(Gold, .42f));
            DuelUiArt.Draw(new Rect(23, 10, 18, 18), DuelUiArt.Sparkle, DuelUiArt.AnimeGoldHot);
            GlowDisplay(new Rect(45, 4, 152, 28), "DOLL FIGHT", 24, White, Gold, Gold, 3.2f, .38f);

            if (live)
            {
                string modeTag = demo.LiveSingleCamera ? "RGB-D · 单摄练习" : "RGB-D · 双摄体感对战";
                var modePill = new Rect(184, 8, 154, 20);
                DuelUiArt.SkewGlowPanel(modePill, new Color(.05f, .07f, .16f, .46f), Alpha(Cyan, .62f), 8f, .20f, 1.1f, false);
                Text(modePill, modeTag, 11, DuelUiArt.P2Ice, TextAnchor.MiddleCenter);
            }

            // Clean top-right venue badge only (no debug/test rule suffixes)
            string venue = StageCatalog.Get(demo.SelectedStageId).displayName;
            var venuePill = new Rect(1262, 8, 154, 21);
            DuelUiArt.SkewGlowPanel(venuePill, new Color(.05f, .07f, .16f, .46f), Alpha(White, .42f), -8f, .16f, 1.1f, false);
            Text(new Rect(venuePill.x + 8, venuePill.y, venuePill.width - 16, venuePill.height),
                $"✦  {venue}", 11, White, TextAnchor.MiddleCenter, true);

            var art = ArtDirection(demo);
            for (int player = 0; player < 2; player++)
            {
                string name = demo.SelectedCharacter(player).displayName;
                Fighter(f, player, DisplaySide(demo, player) == 1, name, art != null ? art.Portrait(player) : null,
                    live ? !demo.LivePartyMode : !demo.KnockoutMode, live);
            }

            if (live)
            {
                LiveRoundHud(demo, f, viewH);
                if (demo.ActiveUltimateArt != null)
                    DrawUltimateBanner(demo.ActiveUltimateArt, viewH);
                return;
            }

            string roundHeader = demo.KnockoutMode ? "KNOCKOUT" : $"ROUND {f?.round ?? 1}";
            float remaining = demo.KnockoutMode ? Mathf.Max(0, demo.RegulationDuration - demo.time) : f?.roundRemaining ?? 30;
            float seconds = demo.DisplaySeconds(remaining);
            string clockText = demo.KnockoutMode ? Clock(seconds) : Mathf.CeilToInt(seconds).ToString("00");
            bool urgent = seconds <= 15f || f?.overtime == true;
            string phaseText = f?.overtime == true ? "★ 加时决胜" : "HP 归零决胜";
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
        }

        void DrawCenterClock(string roundTitle, string clockText, string phaseText, bool urgent, bool wideClock)
        {
            Color crestGold = urgent ? DangerCoral : Gold;
            Color crestHot = urgent ? Color.Lerp(Gold, DangerCoral, .5f + .5f * Mathf.Sin(Time.unscaledTime * 8f)) : DuelUiArt.AnimeGoldHot;

            // Soft golden atmospheric crest glow + symmetrical metallic wings
            DuelUiArt.Draw(new Rect(612, 0, 216, 128), DuelUiArt.Glow, Alpha(crestGold, .28f));
            DuelUiArt.Draw(new Rect(586, 4, 268, 66), DuelUiArt.RoundCrestWings, urgent ? new Color(1f, .52f, .42f, 1f) : Color.white);

            // Center frosted-glass chamfered timer core
            var coreRect = new Rect(654, 34, 132, 62);
            DuelUiArt.HudPanel(coreRect, new Color(.05f, .05f, .11f, .72f), crestGold, .52f, 18f, false, .12f);

            // Top metallic ROUND 1 badge perched cleanly on the wings
            var roundRect = new Rect(662, 11, 116, 22);
            DuelUiArt.SkewGlowPanel(roundRect, new Color(.14f, .10f, .05f, .88f), crestHot, 8f, .36f, 1.6f, false);
            Text(roundRect, roundTitle, 11, crestHot, TextAnchor.MiddleCenter, true);

            // Subtle metallic flanking ticks beside the countdown digits
            Fill(new Rect(coreRect.x + 12, coreRect.center.y - 10, 3, 20), Alpha(crestGold, .65f));
            Fill(new Rect(coreRect.xMax - 15, coreRect.center.y - 10, 3, 20), Alpha(crestGold, .65f));

            GlowNumber(new Rect(coreRect.x - 8, coreRect.y - 2, coreRect.width + 16, coreRect.height + 4),
                clockText, wideClock ? 40 : 48, White, crestHot, crestGold, 4.2f, .44f, TextAnchor.MiddleCenter, true);

            // Sleek translucent phase ribbon underneath
            var phaseRect = new Rect(652, 100, 136, 22);
            DuelUiArt.SkewGlowPanel(phaseRect, new Color(.05f, .055f, .12f, .74f), urgent ? Gold : Alpha(Gold, .55f), 6f, .24f, 1.2f, false);
            Text(phaseRect, phaseText, 11, urgent ? crestHot : White, TextAnchor.MiddleCenter, urgent);
        }

        void LiveRoundHud(DollFightDemo demo, DuelFrame frame, float viewH)
        {
            bool waiting = frame == null || frame.roundState == "waiting";
            bool ready = frame?.roundState == "ready", overtime = frame?.overtime == true;
            string roundHeader = demo.LivePartyMode ? "KNOCKOUT" : $"ROUND {frame?.round ?? 1}";
            float remaining = frame?.roundRemaining ?? 0;
            string clock = waiting ? "--" : overtime && demo.LivePartyMode ? "OT" : Mathf.CeilToInt(Mathf.Max(0, remaining)).ToString("00");
            bool urgent = !waiting && (overtime || remaining <= 10f);
            string phase = waiting ? "等待双方就位" : ready ? "归位准备" : frame?.roundState == "finished" ? "回合结算" :
                overtime ? (demo.LivePartyMode ? "★ KO 加时" : "★ 突然死亡") : "回合剩余";
            DrawCenterClock(roundHeader, clock, phase, urgent, false);

            if (frame?.upperBody == true)
            {
                var upperRect = new Rect(652, 128, 136, 22);
                DuelUiArt.SkewGlowPanel(upperRect, new Color(.05f, .07f, .14f, .72f), Cyan, 6f, .32f, 1.2f, false);
                DuelUiArt.Draw(new Rect(upperRect.x + 10, upperRect.y + 4, 14, 14), DuelUiArt.Sparkle, Cyan);
                Text(new Rect(upperRect.x + 24, upperRect.y, upperRect.width - 28, upperRect.height), "上半身模式", 11, DuelUiArt.P2Ice, TextAnchor.MiddleCenter, true);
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
                float bannerY = Mathf.Round(viewH * .38f);
                float pulse = 1f + (ready ? .045f * Mathf.Sin(Time.unscaledTime * 9f) : 0f);
                var bannerRect = new Rect(462, bannerY, 516, 110);
                Vector2 pivot = bannerRect.center;
                Matrix4x4 m = GUI.matrix;
                GUI.matrix = m * Matrix4x4.Translate(new Vector3(pivot.x, pivot.y, 0))
                    * Matrix4x4.Scale(new Vector3(pulse, pulse, 1))
                    * Matrix4x4.Translate(new Vector3(-pivot.x, -pivot.y, 0));

                // High-transparency holographic frosted glass banner with pink/cyan edges & camera reticle
                DuelUiArt.HoloBanner(bannerRect, ready ? Gold : Pink, ready ? Gold : Cyan, 24f, waiting || ready);
                string title = demo.LivePaused ? "PAUSED" : waiting ? "READY?" : Mathf.CeilToInt(Mathf.Max(1, remaining)).ToString();
                Color titleBottom = ready ? Gold : Color.Lerp(DuelUiArt.P2Ice, Gold, .48f);
                Color titleGlow = ready ? Gold : Color.Lerp(Cyan, Gold, .35f);
                GlowDisplay(new Rect(bannerRect.x + 10, bannerRect.y + 4, bannerRect.width - 20, 74),
                    title, 66, White, titleBottom, titleGlow, 5.5f, .46f, TextAnchor.MiddleCenter);

                string subtitle = demo.LivePaused ? "按 Space 继续对战  ·  Esc 打开菜单"
                    : !string.IsNullOrEmpty(hint) ? hint
                    : waiting ? "等待双方进入摄像头并完成校准" : "回到舒适格斗站位";
                Text(new Rect(bannerRect.x + 18, bannerRect.y + 74, bannerRect.width - 36, 26),
                    subtitle, 15, ready ? DuelUiArt.AnimeGoldHot : White, TextAnchor.MiddleCenter, true);
                GUI.matrix = m;

                // Aggregated camera calibration readiness indicators directly below the READY? glass box
                if (!demo.LivePaused && (waiting || ready))
                    DrawCalibrationDots(demo, bannerRect.yMax + 10f);
            }
            else if (!string.IsNullOrEmpty(hint))
            {
                float hy = Mathf.Min(viewH - 64f, demo.showPlayerViews ? 566f : viewH - 58f);
                DuelUiArt.SkewGlowPanel(new Rect(420, hy, 600, 26), new Color(.05f, .06f, .14f, .62f), Gold, 10f, .24f, 1.2f, false);
                Text(new Rect(432, hy, 576, 26), hint, 13, White, TextAnchor.MiddleCenter);
            }
        }

        void DrawCalibrationDots(DollFightDemo demo, float y)
        {
            bool p1Ready = demo.LivePlayerTracked(0);
            bool p2Ready = demo.LivePlayerTracked(1);
            var tray = new Rect(586, y, 268, 26);
            DuelUiArt.SkewGlowPanel(tray, new Color(.04f, .05f, .11f, .52f), Alpha(White, .28f), 10f, .12f, 1f, false);

            DrawCalibrationDot(tray.x + 20, y, p1Ready, "P1", Pink, DuelUiArt.P1Blush);
            DrawCalibrationDot(tray.x + 148, y, p2Ready, "P2", Cyan, DuelUiArt.P2Ice);
        }

        void DrawCalibrationDot(float x, float y, bool ready, string tag, Color team, Color light)
        {
            float dotSize = 11f;
            float dotY = y + (26f - dotSize) * .5f;
            if (ready)
            {
                DuelUiArt.Draw(new Rect(x - 6, dotY - 6, dotSize + 12, dotSize + 12), DuelUiArt.Glow, Alpha(team, .75f));
                DuelUiArt.Draw(new Rect(x, dotY, dotSize, dotSize), DuelUiArt.SoftDisc, Color.Lerp(team, White, .35f));
                Text(new Rect(x + 16, y, 104, 26), $"{tag} 已就绪", 12, light, TextAnchor.MiddleLeft, true);
            }
            else
            {
                float pulse = .55f + .35f * Mathf.Sin(Time.unscaledTime * 4.2f);
                DuelUiArt.Draw(new Rect(x - 4, dotY - 4, dotSize + 8, dotSize + 8), DuelUiArt.Glow, Alpha(team, .30f * pulse));
                DuelUiArt.Draw(new Rect(x, dotY, dotSize, dotSize), DuelUiArt.IconRingDot, Alpha(Color.Lerp(team, White, .45f), .85f));
                Text(new Rect(x + 16, y, 104, 26), $"{tag} 待校准", 12, new Color(.84f, .86f, .94f, .88f), TextAnchor.MiddleLeft);
            }
        }

        void DrawUltimateBanner(CharacterUltimate art, float viewH)
        {
            Color accent = art.color;
            var banner = new Rect(350, Mathf.Min(viewH - 96f, 678f), 740, 62);
            DuelUiArt.Draw(new Rect(280, banner.y - 28, 880, 120), DuelUiArt.Glow, Alpha(accent, .36f));
            DuelUiArt.SkewGlowPanel(banner, new Color(.05f, .04f, .11f, .78f), Gold, 22f, .52f, 2f, true);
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
            float x = right ? 828f : 108f;
            float px = right ? 1344f : 24f;
            float barW = 504f;
            Matrix4x4 matrix = GUI.matrix;
            float shake = Mathf.Clamp01(portraitShake[player] / .15f);
            if (shake > 0)
                GUI.matrix = matrix * Matrix4x4.Translate(new Vector3(
                    Mathf.Sin(Time.unscaledTime * 191 + player) * 4.2f * shake,
                    Mathf.Cos(Time.unscaledTime * 167 + player) * 2.2f * shake, 0));

            // Chamfered glowing tech portrait frame (no bulky square black box behind the health rail)
            Rect portraitFrame = new Rect(px, 38, 72, 86);
            DuelUiArt.HudPanel(portraitFrame, new Color(.06f, .065f, .14f, .80f), critical ? DangerCoral : accent, .60f, 14f, false, .14f);
            Rect portraitArea = new Rect(px + 4, 42, 64, 62);
            DuelUiArt.Draw(portraitArea, DuelUiArt.Glow, Alpha(accent, .28f));
            if (portrait != null) GUI.DrawTexture(portraitArea, portrait, ScaleMode.ScaleToFit, true);
            else GlowDisplay(portraitArea, $"{player + 1}", 44, White, light, accent, 3f, .4f, TextAnchor.MiddleCenter);
            if (hitFlash[player] > 0)
            {
                float hit = Mathf.Clamp01(hitFlash[player] / .22f);
                Fill(portraitArea, Alpha(DangerCoral, .22f * hit));
                DuelUiArt.Draw(new Rect(portraitFrame.x - 10, portraitFrame.y - 10,
                    portraitFrame.width + 20, portraitFrame.height + 20), DuelUiArt.Glow, Alpha(DangerCoral, .65f * hit));
            }
            // Integrated P1/P2 tag at bottom of chamfered portrait
            Fill(new Rect(px + 6, portraitFrame.yMax - 22, 60, 18), new Color(.03f, .035f, .09f, .88f));
            Fill(new Rect(px + 8, portraitFrame.yMax - 22, 56, 1.2f), Alpha(accent, .85f));
            Number(new Rect(px + 4, portraitFrame.yMax - 23, 64, 20), $"P{player + 1}", 16, light);

            // Fighter name & numeric HP perched cleanly along the upper edge of the health bar
            int nameFontSize = name.Length > 11 ? 24 : 29;
            GlowDisplay(new Rect(right ? x + 136 : x + 4, 34, 362, 32), name, nameFontSize, White, light, accent, 3.6f, .42f,
                right ? TextAnchor.MiddleRight : TextAnchor.MiddleLeft);

            Color hpLow = critical ? DangerCoral : light;
            GlowNumber(new Rect(right ? x + 6 : x + 382, 38, 116, 26),
                live ? $"{hp:0} / {maxHealth:0}" : hp.ToString("000"),
                live ? 21 : 24, White, hpLow, critical ? DangerCoral : accent, 2.8f, .34f,
                right ? TextAnchor.MiddleLeft : TextAnchor.MiddleRight);

            // Slanted cooling vent louver grille decoration along the top edge of the bar
            float ventStart = right
                ? (name.Length > 10 ? x + 128 : x + 236)
                : (name.Length > 10 ? x + 312 : x + 204);
            float ventCut = right ? -5f : 5f;
            for (int v = 0; v < 5; v++)
                Slash(new Rect(ventStart + v * 11f, 55, 6.5f, 5.5f), Alpha(light, .55f), ventCut);

            // Lean neon frosted-glass health bar (no bulky dark container panel)
            Rect bar = new Rect(x, 65, barW, 27);
            float barCut = right ? -12f : 12f;
            Color rimColor = hitFlash[player] > 0
                ? Color.Lerp(White, Gold, .35f)
                : critical
                    ? Color.Lerp(DangerCoral, Gold, .5f + .5f * Mathf.Sin(Time.unscaledTime * 9f))
                    : accent;

            DuelUiArt.Draw(new Rect(bar.x - 16, bar.y - 12, bar.width + 32, bar.height + 24), DuelUiArt.Glow, Alpha(rimColor, .30f));
            Slash(new Rect(bar.x - 2f, bar.y - 2f, bar.width + 4f, bar.height + 4f), Color.Lerp(rimColor, White, .28f), barCut);
            Slash(bar, new Color(.045f, .05f, .11f, .72f), barCut);

            // Glowing gold-coral damage trail
            float trailRatio = Mathf.Clamp01(trail[player] / maxHealth);
            if (trailRatio > 0f)
            {
                float tw = bar.width * trailRatio;
                Slash(new Rect(right ? bar.xMax - tw : bar.x, bar.y, tw, bar.height), new Color(1f, .86f, .48f, .86f), barCut);
            }

            // Luminous neon glass health fill with refraction highlight & inner glow
            float hpRatio = Mathf.Clamp01(hp / maxHealth);
            Color lifeMain = critical
                ? Color.Lerp(DangerCoral, new Color(1f, .55f, .18f), .45f + .45f * Mathf.Sin(Time.unscaledTime * 8f))
                : accent;
            Color lifeHighlight = critical ? Gold : light;
            Meter(bar, hpRatio, lifeMain, lifeHighlight, right);

            // Sleek mechanical lower accent rail under the health bar
            Slash(new Rect(right ? x + barW - 188 : x, 96, 188, 2.5f), Alpha(accent, .72f), right ? -6f : 6f);

            if (!live)
            {
                // Six slanted crystal guard segments
                const float gap = 5f;
                float segment = (barW - gap * 5f) / 6f;
                for (int j = 0; j < 6; j++)
                {
                    float sx = right ? x + barW - segment - j * (segment + gap) : x + j * (segment + gap);
                    var slot = new Rect(sx, 102, segment, 6);
                    float segCut = right ? -4f : 4f;
                    Slash(slot, new Color(.14f, .15f, .26f, .76f), segCut);
                    float charge = Mathf.Clamp01(guard * 6 - j);
                    if (charge > 0)
                    {
                        Rect fillSlot = new Rect(right ? slot.xMax - segment * charge : sx, 102, segment * charge, 6);
                        Slash(fillSlot, charge >= .99f ? Color.Lerp(accent, light, .35f) : Alpha(accent, .85f), segCut);
                        Slash(new Rect(fillSlot.x, fillSlot.y, fillSlot.width, 1.8f), Alpha(White, .52f), segCut);
                    }
                }
            }

            // Round win diamond gems tucked near inner edge below bar
            int wins = frame?.wins != null && frame.wins.Length > player ? frame.wins[player] : 0;
            int maxWins = live ? 2 : 3;
            for (int j = 0; showWins && j < maxWins; j++)
            {
                float gx = right ? x + 4 + j * 22 : x + barW - 22 - j * 22;
                var gemRect = new Rect(gx, live ? 98 : 112, 16, 16);
                bool earned = j < wins;
                if (earned)
                {
                    DuelUiArt.Draw(new Rect(gemRect.x - 5, gemRect.y - 5, 26, 26), DuelUiArt.Glow, Alpha(Gold, .55f));
                    DuelUiArt.Draw(gemRect, DuelUiArt.Diamond, Gold);
                    DuelUiArt.Draw(new Rect(gemRect.x + 2, gemRect.y + 2, 12, 12), DuelUiArt.Sparkle, White);
                }
                else
                {
                    DuelUiArt.Draw(gemRect, DuelUiArt.Diamond, new Color(.36f, .38f, .52f, .55f));
                }
            }

            // Live 5-cell golden energy gauge with rising flame aura & physical [W] keycap
            if (live && frame?.power != null && frame.power.Length > player)
            {
                int power = frame.power[player];
                bool used = frame.ultimateUsed[player];
                float ultimateCooldown = frame.ultimateCooldown[player];
                float comboCooldown = frame.comboCooldown[player];
                bool ready = power == LiveCombat.FullPower && !used && ultimateCooldown <= 0;
                bool comboReady = power >= LiveCombat.ComboCost && comboCooldown <= 0;
                float rail = right ? x + barW - 124f : x;
                float cellY = 122f;

                if (ready)
                {
                    float t = Time.unscaledTime;
                    float swayA = Mathf.Sin(t * 7.2f + player * 1.9f) * 3.5f;
                    float swayB = Mathf.Cos(t * 10.5f + player * 2.7f) * 2.5f;
                    float stretch = 1f + .14f * Mathf.Sin(t * 9.0f + player);
                    float flameH = 34f * stretch;
                    DuelUiArt.Draw(new Rect(rail - 16, cellY - 14, 156, 38), DuelUiArt.Glow,
                        Alpha(Gold, .46f + .18f * Mathf.Sin(t * 8f)));
                    DuelUiArt.Draw(new Rect(rail - 6 + swayA, cellY - flameH + 7, 136, flameH),
                        DuelUiArt.FlamePlume, new Color(1f, .92f, .62f, .86f));
                    DuelUiArt.Draw(new Rect(rail + 4 + swayB, cellY - flameH * .78f + 7, 116, flameH * .78f),
                        DuelUiArt.FlamePlume, new Color(1f, .76f, .24f, .68f));
                }

                // Translucent slanted housing behind the 5 cells
                Slash(new Rect(rail - 5, cellY - 3, 132, 16), new Color(.04f, .04f, .09f, .68f), right ? -5f : 5f);
                for (int i = 0; i < LiveCombat.FullPower; i++)
                {
                    float cellX = rail + (right ? LiveCombat.FullPower - 1 - i : i) * 25f;
                    var cellRect = new Rect(cellX, cellY, 21f, 10f);
                    float cellCut = right ? -4f : 4f;
                    if (i < power)
                    {
                        Color cellFill = ready ? Gold : (comboReady && i < LiveCombat.ComboCost ? Color.Lerp(accent, Gold, .48f) : accent);
                        Slash(cellRect, cellFill, cellCut);
                        Slash(new Rect(cellRect.x, cellRect.y, cellRect.width, 3f), Alpha(White, .68f), cellCut);
                    }
                    else
                    {
                        Slash(cellRect, new Color(.16f, .16f, .26f, .76f), cellCut);
                    }
                }

                if (ready)
                {
                    // Sleek slanted pill with inline physical [W] keycap: ★ 满气 · 双臂摆 [W] 释放大招
                    float pillW = 216f;
                    var hintBox = new Rect(right ? rail - pillW - 10 : rail + 132, cellY - 6, pillW, 23);
                    DuelUiArt.SkewGlowPanel(hintBox, new Color(.06f, .05f, .10f, .72f), Alpha(Gold, .75f), right ? -7f : 7f, .28f, 1.1f, false);
                    float tx = hintBox.x + 12f;
                    Text(new Rect(tx, hintBox.y, 104f, hintBox.height), "★ 满气 · 双臂摆", 12, DuelUiArt.AnimeGoldHot, TextAnchor.MiddleLeft, true);
                    DuelUiArt.Keycap(new Rect(tx + 105f, hintBox.y + 2f, 20f, 19f), "W", null, label, numberFont != null ? numberFont : fallback, 13, Gold);
                    Text(new Rect(tx + 130f, hintBox.y, 70f, hintBox.height), "释放大招", 12, DuelUiArt.AnimeGoldHot, TextAnchor.MiddleLeft, true);
                }
                else
                {
                    string hint = used ? "大招本场已用"
                        : ultimateCooldown > 0 ? $"大招冷却 {ultimateCooldown:0.0}s"
                        : $"{power}/{LiveCombat.FullPower} 斗气";
                    if (comboCooldown > 0) hint += $" · 连击 {comboCooldown:0.0}s";
                    else if (power >= LiveCombat.ComboCost) hint += " · 双手叉腰连击";
                    float pillW = 216f;
                    var hintBox = new Rect(right ? rail - pillW - 10 : rail + 132, cellY - 6, pillW, 23);
                    DuelUiArt.SkewGlowPanel(hintBox, new Color(.05f, .055f, .12f, .64f), Alpha(comboReady ? light : White, .34f), right ? -7f : 7f, .14f, 1f, false);
                    Text(new Rect(hintBox.x + 10, hintBox.y, hintBox.width - 20, hintBox.height), hint,
                        12, comboReady ? light : White, right ? TextAnchor.MiddleRight : TextAnchor.MiddleLeft, comboReady);
                }
            }
            GUI.matrix = matrix;
        }

        static void Meter(Rect rect, float value, Color main, Color highlight, bool right)
        {
            if (value <= 0) return;
            float width = rect.width * value;
            float cut = right ? -12f : 12f;
            var fill = new Rect(right ? rect.xMax - width : rect.x, rect.y, width, rect.height);
            // Neon glass gradient energy bar with inner glow & top refraction
            Color deep = Color.Lerp(main, Ink, .32f);
            Slash(fill, deep, cut);
            Slash(new Rect(fill.x, fill.y, fill.width, fill.height * .76f), main, cut);
            if (width > 12f)
            {
                // Top luminous glass refraction band
                Slash(new Rect(fill.x + (right ? 1 : 2), fill.y + 2, width - 3, rect.height * .34f), Alpha(Color.Lerp(highlight, White, .45f), .56f), cut);
                // Bottom inner neon reflection rim
                Slash(new Rect(fill.x + 2, fill.yMax - 3.5f, width - 4, 2.5f), Alpha(highlight, .52f), cut);
                GUI.BeginGroup(fill);
                float sweep = Mathf.Repeat(Time.unscaledTime * .52f, 2.0f) - .4f;
                DuelUiArt.Draw(new Rect(sweep * rect.width, 0, 76f, fill.height), DuelUiArt.Sheen, new Color(1f, 1f, 1f, .26f));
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
            bool right = player == 1;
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
            string detail = contact.outcome == "perfect_dodge" ? "★ COUNTER READY"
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

            const int leftPlayer = 0;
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

        void Loading(DollFightDemo demo, float viewH)
        {
            if (DuelParticleDirector.Enabled)
            {
                if (!loadingPrewarmed)
                {
                    loadingPrewarmed = true;
                    for (int i = 0; i < 32; i++)
                        loadingParticles.Emit(i % 2 == 0 ? DuelUiParticles.Kind.Sparkle : DuelUiParticles.Kind.Petal,
                            new Vector2(loadingParticles.Range(80, 1360), loadingParticles.Range(60, viewH - 60)),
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
                        new Vector2(loadingParticles.Range(120, 1320), loadingParticles.Range(100, viewH - 100)),
                        new Vector2(0, loadingParticles.Range(-20, -8)),
                        loadingParticles.Range(7, 13), loadingParticles.Range(2f, 3.8f), Gold);
                }
                loadingParticles.Update(dt);
            }

            Fill(new Rect(0, 0, 1440, viewH), Ink);
            DuelUiArt.Tiled(new Rect(0, 0, 1440, viewH), DuelUiArt.Halftone, new Color(.55f, .45f, .85f, .06f), 150f);
            DuelUiArt.Draw(new Rect(-120, 120, 620, 620), DuelUiArt.Glow, Alpha(Pink, .16f));
            DuelUiArt.Draw(new Rect(940, 120, 620, 620), DuelUiArt.Glow, Alpha(Cyan, .16f));
            DuelUiArt.Rotated(new Rect(420, (viewH - 600f) * .5f, 600, 600), DuelUiArt.TechHalo, Alpha(Gold, .20f), Time.unscaledTime * 8f);

            if (DuelParticleDirector.Enabled) loadingParticles.Draw(.9f);

            float cy = (viewH - 810f) * .5f;
            Text(new Rect(100, 182 + cy, 1240, 30), demo.LiveMode ? "✦   LIVE RGB-D DUEL   ✦" : "✦   ANIME MOTION SHOWCASE   ✦", 14, Gold, TextAnchor.MiddleCenter, true);
            GlowDisplay(new Rect(100, 224 + cy, 1240, 164), "DOLL // FIGHT", 128, White, Gold, Gold, 7f, .46f, TextAnchor.MiddleCenter);
            Slash(new Rect(590, 392 + cy, 260, 5), Gold, 8);
            Text(new Rect(100, 422 + cy, 1240, 35), "正在唤醒角色与舞台特效…", 21, White, TextAnchor.MiddleCenter, true);
            Text(new Rect(200, 468 + cy, 1040, 55), demo.status, 14, Muted, TextAnchor.MiddleCenter);

            Slash(new Rect(500, 552 + cy, 440, 6), new Color(.16f, .15f, .28f), 4f);
            float barX = 500 + Mathf.PingPong(Time.unscaledTime * 220, 340);
            Slash(new Rect(barX, 552 + cy, 100, 6), Gold, 4f);
            DuelUiArt.Draw(new Rect(barX + 86, 543 + cy, 24, 24), DuelUiArt.Sparkle, White);

            if (!demo.LiveMode)
                Text(new Rect(100, viewH - 68, 1240, 28), "LOCAL AVATARS   ·   ANIME SHADERS & PARTICLES   ·   NATIVE UNITY", 11, Muted, TextAnchor.MiddleCenter);
        }

        void Settings(DollFightDemo demo)
        {
            Matrix4x4 old = GUI.matrix; Color oldColor = GUI.color; bool enabled = GUI.enabled;
            float width = 456, height = demo.LiveMode ? 752 : debugOpen ? 912 : 600;
            float available = Screen.height - 36;
            float scale = Mathf.Min(1, (Screen.width - 32) / width, available / height);
            GUI.color = oldColor * new Color(1, 1, 1, settingsFade);
            Fill(new Rect(0, 0, Screen.width, Screen.height), Alpha(Ink, .40f));

            float slide = (1 - settingsFade) * 28;
            GUI.matrix = Matrix4x4.TRS(new Vector3(Screen.width - (width + 20 - slide) * scale,
                Screen.height - (height + 18) * scale, 0), Quaternion.identity, new Vector3(scale, scale, 1));
            GUI.enabled = enabled && SettingsOpen;

            DuelUiArt.HudPanel(new Rect(0, 0, width, height), new Color(.048f, .048f, .11f, .96f), Cyan, .48f, 20f, true, .10f);

            Text(new Rect(26, 16, 330, 32), "暂停菜单与演出设置", 22, White, bold: true);
            Text(new Rect(27, 48, 330, 20), "PAUSE MENU  //  PRESENTATION", 10, Gold);
            if (Button(new Rect(390, 20, 40, 36), "×")) SettingsOpen = false;

            // Match controls formerly in the removed bottom toolbar
            bool running = demo.LiveMode ? !demo.LivePaused : demo.playing;
            if (Button(new Rect(26, 78, 128, 34), running ? "暂停  Space" : "继续  Space", running)) demo.TogglePlayback();
            if (Button(new Rect(164, 78, 128, 34), "重新开始  R")) demo.Restart();
            if (Button(new Rect(302, 78, 128, 34), "玩家视角  V", demo.showPlayerViews)) demo.TogglePlayerViews();

            var feedback = demo.Feedback;
            if (feedback != null)
            {
                if (Button(new Rect(26, 124, 196, 36), "声音  M    " + (feedback.soundEnabled ? "开" : "关"), feedback.soundEnabled))
                    feedback.soundEnabled = !feedback.soundEnabled;
                if (Button(new Rect(234, 124, 196, 36), "震屏  N    " + (feedback.shakeEnabled ? "开" : "关"), feedback.shakeEnabled))
                    feedback.shakeEnabled = !feedback.shakeEnabled;
                if (Button(new Rect(26, 168, 196, 36), "粒子  P    " + (DuelParticleDirector.Enabled ? "开" : "关"), DuelParticleDirector.Enabled))
                    DuelParticleDirector.Enabled = !DuelParticleDirector.Enabled;
                if (Button(new Rect(234, 168, 196, 36), "动漫后期  G    " + (DuelScreenEffects.Enabled ? "开" : "关"), DuelScreenEffects.Enabled))
                    DuelScreenEffects.Enabled = !DuelScreenEffects.Enabled;

                Text(new Rect(26, 209, 112, 26), "总音量", 14, Muted);
                Number(new Rect(366, 209, 64, 26), $"{feedback.volume * 100:0}%", 19, White, TextAnchor.MiddleRight);
                feedback.volume = Slider(new Rect(144, 212, 206, 24), feedback.volume, 1);

                Text(new Rect(26, 241, 112, 26), "背景音乐", 14, Muted);
                Number(new Rect(366, 241, 64, 26), $"{DuelSoundscape.MusicLevel * 100:0}%", 19, White, TextAnchor.MiddleRight);
                DuelSoundscape.MusicLevel = Slider(new Rect(144, 244, 206, 24), DuelSoundscape.MusicLevel, 1);

                Text(new Rect(26, 273, 112, 26), "打击与粒子强度", 14, Muted);
                Number(new Rect(366, 273, 64, 26), $"{feedback.intensity:0.0}×", 19, Gold, TextAnchor.MiddleRight);
                feedback.intensity = Slider(new Rect(144, 276, 206, 24), feedback.intensity, 1.5f);
            }

            Fill(new Rect(26, 308, 404, 1), new Color(.28f, .25f, .44f));
            if (demo.Ready)
            {
                if (Button(new Rect(26, 324, 404, 44), "★  角色选择   /   CHARACTER SELECT", primary: true))
                    demo.OpenCharacterSelection();
                if (Button(new Rect(26, 378, 404, 42), "场地选择   /   STAGE SELECT"))
                    demo.OpenStageSelection();
                Text(new Rect(26, 426, 404, 24), "T  返回角色选择  ·  支持双方选择同一角色镜像对战", 12, Muted);
            }

            Fill(new Rect(26, 462, 404, 1), new Color(.28f, .25f, .44f));
            if (demo.LiveMode)
            {
                Text(new Rect(26, 474, 404, 24), "赛制与规则  ·  修改后自动重新开局", 13, Gold);
                if (Button(new Rect(26, 506, 196, 38), "标准 · 三局两胜", !demo.LivePartyMode) && demo.LivePartyMode)
                    demo.SetLiveOptions(false, demo.LiveRingOut);
                if (Button(new Rect(234, 506, 196, 38), "派对 · 单局快打", demo.LivePartyMode) && !demo.LivePartyMode)
                    demo.SetLiveOptions(true, demo.LiveRingOut);

                bool canEdit = GUI.enabled, cloud = demo.SelectedStageId == "cloud";
                GUI.enabled = canEdit && cloud;
                if (Button(new Rect(26, 554, 196, 38), cloud ? "推落出界    " + (demo.LiveRingOut ? "开" : "关") : "推落出界 · 云台专用", cloud && demo.LiveRingOut))
                    demo.SetLiveOptions(demo.LivePartyMode, !demo.LiveRingOut);
                GUI.enabled = canEdit;
                if (Button(new Rect(234, 554, 196, 38),
                    demo.LiveSkillTestMode ? "技能测试 · 开" : "技能测试 · 关", demo.LiveSkillTestMode))
                    demo.SetLiveSkillTestMode(!demo.LiveSkillTestMode);

                if (Button(new Rect(26, 614, 196, 38), "判定体  B", demo.showHitboxes)) demo.showHitboxes = !demo.showHitboxes;
                if (Button(new Rect(234, 614, 196, 38), "自身手脚  H", demo.showSelf)) demo.showSelf = !demo.showSelf;
            }
            else if (Button(new Rect(26, 478, 404, 38), debugOpen ? "排练工具    −" : "排练工具    +", debugOpen))
            {
                debugOpen = !debugOpen;
            }

            if (!demo.LiveMode && debugOpen)
            {
                if (Button(new Rect(26, 532, 196, 36), "下一次交锋")) demo.SkipToNextContact();
                if (Button(new Rect(234, 532, 196, 36), "下一次命中")) demo.SkipToNextContact(true);
                if (Button(new Rect(26, 578, 404, 36), "跳至终局")) demo.SkipToFinish();
                if (Button(new Rect(26, 624, 196, 36), "判定体  B", demo.showHitboxes)) demo.showHitboxes = !demo.showHitboxes;
                if (Button(new Rect(234, 624, 196, 36), "自身手脚  H", demo.showSelf)) demo.showSelf = !demo.showSelf;
                if (Button(new Rect(26, 670, 196, 36), "播放速度  " + demo.speed.ToString("0.##") + "×")) demo.CycleSpeed();
                if (feedback != null && Button(new Rect(234, 670, 196, 36), "手柄震动  " + (feedback.hapticsEnabled ? "开" : "关"), feedback.hapticsEnabled))
                    feedback.hapticsEnabled = !feedback.hapticsEnabled;

                Text(new Rect(26, 722, 404, 26), $"调试时间轴   {demo.DisplaySeconds(demo.time):0.0} / {demo.DisplaySeconds(demo.Duration):0.0}s", 14, Muted);
                float next = Slider(new Rect(26, 758, 404, 24), demo.time, demo.Duration);
                if (Mathf.Abs(next - demo.time) > .001f) demo.Seek(next);
                Text(new Rect(26, 790, 404, 28), demo.CurrentFrame?.intent, 12, Muted);
            }

            Text(new Rect(26, height - 34, 404, 24),
                demo.LiveMode ? "Space 暂停  ·  R 重开  ·  P 粒子  ·  G 后期  ·  V 视角  ·  Esc 关闭" : "Space 播放  ·  R 重开  ·  P 粒子  ·  G 后期  ·  V 视角  ·  Esc 关闭",
                12, Muted);
            GUI.color = oldColor; GUI.matrix = old; GUI.enabled = enabled;
        }
    }
}
