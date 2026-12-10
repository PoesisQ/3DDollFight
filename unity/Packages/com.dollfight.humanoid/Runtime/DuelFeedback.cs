using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using UnityEngine;
using ImpactKind = DollFight.DuelImpactKind;

namespace DollFight
{
    internal enum MeleeImpactSound { None, Punch, Kick }

    [Serializable]
    public sealed class DuelContact
    {
        public string id;
        public float time;
        public int round, attacker, defender;
        public string action, outcome, label;
        public float damage;
        [NonSerialized] internal MeleeImpactSound meleeImpact;
        public int comboCount;
        public bool counter, heavyPunish, critical;
        // Same canonical stage coordinates as DuelCapsule; convert at presentation.
        public Vector3 position;
    }

    public enum DuelImpactKind { Hit, Block, Parry, GuardBreak, Glancing, Dodge, Clash }

    /// <summary>Presentation copy of one consumed contact, delivered once to visual listeners.</summary>
    public struct DuelImpact
    {
        public DuelContact contact;
        public DuelImpactKind kind;
        public Vector3 world;
        public Color color;
        public float power;
        public bool heavy, live;
    }

    // Only this component consumes contacts. Rendering any number of cameras or
    // IMGUI passes never creates another sound, impulse, or gameplay event.
    public sealed class DuelFeedback : MonoBehaviour
    {
        /// <summary>Raised once per consumed impact, after the existing sound/shake bookkeeping.</summary>
        public event Action<DuelImpact> Impacted;
        /// <summary>Raised whenever transient presentation must disappear (seek, pause, focus loss, reset).</summary>
        public event Action Cleared;
        public bool soundEnabled = true, shakeEnabled = true, hapticsEnabled = true;
        // Explicit diagnostic opt-in; normal gameplay still pauses feedback on focus loss.
        public bool ignoreApplicationFocus;
        [Range(0, 1)] public float volume = 0.7f;
        [Range(0, 1.5f)] public float intensity = 1;
        public DuelContact LastContact { get; private set; }
        public float ContactAge => LastContact == null ? float.PositiveInfinity : (float)Math.Max(0, Now - lastContactAt);
        readonly DuelContact[] liveSideContact = new DuelContact[2];
        readonly double[] liveSideTime = new double[2];

        const int VoiceCount = 16;
        readonly HashSet<string> consumed = new HashSet<string>(StringComparer.Ordinal);
        readonly List<Pulse> pulses = new List<Pulse>(16);
        readonly List<PendingContact> pending = new List<PendingContact>(8);
        // A clock seam permits deterministic boundary tests without changing Unity time.
        Func<double> clock = () => Time.realtimeSinceStartupAsDouble;
        double Now => clock();
        double lastContactAt, stopFrom, stopUntil, lastPlaybackSample = double.NaN;
        double vibrationUntil;
        float vibrationPower;
        bool focused = true, applicationPaused, activePlayback;
        Camera targetCamera, shakenCamera;
        Vector3 appliedPosition;
        Quaternion appliedRotation = Quaternion.identity;
        Texture2D ring, glow, slash;
        Font font, displayFont;
        GUIStyle impactText;
        AudioClip[] clips, sampledClips, critClips, wallSplatClips;
        AudioClip[][] arcadePools;
        readonly int[] poolCursor = new int[10];
        AudioSource[] voices;
        double[] voiceUntil;
        int nextVoice;


        struct PendingContact
        {
            public DuelContact contact;
            public int index;
        }

        struct Pulse
        {
            public DuelContact contact;
            public double started;
            public float power, seed, lifetime;
            public Color color;
            public ImpactKind kind;
            public string damageText;
            public bool live;
        }

        public void Initialize(Camera camera, Shader shader)
        {
            // GUI textures intentionally do not depend on a shader surviving build stripping.
            if (targetCamera != camera && shakenCamera != null) RestoreCamera(shakenCamera);
            targetCamera = camera;
            if (ring == null) ring = MakeTexture(true);
            if (glow == null) glow = MakeTexture(false);
            if (slash == null) slash = MakeSlashTexture();
            if (Application.isPlaying && clips == null) CreateAudio();
        }

        public void ResetAt(float time, DuelContact[] contacts)
        {
            ClearTransient();
            consumed.Clear();
            if (contacts == null) return;
            for (int i = 0; i < contacts.Length; i++)
                if (contacts[i] != null && contacts[i].time <= time)
                    consumed.Add(ContactKey(contacts[i], i));
        }

        public void TickLive(bool active)
        {
            if (!active || !focused || applicationPaused || !isActiveAndEnabled)
            {
                if (activePlayback) ClearTransient();
                return;
            }
            activePlayback = true;
            UpdateSettings();
        }

        // The live resolver delivers each contact once, including both sides of a trade.
        // It owns the sensor clock. Only the local pose renderer performs live hitstop.
        public void EmitLive(DuelContact contact, Color? hitColor = null)
        {
            if (!activePlayback || !focused || applicationPaused || !isActiveAndEnabled ||
                contact == null || !IsImpact(contact.outcome)) return;
            Emit(contact, live: true, hitColor: hitColor);
            int player = contact.outcome == "parry" || contact.outcome == "perfect_dodge" ||
                contact.outcome == "reflect" || contact.outcome == "deflect" ? contact.defender : contact.attacker;
            if (player < 0 || player > 1) return;
            liveSideContact[player] = contact;
            liveSideTime[player] = Now;
            if (contact.outcome == "clash")
            {
                liveSideContact[1 - player] = contact;
                liveSideTime[1 - player] = liveSideTime[player];
            }
        }

