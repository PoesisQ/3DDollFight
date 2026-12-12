using UnityEngine;

namespace AstraUnity
{
    // Camera timestamps describe movement. The local clock only ages the
    // last pose between exposures and detects a stalled receiver.
    public sealed class AstraGaitClock
    {
        double exposureMs = double.NaN, seconds;
        float arrival;
        bool started;
        public float SampleTime => (float)seconds;

        public void Reset()
        {
            started = false;
            seconds = 0;
            exposureMs = double.NaN;
        }

        public bool Discontinuous(double exposure, float local) => started &&
            (local - arrival > .5f || (double.IsFinite(exposureMs) && double.IsFinite(exposure) &&
             (exposure < exposureMs || exposure - exposureMs > 500)));

        public bool Advance(double exposure, float local)
        {
            if (started)
            {
                // Some legacy senders omit the timestamp and serialize zero every time.
                // A repeated timestamp on a timed stream is a held exposure.
                if (exposure > 0 && exposure == exposureMs) return false;
                double interval = double.IsFinite(exposure) && double.IsFinite(exposureMs) &&
                    (exposure > 0 || exposureMs > 0) ? (exposure - exposureMs) * .001 : local - arrival;
                seconds += System.Math.Max(0, interval);
            }
            started = true;
            exposureMs = exposure;
            arrival = local;
            return true;
        }

        public float AtRender(float local) => started ? SampleTime + Mathf.Max(0, local - arrival) : local;
    }

    // Flight requires a common take-off, not two independent "foot moving"
    // decisions. The camera's vertical offset cancels in the short comparison.
    public sealed class AstraTakeoff
    {
        struct Sample { public float t, hip, left, right; }
        readonly Sample[] history = new Sample[16];
        int count, next;
        float last, takeoffAt, fromLeft, fromRight;
        public bool Flying { get; private set; }

        public void Reset()
        {
            count = next = 0;
            Flying = false;
            last = float.NegativeInfinity;
        }

        public void Observe(bool measured, float hip, float left, float right, float length, float now,
            float floor = float.NaN)
        {
            if (!measured)
            {
                if (now - last > .12f) Reset();
                return;
            }
            if (now <= last) return;
            if (now - last > .20f) Reset();
            float low = Mathf.Min(left, right);
            bool landed = float.IsFinite(floor) ? low < floor + .055f * length :
                left - fromLeft < .025f * length || right - fromRight < .025f * length;
            if (Flying && (now - takeoffAt > .65f || landed))
            {
                Flying = false;
                count = next = 0;
            }
            if (!Flying && (!float.IsFinite(floor) || low > floor + .09f * length))
            {
                for (int i = 1; i <= count; i++)
                {
                    var sample = history[(next - i + history.Length) % history.Length];
                    float age = now - sample.t;
                    if (age > .24f) break;
                    float leftRise = left - sample.left, rightRise = right - sample.right;
                    // A kicking leg and the ankle of a planted shoe rolling
                    // onto its toe can both move up. Require a common early
                    // rise before lifting the supporting shoe from the arena.
                    float commonRise = Mathf.Min(leftRise, rightRise);
                    if (age < .05f || hip - sample.hip < .055f * length || commonRise < .065f * length ||
                        commonRise < .45f * Mathf.Max(leftRise, rightRise)) continue;
                    Flying = true;
                    takeoffAt = now;
                    fromLeft = sample.left; fromRight = sample.right;
                    break;
                }
            }
            history[next] = new Sample { t=now, hip=hip, left=left, right=right };
            next = (next + 1) % history.Length;
            count = Mathf.Min(count + 1, history.Length);
            last = now;
        }
    }

    // One noisy first pose is a poor ruler. Learn the scale only from a
    // tight cluster of complete chains and the floor from a settled foot.
    public sealed class AstraLegCalibration
    {
        readonly float[] lengths = new float[9], sorted = new float[9];
        int count, next;
        float lastLengthAt, lastFloorAt, quiet;
        Vector3 lastFloorFoot;

