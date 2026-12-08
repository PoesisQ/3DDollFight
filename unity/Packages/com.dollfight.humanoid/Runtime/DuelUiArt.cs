using System;
using System.Collections.Generic;
using UnityEngine;

namespace DollFight
{
    /// <summary>
    /// Procedural anime/manga UI material shared by the HUD, selection screen and
    /// impact overlay: gradients, screentone, speed lines, sparkles, skewed cel
    /// panels, stage backdrop illustrations and outlined two-tone lettering.
    /// Everything is generated once in memory; no external image assets required.
    /// </summary>
    public static class DuelUiArt
    {
        static Texture2D fade, fadeH, glow, halftone, speedLines, sparkle, petal, stripes, ring, burst, sheen, diamond, softDisc;

        // Shared anime fighting palette
        public static readonly Color Obsidian = new Color(.043f, .035f, .078f, 1f);
        public static readonly Color Midnight = new Color(.078f, .063f, .135f, 1f);
        public static readonly Color Ivory = new Color(.99f, .97f, .93f, 1f);
        public static readonly Color LavenderMuted = new Color(.70f, .68f, .80f, 1f);
        public static readonly Color P1Rose = new Color(1f, .24f, .58f, 1f);
        public static readonly Color P1Blush = new Color(1f, .65f, .82f, 1f);
        public static readonly Color P1Deep = new Color(.36f, .04f, .20f, 1f);
        public static readonly Color P2Cyan = new Color(.20f, .84f, 1f, 1f);
        public static readonly Color P2Ice = new Color(.72f, .96f, 1f, 1f);
        public static readonly Color P2Deep = new Color(.04f, .24f, .44f, 1f);
        public static readonly Color AnimeGold = new Color(1f, .84f, .30f, 1f);
        public static readonly Color AnimeGoldHot = new Color(1f, .95f, .72f, 1f);
        public static readonly Color MintReady = new Color(.36f, .98f, .76f, 1f);
        public static readonly Color DangerCoral = new Color(1f, .34f, .26f, 1f);

        public static Color TeamPrimary(int player) => player == 0 ? P1Rose : P2Cyan;
        public static Color TeamLight(int player) => player == 0 ? P1Blush : P2Ice;
        public static Color TeamDeep(int player) => player == 0 ? P1Deep : P2Deep;
        public static Color WithAlpha(Color color, float alpha) { color.a = Mathf.Clamp01(alpha); return color; }

        public static Texture2D Fade => fade != null ? fade : fade = Make("Anime UI vertical fade", 1, 64, (x, y) => Mathf.Pow(y / 63f, 1.25f));
        public static Texture2D FadeH => fadeH != null ? fadeH : fadeH = Make("Anime UI horizontal fade", 64, 1, (x, y) => 1 - x / 63f);

        public static Texture2D Glow => glow != null ? glow : glow = Make("Anime UI glow", 64, 64, (x, y) =>
        {
            float r = new Vector2((x + .5f) / 32 - 1, (y + .5f) / 32 - 1).magnitude;
            float g = Mathf.Clamp01(1 - r);
            return g * g * (3 - 2 * g);
        });

        public static Texture2D SoftDisc => softDisc != null ? softDisc : softDisc = Make("Anime UI crisp disc", 64, 64, (x, y) =>
        {
            float r = new Vector2((x + .5f) / 32 - 1, (y + .5f) / 32 - 1).magnitude;
            return Mathf.Clamp01((1f - r) * 22f);
        });

        public static Texture2D Sheen => sheen != null ? sheen : sheen = Make("Anime UI sheen", 64, 1, (x, y) =>
        {
            float t = x / 63f;
            return Mathf.Pow(Mathf.Sin(t * Mathf.PI), 3);
        });

        public static Texture2D Ring => ring != null ? ring : ring = Make("Anime UI ring", 128, 128, (x, y) =>
        {
            float r = new Vector2((x + .5f) / 64 - 1, (y + .5f) / 64 - 1).magnitude;
            float main = Mathf.Exp(-Mathf.Pow((r - .86f) / .042f, 2));
            float inner = Mathf.Exp(-Mathf.Pow((r - .68f) / .016f, 2)) * .48f;
            return Mathf.Clamp01(main + inner);
        });

