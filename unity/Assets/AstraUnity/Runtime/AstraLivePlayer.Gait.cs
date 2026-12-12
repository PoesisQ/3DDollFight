using UnityEngine;

namespace AstraUnity
{
    public sealed partial class AstraLivePlayer
    {
        sealed class GaitFoot
        {
            public readonly AstraFootTrack track = new AstraFootTrack();
            public Vector3 restOffset, anchor, target, pole, swingFrom, stationHip;
            public Quaternion shoeRotation;
            public float soleOffset, swingAt;
            public bool pinned, posed, wasFresh, ankleMeasured;
        }

        readonly GaitFoot[] gaitFeet = { new GaitFoot(), new GaitFoot() };
        readonly AstraLegCalibration gaitCalibration = new AstraLegCalibration();
        readonly AstraTakeoff takeoff = new AstraTakeoff();
        readonly AstraGaitClock gaitClock = new AstraGaitClock();
        SkeletonFrame gaitFrame;
        SkeletonBody gaitInputBody;
        AstraSkeletonReceiver gaitReceiver;
        Vector3 gaitOrigin, stationOrigin;
        Vector3 swingTorsoUp;
        float swingTorsoWeight, airborneTorsoWeight, lastMeasuredFlight;
        Vector2 gaitBase;
        float sourceFloor, lastGaitAt, lastFootAt, pelvisRise, relativeHipY;
        int supportSide;
        bool floorKnown, haveMetricRoot, gaitReady;

        static bool IsObservedLegJoint(SkeletonJoint joint, bool rgb, SkeletonImageSize grid = null)
        {
            if (joint == null || joint.status == 0 || joint.position.z < 200 || joint.position.z > 8000) return false;
            // RGB recovery omits low-visibility/out-of-frame image landmarks.
            // Its status 1 marks an observed pixel with model-derived depth;
            // original Astra status 1 is only a tracker hypothesis.
            // No SDK depth pixel exists in an RGB recovery packet. Unity's
            // inline JSON serialization may materialize that omitted object
            // as an empty DepthPixel, which says nothing about the RGB field.
            if (rgb) return true;
            if (joint.status != 2) return false;
            var pixel = joint.depth;
            if (pixel != null && pixel.ok) return pixel.x >= 0 && pixel.x < 640 && pixel.y >= 0 && pixel.y < 480;
            // Legacy, Gemini and some simulated senders have no native depth
            // pixel. Their screen coordinate has meaning only in its own grid.
            pixel = joint.screen;
            if (pixel != null && pixel.ok && grid != null && grid.width > 0 && grid.height > 0)
                return pixel.x >= 0 && pixel.x < grid.width && pixel.y >= 0 && pixel.y < grid.height;
            return true;
        }

        void BindGait()
        {
            var bones = actor.Bones;
            var soles = Soles();
            soles?.Refresh();
            for (int i = 0; i < 2; i++)
            {
                var foot = gaitFeet[i];
                int hip = 11 + i * 4;
                foot.restOffset = bones[hip + 2].position - bones[hip].position;
                float sole = soles?.SoleHeightCached(i) ?? FloorHeight();
                foot.soleOffset = Mathf.Clamp(bones[hip + 2].position.y - sole, 0f, .35f);
                foot.shoeRotation = bones[hip + 2].rotation;
            }
            RebaseGait(sensorHip, Vector2.zero);
            gaitReady = true;
        }

        void RebaseGait(Vector3 hip, Vector2 station, bool resetModel = true, bool keepFloor = false)
        {
            gaitOrigin = stationOrigin = hip;
            gaitBase = StationStep = station;
            gaitFrame = null;
            gaitInputBody = null;
            gaitReceiver = null;
            gaitClock.Reset();
            lastGaitAt = lastFootAt = float.NegativeInfinity;
            gaitCalibration.Reset();
            takeoff.Reset();
            pelvisRise = 0f;
            relativeHipY = 0f;
            swingTorsoWeight = 0f;
            airborneTorsoWeight = 0f;
            lastMeasuredFlight = float.NegativeInfinity;
            supportSide = 0;
            if (!keepFloor) floorKnown = false;
            foreach (var foot in gaitFeet)
            {
                foot.track.Reset();
                foot.pinned = foot.wasFresh = foot.ankleMeasured = false;
                if (resetModel) { foot.posed = false; foot.pole = Vector3.zero; }
            }
        }