        public void Reset()
        {
            count = next = 0;
            lastLengthAt = lastFloorAt = float.NegativeInfinity;
            quiet = 0f;
        }

        public static float Chain(float thigh, float shin)
        {
            float sum = thigh + shin;
            return sum >= .35f && sum <= 1.4f && Mathf.Min(thigh, shin) > .62f * Mathf.Max(thigh, shin) ? sum : 0f;
        }

        public float RefineLength(float current, float left, float right, float now)
        {
            if (left <= 0 && right <= 0) return current;
            if (left > 0 && right > 0 && Mathf.Abs(left - right) > .20f * Mathf.Max(left, right)) return current;
            float dt = now - lastLengthAt;
            if (dt <= 0) return current;
            if (dt > .35f) count = next = 0;
            lastLengthAt = now;
            lengths[next] = left > 0 && right > 0 ? (left + right) * .5f : Mathf.Max(left, right);
            next = (next + 1) % lengths.Length;
            count = Mathf.Min(count + 1, lengths.Length);
            if (count < 5) return current;
            System.Array.Copy(lengths, sorted, count);
            System.Array.Sort(sorted, 0, count);
            float median = sorted[count / 2];
            if (sorted[3 * count / 4] - sorted[count / 4] > .07f * median) return current;
            return Mathf.MoveTowards(current, median, .32f * Mathf.Min(dt, .10f));
        }

        public float RefineFloor(float floor, Vector3 lowest, float rise, bool bothVisible, float now)
        {
            float dt = now - lastFloorAt;
            bool steady = dt > 0 && dt <= .16f && Vector3.Distance(lastFloorFoot, lowest) < .009f + .17f * dt;
            lastFloorAt = now;
            lastFloorFoot = lowest;
            quiet = steady ? quiet + dt : 0f;
            float error = lowest.y - floor;
            if (quiet < .12f || (error > 0 && (!bothVisible || rise > .055f || error > .13f))) return floor;
            return Mathf.MoveTowards(floor, lowest.y, dt * (error < -.09f ? .48f : .14f));
        }
    }

    // One anatomical foot, in metre-scale sensor space. Contacts are updated at
    // the packet cadence; repeated render samples cannot start or finish a step.
    public sealed class AstraFootTrack
    {
        public bool Seen { get; private set; }
        public bool Contact { get; private set; }
        public bool KneeSeen { get; private set; }
        public bool HasSwingChain { get; private set; }
        public bool HasMeasuredSwing { get; private set; }
        public Vector3 ObservedAnkle { get; private set; }
        public Vector3 RelativeAnkle { get; private set; }
        public Vector3 RelativeKnee { get; private set; }
        public Vector3 KneeEndpoint { get; private set; }
        public Vector3 RetractionEndpoint { get; private set; }
        public float KneeLift { get; private set; }
        public Vector3 Travel { get; private set; }
        public float LastSeen { get; private set; }
        public float Clearance { get; private set; }

        Vector3 home, plant, previous, candidate, supportKnee, supportShin, supportThigh, recentThigh;
        float candidateAt, releaseTime, settleTime;
        float kneeAt, kneeEvidence, previousKneeSpeed, recentThighAt, retractionAt, measuredReturnAt;
        bool pending, pendingRange, haveKnee, haveSupportKnee, lastPairValid;

        public void Reset()
        {
            Seen = KneeSeen = HasSwingChain = HasMeasuredSwing = haveKnee = haveSupportKnee = pending = pendingRange = lastPairValid = false;
            previousKneeSpeed = 0f;
            Contact = true;
            LastSeen = float.NegativeInfinity;
            Clearance = releaseTime = settleTime = KneeLift = kneeEvidence = 0;
            kneeAt = recentThighAt = retractionAt = measuredReturnAt = float.NegativeInfinity;
            Travel = Vector3.zero;
        }

