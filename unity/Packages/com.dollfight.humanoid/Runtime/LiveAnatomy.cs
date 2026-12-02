using UnityEngine;

namespace DollFight
{
    // Direction is observable from elbow and wrist. Rotation about that line is not.
    public sealed class LiveForearmFrame
    {
        Quaternion rotation;
        Vector3 previousAxis;
        bool ready;

        public void Reset() => ready = false;

        public Quaternion Step(Vector3 ray, Vector3 bindRay, Quaternion reference, float dt)
        {
            if (ray.sqrMagnitude < 1e-8f || bindRay.sqrMagnitude < .5f)
                return ready ? rotation : reference;
            ray.Normalize();
            Vector3 rest = reference * bindRay;
            Quaternion aim = Quaternion.FromToRotation(rest, ray) * reference;
            if (!ready) rotation = aim;
            else
            {
                // Parallel transport preserves the existing roll through an extended elbow.
                rotation = Quaternion.FromToRotation(previousAxis, ray) * rotation;
                // Only unwind towards the rig's rest frame away from its antipodal singularity.
                float trust = Mathf.InverseLerp(-.91f, -.49f, Vector3.Dot(rest, ray));
                rotation = Quaternion.RotateTowards(rotation, aim, 95f * Mathf.Max(0, dt) * trust);
            }
            ready = true;
            previousAxis = ray;
            return rotation;
        }
    }

    // Stabilize the displayed shoulder-relative wrist after the arm and torso solvers.
    // The recognizer still receives the original timing and the committed strike owns its reach.
    public sealed class LiveHandRest
    {
        Vector3 reference, position, velocity;
        long stamp = -1, began;
        float seenAt;
        bool quiet, ready;

        public void Reset() { stamp = -1; quiet = ready = false; }

        public void Observe(Vector3 shoulderRay, long captured, float now)
        {
            if (stamp == captured) return;
            long interval = captured - stamp;
            if (stamp < 0 || interval <= 0 || interval > 190 ||
                Vector3.Distance(shoulderRay, reference) > (quiet ? .044f : .034f))
            {
                began = captured;
                reference = shoulderRay;
                quiet = false;
            }
            else if (captured - began >= 105) quiet = true;
            stamp = captured;
            seenAt = now;
        }

        public Vector3 Sample(Vector3 target, float now, float dt, bool striking)
        {
            if (!ready || striking)
            {
                ready = true;
                position = target;
                velocity = Vector3.zero;
            }
            else if (dt > 0)
            {
                bool current = stamp >= 0 && now - seenAt < .22f;
                bool resting = current && quiet;
                float response = resting ? .13f : current ? .042f : .070f;
                position = Vector3.SmoothDamp(position, target, ref velocity, response,
                    resting ? .36f : 4.5f, dt);
            }
            return position;
        }
    }

    // A visible shoe can travel while its partner stays on the same patch. Anchor in
    // arena coordinates only after the projected sole has actually settled there.
    public sealed class LiveObservedFoot
    {
        Vector3 horizontal;
        bool ready, planted;
        public Vector3 Position { get; private set; }
        public float Contact { get; private set; }

        public void Reset() { ready = planted = false; Contact = 0; }

        public void Step(Vector3 target, float ground, float lift, bool still, float leg, float dt)
        {
            target.y = 0;
            if (!ready) { horizontal = target; ready = true; }
            float gap = Vector3.Distance(target, horizontal);
            if (!still || lift > .045f || gap > leg * .34f) planted = false;
            if (still && lift < .022f && gap < leg * .12f) planted = true;
            if (!planted)
                horizontal = Vector3.Lerp(horizontal, target, 1 - Mathf.Exp(-30f * dt));
            float height = still && lift < .095f ? 0 : lift;
            Position = horizontal + Vector3.up * (ground + height);
            Contact = 1 - Mathf.SmoothStep(0, 1, Mathf.InverseLerp(.012f, .063f, height));
        }
    }

    public sealed class LiveSolePin
    {
        Vector2 patch, recentPixel;
        Vector3 anchor;
        float missing;
        bool planted;
        public Vector3 Anchor => anchor;
        public float Weight { get; private set; }

        public void Reset() { planted = false; Weight = missing = 0; }