        public DuelContact LiveContact(int player, out float age)
        {
            var contact = liveSideContact[player];
            age = contact == null ? float.PositiveInfinity : (float)Math.Max(0, Now - liveSideTime[player]);
            return contact;
        }

        public void Advance(float previousTime, float currentTime, DuelContact[] contacts, bool playing)
        {
            if (!float.IsFinite(previousTime) || !float.IsFinite(currentTime)) return;
            if (currentTime < previousTime)
            {
                ResetAt(currentTime, contacts);
                return;
            }
            if (!playing || !focused || applicationPaused || !isActiveAndEnabled)
            {
                // Also mark the paused interval consumed, so resuming does not replay
                // contacts that passed while the application was unfocused.
                ClearTransient();
                MarkThrough(currentTime, contacts);
                return;
            }
            activePlayback = true;
            UpdateSettings();
            if (contacts == null || currentTime <= previousTime) return;
            pending.Clear();
            for (int i = 0; i < contacts.Length; i++)
            {
                var contact = contacts[i];
                if (contact == null || !float.IsFinite(contact.time) || contact.time <= previousTime || contact.time > currentTime) continue;
                if (consumed.Add(ContactKey(contact, i))) pending.Add(new PendingContact { contact = contact, index = i });
            }
            // Exported arrays are ordered, but chronological feedback remains correct
            // for hand-authored timelines and bidirectional contacts at the same time.
            pending.Sort((a, b) => a.contact.time != b.contact.time
                ? a.contact.time.CompareTo(b.contact.time) : a.index.CompareTo(b.index));
            foreach (var item in pending)
                if (IsImpact(item.contact.outcome)) Emit(item.contact);
            pending.Clear();
        }

        public float PlaybackDelta(float delta)
        {
            if (!float.IsFinite(delta) || delta <= 0) return 0;
            double now = Now;
            double previous = double.IsNaN(lastPlaybackSample) ? now : lastPlaybackSample;
            lastPlaybackSample = now;
            if (!focused || applicationPaused || !isActiveAndEnabled) return 0;
            if (!activePlayback || stopUntil <= previous) return delta;
            double elapsed = now - previous;
            if (elapsed <= 0.000001) return now < stopUntil ? 0 : delta;
            double stopped = Math.Max(0, Math.Min(now, stopUntil) - Math.Max(previous, stopFrom));
            return delta * (float)Math.Max(0, 1 - stopped / elapsed);
        }

        // Remove only the transform contribution owned by this component. External
        // camera motion between Apply and Restore is preserved, including world rotation.
        public void RestoreCamera(Camera camera)
        {
            if (camera == null || camera != shakenCamera) return;
            camera.transform.position -= appliedPosition;
            camera.transform.rotation *= Quaternion.Inverse(appliedRotation);
            shakenCamera = null;
            appliedPosition = Vector3.zero;
            appliedRotation = Quaternion.identity;
        }

        public void ApplyCamera(Camera camera)
        {
            if (shakenCamera != null) RestoreCamera(shakenCamera);
            if (camera == null || !shakeEnabled || !activePlayback || !focused || applicationPaused || intensity <= 0) return;
            float horizontal = 0, vertical = 0, roll = 0;
            double now = Now;
            foreach (var pulse in pulses)
            {
                float age = (float)(now - pulse.started);
                if (age < 0 || age > 0.32f) continue;
                float envelope = Mathf.Pow(1 - age / 0.32f, 2) * pulse.power;
                float sign = pulse.contact.attacker == 0 ? 1 : -1;
                horizontal += sign * Mathf.Cos(age * 78 + pulse.seed) * envelope;
                vertical += Mathf.Sin(age * 101 + pulse.seed) * envelope * 0.55f;
                roll += sign * Mathf.Sin(age * 58 + pulse.seed) * envelope;
            }
            float strength = Mathf.Clamp(intensity, 0, 1.5f);
            horizontal = Mathf.Clamp(horizontal, -1.5f, 1.5f) * strength;
            vertical = Mathf.Clamp(vertical, -1.5f, 1.5f) * strength;
            appliedPosition = camera.transform.right * (horizontal * 0.021f) + camera.transform.up * (vertical * 0.016f);
            appliedRotation = Quaternion.Euler(vertical * 0.48f, horizontal * 0.4f, Mathf.Clamp(roll, -1.5f, 1.5f) * strength * 0.6f);
            camera.transform.position += appliedPosition;
            camera.transform.rotation *= appliedRotation;
            shakenCamera = camera;
        }

