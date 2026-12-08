using System;
using System.Collections.Generic;
using UnityEngine;

namespace DollFight
{
    /// <summary>Local loops, movement air and arcade cues layered around the existing impact mixer.</summary>
    public sealed class DuelSoundscape : MonoBehaviour
    {
        const int VoiceCount = 10;
        readonly Dictionary<string, AudioClip> clips = new Dictionary<string, AudioClip>(StringComparer.Ordinal);
        readonly AudioSource[] voices = new AudioSource[VoiceCount];
        readonly double[] voiceUntil = new double[VoiceCount];
        readonly bool[] voiceUi = new bool[VoiceCount];
        readonly bool[,] swinging = new bool[2, 4];
        readonly bool[] fullPower = new bool[2];
        DollFightDemo demo;
        DuelFeedback feedback;
        AudioSource music, combatStem, announcer;
        float bedGain, stemGain, combatMomentum, impactDuck;
        static float musicLevel = 1f;
        public static float MusicLevel
        {
            get => musicLevel;
            set => musicLevel = Mathf.Clamp01(value);
        }
        int nextVoice, introRound = -1, finishedRound = -1;
        string previousRoundState;
        enum ContactCall { None, Counter, Perfect, GuardCrush }
        ContactCall pendingCall;
        double callDeadline, announcerUntil;
        bool perfectAfterKo;

        public void Initialize(DollFightDemo owner)
        {
            demo = owner;
            feedback = owner.Feedback;
            if (feedback != null)
            {
                feedback.Cleared += OnCleared;
                feedback.Impacted += OnImpact;
            }
            string bedId = "bgm-" + demo.SelectedStageId;
            music = CreateLoop(bedId);
            combatStem = CreateLoop(bedId + "-combat");
            // One DSP downbeat for both loops. A silent stem continues in phase through menus and pauses.
            double downbeat = AudioSettings.dspTime + .12;
            if (music.clip != null) music.PlayScheduled(downbeat);
            if (combatStem.clip != null) combatStem.PlayScheduled(downbeat);
            announcer = gameObject.AddComponent<AudioSource>();
            announcer.playOnAwake = false;
            announcer.spatialBlend = 0;
            announcer.priority = 40;
            for (int i = 0; i < voices.Length; i++)
            {
                var voice = gameObject.AddComponent<AudioSource>();
                voice.playOnAwake = false; voice.loop = false; voice.spatialBlend = 0; voice.dopplerLevel = 0; voice.priority = 72;
                voices[i] = voice;
            }
        }

        AudioSource CreateLoop(string id)
        {
            var source = gameObject.AddComponent<AudioSource>();
            source.playOnAwake = false;
            source.loop = true;
            source.spatialBlend = 0;
            source.dopplerLevel = 0;
            source.priority = 96;
            source.volume = 0;
            source.mute = !Audible;
            source.clip = Load(id);
            return source;
        }

        AudioClip Load(string id)
        {
            if (clips.TryGetValue(id, out var clip)) return clip;
            clip = Resources.Load<AudioClip>("DollFight/Audio/" + id);
            clips[id] = clip;
            return clip;
        }

        bool Audible => feedback == null || feedback.soundEnabled && feedback.volume > 0;
        float Volume => feedback == null ? .7f : Mathf.Clamp01(feedback.volume);
        bool AnnouncerBusy => AudioSettings.dspTime < announcerUntil || announcer.isPlaying;

        void Update()
        {
            if (demo == null || music == null) return;
            bool audible = Audible;
            music.mute = combatStem.mute = announcer.mute = !audible;
            announcer.volume = Volume;
            if (!audible)
            {
                if (AnnouncerBusy) announcer.Stop();
                announcerUntil = 0;
                pendingCall = ContactCall.None;
                perfectAfterKo = false;
                foreach (var voice in voices) if (voice != null && voice.isPlaying) voice.Stop();
            }
            var frame = demo.CurrentFrame;
            UpdateMusic(frame, Mathf.Min(Time.unscaledDeltaTime, .12f));
            if (frame == null || !demo.EnvironmentReady || demo.SelectionOpen || demo.IntroLocked || demo.LivePaused) return;
            if (frame.roundState == "finished" || demo.MatchFinished)
            {
                UpdateFinish(frame);
                return;
            }
            finishedRound = -1;
            perfectAfterKo = false;
            UpdateIntro(frame);
            UpdatePower(frame);
            if (pendingCall != ContactCall.None && !AnnouncerBusy)
            {
                if (AudioSettings.dspTime <= callDeadline)
                    Announce(pendingCall == ContactCall.GuardCrush ? "guard-crush" :
                        pendingCall == ContactCall.Perfect ? "perfect" : "counter");
                pendingCall = ContactCall.None;
            }
        }