        public static Texture2D Diamond => diamond != null ? diamond : diamond = Make("Anime UI diamond", 64, 64, (x, y) =>
        {
            float px = Mathf.Abs((x + .5f) / 32 - 1), py = Mathf.Abs((y + .5f) / 32 - 1);
            float d = px + py;
            return Mathf.Clamp01((.92f - d) * 24f);
        });

        public static Texture2D Sparkle => sparkle != null ? sparkle : sparkle = Make("Anime UI sparkle", 64, 64, (x, y) =>
        {
            float px = Mathf.Abs((x + .5f) / 32 - 1), py = Mathf.Abs((y + .5f) / 32 - 1);
            float v = Mathf.Clamp01(1 - px / (.12f * (1 - py) + .001f)) * Mathf.Clamp01(1 - py);
            float h = Mathf.Clamp01(1 - py / (.12f * (1 - px) + .001f)) * Mathf.Clamp01(1 - px);
            float core = Mathf.Pow(Mathf.Clamp01(1 - new Vector2(px, py).magnitude * 1.65f), 2);
            return Mathf.Clamp01(Mathf.Max(v, h) + core);
        });

        public static Texture2D Petal => petal != null ? petal : petal = Make("Anime UI petal", 48, 48, (x, y) =>
        {
            float px = (x + .5f) / 24 - 1, py = (y + .5f) / 24 - 1;
            float body = px * px / (.52f * .52f) + (py + .08f) * (py + .08f) / (.86f * .86f);
            bool notch = py > .5f && Mathf.Abs(px) < (py - .5f) * .55f;
            return notch ? 0 : Mathf.Clamp01((1 - body) * 9);
        });

        public static Texture2D Stripes => stripes != null ? stripes : stripes = Make("Anime UI stripes", 64, 64, (x, y) =>
        {
            float d = Mathf.Repeat(x + y, 16) / 16;
            return Mathf.Clamp01((Mathf.Abs(d - .5f) * 2 - .45f) * 8);
        }, TextureWrapMode.Repeat);

        /// <summary>45° screentone whose dots grow towards the top of the texture.</summary>
        public static Texture2D Halftone => halftone != null ? halftone : halftone = Make("Anime UI screentone", 256, 256, (x, y) =>
        {
            const float cell = 10;
            float u = (x + y) * .70710678f, v = (x - y) * .70710678f;
            float cu = Mathf.Repeat(u, cell) - cell * .5f, cv = Mathf.Repeat(v, cell) - cell * .5f;
            float t = y / 255f;
            float radius = Mathf.Lerp(.2f, cell * .56f, Mathf.Pow(t, 1.4f));
            float d = Mathf.Sqrt(cu * cu + cv * cv);
            return Mathf.Clamp01(radius - d + .5f);
        }, TextureWrapMode.Repeat);

        /// <summary>Manga focus lines around a clear centre.</summary>
        public static Texture2D SpeedLines
        {
            get
            {
                if (speedLines != null) return speedLines;
                const int size = 512, bins = 4096;
                var random = new System.Random(6151);
                var strength = new float[bins];
                var start = new float[bins];
                for (int i = 0; i < bins; i++) start[i] = 9;
                for (int line = 0; line < 190; line++)
                {
                    float centre = (float)random.NextDouble() * bins;
                    float half = 2 + (float)random.NextDouble() * 9;
                    float begin = .38f + (float)random.NextDouble() * .34f;
                    for (int b = Mathf.FloorToInt(centre - half); b <= Mathf.CeilToInt(centre + half); b++)
                    {
                        int index = ((b % bins) + bins) % bins;
                        float value = Mathf.Clamp01(1 - Mathf.Abs(b - centre) / half);
                        if (value > strength[index]) { strength[index] = value; start[index] = begin; }
                    }
                }
                speedLines = Make("Anime UI speed lines", size, size, (x, y) =>
                {
                    float px = (x + .5f) / (size * .5f) - 1, py = (y + .5f) / (size * .5f) - 1;
                    float r = Mathf.Sqrt(px * px + py * py);
                    if (r < .36f) return 0;
                    float a = (Mathf.Atan2(py, px) / (Mathf.PI * 2) + 1) % 1;
                    int bin = Mathf.Clamp((int)(a * bins), 0, bins - 1);
                    float v = strength[bin] * Mathf.Clamp01((r - start[bin]) / .22f);
                    return v * Mathf.Clamp01((1.42f - r) * 3);
                });
                return speedLines;
            }
        }