        public void DrawOverlay(Rect arenaPixels)
        {
            if (Event.current == null || Event.current.type != EventType.Repaint || targetCamera == null || ring == null ||
                !activePlayback || !focused || applicationPaused || arenaPixels.width <= 0 || arenaPixels.height <= 0 || intensity <= 0) return;
            var oldMatrix = GUI.matrix;
            var oldColor = GUI.color;
            GUI.matrix = Matrix4x4.identity;
            GUI.BeginGroup(arenaPixels);
            try
            {
                EnsureTextStyles();
                float scale = Mathf.Min(arenaPixels.width / 1280f, arenaPixels.height / 720f);
                float strength = Mathf.Clamp(intensity, 0, 1.5f);
                double now = Now;
                foreach (var pulse in pulses)
                {
                    float age = (float)(now - pulse.started);
                    if (age < 0 || age > pulse.lifetime) continue;
                    Vector3 viewport = targetCamera.WorldToViewportPoint(HumanoidReplay.StageToUnity(pulse.contact.position));
                    if (viewport.z <= 0 || viewport.x < 0 || viewport.x > 1 || viewport.y < 0 || viewport.y > 1) continue;
                    Vector2 center = new Vector2(viewport.x * arenaPixels.width, (1 - viewport.y) * arenaPixels.height);
                    float progress = age / pulse.lifetime;
                    float fade = Mathf.Pow(1 - progress, 1.7f);
                    Color color = pulse.color;
                    if (pulse.kind == ImpactKind.Glancing)
                    {
                        if (!DuelParticleDirector.Enabled) DrawFlecks(pulse, center, age, scale * .54f, strength * .8f, 4);
                    }
                    else if (pulse.kind == ImpactKind.Dodge)
                    {
                        if (!DuelParticleDirector.Enabled) DrawDodge(pulse, center, age, scale, strength);
                    }
                    else if (pulse.kind == ImpactKind.Block || pulse.kind == ImpactKind.Parry)
                        DrawGuard(pulse, center, age, scale, strength);
                    else
                        DrawStrike(pulse, center, age, scale, strength);

                    // The HUD owns contact names, counters and combo totals. Only a small,
                    // preformatted damage number floats away from the actual contact.
                    if (pulse.damageText == null) continue;
                    float side = pulse.contact.defender == 0 ? -1 : 1;
                    float lane = pulse.contact.defender == 0 ? -36 : -14;
                    float pop = 1 + 0.2f * Mathf.Clamp01(1 - age / 0.09f);
                    Rect labelRect = new Rect(center.x + side * (35 + age * 16) * scale - 36 * scale,
                        center.y + (lane - age * 38) * scale, 72 * scale, 30 * scale);
                    float textSize = pulse.kind == ImpactKind.Glancing ? 16 : pulse.kind == ImpactKind.GuardBreak ? 30 : 25;
                    impactText.fontSize = Mathf.Max(9, Mathf.RoundToInt(textSize * scale * pop));
                    impactText.font = HasWideGlyph(pulse.damageText) || displayFont == null ? font : displayFont;
                    impactText.fontStyle = impactText.font == displayFont ? FontStyle.Normal : FontStyle.Bold;
                    labelRect = new Rect(labelRect.x - 20 * scale, labelRect.y - 6 * scale, labelRect.width + 40 * scale, labelRect.height + 12 * scale);
                    GUI.color = new Color(1, 1, 1, Mathf.Clamp01(fade * strength * 1.3f));
                    Color fillTop = Color.Lerp(color, new Color(1, 0.97f, 0.86f), 0.85f);
                    Color fillLow = Color.Lerp(color, new Color(1, 0.97f, 0.86f), 0.25f);
                    DuelUiArt.Lettering(labelRect, pulse.damageText, impactText, fillTop, new Color(0.03f, 0.02f, 0.06f, 1),
                        Mathf.Max(1.2f, 2.4f * scale), fillLow, new Color(color.r * .6f, color.g * .6f, color.b * .6f, .9f),
                        new Vector2(2.5f * scale, 3 * scale));
                }
            }
            finally
            {
                GUI.EndGroup();
                GUI.matrix = oldMatrix;
                GUI.color = oldColor;
            }
        }

        void DrawStrike(Pulse pulse, Vector2 center, float age, float scale, float strength)
        {
            float burst = Mathf.Clamp01(1 - age / 0.25f);
            float travel = Mathf.Sqrt(Mathf.Clamp01(age / 0.25f));
            float heavy = pulse.kind == ImpactKind.GuardBreak ? 1.28f : Mathf.Lerp(0.88f, 1.12f, pulse.power);
            float sign = pulse.contact.attacker == 0 ? 1 : -1;
            float angle = (sign > 0 ? -24 : 204) + Mathf.Sin(pulse.seed) * 13;
            Vector2 axis = Direction(angle * Mathf.Deg2Rad);
            Vector2 slashCenter = center + axis * travel * 17 * scale;
            // Separate colored, white-hot and opposing cuts give a jagged layered burst.
            // Every texture is generated once; these draws do not allocate meshes or pixels.
            float length = (94 + travel * 68) * scale * heavy;
            float width = (14 + burst * 13) * scale * heavy;
            GUI.color = WithAlpha(pulse.color, burst * 0.76f * strength);
            DrawSlash(slashCenter, length, width, angle);
            DrawSlash(center - axis * 7 * scale, length * 0.68f, width * 0.52f, angle + 72);
            GUI.color = new Color(1, 0.96f, 0.84f, burst * 0.94f * strength);
            DrawSlash(slashCenter, length * 0.77f, width * 0.3f, angle - 2);
            DrawSlash(center, length * 0.38f, width * 0.31f, angle + 72);

            float flash = Mathf.Clamp01(1 - age / (pulse.live ? .08f : .12f));
            // The world particle director owns glow, sparks and rings when it is active;
            // the overlay keeps only the crisp painted cuts so the two never double up.
            if (DuelParticleDirector.Enabled) return;
            float size = (pulse.kind == ImpactKind.GuardBreak ? 86 : 62) * scale;
            GUI.color = WithAlpha(pulse.color, flash * 0.7f * strength);
            GUI.DrawTexture(new Rect(center.x - size, center.y - size, size * 2, size * 2), glow);
            GUI.color = new Color(1, 0.98f, 0.9f, flash * strength);
            GUI.DrawTexture(new Rect(center.x - size * 0.42f, center.y - size * 0.42f, size * 0.84f, size * 0.84f), glow);
            DrawFlecks(pulse, center, age, scale, strength, pulse.kind == ImpactKind.GuardBreak ? 13 : 9);
            if (pulse.kind == ImpactKind.GuardBreak)
            {
                float radius = (24 + travel * 84) * scale;
                GUI.color = WithAlpha(pulse.color, burst * 0.54f * strength);
                GUI.DrawTexture(new Rect(center.x - radius, center.y - radius, radius * 2, radius * 2), ring);
            }
        }

