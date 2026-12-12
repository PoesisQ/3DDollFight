using System;
using UnityEngine;

namespace DollFight
{
    /// <summary>Stable, unscaled-time combat framing layered below the existing impact shake.</summary>
    public sealed class DuelCameraDirector : IDisposable
    {
        const float ImpactSeconds = .15f;
        internal const float RoundKnockoutSeconds = .45f, MatchKnockoutSeconds = .78f, KnockoutRate = .28f;
        readonly DollFightDemo demo;
        readonly Camera camera;
        readonly DuelFeedback feedback;
        Vector3 basePosition, baseFocus, position, focus, initialMiddle;
        Quaternion baseRotation;
        float baseFov, baseSeparation, fov, impactAge = ImpactSeconds, impactFov, recoil, knockoutAge = -1;
        float wideYaw, liveYaw;
        int loser = -1, presentedRound = -1;
        bool captured, slowActive, matchKnockout;
        float previousTimeScale = 1, lastAppliedTimeScale = 1;

        internal bool ShowingRoundKnockout => !matchKnockout && knockoutAge >= 0 && knockoutAge < RoundKnockoutSeconds;

        public DuelCameraDirector(DollFightDemo owner, DuelFeedback events)
        {
            demo = owner ?? throw new ArgumentNullException(nameof(owner));
            camera = owner.MainCamera != null ? owner.MainCamera : throw new ArgumentNullException(nameof(owner.MainCamera));
            feedback = events;
            if (feedback == null) return;
            feedback.Impacted += OnImpact;
            feedback.Cleared += OnCleared;
        }

        void Capture()
        {
            var one = demo.Actors[0].Bones[0].position;
            var two = demo.Actors[1].Bones[0].position;
            Vector3 middle = (one + two) * .5f;
            basePosition = position = camera.transform.position;
            baseRotation = camera.transform.rotation;
            baseFov = fov = camera.fieldOfView;
            Vector3 forward = baseRotation * Vector3.forward;
            float depth = Mathf.Max(.1f, Vector3.Dot(middle - basePosition, forward));
            baseFocus = focus = basePosition + forward * depth;
            baseSeparation = Horizontal(one - two).magnitude;
            Vector3 broadside = FightNormal(one - two, -forward);
            float authoredYaw = Vector3.SignedAngle(broadside, Horizontal(-forward), Vector3.up);
            wideYaw = Mathf.Abs(authoredYaw) < 12 ? -18 : authoredYaw;
            initialMiddle = middle;
            captured = true;
        }

