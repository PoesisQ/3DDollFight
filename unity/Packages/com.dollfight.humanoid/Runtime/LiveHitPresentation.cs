using System;
using UnityEngine;
using UnityEngine.Rendering;

namespace DollFight
{
    /// <summary>One fighter's render-only reaction, visual hitstop and hand cues.</summary>
    public sealed class LiveHitPresentation : MonoBehaviour
    {
        const int BoneCount = 19;
        const float RecoilSeconds = .25f, CatchUpSeconds = .10f;
        // At most 60 samples/sec for the longest KO shot (0.78 s), plus its first sample.
        const int KnockoutSamples = 48;
        static readonly Color Pink = new Color(1, .14f, .64f), Ice = new Color(.23f, .86f, 1);
        static readonly Color Amber = new Color(1, .58f, .08f), Gold = new Color(1, .94f, .26f);
        static readonly int Tint = Shader.PropertyToID("_Color");
        static readonly Vector2[] Circle = UnitCircle(32);

        struct Impulse
        {
            public Vector3 axis;
            public float angle;
            public double start;
        }

        readonly Pose[] sensorLocal = new Pose[BoneCount];
        readonly Pose[] frozen = new Pose[BoneCount], current = new Pose[BoneCount];
        readonly Pose[] knockoutPoses = new Pose[KnockoutSamples * BoneCount];
        readonly double[] knockoutTimes = new double[KnockoutSamples];
        int knockoutSamples;
        double knockoutStart = double.NegativeInfinity;
        readonly Impulse[] impulses = new Impulse[BoneCount];
        readonly Vector3[] ringPoints = new Vector3[Circle.Length];
        readonly TrailRenderer[] trails = new TrailRenderer[2];
        readonly LineRenderer[] hands = new LineRenderer[2];
        Func<double> clock = () => Time.realtimeSinceStartupAsDouble;
        Transform[] bones;
        Shader lineShader;
        Color ultimateColor;
        int slot;
        bool poseApplied, wasUltimateReady;
        double recoilEnd, freezeEnd = double.NegativeInfinity, driveStart = double.NegativeInfinity;
        float pendingFreeze;
        GameObject effects;
        LineRenderer palmRing, driveRing;
        Material material;
        MaterialPropertyBlock properties;

        public void Initialize(HumanoidReplay actor, int slot, Shader lineShader, Color? ultimateColor = null)
        {
            if (actor == null || actor.Bones == null || actor.Bones.Length != BoneCount)
                throw new ArgumentException("Live hit presentation needs the evaluated 19-bone rig.", nameof(actor));
            Clear();
            if (effects != null && (this.slot != slot || this.lineShader != lineShader)) ReleaseEffects();
            bones = actor.Bones;
            this.slot = slot;
            this.lineShader = lineShader;
            this.ultimateColor = ultimateColor ?? Gold;
        }

        /// <summary>Call before reading or retargeting the next sensor pose.</summary>
        public void RestorePose()
        {
            if (!poseApplied) return;
            for (int i = 0; i < BoneCount; i++)
            {
                var bone = bones[i];
                if (bone != null) bone.SetLocalPositionAndRotation(sensorLocal[i].position, sensorLocal[i].rotation);
            }
            poseApplied = false;
        }

