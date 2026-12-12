using System.Collections.Generic;
using UnityEngine;

namespace DollFight
{
    /// <summary>Measured joints in HumanoidReplay.BoneOrder, in metres relative to the pelvis.
    /// Positive X is the player's right, positive Z is towards the opponent.</summary>
    public sealed class LiveSensorPose
    {
        public readonly Vector3[] joints = new Vector3[19];
        public readonly bool[] visible = new bool[19];
        public float armLength = .56f, legLength = .86f, height = 1.70f;
        public float hipDrop;
        // Measured pelvis displacement towards the opponent in the calibrated station, in metres.
        public float stationForward = float.NaN;
        public readonly float[] standingAnkleY = { float.NaN, float.NaN };
        public float legObservationInterval = float.NaN;
        // Optional same-source timings. Zero denotes a reused exposure and positive
        // infinity starts a fresh history. NaN preserves the caller's body cadence.
        public readonly float[] legSampleInterval = { float.NaN, float.NaN };
        // Ground contact and clearance from a measured ankle trajectory, in metres.
        public readonly float[] legGroundClearance = { float.NaN, float.NaN };
        public readonly bool[] legGrounded = new bool[2];
        // An optical wrist can bridge several faster body packets. Its observation
        // time stays fixed until the optical tracker actually sees a new position.
        public readonly bool[] wristFromHand = new bool[2];
        public readonly float[] wristTime = { float.NaN, float.NaN };
        public readonly Vector3[] palmOffset = new Vector3[2], palmNormal = new Vector3[2];
        public readonly bool[] wristDepthEstimated = new bool[2];
        public readonly bool[] wristRecovering = new bool[2];
        public readonly float[] palmTime = { float.NegativeInfinity, float.NegativeInfinity };
        public Quaternion stationRotation = Quaternion.identity;
        public bool HasPalm(int side, float now) => visible[7 + 3 * side] && !wristDepthEstimated[side] &&
            Mathf.Abs(now - palmTime[side]) <= .15f;
        public Vector3 PalmCenter(int side) => joints[7 + 3 * side] + palmOffset[side];
    }

    public readonly struct LiveGestureStrike
    {
        public readonly LiveMove move;
        public readonly int side;
        public readonly bool knee, forceGlancing;

        public LiveGestureStrike(LiveMove move, int side, bool knee = false, bool forceGlancing = false)
        {
            this.move = move;
            this.side = side;
            this.knee = knee;
            this.forceGlancing = forceGlancing;
        }
    }

    public enum LiveHandShape { Untracked, Transition, Open, Fist }
    public enum LiveArmPhase { Ready, Chambering, Striking, Cooldown, Glancing }

    /// <summary>One instance per sensor, evaluated once per new pose. All timestamps use
    /// the caller's unscaled clock. Rendering the same pose again creates no new gesture.</summary>
    public sealed class LiveGestureInput
    {
        const float HandGrace = 1.5f;
        const float MaxSampleGap = .42f;
        const float PalmSync = .14f;
        const float Never = float.NegativeInfinity;

        sealed class Hand
        {
            LiveHandShape shape;
            float observedAt = Never;

            public LiveHandShape At(float now) => now - observedAt <= HandGrace ? shape : LiveHandShape.Untracked;

            public void Observe(float grip, float now)
            {
                if (!float.IsFinite(grip) || grip < 0 || grip > 1 || now < observedAt) return;
                var previous = At(now);
                if (grip >= .58f) shape = LiveHandShape.Fist;
                else if (grip <= .35f) shape = LiveHandShape.Open;
                else if (previous == LiveHandShape.Fist && grip >= .45f) shape = previous;
                else if (previous == LiveHandShape.Open && grip <= .48f) shape = previous;
                else shape = LiveHandShape.Transition;
                observedAt = now;
            }

            public void Reset() { observedAt = Never; shape = LiveHandShape.Untracked; }
        }

        sealed class Arm
        {
            public bool tracked, armed, guard, parryGesture, winding, charged;
            public float parriedAt = Never, pushingAt = Never, palmPulseAt = Never;
            public Vector3 reach, velocity;
            Vector3 strikeVelocity;
            bool retracted, fastConsumed, parryFast, pushing, palmFast, chargeBlocked, glancing;
            bool opticalWrist, verifiedOpticalWrist, wasDepthEstimated;
            int recoveryHoldFrames;
            bool punchCommitted;
            Vector3 pathOrigin, pathTangent, committedReach, committedDirection;
            float pathLength, lastMotionAt, committedAt, activeUntil, retractDistance, chargeBegan, chargeReleased;
            float wristAt, palmStartZ, extendedRestAt;
            public bool CanPush => armed || committedAt == Never;
            public float PushTravel => reach.z - palmStartZ;

            public void Reset()
            {
                committedAt = activeUntil = Never;
                committedDirection = Vector3.zero;
                LoseTracking();
            }

            void LoseTracking()
            {
                punchCommitted = false;
                tracked = armed = retracted = guard = parryGesture = parryFast = false;
                fastConsumed = pushing = palmFast = chargeBlocked = false;
                parriedAt = pushingAt = palmPulseAt = Never;
                reach = velocity = strikeVelocity = Vector3.zero;
                wasDepthEstimated = false;
                recoveryHoldFrames = 0;
                wristAt = extendedRestAt = Never;
                ClearCharge();
            }

            void ClearCharge()
            {
                winding = charged = false;
                chargeBegan = chargeReleased = Never;
            }

            public void Interrupt()
            {
                punchCommitted = false;
                chargeBlocked = winding;
                ClearCharge();
                palmPulseAt = pushingAt = Never;
                ResetPath(reach);
            }

