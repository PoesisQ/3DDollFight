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
        static Texture2D chamferFill, chamferSheen, chamferBorder, chamferGlow, keycapFill, keycapBorder, techHalo, vsWings;
        static Texture2D roundCrestWings, flamePlume, iconReticle, iconRingDot;
        static Texture2D iconHeart, iconBoot, iconFlame, iconArrowUp, iconArrowDown, iconArrowLeft, iconArrowRight, iconReturn;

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

        static float ChamferSd(int x, int y)
        {
            float px = Mathf.Abs(x + .5f - 64f), py = Mathf.Abs(y + .5f - 64f);
            float dBox = Mathf.Max(px - 48f, py - 48f);
            float dDiag = (px + py - (48f + 48f - 13f)) * .70710678f;
            return Mathf.Max(dBox, dDiag);
        }

        public static Texture2D ChamferFill => chamferFill != null ? chamferFill : chamferFill = Make("HUD chamfer fill", 128, 128, (x, y) =>
            Mathf.Clamp01(.5f - ChamferSd(x, y)));

        public static Texture2D ChamferSheen => chamferSheen != null ? chamferSheen : chamferSheen = Make("HUD chamfer sheen", 128, 128, (x, y) =>
        {
            float sd = ChamferSd(x, y);
            if (sd > .5f) return 0f;
            float mask = Mathf.Clamp01(.5f - sd);
            float topGrad = Mathf.Pow(Mathf.Clamp01((y - 44f) / 68f), 1.6f);
            float rim = Mathf.Clamp01(1f - Mathf.Abs(sd + 1.5f) * .6f) * .42f;
            return mask * Mathf.Clamp01(topGrad * .85f + rim);
        });

        public static Texture2D ChamferBorder => chamferBorder != null ? chamferBorder : chamferBorder = Make("HUD chamfer border", 128, 128, (x, y) =>
            Mathf.Clamp01(1.35f - Mathf.Abs(ChamferSd(x, y))));

        public static Texture2D ChamferGlow => chamferGlow != null ? chamferGlow : chamferGlow = Make("HUD chamfer glow", 128, 128, (x, y) =>
        {
            float sd = ChamferSd(x, y);
            if (sd >= 0f) return Mathf.Exp(-sd * .23f) * Mathf.Clamp01((15.5f - sd) * .25f);
            return Mathf.Exp(sd * .34f) * .52f;
        });

        static float KeycapSd(int x, int y)
        {
            float px = Mathf.Max(Mathf.Abs(x + .5f - 32f) - 21f, 0f);
            float py = Mathf.Max(Mathf.Abs(y + .5f - 32f) - 21f, 0f);
            return Mathf.Sqrt(px * px + py * py) - 7f;
        }

        public static Texture2D KeycapFill => keycapFill != null ? keycapFill : keycapFill = Make("HUD keycap fill", 64, 64, (x, y) =>
            Mathf.Clamp01(.5f - KeycapSd(x, y)));

        public static Texture2D KeycapBorder => keycapBorder != null ? keycapBorder : keycapBorder = Make("HUD keycap border", 64, 64, (x, y) =>
            Mathf.Clamp01(1.25f - Mathf.Abs(KeycapSd(x, y))));

        /// <summary>Concentric glowing sci-fi HUD rings with radial ticks for faction halos.</summary>
        public static Texture2D TechHalo => techHalo != null ? techHalo : techHalo = Make("HUD concentric tech halo", 256, 256, (x, y) =>
        {
            float px = (x + .5f) / 128f - 1f, py = (y + .5f) / 128f - 1f;
            float r = Mathf.Sqrt(px * px + py * py);
            if (r > .99f) return 0f;
            float a = Mathf.Atan2(py, px);
            float glowDisc = Mathf.Exp(-r * r * 4.2f) * .24f;
            float r1 = Mathf.Exp(-Mathf.Pow((r - .42f) / .022f, 2f)) * .45f;
            float arc2 = .68f + .32f * Mathf.Sin(a * 4f + .6f);
            float r2 = Mathf.Exp(-Mathf.Pow((r - .60f) / .020f, 2f)) * .72f * arc2;
            float r3 = Mathf.Exp(-Mathf.Pow((r - .76f) / .012f, 2f)) * .55f;
            float ticks = (r > .76f && r < .81f) ? Mathf.Pow(Mathf.Abs(Mathf.Cos(a * 24f)), 14f) * .48f : 0f;
            float outerArc = Mathf.Clamp01((Mathf.Cos(a * 3f) + .25f) * 3f);
            float r4 = Mathf.Exp(-Mathf.Pow((r - .89f) / .013f, 2f)) * .50f * outerArc;
            float edgeFade = Mathf.Clamp01((.99f - r) * 14f);
            return Mathf.Clamp01((glowDisc + r1 + r2 + r3 + ticks + r4) * edgeFade);
        });

        /// <summary>Symmetrical neon pink &amp; cyan energy wings with central chevron core for the VS badge.</summary>
        public static Texture2D VsWings => vsWings != null ? vsWings : vsWings = MakeColor("HUD VS energy wings", 512, 192, (x, y) =>
        {
            float u = (x + .5f) / 256f - 1f;
            float v = (y + .5f) / 96f - 1f;
            float ax = Mathf.Abs(u);

            Color pink = new Color(1f, .20f, .58f, 1f);
            Color pinkHot = new Color(1f, .78f, .92f, 1f);
            Color cyan = new Color(.14f, .84f, 1f, 1f);
            Color cyanHot = new Color(.78f, .97f, 1f, 1f);
            float sideT = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((u + .16f) / .32f));
            Color baseCol = Color.Lerp(pink, cyan, sideT);
            Color hotCol = Color.Lerp(pinkHot, cyanHot, sideT);

            float BladeDist(float xStart, float xEnd, float yStart, float slope, float thickStart, float thickEnd)
            {
                float t = (ax - xStart) / (xEnd - xStart);
                float tc = Mathf.Clamp01(t);
                float cy = yStart + tc * slope;
                float halfH = Mathf.Lerp(thickStart, thickEnd, Mathf.Pow(tc, .85f));
                // Swept diagonal cut at tip
                float dx = ax < xStart ? (xStart - ax) * 2.2f : ax > xEnd ? (ax - xEnd) * 2.2f : 0f;
                float dy = Mathf.Max(0f, Mathf.Abs(v - cy) - halfH);
                if (t > .75f && t < 1.15f)
                {
                    float tipShear = (t - .75f) / .25f;
                    dy = Mathf.Max(dy, Mathf.Abs(v - cy) - halfH * Mathf.Clamp01(1.1f - tipShear));
                }
                return Mathf.Sqrt(dx * dx + dy * dy);
            }

            float d1 = BladeDist(.14f, .94f, .24f, .26f, .095f, .012f);
            float d2 = BladeDist(.15f, .79f, -.03f, .10f, .080f, .010f);
            float d3 = BladeDist(.17f, .57f, -.32f, -.04f, .062f, .009f);
            float dWing = Mathf.Min(d1, Mathf.Min(d2, d3));

            // Core geometric chevron frame behind VS
            float dShield = Mathf.Max(ax * 2.4f + Mathf.Abs(v) * .95f - .84f, Mathf.Abs(v) - .68f);
            float shieldFill = Mathf.Clamp01((-.01f - dShield) * 24f);
            float shieldRim = Mathf.Exp(-Mathf.Pow(dShield / .028f, 2f));

            float wingCore = Mathf.Clamp01((.018f - dWing) * 34f);
            float wingEdge = Mathf.Exp(-dWing * 24f);
            float wingHalo = Mathf.Exp(-dWing * 7.5f) * .48f;
            float centerBloom = Mathf.Exp(-(u * u * 5.2f + v * v * 2.4f)) * .45f;

            float edgeFade = Mathf.Clamp01((.99f - ax) * 14f) * Mathf.Clamp01((.98f - Mathf.Abs(v)) * 10f);
            float energy = Mathf.Clamp01((wingCore + wingEdge * .75f + wingHalo + shieldRim * .85f + centerBloom) * edgeFade);
            float hot = Mathf.Clamp01((wingCore * .65f + shieldRim * .55f) * edgeFade);

            Color c = Color.Lerp(baseCol, hotCol, hot);
            // Subtle warm gold glint in the dead center behind VS
            c = Color.Lerp(c, AnimeGoldHot, Mathf.Exp(-(u * u * 24f + v * v * 9f)) * .55f);
            // Dark frosted interior inside the central shield so metallic VS pops cleanly
            Color darkShield = new Color(.06f, .05f, .14f, .72f);
            Color outCol = Color.Lerp(c, darkShield, shieldFill * (1f - shieldRim * .85f) * .72f);
            float outAlpha = Mathf.Clamp01(Mathf.Max(energy, shieldFill * .72f * edgeFade));
            return new Color(outCol.r, outCol.g, outCol.b, outAlpha);
        });

        static float SegmentSd(Vector2 p, Vector2 a, Vector2 b)
        {
            Vector2 pa = p - a, ba = b - a;
            float h = Mathf.Clamp01(Vector2.Dot(pa, ba) / Mathf.Max(.0001f, Vector2.Dot(ba, ba)));
            return (pa - ba * h).magnitude;
        }

        public static Texture2D IconHeart => iconHeart != null ? iconHeart : iconHeart = Make("HUD icon heart", 48, 48, (x, y) =>
        {
            float px = ((x + .5f) / 24f - 1f) * 1.28f;
            float py = ((y + .5f) / 24f - 1f + .10f) * 1.28f;
            float a = px * px + py * py - 1f;
            float f = a * a * a - px * px * py * py * py;
            return Mathf.Clamp01((.04f - f) * 5.2f);
        });

        public static Texture2D IconBoot => iconBoot != null ? iconBoot : iconBoot = Make("HUD icon boot", 48, 48, (x, y) =>
        {
            Vector2 p = new Vector2((x + .5f) / 24f - 1f, (y + .5f) / 24f - 1f);
            // Sleek combat boot silhouette + heel speed wing
            float shaft = SegmentSd(p, new Vector2(-.22f, .52f), new Vector2(-.28f, -.36f)) - .24f;
            float instep = SegmentSd(p, new Vector2(-.24f, -.26f), new Vector2(.48f, -.34f)) - .22f;
            float sole = SegmentSd(p, new Vector2(-.44f, -.54f), new Vector2(.58f, -.54f)) - .11f;
            float wing1 = SegmentSd(p, new Vector2(-.42f, .36f), new Vector2(-.82f, .54f)) - .065f;
            float wing2 = SegmentSd(p, new Vector2(-.44f, .10f), new Vector2(-.78f, .24f)) - .055f;
            float d = Mathf.Min(Mathf.Min(shaft, instep), Mathf.Min(sole, Mathf.Min(wing1, wing2)));
            return Mathf.Clamp01((.04f - d) * 18f);
        });

        public static Texture2D IconFlame => iconFlame != null ? iconFlame : iconFlame = Make("HUD icon flame", 48, 48, (x, y) =>
        {
            Vector2 p = new Vector2((x + .5f) / 24f - 1f, (y + .5f) / 24f - 1f);
            // Outer teardrop flame + secondary side lick + inner cutout notch
            float baseBulb = (p - new Vector2(0f, -.22f)).magnitude - .54f;
            float sway = Mathf.Sin((p.y + .4f) * 2.2f) * .10f;
            float taper = Mathf.Lerp(.54f, .02f, Mathf.Clamp01((p.y + .22f) / 1.02f));
            float tip = (p.y > -.25f && p.y < .84f) ? (Mathf.Abs(p.x - sway) - taper) : 1f;
            float lick = SegmentSd(p, new Vector2(.26f, -.22f), new Vector2(.44f, .30f)) - Mathf.Lerp(.18f, .03f, Mathf.Clamp01((p.y + .22f) / .52f));
            float outer = Mathf.Min(Mathf.Min(baseBulb, tip), lick);
            float inner = (p - new Vector2(.02f, -.34f)).magnitude - .22f;
            float d = Mathf.Max(outer, -inner);
            return Mathf.Clamp01((.04f - d) * 16f);
        });

        static Texture2D MakeArrowIcon(string name, Vector2 dir)
        {
            Vector2 right = new Vector2(-dir.y, dir.x);
            return Make(name, 48, 48, (x, y) =>
            {
                Vector2 p = new Vector2((x + .5f) / 24f - 1f, (y + .5f) / 24f - 1f);
                Vector2 tip = dir * .56f;
                Vector2 tail = -dir * .52f;
                float shaft = SegmentSd(p, tail, tip - dir * .08f) - .095f;
                float wingA = SegmentSd(p, tip, tip - dir * .44f + right * .40f) - .095f;
                float wingB = SegmentSd(p, tip, tip - dir * .44f - right * .40f) - .095f;
                float d = Mathf.Min(shaft, Mathf.Min(wingA, wingB));
                return Mathf.Clamp01((.04f - d) * 18f);
            });
        }

        public static Texture2D IconArrowUp => iconArrowUp != null ? iconArrowUp : iconArrowUp = MakeArrowIcon("HUD arrow up", Vector2.up);
        public static Texture2D IconArrowDown => iconArrowDown != null ? iconArrowDown : iconArrowDown = MakeArrowIcon("HUD arrow down", Vector2.down);
        public static Texture2D IconArrowLeft => iconArrowLeft != null ? iconArrowLeft : iconArrowLeft = MakeArrowIcon("HUD arrow left", Vector2.left);
        public static Texture2D IconArrowRight => iconArrowRight != null ? iconArrowRight : iconArrowRight = MakeArrowIcon("HUD arrow right", Vector2.right);

        public static Texture2D IconReturn => iconReturn != null ? iconReturn : iconReturn = Make("HUD return icon", 48, 48, (x, y) =>
        {
            Vector2 p = new Vector2((x + .5f) / 24f - 1f, (y + .5f) / 24f - 1f);
            Vector2 corner = new Vector2(.48f, -.16f);
            Vector2 top = new Vector2(.48f, .44f);
            Vector2 tip = new Vector2(-.50f, -.16f);
            float vert = SegmentSd(p, top, corner) - .095f;
            float horiz = SegmentSd(p, corner, tip + new Vector2(.08f, 0f)) - .095f;
            float wingA = SegmentSd(p, tip, tip + new Vector2(.38f, .34f)) - .095f;
            float wingB = SegmentSd(p, tip, tip + new Vector2(.38f, -.34f)) - .095f;
            float d = Mathf.Min(Mathf.Min(vert, horiz), Mathf.Min(wingA, wingB));
            return Mathf.Clamp01((.04f - d) * 18f);
        });

        /// <summary>Camera auto-focus viewfinder reticle icon for the holographic READY? overlay.</summary>
        public static Texture2D IconReticle => iconReticle != null ? iconReticle : iconReticle = Make("HUD camera reticle", 48, 48, (x, y) =>
        {
            float px = Mathf.Abs((x + .5f) / 24f - 1f);
            float py = Mathf.Abs((y + .5f) / 24f - 1f);
            float armH = (px > .34f && px < .78f) ? Mathf.Abs(py - .74f) - .065f : 1f;
            float armV = (py > .34f && py < .78f) ? Mathf.Abs(px - .74f) - .065f : 1f;
            float crossH = px < .24f ? Mathf.Abs(py) - .05f : 1f;
            float crossV = py < .24f ? Mathf.Abs(px) - .05f : 1f;
            float d = Mathf.Min(Mathf.Min(armH, armV), Mathf.Min(crossH, crossV));
            return Mathf.Clamp01((.03f - d) * 20f);
        });

        /// <summary>Crisp hollow status ring (○) for standby calibration indicator.</summary>
        public static Texture2D IconRingDot => iconRingDot != null ? iconRingDot : iconRingDot = Make("HUD hollow status dot", 48, 48, (x, y) =>
        {
            float r = new Vector2((x + .5f) / 24f - 1f, (y + .5f) / 24f - 1f).magnitude;
            return Mathf.Clamp01((.14f - Mathf.Abs(r - .64f)) * 14f);
        });

        /// <summary>Symmetrical golden metallic feathered wings flanking the top-center ROUND crest.</summary>
        public static Texture2D RoundCrestWings => roundCrestWings != null ? roundCrestWings : roundCrestWings = MakeColor("HUD golden round wings", 512, 128, (x, y) =>
        {
            float u = (x + .5f) / 256f - 1f;
            float v = (y + .5f) / 64f - 1f;
            float ax = Mathf.Abs(u);

            float Feather(float x0, float x1, float y0, float slope, float h0, float h1)
            {
                float t = (ax - x0) / (x1 - x0);
                float tc = Mathf.Clamp01(t);
                float cy = y0 + tc * slope;
                float hh = Mathf.Lerp(h0, h1, Mathf.Pow(tc, .82f));
                float dx = ax < x0 ? (x0 - ax) * 2.5f : ax > x1 ? (ax - x1) * 2.5f : 0f;
                float dy = Mathf.Max(0f, Mathf.Abs(v - cy) - hh);
                return Mathf.Sqrt(dx * dx + dy * dy);
            }

            float f1 = Feather(.30f, .96f, .24f, .24f, .155f, .022f);
            float f2 = Feather(.32f, .80f, -.12f, .12f, .120f, .018f);
            float f3 = Feather(.34f, .62f, -.44f, .04f, .092f, .016f);
            float d = Mathf.Min(f1, Mathf.Min(f2, f3));

            float body = Mathf.Clamp01((.025f - d) * 32f);
            float rim = Mathf.Exp(-Mathf.Pow(d / .030f, 2f));
            float halo = Mathf.Exp(-d * 9.5f) * .38f;

            // Metallic gold gradient (champagne highlight on upper bevel, rich bronze-gold below)
            float bevel = Mathf.Clamp01((v + .45f) / 1.15f);
            Color bronze = new Color(.56f, .38f, .11f, 1f);
            Color goldMid = new Color(.98f, .79f, .28f, 1f);
            Color goldHot = new Color(1f, .96f, .76f, 1f);
            Color col = Color.Lerp(bronze, goldMid, bevel);
            col = Color.Lerp(col, goldHot, Mathf.Clamp01(rim * .65f + Mathf.Pow(bevel, 3f) * .45f));

            float edgeFade = Mathf.Clamp01((.99f - ax) * 18f) * Mathf.Clamp01((.98f - Mathf.Abs(v)) * 12f);
            float alpha = Mathf.Clamp01(Mathf.Max(body, halo) * edgeFade);
            return new Color(col.r, col.g, col.b, alpha);
        });

        /// <summary>Rising stylized golden flame tongues for the full-power ultimate gauge aura.</summary>
        public static Texture2D FlamePlume => flamePlume != null ? flamePlume : flamePlume = MakeColor("HUD golden flame plume", 256, 96, (x, y) =>
        {
            float u = (x + .5f) / 256f;
            float v = (y + .5f) / 96f; // 0 = bottom bar edge, 1 = top flame tips
            // Combine 5 organic flame peaks across the width
            float p1 = Mathf.Exp(-Mathf.Pow((u - .14f) / .085f, 2f)) * .62f;
            float p2 = Mathf.Exp(-Mathf.Pow((u - .33f) / .105f, 2f)) * .92f;
            float p3 = Mathf.Exp(-Mathf.Pow((u - .52f) / .090f, 2f)) * .78f;
            float p4 = Mathf.Exp(-Mathf.Pow((u - .71f) / .100f, 2f)) * .95f;
            float p5 = Mathf.Exp(-Mathf.Pow((u - .87f) / .080f, 2f)) * .58f;
            float sway = Mathf.Sin(v * 7.5f + u * 18f) * .045f * v;
            float ridge = Mathf.Max(Mathf.Max(p1, p2), Mathf.Max(Mathf.Max(p3, p4), p5)) + .16f * Mathf.Sin((u + sway) * 32f) * (1f - v);
            float mask = Mathf.Clamp01((ridge - v) * 3.8f);
            float edge = Mathf.Clamp01(u * 10f) * Mathf.Clamp01((1f - u) * 10f);
            float baseGlow = Mathf.Exp(-v * 4.5f) * .85f;
            float alpha = Mathf.Clamp01((mask * .88f + baseGlow * .55f) * edge * (1f - v * .25f));
            Color hot = new Color(1f, .96f, .68f, 1f);
            Color gold = new Color(1f, .76f, .18f, 1f);
            Color ember = new Color(1f, .42f, .08f, 1f);
            Color col = v < .35f ? Color.Lerp(hot, gold, v / .35f) : Color.Lerp(gold, ember, (v - .35f) / .65f);
            return new Color(col.r, col.g, col.b, alpha);
        });

        static Texture2D MakeColor(string name, int width, int height, Func<int, int, Color> pixel, TextureWrapMode wrap = TextureWrapMode.Clamp)
        {
            var texture = new Texture2D(width, height, TextureFormat.RGBA32, false)
            { name = name, hideFlags = HideFlags.HideAndDontSave, filterMode = FilterMode.Bilinear, wrapMode = wrap };
            var pixels = new Color[width * height];
            for (int y = 0; y < height; y++)
                for (int x = 0; x < width; x++)
                    pixels[y * width + x] = pixel(x, y);
            texture.SetPixels(pixels);
            texture.Apply(false, true);
            return texture;
        }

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

        /// <summary>Crisp 9-slice draw preserving chamfered/rounded corners at arbitrary aspect ratios.</summary>
        public static void DrawNineSlice(Rect rect, Texture2D tex, float uvBorder, float screenBorder, Color color)
        {
            if (!IsRepaint || tex == null || rect.width <= 0 || rect.height <= 0 || color.a <= .001f) return;
            float b = Mathf.Min(screenBorder, rect.width * .48f, rect.height * .48f);
            float mw = Mathf.Max(0f, rect.width - b * 2f);
            float mh = Mathf.Max(0f, rect.height - b * 2f);
            float uMid = 1f - uvBorder * 2f;

            Color old = GUI.color;
            GUI.color = old * color;
            // Top row (UV y = [1-uvBorder, 1])
            GUI.DrawTextureWithTexCoords(new Rect(rect.x, rect.y, b, b), tex, new Rect(0, 1 - uvBorder, uvBorder, uvBorder), true);
            if (mw > .01f) GUI.DrawTextureWithTexCoords(new Rect(rect.x + b, rect.y, mw, b), tex, new Rect(uvBorder, 1 - uvBorder, uMid, uvBorder), true);
            GUI.DrawTextureWithTexCoords(new Rect(rect.xMax - b, rect.y, b, b), tex, new Rect(1 - uvBorder, 1 - uvBorder, uvBorder, uvBorder), true);
            // Middle row (UV y = [uvBorder, 1-uvBorder])
            if (mh > .01f)
            {
                GUI.DrawTextureWithTexCoords(new Rect(rect.x, rect.y + b, b, mh), tex, new Rect(0, uvBorder, uvBorder, uMid), true);
                if (mw > .01f) GUI.DrawTextureWithTexCoords(new Rect(rect.x + b, rect.y + b, mw, mh), tex, new Rect(uvBorder, uvBorder, uMid, uMid), true);
                GUI.DrawTextureWithTexCoords(new Rect(rect.xMax - b, rect.y + b, b, mh), tex, new Rect(1 - uvBorder, uvBorder, uvBorder, uMid), true);
            }
            // Bottom row (UV y = [0, uvBorder])
            GUI.DrawTextureWithTexCoords(new Rect(rect.x, rect.yMax - b, b, b), tex, new Rect(0, 0, uvBorder, uvBorder), true);
            if (mw > .01f) GUI.DrawTextureWithTexCoords(new Rect(rect.x + b, rect.yMax - b, mw, b), tex, new Rect(uvBorder, 0, uMid, uvBorder), true);
            GUI.DrawTextureWithTexCoords(new Rect(rect.xMax - b, rect.yMax - b, b, b), tex, new Rect(1 - uvBorder, 0, uvBorder, uvBorder), true);
            GUI.color = old;
        }

        /// <summary>
        /// Glowing translucent frosted-glass chamfered HUD panel with outer neon bloom
        /// and optional mechanical corner accent ticks.
        /// </summary>
        public static void HudPanel(Rect rect, Color glassBody, Color accent, float glowAlpha = .58f,
            float cornerSlice = 28f, bool techTicks = true, float accentTintAlpha = .10f)
        {
            if (!IsRepaint || rect.width <= 0 || rect.height <= 0) return;
            // Expand outer rect by the 16/128 margin baked into the chamfer SDF textures
            float pad = cornerSlice * .5f;
            var padded = new Rect(rect.x - pad, rect.y - pad, rect.width + pad * 2f, rect.height + pad * 2f);
            if (glowAlpha > .01f)
            {
                DrawNineSlice(padded, ChamferGlow, .25f, cornerSlice, WithAlpha(accent, glowAlpha));
                DrawNineSlice(new Rect(padded.x - 4, padded.y - 4, padded.width + 8, padded.height + 8),
                    ChamferGlow, .25f, cornerSlice + 4f, WithAlpha(accent, glowAlpha * .35f));
            }
            DrawNineSlice(padded, ChamferFill, .25f, cornerSlice, glassBody);
            if (accentTintAlpha > .003f)
                DrawNineSlice(padded, ChamferSheen, .25f, cornerSlice, WithAlpha(Color.Lerp(accent, Color.white, .45f), accentTintAlpha));
            DrawNineSlice(padded, ChamferBorder, .25f, cornerSlice, accent);
            // Subtle bright top rim inside the chamfer
            float inset = cornerSlice * .55f;
            if (rect.width > inset * 2.4f)
                Fill(new Rect(rect.x + inset, rect.y + 1.5f, rect.width - inset * 2f, 1.5f), WithAlpha(Color.Lerp(accent, Color.white, .65f), .55f));
            if (techTicks && rect.width > 90f)
            {
                Color tick = WithAlpha(Color.Lerp(accent, Color.white, .35f), .92f);
                // Crisp mechanical scale bars on bottom-left & top-right corners
                float barW = Mathf.Min(36f, rect.width * .12f);
                Fill(new Rect(rect.x + inset, rect.y - 2f, barW, 3.5f), tick);
                Fill(new Rect(rect.xMax - inset - barW, rect.yMax - 1.5f, barW, 3.5f), tick);
                Fill(new Rect(rect.x + inset + barW + 6f, rect.y - 1.5f, 8f, 2.5f), WithAlpha(tick, .65f));
                Fill(new Rect(rect.xMax - inset - barW - 14f, rect.yMax - 1f, 8f, 2.5f), WithAlpha(tick, .65f));
            }
        }

        /// <summary>
        /// Slanted translucent frosted-glass HUD panel with neon outer glow, specular top bevel,
        /// and mechanical tick accents.
        /// </summary>
        public static void SkewGlowPanel(Rect rect, Color glassBody, Color accent, float cut = 14f,
            float glowAlpha = .48f, float border = 2f, bool techTicks = true)
        {
            if (!IsRepaint || rect.width <= 0 || rect.height <= 0) return;
            if (glowAlpha > .01f)
            {
                Draw(new Rect(rect.x - 26, rect.y - 18, rect.width + 52, rect.height + 36), Glow, WithAlpha(accent, glowAlpha * .42f));
                SkewFill(new Rect(rect.x - 3, rect.y - 3, rect.width + 6, rect.height + 6), WithAlpha(accent, glowAlpha * .24f), cut);
            }
            Matrix4x4 old = GUI.matrix, shear = Matrix4x4.identity;
            shear.m01 = -cut / Mathf.Max(1f, rect.height);
            shear.m03 = cut * .5f;
            GUI.matrix = old * Matrix4x4.Translate(new Vector3(rect.x, rect.y, 0)) * shear;
            var local = new Rect(0, 0, rect.width, rect.height);
            Color topGlass = Color.Lerp(glassBody, Color.Lerp(accent, Color.white, .3f), .18f);
            topGlass.a = glassBody.a;
            Gradient(local, topGlass, glassBody);
            // Subtle top specular reflection strip
            Fill(new Rect(2f, 2f, Mathf.Max(0, rect.width - 4f), Mathf.Min(10f, rect.height * .26f)), WithAlpha(Color.white, .08f));
            if (border > 0)
            {
                Color brightRim = Color.Lerp(accent, Color.white, .32f);
                Fill(new Rect(0, 0, rect.width, border), brightRim);
                Fill(new Rect(0, rect.height - border, rect.width, border * .85f), WithAlpha(accent, .78f));
                Fill(new Rect(0, 0, border * 1.25f, rect.height), accent);
                Fill(new Rect(rect.width - border * 1.25f, 0, border * 1.25f, rect.height), accent);
            }
            if (techTicks && rect.width > 96f)
            {
                float side = cut >= 0 ? 1f : -1f;
                float tx = side > 0 ? 10f : rect.width - 44f;
                Fill(new Rect(tx, -3.5f, 34f, 3f), Color.Lerp(accent, Color.white, .45f));
                Fill(new Rect(side > 0 ? rect.width - 28f : 10f, rect.height + 1f, 18f, 2.5f), WithAlpha(accent, .85f));
            }
            GUI.matrix = old;
        }

        /// <summary>Glossy 3D glowing sci-fi slanted action button with outer bloom and sheen sweep.</summary>
        public static void GlossyActionButton(Rect rect, Color accent, float cut, bool hovered, float time)
        {
            if (!IsRepaint || rect.width <= 0 || rect.height <= 0) return;
            // Soft luminous neon aura behind button
            Draw(new Rect(rect.x - 42, rect.y - 26, rect.width + 84, rect.height + 52), Glow, WithAlpha(accent, hovered ? .58f : .44f));
            SkewFill(new Rect(rect.x + 2, rect.y + 6, rect.width, rect.height), new Color(0, 0, 0, .48f), cut);
            SkewFill(new Rect(rect.x - 3, rect.y - 3, rect.width + 6, rect.height + 6), WithAlpha(accent, hovered ? .42f : .26f), cut);

            Matrix4x4 old = GUI.matrix, shear = Matrix4x4.identity;
            shear.m01 = -cut / Mathf.Max(1f, rect.height);
            shear.m03 = cut * .5f;
            GUI.matrix = old * Matrix4x4.Translate(new Vector3(rect.x, rect.y, 0)) * shear;
            var local = new Rect(0, 0, rect.width, rect.height);
            Color top = Color.Lerp(accent, Color.white, hovered ? .38f : .24f);
            Color bottom = Color.Lerp(accent, Obsidian, hovered ? .28f : .40f);
            Gradient(local, top, bottom);
            // Upper glossy glass cap
            Fill(new Rect(2f, 2f, rect.width - 4f, rect.height * .42f), new Color(1f, 1f, 1f, hovered ? .18f : .12f));
            // Crisp specular border & bottom lip
            Color rim = Color.Lerp(accent, Color.white, .62f);
            Fill(new Rect(0, 0, rect.width, 2.5f), rim);
            Fill(new Rect(0, rect.height - 3f, rect.width, 3f), WithAlpha(Color.Lerp(accent, Color.white, .35f), .85f));
            Fill(new Rect(0, 0, 2.5f, rect.height), WithAlpha(rim, .85f));
            Fill(new Rect(rect.width - 2.5f, 0, 2.5f, rect.height), WithAlpha(rim, .85f));
            GUI.matrix = old;

            // Moving diagonal-feel sheen sweep clipped to button bounds
            float sweep = Mathf.Repeat(time * .62f, 2.0f) - .4f;
            GUI.BeginGroup(rect);
            Draw(new Rect(sweep * rect.width, 0, 96f, rect.height), Sheen, new Color(1f, 1f, 1f, hovered ? .38f : .24f));
            GUI.EndGroup();
        }

        /// <summary>Physical 3D keycap icon box for the merged footer control legend.</summary>
        public static void Keycap(Rect rect, string label, Texture2D icon, GUIStyle style, Font font, int fontSize, Color? accent = null)
        {
            if (!IsRepaint || rect.width <= 0 || rect.height <= 0) return;
            // Subtle bottom 3D keycap lip (4/16 texture margin * 12px screenBorder = 3px exact pad)
            var shadowRect = new Rect(rect.x - 3, rect.y - 1, rect.width + 6, rect.height + 8);
            DrawNineSlice(shadowRect, KeycapFill, .25f, 12f, new Color(.015f, .018f, .045f, .92f));
            var padded = new Rect(rect.x - 3, rect.y - 3, rect.width + 6, rect.height + 6);
            Color body = new Color(.095f, .11f, .22f, .86f);
            Color rim = accent ?? new Color(.64f, .70f, .90f, .62f);
            DrawNineSlice(padded, KeycapFill, .25f, 12f, body);
            DrawNineSlice(padded, KeycapBorder, .25f, 12f, rim);
            Fill(new Rect(rect.x + 6, rect.y + 1.5f, Mathf.Max(0, rect.width - 12), 1f), new Color(1f, 1f, 1f, .24f));
            if (icon != null)
            {
                float s = Mathf.Min(rect.width, rect.height) * .56f;
                Draw(new Rect(rect.center.x - s * .5f, rect.center.y - s * .5f, s, s), icon, Ivory);
            }
            else if (!string.IsNullOrEmpty(label) && style != null)
            {
                Color oldText = style.normal.textColor;
                Font oldFont = style.font;
                int oldSize = style.fontSize;
                TextAnchor oldAlign = style.alignment;
                FontStyle oldStyle = style.fontStyle;
                style.font = font;
                style.fontSize = fontSize;
                style.fontStyle = FontStyle.Normal;
                style.alignment = TextAnchor.MiddleCenter;
                style.normal.textColor = Ivory;
                GUI.Label(rect, label, style);
                style.normal.textColor = oldText;
                style.font = oldFont;
                style.fontSize = oldSize;
                style.alignment = oldAlign;
                style.fontStyle = oldStyle;
            }
        }

        /// <summary>
        /// High-transparency frosted holographic banner with dual-faction pink/cyan edge flares
        /// and camera viewfinder reticle — keeps characters visible right through the glass.
        /// </summary>
        public static void HoloBanner(Rect rect, Color leftAccent, Color rightAccent, float cut = 22f, bool showReticle = true)
        {
            if (!IsRepaint || rect.width <= 0 || rect.height <= 0) return;
            // Soft dual-team neon flares hugging the left and right edges
            Draw(new Rect(rect.x - 42, rect.y - 26, 130, rect.height + 52), Glow, WithAlpha(leftAccent, .46f));
            Draw(new Rect(rect.xMax - 88, rect.y - 26, 130, rect.height + 52), Glow, WithAlpha(rightAccent, .46f));

            Matrix4x4 old = GUI.matrix, shear = Matrix4x4.identity;
            shear.m01 = -cut / Mathf.Max(1f, rect.height);
            shear.m03 = cut * .5f;
            GUI.matrix = old * Matrix4x4.Translate(new Vector3(rect.x, rect.y, 0)) * shear;
            var local = new Rect(0, 0, rect.width, rect.height);

            // Translucent frosted glass body (allows fighter silhouettes & outfits to show through)
            GradientH(local, new Color(.14f, .06f, .18f, .46f), new Color(.05f, .14f, .22f, .46f));
            Fill(new Rect(0, 0, rect.width, rect.height * .36f), new Color(1f, 1f, 1f, .055f));
            Fill(new Rect(0, rect.height - 28f, rect.width, 28f), new Color(.02f, .025f, .06f, .22f));

            // Gradient horizontal borders (left pink -> right cyan)
            GradientH(new Rect(0, 0, rect.width, 2.2f), Color.Lerp(leftAccent, Color.white, .32f), Color.Lerp(rightAccent, Color.white, .32f));
            GradientH(new Rect(0, rect.height - 2.2f, rect.width, 2.2f), leftAccent, rightAccent);

            // Radiant left & right vertical neon edges
            Fill(new Rect(0, 0, 3.2f, rect.height), Color.Lerp(leftAccent, Color.white, .45f));
            Fill(new Rect(rect.width - 3.2f, 0, 3.2f, rect.height), Color.Lerp(rightAccent, Color.white, .45f));

            // Subtle inner mechanical corner brackets
            Fill(new Rect(10, 8, 18, 1.5f), WithAlpha(leftAccent, .72f));
            Fill(new Rect(10, 8, 1.5f, 14), WithAlpha(leftAccent, .72f));
            Fill(new Rect(rect.width - 28, rect.height - 9.5f, 18, 1.5f), WithAlpha(rightAccent, .72f));
            Fill(new Rect(rect.width - 11.5f, rect.height - 22, 1.5f, 14), WithAlpha(rightAccent, .72f));

            GUI.matrix = old;

            if (showReticle)
            {
                Draw(new Rect(rect.xMax - 42, rect.yMax - 30, 20, 20), IconReticle, WithAlpha(Color.Lerp(rightAccent, Color.white, .5f), .85f));
                Draw(new Rect(rect.x + 18, rect.y + 12, 16, 16), Sparkle, WithAlpha(leftAccent, .78f));
            }
        }

        /// <summary>Segmented slanted neon energy meter (e.g., 体力 / 机动 out of 5 segments).</summary>
        public static void SegmentedBar(Rect rect, int filled, int total, Color accent, Color? highlight = null)
        {
            if (!IsRepaint || total <= 0 || rect.width <= 0 || rect.height <= 0) return;
            const float gap = 4.5f;
            float segW = (rect.width - gap * (total - 1)) / total;
            Color light = highlight ?? Color.Lerp(accent, Color.white, .52f);
            Color emptyFill = new Color(.48f, .54f, .76f, .18f);
            for (int i = 0; i < total; i++)
            {
                var seg = new Rect(rect.x + i * (segW + gap), rect.y, segW, rect.height);
                bool active = i < filled;
                if (active)
                {
                    Draw(new Rect(seg.x - 5, seg.y - 5, seg.width + 10, seg.height + 10), Glow, WithAlpha(accent, .36f));
                    Color segCol = Color.Lerp(accent, light, (float)i / Mathf.Max(1, total - 1) * .45f);
                    SkewFill(seg, segCol, 4.5f);
                    SkewFill(new Rect(seg.x, seg.y, seg.width, seg.height * .36f), new Color(1f, 1f, 1f, .32f), 4.5f);
                }
                else
                {
                    SkewFill(seg, emptyFill, 4.5f);
                }
            }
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

        /// <summary>
        /// Smooth vertical gradient display lettering with soft neon outer glow and optional
        /// subtle metallic bevel — replaces heavy solid black outlines on modern glowing HUDs.
        /// </summary>
        public static void GlowGradientLettering(Rect rect, string text, GUIStyle style,
            Color topColor, Color bottomColor, Color glowColor, float glowRadius = 5f,
            float glowAlpha = .42f, bool metallicBevel = false)
        {
            if (!IsRepaint || string.IsNullOrEmpty(text) || style == null) return;
            Color oldText = style.normal.textColor;
            TextClipping oldClip = style.clipping;
            style.clipping = TextClipping.Overflow;
            SharedLabel.text = text;
            try
            {
                // Soft outer neon glow rings
                if (glowRadius > .1f && glowAlpha > .005f)
                {
                    style.normal.textColor = WithAlpha(glowColor, glowAlpha * .24f);
                    for (int i = 0; i < Ring8.Length; i++)
                    {
                        var d = Ring8[i];
                        GUI.Label(new Rect(rect.x + d.x * glowRadius, rect.y + d.y * glowRadius, rect.width, rect.height), SharedLabel, style);
                    }
                    style.normal.textColor = WithAlpha(glowColor, glowAlpha * .38f);
                    float innerR = glowRadius * .48f;
                    for (int i = 0; i < Ring4.Length; i++)
                    {
                        var d = Ring4[i];
                        GUI.Label(new Rect(rect.x + d.x * innerR, rect.y + d.y * innerR, rect.width, rect.height), SharedLabel, style);
                    }
                }

                // Soft subtle ambient depth shadow (no harsh solid black stroke)
                style.normal.textColor = new Color(.03f, .02f, .09f, metallicBevel ? .68f : .44f);
                GUI.Label(new Rect(rect.x + 2.5f, rect.y + 3.5f, rect.width, rect.height), SharedLabel, style);

                if (metallicBevel)
                {
                    // Thin metallic rim bevel for 3D embossed chrome/gold VS letters
                    style.normal.textColor = new Color(.22f, .12f, .04f, .88f);
                    for (int i = 0; i < Ring4.Length; i++)
                    {
                        var d = Ring4[i];
                        GUI.Label(new Rect(rect.x + d.x * 1.8f, rect.y + d.y * 1.8f, rect.width, rect.height), SharedLabel, style);
                    }
                    style.normal.textColor = new Color(1f, .98f, .92f, .55f);
                    GUI.Label(new Rect(rect.x - 1f, rect.y - 1.2f, rect.width, rect.height), SharedLabel, style);
                }

                // Smooth 6-band vertical gradient across the glyph height
                const int bands = 6;
                const float padX = 240f;
                float glyphH = Mathf.Min(rect.height, style.fontSize * .92f);
                float gTop = rect.y + (rect.height - glyphH) * .5f;
                for (int b = 0; b < bands; b++)
                {
                    float y0 = b == 0 ? rect.y - 40f : gTop + glyphH * (b / (float)bands);
                    float y1 = b == bands - 1 ? rect.yMax + 40f : gTop + glyphH * ((b + 1) / (float)bands);
                    float t = b / (float)(bands - 1);
                    GUI.BeginGroup(new Rect(rect.x - padX, y0, rect.width + padX * 2f, y1 - y0));
                    style.normal.textColor = Color.Lerp(topColor, bottomColor, t);
                    GUI.Label(new Rect(padX, rect.y - y0, rect.width, rect.height), SharedLabel, style);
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