        public void Impact(string outcome, string zone, int side, Vector3 hitDirection, bool heavy, bool ko)
        {
            if (bones == null) return;
            bool displacedArm = outcome == "parry" || outcome == "guard_break" || outcome == "clash" || outcome == "deflect";
            double now = clock();
            if (ko || displacedArm || heavy && outcome == "hit")
                pendingFreeze = Mathf.Max(pendingFreeze, ko ? .18f : outcome == "parry" ? .055f : .065f);
            if (displacedArm)
            {
                for (int hand = 0; hand < 2; hand++)
                {
                    if (side >= 0 && side != hand) continue;
                    int upper = hand == 0 ? 5 : 8;
                    Vector3 outward = (bones[upper].position - bones[hand == 0 ? 8 : 5].position).normalized;
                    Vector3 arm = bones[upper + 2].position - bones[upper].position;
                    Vector3 recoil = outcome == "deflect" ? hitDirection : outward + hitDirection.normalized * .35f + Vector3.up * .15f;
                    Vector3 axis = Vector3.Cross(arm, recoil);
                    ImpulseAt(upper, axis, 17, now);
                    ImpulseAt(upper + 1, axis, 8, now);
                }
            }
            if (outcome != "hit" && outcome != "guard_break") return;
            Vector3 tiltAxis = Vector3.Cross(Vector3.up, hitDirection);
            if (tiltAxis.sqrMagnitude < .0001f) tiltAxis = bones[8].position - bones[5].position;
            if (zone == "head")
            {
                float degrees = heavy || ko ? 28 : 18;
                ImpulseAt(3, tiltAxis, degrees * .55f, now);
                ImpulseAt(4, tiltAxis, degrees * .45f, now);
            }
            else if (zone == "leg")
            {
                // Tip the pelvis and buckle the struck thigh back along the sweep.
                float degrees = heavy || ko ? 24 : 16;
                ImpulseAt(0, tiltAxis, degrees * .30f, now);
                if (side == 0 || side == 1) ImpulseAt(side == 0 ? 11 : 15, -tiltAxis, degrees, now);
            }
            else if (zone == "torso" || zone == "body" || outcome == "guard_break")
            {
                float degrees = heavy || ko ? 20 : 12;
                ImpulseAt(1, -tiltAxis, degrees * .60f, now);
                ImpulseAt(2, -tiltAxis, degrees * .40f, now);
            }
        }

        void ImpulseAt(int index, Vector3 axis, float degrees, double now)
        {
            if (axis.sqrMagnitude < .0001f) return;
            impulses[index] = new Impulse { axis = axis.normalized, angle = degrees, start = now };
            recoilEnd = now + RecoilSeconds;
        }

        /// <summary>Call after both fighters have been sampled and all contacts resolved.</summary>
        public void Present(bool chargeLeft, bool chargeRight, bool palmStartup, bool counterBuff, bool ultimateReady,
            float knockoutSeconds = 0)
        {
            if (bones == null) return;
            double now = clock();
            if (knockoutSeconds <= 0) knockoutStart = double.NegativeInfinity;
            else if (double.IsNegativeInfinity(knockoutStart)) { knockoutStart = now; knockoutSamples = 0; }
            bool slowing = now - knockoutStart < knockoutSeconds;
            if (slowing || now < recoilEnd || pendingFreeze > 0 || now < freezeEnd + CatchUpSeconds)
            {
                for (int i = 0; i < BoneCount; i++)
                    sensorLocal[i] = new Pose(bones[i].localPosition, bones[i].localRotation);
                poseApplied = true;
                double poseTime = slowing ? SampleKnockoutPose(now, knockoutSeconds) : now;
                for (int i = 0; i < BoneCount; i++)
                {
                    Impulse impulse = impulses[i];
                    float age = (float)(poseTime - impulse.start);
                    if (impulse.angle == 0 || age < 0 || age >= RecoilSeconds) continue;
                    // Homogeneous underdamped spring, released at full deflection with zero velocity.
                    const float decay = 22f, frequency = 24f;
                    float spring = Mathf.Exp(-decay * age) * (Mathf.Cos(frequency * age) +
                        decay / frequency * Mathf.Sin(frequency * age));
                    bones[i].rotation = Quaternion.AngleAxis(spring * impulse.angle, impulse.axis) * bones[i].rotation;
                }
                if (pendingFreeze > 0)
                {
                    CaptureWorld(frozen);
                    freezeEnd = Math.Max(freezeEnd, now + pendingFreeze);
                    pendingFreeze = 0;
                }
                if (now < freezeEnd + CatchUpSeconds)
                {
                    // Read all displayed world targets before writing their parents.
                    CaptureWorld(current);
                    float t = Mathf.SmoothStep(0, 1, Mathf.Clamp01((float)(now - freezeEnd) / CatchUpSeconds));
                    for (int i = 0; i < BoneCount; i++)
                        bones[i].SetPositionAndRotation(Vector3.Lerp(frozen[i].position, current[i].position, t),
                            Quaternion.Slerp(frozen[i].rotation, current[i].rotation, t));
                }
            }
            HandCues(chargeLeft, chargeRight, palmStartup, counterBuff, ultimateReady, now);
        }