        /// <summary>Spiky comic impact silhouette for KO and VS emblems.</summary>
        public static Texture2D Burst => burst != null ? burst : burst = Make("Anime UI burst", 256, 256, (x, y) =>
        {
            float px = (x + .5f) / 128 - 1, py = (y + .5f) / 128 - 1;
            float r = Mathf.Sqrt(px * px + py * py), a = Mathf.Atan2(py, px);
            float edge = .62f + .3f * Mathf.Pow(Mathf.Abs(Mathf.Cos(a * 6)), 6) + .08f * Mathf.Pow(Mathf.Abs(Mathf.Cos(a * 11 + 1.3f)), 10);
            return Mathf.Clamp01((edge - r) * 60);
        });

        static Texture2D Make(string name, int width, int height, Func<int, int, float> alpha, TextureWrapMode wrap = TextureWrapMode.Clamp)
        {
            var texture = new Texture2D(width, height, TextureFormat.RGBA32, false)
            { name = name, hideFlags = HideFlags.HideAndDontSave, filterMode = FilterMode.Bilinear, wrapMode = wrap };
            var pixels = new Color32[width * height];
            for (int y = 0; y < height; y++)
                for (int x = 0; x < width; x++)
                    pixels[y * width + x] = new Color32(255, 255, 255, (byte)Mathf.RoundToInt(Mathf.Clamp01(alpha(x, y)) * 255));
            texture.SetPixels32(pixels);
            texture.Apply(false, true);
            return texture;
        }

        // ------------------------------------------------------------ drawing

        static readonly GUIContent SharedLabel = new GUIContent();
        static bool IsRepaint => Event.current == null || Event.current.type == EventType.Repaint;

        public static void Fill(Rect rect, Color color)
        {
            if (!IsRepaint) return;
            Color old = GUI.color;
            GUI.color = old * color;
            GUI.DrawTexture(rect, Texture2D.whiteTexture);
            GUI.color = old;
        }

        public static void Draw(Rect rect, Texture texture, Color color, ScaleMode mode = ScaleMode.StretchToFill)
        {
            if (!IsRepaint || texture == null) return;
            Color old = GUI.color;
            GUI.color = old * color;
            GUI.DrawTexture(rect, texture, mode, true);
            GUI.color = old;
        }

        public static void Tiled(Rect rect, Texture texture, Color color, float tilePixels, Vector2 scroll = default)
        {
            if (!IsRepaint || texture == null || tilePixels <= 0) return;
            Color old = GUI.color;
            GUI.color = old * color;
            GUI.DrawTextureWithTexCoords(rect, texture, new Rect(scroll.x, scroll.y, rect.width / tilePixels, rect.height / tilePixels), true);
            GUI.color = old;
        }

        public static void Gradient(Rect rect, Color top, Color bottom)
        {
            if (!IsRepaint) return;
            Fill(rect, bottom);
            Draw(rect, Fade, top);
        }

        public static void GradientH(Rect rect, Color left, Color right)
        {
            if (!IsRepaint) return;
            Fill(rect, right);
            Draw(rect, FadeH, left);
        }

        public static Matrix4x4 RotateLocal(Matrix4x4 baseMatrix, Vector2 pivot, float degrees)
        {
            return baseMatrix
                * Matrix4x4.Translate(new Vector3(pivot.x, pivot.y, 0f))
                * Matrix4x4.Rotate(Quaternion.Euler(0f, 0f, degrees))
                * Matrix4x4.Translate(new Vector3(-pivot.x, -pivot.y, 0f));
        }

        public static void Rotated(Rect rect, Texture texture, Color color, float degrees)
        {
            if (!IsRepaint || texture == null) return;
            Matrix4x4 matrix = GUI.matrix;
            GUI.matrix = RotateLocal(matrix, rect.center, degrees);
            Draw(rect, texture, color);
            GUI.matrix = matrix;
        }