        void DrawGuard(Pulse pulse, Vector2 center, float age, float scale, float strength)
        {
            bool parry = pulse.kind == ImpactKind.Parry;
            float progress = Mathf.Clamp01(age / (parry ? 0.32f : 0.25f));
            float fade = (1 - progress) * (1 - progress);
            // Crisp 2D painted anime deflect cuts complement the 3D guard ring & sparks.
            GUI.color = WithAlpha(pulse.color, fade * 0.88f * strength);
            DrawSlash(center, (parry ? 88 : 58) * scale, (parry ? 9 : 6) * scale, -44);
            if (parry)
            {
                GUI.color = new Color(1f, 0.98f, 0.88f, fade * 0.95f * strength);
                DrawSlash(center, 74 * scale, 4.5f * scale, 46);
                float star = (26 + progress * 14) * scale;
                DuelUiArt.Draw(new Rect(center.x - star, center.y - star, star * 2, star * 2), DuelUiArt.Sparkle,
                    new Color(0.88f, 1f, 0.96f, fade * strength));
            }
            if (DuelParticleDirector.Enabled) return;
            float radius = (18 + Mathf.Sqrt(progress) * (parry ? 62 : 45)) * scale;
            GUI.color = WithAlpha(pulse.color, fade * 0.95f * strength);
            GUI.DrawTexture(new Rect(center.x - radius, center.y - radius, radius * 2, radius * 2), ring);
            if (parry)
            {
                GUI.color = new Color(0.91f, 1, 0.95f, fade * strength);
                float inner = radius * 0.72f;
                GUI.DrawTexture(new Rect(center.x - inner, center.y - inner, inner * 2, inner * 2), ring);
                DrawSlash(center, (65 + progress * 32) * scale, 5 * scale, -42);
            }
            float flash = Mathf.Clamp01(1 - age / 0.1f);
            float size = (parry ? 62 : 42) * scale;
            GUI.color = WithAlpha(pulse.color, flash * 0.8f * strength);
            GUI.DrawTexture(new Rect(center.x - size / 2, center.y - size / 2, size, size), glow);
            DrawFlecks(pulse, center, age, scale, strength * 0.7f, parry ? 8 : 5);
        }

        void DrawDodge(Pulse pulse, Vector2 center, float age, float scale, float strength)
        {
            float progress = Mathf.Clamp01(age / .38f);
            float fade = (1 - progress) * (1 - progress) * strength;
            float side = pulse.contact.defender == 0 ? -1 : 1;
            for (int i = 0; i < 3; i++)
            {
                Vector2 echo = center - new Vector2(side * i * 13, -i * 2) * scale;
                float radius = (21 + 48 * Mathf.Sqrt(progress) - i * 3) * scale;
                GUI.color = WithAlpha(pulse.color, fade * (.94f - i * .22f));
                GUI.DrawTexture(new Rect(echo.x - radius * .7f, echo.y - radius, radius * 1.4f, radius * 2), ring);
            }
        }

        static void DrawFlecks(Pulse pulse, Vector2 center, float age, float scale, float strength, int count)
        {
            float life = pulse.kind == ImpactKind.GuardBreak ? 0.46f : 0.36f;
            float fade = Mathf.Clamp01(1 - age / life);
            float sign = pulse.contact.attacker == 0 ? 1 : -1;
            for (int i = 0; i < count; i++)
            {
                float angle = i * 2.399963f + pulse.seed;
                Vector2 direction = Direction(angle);
                // A forward bias sells the direction without obscuring the defender's face.
                direction.x += sign * 0.55f;
                direction.Normalize();
                float speed = 135 + (i % 4) * 41;
                Vector2 position = center + direction * (15 + age * speed) * scale + Vector2.down * age * age * 150 * scale;
                GUI.color = i % 3 == 0 ? new Color(1, 0.96f, 0.82f, fade * strength) : WithAlpha(pulse.color, fade * strength);
                DrawLine(position, position + direction * (3 + (i % 3) * 3) * fade * scale, (i % 3 == 0 ? 2.4f : 1.5f) * scale);
            }
        }

        void DrawSlash(Vector2 center, float length, float width, float angle)
        {
            Matrix4x4 matrix = GUI.matrix;
            GUIUtility.RotateAroundPivot(angle, center);
            GUI.DrawTexture(new Rect(center.x - length / 2, center.y - width / 2, length, width), slash);
            GUI.matrix = matrix;
        }

        static Vector2 Direction(float radians) => new Vector2(Mathf.Cos(radians), Mathf.Sin(radians));
        static Color WithAlpha(Color color, float alpha) => new Color(color.r, color.g, color.b, Mathf.Clamp01(alpha));

        void Emit(DuelContact contact, bool live = false, Color? hitColor = null)
        {
            EmitCore(contact, live, hitColor, out var impact);
            try { Impacted?.Invoke(impact); }
            catch (Exception e) { Debug.LogException(e); }
        }