        void UpdateMusic(DuelFrame frame, float dt)
        {
            bool paused = demo.LiveMode ? demo.LivePaused : !demo.playing;
            bool fighting = frame != null && demo.EnvironmentReady && !demo.IntroLocked && !demo.SelectionOpen &&
                !paused && frame.matchState != "finished" && frame.roundState != "finished" &&
                (!demo.LiveMode || frame.roundState == "fighting");
            bool cinematic = demo.ActiveUltimate != null;
            float targetBed = cinematic ? .08f : fighting ? .26f : demo.SelectionOpen ? .12f : .16f;
            float targetStem = 0;
            if (fighting && !cinematic)
            {
                float tension = frame.overtime ? 1f : combatMomentum;
                if (frame.health != null)
                    for (int p = 0; p < 2 && p < frame.health.Length; p++)
                    {
                        float max = frame.maxHealth != null && frame.maxHealth.Length > p ? Mathf.Max(1, frame.maxHealth[p]) : 100;
                        tension = Mathf.Max(tension, Mathf.InverseLerp(.55f, .18f, frame.health[p] / max));
                    }
                targetStem = Mathf.Lerp(.12f, .32f, tension);
            }
            bedGain = Mathf.Lerp(bedGain, targetBed, 1 - Mathf.Exp(-dt * 4));
            stemGain = Mathf.Lerp(stemGain, targetStem, 1 - Mathf.Exp(-dt * (cinematic ? 9f : 2.4f)));
            combatMomentum = Mathf.MoveTowards(combatMomentum, 0, dt * .18f);
            impactDuck = Mathf.MoveTowards(impactDuck, 0, dt * 1.7f);
            if (announcer.isPlaying) impactDuck = Mathf.Max(impactDuck, .40f);
            ApplyMusicGain();
        }

        void OnImpact(DuelImpact impact)
        {
            if (Audible)
            {
                var cue = impact.kind == DuelImpactKind.GuardBreak ? ContactCall.GuardCrush :
                    impact.kind == DuelImpactKind.Parry || impact.kind == DuelImpactKind.Dodge ? ContactCall.Perfect :
                    impact.contact?.counter == true ? ContactCall.Counter : ContactCall.None;
                // Keep a single recent call across simultaneous trades. The round verdict takes precedence.
                double now = AudioSettings.dspTime;
                if (cue != ContactCall.None && (now > callDeadline || (int)cue >= (int)pendingCall))
                {
                    pendingCall = cue;
                    callDeadline = now + .65;
                }
            }
            bool accent = impact.heavy || impact.kind == DuelImpactKind.Parry || impact.kind == DuelImpactKind.GuardBreak;
            combatMomentum = Mathf.Clamp01(combatMomentum + Mathf.Clamp01(impact.power) * .31f);
            if (!accent) return;
            impactDuck = .43f;
            ApplyMusicGain();
        }

        void ApplyMusicGain()
        {
            float mix = Volume * MusicLevel * (1f - impactDuck);
            music.volume = bedGain * mix;
            combatStem.volume = stemGain * mix;
        }

        void UpdateIntro(DuelFrame frame)
        {
            if (demo.LiveMode)
            {
                string state = frame?.roundState;
                if (state == "ready" && previousRoundState != "ready") IntroCall("ready", .62f);
                if (state == "fighting" && previousRoundState == "ready") IntroCall("fight", .72f);
                previousRoundState = state;
                return;
            }
            if (!demo.playing || frame == null) return;
            if (introRound != frame.round)
            {
                introRound = frame.round;
                previousRoundState = null;
            }
            bool ready = demo.KnockoutMode ? demo.time < .7f : frame.roundRemaining > 29.3f;
            bool fight = demo.KnockoutMode ? demo.time >= .7f && demo.time < 1.5f : frame.roundRemaining <= 29.3f && frame.roundRemaining > 28.5f;
            if (ready && previousRoundState != "ready") { IntroCall("ready", .62f); previousRoundState = "ready"; }
            else if (fight && previousRoundState != "fight") { IntroCall("fight", .72f); previousRoundState = "fight"; }
        }

        void IntroCall(string id, float gain)
        {
            Play(id, gain);
            Announce(id);
        }

        void Announce(string id)
        {
            if (!Audible) return;
            var clip = Load("announcer-" + id);
            if (clip == null) return;
            announcer.clip = clip;
            announcer.volume = Volume;
            // isPlaying may still be false before the audio thread consumes the first buffer.
            announcerUntil = AudioSettings.dspTime + clip.length;
            announcer.Play();
        }