        // Preserve the final rendered ankle across changes of estimator. A short
        // dropout and a foot visibly leaving its patch are different events.
        public Vector3 Apply(Vector3 target, Vector3 lastAnkle, float floorAnkle,
            Vector2 pixel, bool seen, bool settled, bool lifted, float dt)
        {
            missing = seen ? 0 : missing + dt;
            if (planted)
            {
                // A standing player's ankle pixels drift as weight shifts over a shoe.
                // Release on a real departure, or on sustained travel beyond the footprint.
                float travel = Vector2.Distance(pixel, patch);
                float recentTravel = Vector2.Distance(pixel, recentPixel);
                bool leftPatch = seen && (travel > .048f || (travel > .023f && recentTravel > .016f));
                if (lifted || missing > .48f || leftPatch) planted = false;
                if (seen) recentPixel = Vector2.Lerp(recentPixel, pixel, 1 - Mathf.Exp(-3.5f * dt));
            }
            if (!planted && Weight < .02f && seen && settled && !lifted)
            {
                patch = recentPixel = pixel;
                anchor = lastAnkle;
                anchor.y = floorAnkle;
                planted = true;
            }
            Weight = Mathf.MoveTowards(Weight, planted ? 1 : 0, dt * (planted ? 18f : 14f));
            return Vector3.Lerp(target, anchor, Weight);
        }
    }

    // A stance is a contact at a fixed arena location. Motion of the pelvis
    // relative to that foot carries the character until a different foot takes load.
    public sealed class LiveStanceDrive
    {
        Vector3 startLeg, startHip, toeAnchor;
        bool planted;
        float settling, missing;
        public float Weight { get; private set; }
        public Vector3 Root { get; private set; }
        public Vector3 Toe => toeAnchor;

        public void Reset() { planted = false; Weight = settling = missing = 0; }

        public void Step(Vector3 hip, Vector3 pelvisFromFoot, Vector3 toe, bool available,
            bool settled, bool depart, float dt)
        {
            missing = available ? 0 : missing + dt;
            if (depart || missing > .10f) { planted = false; settling = 0; }
            else if (!planted)
            {
                settling = available && settled ? settling + dt : 0;
                if (settling >= .040f && Weight < .08f)
                {
                    planted = true;
                    startHip = hip;
                    startLeg = pelvisFromFoot;
                    toeAnchor = toe;
                }
            }
            if (available && planted)
                Root = startHip + Vector3.ProjectOnPlane(pelvisFromFoot - startLeg, Vector3.up);
            Weight = Mathf.MoveTowards(Weight, planted ? 1 : 0, dt * (planted ? 19f : 18f));
        }
    }

    public sealed class LiveLegPhrase
    {
        long previous = -1, roseAt, lowAt;
        float lastGap, firstThigh, lowGap;
        bool armed, used, confirming;
        public bool Returning { get; private set; }

        public void Reset() { previous = -1; armed = used = confirming = Returning = false; }

        // Inputs are relative to the pelvis and normalized by this leg's length.
        // A repeating packet, a high heel held in place or a common body rise
        // cannot supply the missing motion history.
        public LiveMove Observe(long stamp, float gap, float thighRise, Vector3 leg, float oppositeDown)
        {
            if (previous >= 0 && stamp <= previous+12) return LiveMove.None;
            bool continuous = previous >= 0 && stamp > previous && stamp-previous <= 210;
            if (!continuous)
            {
                // The rising leg had already been seen before it hid behind
                // the torso. Require a second *new* exposure after it returns.
                confirming = armed && !used && stamp > previous && stamp-previous <= 525 && gap > .42f;
                armed = confirming;
                used = false;
                roseAt = stamp;
                firstThigh = thighRise;
            }
            if (!continuous || gap <= lowGap || stamp-lowAt > 480)
            { lowGap = gap; lowAt = stamp; }
            if (gap < .19f) { used = armed = confirming = false; }
            if (continuous && !armed && !used && gap > .22f && (gap-lastGap > .075f || gap-lowGap > .13f))
            { armed = true; roseAt = stamp; }
            previous = stamp;
            lastGap = gap;
            if (!armed || stamp == roseAt) return LiveMove.None;
            if (stamp-roseAt > 475) { armed = false; return LiveMove.None; }
            bool directed = Mathf.Max(leg.x, leg.z) > .52f && thighRise > .22f && oppositeDown > .60f;
            if (gap < (directed ? .30f : .44f) || thighRise < .19f || oppositeDown < .49f ||
                leg.x*leg.x + leg.z*leg.z < .29f*.29f) return LiveMove.None;
            // A heel moving behind the pelvis is a chamber, including when
            // foreshortening makes it look like a long limb in the depth axis.
            bool lateral = leg.x > .31f && leg.x > .76f * Mathf.Max(.12f, leg.z);
            if (!lateral && leg.z < .32f) return LiveMove.None;
            Returning = confirming && thighRise < firstThigh - .035f;
            used = true;
            armed = confirming = false;
            return lateral ? LiveMove.SideKick : LiveMove.FrontKick;
        }
    }