        void EmitCore(DuelContact contact, bool live, Color? hitColor, out DuelImpact impact)
        {
            bool heavy = contact.damage >= 12 || contact.action == "wall_splat" || string.Equals(contact.action, "heavy", StringComparison.OrdinalIgnoreCase) ||
                (contact.action != null && contact.action.IndexOf("kick", StringComparison.OrdinalIgnoreCase) >= 0);
            ImpactKind kind;
            float power, pause, gain = .88f;
            int sound;
            Color color;
            switch (contact.outcome)
            {
                case "block":
                    kind = ImpactKind.Block; power = .3f; pause = .04f; sound = 2; gain = .58f;
                    color = new Color(.35f, .69f, 1); break;
                case "parry":
                case "reflect":
                case "deflect":
                    kind = ImpactKind.Parry; power = .52f; pause = .05f; sound = 3; gain = .62f;
                    color = new Color(.46f, 1, .77f); break;
                case "clash":
                    kind = ImpactKind.Clash; power = .80f; pause = .065f; sound = 2;
                    color = new Color(1, .87f, .52f); break;
                case "guard_break":
                    kind = ImpactKind.GuardBreak; power = 1.2f; pause = .075f; sound = 4;
                    color = new Color(1, .76f, .22f); break;
                case "glancing":
                    kind = ImpactKind.Glancing; power = .10f; pause = 0; sound = 5; gain = .45f;
                    color = new Color(.78f, .82f, .86f); break;
                case "perfect_dodge":
                    kind = ImpactKind.Dodge; power = .18f; pause = 0; sound = 6; gain = .70f;
                    color = new Color(.68f, 1, 1); break;
                default:
                    kind = ImpactKind.Hit; power = heavy ? .95f : .65f; pause = heavy ? .065f : .045f;
                    if (contact.heavyPunish) power = 1.35f;
                    sound = heavy ? 1 : 0;
                    color = hitColor ?? (contact.attacker == 0 ? new Color(.953f, .22f, .616f) : new Color(.251f, .812f, 1)); break;
            }
            impact = new DuelImpact { contact = contact, kind = kind, color = color, power = power, heavy = heavy || contact.heavyPunish,
                live = live, world = HumanoidReplay.StageToUnity(contact.position) };
            double now = Now;
            LastContact = contact;
            lastContactAt = now;
            string damagePrefix = contact.critical ? "暴击 −" : kind == ImpactKind.Glancing ? "虚招 −" : "−";
            pulses.Add(new Pulse { contact = contact, started = now, power = power, kind = kind, live = live,
                lifetime = kind == ImpactKind.GuardBreak ? 0.7f : 0.54f, color = color, seed = StableSeed(contact.id),
                damageText = contact.damage > 0 ? damagePrefix + contact.damage.ToString("0.#") : null });
            float strength = Mathf.Clamp(intensity, 0, 1.5f);
            if (strength > 0)
            {
                if (!live && pause > 0)
                {
                    if (stopUntil <= now) stopFrom = now;
                    stopUntil = Math.Max(stopUntil, now + pause * Mathf.Min(1, strength));
                }
                if (hapticsEnabled)
                {
                    vibrationPower = Mathf.Max(vibrationPower, power * strength * 0.6f);
                    vibrationUntil = Math.Max(vibrationUntil, now + (kind == ImpactKind.GuardBreak ? 0.17 : 0.1));
                    DuelGamepad.Set(vibrationPower * 0.7f, vibrationPower);
                }
            }
            bool silentContact = live && (kind == ImpactKind.Hit || kind == ImpactKind.Glancing) &&
                contact.damage <= 0 && contact.action != "wall_splat";
            if (soundEnabled && volume > 0 && clips != null && voices != null && !silentContact && contact.action != "ultimate")
            {
                float seedUnit = StableSeed(contact.id + "audio") / (Mathf.PI * 2);
                float pitch = 0.94f + seedUnit * 0.13f;
                float pan = targetCamera == null ? 0 : Mathf.Clamp((targetCamera.WorldToViewportPoint(
                    HumanoidReplay.StageToUnity(contact.position)).x - 0.5f) * 1.2f, -0.6f, 0.6f);
                bool meleeCue = contact.meleeImpact != MeleeImpactSound.None;
                if (meleeCue) sound = contact.meleeImpact == MeleeImpactSound.Kick ? 1 : 0;
                int poolIndex = kind == ImpactKind.Clash ? 7 : sound;
                if (kind == ImpactKind.Hit)
                    pitch += Mathf.Min(Mathf.Max(0, contact.comboCount - 1) * 0.018f, 0.09f);
                else if (kind == ImpactKind.Parry || kind == ImpactKind.GuardBreak || kind == ImpactKind.Clash)
                    pitch = 0.97f + seedUnit * 0.07f;
                // Live punch and kick samples require a confirmed, damaging body contact.
                // Recorded contacts already contain their resolved hit and damage.
                bool wallSplat = contact.action == "wall_splat";
                bool sampledHit = wallSplat || kind != ImpactKind.Hit || (live ? meleeCue : contact.damage > 0);
                AudioClip arcade = wallSplat ? PickArrayClip(wallSplatClips, 9, contact.id) :
                    (sampledHit ? PickArcadeClip(poolIndex, contact.id) : null);
                AudioClip sample = arcade ?? (sampledHit && sampledClips != null && sound < sampledClips.Length ? sampledClips[sound] : null);
                if (arcade != null)
                {
                    PlayVoice(arcade, pitch, gain, pan, now);
                    if (kind == ImpactKind.Hit && (contact.critical || contact.heavyPunish))
                    {
                        var flash = PickArrayClip(critClips, 8, contact.id);
                        if (flash != null) PlayVoice(flash, 0.98f + seedUnit * 0.06f, Mathf.Min(1f, gain * 0.78f), pan, now);
                    }
                    if (wallSplat)
                    {
                        var heavyHit = PickArcadeClip(1, contact.id + "wall");
                        if (heavyHit != null) PlayVoice(heavyHit, 0.90f + seedUnit * 0.06f, Mathf.Min(1f, gain * 0.65f), pan, now);
                    }
                }
                else if (sample != null)
                {
                    PlayVoice(sample, pitch, gain, pan, now);
                    PlayVoice(clips[sound], pitch, kind == ImpactKind.Block || kind == ImpactKind.Parry ? .14f : .30f, pan, now);
                }
                else PlayVoice(clips[sound], pitch, gain, pan, now);
            }
        }