        double SampleKnockoutPose(double now, float duration)
        {
            if (knockoutSamples == 0 || (knockoutSamples < KnockoutSamples &&
                now - knockoutTimes[knockoutSamples - 1] >= 1.0 / 60))
            {
                knockoutTimes[knockoutSamples] = now;
                Array.Copy(sensorLocal, 0, knockoutPoses, knockoutSamples * BoneCount, BoneCount);
                knockoutSamples++;
            }

            float elapsed = (float)(now - knockoutStart);
            float catchUp = Mathf.SmoothStep(0, 1, Mathf.InverseLerp(duration * .65f, duration, elapsed));
            double sampleTime = knockoutStart + elapsed * Mathf.Lerp(DuelCameraDirector.KnockoutRate, 1, catchUp);
            int left = 0;
            while (left + 1 < knockoutSamples && knockoutTimes[left + 1] <= sampleTime) left++;
            // Between stored samples, the live sensor pose is the newest interpolation endpoint.
            int right = left + 1;
            double endTime = right < knockoutSamples ? knockoutTimes[right] : now;
            float t = endTime > knockoutTimes[left] ? (float)((sampleTime - knockoutTimes[left]) / (endTime - knockoutTimes[left])) : 0;
            for (int i = 0; i < BoneCount; i++)
            {
                Pose a = knockoutPoses[left * BoneCount + i];
                Pose b = right < knockoutSamples ? knockoutPoses[right * BoneCount + i] : sensorLocal[i];
                bones[i].SetLocalPositionAndRotation(Vector3.Lerp(a.position, b.position, t), Quaternion.Slerp(a.rotation, b.rotation, t));
            }
            return sampleTime;
        }

        void CaptureWorld(Pose[] destination)
        {
            for (int i = 0; i < BoneCount; i++)
                destination[i] = new Pose(bones[i].position, bones[i].rotation);
        }

        void HandCues(bool chargeLeft, bool chargeRight, bool pushing, bool counter, bool drive, double now)
        {
            if (lineShader == null) return;
            if (drive && !wasUltimateReady) driveStart = now;
            wasUltimateReady = drive;
            if (effects == null)
            {
                if (!chargeLeft && !chargeRight && !pushing && !counter && !drive) return;
                BuildEffects();
            }
            Vector3 side = Vector3.ProjectOnPlane(bones[8].position - bones[5].position, Vector3.up).normalized;
            Vector3 forward = Vector3.Cross(side, Vector3.up);
            // A canted ring reads along the arena axis as well as from a player's eye.
            Vector3 across = (side + forward * .6f).normalized;
            float pulse = .5f + .5f * Mathf.Sin((float)(now % 100) * 15);
            Color player = slot == 0 ? Pink : Ice;
            for (int i = 0; i < 2; i++)
            {
                bool charged = i == 0 ? chargeLeft : chargeRight;
                Vector3 wrist = bones[i == 0 ? 7 : 10].position;
                var trail = trails[i];
                trail.transform.position = wrist;
                bool trailOn = charged || drive;
                if (trailOn) SetTint(trail, drive ? ultimateColor : player);
                if (trailOn && !trail.emitting) trail.Clear();
                trail.emitting = trailOn;
                var ring = hands[i];
                ring.enabled = charged || counter || drive;
                if (ring.enabled)
                {
                    SetTint(ring, Color.Lerp(counter ? Gold : drive ? ultimateColor : player, Color.white, pulse * .32f));
                    SetRing(ring, wrist, across, Vector3.up, .055f + .018f * pulse);
                }
            }
            palmRing.enabled = pushing;
            if (pushing)
                SetRing(palmRing, (bones[7].position + bones[10].position) * .5f, across, Vector3.up, .09f + pulse * .035f);
            float wave = (float)(now - driveStart) / .42f;
            driveRing.enabled = wave >= 0 && wave < 1;
            if (driveRing.enabled)
            {
                SetTint(driveRing, ultimateColor);
                driveRing.widthMultiplier = (1 - wave) * .035f;
                SetRing(driveRing, bones[0].position, side, forward, Mathf.Lerp(.14f, .95f, wave));
            }
        }