            void ResetPath(Vector3 origin)
            {
                pathOrigin = origin;
                pathTangent = Vector3.zero;
                pathLength = 0;
                lastMotionAt = Never;
            }

            void Path(Vector3 previous, Vector3 delta, float scale, float now)
            {
                if (delta.sqrMagnitude < .0005f * .0005f * scale * scale) return;
                var tangent = delta.normalized;
                // A curved sweep keeps its travel. Reversing direction starts a new
                // sweep so neither sensor noise nor back-and-forth travel adds up.
                if (now - lastMotionAt > .14f || Vector3.Dot(pathTangent, tangent) < -.25f)
                    ResetPath(previous);
                pathLength += delta.magnitude;
                pathTangent = tangent;
                lastMotionAt = now;
            }

            public LiveArmPhase Phase(float now)
            {
                if (!tracked) return LiveArmPhase.Cooldown;
                if (armed) return winding ? LiveArmPhase.Chambering : LiveArmPhase.Ready;
                if (now >= activeUntil) return LiveArmPhase.Cooldown;
                return glancing ? LiveArmPhase.Glancing : LiveArmPhase.Striking;
            }

            public void Commit(float now, LiveMove move, float armLength, bool palm = false)
            {
                punchCommitted = !palm && (move == LiveMove.Jab || move == LiveMove.Hook ||
                    move == LiveMove.Uppercut || move == LiveMove.Heavy);
                armed = retracted = guard = false;
                fastConsumed = true;
                committedAt = now;
                activeUntil = now + LiveCombatMoves.Get(move).window;
                glancing = move == LiveMove.Glancing;
                committedReach = reach;
                // The earlier palm may already be stationary when its partner arrives.
                Vector3 dirSource = strikeVelocity.sqrMagnitude > 1e-4f ? strikeVelocity : velocity;
                committedDirection = palm ? Vector3.forward : dirSource.normalized;
                float excursion = palm ? Mathf.Abs(reach.z - palmStartZ) : (reach - pathOrigin).magnitude;
                retractDistance = glancing || palm
                    ? Mathf.Clamp(excursion * .60f, .06f * armLength, .22f * armLength)
                    : .22f * armLength;
                ClearCharge();
                ResetPath(reach);
            }

            // Visual follow-through shares the gesture's sampled sweep and its release.
            // No render frame, held optical observation or stationary hand can start a stroke.
            public float PunchDrive(float now, float length, LiveHandShape shape)
            {
                if (!tracked || now - wristAt > .15f || guard || shape == LiveHandShape.Open ||
                    shape == LiveHandShape.Transition) return 0f;
                if (punchCommitted && !armed && now - committedAt < .30f)
                {
                    float recoil = Mathf.Max(0f, Vector3.Dot(committedReach - reach, committedDirection));
                    float release = 1f - Mathf.InverseLerp(.14f, .30f, now - committedAt);
                    return release * (1f - Mathf.InverseLerp(0f, .40f * length, recoil));
                }
                Vector3 travel = reach - pathOrigin;
                if (!armed || now - lastMotionAt > .10f || velocity.z < 1.1f * length ||
                    velocity.z < .65f * velocity.magnitude || travel.z < .65f * travel.magnitude) return 0f;
                return Mathf.InverseLerp(.12f * length, .58f * length, travel.z);
            }

            public void EndStrike(float now) { activeUntil = Mathf.Min(activeUntil, now); }

            void UpdateCharge(bool permitted, bool posture, float scale, float now)
            {
                if (!posture) chargeBlocked = false;
                if (!permitted || chargeBlocked) { ClearCharge(); return; }
                if (posture)
                {
                    if (!winding) chargeBegan = now;
                    winding = true;
                    charged |= now - chargeBegan >= .22f;
                    chargeReleased = Never;
                    return;
                }
                // The wrist normally leaves the chamber before crossing the stroke
                // threshold. Keep a completed charge briefly through its forward release.
                if (!charged || velocity.z < -.25f * scale) { ClearCharge(); return; }
                if (chargeReleased == Never) chargeReleased = now;
                if (now - chargeReleased > .30f) ClearCharge();
            }

