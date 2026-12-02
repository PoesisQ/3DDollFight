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

        public static float PelvisDropForShoe(Vector3 hip, Vector3 ankle, float legReach)
        {
            float flat = Mathf.Min(Vector3.ProjectOnPlane(hip-ankle,Vector3.up).magnitude,legReach*.79f);
            float vertical = Mathf.Sqrt(Mathf.Max(0,legReach*legReach-flat*flat));
            return Mathf.Clamp(hip.y-ankle.y-vertical,-.16f,.24f);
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

        public static Vector3 KeepOverSupport(Vector3 hip, Vector3 first, Vector3 second, float strength, float radius = .22f)
        {
            Vector3 a = new Vector3(first.x, hip.y, first.z);
            Vector3 b = new Vector3(second.x, hip.y, second.z);
            Vector3 span = b - a;
            float contact = Vector3.Dot(hip - a, span) / Mathf.Max(span.sqrMagnitude, 1e-6f);
            Vector3 closest = a + span * Mathf.Clamp01(contact);
            return Vector3.Lerp(hip, closest + Vector3.ClampMagnitude(hip - closest, radius), strength);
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
    // The lowest of the two shoe pixels must leave its recent patch with the
    // pelvis. A high swing leg alone cannot move that lower envelope upward.
    public sealed class LiveOpticalTakeoff
    {
        struct Sample
        {
            public long stamp;
            public float sole, hip, scale, depthHip, distance, floorFoot;
            public bool grounded;
        }
        readonly Sample[] history = new Sample[8];
        int count, next;
        long last, launch, landed;
        Sample contact;
        public bool Flying { get; private set; }
        public float Height { get; private set; }

        public void Reset() { count = next = 0; last = -1; landed = -1000; Flying = false; Height = 0; }

        public bool Observe(long stamp, float sole, float hip, float scale, float depthHip, float torsoLength,
            float distance, float floorFoot, bool eligible)
        {
            if (count > 0 && stamp-last > 195) Reset();
            if (!(sole > 0 && sole < 1 && hip > 0 && hip < sole && scale > .095f && scale < .9f && distance > .3f && distance < 8f)) return false;
            if (count > 0 && stamp <= last+12) return true;
            var current = new Sample { stamp=stamp, sole=sole, hip=hip, scale=scale, depthHip=depthHip,
                distance=distance, floorFoot=floorFoot };
            var previous = count > 0 ? history[(next+history.Length-1)%history.Length] : current;
            float metres = torsoLength / scale;
            float seconds = Mathf.Max(.025f, (stamp-last)*.001f);
            // Remove perspective shrinkage about the image centre. Walking
            // away from a fixed camera also raises both shoes in the image.
            float Rise(float before, float after, float z) =>
                (before-.5f - (after-.5f)*distance/z)*metres;
            float shoeSpeed = Rise(previous.sole,sole,previous.distance)/seconds;
            if (!Flying && eligible && count >= 2 && stamp-landed >= 160)
            {
                for (int k=1; k<=count; k++)
                {
                    var basis = history[(next+history.Length-k)%history.Length];
                    long age = stamp-basis.stamp;
                    if (!basis.grounded || basis.stamp < landed || age < 80 || age > 410 ||
                        Mathf.Abs(scale/basis.scale-1) > .29f) continue;
                    float travel = Mathf.Abs(distance-basis.distance);
                    float gain = Rise(basis.sole, sole, basis.distance);
                    float hipGain = Rise(basis.hip,hip,basis.distance);
                    float previousGain = (basis.sole-.5f-(previous.sole-.5f)*previous.distance/basis.distance)*metres;
                    bool elevatedTwice = previous.stamp-basis.stamp >= 50 && previousGain > .060f+.25f*travel
                        && gain > .098f+.40f*travel && hipGain > .13f;
                    bool metricRise = depthHip-basis.depthHip > .032f || floorFoot-basis.floorFoot > .058f;
                    if ((!metricRise || shoeSpeed < .30f) && !elevatedTwice) continue;
                    if (gain < .065f+.30f*travel || hipGain < .074f) continue;
                    contact = basis; launch = stamp; Flying = true; break;
                }
            }
            if (Flying)
            {
                Height = Mathf.Clamp(Rise(contact.sole,sole,contact.distance),0,.48f);
                float rawGap = (contact.sole-sole)*torsoLength/contact.scale;
                bool returning = stamp-launch > 55 && shoeSpeed < -.13f && rawGap < .025f;
                if (returning || Height < .022f || stamp-launch > 570)
                {
                    Flying = false; Height = 0; landed = stamp;
                }
            }
            current.grounded = !Flying && (count == 0 || Mathf.Abs(shoeSpeed) < .31f);
            history[next] = current; next = (next+1)%history.Length; count = Mathf.Min(count+1,history.Length);
            last = stamp;
            return true;
        }
    }

    public sealed class LiveTakeoff
    {
        float previousRise, previousLow, riseSpeed, footSpeed, flightTime, missing, sinceCompression, landingTime;
        bool ready;
        public bool Flying { get; private set; }
        public float Push { get; private set; }
        public float Landing { get; private set; }
        public void Reset() { ready = Flying = false; riseSpeed = footSpeed = flightTime = missing = Push = Landing = landingTime = 0; sinceCompression = 1; }
        public bool Step(float rise, float low, float high, bool measured, float dt)
        {
            if (!measured)
            {
                missing += dt;
                if (missing > .09f) { ready = Flying = false; Push = Landing = landingTime = 0; sinceCompression = 1; }
                return Flying;
            }
            dt += missing;
            missing = 0;
            sinceCompression = rise < -.04f && low < .04f ? 0 : sinceCompression+dt;
            if (ready)
            {
                float w = 1 - Mathf.Exp(-dt * 19f);
                riseSpeed = Mathf.Lerp(riseSpeed, (rise - previousRise) / dt, w);
                footSpeed = Mathf.Lerp(footSpeed, (low - previousLow) / dt, w);
            }
            // A compressed stance followed by a rising pelvis and both heels
            // can roll onto the balls of the feet before the toes leave the floor.
            Push = sinceCompression < .36f ? Mathf.InverseLerp(.32f,1.35f,riseSpeed)
                * Mathf.InverseLerp(.005f,.07f,low) : 0;
            if (Flying && footSpeed < -.20f && low < .14f) landingTime = .13f;
            else landingTime = Mathf.Max(0, landingTime-dt);
            Landing = Mathf.Clamp01(landingTime/.045f) * (1-Mathf.InverseLerp(.015f,.13f,low));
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

    public enum LiveMove { None, Straight, Hook, FrontKick, SideKick, StepStraight }

    // Match whole knee/ankle chains in a pelvis-relative frame. A true
    // crossover is continuous even when its projected horizontal order flips.
    public sealed class LiveLegIdentity
    {
        readonly Vector3[] knees = new Vector3[2], feet = new Vector3[2], velocity = new Vector3[2];
        bool ready;
        float unseen;
        public bool Swapped { get; private set; }
        public bool Ambiguous { get; private set; }
        public void Reset() { ready = Swapped = Ambiguous = false; unseen = 0; }

        public void Observe(Vector3 k0, Vector3 a0, Vector3 k1, Vector3 a1, Vector3 hip0, Vector3 hip1,
            bool complete, float dt, Vector3 rgbGap, bool colour)
        {
            Ambiguous = false;
            if (!complete)
            {
                unseen += dt;
                if (unseen > .32f) ready = false;
                return;
            }
            Vector3 center = (hip0 + hip1) * .5f;
            k0 -= center; k1 -= center; a0 -= center; a1 -= center;
            float Cost(Vector3 k, Vector3 a, int side)
            {
                float temporal = ready ? Vector3.Distance(a, feet[side] + velocity[side]*dt) +
                    .65f * Vector3.Distance(k, knees[side]) : 0;
                float thigh = Vector3.Distance(k, (side == 0 ? hip0 : hip1) - center);
                return temporal + Mathf.Max(0, thigh - .50f) * .8f;
            }
            float same = Cost(k0,a0,0) + Cost(k1,a1,1);
            float other = Cost(k1,a1,0) + Cost(k0,a0,1);
            if (colour)
            {
                // RGB supplies independent anatomical ordering. Normalise the
                // span so monocular scale cannot stretch the metric skeleton.
                Vector3 gap = a0-a1;
                float weight = .48f * Mathf.Min(.65f, Mathf.Min(gap.magnitude, rgbGap.magnitude));
                float alignment = Vector3.Dot(gap.normalized, rgbGap.normalized);
                same -= weight * alignment; other += weight * alignment;
            }
            if (!ready && !colour) Swapped = false;
            else if (Mathf.Abs(same - other) > .085f) Swapped = other < same;
            Ambiguous = ready && (a0-a1).magnitude < .115f && Mathf.Abs(same-other) < .07f;
            if (Swapped) { (a0,a1) = (a1,a0); (k0,k1) = (k1,k0); }
            for (int s = 0; s < 2; s++)
            {
                Vector3 a = s == 0 ? a0 : a1;
                velocity[s] = ready && unseen < .10f ? Vector3.Lerp(velocity[s],
                    Vector3.ClampMagnitude((a-feet[s])/Mathf.Max(.012f, dt), 3f), .5f) : Vector3.zero;
                feet[s] = a; knees[s] = s == 0 ? k0 : k1;
            }
            ready = true; unseen = 0;
        }
    }

    public sealed class LiveStepContext
    {
        float low, high, age, gap, leftStart, rightStart;
        bool ready;
        int lead = -1;
        public int RecentLead => age <= .64f ? lead : -1;
        public void Reset() { ready = false; lead = -1; age = gap = 0; }
        public void Observe(float leftForward, float rightForward, bool seen, float dt)
        {
            age += dt;
            if (!seen) { gap += dt; if (gap > .16f) ready = false; return; }
            float d = leftForward - rightForward;
            if (!ready) { low = high = d; leftStart = leftForward; rightStart = rightForward; ready = true; gap = 0; return; }
            gap = 0;
            low = Mathf.Min(d, Mathf.MoveTowards(low, d, dt * .22f));
            high = Mathf.Max(d, Mathf.MoveTowards(high, d, dt * .22f));
            leftStart = Mathf.Min(leftForward, Mathf.MoveTowards(leftStart,leftForward,dt*.20f));
            rightStart = Mathf.Min(rightForward, Mathf.MoveTowards(rightStart,rightForward,dt*.20f));
            if (leftForward-leftStart > .065f && d-low > .085f)
            { lead = 0; age = 0; low = d; leftStart = leftForward; }
            if (rightForward-rightStart > .065f && high-d > .085f)
            { lead = 1; age = 0; high = d; rightStart = rightForward; }
        }
    }

    public sealed class LiveSoleWitness
    {
        Vector2 previous, patch;
        long stamp = -1;
        float quiet, moving, unsupported;
        public bool Planted { get; private set; }
        public void Reset() { stamp = -1; quiet = moving = unsupported = 0; Planted = false; }
        public void Observe(Vector2 uv, long now, bool extendedBelowHip)
        {
            if (stamp == now) return;
            float dt = (now-stamp)*.001f;
            float distance = Vector2.Distance(uv,previous);
            if (stamp < 0 || dt is <= 0 or > .22f)
            { quiet = moving = unsupported = 0; Planted = false; patch = uv; }
            else if (Planted)
            {
                // A single jump in reconstructed depth cannot unload a shoe
                // whose projection still rests on its original floor patch.
                float travel = Vector2.Distance(uv,patch);
                moving = travel > .027f || (!extendedBelowHip && travel > .014f) ? moving+dt : 0;
                unsupported = extendedBelowHip ? 0 : unsupported+dt;
                if (moving >= .09f || travel > .040f || unsupported > .26f)
                { Planted = false; quiet = moving = unsupported = 0; patch = uv; }
            }
            else if (!extendedBelowHip || distance > .004f + .115f*dt || Vector2.Distance(uv,patch) > .020f)
            { quiet = 0; patch = uv; }
            else { quiet += dt; if (quiet >= .11f) Planted = true; }
            previous = uv; stamp = now;
        }
    }

    public sealed class LiveArmIdentity
    {
        Vector3 left, right, leftSpeed, rightSpeed;
        bool ready;
        float lost;
        int confirmations;
        public bool Swapped { get; private set; }
        public bool Pending { get; private set; }
        public void Reset() { ready = Swapped = Pending = false; confirmations = 0; lost = 0; }
        public bool ColourContinuous(Vector3 a, Vector3 b, float dt)
        {
            if (!ready || lost > .12f) return true;
            Vector3 l = left+leftSpeed*dt, r = right+rightSpeed*dt;
            return Vector3.Distance(a,l)+Vector3.Distance(b,r) <=
                Vector3.Distance(a,r)+Vector3.Distance(b,l)+.19f;
        }

        // All points are torso-relative. A continuous crossing can change
        // horizontal order without exchanging the anatomical trajectories.
        public void Observe(Vector3 a, Vector3 b, bool observed, float dt,
            Vector3 rgbLeft, Vector3 rgbRight, bool bothInColour)
        {
            Pending = false;
            if (!observed) { lost += dt; confirmations = 0; if (lost > .28f) Reset(); return; }
            Vector3 l = left + leftSpeed*dt, r = right + rightSpeed*dt;
            float cost = ready ? Vector3.Distance(a,l)+Vector3.Distance(b,r) : 0;
            float alternate = ready ? Vector3.Distance(a,r)+Vector3.Distance(b,l) : 0;
            if (bothInColour)
            {
                cost += .75f * (Vector3.Distance(a,rgbLeft)+Vector3.Distance(b,rgbRight));
                alternate += .75f * (Vector3.Distance(b,rgbLeft)+Vector3.Distance(a,rgbRight));
            }
            float margin = (Swapped ? alternate-cost : cost-alternate);
            if (margin > .13f && (a-b).sqrMagnitude > .011f)
            {
                if (++confirmations < 2) { Pending = true; return; }
                Swapped = !Swapped;
            }
            confirmations = 0;
            if (Swapped) (a,b) = (b,a);
            leftSpeed = ready && lost < .1f ? Vector3.Lerp(leftSpeed, Vector3.ClampMagnitude((a-left)/dt,3f), .45f) : Vector3.zero;
            rightSpeed = ready && lost < .1f ? Vector3.Lerp(rightSpeed, Vector3.ClampMagnitude((b-right)/dt,3f), .45f) : Vector3.zero;
            left = a; right = b; ready = true; lost = 0;
        }
    }

    public static class LiveBodySurface
    {
        static float SphereEntry(Vector3 start, Vector3 path, float radius)
        {
            float speed2 = path.sqrMagnitude, along = Vector3.Dot(start,path);
            float disc = along*along-speed2*(start.sqrMagnitude-radius*radius);
            if (along >= 0 || disc < 0 || speed2 < 1e-10f) return 2;
            float t = (-along-Mathf.Sqrt(disc))/speed2;
            return t >= 0 ? t : 2;
        }

        // Sweep the segment between two rendered samples. A hand that moves
        // around an opponent can also leave on the far side without popping.
        public static Vector3 Slide(Vector3 previous, Vector3 desired, Vector3 a, Vector3 b,
            float radius, Vector3 fallback)
        {
            Vector3 axis = b-a, path = desired-previous, start = previous-a;
            float span = axis.magnitude;
            Vector3 unit = span > .0001f ? axis/span : Vector3.zero;
            float along = Vector3.Dot(start,unit);
            Vector3 offset = start-unit*Mathf.Clamp(along,0,span);
            float clearance = offset.magnitude-radius;
            if (clearance > path.magnitude) return desired;
            float entry = 0;
            if (clearance > 0)
            {
                entry = Mathf.Min(SphereEntry(start,path,radius),SphereEntry(previous-b,path,radius));
                if (span > .0001f)
                {
                    float travel = Vector3.Dot(path,unit);
                    float cylinder = SphereEntry(start-unit*along,path-unit*travel,radius);
                    float at = along+cylinder*travel;
                    if (at >= 0 && at <= span) entry = Mathf.Min(entry,cylinder);
                }
                if (entry > 1) return desired;
            }
            Vector3 hit = previous+entry*path;
            Vector3 center = a+unit*Mathf.Clamp(Vector3.Dot(hit-a,unit),0,span);
            Vector3 normal = hit-center;
            normal = normal.sqrMagnitude > 1e-8f ? normal.normalized : fallback.normalized;
            if (normal.sqrMagnitude < .5f) normal = Vector3.forward;
            Vector3 surface = center+normal*radius;
            Vector3 remaining = desired-surface;
            return desired-normal*Mathf.Min(0,Vector3.Dot(remaining,normal));
        }

        // Clearance is measured perpendicular to the axis of a bone capsule.
        // For the opponent retain the near surface even when one sample jumps
        // completely through the volume. A grazing trajectory keeps its tangent.
        public static Vector3 Outside(Vector3 point, Vector3 a, Vector3 b, float radius,
            Vector3 approach, bool nearSurface)
        {
            Vector3 axis = b-a;
            float t = Mathf.Clamp01(Vector3.Dot(point-a,axis) / Mathf.Max(.000001f,axis.sqrMagnitude));
            Vector3 center = a+t*axis, offset = point-center;
            Vector3 normal = t is > 0 and < 1 ? Vector3.ProjectOnPlane(approach,axis) : approach;
            if (normal.sqrMagnitude < .0001f) normal = Vector3.forward;
            normal.Normalize();
            float depth = Vector3.Dot(offset,normal);
            Vector3 tangent = offset-normal*depth;
            if (tangent.sqrMagnitude >= radius*radius) return point;
            if (!nearSurface && offset.sqrMagnitude >= radius*radius) return point;
            float shell = Mathf.Sqrt(Mathf.Max(0,radius*radius-tangent.sqrMagnitude));
            return point + normal*Mathf.Max(0,shell-depth);
        }
    }

    public static class LiveStanceKnee
    {
        // Let the measured knee bend in the hip/foot sagittal plane while the
        // sole carries weight. The swing knee can still turn freely in a kick.
        public static Vector3 Pole(Vector3 observed, Vector3 hipToAnkle, Vector3 toe,
            Vector3 forward, float support)
        {
            if (support <= .01f) return observed;
            Vector3 heading = Vector3.Slerp(forward, toe.sqrMagnitude > .001f ? toe.normalized : forward,.5f);
            Vector3 plane = Vector3.ProjectOnPlane(heading,hipToAnkle);
            Vector3 hint = Vector3.ProjectOnPlane(observed,hipToAnkle);
            if (plane.sqrMagnitude < .002f) return observed;
            plane.Normalize();
            if (hint.sqrMagnitude < .001f) return plane;
            Vector3 bounded = Vector3.RotateTowards(plane,hint.normalized,22f*Mathf.Deg2Rad,0);
            return Vector3.Slerp(hint.normalized,bounded,Mathf.Clamp01(support));
        }
    }

    public sealed class LiveColourReach
    {
        Vector3 start;
        long previous = -1, armed, lastAction;
        public void Reset() { previous = -1; armed = lastAction = -10000; }
        // One update per optical exposure. Repeated copies in a hand packet do
        // not add confirmation. A vertical reach or two outstretched arms do
        // not satisfy the shoulder-relative direction and extension tests.
        public LiveMove Observe(Vector3 ray, long stamp)
        {
            if (stamp == previous) return LiveMove.None;
            if (previous < 0 || stamp-previous is > 180 or <= 0) { armed = -10000; start = ray; }
            previous = stamp;
            Vector3 travel = ray-start;
            bool forward = travel.z > .23f && ray.z > .46f && ray.z >= Mathf.Abs(ray.x)*.60f;
            bool sweep = -travel.x > .38f && start.x > .19f && ray.z > .30f;
            if (stamp-armed is >= 55 and <= 320 && stamp-lastAction > 410 &&
                ray.y is > -.52f and < .44f && ray.magnitude > .72f && (forward || sweep) &&
                (ray.magnitude-start.magnitude > .115f || sweep) && Mathf.Abs(travel.y) < .53f)
            {
                lastAction = stamp; armed = -10000;
                return sweep && !forward ? LiveMove.Hook : LiveMove.Straight;
            }
            if (ray.magnitude < .79f && ray.y > -.68f &&
                (stamp-armed > 320 || ray.magnitude < start.magnitude + .015f))
            { start = ray; armed = stamp; }
            return LiveMove.None;
        }
    }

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