        bool SameGaitSource(SkeletonFrame frame, SkeletonBody raw) => gaitFrame != null && raw != null &&
            gaitReceiver == receiver && frame?.session == gaitFrame.session &&
            raw.id == gaitInputBody.id && raw.rgbRecovered == gaitInputBody.rgbRecovered;

        void RecenterGait(Vector3 hip, SkeletonFrame frame, SkeletonBody raw, float localTime)
        {
            if (!haveMetricRoot || !floorKnown || !SameGaitSource(frame, raw) ||
                frame.session != calibratedSession || raw.id != CalibratedBodyId || !raw.IsTracked ||
                raw.Joint(JointType.BaseSpine)?.status != 2 || (raw.rgbRecovered && !raw.rootDepthMeasured) ||
                gaitClock.Discontinuous(receiver.BodyExposureMs, localTime) || gaitClock.AtRender(localTime) - lastFootAt > .40f)
            {
                RebaseGait(hip, Vector2.zero);
                return;
            }
            stationOrigin = hip;
            gaitBase = StationStep = Vector2.zero;
            foreach (var foot in gaitFeet)
            {
                foot.track.RecenterTravel();
                foot.pinned = foot.posed = foot.wasFresh = false;
                foot.pole = Vector3.zero;
            }
        }

        void ObserveGait(SkeletonFrame frame, float arrival)
        {
            if (!gaitReady || frame == gaitFrame || frame?.bodies == null || frame.bodies.Length == 0) return;
            var raw = frame.bodies[0];
            if (raw.id != CalibratedBodyId || (raw.rgbRecovered && raw == gaitInputBody)) return;
            var body = PeekOrientedBody(raw);
            var root = body.Joint(JointType.BaseSpine);
            if (root == null || root.status == 0) return;
            var hip = receiver.ToWorldPosition(root.position);
            bool metric = !raw.rgbRecovered || raw.rootDepthMeasured;
            double exposure = receiver.BodyExposureMs;
            bool sameSource = SameGaitSource(frame, raw);
            if (gaitInputBody != null && (metric != haveMetricRoot || !sameSource || gaitClock.Discontinuous(exposure, arrival)))
            {
                if (metric && !haveMetricRoot)
                    sensorHip.y = hip.y - (liveHip.y - baseHip.y) / Mathf.Max(.01f, legScale);
                RebaseGait(hip, StationStep, false, sameSource && metric && haveMetricRoot);
            }
            haveMetricRoot = metric;
            gaitFrame = frame;
            gaitInputBody = raw;
            gaitReceiver = receiver;
            if (!gaitClock.Advance(exposure, arrival)) return;
            float now = lastGaitAt = gaitClock.SampleTime;
            pelvisRise = metric ? hip.y - gaitOrigin.y : 0f;
            // A monocular estimate may keep its relative joint angles during
            // a depth outage. Its guessed root must never create arena travel.
            Vector3 correction = metric ? Vector3.zero : gaitOrigin - hip;
            float length = SensorPose.legLength;
            Vector3 lowFoot = Vector3.zero;
            Vector2 measuredFloorY = new Vector2(float.NaN, float.NaN);
            Vector2 ankleY = Vector2.zero;
            int candidates = 0;
            float leftLength = 0, rightLength = 0;
            for (int i = 0; i < 2; i++)
            {
                var limb = limbs[2 + i];
                var ankle = body.Joint(limb.end);
                if (!IsObservedLegJoint(ankle, raw.rgbRecovered, frame.screen)) continue;
                var position = receiver.ToWorldPosition(ankle.position);
                ankleY[i] = position.y;
                if (hip.y - position.y > .55f * length && hip.y - position.y < 1.45f * length)
                {
                    measuredFloorY[i] = position.y;
                    if (candidates == 0 || position.y < lowFoot.y) lowFoot = position;
                    candidates++;
                }
                var knee = body.Joint(limb.middle);
                var start = body.Joint(limb.start);
                if (metric && IsObservedLegJoint(knee, false, frame.screen) && IsObservedLegJoint(start, false, frame.screen) && ankle.status == 2)
                {
                    float measure = AstraLegCalibration.Chain(.001f * Vector3.Distance(start.position, knee.position),
                        .001f * Vector3.Distance(knee.position, ankle.position));
                    if (i == 0) leftLength = measure; else rightLength = measure;
                }
            }
            length = gaitCalibration.RefineLength(length, leftLength, rightLength, now);
            SensorPose.legLength = length;
            legScale = .5f * (limbs[2].upperLength + limbs[2].lowerLength + limbs[3].upperLength + limbs[3].lowerLength) / length;
            if (candidates > 0)
            {
                if (!floorKnown) { sourceFloor = lowFoot.y + correction.y; floorKnown = true; }
                else if (metric) sourceFloor = gaitCalibration.RefineFloor(sourceFloor, lowFoot, pelvisRise, candidates == 2, now);
                if (!metric)
                {
                    correction.y = sourceFloor - lowFoot.y;
                    relativeHipY = Mathf.Clamp(hip.y + correction.y - gaitOrigin.y, -.65f * length, .22f * length);
                }
            }
            Vector3 travel = Vector3.zero;
            int knownFeet = 0;
            bool freshFoot = false;
            // Flight is a whole-body observation. Waiting for each foot's supported
            // swing filter here prevents either foot from leaving the floor in a jump.
            bool bothMeasured = floorKnown && metric && root.status == 2 &&
                Mathf.Abs(leftLength - length) < .12f * length && Mathf.Abs(rightLength - length) < .12f * length;
            takeoff.Observe(bothMeasured, hip.y, ankleY.x, ankleY.y, length, now, sourceFloor);
            for (int i = 0; i < 2; i++)
            {
                var limb = limbs[i + 2];
                var start = body.Joint(limb.start);
                var knee = body.Joint(limb.middle);
                var ankle = body.Joint(limb.end);
                var track = gaitFeet[i].track;
                bool known = track.Seen;
                if (floorKnown && start != null && start.status > 0)
                {
                    bool estimatedLeg = raw.rgbRecovered &&
                        (start.status < 2 || knee?.status != 2 || ankle?.status != 2);
                    float supportGap = Mathf.Abs(measuredFloorY[1-i] + correction.y - sourceFloor);
                    var oppositeAnkle = body.Joint(limbs[3-i].end);
                    bool measuredSupport = !estimatedLeg && start.status == 2 && knee?.status == 2 &&
                        ankle?.status == 2 && IsObservedLegJoint(oppositeAnkle, false, frame.screen);
                    // Raising the heel while kicking lifts the support ankle
                    // above its standing height. Keep corroborating a chain
                    // when the opposite foot is still the low, extended leg.
                    float supportLength = i == 0 ? rightLength : leftLength;
                    float separation = ankleY[i] - measuredFloorY[1-i];
                    bool continuingHighSwing = track.HasMeasuredSwing && track.Fresh(now) &&
                        supportGap < .36f * length && separation > .38f * length;
                    bool lowerSupport = Mathf.Abs(supportLength - length) < .14f * length &&
                        (continuingHighSwing || (supportGap < .32f * length &&
                            (track.HasMeasuredSwing || separation > .18f * length)));
                    track.Observe(receiver.ToWorldPosition(start.position) + correction,
                        knee != null ? receiver.ToWorldPosition(knee.position) + correction : Vector3.zero,
                        ankle != null ? receiver.ToWorldPosition(ankle.position) + correction : Vector3.zero,
                        IsObservedLegJoint(knee, raw.rgbRecovered, frame.screen),
                        IsObservedLegJoint(ankle, raw.rgbRecovered, frame.screen), length, sourceFloor, now,
                        supportGap < .05f * length && estimatedLeg,
                        measuredSupport && (supportGap < .10f * length || lowerSupport),
                        bothMeasured && takeoff.Flying, ankle?.rangeVerified == true);
                    if (track.LastSeen == now)
                    {
                        gaitFeet[i].stationHip = ToStation(receiver.ToWorldPosition(start.position) - hip);
                        gaitFeet[i].ankleMeasured = IsObservedLegJoint(ankle, false, frame.screen);
                    }
                }
                if (!track.Seen) continue;
                var other = gaitFeet[1-i].track;
                if (!known && other.Seen) track.AdoptTravel(other.Travel);
                // Keep the last committed placement when one foot disappears,
                // so losing an ankle cannot change the origin of the stance.
                knownFeet++;
                travel += track.Travel;
                freshFoot |= track.Fresh(now);
            }
            ObserveSwingTorso(body, now, length, bothMeasured && takeoff.Flying);
            if (!freshFoot || knownFeet == 0) return;
            if (float.IsFinite(lastFootAt) && now - lastFootAt > .40f)
            {
                RebaseGait(hip, StationStep, false, metric);
                return;
            }
            lastFootAt = now;
            if (!metric) return;
            var pelvis = ToStation(hip - stationOrigin);
            var baseOfSupport = ToStation(travel / knownFeet);
            StationStep = gaitBase + AstraFootTrack.StationTarget(new Vector2(pelvis.x, pelvis.z),
                new Vector2(baseOfSupport.x, baseOfSupport.z), length);
        }