        void PlayVoice(AudioClip clip, float pitch, float gain, float pan, double now)
        {
            AudioSource voice = voices[ReserveVoice(clip, pitch, now)];
            voice.clip = clip;
            voice.volume = Mathf.Clamp01(volume) * gain;
            voice.pitch = pitch;
            voice.panStereo = pan;
            voice.Play();
        }

        static AudioClip[] LoadPool(string prefix, int count)
        {
            var loaded = new List<AudioClip>(count);
            for (int i = 1; i <= count; i++)
            {
                var clip = Resources.Load<AudioClip>($"DollFight/Audio/{prefix}-0{i}");
                if (clip != null) loaded.Add(clip);
            }
            return loaded.Count > 0 ? loaded.ToArray() : null;
        }

        AudioClip PickArcadeClip(int poolIndex, string id) =>
            arcadePools != null && poolIndex >= 0 && poolIndex < arcadePools.Length
                ? PickArrayClip(arcadePools[poolIndex], poolIndex, id) : null;

        AudioClip PickArrayClip(AudioClip[] pool, int cursorSlot, string id)
        {
            if (pool == null || pool.Length == 0) return null;
            if (pool.Length == 1) return pool[0];
            int step = 1 + Mathf.FloorToInt(StableSeed(id + "pool") / (Mathf.PI * 2) * (pool.Length - 1));
            int next = (poolCursor[cursorSlot] + step) % pool.Length;
            poolCursor[cursorSlot] = next;
            return pool[next];
        }

        int ReserveVoice(AudioClip clip, float pitch, double now)
        {
            int chosen = -1;
            for (int i = 0; i < voices.Length; i++)
            {
                int candidate = (nextVoice + i) % voices.Length;
                // isPlaying alone can still be false before the DSP thread begins
                // the first sound. Reserve immediately so same-frame hits stay layered.
                if (voiceUntil[candidate] <= now && !voices[candidate].isPlaying) { chosen = candidate; break; }
            }
            if (chosen < 0)
            {
                chosen = 0;
                for (int i = 1; i < voices.Length; i++) if (voiceUntil[i] < voiceUntil[chosen]) chosen = i;
            }
            nextVoice = (chosen + 1) % voices.Length;
            voiceUntil[chosen] = now + clip.length / Mathf.Max(0.01f, pitch);
            return chosen;
        }

        void Update()
        {
            UpdateSettings();
            double now = Now;
            for (int i = pulses.Count - 1; i >= 0; i--)
                if (now - pulses[i].started > pulses[i].lifetime) pulses.RemoveAt(i);
            if (vibrationPower > 0 && now >= vibrationUntil) StopVibration();
        }

        void UpdateSettings()
        {
            if (!soundEnabled && voices != null)
                foreach (var voice in voices) if (voice != null && voice.isPlaying) voice.Stop();
            if (!hapticsEnabled || intensity <= 0) StopVibration();
            if (!shakeEnabled && shakenCamera != null) RestoreCamera(shakenCamera);
            if (intensity <= 0) stopFrom = stopUntil = 0;
        }

        void MarkThrough(float time, DuelContact[] contacts)
        {
            if (contacts == null) return;
            for (int i = 0; i < contacts.Length; i++)
                if (contacts[i] != null && contacts[i].time <= time) consumed.Add(ContactKey(contacts[i], i));
        }

        void ClearTransient()
        {
            activePlayback = false;
            pulses.Clear();
            pending.Clear();
            LastContact = null;
            Array.Clear(liveSideContact, 0, liveSideContact.Length);
            stopFrom = stopUntil = 0;
            lastPlaybackSample = double.NaN;
            if (shakenCamera != null) RestoreCamera(shakenCamera);
            if (voices != null) foreach (var voice in voices) if (voice != null) voice.Stop();
            if (voiceUntil != null) Array.Clear(voiceUntil, 0, voiceUntil.Length);
            nextVoice = 0;
            StopVibration();
            try { Cleared?.Invoke(); }
            catch (Exception e) { Debug.LogException(e); }
        }

        void StopVibration()
        {
            if (vibrationPower > 0) DuelGamepad.Set(0, 0);
            vibrationPower = 0;
            vibrationUntil = 0;
        }

        void OnApplicationFocus(bool hasFocus) { focused = hasFocus || ignoreApplicationFocus; if (!focused) ClearTransient(); }
        void OnApplicationPause(bool paused) { applicationPaused = paused; if (paused) ClearTransient(); }
        void OnDisable() { ClearTransient(); }
        void OnApplicationQuit() { ClearTransient(); }
        void OnDestroy()
        {
            ClearTransient();
            if (voices != null) foreach (var voice in voices) Release(voice);
            if (clips != null) foreach (var clip in clips) Release(clip);
            // sampledClips are borrowed Resources assets shared by other instances.
            // Only the procedural clips in clips belong to this component.
            Release(ring); Release(glow); Release(slash); Release(font);
        }