    public static class LiveAnatomy
    {
        // Share arm elevation and forward reach with the shoulder girdle, in the rib cage's bind frame.
        public static Quaternion ClavicleSwing(Vector3 arm, Vector3 outward, Vector3 forward)
        {
            arm.Normalize();
            float elevation = Mathf.Asin(Mathf.Clamp(arm.y, -1, 1)) * Mathf.Rad2Deg;
            float reach = Mathf.Asin(Mathf.Clamp(Vector3.Dot(arm, forward), -1, 1)) * Mathf.Rad2Deg;
            var lift = Quaternion.AngleAxis(Mathf.Clamp(.25f * elevation, -10f, 25f), Vector3.Cross(outward, Vector3.up));
            var advance = Quaternion.AngleAxis(Mathf.Clamp(.25f * reach, 0, 15f), Vector3.Cross(outward, forward));
            return advance * lift;
        }

        public static float Heading(float previous, float measured, bool valid, float partner,
            bool partnerValid, float rate, float dt)
        {
            if (!valid) return previous;
            float change = Mathf.DeltaAngle(previous, measured);
            // A single reversed axis is common under occlusion. A second independently
            // measured body axis or a succession of small turns can carry a half turn.
            if (Mathf.Abs(change) > 82f && (!partnerValid || Mathf.Abs(Mathf.DeltaAngle(partner, measured)) > 40f))
                return previous;
            return previous + Mathf.Clamp(change, -rate * dt, rate * dt);
        }

        public static float LiftEvidence(float aboveOther, float ownLift, float shortening, float length)
        {
            if (length < .1f) return 0;
            float separation = Mathf.SmoothStep(0, 1, Mathf.InverseLerp(.045f, .105f, aboveOther / length));
            float bend = Mathf.SmoothStep(0, 1, Mathf.InverseLerp(.012f, .075f, shortening));
            return separation * bend * Mathf.Min(Mathf.Max(0, ownLift), aboveOther);
        }

        // Transport the sagittal knee plane with the hip. Even with a horizontal thigh
        // this yields a defined bend pole, unlike projecting body-forward onto itself.
        public static Vector3 HingePole(Vector3 line, Vector3 forward, Vector3 toe, Vector3 hint,
            Vector3 previous, float load, bool sideKick, float dt)
        {
            if (line.sqrMagnitude < .0001f) return forward;
            line.Normalize();
            var heading = Vector3.ProjectOnPlane(forward, Vector3.up).normalized;
            var toeHeading = Vector3.ProjectOnPlane(toe, Vector3.up);
            if (toeHeading.sqrMagnitude > .0001f)
                heading = Vector3.RotateTowards(heading, toeHeading.normalized, load * 12f * Mathf.Deg2Rad, 0);
            Vector3 neutral = Quaternion.FromToRotation(Vector3.down, line) * heading;
            Vector3 measured = Vector3.ProjectOnPlane(hint, line);
            float cone = Mathf.Lerp(sideKick ? 76f : 49f, 17f, load) * Mathf.Deg2Rad;
            // Interpolate about the hinge axis explicitly. A general antipodal
            // vector slerp can pick a plane through the shin and invert the knee.
            float Offset(Vector3 direction) => Mathf.Clamp(Vector3.SignedAngle(neutral, direction, line),
                -cone * Mathf.Rad2Deg, cone * Mathf.Rad2Deg);
            float desired = measured.sqrMagnitude < .0002f ? 0 : Offset(measured);
            Vector3 last = Vector3.ProjectOnPlane(previous, line);
            if (last.sqrMagnitude > .001f)
                desired = Mathf.MoveTowards(Offset(last), desired, Mathf.Lerp(12f, 6f, load) * Mathf.Rad2Deg * dt);
            return Quaternion.AngleAxis(desired, line) * neutral;
        }