        public void Observe(Vector3 hip, Vector3 knee, Vector3 ankle, bool kneeStrong,
            bool ankleStrong, float length, float ground, float now, bool rgbSupport = false,
            bool measuredSupport = false, bool measuredFlight = false, bool registeredRange = false)
        {
            float gap = now - LastSeen;
            if (Seen && gap <= 0) return;
            Vector3 endpoint = ankle - hip;
            Vector3 upper = knee - hip;
            float reach = endpoint.magnitude;
            float thigh = upper.magnitude, shin = Vector3.Distance(knee, ankle);
            bool observedThigh = kneeStrong && thigh > .29f * length && thigh < .74f * length;
            bool credibleKnee = observedThigh && shin > .25f * length && shin < .73f * length;
            float thighGap = now - recentThighAt;
            Vector3 previousThigh = recentThigh;
            if (observedThigh)
            {
                recentThigh = upper;
                recentThighAt = now;
            }
            bool previousChain = lastPairValid;
            KneeSeen = false;
            if (observedThigh && haveSupportKnee)
            {
                float dt = now - kneeAt;
                kneeAt = now;
                Vector3 movement = knee - supportKnee;
                float horizontal = Vector3.ProjectOnPlane(movement, Vector3.up).magnitude;
                bool rising = movement.y > .028f * length && (movement.y > .065f * length || horizontal > .035f * length);
                kneeEvidence = rising ? (dt > .20f ? 0f : kneeEvidence + Mathf.Clamp(dt, 0, .09f)) : 0f;
                KneeLift = Mathf.Clamp(movement.y, 0f, .18f * length);
                Vector3 shinDirection = Vector3.Lerp(supportShin.normalized, Vector3.down,
                    Mathf.InverseLerp(.15f, .42f, gap)).normalized;
                if (shinDirection.sqrMagnitude < .5f) shinDirection = Vector3.down;
                KneeEndpoint = knee - hip + shinDirection * supportShin.magnitude;
            }
            else kneeEvidence = 0f;
            bool measuredSegments = credibleKnee && haveSupportKnee &&
                Mathf.Abs(thigh - supportThigh.magnitude) < .09f * length &&
                Mathf.Abs(shin - supportShin.magnitude) < .105f * length;
            // The ankle often disappears on retraction. A reliable thigh
            // returning below the accepted peak can lower the display target,
            // but without a shoe sample it cannot place a foot or score a hit.
            if (HasMeasuredSwing && gap <= .24f && observedThigh && (!ankleStrong || !measuredSegments) &&
                Mathf.Abs(thigh - supportThigh.magnitude) < .09f * length &&
                RelativeKnee.y - upper.y > .14f * length)
            {
                RetractionEndpoint = upper + Vector3.down * supportShin.magnitude;
                retractionAt = now;
            }
            if (!ankleStrong)
            {
                // Intermediate SDK packets carry no new shoe exposure. Keep a
                // pending registered surface only until a second exposure is due.
                if (!pendingRange || now - candidateAt >= .16f) pending = false;
                if (gap > .16f) releaseTime = settleTime = 0;
                return;
            }
            if (reach < .17f * length || reach > 1.18f * length)
            {
                pending = false;
                releaseTime = settleTime = 0;
                return;
            }

            // From a loaded, quiet leg, a half-metre ankle displacement with
            // the hip and knee still in place is not a take-off. Repeated SDK
            // packets at that single point do not provide a motion trajectory.
            float step = Vector3.Distance(ObservedAnkle, endpoint);
            float height = ankle.y - ground;
            // Keep the thigh observed during an ankle dropout. The shoe can
            // return in the middle of an extension, many centimetres away
            // from its last reliable position and still moving in the next frame.
            bool resumedSwing = measuredSupport && measuredSegments && Seen && gap <= .34f &&
                height > .04f * length && thighGap > .008f && thighGap <= .12f &&
                previousThigh.y - supportThigh.y > .065f * length &&
                upper.y - supportThigh.y > .10f * length &&
                upper.y - previousThigh.y > -.035f * length &&
                Vector3.Angle(previousThigh, upper) < 12f + 800f * thighGap &&
                step > .085f * length;
            bool plantedJump = Seen && Contact && step > .28f * length &&
                (!kneeStrong || (haveKnee && Vector3.Distance(knee - hip, RelativeKnee) < .065f * length));
            bool rangeDeparture = plantedJump && registeredRange && credibleKnee && measuredSupport;
            if (plantedJump && gap < .40f && !rangeDeparture && !resumedSwing)
            {
                // A matching SDK-only packet between colour exposures neither
                // confirms nor cancels the first independently observed shoe.
                if (!pendingRange || now - candidateAt >= .16f ||
                    Vector3.Distance(candidate, endpoint) >= .13f * length) pending = false;
                releaseTime = settleTime = 0;
                return;
            }
            // A high-confidence ankle can jump up to the knee. Only accept a
            // fast excursion if the body proportions and the next sample agree.
            // The rate limit belongs to the display. Its lag is not part of
            // the distance travelled between two sensor observations.
            bool suspect = rangeDeparture || Seen && ((kneeStrong && !credibleKnee && step > .10f * length) ||
                step > (.055f + 3.7f * Mathf.Min(gap, .10f)) * length);
            // During a fast RGB kick return, depth can still wobble while the
            // knee and ankle are visibly descending together. A known shin
            // returning close to the floor corroborates that ankle sample.
            bool landing = rgbSupport && !Contact && gap <= .30f && credibleKnee && haveSupportKnee &&
                Mathf.Abs(ankle.y - ground) < .18f * length && RelativeAnkle.y - endpoint.y > .12f * length &&
                RelativeKnee.y - (knee.y - hip.y) > .08f * length &&
                Mathf.Abs(shin - supportShin.magnitude) < .20f * supportShin.magnitude &&
                Vector3.ProjectOnPlane(endpoint - RelativeAnkle, Vector3.up).magnitude < .50f * length;
            bool measuredReturn = HasMeasuredSwing && measuredSupport && measuredSegments && gap <= .24f &&
                Mathf.Abs(height) < .24f * length && ObservedAnkle.y - endpoint.y > .11f * length &&
                RelativeKnee.y - upper.y > .08f * length &&
                Vector3.ProjectOnPlane(endpoint - ObservedAnkle, Vector3.up).magnitude < .90f * length;
            // At colour cadence a real swing can cross the stationary-point
            // confirmation radius between exposures. Check the movement of both
            // joints against their last accepted observation in the hip frame.
            bool movingChain = false;
            bool corroborated = rgbSupport || measuredSupport || measuredFlight;
            if (suspect && corroborated && !Contact && previousChain && credibleKnee && gap <= .16f &&
                Mathf.Min(Clearance, ankle.y - ground) > .08f * length)
            {
                Vector3 lower = ankle - knee;
                Vector3 previousShin = ObservedAnkle - RelativeKnee;
                Vector3 ankleStep = endpoint - ObservedAnkle;
                // A retracting foot can cross the body in one colour frame
                // while each segment turns less than a quarter revolution.
                float maxTurn = Mathf.Min(90f, 10f + 960f * gap);
                movingChain = Vector3.Dot(upper - RelativeKnee, ankleStep) >= .18f * ankleStep.sqrMagnitude &&
                    Vector3.Angle(RelativeKnee, upper) <= maxTurn && Vector3.Angle(previousShin, lower) <= maxTurn &&
                    Mathf.Abs(thigh - RelativeKnee.magnitude) < .12f * length &&
                    Mathf.Abs(shin - previousShin.magnitude) < .12f * length;
            }
            // In an optical front or side kick the thigh decelerates while the shin
            // unfolds. Requiring both endpoints to travel together discards the apex.
            // Measured segment lengths, bend plane and support corroborate this rotation.
            bool hingedSwing = suspect && measuredSupport && previousChain && credibleKnee && gap <= .18f &&
                (!Contact || (knee - hip).y - RelativeKnee.y > .075f * length) &&
                MeasuredSwing(hip, knee, ankle, length, gap);
            // Both metric leg chains and the pelvis established flight before either
            // foot was filtered. A rotating leg can then be corroborated by its own
            // moving knee and stable segment lengths without a planted opposite foot.
            bool flyingChain = measuredFlight && previousChain && credibleKnee &&
                Vector3.Distance(knee - hip, RelativeKnee) > .018f * length &&
                Mathf.Abs(thigh - RelativeKnee.magnitude) < .055f * length &&
                Mathf.Abs(shin - (ObservedAnkle - RelativeKnee).magnitude) < .065f * length;
            if (suspect && !landing && !measuredReturn && !movingChain && !hingedSwing && !flyingChain && !resumedSwing)
            {
                bool confirmed = pending && (!rangeDeparture || pendingRange) && now - candidateAt < .16f &&
                    Vector3.Distance(candidate, endpoint) < .13f * length && (!kneeStrong || credibleKnee);
                candidate = endpoint;
                candidateAt = now;
                pendingRange = registeredRange;
                if (!confirmed) { pending = true; return; }
            }
            pending = false;
            previousKneeSpeed = previousChain && credibleKnee && gap <= .18f
                ? Vector3.Distance(knee - hip, RelativeKnee) / gap : 0f;
            lastPairValid = credibleKnee;
            KneeSeen = credibleKnee;
            if (credibleKnee) { RelativeKnee = knee - hip; haveKnee = true; }
            Vector3 flat = Vector3.ProjectOnPlane(ankle, Vector3.up);
            Clearance = Mathf.Max(0f, ankle.y - ground);
            if (!Seen || gap > .40f)
            {
                // An unobserved step has no measured departure or landing.
                // Start a new support patch without banking that distance.
                home = flat - Travel;
                plant = previous = flat;
                Contact = Clearance < .07f * length;
                RelativeAnkle = endpoint;
                releaseTime = settleTime = 0f;
                Seen = true;
            }
            else
            {
                float dt = Mathf.Min(gap, .09f);
                float distance = Vector3.Distance(flat, plant);
                float speed = Vector3.Distance(flat, previous) / Mathf.Max(gap, .01f);
                if (Contact)
                {
                    bool takingOff = Clearance > .065f * length || distance > .085f * length;
                    releaseTime = takingOff ? releaseTime + dt : 0f;
                    if (releaseTime >= .045f || resumedSwing) { Contact = false; settleTime = 0; }
                }
                else
                {
                    bool grounded = Clearance < .05f * length && speed < .5f * length;
                    settleTime = grounded ? settleTime + dt : 0f;
                    if (settleTime >= .075f) { Contact = true; plant = flat; releaseTime = 0; }
                }
                // A low travelling shoe already contributes to a step. A high
                // kick alone cannot translate the player across the arena.
                Vector3 progress = Contact || resumedSwing || HasMeasuredSwing ? plant : Vector3.Lerp(flat, plant,
                    Mathf.InverseLerp(.10f * length, .24f * length, Clearance));
                Travel = progress - home;
                RelativeAnkle = Vector3.MoveTowards(RelativeAnkle, endpoint, 5.5f * length * dt);
                previous = flat;
            }
            LastSeen = now;
            ObservedAnkle = endpoint;
            retractionAt = float.NegativeInfinity;
            if (measuredReturn)
                measuredReturnAt = now;
            else if (Contact || Clearance > .24f * length)
                measuredReturnAt = float.NegativeInfinity;
            HasMeasuredSwing = measuredSupport && !registeredRange && measuredSegments && !Contact &&
                Clearance > .04f * length && upper.y - supportThigh.y > .10f * length &&
                (resumedSwing || hingedSwing || (HasMeasuredSwing && gap <= .24f));
            HasSwingChain = HasMeasuredSwing || (corroborated && credibleKnee && !Contact && Clearance > .07f * length);
            if (credibleKnee && Contact && Clearance < .035f * length)
            {
                // Store a measured loaded chain. A visible knee may briefly
                // carry its shin through the frame edge, but cannot score a
                // kick or contribute an unobserved foot placement.
                supportKnee = knee;
                supportShin = ankle - knee;
                supportThigh = upper;
                haveSupportKnee = true;
                kneeAt = now;
                kneeEvidence = 0f;
            }
        }

