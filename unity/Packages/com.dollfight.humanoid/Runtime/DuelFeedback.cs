using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using UnityEngine;

namespace DollFight
{
    [Serializable]
    public sealed class DuelContact
    {
        public string id;
        public float time;
        public int round, attacker, defender;
        public string action, outcome, label;
        public float damage;
        public int comboCount;
        public bool counter;
        // Same canonical stage coordinates as DuelCapsule; convert at presentation.
        public Vector3 position;
    }

    // Only this component consumes contacts. Rendering any number of cameras or
    // IMGUI passes never creates another sound, impulse, or gameplay event.
    [DefaultExecutionOrder(13100)]
    public sealed class DuelFeedback : MonoBehaviour
    {
        public bool soundEnabled = true, shakeEnabled = true, hapticsEnabled = true;
        // Explicit diagnostic opt-in; normal gameplay still pauses feedback on focus loss.
        public bool ignoreApplicationFocus;
        [Range(0, 1)] public float volume = 0.7f;
        [Range(0, 1.5f)] public float intensity = 1;
        public DuelContact LastContact { get; private set; }
        public float ContactAge => LastContact == null ? float.PositiveInfinity : (float)Math.Max(0, Now - lastContactAt);

        const int VoiceCount = 12;
        const float KickSwingLead = .11f;
        static readonly Color ShieldTint = new Color(.64f, .86f, 1);
        readonly HashSet<string> consumed = new HashSet<string>(StringComparer.Ordinal);
        readonly HashSet<string> playedKickSwings = new HashSet<string>(StringComparer.Ordinal);
        readonly List<Pulse> pulses = new List<Pulse>(16);
        readonly List<PendingContact> pending = new List<PendingContact>(8);
        readonly LiveGuard[] liveGuards = new LiveGuard[2];
        // A clock seam permits deterministic boundary tests without changing Unity time.
        Func<double> clock = () => Time.realtimeSinceStartupAsDouble;
        double Now => clock();
        double lastContactAt, stopFrom, stopUntil, lastPlaybackSample = double.NaN;
        double vibrationUntil;
        float vibrationPower;
        bool focused = true, applicationPaused, activePlayback;
        DollFightDemo demo;
        DuelGuardShield shields;
        DuelImpactEffects impacts;
        DuelKickTrails kickTrails;
        internal int PunchEffects => impacts?.PunchCount ?? 0;
        internal int KickEffects => impacts?.KickCount ?? 0;
        internal int KickTrails => kickTrails?.TrailCount ?? 0;
        Camera targetCamera, shakenCamera;
        Vector3 appliedPosition;
        Quaternion appliedRotation = Quaternion.identity;
        Font font;
        GUIStyle impactText;
        AudioClip[] clips, sampledClips;
        AudioClip foleyPunch, foleyKickImpact, foleyKickSwing, shieldContact;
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
            public int kind;
            public bool kick, presented;
            public string damageText;
        }

        struct LiveGuard
        {
            public int reportedFrame;
            public double heldUntil;
            public float opacity;
        }

        public void Initialize(DollFightDemo owner, DuelContact[] contacts = null)
        {
            demo = owner;
            if (targetCamera != owner.MainCamera && shakenCamera != null) RestoreCamera(shakenCamera);
            targetCamera = owner.MainCamera;
            if (shields == null)
            {
                var shader = Resources.Load<Shader>("DollFight/Shaders/GuardShield");
                if (shader != null && shader.isSupported) shields = new DuelGuardShield(transform, shader);
                else Debug.LogWarning("DollFight guard shield shader unavailable.");
            }
            if (Application.isPlaying)
            {
                impacts ??= new DuelImpactEffects(transform);
                kickTrails ??= new DuelKickTrails(transform, contacts);
                if (clips == null) CreateAudio();
            }
        }

        internal void EnableLiveMode()
        {
            ignoreApplicationFocus = focused = true;
            ResetAt(0, null);
        }

        internal void PresentLiveContact(DuelContact contact)
        {
            if (!focused || applicationPaused || !isActiveAndEnabled) return;
            activePlayback = true;
            Emit(contact);
        }