        void BuildEffects()
        {
            effects = new GameObject("Live hand cues");
            effects.transform.SetParent(transform, false);
            // Main camera + opponent camera + the owner's near-body camera.
            effects.layer = 12 + slot;
            material = new Material(lineShader) { hideFlags = HideFlags.HideAndDontSave };
            properties = new MaterialPropertyBlock();
            Color player = slot == 0 ? Pink : Ice;
            for (int i = 0; i < 2; i++)
            {
                hands[i] = Ring("Hand charge", player, .008f);
                var trail = Child("Hand trail").AddComponent<TrailRenderer>();
                Configure(trail, player);
                trail.time = .18f; trail.minVertexDistance = .012f;
                trail.startWidth = .042f; trail.endWidth = 0; trail.numCapVertices = 3; trail.emitting = false;
                trails[i] = trail;
            }
            palmRing = Ring("Palm push", Amber, .013f);
            driveRing = Ring("Ultimate ready", player, .035f);
        }

        GameObject Child(string name)
        {
            var obj = new GameObject(name) { layer = effects.layer };
            obj.transform.SetParent(effects.transform, false);
            return obj;
        }

        LineRenderer Ring(string name, Color color, float width)
        {
            var line = Child(name).AddComponent<LineRenderer>();
            Configure(line, color);
            line.useWorldSpace = true; line.loop = true;
            line.widthMultiplier = width; line.positionCount = Circle.Length; line.enabled = false;
            return line;
        }

        void Configure(Renderer renderer, Color color)
        {
            renderer.sharedMaterial = material;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            SetTint(renderer, color);
        }

        void SetTint(Renderer renderer, Color color)
        {
            properties.SetColor(Tint, color);
            renderer.SetPropertyBlock(properties);
        }

        static Vector2[] UnitCircle(int count)
        {
            var points = new Vector2[count];
            for (int i = 0; i < count; i++)
            {
                float angle = i * (2 * Mathf.PI / count);
                points[i] = new Vector2(Mathf.Cos(angle), Mathf.Sin(angle));
            }
            return points;
        }

        void SetRing(LineRenderer ring, Vector3 centre, Vector3 across, Vector3 up, float radius)
        {
            for (int i = 0; i < Circle.Length; i++)
                ringPoints[i] = centre + radius * (across * Circle[i].x + up * Circle[i].y);
            ring.SetPositions(ringPoints);
        }

        public void Clear()
        {
            RestorePose();
            Array.Clear(impulses, 0, impulses.Length);
            knockoutStart = double.NegativeInfinity;
            pendingFreeze = 0; wasUltimateReady = false;
            recoilEnd = freezeEnd = driveStart = double.NegativeInfinity;
            if (effects == null) return;
            foreach (var trail in trails) { trail.emitting = false; trail.Clear(); }
            foreach (var hand in hands) hand.enabled = false;
            palmRing.enabled = driveRing.enabled = false;
        }

        void OnDisable() { Clear(); }
        void OnDestroy() { ReleaseEffects(); }

        void ReleaseEffects()
        {
            if (material != null) { if (Application.isPlaying) Destroy(material); else DestroyImmediate(material); }
            if (effects != null)
            {
                effects.SetActive(false);
                if (Application.isPlaying) Destroy(effects); else DestroyImmediate(effects);
            }
            effects = null; material = null;
        }
    }
}
