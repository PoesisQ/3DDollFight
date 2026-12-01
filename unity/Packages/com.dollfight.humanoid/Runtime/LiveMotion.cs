using UnityEngine;

namespace DollFight
{
    // Operates once per source sample. Rendering may read the result at a
    // different rate. A held or predicted point never counts as evidence.
    public sealed class LiveJointFilter
    {
        Vector3 velocity, candidate;
        int candidateCount;
        float missing;
        public Vector3 Position { get; private set; }
        public bool Initialized { get; private set; }
        public bool Measured { get; private set; }

        public void Reset(Vector3 position, bool valid)
        {
            Position = position;
            Initialized = valid;
            Measured = false;
            velocity = candidate = Vector3.zero;
            candidateCount = 0;
            missing = 0;
        }

        public void Update(Vector3 position, float confidence, float dt, float maxSpeed, float tolerance)
        {
            dt = Mathf.Clamp(dt, 0.012f, 0.085f);
            Measured = false;
            bool observed = confidence >= .3f && float.IsFinite(position.sqrMagnitude);
            if (!Initialized)
            {
                if (observed) { Reset(position, true); Measured = confidence >= .7f; }
                return;
            }

            Vector3 delta = position - Position;
            float maxDelta = tolerance + maxSpeed * dt;
            if (observed && delta.sqrMagnitude > maxDelta * maxDelta)
            {
                // One good-looking but anatomically implausible jump is not a
                // move. Require three spatially consistent samples to reacquire.
                float nextRadius = .035f + maxSpeed * dt;
                candidateCount = candidateCount > 0 && (candidate - position).sqrMagnitude < nextRadius * nextRadius
                    ? candidateCount + 1 : 1;
                candidate = position;
                if (candidateCount < 3 || confidence < .7f) observed = false;
                else position = Position + Vector3.ClampMagnitude(delta, maxSpeed * dt);
            }
            else candidateCount = 0;

            if (!observed)
            {
                missing += dt;
                velocity *= Mathf.Exp(-dt * 24f);
                if (missing < .12f) Position += Vector3.ClampMagnitude(velocity * dt, .025f);
                return;
            }

            Measured = confidence >= .7f && candidateCount == 0;
            missing = 0;
            var previous = Position;
            float rate = Mathf.Lerp(6f, 27f, confidence) +
                Mathf.Min(maxSpeed, delta.magnitude / dt) * 2f;
            Position = Vector3.Lerp(Position, position, 1f - Mathf.Exp(-dt * rate));
            velocity = Vector3.Lerp(velocity, Vector3.ClampMagnitude((Position - previous) / dt, maxSpeed), .45f);
        }
    }

    // Source contact controls the state. The output shoe's location is used
    // only to plant it through IK, never to decide whether the person jumped.
    public sealed class LiveFootPlant
    {
        float stableTime, releaseTime;
        public bool Planted { get; private set; }
        public float Weight { get; private set; }
        public Vector3 Anchor { get; private set; }

        public void Reset(Vector3 position, bool planted)
        {
            Anchor = position;
            Planted = planted;
            Weight = planted ? 1f : 0f;
            stableTime = releaseTime = 0;
        }

        public void Observe(Vector3 target, float lift, float speed, bool measured, float dt)
        {
            if (!measured) { releaseTime = stableTime = 0; return; }
            Vector3 drift = Vector3.ProjectOnPlane(target - Anchor, Vector3.up);
            if (Planted)
            {
                bool moving = lift > .06f || (drift.magnitude > .10f && speed > .19f) ||
                              drift.magnitude > .19f;
                releaseTime = moving ? releaseTime + dt : 0;
                if (releaseTime >= .045f) { Planted = false; stableTime = 0; }
            }
            else
            {
                bool grounded = lift < .035f && speed < .24f;
                stableTime = grounded ? stableTime + dt : 0;
                if (stableTime >= .075f) { Anchor = target; Planted = true; releaseTime = 0; }
            }
        }

        public void Blend(float dt) =>
            Weight = Mathf.MoveTowards(Weight, Planted ? 1 : 0, dt / (Planted ? .09f : .065f));

        public void BearWeight(Vector3 ground)
        {
            if (!Planted) Anchor = ground;
            Planted = true;
            stableTime = releaseTime = 0;
        }
    }

    public static class LiveBalance
    {
        // Keep a planted ankle inside the volume the avatar can reach at the
        // current hip height. A noisy shoe cannot pull the whole torso along.
        public static Vector3 ReachableAnchor(Vector3 ankle, Vector3 hip, float length)
        {
            float height = Mathf.Clamp(hip.y - ankle.y, 0, length * .96f);
            float radius = Mathf.Sqrt(Mathf.Max(0, length * length - height * height));
            Vector3 flat = Vector3.ProjectOnPlane(ankle - hip, Vector3.up);
            return ankle + Vector3.ClampMagnitude(flat, Mathf.Min(radius, length * .58f)) - flat;
        }