        // Rotate the entire swing chain when the reconstructed thigh exceeds its
        // hip workspace. The knee angle and the two measured bone lengths survive.
        public static Quaternion LimitSwingHip(Vector3 end, Vector3 pole, Vector3 forward, Vector3 outward,
            float upper, float lower, bool sideKick)
        {
            float span = end.magnitude;
            if (span < .01f) return Quaternion.identity;
            Vector3 axis = end / span;
            float along = Mathf.Clamp((upper*upper + span*span - lower*lower) / (2*span), -upper, upper);
            var bend = Vector3.ProjectOnPlane(pole, axis).normalized;
            Vector3 thigh = (axis * along + bend * Mathf.Sqrt(Mathf.Max(0, upper*upper - along*along))).normalized;
            float lateral = Mathf.Asin(Mathf.Clamp(Vector3.Dot(thigh, outward), -1, 1)) * Mathf.Rad2Deg;
            float flex = Mathf.Atan2(Vector3.Dot(thigh, forward), -thigh.y) * Mathf.Rad2Deg;
            lateral = Mathf.Clamp(lateral, -23f, sideKick ? 86f : 73f) * Mathf.Deg2Rad;
            flex = Mathf.Clamp(flex, -34f, 122f) * Mathf.Deg2Rad;
            Vector3 bounded = Mathf.Cos(lateral) * (Vector3.down * Mathf.Cos(flex) + forward * Mathf.Sin(flex))
                + outward * Mathf.Sin(lateral);
            return Quaternion.FromToRotation(thigh, bounded);
        }

        // Subtract the two squared leg-length constraints. Their common
        // vertical change almost cancels, leaving the shift along the stance
        // that lets one knee extend while the other knee accepts weight.
        public static Vector3 ShiftBetweenFeet(Vector3 left, Vector3 right, float leftSpan, float rightSpan)
        {
            Vector3 direction = Vector3.ProjectOnPlane(left-right, Vector3.up);
            if (direction.sqrMagnitude < .009f) return Vector3.zero;
            float difference = leftSpan*leftSpan - left.sqrMagnitude - rightSpan*rightSpan + right.sqrMagnitude;
            return Vector3.ClampMagnitude(direction * (.5f * difference / direction.sqrMagnitude), .135f);
        }

        public static float HeightFromStance(Vector3 hip, Vector3 ankle, float span)
        {
            Vector3 flat = Vector3.ProjectOnPlane(hip - ankle, Vector3.up);
            return ankle.y + Mathf.Sqrt(Mathf.Max(0, span * span - flat.sqrMagnitude));
        }

        public static Vector3 LegTarget(Vector3 delta, Vector3 forward, Vector3 outward,
            float thigh, float shin, float ground, float crossed, float swing)
        {
            float length = thigh + shin;
            float x = Vector3.Dot(delta, outward), z = Vector3.Dot(delta, forward);
            // Workspace in the moving hip frame, with different envelopes for a loaded
            // foot, an observed crossed step and a freely moving leg.
            float inside = Mathf.Lerp(.10f, .40f, crossed);
            float contact = ground * (1 - swing);
            x = Mathf.Clamp(x, -length * Mathf.Lerp(.39f, inside, contact),
                length * Mathf.Lerp(.98f, .64f, contact));
            z = Mathf.Clamp(z, -length * Mathf.Lerp(.78f, .57f, contact),
                length * Mathf.Lerp(.98f, .70f, contact));
            var v = outward * x + forward * z + Vector3.up * Mathf.Clamp(delta.y, -length, length * .72f);
            float Span(float flexion) => Mathf.Sqrt(thigh * thigh + shin * shin +
                2 * thigh * shin * Mathf.Cos(flexion * Mathf.Deg2Rad));
            if (v.sqrMagnitude < 1e-7f) v = Vector3.down * .001f;
            return v.normalized * Mathf.Clamp(v.magnitude, Span(Mathf.Lerp(140f, 130f, contact)), Span(9f));
        }
    }
}
