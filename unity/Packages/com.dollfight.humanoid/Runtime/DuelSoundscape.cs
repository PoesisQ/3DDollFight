using System;
using System.Collections.Generic;
using UnityEngine;

namespace DollFight
{
    /// <summary>Local loops and arcade cues layered around the impact mixer.</summary>
    public sealed class DuelSoundscape : MonoBehaviour
    {
        const int VoiceCount = 14;
        static readonly string[] LightWhooshes = { "whoosh-light", "whoosh-light-02", "whoosh-light-03", "whoosh-light-04" };
        static readonly string[] HeavyWhooshes = { "whoosh-heavy", "whoosh-heavy-02", "whoosh-heavy-03" };
        readonly Dictionary<string, AudioClip> clips = new Dictionary<string, AudioClip>(StringComparer.Ordinal);
        readonly AudioSource[] voices = new AudioSource[VoiceCount];
        readonly double[] voiceUntil = new double[VoiceCount];
        readonly double[] lastWhoosh = new double[2];
        readonly bool[] voiceUi = new bool[VoiceCount];
        readonly bool[] fullPower = new bool[2];
        readonly Queue<string> playerCalls = new Queue<string>();
        DollFightDemo demo;
        DuelFeedback feedback;
        enum Music { Title, Characters, Stages, Battle }
        AudioSource[] music;
        readonly float[] musicGains = new float[4];
        AudioSource announcer;
        float impactDuck;
        static float musicLevel = 1f;
        public static float MusicLevel
        {
            get => musicLevel;
            set => musicLevel = Mathf.Clamp01(value);
        }
        int nextVoice, introRound = -1, finishedRound = -1;
        int lightWhooshCursor, heavyWhooshCursor, uiMoveStep;
        string previousRoundState;
        enum ContactCall { None, Counter, Perfect, GuardCrush }
        ContactCall pendingCall;
        double callDeadline, announcerUntil;
        bool perfectAfterKo;
        public bool PlayerCallsPending => Audible && (playerCalls.Count > 0 || playerCallPlaying && AnnouncerBusy);
        bool playerCallPlaying;

        public void Initialize(DollFightDemo owner)
        {
            demo = owner;
            feedback = owner.Feedback;
            if (feedback != null)
            {
                feedback.Cleared += OnCleared;
                feedback.Impacted += OnImpact;
            }
            music = new[] {
                CreateLoop("bgm-title"), CreateLoop("bgm-character-select"),
                CreateLoop("bgm-stage-select"), CreateLoop("bgm-battle")
            };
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
            announcer.mute = !audible;
            announcer.volume = Volume;
            if (!audible)
            {
                if (AnnouncerBusy) announcer.Stop();
                announcerUntil = 0;
                pendingCall = ContactCall.None;
                perfectAfterKo = false;
                playerCalls.Clear();
                playerCallPlaying = false;
                foreach (var voice in voices) if (voice != null && voice.isPlaying) voice.Stop();
            }
            var art = demo.ActiveUltimateArt;
            if (art?.PerformanceId != null)
            {
                // The recorded cue already contains the stage bed, calls and impacts.
                Array.Clear(musicGains, 0, musicGains.Length);
                ApplyMusicGain();
                if (announcer.isPlaying) announcer.Stop();
                for (int i=0;i<voices.Length;i++)
                    if (!voiceUi[i] && voices[i].isPlaying) voices[i].Stop();
                pendingCall = ContactCall.None;
                return;
            }
            var frame = demo.CurrentFrame;
            if (demo.SelectionOpen && !AnnouncerBusy)
            {
                playerCallPlaying = playerCalls.Count > 0;
                if (playerCallPlaying) Announce(playerCalls.Dequeue());
            }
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
            var selection = demo.SelectionScreen;
            Music track = Music.Battle;
            float target = .34f;
            if (demo.SelectionOpen)
            {
                track = selection.TitlePage ? Music.Title : selection.CharactersPage ? Music.Characters : Music.Stages;
                target = .32f;
            }
            else if (demo.ActiveUltimate != null)
                target = .08f;
            else if (demo.IntroLocked || !demo.EnvironmentReady || frame == null)
                target = 0;
            else if (demo.LivePaused || !demo.LiveMode && !demo.playing || frame.roundState == "finished" || demo.MatchFinished)
                target = .16f;

            for (int i = 0; i < music.Length; i++)
            {
                var source = music[i];
                float wanted = i == (int)track ? target : 0;
                if (wanted > 0 && source.clip != null && !source.isPlaying)
                    source.Play();
                musicGains[i] = Mathf.MoveTowards(musicGains[i], wanted, dt * 1.25f);
                if (i != (int)track && musicGains[i] <= 0 && source.isPlaying)
                    source.Stop();
            }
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
            bool accent = impact.heavy || impact.kind == DuelImpactKind.Parry ||
                impact.kind == DuelImpactKind.GuardBreak || impact.kind == DuelImpactKind.Clash ||
                impact.contact?.critical == true;
            if (!accent) return;
            float duck = impact.kind == DuelImpactKind.GuardBreak || impact.contact?.critical == true ? .48f : .43f;
            impactDuck = Mathf.Max(impactDuck, duck);
            ApplyMusicGain();
        }