        void ObserveSwingTorso(SkeletonBody body, float now, float length, bool measuredFlight)
        {
            swingTorsoWeight = 0f;
            var left = gaitFeet[0].track;
            var right = gaitFeet[1].track;
            var swing = left.Clearance > right.Clearance ? left : right;
            var support = swing == left ? right : left;
            if (measuredFlight && left.LastSeen == now && right.LastSeen == now) lastMeasuredFlight = now;
            airborneTorsoWeight = 1f - Mathf.InverseLerp(.04f, .20f, now - lastMeasuredFlight);
            bool supported = !takeoff.Flying && swing.HasSwingChain && swing.LastSeen == now &&
                support.Fresh(now) && support.Clearance <= .10f * length;
            if (!supported && airborneTorsoWeight <= 0f) return;
            var ls = body.Joint(JointType.LeftShoulder);
            var rs = body.Joint(JointType.RightShoulder);
            var lh = body.Joint(JointType.LeftHip);
            var rh = body.Joint(JointType.RightHip);
            int status = body.rgbRecovered && airborneTorsoWeight <= 0f ? 1 : 2;
            if (ls == null || rs == null || lh == null || rh == null ||
                ls.status < status || rs.status < status || lh.status < status || rh.status < status) return;
            var shoulders = receiver.ToWorldPosition(.5f * (ls.position + rs.position));
            var hips = receiver.ToWorldPosition(.5f * (lh.position + rh.position));
            var spine = MapSensorOffset(shoulders - hips);
            if (spine.magnitude < .20f || spine.magnitude > .80f ||
                (airborneTorsoWeight <= 0f && spine.y < .12f)) return;
            swingTorsoUp = spine.normalized;
            float liftWeight = supported ? Mathf.InverseLerp(.12f, .42f, (swing.Clearance - support.Clearance) / length) : 0f;
            swingTorsoWeight = Mathf.Max(liftWeight, airborneTorsoWeight);
        }