        public bool Fresh(float now) => Seen && now - LastSeen <= .16f;
        public bool HasKneeRetraction(float now) => now - retractionAt <= .11f;
        public bool HasMeasuredReturn(float now) => !Contact && now - measuredReturnAt <= .12f;

        bool MeasuredSwing(Vector3 hip, Vector3 knee, Vector3 ankle, float length, float gap)
        {
            Vector3 upper = knee - hip, lower = ankle - knee;
            Vector3 oldLower = ObservedAnkle - RelativeKnee;
            float kneeStep = Vector3.Distance(upper, RelativeKnee);
            if (kneeStep < .018f * length || Mathf.Max(kneeStep / gap, previousKneeSpeed) < .55f * length ||
                Mathf.Abs(upper.magnitude - RelativeKnee.magnitude) > .055f * length ||
                Mathf.Abs(lower.magnitude - oldLower.magnitude) > .065f * length ||
                Vector3.Angle(upper, RelativeKnee) > Mathf.Min(90f, 12f + 1000f * gap) ||
                Vector3.Angle(lower, oldLower) > Mathf.Min(130f, 12f + 1450f * gap)) return false;
            Vector3 oldPlane = Vector3.Cross(RelativeKnee.normalized, oldLower.normalized);
            Vector3 newPlane = Vector3.Cross(upper.normalized, lower.normalized);
            return Mathf.Min(oldPlane.magnitude, newPlane.magnitude) < .18f ||
                Vector3.Dot(oldPlane.normalized, newPlane.normalized) > .35f;
        }