        public static void Frame(Rect rect, Color color, float width)
        {
            if (!IsRepaint) return;
            Fill(new Rect(rect.x, rect.y, rect.width, width), color);
            Fill(new Rect(rect.x, rect.yMax - width, rect.width, width), color);
            Fill(new Rect(rect.x, rect.y, width, rect.height), color);
            Fill(new Rect(rect.xMax - width, rect.y, width, rect.height), color);
        }

        /// <summary>Tactical/anime corner brackets that frame viewports and stage cards cleanly.</summary>
        public static void CornerBrackets(Rect rect, Color color, float length = 16f, float thickness = 2.5f)
        {
            if (!IsRepaint) return;
            float lx = Mathf.Min(length, rect.width * .45f), ly = Mathf.Min(length, rect.height * .45f);
            Fill(new Rect(rect.x, rect.y, lx, thickness), color);
            Fill(new Rect(rect.x, rect.y, thickness, ly), color);
            Fill(new Rect(rect.xMax - lx, rect.y, lx, thickness), color);
            Fill(new Rect(rect.xMax - thickness, rect.y, thickness, ly), color);
            Fill(new Rect(rect.x, rect.yMax - thickness, lx, thickness), color);
            Fill(new Rect(rect.x, rect.yMax - ly, thickness, ly), color);
            Fill(new Rect(rect.xMax - lx, rect.yMax - thickness, lx, thickness), color);
            Fill(new Rect(rect.xMax - thickness, rect.yMax - ly, thickness, ly), color);
        }

        /// <summary>Sheared parallelogram fill whose pixel slant stays crisp at any width.</summary>
        public static void SkewFill(Rect rect, Color color, float cut = 14f, Texture texture = null)
        {
            if (!IsRepaint || rect.width <= 0 || rect.height <= 0) return;
            Matrix4x4 old = GUI.matrix, shear = Matrix4x4.identity;
            shear.m01 = -cut / Mathf.Max(1f, rect.height);
            shear.m03 = cut * .5f;
            GUI.matrix = old * Matrix4x4.Translate(new Vector3(rect.x, rect.y, 0)) * shear;
            if (texture != null) Draw(new Rect(0, 0, rect.width, rect.height), texture, color);
            else Fill(new Rect(0, 0, rect.width, rect.height), color);
            GUI.matrix = old;
        }

        /// <summary>
        /// Signature arc-style anime cel panel: hard colored offset shadow, obsidian body,
        /// subtle screentone sheen, and crisp keyline border.
        /// </summary>
        public static void SkewPanel(Rect rect, Color body, Color accent, float cut = 14f,
            float border = 2f, Vector2? shadowOffset = null, float halftoneAlpha = .08f)
        {
            if (!IsRepaint || rect.width <= 0 || rect.height <= 0) return;
            Vector2 s = shadowOffset ?? new Vector2(cut >= 0 ? 4f : -4f, 4f);
            if (s.sqrMagnitude > .01f)
                SkewFill(new Rect(rect.x + s.x, rect.y + s.y, rect.width, rect.height), WithAlpha(accent, .38f * body.a), cut);

            Matrix4x4 old = GUI.matrix, shear = Matrix4x4.identity;
            shear.m01 = -cut / Mathf.Max(1f, rect.height);
            shear.m03 = cut * .5f;
            GUI.matrix = old * Matrix4x4.Translate(new Vector3(rect.x, rect.y, 0)) * shear;
            var local = new Rect(0, 0, rect.width, rect.height);
            Fill(local, body);
            if (halftoneAlpha > .002f)
                Tiled(local, Halftone, WithAlpha(accent, halftoneAlpha * body.a), 140f);
            if (border > 0)
            {
                Fill(new Rect(0, 0, rect.width, border), accent);
                Fill(new Rect(0, rect.height - border, rect.width, border * .65f), WithAlpha(accent, .55f * accent.a));
                Fill(new Rect(0, 0, border * 1.4f, rect.height), accent);
                Fill(new Rect(rect.width - border, 0, border, rect.height), WithAlpha(accent, .45f * accent.a));
            }
            GUI.matrix = old;
        }