            public void Sample(LiveSensorPose pose, int side, LiveHandShape shape, bool spaced, float dt,
                float armLength, float now, bool weakened, List<LiveGestureStrike> strikes)
            {
                int shoulder = side == 0 ? 5 : 8, wrist = shoulder + 2;
                if (!pose.visible[shoulder] || !pose.visible[wrist]) { LoseTracking(); return; }
                float scale = armLength / .56f;
                bool optical = pose.wristFromHand[side];
                float stamp = optical && float.IsFinite(pose.wristTime[side]) ? pose.wristTime[side] : now;
                bool sameSource = tracked && optical == opticalWrist && dt <= MaxSampleGap;
                float observationDelta = stamp - wristAt;
                bool measuredHandoff = tracked && optical != opticalWrist && dt <= .15f &&
                    (optical ? !pose.wristDepthEstimated[side] : verifiedOpticalWrist);
                if (!optical && tracked && dt <= MaxSampleGap)
                {
                    if (pose.wristRecovering[side])
                        recoveryHoldFrames = Mathf.Max(recoveryHoldFrames, 2);
                    else if (wasDepthEstimated && !pose.wristDepthEstimated[side])
                        recoveryHoldFrames = 2;
                }
                wasDepthEstimated = !optical && pose.wristDepthEstimated[side];
                bool recoveryRebase = tracked && !optical && dt <= MaxSampleGap &&
                    (pose.wristRecovering[side] || recoveryHoldFrames > 0);
                if (measuredHandoff || recoveryRebase)
                {
                    // Neither a sensor-to-optical handoff nor the first 2 frames (~66 ms) after
                    // recovering from status < 2 / gate rejection may manufacture a strike burst.
                    if (recoveryRebase && !pose.wristRecovering[side] && observationDelta > 0 && recoveryHoldFrames > 0)
                        recoveryHoldFrames--;
                    var nextReach = pose.joints[wrist] - pose.joints[shoulder];
                    var shift = nextReach - reach;
                    pathOrigin += shift;
                    committedReach += shift;
                    palmStartZ += shift.z;
                    reach = nextReach;
                    velocity = Vector3.zero;
                    if (recoveryRebase) strikeVelocity = Vector3.zero;
                    parryGesture = false;
                    opticalWrist = optical;
                    verifiedOpticalWrist = optical && !pose.wristDepthEstimated[side];
                    wristAt = stamp;
                    return;
                }
                if (sameSource && observationDelta == 0)
                {
                    parryGesture = false;
                    guard &= spaced && (shape == LiveHandShape.Open || shape == LiveHandShape.Untracked);
                    if (shape != LiveHandShape.Open) parriedAt = palmPulseAt = pushingAt = Never;
                    if (shape == LiveHandShape.Open || shape == LiveHandShape.Transition) ClearCharge();
                    return;
                }
                Vector3 previous = reach;
                reach = pose.joints[wrist] - pose.joints[shoulder];
                bool continuous = sameSource && observationDelta > 0 && observationDelta <= MaxSampleGap;
                if (!continuous)
                {
                    LoseTracking();
                    reach = pose.joints[wrist] - pose.joints[shoulder];
                    previous = reach;
                    ResetPath(reach);
                }
                tracked = true;
                opticalWrist = optical;
                verifiedOpticalWrist = optical && !pose.wristDepthEstimated[side];
                wristAt = stamp;
                Vector3 delta = reach - previous;
                velocity = continuous ? delta / observationDelta : Vector3.zero;
                if (continuous)
                {
                    Vector3 priorStrikeVel = Vector3.Dot(velocity, strikeVelocity) > 0f ? strikeVelocity : Vector3.zero;
                    float maxAccelStep = 39.5f * observationDelta;
                    Vector3 clampedVel = priorStrikeVel + Vector3.ClampMagnitude(velocity - priorStrikeVel, maxAccelStep);
                    float velAlpha = 1f - Mathf.Exp(-observationDelta / .012f);
                    strikeVelocity = Vector3.Lerp(priorStrikeVel, clampedVel, velAlpha);
                }
                else strikeVelocity = Vector3.zero;
                bool ready = reach.z < .56f * armLength;
                if (!armed && ready && (committedAt == Never ||
                    Vector3.Dot(committedReach - reach, committedDirection) >= retractDistance)) retracted = true;
                if (!armed && retracted && (ready || previous.z < .56f * armLength) &&
                    now >= activeUntil && now - committedAt >= .16f)
                {
                    armed = true;
                    ResetPath(previous);
                }
                bool open = shape == LiveHandShape.Open, inferred = shape == LiveHandShape.Untracked;
                bool wasGuard = guard;
                bool inFront = reach.z >= .035f * scale && reach.z <= .92f * armLength;
                float ceiling = pose.visible[4] ? pose.joints[4].y + .14f * scale : pose.joints[shoulder].y + .43f * scale;
                float center = pose.visible[2] ? pose.joints[2].x : 0;
                guard = now >= activeUntil && spaced && inFront && reach.y >= -.26f * scale && pose.joints[wrist].y <= ceiling &&
                    Mathf.Abs(pose.joints[wrist].x - center) <= .83f * armLength &&
                    (open || (inferred && velocity.sqrMagnitude < .35f * .35f));

                float outward = (side == 0 ? -1 : 1) * velocity.x;
                float swat = Mathf.Max(outward, velocity.z);
                parryGesture = open && wasGuard && swat > .85f && !parryFast;
                if (swat > .85f) parryFast = true;
                if (!open || swat < .42f) parryFast = false;
                if (!open) parriedAt = Never;

                if (open && !pushing && velocity.z > .30f)
                {
                    pushingAt = stamp;
                    palmStartZ = previous.z;
                    pushing = true;
                }
                if (open && !palmFast && velocity.z > 1.20f) { palmPulseAt = stamp; palmFast = true; }
                if (!open || velocity.z < .15f) pushing = false;
                if (!open || velocity.z < .50f) palmFast = false;
                if (!open || velocity.z < -.25f) { palmPulseAt = pushingAt = Never; }

                bool canCharge = shape == LiveHandShape.Fist || inferred;
                bool canPunch = shape != LiveHandShape.Open;
                bool chamberPose = Mathf.Abs(reach.x) > .35f * armLength ||
                    reach.z < .08f * scale || reach.y < -.22f * scale;
                UpdateCharge(armed && canCharge && !weakened && !(inferred && guard), chamberPose, scale, now);
                float speed = velocity.magnitude;
                if (ready || speed > .40f || winding) extendedRestAt = Never;
                else if (extendedRestAt == Never) extendedRestAt = now;
                bool parked = extendedRestAt != Never && now - extendedRestAt >= .10f;
                bool reversing = velocity.z < -.40f && pathTangent.z > .25f;
                bool waitingForPalm = open && now - palmPulseAt < PalmSync;
                if (armed && !ready && previous.z >= .56f * armLength && !winding && !waitingForPalm && (parked || reversing))
                {
                    // A slow extension can end without committing a move. Flicks
                    // made from that parked hand still need a glancing contact.
                    armed = retracted = fastConsumed = false;
                    committedAt = activeUntil = Never;
                    ResetPath(reach);
                }
                if (!canPunch) { ResetPath(reach); fastConsumed = false; return; }
                if (!continuous) return;
                Path(previous, delta, scale, now);
                float strikeSpeed = strikeVelocity.magnitude;
                float horizontal = Mathf.Abs(strikeVelocity.x), vertical = Mathf.Abs(strikeVelocity.y);
                float strikeOutward = (side == 0 ? -1 : 1) * strikeVelocity.x;
                float oldDirection = Vector3.Dot(strikeVelocity, committedDirection);
                if (strikeSpeed < .70f || oldDirection < -.45f) fastConsumed = false;
                if (weakened || !armed)
                {
                    // A distinct fast sweep can graze even while the previous full
                    // attack is recovering. A stationary overlap or its follow-through
                    // cannot repeatedly register new contacts.
                    bool outwardSweep = strikeVelocity.z > 0 || horizontal > Mathf.Abs(strikeVelocity.z) || strikeVelocity.y > Mathf.Abs(strikeVelocity.z);
                    if (!fastConsumed && strikeSpeed >= 1.35f && outwardSweep)
                    {
                        strikes.Add(new LiveGestureStrike(LiveMove.Glancing, side));
                        Commit(now, LiveMove.Glancing, armLength);
                    }
                    return;
                }
                bool forward = (strikeVelocity.z >= 1.30f && strikeVelocity.z >= horizontal && strikeVelocity.z >= vertical) ||
                    (strikeSpeed >= 1.30f && strikeVelocity.z >= .55f * strikeSpeed &&
                     horizontal <= 1.50f && (strikeVelocity.z >= vertical || (strikeVelocity.y > 0 && strikeVelocity.z >= .60f * strikeSpeed)));
                bool across = horizontal > 1.50f && horizontal >= Mathf.Abs(strikeVelocity.z) && horizontal >= vertical &&
                    (strikeOutward < 0 || reach.z > .15f * scale);
                bool up = strikeVelocity.y > 1.45f && strikeVelocity.y >= horizontal && strikeVelocity.y >= Mathf.Abs(strikeVelocity.z) &&
                    pathOrigin.y < -.15f * scale;
                bool heavy = charged && strikeSpeed >= 1.70f && strikeVelocity.z > .5f * strikeSpeed;
                if (!(forward || across || up || heavy)) return;
                float required = (heavy ? .26f : across ? .32f : up ? .28f : .24f) * scale;
                // The endpoint also has to move. This rules out repeatedly tracing a
                // tight loop in the air, while admitting a curved hook.
                if (pathLength < required || (reach - pathOrigin).magnitude < required * .65f) return;
                var move = heavy ? LiveMove.Heavy : across ? LiveMove.Hook : up ? LiveMove.Uppercut : LiveMove.Jab;
                strikes.Add(new LiveGestureStrike(move, side));
                Commit(now, move, armLength);
            }
        }