        // Transfer a measured bend onto the avatar's own femur and shin.
        public static float LegSpan(Vector3 thigh, Vector3 shin, float upper, float lower)
        {
            float cosine = Mathf.Clamp(Vector3.Dot(thigh.normalized, shin.normalized), -1f, 1f);
            return Mathf.Sqrt(Mathf.Max(0, upper * upper + lower * lower + 2 * upper * lower * cosine));
        }

        public static Vector3 SwingLeg(Vector3 observed, Vector3 authored, float authoredWeight, float modelSpan)
        {
            if (observed.sqrMagnitude < 1e-6f) return authored.normalized * modelSpan;
            var direction = authored.sqrMagnitude > 1e-6f
                ? Vector3.Slerp(observed.normalized, authored.normalized, authoredWeight)
                : observed.normalized;
            return direction.normalized * modelSpan;
        }

        // A pelvis falling in camera space is ambiguous as a person approaches
        // a tilted lens. Shortening of the longer supporting leg corroborates
        // a squat; one bent kicking leg cannot produce that evidence.
        public static float PelvisDrop(float measuredDrop, float shortening, bool supported, float previous)
        {
            float observed = Mathf.Max(0, measuredDrop);
            float evidence = supported ? Mathf.Max(0, shortening) + .035f : previous;
            return Mathf.Min(observed, evidence);
        }

        public static bool SingleSupport(float lowerLift, float upperLift, float downSpan,
            float legLength, bool raisedKnee, bool jumping)
            => !jumping && raisedKnee && upperLift - lowerLift > .18f * legLength &&
               lowerLift < .21f * legLength && downSpan > .66f * legLength;

        public static Vector3 LimitArena(Vector3 position, Vector3 home, Vector3 otherHome)
        {
            Vector3 axis = Vector3.ProjectOnPlane(otherHome - home, Vector3.up);
            float halfGap = axis.magnitude * .5f;
            if (halfGap < .05f) return position;
            axis.Normalize();
            Vector3 lateral = Vector3.Cross(Vector3.up, axis);
            Vector3 offset = position - home;
            // Symmetric bounds leave a shared 56 cm no-crossing gap.
            float advance = Mathf.Clamp(Vector3.Dot(offset, axis), -.75f, Mathf.Max(0, halfGap - .28f));
            float side = Mathf.Clamp(Vector3.Dot(offset, lateral), -.60f, .60f);
            return new Vector3(home.x, position.y, home.z) + axis * advance + lateral * side;
        }

        public static Vector3 KeepOverSupport(Vector3 hip, Vector3 first, Vector3 second, float strength)
        {
            Vector3 a = new Vector3(first.x, hip.y, first.z);
            Vector3 b = new Vector3(second.x, hip.y, second.z);
            Vector3 span = b - a;
            float contact = Vector3.Dot(hip - a, span) / Mathf.Max(span.sqrMagnitude, 1e-6f);
            Vector3 closest = a + span * Mathf.Clamp01(contact);
            return Vector3.Lerp(hip, closest + Vector3.ClampMagnitude(hip - closest, .22f), strength);
        }
    }

    // The ankle landmark represents a joint above the sole. Its resting height
    // can change slightly after T calibration. Learn from the quieter, lower
    // foot and suspend learning while the whole body rises.
    public sealed class LiveGroundReference
    {
        public float Offset { get; private set; }
        float quiet;
        Vector2 gradient;
        public void Reset() { Offset = quiet = 0; gradient = Vector2.zero; }
        public float Tilt(Vector3 displacement) => gradient.x * displacement.x + gradient.y * displacement.z;

        // Learn the change in resting ankle height across this camera's floor.
        // A stationary player cannot identify pitch or roll from a single point.
        public void ObserveSlope(Vector3 offset, float height, float dt)
        {
            var horizontal = new Vector2(offset.x, offset.z);
            if (horizontal.sqrMagnitude < .035f) return;
            float residual = height - Offset - Vector2.Dot(gradient, horizontal);
            gradient += horizontal * (Mathf.Clamp(residual, -.065f, .065f) * Mathf.Min(1, dt * 3f) /
                (.07f + horizontal.sqrMagnitude));
            gradient = Vector2.ClampMagnitude(gradient, .26f);
        }
        public void Observe(float lowerHeight, float horizontalSpeed, float verticalSpeed, float pelvisRise, float dt)
        {
            bool quietFoot = Mathf.Abs(lowerHeight) < .135f && horizontalSpeed < .22f &&
                Mathf.Abs(verticalSpeed) < .20f && pelvisRise < .045f;
            quiet = quietFoot ? quiet + dt : 0;
            if (quiet > .10f)
                Offset = Mathf.MoveTowards(Offset, Mathf.Clamp(lowerHeight, -.095f, .095f), dt * .19f);
        }
    }