        public void Tick()
        {
            if (demo.Actors == null || demo.Actors.Length != 2 || demo.Actors[0] == null || demo.Actors[1] == null ||
                !demo.EnvironmentReady) return;
            if (!captured) Capture();
            float dt = Mathf.Min(Time.unscaledDeltaTime, .05f);
            UpdateKnockout(Time.unscaledDeltaTime);
            impactAge = Mathf.Min(ImpactSeconds, impactAge + dt);
            recoil = Mathf.MoveTowards(recoil, 0, dt * 1.4f);

            Vector3 one = demo.Actors[0].Bones[0].position;
            Vector3 two = demo.Actors[1].Bones[0].position;
            Vector3 middle = (one + two) * .5f;
            // The captured focus already contains each scan's hand-authored vertical framing.
            // Follow floor displacement and only a small amount of aerial hip motion.
            Vector3 follow = Horizontal(middle - initialMiddle);
            follow.y = Mathf.Clamp((middle.y - initialMiddle.y) * .18f, -.08f, .18f);
            float separation = Horizontal(one - two).magnitude;
            float spread = Mathf.Clamp(separation - baseSeparation, -1.4f, 3.5f);
            Vector3 back = -(baseRotation * Vector3.forward);
            float dolly = Mathf.Clamp(spread * .38f, -.22f, 1.25f) + recoil;
            Vector3 desiredPosition = basePosition + follow * .68f + back * dolly;
            Vector3 desiredFocus = baseFocus + follow * .55f;
            float desiredFov = baseFov + Mathf.Clamp(spread * 1.25f, -1.8f, 4.5f);

            if (demo.LiveMode)
            {
                // A shallow three-quarter view shows movement towards the camera.
                // At close range, turn towards broadside so the fighters stay apart
                // on screen. Only their floor positions can steer the camera.
                if (knockoutAge < 0 && !demo.LivePaused)
                {
                    float targetYaw = FramingYaw(one - two, back, wideYaw, liveYaw);
                    liveYaw = Mathf.MoveTowards(liveYaw, targetYaw, dt * 24);
                }
                desiredPosition = desiredFocus + Quaternion.AngleAxis(liveYaw, Vector3.up) *
                    (desiredPosition - desiredFocus);
            }

            float push = 0;
            if (knockoutAge >= 0)
            {
                push = Mathf.SmoothStep(0, 1, knockoutAge / .18f);
                if (!matchKnockout) push *= Mathf.SmoothStep(0, 1, (RoundKnockoutSeconds - knockoutAge) / .12f);
                Vector3 target = loser >= 0 ? demo.Actors[loser].Bones[2].position :
                    (demo.Actors[0].Bones[2].position + demo.Actors[1].Bones[2].position) * .5f;
                desiredFocus = Vector3.Lerp(desiredFocus, target, .30f * push);
                desiredPosition += baseRotation * Vector3.forward * (.48f * push);
                desiredFov -= 1.1f * push;
            }

            float followBlend = 1 - Mathf.Exp(-dt * 7.5f);
            position = Vector3.Lerp(position, desiredPosition, followBlend);
            focus = Vector3.Lerp(focus, desiredFocus, followBlend);
            float impact = impactAge < ImpactSeconds ? impactFov * Mathf.Pow(1 - impactAge / ImpactSeconds, 1.6f) : 0;
            fov = Mathf.Lerp(fov, desiredFov + impact, 1 - Mathf.Exp(-dt * 18));

            float clock = Time.unscaledTime;
            Vector3 breath = baseRotation * Vector3.right * (Mathf.Sin(clock * 1.31f) * .0055f) +
                baseRotation * Vector3.up * (Mathf.Sin(clock * 1.73f + .8f) * .004f);
            camera.transform.position = position + breath;
            Vector3 viewDir = focus - camera.transform.position;
            Quaternion look = viewDir.sqrMagnitude > 1e-6f ? Quaternion.LookRotation(viewDir, Vector3.up) : baseRotation;
            float tilt = loser >= 0 ? push * (loser == 0 ? -2.2f : 2.2f) : 0;
            camera.transform.rotation = look * Quaternion.Euler(Mathf.Sin(clock * 1.11f) * .025f, 0, tilt);
            camera.fieldOfView = Mathf.Clamp(fov, 28, 75);
        }

        void UpdateKnockout(float dt)
        {
            var frame = demo.CurrentFrame;
            bool finished = demo.MatchFinished;
            bool roundKo = frame != null && frame.IsRoundKnockout && (frame.roundState == "finished" || finished);
            bool legacyMatchKo = finished && !demo.LiveMode && demo.KnockoutMode && string.IsNullOrEmpty(frame.roundReason);
            if (!roundKo && !legacyMatchKo)
            {
                presentedRound = -1;
                if (knockoutAge >= 0) ResetKnockout();
                return;
            }
            if (presentedRound != frame.round)
            {
                if (demo.LivePaused || (!demo.LiveMode && !demo.playing && !finished)) return;
                ResetKnockout();
                presentedRound = frame.round;
                matchKnockout = finished;
                if (finished) demo.ScreenEffects?.StartImpact(3);
                knockoutAge = 0;
                int winner = legacyMatchKo ? frame.matchWinner : frame.roundWinner;
                loser = frame.roundReason != "double_ko" && (winner == 0 || winner == 1) ? 1 - winner : -1;
                lastAppliedTimeScale = previousTimeScale = Time.timeScale;
                // Live fighters sample their render poses locally. The sensor pipeline keeps real time.
                slowActive = !demo.LiveMode && previousTimeScale > 0;
            }
            else if (knockoutAge < 0) return; // Transient feedback was cleared during this verdict.
            else knockoutAge = Mathf.Min(knockoutAge + dt, matchKnockout ? MatchKnockoutSeconds : RoundKnockoutSeconds);
            if (!slowActive) return;
            if (Mathf.Abs(Time.timeScale - lastAppliedTimeScale) >= .0001f) { slowActive = false; return; }
            float slowScale = Mathf.Min(previousTimeScale, KnockoutRate);
            float duration = matchKnockout ? MatchKnockoutSeconds : RoundKnockoutSeconds;
            float release = matchKnockout ? .16f : .12f;
            if (knockoutAge < duration)
                ApplyTimeScale(Mathf.Lerp(slowScale, previousTimeScale, (knockoutAge - (duration - release)) / release));
            else RestoreTimeScale();
        }