        sealed class Leg
        {
            bool tracked, kneeTracked, spent, awaitingExtension, ankleMissing, measuredAirborne, winding;
            Vector3 ankle, knee;
            float lastLift, lastAt, fastReleaseAt = Never;
            float lastStationForward, stationSpeed, highChamberAt, extendedShin, foldedShin, settledSince;
            int foldSamples;
            public bool Winding => winding && !ankleMissing;

            public void Reset()
            {
                tracked = kneeTracked = spent = winding = awaitingExtension = ankleMissing = measuredAirborne = false;
                lastStationForward = stationSpeed = float.NaN;
                settledSince = extendedShin = highChamberAt = fastReleaseAt = Never;
                foldSamples = 0;
            }
            public void Interrupt()
            {
                spent |= winding;
                winding = awaitingExtension = false;
                settledSince = extendedShin = highChamberAt = fastReleaseAt = Never;
                foldSamples = 0;
            }

            // Measure a second extension from a completed one. Both joints must show the
            // shin folding over multiple exposures and then opening again in front of the hip.
            bool RepeatedThrust(float shinForward, float length, bool releasing)
            {
                if (extendedShin == Never) return false;
                bool repeat = foldSamples >= 2 && releasing && shinForward >= .70f * extendedShin &&
                    shinForward - foldedShin >= .23f * length;
                if (repeat || shinForward >= extendedShin)
                {
                    extendedShin = foldedShin = shinForward;
                    foldSamples = 0;
                }
                else if (extendedShin >= .26f * length && extendedShin - shinForward >= .20f * length)
                {
                    foldedShin = Mathf.Min(foldedShin, shinForward);
                    foldSamples = Mathf.Min(2, foldSamples + 1);
                }
                else if (foldSamples == 1)
                {
                    foldSamples = 0;
                    foldedShin = extendedShin;
                }
                return repeat;
            }