    // With two independent ankle detectors a fast step can release both
    // contacts. Flight needs a rising pelvis and a bilateral takeoff.
    public sealed class LiveTakeoff
    {
        float previousRise, previousLow, riseSpeed, footSpeed, flightTime;
        bool ready;
        public bool Flying { get; private set; }
        public void Reset() { ready = Flying = false; riseSpeed = footSpeed = flightTime = 0; }
        public bool Step(float rise, float low, float high, bool measured, float dt)
        {
            if (!measured) { ready = false; Flying = false; return false; }
            if (ready)
            {
                float w = 1 - Mathf.Exp(-dt * 19f);
                riseSpeed = Mathf.Lerp(riseSpeed, (rise - previousRise) / dt, w);
                footSpeed = Mathf.Lerp(footSpeed, (low - previousLow) / dt, w);
            }
            if (Flying)
            {
                flightTime += dt;
                Flying = flightTime < .68f && low > .035f && rise > .005f;
            }
            else if (ready && rise > .052f && low > .060f && high - low < .15f &&
                riseSpeed > .32f && footSpeed > .30f)
            { Flying = true; flightTime = 0; }
            previousRise = rise; previousLow = low; ready = true;
            return Flying;
        }
    }

    public enum LiveMove { None, Straight, Hook, FrontKick, SideKick }

    // A fist moving towards a pinhole camera grows along both palm axes.
    // Normalize out torso movement, and refuse a shape change along only one
    // axis. This estimates short motion about a local guard reference only.
    public sealed class LivePalmDepth
    {
        Vector2 reference, previous;
        float settled, guardDepth, lastAt, changed;
        bool ready;

        public void Reset()
        {
            reference = previous = Vector2.zero;
            settled = guardDepth = changed = 0;
            lastAt = -100;
            ready = false;
        }

        public bool Estimate(Vector2 span, float shoulderDepth, float observedDepth, float now, out float depth)
        {
            depth = 0;
            if (!float.IsFinite(span.sqrMagnitude) || span.x is < 3 or > 200 || span.y is < 3 or > 200 ||
                shoulderDepth is < .55f or > 5f || !float.IsFinite(shoulderDepth)) return false;
            Vector2 size = span * shoulderDepth;
            float elapsed = now - lastAt;
            if (elapsed > .30f) Reset();
            float dt = Mathf.Clamp(elapsed, 0, .085f);
            lastAt = now;
            bool stable = previous.x > 0 && Mathf.Abs(size.x / previous.x - 1) < .095f &&
                Mathf.Abs(size.y / previous.y - 1) < .095f;
            previous = size;
            float offset = shoulderDepth - observedDepth;
            bool knownGuard = observedDepth > 0 && offset is > .06f and < .31f;
            if (!ready)
            {
                settled = stable ? settled + dt : 0;
                if (settled < .11f) return false;
                reference = size;
                guardDepth = knownGuard ? offset : .18f;
                ready = true;
            }

            Vector2 change = new Vector2(size.x / reference.x, size.y / reference.y);
            if (stable && change.x is > .91f and < 1.055f && change.y is > .91f and < 1.055f)
            {
                reference = Vector2.Lerp(reference, size, dt * 2f);
                if (knownGuard) guardDepth = Mathf.Lerp(guardDepth, offset, dt * 3f);
            }
            if (Mathf.Abs(change.x - change.y) > .125f || change.x is < .86f or > 1.48f ||
                change.y is < .86f or > 1.48f)
            {
                changed = stable && (observedDepth <= 0 || knownGuard) ? changed + dt : 0;
                if (changed > .42f) { ready = false; settled = changed = 0; }
                return false;
            }
            changed = 0;
            float advance = (shoulderDepth - guardDepth) * (1 - 1 / Mathf.Min(change.x, change.y));
            depth = shoulderDepth - guardDepth - Mathf.Clamp(advance, -.06f, .39f);
            return true;
        }
    }

    // The gesture is a short motion from a prepared position. Losing a joint,
    // one high-confidence spike, walking, or a held fist cannot start a clip.
    public sealed class LiveStrikeIntent
    {
        Vector3 previous, start;
        Vector3 grounded;
        float floorAge = 1, lifting;
        float armed, energy, cooling, missing, prepareTime;
        bool hasPrevious;