        // Live cameras own the pose for their slots, including when the
        // skeleton is missing. Keep a short release grace for dropped samples.
        public void ReportLiveGuard(int player, bool held)
        {
            if ((uint)player >= liveGuards.Length || !focused || applicationPaused) return;
            ref var guard = ref liveGuards[player];
            guard.reportedFrame = Time.frameCount + 1;
            if (held) guard.heldUntil = Now + .085;
        }

        float UpdatePoseOpacity(int player, bool replayGuarding, float deltaTime)
        {
            ref var guard = ref liveGuards[player];
            if (demo?.LiveCombat?.GuardLock(player) > 0)
            {
                guard = default;
                return 0;
            }
            bool guarding = guard.reportedFrame == Time.frameCount + 1
                ? guard.heldUntil > Now : replayGuarding;
            guard.opacity = guarding ? .84f : Mathf.MoveTowards(guard.opacity, 0, deltaTime * 8);
            return guard.opacity;
        }

        void LateUpdate()
        {
            if (demo == null) return;
            if (!focused || applicationPaused || !demo.Ready || !demo.EnvironmentReady || demo.SelectionOpen || intensity <= 0)
            {
                HideShields();
                impacts?.Clear();
                kickTrails?.Clear();
                return;
            }

            double now = Now;
            PresentImpacts(now);
            impacts?.Tick(now);
            kickTrails?.Tick(demo.Actors, demo.time, demo.playing && demo.LiveCombat == null, now, intensity);
            if (shields == null) return;
            if (demo.SkillCinematic) { HideShields(); return; }
            for (int player = 0; player < liveGuards.Length; player++)
            {
                var actor = demo.Actors[player];
                float poseOpacity = UpdatePoseOpacity(player, actor.IsReplayGuarding, Time.unscaledDeltaTime);
                Pulse pulse = GuardPulse(player);
                float age = pulse.contact == null ? 1 : (float)(now - pulse.started);
                float fadeEnd = pulse.kind == 3 ? .26f : .55f;
                float ripple = Mathf.Clamp01(age / fadeEnd);
                float impactOpacity = .88f * (1 - Mathf.SmoothStep(0, 1, Mathf.InverseLerp(.13f, fadeEnd, age)));
                float opacity = Mathf.Clamp01(Mathf.Max(poseOpacity, impactOpacity) * intensity);
                Color tint = Color.Lerp(ShieldTint, pulse.color, .24f * (1 - ripple));
                shields.Draw(player, actor.Bones, demo.Actors[1 - player].Bones[0], opacity, tint,
                    pulse.contact, ripple);
            }
        }

        void PresentImpacts(double now)
        {
            if (impacts == null) return;
            for (int i = 0; i < pulses.Count; i++)
            {
                Pulse pulse = pulses[i];
                if (pulse.presented) continue;
                pulse.presented = true;
                pulses[i] = pulse;
                // Covers blocked contacts with the existing pose shield and
                // its local ripple. Damage contacts get the warm world effects.
                if (pulse.kind == 1 || pulse.kind == 2 || pulse.contact.action == "ultimate") continue;
                DuelContact contact = pulse.contact;
                if ((uint)contact.attacker >= demo.Actors.Length || (uint)contact.defender >= demo.Actors.Length ||
                    !float.IsFinite(contact.position.sqrMagnitude)) continue;
                Vector3 from = demo.Actors[contact.attacker].Bones[0].position;
                Vector3 to = demo.Actors[contact.defender].Bones[0].position;
                Vector3 direction = to - from;
                direction.y = 0;
                if (direction.sqrMagnitude < .0001f) direction = contact.attacker == 0 ? Vector3.left : Vector3.right;
                direction = (direction.normalized + Vector3.up * (pulse.kick ? .09f : .04f)).normalized;
                Vector3 position = HumanoidReplay.StageToUnity(contact.position);
                impacts.Play(position, direction, pulse.kick, intensity, demo.showPlayerViews, now);
            }
        }