        void FitSwingTorso(float now)
        {
            if (swingTorsoWeight <= 0f || gaitClock.AtRender(now) - lastGaitAt > .16f) return;
            var axis = liveBones[5].position + liveBones[8].position - liveBones[11].position - liveBones[15].position;
            var target = liveFacing * swingTorsoUp;
            if (airborneTorsoWeight <= 0f && Vector3.Dot(axis.normalized, target) < .6f) return;
            // Fit the measured whole-spine lean on the avatar's own proportions.
            // Rotating the common parent preserves the player's hip-to-shoulder twist.
            var tilt = Quaternion.FromToRotation(axis, target);
            // In confirmed metric flight there is no upright support constraint.
            // Let the four observed torso points carry the lean through landing.
            float maxTilt = Mathf.Lerp(24f, 180f, airborneTorsoWeight);
            liveBones[0].rotation = Quaternion.Slerp(Quaternion.identity,
                Quaternion.RotateTowards(Quaternion.identity, tilt, maxTilt), swingTorsoWeight) * liveBones[0].rotation;
        }

        void PrepareGaitPose(float renderTime, float dt)
        {
            float now = gaitClock.AtRender(renderTime);
            var bones = actor.Bones;
            float floor = FloorHeight();
            var left = gaitFeet[0].track;
            var right = gaitFeet[1].track;
            bool leftSwing = left.Fresh(now) ? !left.Contact : left.KneeSwing(now);
            bool rightSwing = right.Fresh(now) ? !right.Contact : right.KneeSwing(now);
            int nextSupport = supportSide;
            if (leftSwing != rightSwing) nextSupport = leftSwing ? 1 : 0;
            else if (Mathf.Abs(left.Clearance - right.Clearance) > .035f * SensorPose.legLength)
                nextSupport = left.Clearance < right.Clearance ? 0 : 1;
            var landing = gaitFeet[nextSupport];
            var swing = gaitFeet[1-nextSupport].track;
            bool measuredLanding = landing.track.Fresh(now) && swing.Fresh(now) &&
                landing.track.Clearance < .075f * SensorPose.legLength &&
                swing.Clearance - landing.track.Clearance > .14f * SensorPose.legLength;
            // Allow an established measured high swing to select its low,
            // measured support even when the raw heel is above the floor.
            bool measuredSupport = swing.HasMeasuredSwing && !landing.track.HasMeasuredSwing &&
                swing.Fresh(now) && landing.track.Fresh(now) && landing.track.KneeSeen && landing.ankleMeasured &&
                landing.track.Clearance < .36f * SensorPose.legLength &&
                swing.Clearance - landing.track.Clearance > .38f * SensorPose.legLength;
            if (takeoff.Flying || measuredLanding || measuredSupport ||
                !landing.posed || landing.target.y - floor - landing.soleOffset < .035f * legScale)
                supportSide = nextSupport;
            bool keepSupport = !takeoff.Flying || now - lastGaitAt > .12f;
            for (int i = 0; i < 2; i++)
            {
                var foot = gaitFeet[i];
                var limb = limbs[i + 2];
                var track = foot.track;
                var hip = bones[limb.upper].position;
                float length = limb.upperLength + limb.lowerLength;
                float ground = floor + foot.soleOffset;
                bool fresh = track.Fresh(now);
                bool holdSwing = !fresh && !haveMetricRoot && i != supportSide &&
                    track.HoldRgbSwing(now, SensorPose.legLength, gaitFeet[1-i].track);
                bool retract = track.HasKneeRetraction(now);
                bool measuredReturn = fresh && track.HasMeasuredReturn(now);
                bool useAnkle = (fresh || holdSwing) && !retract;
                bool kneeOnly = !fresh && haveMetricRoot && track.KneeSwing(now) &&
                    (!gaitFeet[1-i].track.KneeSwing(now) || track.KneeLift > gaitFeet[1-i].track.KneeLift);
                if (fresh && !foot.wasFresh) foot.pinned = false;
                foot.wasFresh = fresh;
                Vector3 ankleOffset = measuredReturn ? track.ObservedAnkle : track.RelativeAnkle;
                Vector3 offset = retract ? track.RetractionEndpoint : useAnkle ? ankleOffset : track.KneeEndpoint;
                Vector3 desired = hip + liveFacing * (useAnkle || kneeOnly || retract
                    ? MapSensorOffset(offset) * legScale
                    : pelvisDelta * foot.restOffset);
                bool measuredSwing = fresh && track.HasMeasuredSwing && !retract;
                bool contact = !retract && ((!useAnkle && !kneeOnly) || (fresh && track.Contact) ||
                    (keepSupport && i == supportSide && !measuredSwing));
                float chainWeight = useAnkle && !contact && track.HasSwingChain ?
                    Mathf.InverseLerp(.07f, .20f, track.Clearance / SensorPose.legLength) : 0f;
                if (measuredSwing) chainWeight = 1f;
                if (measuredReturn) chainWeight = 0f;
                if (contact)
                {
                    desired.y = ground;
                    bool turnWithoutFoot = !fresh &&
                        Vector3.ProjectOnPlane(foot.anchor - desired, Vector3.up).magnitude > .23f * length;
                    if (!foot.pinned || turnWithoutFoot)
                    {
                        // During swing dropout return to a reachable base;
                        // do not leave a kick frozen at its previous height.
                        foot.anchor = desired;
                        foot.pinned = true;
                    }
                    desired = foot.anchor;
                    desired.y = ground;
                    // A teleport, skill displacement or sustained external
                    // push may put the old patch beyond the leg's reach.
                    Vector3 flat = Vector3.ProjectOnPlane(desired - hip, Vector3.up);
                    if (flat.magnitude > .70f * length)
                    {
                        foot.anchor = hip + Vector3.ClampMagnitude(flat, .60f * length);
                        foot.anchor.y = ground;
                        desired = foot.anchor;
                    }
                }
                else
                {
                    if (foot.pinned || !foot.posed)
                    {
                        foot.swingFrom = foot.posed ? foot.target : bones[limb.upper + 2].position;
                        foot.swingAt = renderTime;
                    }
                    foot.pinned = false;
                    // When the depth ankle travels horizontally along the floor,
                    // lift it through a finite swing and settle at heel strike.
                    float stride = Vector3.ProjectOnPlane(desired - foot.swingFrom, Vector3.up).magnitude;
                    float duration = Mathf.Clamp(.20f + .40f * stride / length, .22f, .46f);
                    float phase = Mathf.Clamp01((renderTime - foot.swingAt) / duration);
                    float swingLift = Mathf.Sin(Mathf.PI * phase) * Mathf.Min(.07f * length, .20f * stride);
                    float lift = retract ? desired.y - ground : (kneeOnly ? track.KneeLift : track.Clearance) * legScale;
                    desired.y = ground + Mathf.Clamp(Mathf.Max(swingLift, lift), 0f, 1.65f * length);
                    if (chainWeight > 0f)
                    {
                        Vector3 measuredOffset = track.SwingOffset(limb.upperLength, limb.lowerLength);
                        Vector3 fitted = hip + liveFacing * MapSensorOffset(measuredOffset);
                        // Ankle height relative to the support foot remains
                        // informative through a knee lift directly below the hip.
                        float horizontal = Vector3.ProjectOnPlane(measuredOffset, Vector3.up).magnitude;
                        fitted.y = Mathf.Lerp(desired.y, fitted.y, Mathf.InverseLerp(.20f * length, .55f * length, horizontal));
                        desired = Vector3.Lerp(desired, fitted, chainWeight);
                        desired.y = Mathf.Max(ground, desired.y);
                    }
                }
                if (!foot.posed)
                    foot.target = desired;
                else if (measuredSwing && !contact && !measuredReturn)
                    foot.target = Vector3.Lerp(foot.target, desired, 1f - Mathf.Exp(-80f * dt));
                else if (retract || (measuredReturn && !contact))
                    foot.target = Vector3.Lerp(foot.target, desired, 1f - Mathf.Exp(-30f * dt));
                else
                    foot.target = Vector3.MoveTowards(foot.target, desired,
                        length * (fresh ? Mathf.Lerp(6f, 12f, chainWeight) : 2.8f) * Mathf.Min(.12f, dt));
                foot.posed = true;
            }
            SolveGaitPose(now, dt);
        }