        static void Release(UnityEngine.Object resource)
        {
            if (resource == null) return;
            if (Application.isPlaying) Destroy(resource); else DestroyImmediate(resource);
        }

        static bool IsImpact(string outcome) => outcome == "hit" || outcome == "guard_break" || outcome == "block" ||
            outcome == "parry" || outcome == "glancing" || outcome == "perfect_dodge" || outcome == "clash" ||
            outcome == "reflect" || outcome == "deflect";
        static string ContactKey(DuelContact contact, int index) => !string.IsNullOrEmpty(contact.id) ? contact.id : "legacy:" + index;
        static float StableSeed(string id)
        {
            uint hash = 2166136261;
            if (id != null) foreach (char character in id) hash = unchecked((hash ^ character) * 16777619);
            return (hash % 10000) / 10000f * Mathf.PI * 2;
        }

        void EnsureTextStyles()
        {
            if (impactText != null) return;
            font = Font.CreateDynamicFontFromOSFont(new[] { "Microsoft YaHei", "Arial" }, 22);
            displayFont = Resources.Load<Font>("DollFight/Fonts/BarlowCondensed-ExtraBoldItalic");
            impactText = new GUIStyle(GUI.skin.label) { font = font, fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleCenter, clipping = TextClipping.Overflow };
        }

        static bool HasWideGlyph(string text)
        {
            if (text == null) return false;
            foreach (char c in text) if (c > 0x2FFF) return true;
            return false;
        }

        static void DrawLine(Vector2 from, Vector2 to, float width)
        {
            Vector2 delta = to - from;
            Matrix4x4 matrix = GUI.matrix;
            GUIUtility.RotateAroundPivot(Mathf.Atan2(delta.y, delta.x) * Mathf.Rad2Deg, from);
            GUI.DrawTexture(new Rect(from.x, from.y - width / 2, delta.magnitude, width), Texture2D.whiteTexture);
            GUI.matrix = matrix;
        }

        static Texture2D MakeTexture(bool isRing)
        {
            const int size = 128;
            var texture = new Texture2D(size, size, TextureFormat.RGBA32, false) {
                name = isRing ? "Duel impact ring" : "Duel impact glow", hideFlags = HideFlags.HideAndDontSave,
                filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp
            };
            var pixels = new Color[size * size];
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                {
                    float distance = new Vector2((x + 0.5f) / size * 2 - 1, (y + 0.5f) / size * 2 - 1).magnitude;
                    float alpha = isRing ? Mathf.Exp(-Mathf.Pow((distance - 0.81f) / 0.037f, 2)) :
                        Mathf.Pow(Mathf.Max(0, 1 - distance), 3);
                    pixels[y * size + x] = new Color(1, 1, 1, alpha);
                }
            texture.SetPixels(pixels); texture.Apply(false, true);
            return texture;
        }

        static Texture2D MakeSlashTexture()
        {
            const int width = 256, height = 64;
            var texture = new Texture2D(width, height, TextureFormat.RGBA32, false) {
                name = "Duel jagged impact slash", hideFlags = HideFlags.HideAndDontSave,
                filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp
            };
            // Deliberately uneven silhouette: pointed ends, two sharp notches and a
            // broad paint-like middle. Rasterize only during Initialize.
            Vector2[] outline = {
                new Vector2(0.01f, 0.58f), new Vector2(0.36f, 0.37f), new Vector2(0.29f, 0.24f),
                new Vector2(0.55f, 0.34f), new Vector2(0.91f, 0.08f), new Vector2(0.74f, 0.43f),
                new Vector2(0.99f, 0.42f), new Vector2(0.63f, 0.65f), new Vector2(0.73f, 0.79f),
                new Vector2(0.48f, 0.7f), new Vector2(0.18f, 0.94f), new Vector2(0.32f, 0.64f)
            };
            var pixels = new Color32[width * height];
            for (int y = 0; y < height; y++)
                for (int x = 0; x < width; x++)
                {
                    float px = (x + 0.5f) / width, py = (y + 0.5f) / height;
                    bool inside = false;
                    for (int i = 0, j = outline.Length - 1; i < outline.Length; j = i++)
                        if ((outline[i].y > py) != (outline[j].y > py) &&
                            px < (outline[j].x - outline[i].x) * (py - outline[i].y) / (outline[j].y - outline[i].y) + outline[i].x)
                            inside = !inside;
                    pixels[y * width + x] = new Color32(255, 255, 255, inside ? (byte)255 : (byte)0);
                }
            texture.SetPixels32(pixels); texture.Apply(false, true);
            return texture;
        }

        void CreateAudio()
        {
            clips = new AudioClip[7];
            for (int kind = 0; kind < clips.Length; kind++) clips[kind] = MakeClip(kind);
            sampledClips = new[] {
                Resources.Load<AudioClip>("DollFight/Audio/impactPunch_medium_000"),
                Resources.Load<AudioClip>("DollFight/Audio/impactPunch_heavy_001"),
                Resources.Load<AudioClip>("DollFight/Audio/impactMetal_light_002"),
                Resources.Load<AudioClip>("DollFight/Audio/impactBell_heavy_004"),
                Resources.Load<AudioClip>("DollFight/Audio/impactGlass_heavy_000")
            };
            arcadePools = new[] {
                LoadPool("sfx-hit-light", 4),
                LoadPool("sfx-hit-heavy", 4),
                LoadPool("sfx-block", 4),
                LoadPool("sfx-parry", 4),
                LoadPool("sfx-guard-break", 3),
                LoadPool("sfx-glancing", 3),
                LoadPool("sfx-dodge", 3),
                LoadPool("sfx-clash", 3)
            };
            critClips = LoadPool("sfx-crit-flash", 2);
            wallSplatClips = LoadPool("sfx-wall-splat", 2);
            Array.Clear(poolCursor, 0, poolCursor.Length);
            voices = new AudioSource[VoiceCount];
            voiceUntil = new double[VoiceCount];
            for (int i = 0; i < voices.Length; i++)
            {
                var voice = gameObject.AddComponent<AudioSource>();
                voice.playOnAwake = false;
                voice.loop = false;
                voice.spatialBlend = 0;
                voice.dopplerLevel = 0;
                voice.priority = 64;
                voices[i] = voice;
            }
        }