        Pulse GuardPulse(int defender)
        {
            for (int i = pulses.Count - 1; i >= 0; i--)
            {
                var pulse = pulses[i];
                if (pulse.contact.defender != defender) continue;
                // A newer unguarded hit on the same player ends the old guard.
                return pulse.kind == 0 ? default : pulse;
            }
            return default;
        }

        void HideShields()
        {
            shields?.Hide();
            Array.Clear(liveGuards, 0, liveGuards.Length);
        }

        public void ResetAt(float time, DuelContact[] contacts)
        {
            ClearTransient();
            HideShields();
            consumed.Clear();
            playedKickSwings.Clear();
            if (contacts == null) return;
            for (int i = 0; i < contacts.Length; i++)
                if (contacts[i] != null && contacts[i].time <= time)
                    consumed.Add(ContactKey(contacts[i], i));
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
                if (activePlayback || pulses.Count != 0) ClearTransient();
                if (currentTime > previousTime) MarkThrough(currentTime, contacts);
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
            PlayKickSwings(currentTime, contacts);
        }

        void PlayKickSwings(float currentTime, DuelContact[] contacts)
        {
            if (!CanPlayAudio || foleyKickSwing == null) return;
            double now = Now;
            if (now < stopUntil) return;
            float replayRate = demo == null ? 1f : demo.PresentationRate * demo.speed;
            if (!float.IsFinite(replayRate) || replayRate <= 0) return;
            for (int i = 0; i < contacts.Length; i++)
            {
                var contact = contacts[i];
                if (contact == null || !float.IsFinite(contact.time)) continue;
                float secondsToContact = (contact.time - currentTime) / replayRate;
                if (secondsToContact < .028f || secondsToContact > KickSwingLead ||
                    !DuelKickTrails.IsKick(contact.action)) continue;
                string key = ContactKey(contact, i);
                if (consumed.Contains(key) || !playedKickSwings.Add(key)) continue;
                // Play the remaining anticipation after a seek or a late frame.
                // The impact itself is dispatched by Emit at the real contact.
                PlayVoice(foleyKickSwing, 1f, 1f, ContactPan(contact), now, KickSwingLead - secondsToContact);
            }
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
            if (camera == null || pulses.Count == 0 || !shakeEnabled || !activePlayback || !focused || applicationPaused || intensity <= 0) return;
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
            if (pulses.Count == 0 || Event.current == null || Event.current.type != EventType.Repaint || targetCamera == null ||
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
                    if (pulse.damageText == null) continue;
                    float age = (float)(now - pulse.started);
                    if (age < 0 || age > pulse.lifetime) continue;
                    Vector3 viewport = targetCamera.WorldToViewportPoint(HumanoidReplay.StageToUnity(pulse.contact.position));
                    if (viewport.z <= 0 || viewport.x < 0 || viewport.x > 1 || viewport.y < 0 || viewport.y > 1) continue;
                    Vector2 center = new Vector2(viewport.x * arenaPixels.width, (1 - viewport.y) * arenaPixels.height);
                    float progress = age / pulse.lifetime;
                    float fade = Mathf.Pow(1 - progress, 1.7f);
                    float side = AttackScreenSide(pulse.contact);
                    // Only the damage number is screen space. The burst is
                    // shared by all game cameras and depth-tested in the world.
                    float lane = pulse.contact.defender == 0 ? -36 : -14;
                    float pop = 1 + 0.2f * Mathf.Clamp01(1 - age / 0.09f);
                    Rect labelRect = new Rect(center.x + side * (35 + age * 16) * scale - 36 * scale,
                        center.y + (lane - age * 38) * scale, 72 * scale, 30 * scale);
                    impactText.fontSize = Mathf.Max(9, Mathf.RoundToInt((pulse.kind == 3 ? 23 : 19) * scale * pop));
                    GUI.color = new Color(0.025f, 0.035f, 0.055f, fade * strength);
                    GUI.Label(new Rect(labelRect.x + scale, labelRect.y + 2 * scale, labelRect.width, labelRect.height), pulse.damageText, impactText);
                    Color damageTint = Color.Lerp(pulse.color, new Color(1, .97f, .86f), .8f);
                    damageTint.a = Mathf.Clamp01(fade * strength);
                    GUI.color = damageTint;
                    GUI.Label(labelRect, pulse.damageText, impactText);
                }
            }
            finally
            {
                GUI.EndGroup();
                GUI.matrix = oldMatrix;
                GUI.color = oldColor;
            }
        }

        float AttackScreenSide(DuelContact contact)
        {
            if (demo != null && demo.Ready && (uint)contact.attacker < 2 && (uint)contact.defender < 2)
            {
                var from = demo.Actors[contact.attacker].Bones[2];
                var to = demo.Actors[contact.defender].Bones[2];
                float across = Vector3.Dot(to.position - from.position, targetCamera.transform.right);
                if (Mathf.Abs(across) > .025f) return Mathf.Sign(across);
            }
            return contact.attacker == 0 ? 1 : -1;
        }

        void Emit(DuelContact contact)
        {
            int kind = contact.outcome == "block" ? 1 : contact.outcome == "parry" ? 2 : contact.outcome == "guard_break" ? 3 : 0;
            bool kick = DuelKickTrails.IsKick(contact.action);
            bool heavy = contact.damage >= 12 || kick;
            float power = kind == 1 ? 0.3f : kind == 2 ? 0.52f : kind == 3 ? 1.2f : heavy ? 0.95f : 0.65f;
            Color color = kind == 1 ? new Color(.24f, .73f, 1) : kind == 2 ? new Color(.33f, 1, .86f) :
                kind == 3 ? new Color(1, .69f, .16f) : contact.attacker == 0 ? new Color(1, .48f, .10f) : new Color(1, .33f, .14f);
            double now = Now;
            LastContact = contact;
            lastContactAt = now;
            pulses.Add(new Pulse { contact = contact, started = now, power = power, kind = kind, kick = kick,
                lifetime = kind == 3 ? .70f : .58f, color = color, seed = StableSeed(contact.id),
                damageText = contact.damage > 0 ? "−" + contact.damage.ToString("0.#") : null });
            float strength = Mathf.Clamp(intensity, 0, 1.5f);
            if (strength > 0)
            {
                float pause = kind == 1 ? 0.04f : kind == 2 ? 0.05f : kind == 3 ? 0.075f : heavy ? 0.065f : 0.045f;
                if (stopUntil <= now) stopFrom = now;
                stopUntil = Math.Max(stopUntil, now + pause * Mathf.Min(1, strength));
                if (hapticsEnabled)
                {
                    vibrationPower = Mathf.Max(vibrationPower, power * strength * 0.6f);
                    vibrationUntil = Math.Max(vibrationUntil, now + (kind == 3 ? 0.17 : 0.1));
                    DuelGamepad.Set(vibrationPower * 0.7f, vibrationPower);
                }
            }
            if (CanPlayAudio && clips != null && contact.action != "ultimate")
            {
                float pan = ContactPan(contact);
                AudioClip selected = kind == 1 ? shieldContact : kind == 0 ? (kick ? foleyKickImpact : foleyPunch) : null;
                if (selected != null)
                {
                    PlayVoice(selected, 1f, 1f, pan, now);
                    return;
                }

                int sound = kind == 0 ? (heavy ? 1 : 0) : kind + 1;
                float pitch = 0.96f + StableSeed(contact.id + "audio") / (Mathf.PI * 2) * 0.08f;
                AudioClip sample = sampledClips == null ? null : sampledClips[sound];
                if (sample != null)
                {
                    PlayVoice(sample, pitch, kind == 1 ? 0.58f : kind == 2 ? 0.62f : 0.88f, pan, now);
                    PlayVoice(clips[sound], pitch, kind == 1 || kind == 2 ? 0.14f : 0.3f, pan, now);
                }
                else PlayVoice(clips[sound], pitch, kind == 1 ? 0.65f : 0.95f, pan, now);
            }
        }

        bool CanPlayAudio => soundEnabled && volume > 0 && voices != null;

        float ContactPan(DuelContact contact) => targetCamera == null ? 0 : Mathf.Clamp((targetCamera.WorldToViewportPoint(
            HumanoidReplay.StageToUnity(contact.position)).x - .5f) * 1.2f, -.6f, .6f);

        void PlayVoice(AudioClip clip, float pitch, float gain, float pan, double now, float startAt = 0)
        {
            AudioSource voice = voices[ReserveVoice(clip, pitch, now)];
            if (voice.isPlaying) voice.Stop();
            voice.clip = clip;
            voice.volume = Mathf.Clamp01(volume) * gain;
            voice.pitch = pitch;
            voice.panStereo = pan;
            if (startAt > 0)
                voice.timeSamples = Mathf.Clamp(Mathf.RoundToInt(startAt * clip.frequency), 0, clip.samples - 1);
            voice.Play();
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
            impacts?.Clear();
            kickTrails?.Clear();
            pulses.Clear();
            pending.Clear();
            LastContact = null;
            stopFrom = stopUntil = 0;
            lastPlaybackSample = double.NaN;
            if (shakenCamera != null) RestoreCamera(shakenCamera);
            if (voices != null) foreach (var voice in voices) if (voice != null) voice.Stop();
            if (voiceUntil != null) Array.Clear(voiceUntil, 0, voiceUntil.Length);
            nextVoice = 0;
            StopVibration();
        }

        void StopVibration()
        {
            if (vibrationPower > 0) DuelGamepad.Set(0, 0);
            vibrationPower = 0;
            vibrationUntil = 0;
        }

        void OnApplicationFocus(bool hasFocus) { focused = hasFocus || ignoreApplicationFocus; if (!focused) OnDisable(); }
        void OnApplicationPause(bool paused) { applicationPaused = paused; if (paused) OnDisable(); }
        void OnDisable() { ClearTransient(); HideShields(); }
        void OnApplicationQuit() { OnDisable(); }
        void OnDestroy()
        {
            ClearTransient();
            if (voices != null) foreach (var voice in voices) Release(voice);
            if (clips != null) foreach (var clip in clips) Release(clip);
            // Audio clips loaded from Resources are shared with other instances.
            // Only the procedural clips in clips belong to this component.
            Release(font);
            shields?.Dispose();
            impacts?.Dispose();
            kickTrails?.Dispose();
        }

        static void Release(UnityEngine.Object resource)
        {
            if (resource == null) return;
            if (Application.isPlaying) Destroy(resource); else DestroyImmediate(resource);
        }

        static bool IsImpact(string outcome) => outcome == "hit" || outcome == "guard_break" || outcome == "block" || outcome == "parry";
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
            impactText = new GUIStyle(GUI.skin.label) { font = font, fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleCenter };
        }

        void CreateAudio()
        {
            clips = new AudioClip[5];
            for (int kind = 0; kind < clips.Length; kind++) clips[kind] = MakeClip(kind);
            sampledClips = new[] {
                Resources.Load<AudioClip>("DollFight/Audio/impactPunch_medium_000"),
                Resources.Load<AudioClip>("DollFight/Audio/impactPunch_heavy_001"),
                Resources.Load<AudioClip>("DollFight/Audio/impactMetal_light_002"),
                Resources.Load<AudioClip>("DollFight/Audio/impactBell_heavy_004"),
                Resources.Load<AudioClip>("DollFight/Audio/impactGlass_heavy_000")
            };
            foleyPunch = Resources.Load<AudioClip>("DollFight/Audio/foley-punch");
            foleyKickSwing = Resources.Load<AudioClip>("DollFight/Audio/foley-kick-swing");
            foleyKickImpact = Resources.Load<AudioClip>("DollFight/Audio/foley-kick-impact");
            shieldContact = Resources.Load<AudioClip>("DollFight/Audio/shield-contact");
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
                if (metal)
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
            var clip = AudioClip.Create("Duel " + new[] { "light impact", "heavy impact", "guard", "parry", "guard break" }[kind], samples.Length, 1, rate, false);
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