        public void Reset()
        {
            armed = energy = cooling = missing = prepareTime = 0;
            hasPrevious = false;
            floorAge = 1; lifting = 0;
        }

        public LiveMove Step(Vector3 point, bool observed, bool leg, float dt, float grip = -1f, bool liftedKnee = true,
            float elbowReach = -1f)
        {
            dt = Mathf.Clamp(dt, .012f, .085f);
            cooling = Mathf.Max(0, cooling - dt);
            floorAge += dt;
            if (!observed)
            {
                // A missing elbow/hip is immaterial. Missing wrist/ankle gives
                // no new intent evidence, but a one-frame gap need not unarm.
                missing += dt;
                prepareTime = 0;
                lifting = 0;
                armed = Mathf.Max(0, armed - dt);
                if (missing > .15f) { hasPrevious = false; armed = energy = 0; }
                return LiveMove.None;
            }
            float interval = dt + missing;
            if (!hasPrevious || missing > .08f) previous = point;
            missing = 0;
            hasPrevious = true;
            Vector3 velocity = (point - previous) / interval;
            previous = point;
            if (leg && point.y < .105f) { grounded = point; floorAge = lifting = 0; }
            if (cooling > 0) return LiveMove.None;
            if (leg)
            {
                if (!liftedKnee) { prepareTime = energy = armed = lifting = 0; return LiveMove.None; }
                // Some visible kicks rise continuously out of a planted foot
                // without pausing in a chamber. Require both a knee witness
                // and sustained ankle travel relative to the last ground pose.
                Vector3 travel = point - grounded;
                bool rising = floorAge < .62f && travel.y > .245f && velocity.y > .30f &&
                    Mathf.Max(Mathf.Abs(travel.x), travel.z) > .18f && velocity.sqrMagnitude < 13f * 13f;
                lifting = rising ? lifting + dt : 0;
                if (lifting >= .055f)
                {
                    cooling = .73f; lifting = energy = armed = 0;
                    return Mathf.Abs(travel.x) > travel.z * 1.15f ? LiveMove.SideKick : LiveMove.FrontKick;
                }
            }

            // Coordinates are side-signed, shoulder-relative / arm-length for
            // a hand and standing-ankle-relative / leg-length for a foot.
            bool prepared = leg
                ? point.y is > .13f and < .48f
                : point.z is > -.06f and < .49f && point.y is > -.62f and < .48f &&
                    Mathf.Abs(point.x) < .65f && (grip < 0 || grip >= .26f) &&
                    (elbowReach < 0 || elbowReach < .88f || grip >= .56f);
            bool settling = prepared && (leg ? Mathf.Abs(velocity.z) < 1.65f && Mathf.Abs(velocity.x) < 1.60f
                : velocity.sqrMagnitude < 1.20f * 1.20f);
            prepareTime = settling ? prepareTime + dt : 0;
            if (prepareTime >= (leg ? .052f : .082f))
            {
                if (armed <= 0 || energy <= 0) start = point;
                armed = leg ? .30f : .27f;
            }
            else armed = Mathf.Max(0, armed - dt);
            if (armed <= 0) { energy = 0; return LiveMove.None; }
            Vector3 motion = point - start;
            bool forward = velocity.z > (leg ? 1.4f : 1.5f) &&
                velocity.z > Mathf.Abs(velocity.x) * .68f;
            bool sweep = (leg ? Mathf.Abs(velocity.x) : -velocity.x) > (leg ? 1.50f : 1.45f);
            bool sane = velocity.sqrMagnitude < 11f * 11f && Mathf.Abs(velocity.y) < (leg ? 5.0f : 3.1f);
            bool candidate = sane && (forward || sweep) &&
                (leg ? point.y > .21f : point.z > .18f && point.y > -.66f);
            energy = candidate ? energy + dt : Mathf.Max(0, energy - dt * 2f);
            if (energy < .047f) return LiveMove.None;
            bool extended = forward && motion.z > (leg ? .13f : .17f);
            bool swept = sweep && (leg ? Mathf.Abs(motion.x) > .16f : motion.x < -.17f) &&
                (leg || start.x > .11f);
            if (!extended && !swept) return LiveMove.None;
            cooling = leg ? .73f : .43f;
            armed = energy = 0;
            if (leg) return swept && Mathf.Abs(motion.x) > motion.z * 1.15f ? LiveMove.SideKick : LiveMove.FrontKick;
            return swept && -motion.x > motion.z * 1.10f ? LiveMove.Hook : LiveMove.Straight;
        }
    }
}