        void UpdatePower(DuelFrame frame)
        {
            if (frame?.power == null) return;
            for (int p = 0; p < 2 && p < frame.power.Length; p++)
            {
                bool ready = frame.power[p] >= LiveCombat.FullPower &&
                    frame.ultimateUsed != null && frame.ultimateUsed.Length > p && !frame.ultimateUsed[p] &&
                    frame.ultimateCooldown != null && frame.ultimateCooldown.Length > p && frame.ultimateCooldown[p] <= 0 &&
                    frame.roundState == "fighting";
                if (ready && !fullPower[p]) Play("power-full", .58f, 1, p == 0 ? -.22f : .22f);
                fullPower[p] = ready;
            }
        }

        void UpdateFinish(DuelFrame frame)
        {
            pendingCall = ContactCall.None;
            if (finishedRound != frame.round)
            {
                finishedRound = frame.round;
                int winner = frame.roundState == "finished" ? frame.roundWinner : frame.matchWinner;
                float maxHp = winner >= 0 && frame.maxHealth != null && winner < frame.maxHealth.Length ?
                    frame.maxHealth[winner] : 100f;
                bool wonPerfect = maxHp > 0 && winner >= 0 && winner < 2 && frame.health != null &&
                    winner < frame.health.Length && frame.health[winner] >= maxHp;
                bool legacyKo = !demo.LiveMode && demo.KnockoutMode && string.IsNullOrEmpty(frame.roundReason) && demo.MatchFinished;
                if (frame.IsRoundKnockout || legacyKo)
                {
                    Play("ko-sub", .95f);
                    Announce("ko");
                    perfectAfterKo = wonPerfect && Audible;
                }
                else if (wonPerfect) Announce("perfect");
                return;
            }
            if (perfectAfterKo && !AnnouncerBusy)
            {
                perfectAfterKo = false;
                Announce("perfect");
            }
        }

        public void Swing(int player, int limb, bool aboveThreshold, float intensity)
        {
            if (player < 0 || player > 1 || limb < 0 || limb > 3) return;
            if (!aboveThreshold || !Audible || demo.SelectionOpen || demo.IntroLocked) { swinging[player, limb] = false; return; }
            if (swinging[player, limb]) return;
            swinging[player, limb] = true;
            bool heavy = limb >= 2 && intensity > .2f || intensity > .62f;
            float pan = 0;
            if (demo.MainCamera != null && demo.Actors != null && demo.Actors[player] != null)
                pan = Mathf.Clamp((demo.MainCamera.WorldToViewportPoint(demo.Actors[player].Bones[0].position).x - .5f) * 1.1f, -.55f, .55f);
            Play(heavy ? "whoosh-heavy" : "whoosh-light", Mathf.Lerp(.18f, .42f, intensity), Mathf.Lerp(1.06f, .91f, intensity), pan);
        }

        public void ResetSwings() { System.Array.Clear(swinging, 0, swinging.Length); }
        public void UiMove() { Play("ui-move", .42f, 1, 0, true); }
        public void UiConfirm() { Play("ui-confirm", .55f, 1, 0, true); }

        void Play(string id, float gain, float pitch = 1, float pan = 0, bool ui = false)
        {
            if (!Audible || voices[0] == null) return;
            var clip = Load(id);
            if (clip == null) return;
            double now = Time.realtimeSinceStartupAsDouble;
            int chosen = -1;
            for (int i = 0; i < voices.Length; i++)
            {
                int candidate = (nextVoice + i) % voices.Length;
                if (voiceUntil[candidate] <= now && !voices[candidate].isPlaying) { chosen = candidate; break; }
            }
            if (chosen < 0)
            {
                chosen = 0;
                for (int i = 1; i < voices.Length; i++) if (voiceUntil[i] < voiceUntil[chosen]) chosen = i;
            }
            nextVoice = (chosen + 1) % voices.Length;
            var voice = voices[chosen];
            voice.Stop(); voice.clip = clip; voice.pitch = pitch; voice.panStereo = pan; voice.volume = gain * Volume;
            voiceUi[chosen] = ui; voiceUntil[chosen] = now + clip.length / Mathf.Max(.01f, pitch);
            voice.Play();
        }

        void OnCleared()
        {
            ResetSwings();
            combatMomentum = impactDuck = 0;
            pendingCall = ContactCall.None;
            perfectAfterKo = false;
            announcerUntil = 0;
            if (announcer != null) announcer.Stop();
            var frame = demo.CurrentFrame;
            finishedRound = frame != null && (frame.roundState == "finished" || demo.MatchFinished) ? frame.round : -1;
            if (!demo.LiveMode || frame?.roundState != "ready") previousRoundState = null;
            System.Array.Clear(fullPower, 0, fullPower.Length);
            for (int i = 0; i < voices.Length; i++)
            {
                if (voiceUi[i]) continue;
                if (voices[i] != null) voices[i].Stop();
                voiceUntil[i] = 0;
            }
        }

        void OnDestroy()
        {
            if (feedback != null)
            {
                feedback.Cleared -= OnCleared;
                feedback.Impacted -= OnImpact;
            }
        }
    }
}