            public bool Sample(LiveSensorPose pose, int side, float dt, float now, List<LiveGestureStrike> strikes)
            {
                int k = side == 0 ? 12 : 16, a = k + 1;
                if (!pose.visible[a])
                {
                    // Keep the last measured chamber through a brief occlusion.
                    // A missing joint never moves the leg's velocity baseline.
                    ankleMissing = true;
                    settledSince = Never;
                    fastReleaseAt = Never;
                    return false;
                }
                if (dt == 0) return false;
                float length = pose.legLength > .1f ? pose.legLength : .86f;
                float restY = float.IsFinite(pose.standingAnkleY[side]) ? pose.standingAnkleY[side] : -length;
                bool haveFloor = float.IsFinite(pose.legGroundClearance[side]);
                float stanceLift = pose.joints[a].y - pose.hipDrop - restY;
                float lift = haveFloor ? pose.legGroundClearance[side] : stanceLift;
                bool grounded = haveFloor && pose.legGrounded[side];
                bool landed = grounded || lift < (haveFloor ? .055f : .10f) * length;
                bool continuous = tracked && dt > 0 && dt <= MaxSampleGap;
                Vector3 step = pose.joints[a] - ankle;
                bool paired = kneeTracked && pose.visible[k];
                Vector3 kneeStep = pose.joints[k] - knee;
                Vector3 shin = pose.joints[a] - pose.joints[k];
                Vector3 shinStep = shin - (ankle - knee);
                float footSpeed = continuous ? step.z / dt : 0f;
                float scale = length / .86f;
                bool supported = pose.legGrounded[1 - side];
                bool hipSeen = pose.visible[k - 1];
                float thighY = pose.joints[k].y - pose.joints[k - 1].y;
                bool thighRaised = hipSeen && thighY >= -.35f * length;
                // A low floor estimate can leave a standing shoe several centimetres
                // above contact. A measured, quiet, nearly vertical leg can finish a
                // previously observed strike while the other leg takes its turn.
                Vector3 hipToAnkle = pose.joints[a] - pose.joints[k - 1];
                bool settled = spent && extendedShin != Never && continuous && !ankleMissing &&
                    haveFloor && hipSeen && paired && lift < .13f * length && stanceLift < .13f * length &&
                    hipToAnkle.y < -.82f * length && Mathf.Abs(hipToAnkle.z) < .20f * length &&
                    thighY < -.40f * length && step.magnitude < .80f * scale * dt;
                if (!settled) settledSince = Never;
                else if (settledSince == Never) settledSince = now;
                else landed |= now - settledSince >= .16f;
                // When both feet appear airborne, the knee must also be raised
                // relative to its hip. Moving towards the lens can lift both estimates.
                bool kneeChamber = paired && kneeStep.y >= .075f * length && kneeStep.z >= .075f * length &&
                    (supported || thighRaised);
                // A foreground takeover can move the ankle half a metre in one frame.
                // Even a large apparent lift needs independent thigh motion or support.
                bool believableSpeed = !haveFloor || footSpeed <= 12f * scale;
                bool high = lift > .25f * length && (!haveFloor || stanceLift > .25f * length || kneeChamber);
                // Fast walking can put the foot high enough without lifting the
                // thigh into a chamber. Keep speed briefly through the same swing:
                // at low camera rates it can peak before the ankle clears the knee.
                bool lowSwing = continuous && paired && thighRaised && haveFloor && !grounded &&
                    supported && lift >= .135f * length && lastLift >= .10f * length &&
                    lift >= lastLift - .035f * length && believableSpeed;
                // In a low snap the shin can open at peak speed before there is much floor
                // clearance. Keep that observation while the same supported foot advances.
                bool opening = continuous && haveFloor && !grounded && supported && paired && thighRaised &&
                    believableSpeed && shin.z > 0f && shinStep.z >= .05f * length &&
                    step.z >= .62f * new Vector2(step.x, step.z).magnitude;
                if ((!lowSwing && !opening) || step.z < 0f) fastReleaseAt = Never;
                bool advancing = lowSwing && step.z >= .62f * new Vector2(step.x, step.z).magnitude;
                if ((advancing || opening) && footSpeed >= 1.75f * scale) fastReleaseAt = now;
                bool forwardRelease = advancing && now - fastReleaseAt <= .14f &&
                    pose.joints[a].z - pose.joints[k - 1].z >= .30f * length &&
                    shin.z >= .07f * length && shinStep.z >= Mathf.Max(.028f, .84f * dt) * length;
                bool sameSwing = continuous;
                float rootSpeed = continuous ? (pose.stationForward - lastStationForward) / dt : float.NaN;
                // Measure the approach across several exposures. The pelvis slows at the top
                // of a step over an obstacle, while the leading foot is still crossing it.
                stationSpeed = float.IsFinite(stationSpeed) && float.IsFinite(rootSpeed)
                    ? Mathf.Lerp(stationSpeed, rootSpeed, 1f - Mathf.Exp(-dt / .12f)) : rootSpeed;
                bool movingThroughGap = ankleMissing && !supported && rootSpeed > length && stationSpeed > 2f * length;
                if (ankleMissing)
                {
                    // For one missed exposure, both the knee and ankle may already
                    // have lifted and advanced by the time the camera sees them again.
                    bool briefLift = dt <= .10f && step.y >= .15f * length && step.z >= .18f * length &&
                        shin.z >= .085f * length;
                    bool resumedChamber = haveFloor && high && kneeChamber &&
                        (lastLift >= .10f * length || briefLift);
                    bool briefGap = continuous && dt <= .25f && now - lastAt <= .29f;
                    continuous = briefGap && !movingThroughGap && (forwardRelease || resumedChamber);
                    // A measured airborne leg can keep its strike/release state even if the
                    // motion inside the gap is unknown. Rebase velocity on this exposure;
                    // only a subsequent measured movement can then release the foot.
                    bool highChamber = kneeChamber && thighY >= 0f && haveFloor && high;
                    sameSwing = continuous || (briefGap && haveFloor && !landed && paired &&
                        (measuredAirborne || (highChamber && !movingThroughGap)));
                    if (!continuous) fastReleaseAt = Never;
                }
                if (!sameSwing) { spent = (spent && !landed) || lift > .25f * length; awaitingExtension = false; }
                if (landed) spent = awaitingExtension = false;
                if (!sameSwing || landed)
                {
                    extendedShin = highChamberAt = Never;
                    foldSamples = 0;
                }
                winding = !spent && !grounded && lift >= .10f * length;
                bool extend = false;
                bool repeat = spent && !awaitingExtension && continuous && paired && haveFloor &&
                    RepeatedThrust(shin.z, length, !movingThroughGap && high && thighRaised && believableSpeed &&
                        dt <= .14f && footSpeed > 1.4f * scale && shinStep.z > .04f * length &&
                        pose.joints[a].z - pose.joints[k - 1].z > .35f * length);
                if (repeat) strikes.Add(new LiveGestureStrike(LiveMove.Kick, side));
                if (continuous && !grounded && (!spent || awaitingExtension) && (high || forwardRelease))
                {
                    float kneeSpeed = paired ? kneeStep.z / dt : 0;
                    bool leadKnee = kneeSpeed > 1.40f && pose.joints[k].z > pose.joints[a].z + .08f;
                    // Project the change of the shin along the actual kick. On an oblique
                    // extension the ankle can travel outward while the knee is still ahead in Z.
                    Vector3 offset = pose.joints[a] - (pose.visible[k-1] ? pose.joints[k-1] : Vector3.zero);
                    offset.y = 0f;
                    bool unfolding = forwardRelease || (paired && footSpeed > 1.40f && offset.magnitude > .18f * length &&
                        Vector3.Dot(shinStep, offset.normalized) > length * Mathf.Max(.018f, .65f * dt));
                    bool highUnfolding = now - highChamberAt <= .16f && paired && thighRaised && unfolding &&
                        shin.z >= .10f * length && shinStep.z > .04f * length;
                    bool acceptHigh = high && believableSpeed && (!haveFloor || kneeChamber || highUnfolding ||
                        (supported && paired && shin.z >= .07f * length));
                    if (!spent && (forwardRelease || (acceptHigh && (footSpeed > 1.40f || leadKnee))))
                    {
                        awaitingExtension = leadKnee && !unfolding;
                        strikes.Add(new LiveGestureStrike(LiveMove.Kick, side, awaitingExtension));
                        extendedShin = foldedShin = haveFloor && paired ? shin.z : Never;
                        foldSamples = 0;
                        winding = false;
                        spent = true;
                    }
                    else if (awaitingExtension && unfolding)
                    {
                        awaitingExtension = false;
                        extend = true;
                        extendedShin = foldedShin = haveFloor && paired ? shin.z : Never;
                        foldSamples = 0;
                    }
                }
                // A high knee and a forward shin often peak on different exposures.
                // Store this after scoring: an unsupported foot still needs a later
                // measured opening. With continuous tracking, a thigh already
                // ahead of a slow pelvis can rise without travelling farther in Z.
                bool risingInPlace = !ankleMissing && continuous && Mathf.Abs(stationSpeed) < length &&
                    pose.joints[k].z - pose.joints[k - 1].z >= .25f * length && kneeStep.y >= .075f * length;
                if (sameSwing && !landed && !movingThroughGap && haveFloor && high && paired && hipSeen &&
                    thighY >= 0f && (kneeChamber || risingInPlace))
                    highChamberAt = now;
                tracked = true;
                ankleMissing = false;
                kneeTracked = pose.visible[k];
                measuredAirborne = haveFloor && !landed;
                ankle = pose.joints[a];
                knee = pose.joints[k];
                lastLift = lift;
                lastStationForward = pose.stationForward;
                lastAt = now;
                return extend;
            }
        }