        void ApplyMusicGain()
        {
            float mix = Volume * MusicLevel * (1f - impactDuck);
            for (int i = 0; i < music.Length; i++)
            {
                music[i].mute = !Audible;
                music[i].volume = musicGains[i] * mix;
            }
        }

        void UpdateIntro(DuelFrame frame)
        {
            string round = RoundCue(frame);
            if (demo.LiveMode)
            {
                string state = frame.roundState;
                if (state == "ready" && previousRoundState != "ready")
                {
                    Play("ready", .62f);
                    Announce(round);
                }
                if (state == "fighting" && previousRoundState == "ready")
                {
                    Play("fight", .72f);
                    Announce(round == "final-round" ? "final-fight" : "round-fight");
                }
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
            if (ready && previousRoundState != "ready")
            {
                Play("ready", .62f);
                Announce(round + "-call");
                previousRoundState = "ready";
            }
            else if (fight && previousRoundState != "fight")
            {
                Play("fight", .72f);
                previousRoundState = "fight";
            }
        }

        string RoundCue(DuelFrame frame)
        {
            if (!demo.KnockoutMode && (frame.round >= 3 ||
                frame.wins != null && frame.wins.Length >= 2 && frame.wins[0] == 1 && frame.wins[1] == 1))
                return "final-round";
            if (frame.round == 2) return "round-2";
            return "round-1";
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

        public void UiMove() { Play("ui-move", .44f, .98f + (uiMoveStep++ % 3) * .025f, 0, true); }
        public void UiConfirm() { Play("ui-confirm", .56f, 1, 0, true); }

        public void PlayWhoosh(int player, bool heavy)
        {
            if (!Audible || voices[0] == null || demo == null || demo.SelectionOpen || demo.LivePaused || demo.ActiveUltimate != null) return;
            double now = Time.realtimeSinceStartupAsDouble;
            int slot = player == 1 ? 1 : 0;
            if (now - lastWhoosh[slot] < .12) return;
            lastWhoosh[slot] = now;
            string[] pool = heavy ? HeavyWhooshes : LightWhooshes;
            int cursor = heavy ? heavyWhooshCursor++ : lightWhooshCursor++;
            string cue = pool[cursor % pool.Length];
            float pitch = (heavy ? .94f : .96f) + ((cursor * 37 + slot * 13) % 11) * .013f;
            float pan = slot == 0 ? -.26f : .26f;
            Play(cue, heavy ? .46f : .34f, pitch, pan);
        }

        public void AnnouncePlayerConfirmation(int player)
        {
            if (!Audible) return;
            string cue = player == 0 ? "player-one" : "player-two";
            if (playerCalls.Count > 0 || AnnouncerBusy) playerCalls.Enqueue(cue);
            else
            {
                playerCallPlaying = true;
                Announce(cue);
            }
        }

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
            impactDuck = 0;
            pendingCall = ContactCall.None;
            perfectAfterKo = false;
            playerCalls.Clear();
            playerCallPlaying = false;
            announcerUntil = 0;
            if (announcer != null) announcer.Stop();
            var frame = demo.CurrentFrame;
            finishedRound = frame != null && (frame.roundState == "finished" || demo.MatchFinished) ? frame.round : -1;
            if (!demo.LiveMode || frame?.roundState != "ready") previousRoundState = null;
            System.Array.Clear(fullPower, 0, fullPower.Length);
            System.Array.Clear(lastWhoosh, 0, lastWhoosh.Length);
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