        // Each observed segment supplies a direction, each avatar bone its
        // own length. A shortened monocular shin should not bend a straight leg.
        public Vector3 SwingOffset(float upperLength, float lowerLength) =>
            RelativeKnee.normalized * upperLength + (ObservedAnkle - RelativeKnee).normalized * lowerLength;
        public bool KneeSwing(float now) => kneeEvidence >= .035f && now - kneeAt < .12f;

        // A 12 Hz colour track can miss one ankle exposure and reject the
        // first returning sample. Retain its last airborne pose only while the
        // same knee stays raised and the opposite foot is seen at floor level.
        public bool HoldRgbSwing(float now, float length, AstraFootTrack other) =>
            Seen && !Contact && now - LastSeen <= .30f && Clearance > .065f * length &&
            KneeSwing(now) && KneeLift > .04f * length && other.Fresh(now) && other.Clearance < .05f * length;

        public void RecenterTravel()
        {
            // During a low step progress can lie between the plant and the current
            // shoe. Move the origin to that exact progress without changing contact.
            home += Travel;
            Travel = Vector3.zero;
        }

        public void AdoptTravel(Vector3 displacement)
        {
            home = plant - displacement;
            Travel = displacement;
        }

        public static Vector2 StationTarget(Vector2 hip, Vector2 feet, float length)
        {
            // Shifting one foot into a kick is not travel. Conversely a lean
            // above two stationary shoes cannot advance the fighter either.
            float Follow(float pelvis, float feetShift)
            {
                float support = Mathf.Max(0f, feetShift * Mathf.Sign(pelvis));
                float lead = .08f * length * Mathf.InverseLerp(.025f * length, .12f * length, support);
                return Mathf.Sign(pelvis) * Mathf.Min(Mathf.Abs(pelvis), support + lead);
            }
            return new Vector2(Follow(hip.x, feet.x), Follow(hip.y, feet.y));
        }
    }
}