        readonly Hand[] hands = { new Hand(), new Hand() };
        readonly Arm[] arms = { new Arm(), new Arm() };
        readonly Leg[] legs = { new Leg(), new Leg() };
        readonly List<LiveGestureStrike> strikes = new List<LiveGestureStrike>(4);
        float sampledAt, nextParry, superHeldAt, comboHeldAt, teleportHeldAt, waveHeldAt;
        bool superConsumed, comboConsumed, teleportConsumed;
        float smallestPalmGap, lastCuppedAt, spreadAt;
        bool spread;
        public float OrbRadius { get; private set; }
        public float ReleasedOrbRadius { get; private set; }

        public IReadOnlyList<LiveGestureStrike> Strikes => strikes;
        public bool Guard(int side) => arms[side].guard;
        public LiveArmPhase Phase(int side, float now) => arms[side].Phase(now);
        // Left and right are opposite torso rotations. A symmetric two-handed
        // extension supplies no one-sided drive.
        public float PunchDrive(float now, float armLength)
        {
            if (PalmStartup || OrbRadius > 0 || SkillGesture != DuelSkill.None ||
                TeleportGesture || ContinuousWave || armLength < .1f) return 0f;
            return arms[0].PunchDrive(now, armLength, Shape(0, now)) -
                arms[1].PunchDrive(now, armLength, Shape(1, now));
        }
        public bool Parry(int side, float now, float window = .25f) => now >= arms[side].parriedAt && now - arms[side].parriedAt < window;
        public bool Chambering(int side) => arms[side].charged;
        public bool WindingUp => arms[0].winding || arms[1].winding;
        // Bits 0/1 are the left/right hand, bits 2/3 the left/right leg.
        public int WindupMask => (arms[0].winding ? 1 : 0) | (arms[1].winding ? 2 : 0) |
            (PalmStartup ? 3 : 0) | (legs[0].Winding ? 4 : 0) | (legs[1].Winding ? 8 : 0);
        public bool PalmStartup { get; private set; }
        public bool KickStartup => legs[0].Winding || legs[1].Winding;
        // Bits 0/1 update a previously released knee. They never start a second strike.
        public int FootExtensionMask { get; private set; }
        public bool Crouching { get; private set; }
        public bool Dodging { get; private set; }
        public bool ForwardLean { get; private set; }
        public DuelSkill SkillGesture { get; private set; }
        public bool TeleportGesture { get; private set; }
        public bool ContinuousWave { get; private set; }

        public LiveGestureInput() { Reset(); }