        void ApplyTimeScale(float value)
        {
            lastAppliedTimeScale = value;
            Time.timeScale = value;
        }

        public void RestoreTimeScale()
        {
            if (!slowActive) return;
            // Never overwrite a pause or another system's newer time-scale request.
            if (Mathf.Abs(Time.timeScale - lastAppliedTimeScale) < .0001f) Time.timeScale = previousTimeScale;
            slowActive = false;
        }

        void OnImpact(DuelImpact impact)
        {
            bool key = impact.kind == DuelImpactKind.Parry || impact.kind == DuelImpactKind.GuardBreak ||
                impact.heavy && impact.kind == DuelImpactKind.Hit;
            if (!key) return;
            impactAge = 0;
            impactFov = impact.kind == DuelImpactKind.GuardBreak ? -3.2f : impact.kind == DuelImpactKind.Parry ? -2.4f : 2.1f;
            if (impact.heavy && impact.kind == DuelImpactKind.Hit) recoil = Mathf.Max(recoil, .18f);
        }

        void OnCleared()
        {
            impactAge = ImpactSeconds;
            recoil = 0;
            ResetKnockout();
        }

        void ResetKnockout()
        {
            knockoutAge = -1;
            loser = -1;
            RestoreTimeScale();
        }

        public void ResetTracking()
        {
            presentedRound = -1;
            OnCleared();
            if (!captured) return;
            liveYaw = 0;
            position = basePosition;
            focus = baseFocus;
            fov = baseFov;
        }

        public void RestoreBaseline()
        {
            ResetTracking();
            if (!captured || camera == null) return;
            camera.transform.SetPositionAndRotation(basePosition, baseRotation);
            camera.fieldOfView = baseFov;
        }

        public void Dispose()
        {
            ResetKnockout();
            if (feedback != null) { feedback.Impacted -= OnImpact; feedback.Cleared -= OnCleared; }
        }

        static Vector3 Horizontal(Vector3 value) { value.y = 0; return value; }

        static Vector3 FightNormal(Vector3 line, Vector3 back)
        {
            Vector3 normal = Vector3.Cross(line, Vector3.up).normalized;
            return Vector3.Dot(normal, back) < 0 ? -normal : normal;
        }

        static float FramingYaw(Vector3 line, Vector3 back, float wide, float previous)
        {
            line = Horizontal(line);
            back = Horizontal(back).normalized;
            Vector3 normal = FightNormal(line, back);
            // When the centres coincide or exchange sides along the view axis,
            // their separation doesn't define a stable camera direction.
            if (line.sqrMagnitude < .35f * .35f || Vector3.Dot(normal, back) < .35f) return previous;
            float spread = Mathf.SmoothStep(0, 1, Mathf.InverseLerp(.70f, 1.35f, line.magnitude));
            float toBroadside = Vector3.SignedAngle(back, normal, Vector3.up);
            // At close range the authored camera can already show both players.
            // Only the portion beyond a 25-degree broadside cone needs correcting.
            float closeYaw = Mathf.MoveTowards(toBroadside, 0, 25);
            float yaw = Mathf.Lerp(closeYaw, toBroadside + wide, spread);
            return Mathf.Clamp(yaw, -26, 26);
        }
    }
}