        // The arena moves the hips AFTER the camera's LateUpdate. Re-solve in
        // that same frame before contact capture so the supporting shoe stays
        // on its world patch even with an asymmetric character step multiplier.
        public void AfterArenaMove(Vector3 delta)
        {
            if (!gaitReady || !Calibrated || !gaitFeet[0].posed || actor == null || !actor.Ready) return;
            foreach (var foot in gaitFeet)
            {
                if (!foot.pinned || delta.sqrMagnitude > .22f * .22f)
                    foot.target += delta;
                if (delta.sqrMagnitude > .22f * .22f) foot.anchor += delta;
            }
            float gaitTime = gaitClock.AtRender(Time.unscaledTime);
            SolveGaitPose(gaitTime, 0f);
            for (int i = 0; i < 2; i++)
            {
                PoseGaitShoe(actor.Bones, i);
                PairToe(actor.Bones, i);
            }
            // The arena just changed the shin geometry after the camera's
            // ground pass. Correct the offending shoe at its actual skinned
            // sole first, rather than lifting the other planted foot with it.
            var soles = Soles();
            if (soles == null) { PlantFeet(actor.Bones); return; }
            soles.Refresh();
            bool corrected = false;
            for (int i = 0; i < 2; i++)
            {
                float gap = FloorHeight() - soles.SoleHeightCached(i);
                if (!float.IsFinite(gap) || (gap <= .001f && (!gaitFeet[i].pinned || gap >= -.004f))) continue;
                gaitFeet[i].target.y += Mathf.Clamp(gap, -.09f, .16f);
                corrected = true;
            }
            if (corrected)
            {
                SolveGaitPose(gaitTime, 0f);
                PlantFeet(actor.Bones);
            }
        }