        public void Reset()
        {
            FootExtensionMask = 0;
            for (int side = 0; side < 2; side++)
            {
                hands[side].Reset();
                arms[side].Reset();
                legs[side].Reset();
            }
            strikes.Clear();
            sampledAt = nextParry = superHeldAt = comboHeldAt = teleportHeldAt = waveHeldAt = Never;
            superConsumed = comboConsumed = teleportConsumed = PalmStartup = Crouching = Dodging = ForwardLean = false;
            TeleportGesture = ContinuousWave = false;
            SkillGesture = DuelSkill.None;
            CancelOrb();
        }

        public void ObserveHand(int side, float grip, float now) { hands[side].Observe(grip, now); }
        public LiveHandShape Shape(int side, float now) => hands[side].At(now);
        public void EndStrike(int side, float now) { arms[side].EndStrike(now); }

        public void InterruptWindup()
        {
            FootExtensionMask = 0;
            for (int side = 0; side < 2; side++) { arms[side].Interrupt(); legs[side].Interrupt(); }
            PalmStartup = false;
            waveHeldAt = Never;
            ContinuousWave = false;
            CancelOrb();
        }

        public void CancelOrb()
        {
            OrbRadius = ReleasedOrbRadius = 0;
            spread = false;
            lastCuppedAt = Never;
            smallestPalmGap = float.PositiveInfinity;
        }

        void SampleOrb(LiveSensorPose pose, float now, float length, bool permitted)
        {
            if (!permitted || !pose.HasPalm(0, now) || !pose.HasPalm(1, now))
            { CancelOrb(); return; }
            Vector3 left = pose.PalmCenter(0), right = pose.PalmCenter(1), across = right - left;
            float gap = across.magnitude;
            Vector3 axis = across.normalized;
            bool cupped = AtChest(arms[0], length) && AtChest(arms[1], length) &&
                Mathf.Abs((left.x + right.x - pose.joints[5].x - pose.joints[8].x) * .5f) < .55f * length &&
                gap > .09f * length && gap < 1.55f * length &&
                Vector3.Dot(pose.palmNormal[0], pose.palmNormal[1]) < -.52f &&
                Vector3.Dot(pose.palmNormal[0], axis) > .55f && Vector3.Dot(pose.palmNormal[1], axis) < -.55f;
            if (cupped)
            {
                lastCuppedAt = now;
                smallestPalmGap = Mathf.Min(smallestPalmGap, gap);
                bool wide = gap - smallestPalmGap >= .13f * length;
                if (wide && !spread) spreadAt = now;
                spread = wide;
                OrbRadius = Mathf.Clamp(.42f * gap, .025f, .22f);
            }
            // Allow the palms to rotate towards the opponent during the release.
            else if (!spread || now - lastCuppedAt > .18f) CancelOrb();
        }

        public void Sample(LiveSensorPose pose, float now, bool weakened = false)
        {
            FootExtensionMask = 0;
            strikes.Clear();
            SkillGesture = DuelSkill.None;
            TeleportGesture = ContinuousWave = false;
            ReleasedOrbRadius = 0;
            if (!float.IsFinite(now) || now <= sampledAt) return;
            float dt = now - sampledAt;
            sampledAt = now;
            float height = pose.height > .1f ? pose.height : 1.70f;
            float armLength = pose.armLength > .1f ? pose.armLength : .56f;
            int top = pose.visible[4] ? 4 : 2;
            Vector3 torso = pose.joints[top] - pose.joints[0];
            Crouching = pose.visible[0] && pose.hipDrop > .16f * height;
            Dodging = Crouching || (pose.visible[0] && pose.visible[top] && Mathf.Abs(torso.x) > .18f * height);
            ForwardLean = pose.visible[0] && pose.visible[top] && torso.z > .035f * height;

            bool bothOpen = hands[0].At(now) == LiveHandShape.Open && hands[1].At(now) == LiveHandShape.Open;
            bool bothWrists = pose.visible[7] && pose.visible[10];
            float wristGap = bothWrists ? Vector3.Distance(pose.joints[7], pose.joints[10]) : float.PositiveInfinity;
            bool spaced = wristGap > .14f;
            for (int side = 0; side < 2; side++)
            {
                float legDt = pose.legSampleInterval[side];
                if (float.IsNaN(legDt)) legDt = pose.legObservationInterval;
                if (dt > MaxSampleGap || float.IsNaN(legDt)) legDt = dt;
                arms[side].Sample(pose, side, hands[side].At(now), spaced, dt, armLength, now, weakened, strikes);
                if (legs[side].Sample(pose, side, legDt, now, strikes)) FootExtensionMask |= 1 << side;
            }
            bool pushPossible = bothOpen && arms[0].tracked && arms[1].tracked;
            if (dt > MaxSampleGap)
            {
                CancelOrb();
                waveHeldAt = Never;
            }
            SampleOrb(pose, now, armLength, pushPossible && !weakened);
            bool holdingWave = arms[0].tracked && arms[1].tracked && !weakened && OrbRadius == 0 &&
                OneHandRaised(pose, armLength);
            if (!holdingWave) waveHeldAt = Never;
            else if (waveHeldAt == Never) waveHeldAt = now;
            ContinuousWave = holdingWave && now - waveHeldAt >= .30f;

            PalmStartup = pushPossible && now - Mathf.Min(arms[0].pushingAt, arms[1].pushingAt) < PalmSync;
            if (PalmStartup || OrbRadius > 0)
            {
                foreach (var arm in arms) { arm.guard = false; arm.parriedAt = Never; }
            }
            float firstPulse = Mathf.Min(arms[0].palmPulseAt, arms[1].palmPulseAt);
            bool launch = spread && firstPulse >= spreadAt && Mathf.Min(arms[0].PushTravel, arms[1].PushTravel) >= .10f * armLength;
            if (pushPossible && (OrbRadius == 0 || launch) && now - firstPulse < PalmSync)
            {
                bool glancing = !arms[0].CanPush || !arms[1].CanPush || weakened;
                if (launch)
                {
                    float radius = OrbRadius;
                    CancelOrb();
                    ReleasedOrbRadius = radius;
                }
                else strikes.Add(new LiveGestureStrike(LiveMove.PalmPush, 0, forceGlancing: glancing));
                foreach (var arm in arms)
                {
                    arm.Commit(now, glancing ? LiveMove.Glancing : LiveMove.PalmPush, armLength, palm: true);
                    arm.palmPulseAt = arm.pushingAt = arm.parriedAt = Never;
                }
                PalmStartup = false;
            }
            else if (!holdingWave && !PalmStartup && OrbRadius == 0 && now >= nextParry)
            {
                for (int side = 0; side < 2; side++)
                    if (arms[side].parryGesture)
                    {
                        arms[side].parriedAt = now;
                        nextParry = now + .55f;
                    }
            }
            if (holdingWave)
                foreach (var arm in arms) { arm.guard = false; arm.parriedAt = Never; }

            if (dt > MaxSampleGap)
            {
                superHeldAt = comboHeldAt = teleportHeldAt = Never;
                superConsumed = comboConsumed = teleportConsumed = false;
            }
            bool armsTracked = pose.visible[5] && pose.visible[6] && pose.visible[7] &&
                pose.visible[8] && pose.visible[9] && pose.visible[10];
            bool armsW = armsTracked && ArmsW(pose);
            bool handsOnHips = armsTracked && HandsOnHips(pose, armLength);
            TeleportGesture = Held(armsTracked && ArmsOverhead(pose), now, .40f, ref teleportHeldAt, ref teleportConsumed);
            if (Held(armsW, now, .50f, ref superHeldAt, ref superConsumed)) SkillGesture = DuelSkill.Super;
            if (Held(handsOnHips, now, .22f, ref comboHeldAt, ref comboConsumed)) SkillGesture = DuelSkill.Combo;
        }