        static AudioClip MakeClip(int kind)
        {
            const int rate = 44100;
            bool metal = kind == 2 || kind == 3;
            float length = kind == 1 || kind == 4 ? 0.3f : metal ? 0.22f : 0.19f;
            var samples = new float[Mathf.CeilToInt(rate * length)];
            uint noiseState = (uint)(8471 + kind * 113);
            float phase = 0, filteredNoise = 0;
            for (int i = 0; i < samples.Length; i++)
            {
                float t = i / (float)rate;
                noiseState ^= noiseState << 13; noiseState ^= noiseState >> 17; noiseState ^= noiseState << 5;
                float noise = (noiseState & 65535) / 32767.5f - 1;
                filteredNoise = Mathf.Lerp(filteredNoise, noise, 0.19f);
                float attack = Mathf.Min(1, t / 0.0018f);
                float tail = Mathf.Clamp01((length - t) / 0.025f);
                float sample;
                if (kind == 5)
                {
                    sample = Mathf.Cos(2 * Mathf.PI * 87 * t) * Mathf.Exp(-t * 48) * .46f +
                        filteredNoise * Mathf.Exp(-t * 70) * .20f;
                }
                else if (kind == 6)
                {
                    float sweep = Mathf.Sin(Mathf.PI * t / length);
                    sample = (noise - filteredNoise) * sweep * sweep * .44f;
                }
                else if (metal)
                {
                    float baseHz = kind == 3 ? 1130 : 870;
                    sample = (Mathf.Sin(t * baseHz * Mathf.PI * 2) +
                        0.48f * Mathf.Sin(t * baseHz * 1.47f * Mathf.PI * 2) +
                        0.26f * Mathf.Sin(t * baseHz * 2.19f * Mathf.PI * 2)) * Mathf.Exp(-t * (kind == 3 ? 24 : 34)) * 0.27f;
                    sample += noise * Mathf.Exp(-t * 150) * 0.32f + filteredNoise * Mathf.Exp(-t * 50) * 0.13f;
                }
                else
                {
                    float bass = kind == 0 ? 105 : kind == 4 ? 67 : 73;
                    phase += (bass + 150 * Mathf.Exp(-t * 55)) * Mathf.PI * 2 / rate;
                    sample = Mathf.Sin(phase) * Mathf.Exp(-t * (kind == 0 ? 25 : 19)) * 0.6f;
                    sample += filteredNoise * Mathf.Exp(-t * 40) * 0.7f + noise * Mathf.Exp(-t * 190) * 0.36f;
                    if (kind == 4) sample += Mathf.Sin(t * 620 * Mathf.PI * 2) * Mathf.Exp(-t * 30) * 0.18f;
                }
                samples[i] = Mathf.Clamp(sample * attack * tail, -0.95f, 0.95f);
            }
            var clip = AudioClip.Create("Duel " + new[] { "light impact", "heavy impact", "guard", "parry", "guard break",
                "glancing", "dodge" }[kind], samples.Length, 1, rate, false);
            clip.hideFlags = HideFlags.HideAndDontSave;
            clip.SetData(samples, 0);
            return clip;
        }
    }

    // Optional XInput backend. Unsupported platforms, missing DLLs and unplugged
    // controllers are silent; there is no package or input-system dependency.
    static class DuelGamepad
    {
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
        [StructLayout(LayoutKind.Sequential)]
        struct Vibration { public ushort leftMotorSpeed, rightMotorSpeed; }
        [DllImport("xinput1_4.dll", EntryPoint = "XInputSetState")]
        static extern uint Set14(uint userIndex, ref Vibration vibration);
        [DllImport("xinput9_1_0.dll", EntryPoint = "XInputSetState")]
        static extern uint SetLegacy(uint userIndex, ref Vibration vibration);
        static int backend;
#endif
        public static void Set(float left, float right)
        {
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
            if (backend < 0) return;
            var vibration = new Vibration { leftMotorSpeed = (ushort)(Mathf.Clamp01(left) * 65535), rightMotorSpeed = (ushort)(Mathf.Clamp01(right) * 65535) };
            try
            {
                for (uint controller = 0; controller < 4; controller++)
                {
                    if (backend == 2) SetLegacy(controller, ref vibration);
                    else
                    {
                        try { Set14(controller, ref vibration); backend = 1; }
                        catch (DllNotFoundException) { backend = 2; SetLegacy(controller, ref vibration); }
                        catch (EntryPointNotFoundException) { backend = 2; SetLegacy(controller, ref vibration); }
                    }
                }
            }
            catch (DllNotFoundException) { backend = -1; }
            catch (EntryPointNotFoundException) { backend = -1; }
            catch (BadImageFormatException) { backend = -1; }
#endif
        }
    }
}