        /// <summary>Procedural anime stage artwork fallback when optional scan preview PNGs are absent.</summary>
        public static void DrawStageArtwork(Rect rect, string stageId, float time)
        {
            if (!IsRepaint) return;
            GUI.BeginGroup(rect);
            var local = new Rect(0, 0, rect.width, rect.height);
            float w = rect.width, h = rect.height;
            float pulse = 1f + .035f * Mathf.Sin(time * 2.2f);
            if (stageId == "cloud")
            {
                // Twilight sky + golden floating sanctum + drifting sakura/clouds
                Gradient(local, new Color(.16f, .22f, .50f), new Color(.56f, .32f, .50f));
                Tiled(local, Halftone, new Color(1f, .82f, .92f, .06f), 110f);
                Draw(new Rect(w * .18f, -h * .20f, w * .64f, h * 1.10f), Glow, new Color(1f, .86f, .62f, .42f));
                // Sun/moon disc & concentric arcane sanctum rings (drawn without matrix rotation inside BeginGroup)
                float sun = h * .42f;
                Vector2 sunCenter = new Vector2(w * .5f, h * .33f);
                Draw(new Rect(sunCenter.x - sun * .5f, sunCenter.y - sun * .5f, sun, sun), SoftDisc, new Color(1f, .95f, .82f, .88f));
                float r1 = sun * 1.34f * pulse, r2 = sun * 1.68f / pulse;
                Draw(new Rect(sunCenter.x - r1 * .5f, sunCenter.y - r1 * .5f, r1, r1), Ring, new Color(1f, .88f, .55f, .62f));
                Draw(new Rect(sunCenter.x - r2 * .5f, sunCenter.y - r2 * .5f, r2, r2), Ring, new Color(.72f, .92f, 1f, .32f));
                // Floating golden sanctum platform & twin pillars
                Fill(new Rect(w * .29f, h * .46f, w * .016f, h * .17f), new Color(.94f, .78f, .46f, .75f));
                Fill(new Rect(w * .694f, h * .46f, w * .016f, h * .17f), new Color(.94f, .78f, .46f, .75f));
                Fill(new Rect(w * .20f, h * .63f, w * .60f, h * .055f), new Color(.94f, .75f, .36f, .92f));
                Fill(new Rect(w * .27f, h * .685f, w * .46f, h * .04f), new Color(.44f, .28f, .32f, .85f));
                // Soft sea of clouds
                for (int i = 0; i < 6; i++)
                {
                    float cx = Mathf.Repeat(i * w * .23f + time * (5f + i * 1.5f), w * 1.35f) - w * .25f;
                    float cy = h * (.60f + (i % 3) * .10f);
                    Draw(new Rect(cx, cy, w * .42f, h * .34f), Glow, new Color(1f, .90f, .95f, .36f));
                }
                for (int i = 0; i < 10; i++)
                {
                    float px = Mathf.Repeat(i * 137f + time * 24f, w - 24f) + 12f;
                    float py = Mathf.Repeat(i * 89f + time * 16f, h * .76f) + 8f;
                    float flip = Mathf.Max(.35f, Mathf.Abs(Mathf.Cos(time * 2.4f + i)));
                    Draw(new Rect(px - 6f * flip, py - 6f, 12f * flip, 12f), i % 3 == 0 ? Sparkle : Petal,
                        i % 3 == 0 ? new Color(1f, .95f, .76f, .82f) : new Color(1f, .68f, .82f, .85f));
                }
            }
            else if (stageId == "saint-maurice")
            {
                // Gothic cathedral nave + centered rose window + stained-glass lancets + warm glow
                Gradient(local, new Color(.15f, .10f, .24f), new Color(.045f, .035f, .085f));
                Tiled(local, Halftone, new Color(1f, .84f, .48f, .05f), 110f);
                Draw(new Rect(w * .22f, -h * .08f, w * .56f, h * .92f), Glow, new Color(1f, .76f, .36f, .38f));
                float rose = h * .50f;
                Vector2 rc = new Vector2(w * .5f, h * .33f);
                Draw(new Rect(rc.x - rose * .55f, rc.y - rose * .55f, rose * 1.1f, rose * 1.1f), Glow, new Color(1f, .62f, .34f, .45f));
                Draw(new Rect(rc.x - rose * .46f, rc.y - rose * .46f, rose * .92f, rose * .92f), Burst, new Color(.48f, .82f, 1f, .28f));
                Draw(new Rect(rc.x - rose * .5f * pulse, rc.y - rose * .5f * pulse, rose * pulse, rose * pulse), Ring, new Color(1f, .86f, .48f, .85f));
                Draw(new Rect(rc.x - rose * .35f, rc.y - rose * .35f, rose * .70f, rose * .70f), Ring, new Color(.52f, .86f, 1f, .52f));
                Draw(new Rect(rc.x - rose * .30f, rc.y - rose * .30f, rose * .60f, rose * .60f), Sparkle, new Color(1f, .94f, .72f, .85f));
                // Stained-glass side lancets & gothic pillars
                for (int side = -1; side <= 1; side += 2)
                {
                    float lx = w * .5f + side * w * .23f - w * .03f;
                    Fill(new Rect(lx, h * .18f, w * .06f, h * .48f), new Color(.22f, .42f, .72f, .30f));
                    Frame(new Rect(lx, h * .18f, w * .06f, h * .48f), new Color(1f, .82f, .46f, .42f), 1.5f);
                    Fill(new Rect(side < 0 ? w * .06f : w * .88f, 0, w * .06f, h), new Color(.035f, .028f, .065f, .90f));
                    Fill(new Rect(side < 0 ? w * .17f : w * .79f, h * .06f, w * .038f, h * .94f), new Color(.055f, .045f, .095f, .80f));
                }
                for (int i = 0; i < 8; i++)
                {
                    float mx = Mathf.Repeat(w * .22f + i * w * .085f + Mathf.Sin(time + i) * 12f, w * .64f) + w * .18f;
                    float my = Mathf.Repeat(h - i * 43f - time * 14f, h * .82f) + h * .08f;
                    Draw(new Rect(mx - 6f, my - 6f, 12f, 12f), i % 2 == 0 ? Sparkle : Glow, new Color(1f, .88f, .54f, .68f));
                }
            }
            else
            {
                // Underground cyber-arcade arena with dual neon channels
                Gradient(local, new Color(.08f, .10f, .18f), new Color(.03f, .04f, .08f));
                Tiled(local, Halftone, new Color(.25f, .82f, 1f, .08f), 110f);
                Draw(new Rect(-w * .1f, h * .15f, w * .55f, h * .75f), Glow, WithAlpha(P1Rose, .34f));
                Draw(new Rect(w * .55f, h * .15f, w * .55f, h * .75f), Glow, WithAlpha(P2Cyan, .34f));
                Fill(new Rect(w * .08f, h * .68f, w * .38f, 4f), P1Rose);
                Fill(new Rect(w * .54f, h * .68f, w * .38f, 4f), P2Cyan);
                Fill(new Rect(w * .18f, h * .74f, w * .64f, h * .09f), new Color(.12f, .15f, .22f, .9f));
            }
            GUI.EndGroup();
        }