        static bool OneHandRaised(LiveSensorPose pose, float length)
        {
            if (!pose.visible[4]) return false;
            float overhead = pose.joints[4].y + .12f * length;
            float lowered = .50f * length;
            float left = pose.joints[7].y, right = pose.joints[10].y;
            return (left >= overhead && right <= pose.joints[8].y - lowered) ||
                (right >= overhead && left <= pose.joints[5].y - lowered);
        }

        static bool ArmsOverhead(LiveSensorPose pose)
        {
            if (!pose.visible[4]) return false;
            Vector3 across = Vector3.ProjectOnPlane(pose.joints[8] - pose.joints[5], Vector3.up);
            float width = across.magnitude;
            if (width < .12f) return false;
            float head = pose.joints[4].y;
            return pose.joints[7].y > head + .10f * width && pose.joints[10].y > head + .10f * width &&
                pose.joints[6].y > pose.joints[5].y + .30f * width &&
                pose.joints[9].y > pose.joints[8].y + .30f * width &&
                Vector3.Dot(pose.joints[10] - pose.joints[7], across / width) > .62f * width;
        }

        static bool Held(bool matching, float now, float duration, ref float since, ref bool consumed)
        {
            if (!matching)
            {
                since = Never;
                consumed = false;
                return false;
            }
            if (since == Never) since = now;
            if (consumed || now - since < duration) return false;
            consumed = true;
            return true;
        }

        static bool ArmsW(LiveSensorPose pose)
        {
            Vector3 shoulderLine = Vector3.ProjectOnPlane(pose.joints[8] - pose.joints[5], Vector3.up);
            float width = shoulderLine.magnitude;
            if (width < .12f) return false;
            Vector3 across = shoulderLine / width;
            return RaisedForearm(5, -1) && RaisedForearm(8, 1);

            bool RaisedForearm(int shoulder, int side)
            {
                Vector3 upper = pose.joints[shoulder + 1] - pose.joints[shoulder];
                Vector3 hand = pose.joints[shoulder + 2] - pose.joints[shoulder];
                Vector3 forearm = hand - upper;
                Vector3 horizontal = Vector3.ProjectOnPlane(forearm, Vector3.up);
                return side * Vector3.Dot(upper, across) > .28f * width &&
                    side * Vector3.Dot(hand, across) > .12f * width &&
                    upper.y >= -.60f * width && upper.y <= .28f * width &&
                    hand.y > .15f * width && forearm.y > .35f * width &&
                    horizontal.sqrMagnitude <= forearm.y * forearm.y &&
                    Mathf.Abs(hand.z) < .90f * width;
            }
        }

        static bool HandsOnHips(LiveSensorPose pose, float armLength)
        {
            Vector3 left = pose.joints[5], right = pose.joints[8];
            Vector3 across = Vector3.ProjectOnPlane(right - left, Vector3.up);
            float width = across.magnitude;
            if (width < .12f) return false;
            across /= width;
            Vector3 center = (left + right) * .5f;
            return AtWaist(5, -1) && AtWaist(8, 1);

            bool AtWaist(int shoulder, int side)
            {
                Vector3 wrist = pose.joints[shoulder + 2], elbow = pose.joints[shoulder + 1];
                float drop = pose.joints[shoulder].y - wrist.y;
                float handSide = side * Vector3.Dot(wrist - center, across);
                float elbowSpread = side * Vector3.Dot(elbow - wrist, across);
                return drop >= .45f * armLength && drop <= .95f * armLength &&
                    handSide >= .24f * width && handSide <= .86f * width && elbowSpread >= .24f * width;
            }
        }

        static bool AtChest(Arm arm, float length) => arm.tracked && arm.reach.z > 0 && arm.reach.z < .8f * length &&
            arm.reach.y >= -.50f * length && arm.reach.y <= .12f * length;
    }
}