        void PoseGaitShoe(Transform[] bones, int side)
        {
            var foot = gaitFeet[side];
            if (!foot.posed)
            {
                FollowAnkle(bones, side);
                return;
            }
            Vector3 forward = Vector3.ProjectOnPlane(pelvisDelta * modelDepth, Vector3.up);
            float yaw = Vector3.SignedAngle(modelDepth, forward, Vector3.up);
            Quaternion flat = liveFacing * Quaternion.AngleAxis(yaw, Vector3.up) * foot.shoeRotation;
            var ankle = bones[13 + 4 * side];
            if (foot.pinned) { ankle.rotation = flat; return; }
            FollowAnkle(bones, side);
            float clearance = ankle.position.y - FloorHeight() - foot.soleOffset;
            float swing = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(.018f, .14f * legScale, clearance));
            ankle.rotation = Quaternion.Slerp(flat, ankle.rotation, swing);
        }

        void SolveGaitPose(float now, float dt)
        {
            var bones = actor.Bones;
            float drop = 0f;
            float minimumShift = float.NegativeInfinity;
            for (int i = 0; i < 2; i++)
            {
                var foot = gaitFeet[i];
                if (!foot.pinned) continue;
                var limb = limbs[i + 2];
                float reach = .999f * (limb.upperLength + limb.lowerLength);
                Vector3 diff = bones[limb.upper].position - foot.target;
                float horizontal = Mathf.Min(new Vector2(diff.x, diff.z).magnitude, reach * .71f);
                float vertical = Mathf.Sqrt(Mathf.Max(0f, reach * reach - horizontal * horizontal));
                drop = Mathf.Max(drop, Mathf.Min(diff.y - vertical, reach * .24f));
                float a = limb.upperLength, b = limb.lowerLength;
                float foldedReach2 = a*a + b*b + 2*a*b*Mathf.Cos(MaxFlex*Mathf.Deg2Rad);
                float minHeight = Mathf.Sqrt(Mathf.Max(0f, foldedReach2 - horizontal * horizontal));
                minimumShift = Mathf.Max(minimumShift, Mathf.Max(.16f * reach, minHeight) - diff.y);
            }
            float correction = Mathf.Max(-drop, minimumShift);
            if (correction != 0f) bones[0].position += Vector3.up * correction;
            for (int i = 0; i < 2; i++)
            {
                var foot = gaitFeet[i];
                var limb = limbs[i + 2];
                var origin = bones[limb.upper].position;
                var span = foot.target - origin;
                if (span.sqrMagnitude < .0001f) continue;
                Vector3 axis = span.normalized;
                float a = limb.upperLength, b = limb.lowerLength;
                float min = Mathf.Sqrt(a*a + b*b + 2*a*b*Mathf.Cos(MaxFlex * Mathf.Deg2Rad));
                float reach = Mathf.Clamp(span.magnitude, min, .9999f * (a+b));
                if (!foot.pinned && foot.track.HasSwingChain && foot.track.Fresh(now) &&
                    !foot.track.HasKneeRetraction(now) && !foot.track.HasMeasuredReturn(now))
                {
                    // The support solve can lower the pelvis after the swing target was set.
                    // Retain the measured knee opening once the shoe is pointing along that swing.
                    var fitted = liveFacing * MapSensorOffset(foot.track.SwingOffset(a, b));
                    float horizontal = Vector3.ProjectOnPlane(fitted, Vector3.up).magnitude;
                    float weight = Mathf.InverseLerp(.72f, .97f, Vector3.Dot(axis, fitted.normalized)) *
                        Mathf.InverseLerp(.08f, .22f, foot.track.Clearance / SensorPose.legLength) *
                        Mathf.InverseLerp(.20f, .50f, horizontal / (a + b));
                    float fittedReach = Mathf.Clamp(fitted.magnitude, min, .9999f * (a+b));
                    if (axis.y < -.001f)
                        fittedReach = Mathf.Min(fittedReach, Mathf.Max(min, (origin.y - FloorHeight() - foot.soleOffset) / -axis.y));
                    reach = Mathf.Lerp(reach, fittedReach, weight);
                }
                Vector3 anatomical = Vector3.ProjectOnPlane(liveFacing * pelvisDelta * -limb.restBend, axis);
                Vector3 previous = Vector3.ProjectOnPlane(foot.pole, axis);
                if (anatomical.sqrMagnitude < .01f) anatomical = previous;
                if (anatomical.sqrMagnitude < .01f) anatomical = Vector3.ProjectOnPlane(Vector3.up, axis);
                if (anatomical.sqrMagnitude < .01f) anatomical = Vector3.ProjectOnPlane(liveFacing * modelRight, axis);
                anatomical.Normalize();
                Vector3 wanted = anatomical;
                if (foot.track.Fresh(now) && foot.track.KneeSeen)
                {
                    Vector3 measured = Vector3.ProjectOnPlane(liveFacing * MapSensorOffset(foot.track.RelativeKnee), axis);
                    // A nearly extended or reversed knee gives an ambiguous
                    // bend plane. The anatomical pole is stable through both.
                    if (measured.magnitude > .07f * SensorPose.legLength &&
                        Vector3.Dot(measured.normalized, anatomical) > .05f)
                        wanted = measured.normalized;
                }
                if (previous.sqrMagnitude < .01f) foot.pole = wanted;
                else
                {
                    float maxTurn = 360f * Mathf.Min(.12f, dt);
                    float turn = Mathf.Clamp(Vector3.SignedAngle(previous, wanted, axis), -maxTurn, maxTurn);
                    foot.pole = Quaternion.AngleAxis(turn, axis) * previous.normalized;
                }
                float along = (a*a - b*b + reach*reach) / (2f * reach);
                Vector3 upper = along * axis + Mathf.Sqrt(Mathf.Max(0, a*a - along*along)) * foot.pole;
                Vector3 lower = reach * axis - upper;
                Vector3 normal = Vector3.Cross(foot.pole, axis).normalized;
                bones[limb.upper].rotation = Quaternion.LookRotation(upper, normal) * limb.upperOffset;
                bones[limb.upper + 1].rotation = Quaternion.LookRotation(lower, normal) * limb.lowerOffset;
            }
        }
    }
}