        static readonly Vector2[] Ring4 =
        {
            new Vector2(.7071f, .7071f), new Vector2(-.7071f, .7071f),
            new Vector2(-.7071f, -.7071f), new Vector2(.7071f, -.7071f)
        };
        static readonly Vector2[] Ring8 =
        {
            new Vector2(1, 0), new Vector2(.7071f, .7071f), new Vector2(0, 1), new Vector2(-.7071f, .7071f),
            new Vector2(-1, 0), new Vector2(-.7071f, -.7071f), new Vector2(0, -1), new Vector2(.7071f, -.7071f)
        };

        /// <summary>
        /// Anime title lettering: optional drop shadow, outline, fill, and an
        /// optional second fill colour for the lower half of the glyphs.
        /// </summary>
        public static void Lettering(Rect rect, string text, GUIStyle style, Color fill, Color outline, float outlineWidth,
            Color? lower = null, Color? shadow = null, Vector2? shadowOffset = null, float split = .53f)
        {
            if (!IsRepaint || string.IsNullOrEmpty(text) || style == null) return;
            Color oldText = style.normal.textColor;
            TextClipping oldClip = style.clipping;
            style.clipping = TextClipping.Overflow;
            SharedLabel.text = text;
            try
            {
                if (shadow.HasValue && shadow.Value.a > 0)
                {
                    Vector2 o = shadowOffset ?? new Vector2(outlineWidth * 1.4f + 2, outlineWidth * 1.4f + 2);
                    style.normal.textColor = shadow.Value;
                    GUI.Label(new Rect(rect.x + o.x, rect.y + o.y, rect.width, rect.height), SharedLabel, style);
                }
                if (outlineWidth > 0 && outline.a > 0)
                {
                    style.normal.textColor = outline;
                    var ringPoints = outlineWidth > 2.5f ? Ring8 : Ring4;
                    for (int i = 0; i < ringPoints.Length; i++)
                    {
                        var d = ringPoints[i];
                        GUI.Label(new Rect(rect.x + d.x * outlineWidth, rect.y + d.y * outlineWidth, rect.width, rect.height), SharedLabel, style);
                    }
                }
                style.normal.textColor = fill;
                GUI.Label(rect, SharedLabel, style);
                if (lower.HasValue)
                {
                    float cut = rect.y + rect.height * split;
                    const float pad = 400;
                    GUI.BeginGroup(new Rect(rect.x - pad, cut, rect.width + pad * 2, rect.yMax - cut + pad));
                    style.normal.textColor = lower.Value;
                    GUI.Label(new Rect(pad, rect.y - cut, rect.width, rect.height), SharedLabel, style);
                    GUI.EndGroup();
                }
            }
            finally
            {
                SharedLabel.text = string.Empty;
                style.normal.textColor = oldText;
                style.clipping = oldClip;
            }
        }

        /// <summary>Ease helpers used by the HUD and lobby animations.</summary>
        public static float EaseOut(float t) { t = Mathf.Clamp01(t); return 1 - (1 - t) * (1 - t) * (1 - t); }
        public static float EaseOutBack(float t)
        {
            t = Mathf.Clamp01(t);
            const float c1 = 1.70158f, c3 = c1 + 1;
            return 1 + c3 * Mathf.Pow(t - 1, 3) + c1 * Mathf.Pow(t - 1, 2);
        }
    }

    /// <summary>Lightweight IMGUI particle field for menus and HUD: drifting petals, sparkles, shards and sparks.</summary>
    public sealed class DuelUiParticles
    {
        public enum Kind { Mote, Sparkle, Petal, Spark, Shard }
        struct Particle
        {
            public Vector2 position, velocity;
            public float size, rotation, spin, life, age, seed, gravity;
            public Kind kind;
            public Color color;
        }

        readonly List<Particle> items = new List<Particle>(320);
        readonly System.Random random;
        float clock;
        public int Count => items.Count;

        public DuelUiParticles(int seed) { random = new System.Random(seed); }

        public float Range(float min, float max) => min + (float)random.NextDouble() * (max - min);

        public void Emit(Kind kind, Vector2 position, Vector2 velocity, float size, float life, Color color,
            float spin = 0, float age = 0, float gravity = 0)
        {
            if (items.Count >= 640 || life <= 0) return;
            items.Add(new Particle
            {
                kind = kind, position = position, velocity = velocity, size = size, life = life, color = color,
                spin = spin, rotation = Range(0, 360), age = Mathf.Clamp(age, 0, life * .95f), seed = Range(0, 100), gravity = gravity
            });
        }

        /// <summary>Tactile anime burst of sparks, starlight sparkles and diamond shards.</summary>
        public void EmitBurst(Vector2 center, int count, Color primary, Color? secondary = null, float speed = 240f, float scale = 1f)
        {
            Color alt = secondary ?? DuelUiArt.Ivory;
            for (int i = 0; i < count; i++)
            {
                float angle = Range(0, Mathf.PI * 2f);
                float mag = speed * Range(.35f, 1.18f);
                var vel = new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)) * mag;
                Color tint = Color.Lerp(primary, alt, Range(0f, .65f));
                int pick = i % 5;
                if (pick == 0)
                    Emit(Kind.Sparkle, center + vel * .02f, vel * .45f, Range(8f, 15f) * scale, Range(.38f, .72f), tint, spin: Range(-90f, 90f));
                else if (pick == 1)
                    Emit(Kind.Shard, center, vel * .72f, Range(6f, 11f) * scale, Range(.35f, .68f), tint, spin: Range(-320f, 320f), gravity: 220f * scale);
                else
                    Emit(Kind.Spark, center, vel, Range(4.5f, 8.5f) * scale, Range(.22f, .48f), tint, gravity: 140f * scale);
            }
        }

        public void Clear() => items.Clear();

        public void Update(float dt)
        {
            dt = Mathf.Clamp(dt, 0, .05f);
            clock += dt;
            for (int i = items.Count - 1; i >= 0; i--)
            {
                var p = items[i];
                p.age += dt;
                if (p.age >= p.life) { items.RemoveAt(i); continue; }
                float sway = p.kind == Kind.Petal ? Mathf.Sin(clock * 1.7f + p.seed) * 26f
                    : p.kind == Kind.Mote ? Mathf.Sin(clock * .9f + p.seed) * 8f : 0f;
                p.velocity.y += p.gravity * dt;
                p.position += (p.velocity + new Vector2(sway, 0)) * dt;
                if (p.kind == Kind.Spark || p.kind == Kind.Shard) p.velocity *= Mathf.Exp(-3.2f * dt);
                p.rotation += p.spin * dt;
                items[i] = p;
            }
        }

        public void Draw(float alpha = 1)
        {
            if (Event.current != null && Event.current.type != EventType.Repaint) return;
            if (items.Count == 0 || alpha <= .001f) return;
            Color old = GUI.color;
            Matrix4x4 matrix = GUI.matrix;
            foreach (var p in items)
            {
                float t = p.age / p.life;
                float fadeIn = p.kind == Kind.Spark || p.kind == Kind.Shard ? 1f : Mathf.Clamp01(p.age / Mathf.Min(.55f, p.life * .28f));
                float fade = fadeIn * (1 - t * t);
                Color c = p.color; c.a *= fade * alpha;
                if (c.a <= .003f) continue;
                float s = p.size;
                switch (p.kind)
                {
                    case Kind.Petal:
                    {
                        float flip = Mathf.Max(.25f, Mathf.Abs(Mathf.Cos(clock * 2.3f + p.seed)));
                        var rect = new Rect(p.position.x - s * flip, p.position.y - s, s * 2 * flip, s * 2);
                        GUI.matrix = DuelUiArt.RotateLocal(matrix, p.position, p.rotation);
                        GUI.color = old * c;
                        GUI.DrawTexture(rect, DuelUiArt.Petal);
                        break;
                    }
                    case Kind.Sparkle:
                    {
                        float twinkle = .58f + .42f * Mathf.Sin(clock * 7.5f + p.seed * 3f);
                        float size = s * (.65f + .35f * twinkle);
                        GUI.matrix = matrix;
                        GUI.color = old * new Color(c.r, c.g, c.b, c.a * .32f);
                        GUI.DrawTexture(new Rect(p.position.x - size * 1.7f, p.position.y - size * 1.7f, size * 3.4f, size * 3.4f), DuelUiArt.Glow);
                        GUI.color = old * new Color(c.r, c.g, c.b, c.a * twinkle);
                        GUI.DrawTexture(new Rect(p.position.x - size, p.position.y - size, size * 2, size * 2), DuelUiArt.Sparkle);
                        break;
                    }
                    case Kind.Shard:
                    {
                        float scale = s * (1f - t * .4f);
                        GUI.matrix = DuelUiArt.RotateLocal(matrix, p.position, p.rotation);
                        GUI.color = old * c;
                        GUI.DrawTexture(new Rect(p.position.x - scale * .65f, p.position.y - scale * 1.15f, scale * 1.3f, scale * 2.3f), DuelUiArt.Diamond);
                        break;
                    }
                    case Kind.Spark:
                    {
                        float angle = Mathf.Atan2(p.velocity.y, p.velocity.x) * Mathf.Rad2Deg;
                        float length = s * 1.9f + p.velocity.magnitude * .045f;
                        GUI.matrix = DuelUiArt.RotateLocal(matrix, p.position, angle);
                        GUI.color = old * c;
                        GUI.DrawTexture(new Rect(p.position.x - length, p.position.y - s * .38f, length * 2, s * .76f), DuelUiArt.Glow);
                        break;
                    }
                    default:
                        GUI.matrix = matrix;
                        GUI.color = old * c;
                        GUI.DrawTexture(new Rect(p.position.x - s, p.position.y - s, s * 2, s * 2), DuelUiArt.Glow);
                        break;
                }
            }
            GUI.matrix = matrix;
            GUI.color = old;
        }
    }
}
