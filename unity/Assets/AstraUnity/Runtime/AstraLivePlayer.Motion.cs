using DollFight;
using UnityEngine;

namespace AstraUnity
{
    public sealed partial class AstraLivePlayer
    {
        static readonly JointType[] Ankles = { JointType.LeftFoot, JointType.RightFoot };
        static readonly JointType[] Knees = { JointType.LeftKnee, JointType.RightKnee };
        static readonly JointType[] Hips = { JointType.LeftHip, JointType.RightHip };
        static readonly JointType[] Shoulders = { JointType.LeftShoulder, JointType.RightShoulder };
        static readonly JointType[] Elbows = { JointType.LeftElbow, JointType.RightElbow };
        static readonly JointType[] Wrists = { JointType.LeftWrist, JointType.RightWrist };
        static readonly JointType[] Palms = { JointType.LeftHand, JointType.RightHand };

        sealed class Support
        {
            public readonly LiveFootPlant contact = new LiveFootPlant();
            public readonly LiveGaitStep gait = new LiveGaitStep();
            public readonly LiveFootTravel travel = new LiveFootTravel();
            public readonly LiveObservedFoot observed = new LiveObservedFoot();
            public readonly LiveSolePin pin = new LiveSolePin();
            public readonly LiveStanceDrive stance = new LiveStanceDrive();
            public float opticalAxisUntil, landingCorrection;
            public readonly LiveLegPhrase phrase = new LiveLegPhrase();
            public Vector3 sourceHome, modelHome, lastMeasured, target, stepDirection;
            public Vector3 stepFrom, stepTo, toeOffset, solvedPole;
            public Quaternion facing;
            public bool hadSample;
            public float lift, reach, upperLength, lowerLength, legSpan, lastSeen, stepTime, regain, roll, pivot;
            public float swingSpan, quietFoot, freeLegTime, fallbackDuration;
            public float clearance, opticalWeight, observedWeight;
            public Vector3 OpticalLeg => opticalThigh * upperLength + opticalShin * lowerLength;
            public Vector3 opticalThigh, opticalShin;
            public int swingSerial = -1;
            public bool measuredBend;
            public bool hidden, stepping, gaitActive;
            public float Load => Mathf.Max(pin.Weight, Mathf.Lerp(gaitActive ? gait.Contact : contact.Weight, observed.Contact, observedWeight));
            public Vector3 Anchor => Vector3.Lerp(Vector3.Lerp(gaitActive ? gait.Position : contact.Anchor,
                observed.Position, observedWeight), pin.Anchor, pin.Weight);
        }

        readonly LiveJointFilter[] joints = CreateFilters();
        readonly Support[] supports = { new Support(), new Support() };
        readonly LiveStrikeIntent[] armIntent = { new LiveStrikeIntent(), new LiveStrikeIntent() };
        readonly LiveStrikeIntent[] legIntent = { new LiveStrikeIntent(), new LiveStrikeIntent() };
        readonly LivePalmDepth[] palmDepth = { new LivePalmDepth(), new LivePalmDepth() };
        readonly LivePalmEvidence[] palmEvidence = { new LivePalmEvidence(), new LivePalmEvidence() };
        readonly long[] handSequence = { -1, -1 };
        readonly string[] handSession = new string[2];
        readonly Vector3[] handSensor = new Vector3[2];
        readonly LiveActionPlayer movePlayer = new LiveActionPlayer();
        readonly LiveGroundReference groundReference = new LiveGroundReference();
        readonly LiveTakeoff takeoff = new LiveTakeoff();
        readonly LiveOpticalTakeoff opticalFlight = new LiveOpticalTakeoff();
        readonly Vector3[] rememberedElbow = new Vector3[2], lastAim = new Vector3[2];
        readonly LiveForearmFrame[] forearms = { new LiveForearmFrame(), new LiveForearmFrame() };
        readonly Quaternion[] clavicleRest = new Quaternion[2], heldClavicles = new Quaternion[2];
        readonly Vector3[] forearmAxes = new Vector3[2];
        readonly float[] wristRoll = new float[2];
        float lastHandPoseAt, colourPoseUntil, restAnkleDifference, shoeSupportDrop;
        Vector3 pairedSupportShift, legVelocity, lastTravelHip;
        bool haveTravelHip;
        float lastFlightAt = -100;
        float pelvisBank, torsoTrust;
        Vector3 torsoUp = Vector3.up;
        readonly float[] kneeRest = new float[2], chamberAt = new float[2];
        readonly float[] armScale = new float[2], sourceArmLength = new float[2], grip = new float[2], lastWristAt = new float[2];
        readonly bool[] aimReady = new bool[2];
        readonly bool[] coherentLift = new bool[2];
        int bearingSide = -1;
        float bearingAge;
        Quaternion headTilt = Quaternion.identity, lowerTilt = Quaternion.identity, chestTilt = Quaternion.identity;
        float sourceLegLength, legScale, hipTurn, chestTurn, headLength, supportDrop;
        float lastSampleAt, lastRenderStateAt;
        long sampleIndex = -1, sampleStamp;
        string sampleSession;
        bool hasStablePose, actionBankTried;
        Vector3 sourceHipRight, lastStrikePoint;
        Vector3 stationRight, stationDepth, sourceFloorPoint;
        float confirmedDrop;
        bool bilateralOcclusion, jumpEvidence;
        int colourSide = -1;
        Vector3 colourHip, colourKnee, colourAnkle;
        float colourBlend, colourBendView, previousColourLift;
        readonly float[] lastSole = new float[2];
        readonly Vector3[] lastAnkle = new Vector3[2];
        bool solesSampled;
        int transferSerial = -1;
        float landingGap, kickRelease = 1;
        Vector3 takeoffAnchor;
        long previousColourStamp;
        int previousColourSide, colourIntent;
        readonly float[] lastKickAt = new float[2];
        int sampledStrike = -1, publishedStrike = -1;
        const float ReturnBlend = .18f;
        readonly Quaternion[] heldRotations = new Quaternion[19];
        Vector3 heldRoot, returnHip;
        bool hasRenderedPose, trackingHeld;
        float blendUntil;
        int returnId, returnCount;
        long returnSeq;
        string returnSession;
        ColourPose colourPose;
        Vector3 balanceOffset;
        float crossTime;
        readonly LiveLegIdentity legIdentity = new LiveLegIdentity();
        readonly LiveArmIdentity armIdentity = new LiveArmIdentity();
        readonly LiveSoleWitness[] soleWitness = { new LiveSoleWitness(), new LiveSoleWitness() };
        readonly float[] soleMissing = new float[2];
        readonly LiveStepContext footwork = new LiveStepContext();
        readonly bool[] opticalArm = new bool[2];
        readonly Vector3[] opticalRay = new Vector3[2];
        readonly LiveColourReach[] colourReach = { new LiveColourReach(), new LiveColourReach() };
        readonly LiveMove[] armMove = new LiveMove[2];
        readonly LivePunchStroke[] strokes = { new LivePunchStroke(), new LivePunchStroke() };
        readonly LiveOpticalPunch[] opticalPunch = { new LiveOpticalPunch(), new LiveOpticalPunch() };
        readonly LiveMove[] pendingPunch = new LiveMove[2], opticalSweep = new LiveMove[2];
        readonly float[] pendingAt = new float[2];
        readonly LiveAimTarget[] armTargets = { new LiveAimTarget(), new LiveAimTarget() };
        readonly LiveHandRest[] restingHands = { new LiveHandRest(), new LiveHandRest() };
        readonly LiveHandJoin[] armJoins = { new LiveHandJoin(), new LiveHandJoin() };
        readonly Vector3[] strokePoint = new Vector3[2];
        readonly float[] sampledReach = new float[2], lastArmAction = { -100, -100 };
        readonly Vector3[] priorStrokePoint = new Vector3[2], priorGlove = new Vector3[2];
        float lastContactAt = -100, lastKickSupportAt = -100, guardSettle;
        bool leavingCalibration;

        void SaveRenderedPose()
        {
            var b = actor.Bones;
            heldRoot = b[0].position;
            for (int i = 0; i < heldRotations.Length; i++) heldRotations[i] = b[i].localRotation;
            for (int side = 0; side < 2; side++)
                if (actor.Clavicle(side) is Transform clavicle) heldClavicles[side] = clavicle.localRotation;
            hasRenderedPose = true;
        }

        void RestoreHeldPose(float liveWeight)
        {
            var b = actor.Bones;
            b[0].position = Vector3.Lerp(heldRoot, b[0].position, liveWeight);
            for (int i = 0; i < heldRotations.Length; i++)
                b[i].localRotation = Quaternion.Slerp(heldRotations[i], b[i].localRotation, liveWeight);
            for (int side = 0; side < 2; side++)
                if (actor.Clavicle(side) is Transform clavicle)
                    clavicle.localRotation = Quaternion.Slerp(heldClavicles[side], clavicle.localRotation, liveWeight);
        }

        void HoldTracking()
        {
            returnCount = 0;
            if (!hasRenderedPose || trackingHeld) return;
            if (Time.unscaledTime < blendUntil) SaveRenderedPose();
            trackingHeld = true;
            leavingCalibration = false; guardSettle = 0; lastContactAt = lastKickSupportAt = -100;
            movePlayer.Reset();
            legIdentity.Reset();
            armIdentity.Reset();
            footwork.Reset();
            haveTravelHip = false; legVelocity = Vector3.zero;
            opticalFlight.Reset(); takeoff.Reset();
            for (int s = 0; s < 2; s++)
            {
                armIntent[s].Reset(); legIntent[s].Reset(); colourReach[s].Reset();
                strokes[s].Reset(); armTargets[s].Reset(); armJoins[s].Reset(); restingHands[s].Reset(); opticalPunch[s].Reset();
                pendingPunch[s] = LiveMove.None;
                soleWitness[s].Reset();
                supports[s].travel.Reset();
                supports[s].observed.Reset();
                supports[s].pin.Reset();
                supports[s].phrase.Reset(); supports[s].stance.Reset(); supports[s].opticalAxisUntil = -100;
                supports[s].landingCorrection = 0;
                supports[s].observedWeight = supports[s].opticalWeight = supports[s].clearance = 0;
                palmDepth[s].Reset(); grip[s] = -1; lastWristAt[s] = -100;
            }
        }

        bool ReturnOfBody(SkeletonFrame frame, SkeletonBody body, float now)
        {
            var pelvis = Measure(body, JointType.BaseSpine, out int q);
            if (q != 2) { returnCount = 0; return false; }
            if (returnCount != 0 && (returnSession != frame.session || returnId != body.id ||
                Vector3.Distance(pelvis, returnHip) > .14f)) returnCount = 0;
            if (returnCount == 0 || frame.sequence != returnSeq)
            {
                returnCount++;
                returnId = body.id; returnSession = frame.session; returnSeq = frame.sequence; returnHip = pelvis;
            }
            if (returnCount < 3) return false;
            trackingHeld = false; blendUntil = now + ReturnBlend;
            return true;
        }

        static LiveJointFilter[] CreateFilters()
        {
            var result = new LiveJointFilter[19];
            for (int i = 0; i < result.Length; ++i) result[i] = new LiveJointFilter();
            return result;
        }

        LiveJointFilter Joint(JointType type) => joints[(int)type];
        Vector3 Point(JointType type) => Joint(type).Position;

        Vector3 Measure(SkeletonBody body, JointType type, out int quality)
        {
            var joint = body.Joint(type);
            quality = joint?.status ?? 0;
            return quality > 0 ? receiver.ToWorldPosition(joint.position) : Vector3.zero;
        }

        float SourceLength(SkeletonBody body, JointType a, JointType b, JointType c, float fallback)
        {
            Vector3 first = Measure(body, a, out int qa);
            Vector3 middle = Measure(body, b, out int qb);
            Vector3 last = Measure(body, c, out int qc);
            if (qa == 0 || qb == 0 || qc == 0) return fallback;
            float length = Vector3.Distance(first, middle) + Vector3.Distance(middle, last);
            return length > fallback * .65f && length < fallback * 1.5f ? length : fallback;
        }

        void ResetStablePose()
        {
            hasStablePose = false;
            movePlayer.Reset();
            sampleIndex = -1;
            sampleSession = null;
            lastSampleAt = lastRenderStateAt = -100;
            sampledStrike = publishedStrike = -1;
            leavingCalibration = false; guardSettle = 0; lastContactAt = lastKickSupportAt = -100;
            legIdentity.Reset(); footwork.Reset();
            armIdentity.Reset();
            haveTravelHip = false; legVelocity = Vector3.zero;
            lastFlightAt = -100;
            crossTime = 0; pairedSupportShift = balanceOffset = Vector3.zero;
            colourPose = null; colourPoseUntil = -100;
            for (int i = 0; i < 2; i++)
            {
                colourReach[i].Reset();
                strokes[i].Reset(); armTargets[i].Reset(); armJoins[i].Reset(); restingHands[i].Reset(); opticalPunch[i].Reset();
                pendingPunch[i] = LiveMove.None;
                soleWitness[i].Reset();
                lastArmAction[i] = -100;
                armIntent[i].Reset();
                legIntent[i].Reset();
                palmDepth[i].Reset(); palmEvidence[i].Reset();
                handSequence[i] = -1;
                handSession[i] = null;
                aimReady[i] = false;
                lastWristAt[i] = -100;
                forearms[i].Reset();
                wristRoll[i] = 0;
                chamberAt[i] = -100;
            }
        }

        void BindStablePose(SkeletonBody body)
        {
            ResetStablePose();
            var bones = actor.Bones;
            var soles = Soles();
            float floor = FloorHeight();
            headTilt = lowerTilt = chestTilt = Quaternion.identity;
            torsoUp = Vector3.up; pelvisBank = torsoTrust = 0;
            hipTurn = chestTurn = supportDrop = shoeSupportDrop = confirmedDrop = 0f;
            bilateralOcclusion = jumpEvidence = false;
            bearingSide = -1;
            bearingAge = 0;
            solesSampled = false; transferSerial = -1; kickRelease = 1;
            groundReference.Reset();
            takeoff.Reset(); opticalFlight.Reset();
            colourSide = -1; colourBlend = 0;
            previousColourStamp = -1; previousColourSide = colourIntent = -1;
            lastKickAt[0] = lastKickAt[1] = -100;
            headLength = Vector3.Distance(Measure(body, JointType.Head, out int headQuality),
                Measure(body, JointType.Neck, out int neckQuality));
            if (headQuality == 0 || neckQuality == 0 || headLength is < .08f or > .34f) headLength = .17f;
            sourceHipRight = Vector3.ProjectOnPlane(
                Measure(body, JointType.RightHip, out int r) - Measure(body, JointType.LeftHip, out int l),
                Vector3.up);
            if (l == 0 || r == 0 || sourceHipRight.sqrMagnitude < .014f) sourceHipRight = sourceRight * .26f;
            for (int i = 0; i < 19; ++i)
            {
                var point = Measure(body, (JointType)i, out int quality);
                joints[i].Reset(point, quality > 0);
            }

            lastHandPoseAt = Time.unscaledTime;
            sourceLegLength = 0;
            float modelLegLength = 0;
            float sourceFloor = float.PositiveInfinity;
            for (int side = 0; side < 2; ++side)
            {
                int upper = 11 + side * 4, foot = upper + 2;
                sourceLegLength += SourceLength(body, Hips[side], Knees[side], Ankles[side], .80f) * .5f;
                Vector3 k = Measure(body, Knees[side], out int kq);
                Vector3 h = Measure(body, Hips[side], out int hq);
                kneeRest[side] = kq == 2 && hq == 2 ? k.y - h.y : -.38f;
                var support = supports[side];
                support.reach = ChainLength(bones, upper) - .008f;
                support.upperLength = Vector3.Distance(bones[upper].position, bones[upper + 1].position);
                support.lowerLength = Vector3.Distance(bones[upper + 1].position, bones[foot].position);
                support.measuredBend = false;
                support.clearance = support.opticalWeight = 0;
                support.solvedPole = Vector3.zero;
                int forearm = 6 + side * 3;
                if (actor.Clavicle(side) is Transform clavicle) clavicleRest[side] = clavicle.localRotation;
                forearmAxes[side] = Quaternion.Inverse(bindRotations[forearm]) *
                    (bones[forearm + 1].position - bones[forearm].position).normalized;
                modelLegLength += support.reach * .5f;
                sourceArmLength[side] = SourceLength(body, Shoulders[side], Elbows[side], Wrists[side], .53f);
                armScale[side] = Mathf.Clamp(ChainLength(bones, 5 + side * 3) / sourceArmLength[side], .60f, 1.45f);
                support.sourceHome = Measure(body, Ankles[side], out int quality);
                support.hadSample = quality == 2;
                if (!support.hadSample) support.sourceHome = sensorHip + sourceRight * (side == 0 ? -.14f : .14f);
                if (support.hadSample) sourceFloor = Mathf.Min(sourceFloor, support.sourceHome.y);
                support.modelHome = bones[foot].position;
                support.lift = 0;
                support.lastSeen = support.hadSample ? Time.unscaledTime : -100f;
                support.hidden = support.stepping = false;
                support.stepTime = support.regain = support.roll = support.pivot = 0;
                support.quietFoot = 0;
                support.travel.Reset();
                support.observed.Reset();
                support.pin.Reset();
                support.phrase.Reset(); support.stance.Reset(); support.opticalAxisUntil = -100;
                support.landingCorrection = 0;
                support.observedWeight = 0;
                support.facing = Quaternion.identity;
                support.stepDirection = Vector3.zero;
                rememberedElbow[side] = Vector3.down + modelDepth * .20f;
                if (soles != null && soles.TrySoleUp(side, out Vector3 localUp))
                    AimSole(bones[foot], bones[foot + 1], bones[foot].rotation * localUp);
                bones[foot + 1].rotation = bones[foot].rotation * toeBindings[side];
                bindRotations[foot] = bones[foot].rotation;
                support.toeOffset = Vector3.ProjectOnPlane(bones[foot + 1].position - bones[foot].position, Vector3.up);
            }
            restAnkleDifference = supports[0].hadSample && supports[1].hadSample ?
                Mathf.Clamp(supports[0].sourceHome.y - supports[1].sourceHome.y, -.035f, .035f) : 0;
            legScale = Mathf.Clamp(modelLegLength / sourceLegLength, .65f, 1.40f);
            sourceFloorPoint = (supports[0].sourceHome + supports[1].sourceHome) * .5f;
            soles?.Refresh();
            for (int side = 0; side < 2; ++side)
            {
                var support = supports[side];
                support.sourceHome.y = float.IsFinite(sourceFloor) ? sourceFloor : sensorHip.y - sourceLegLength;
                support.lastMeasured = Point(Ankles[side]);
                if (soles != null) support.modelHome.y += floor - soles.SoleHeight(side);
                support.target = support.modelHome;
                support.contact.Reset(support.modelHome, true);
                support.gait.Reset(support.modelHome, support.modelHome.y);
                support.gaitActive = false;
                support.freeLegTime = 0;
            }
            if (!actionBankTried)
            {
                actionBankTried = true;
                try { LiveActionPlayer.Prepare(); }
                catch (System.Exception error) { UnityEngine.Debug.LogWarning("Live actions: " + error.Message); }
            }
            hasStablePose = true;
            PushStableSample(body, receiver.LatestFrame, Time.unscaledTime);
        }

        static float ChainLength(Transform[] bones, int upper) =>
            Vector3.Distance(bones[upper].position, bones[upper + 1].position) +
            Vector3.Distance(bones[upper + 1].position, bones[upper + 2].position);

        bool TryHandWrist(SkeletonBody body, int side, float now, out Vector3 wrist, out float confidence)
        {
            wrist = Vector3.zero;
            confidence = 0;
            grip[side] = -1;
            if (handReceiver == null || !handReceiver.IsReceiving || handReceiver.AgeSeconds > .14) return false;
            var shoulder = Measure(body, Shoulders[side], out int q);
            if (q == 0 && !Joint(Shoulders[side]).Initialized) return false;
            if (q == 0) shoulder = Point(Shoulders[side]);
            var frame = handReceiver.LatestFrame;
            foreach (var hand in frame.hands)
            {
                if (hand.IsLeft != (side == 0) || hand.confidence < .56f || hand.Repeated) continue;
                if (handSession[side] != frame.session) palmEvidence[side].Reset();
                bool fresh = frame.sequence != handSequence[side] || frame.session != handSession[side];
                handSequence[side] = frame.sequence;
                handSession[side] = frame.session;
                grip[side] = hand.Grip;
                if (fresh && hand.confidence >= .70f)
                {
                    float shape = grip[side] >= 0 ? grip[side] :
                        hand.gesture == "open" ? 0 : hand.gesture == "fist" ? 1 : -1;
                    palmEvidence[side].Observe(shape, now - (float)handReceiver.AgeSeconds);
                }
                if (!hand.HasWrist) continue;
                Vector3 sensor = fresh ? hand.Wrist : handSensor[side];
                bool observed = !hand.estimatedDepth;
                // If the body sender had only elbow or torso depth, the palm
                // pixel is useful for aiming but cannot measure a straight
                // punch towards the lens. Use two-axis image expansion only
                // when the sender actually has a fresh, closed hand to compare.
                if (fresh && grip[side] >= .31f && hand.palmSpan?.Length == 2)
                {
                    Vector3 shoulderMm = receiver.transform.InverseTransformPoint(shoulder) * 1000;
                    float depthSign = receiver.axisSigns.z;
                    float torsoDepth = shoulderMm.z * depthSign * .001f;
                    var span = new Vector2(hand.palmSpan[0], hand.palmSpan[1]);
                    if (palmDepth[side].Estimate(span, torsoDepth, observed ? sensor.z * .001f : 0,
                        now, out float estimate) && !observed)
                    {
                        sensor *= estimate * 1000 / sensor.z;
                        observed = true;
                    }
                }
                handSensor[side] = sensor;
                Vector3 value = receiver.ToWorldPosition(sensor);
                float reach = Vector3.Distance(value, shoulder);
                if (reach < sourceArmLength[side] * .12f || reach > sourceArmLength[side] * 1.22f) continue;
                wrist = value;
                confidence = fresh && observed ? .77f : .52f;
                return true;
            }
            return false;
        }

        void PushStableSample(SkeletonBody body, SkeletonFrame frame, float now)
        {
            if (body == null || frame == null || (sampleIndex == frame.sequence && sampleSession == frame.session)) return;
            float dt = sampleIndex < 0 || sampleSession != frame.session
                ? 1f / 30 : Mathf.Clamp((frame.timestampMs - sampleStamp) * .001f, .012f, .085f);
            sampleIndex = frame.sequence;
            sampleStamp = frame.timestampMs;
            sampleSession = frame.session;
            lastSampleAt = now;

            PrepareColourAndLegs(body, dt);
            SampleColourLeg(body, dt);
            for (int side = 0; side < 2; side++)
            {
                Vector3 hip = Measure(body, Hips[side], out int h);
                Vector3 knee = LegObservation(body, Knees[side], out int k);
                Vector3 foot = LegObservation(body, Ankles[side], out int f);
                float thigh = Vector3.Distance(hip, knee) / sourceLegLength;
                float shin = Vector3.Distance(knee, foot) / sourceLegLength;
                coherentLift[side] = h == 2 && k == 2 && f == 2 && thigh is > .32f and < .69f &&
                    shin is > .30f and < .68f && knee.y - hip.y - kneeRest[side] > .052f;
            }
            for (int i = 0; i < joints.Length; ++i)
            {
                JointType type = (JointType)i;
                Vector3 point = LegObservation(body, type, out int q);
                float confidence = q == 2 ? 1f : q == 1 ? .44f : 0f;
                bool arm = i is 3 or 4 or 6 or 7 or 16 or 17;
                int side = type == JointType.LeftWrist ? 0 : type == JointType.RightWrist ? 1 : -1;
                if (side >= 0)
                {
                    Vector3 shoulder = Measure(body, Shoulders[side], out int shoulderQ);
                    float reach = shoulderQ > 0 ? Vector3.Distance(point, shoulder) : sourceArmLength[side];
                    bool handReady = TryHandWrist(body, side, now, out Vector3 proxy, out float handConfidence);
                    if (q < 2 || reach > sourceArmLength[side] * 1.32f)
                    {
                        if (shoulderQ == 0 && Joint(Shoulders[side]).Initialized) shoulder = Point(Shoulders[side]);
                        Vector3 palm = LegObservation(body, Palms[side], out int palmQuality);
                        Vector3 armDirection = palm - shoulder;
                        if (handReady && handConfidence >= .70f) { point = proxy; confidence = handConfidence; }
                        else if (palmQuality == 2 && armDirection.magnitude > .15f &&
                            armDirection.magnitude < sourceArmLength[side] * 1.30f)
                        {
                            point = palm - armDirection.normalized * .068f;
                            confidence = .74f;
                        }
                        else if (handReady) { point = proxy; confidence = handConfidence; }
                        else if (q == 2) confidence = 0;
                    }
                    if (opticalArm[side] && shoulderQ == 2)
                    {
                        Vector3 seen = shoulder + opticalRay[side];
                        float difference = Vector3.Distance(point, seen);
                        float w = confidence >= .7f ? Mathf.Lerp(.12f, .76f,
                            Mathf.InverseLerp(.075f, .25f, difference)) : .94f;
                        point = confidence > 0 ? Vector3.Lerp(point, seen, w) : seen;
                        confidence = Mathf.Max(confidence, .79f);
                    }
                }
                if (arm && armIdentity.Pending) confidence = 0;
                if (type is JointType.LeftKnee or JointType.RightKnee)
                {
                    int leg = type == JointType.LeftKnee ? 0 : 1;
                    Vector3 hip = Measure(body, Hips[leg], out int hipQ);
                    Vector3 ankle = LegObservation(body, Ankles[leg], out int footQ);
                    if (hipQ > 0 && footQ > 0)
                    {
                        float length = Vector3.Distance(hip, point) + Vector3.Distance(point, ankle);
                        if (length < sourceLegLength * .63f || length > sourceLegLength * 1.38f) confidence = 0;
                    }
                }
                bool fastLeg = (i is 11 or 12 && coherentLift[0]) || (i is 14 or 15 && coherentLift[1]);
                bool colourSwing = colourSide >= 0 && colourBlend > .45f && (type == Knees[colourSide] || type == Ankles[colourSide]);
                joints[i].Update(point, confidence, dt, colourSwing ? 16f : fastLeg ? 9f : arm ? 6f : type == JointType.Head ? 1.8f : 3.4f,
                    colourSwing ? .16f : arm || fastLeg ? .09f : .055f);
            }

            UpdateVerticalEvidence(dt);
            Vector3 root = DesiredHip();
            bool canAct = now >= blendUntil && Calibrated;
            Vector3 leftFoot = Point(Ankles[0]), rightFoot = Point(Ankles[1]);
            footwork.Observe(-Vector3.Dot(leftFoot-sensorHip, stationDepth), -Vector3.Dot(rightFoot-sensorHip, stationDepth),
                Joint(Ankles[0]).Measured && Joint(Ankles[1]).Measured && !jumpEvidence && !legIdentity.Ambiguous, dt);
            for (int side = 0; side < 2 && canAct; side++)
            {
                if (colourPose == null || !TryColourLeg(side, out var thigh, out var shin) ||
                    !colourPose.TryVector(11-side, 10+side, .61f, out var shoeGap) ||
                    !colourPose.TryVector(7-side, 11-side, .61f, out var otherLeg)) continue;
                var support = supports[side];
                Vector3 limb = thigh * support.upperLength + shin * support.lowerLength;
                if (!colourPose.TryVector(6, 7, .68f, out var hipAxis) ||
                    !colourPose.TryVector(6+side, 10+side, .68f, out var rawLeg)) continue;
                hipAxis = Vector3.ProjectOnPlane(hipAxis, Vector3.up);
                if (hipAxis.sqrMagnitude < .009f) continue;
                hipAxis.Normalize();
                Vector3 local = new Vector3(Vector3.Dot(rawLeg, hipAxis) * (side == 1 ? 1 : -1),
                    rawLeg.y, Vector3.Dot(rawLeg, Vector3.Cross(hipAxis, Vector3.up))) / sourceLegLength;
                support.opticalAxisUntil = colourPoseUntil;
                if (shoeGap.y/sourceLegLength > .26f && 1+thigh.y > .20f &&
                    local.x*local.x+local.z*local.z > .17f) lastKickSupportAt = now;
                movePlayer.ObserveKick(side, colourPose.capturedMs, now, shoeGap.y / sourceLegLength);
                var phrase = support.phrase.Observe(colourPose.capturedMs, shoeGap.y / sourceLegLength,
                    1 + thigh.y, local, -otherLeg.y / sourceLegLength);
                if (phrase != LiveMove.None) AcceptKick(phrase, side, now, limb.magnitude / support.reach, support.phrase.Returning);
            }
            if (canAct && colourIntent >= 0 && now > supports[colourIntent].opticalAxisUntil)
            {
                Vector3 direction = IntentAxes(MapSensorOffset(colourAnkle - colourHip), colourIntent);
                var move = Mathf.Abs(direction.x) > Mathf.Abs(direction.z) * 1.20f ? LiveMove.SideKick : LiveMove.FrontKick;
                AcceptKick(move, colourIntent, now, (colourAnkle - colourHip).magnitude / sourceLegLength);
            }
            for (int side = 0; side < 2; ++side)
            {
                ForEachFoot(side, root, dt, now);
                bool seen = Joint(Wrists[side]).Measured && Joint(Shoulders[side]).Measured &&
                    Joint(JointType.BaseSpine).Measured;
                Vector3 relative = MapSensorOffset(Point(Wrists[side]) - Point(Shoulders[side]));
                if (seen)
                {
                    armTargets[side].Observe(relative * armScale[side], Mathf.Max(dt, now-lastWristAt[side]));
                    lastWristAt[side] = now;
                }
                // A wide, already extended arm sweeping up towards the head
                // can grow in apparent depth while its elbow actually folds.
                // Use a visible elbow to qualify preparation; the separate
                // wrist/hand channel still works when the elbow is occluded.
                float armReach = -1f;
                if (seen && Joint(Elbows[side]).Measured)
                {
                    Vector3 elbow = Point(Elbows[side]);
                    float chain = Vector3.Distance(Point(Shoulders[side]), elbow) + Vector3.Distance(elbow, Point(Wrists[side]));
                    if (chain > .15f) armReach = relative.magnitude / chain;
                }
                Vector3 ray = IntentAxes(relative, side) / sourceArmLength[side];
                priorStrokePoint[side] = strokePoint[side];
                strokePoint[side] = ray;
                var intent = armIntent[side].Step(ray,
                    seen, false, dt, grip[side], elbowReach: armReach);
                var stroke = strokes[side].Observe(ray, seen && !armIdentity.Pending, dt, armReach);
                if (stroke != LiveMove.None) intent = stroke;
                bool opticalCheck = ObserveOpticalPunch(side, out opticalSweep[side]);
                LiveMove opticalIntent = opticalSweep[side];
                if (opticalArm[side] && !armIdentity.Pending)
                {
                    Vector3 colourRay = IntentAxes(MapSensorOffset(opticalRay[side]), side) / sourceArmLength[side];
                    var direct = colourReach[side].Observe(colourRay, colourPose.capturedMs);
                    if (opticalIntent == LiveMove.None) opticalIntent = direct;
                    if (colourRay.y > .54f || (colourRay.z < .08f && Mathf.Abs(colourRay.x) > .63f))
                        intent = opticalIntent = pendingPunch[side] = LiveMove.None;
                }
                if (pendingPunch[side] != LiveMove.None && now-pendingAt[side] > .115f)
                    pendingPunch[side] = LiveMove.None;
                if (opticalIntent != LiveMove.None) intent = opticalIntent;
                else if (opticalCheck && !opticalPunch[side].Corroborates)
                {
                    if (intent != LiveMove.None && pendingPunch[side] == LiveMove.None)
                    { pendingPunch[side] = intent; pendingAt[side] = now; }
                    intent = LiveMove.None;
                }
                else if (opticalCheck && pendingPunch[side] != LiveMove.None && intent == LiveMove.None)
                    intent = pendingPunch[side];
                bool independent = opticalSweep[side] != LiveMove.None;
                if (palmEvidence[side].OpenAt(now) ||
                    (opticalCheck && opticalPunch[side].RisingFromRest && intent == LiveMove.Hook))
                {
                    intent = pendingPunch[side] = opticalSweep[side] = LiveMove.None;
                }
                armMove[side] = (strokes[side].Available || independent) && now-lastArmAction[side] > .29f
                    ? intent : LiveMove.None;
                sampledReach[side] = relative.magnitude / sourceArmLength[side];
            }
            bool wide = CalibrationArm(0) && CalibrationArm(1);
            if (wide) { leavingCalibration = true; guardSettle = 0; }
            if (leavingCalibration)
            {
                bool quiet = !wide && Joint(Wrists[0]).Measured && Joint(Wrists[1]).Measured &&
                    ((strokePoint[0]-priorStrokePoint[0]).magnitude < 1.8f*dt) &&
                    ((strokePoint[1]-priorStrokePoint[1]).magnitude < 1.8f*dt) &&
                    (Mathf.Max(sampledReach[0],sampledReach[1]) < .91f ||
                    (strokePoint[0].y < -.55f && strokePoint[1].y < -.55f));
                guardSettle = quiet ? guardSettle+dt : 0;
                if (guardSettle >= .10f) leavingCalibration = false;
                // Clear the transition history, including evidence received
                // before a delayed RGB exposure or a depth reacquisition.
                for (int s=0;s<2;s++)
                {
                    armIntent[s].Reset(); strokes[s].Reset(); opticalPunch[s].Reset(); colourReach[s].Reset();
                    pendingPunch[s] = LiveMove.None;
                }
                return;
            }
            int recentLeg = lastKickAt[1] > lastKickAt[0] ? 1 : 0;
            bool shoeReturning = colourPose != null &&
                colourPose.TryVector(11-recentLeg,10+recentLeg,.65f,out var betweenShoes) &&
                betweenShoes.y > .088f;
            bool recoveringLeg = now-lastKickAt[recentLeg] < 1.40f &&
                (shoeReturning || colourBlend > .34f || ((coherentLift[0] || coherentLift[1]) &&
                 Mathf.Max(supports[0].lift,supports[1].lift) > .095f));
            bool raisedLeg = Mathf.Max(supports[0].clearance, supports[1].clearance) > sourceLegLength * .34f;
            if (movePlayer.IsKick || recoveringLeg || raisedLeg) lastKickSupportAt = now;
            if (!canAct || now-lastKickSupportAt < .24f)
            { pendingPunch[0] = pendingPunch[1] = LiveMove.None; return; }
            // Simultaneous ambiguous evidence never gives the first enumerated
            // hand priority simply because the loop happened to start on it.
            if (armMove[0] != LiveMove.None && armMove[1] != LiveMove.None &&
                opticalSweep[0] == opticalSweep[1] && Mathf.Abs(sampledReach[0]-sampledReach[1]) < .14f) return;
            int winner = armMove[1] != LiveMove.None &&
                (armMove[0] == LiveMove.None || sampledReach[1] > sampledReach[0]) ? 1 : 0;
            if (armMove[0] != LiveMove.None && opticalSweep[0] != LiveMove.None && opticalSweep[1] == LiveMove.None) winner = 0;
            if (armMove[1] != LiveMove.None && opticalSweep[1] != LiveMove.None && opticalSweep[0] == LiveMove.None) winner = 1;
            var selected = armMove[winner];
            if (selected != LiveMove.None)
            {
                if (selected == LiveMove.Straight && footwork.RecentLead == 1-winner) selected = LiveMove.StepStraight;
                if (movePlayer.Trigger(selected, winner, now, sampledReach[winner], strokes[winner].Speed))
                {
                    lastArmAction[winner] = now;
                    strokes[winner].Consume(strokePoint[winner], selected);
                    pendingPunch[winner] = LiveMove.None;
                }
            }
        }

        bool CalibrationArm(int side)
        {
            Vector3 ray = strokePoint[side];
            return Joint(Wrists[side]).Measured && Mathf.Abs(ray.x) > .65f &&
                Mathf.Abs(ray.y) < .38f && Mathf.Abs(ray.z) < .38f;
        }

        Vector3 CameraVector(Vector3 v) => receiver.transform.TransformDirection(receiver.ToLocalDirection(v));

        bool ObserveOpticalPunch(int side, out LiveMove move)
        {
            move = LiveMove.None;
            if (colourPose == null || !colourPose.TryVector(0,1,.58f,out var shoulders) ||
                !colourPose.TryVector(side,2+side,.36f,out var elbow) ||
                !colourPose.TryVector(2+side,4+side,.36f,out var forearm)) return false;
            float chain = elbow.magnitude + forearm.magnitude;
            if (chain is < .30f or > .76f) return false;
            // RGB pose has image-right X, up Y and camera-away Z. Here positive
            // X is outwards for this arm and positive turn brings its shoulder forwards.
            var basis = new Vector3(side == 0 ? 1 : -1,1,-1) / chain;
            move = opticalPunch[side].Observe(Vector3.Scale(elbow+forearm,basis),
                Vector3.Scale(elbow,basis),shoulders.normalized.z*(side == 0 ? 1 : -1),
                colourPose.score[4+side],colourPose.capturedMs,colourPose.score[2+side]);
            return colourPose.score[2+side]>=.56f && colourPose.score[4+side]>=.38f;
        }

        void PrepareColourAndLegs(SkeletonBody body, float dt)
        {
            var packet = handReceiver != null && handReceiver.IsReceiving ? handReceiver.LatestFrame : null;
            float now = Time.unscaledTime;
            var observedPose = packet != null ? handReceiver.LatestPose : null;
            if (observedPose != null && observedPose.Matches(body.id, packet.timestampMs, handReceiver.AgeSeconds))
            {
                // Body and hand packets arrive at different rates. An interleaved
                // hand-only packet must not drop a still-current leg observation.
                float age = (float)handReceiver.AgeSeconds + .001f * (packet.timestampMs - observedPose.capturedMs);
                colourPoseUntil = now + Mathf.Max(0, .18f - age);
                colourPose = observedPose;
            }
            else if (now >= colourPoseUntil || colourPose?.bodyId != body.id) colourPose = null;
            for (int s = 0; s < 2; s++)
            {
                if (colourPose?.ankleUV?.Length == 4 &&
                    colourPose.TryVector(6+s,10+s,.67f,out var down) &&
                    colourPose.TryVector(7-s,11-s,.55f,out var opposite))
                {
                    var uv = new Vector2(colourPose.ankleUV[s*2],colourPose.ankleUV[s*2+1]);
                    bool weightPossible = down.y < -.46f && down.normalized.y < -.72f && down.y < opposite.y+.135f;
                    soleWitness[s].Observe(uv,colourPose.capturedMs,weightPossible);
                    soleMissing[s] = 0;
                }
                else if ((soleMissing[s] += dt) > .20f) soleWitness[s].Reset();
                var leg = supports[s];
                bool seenChain = TryColourLeg(s, out Vector3 thigh, out Vector3 shin);
                leg.opticalWeight = Mathf.MoveTowards(leg.opticalWeight, seenChain ? 1 : 0, dt * (seenChain ? 12 : 9));
                if (seenChain)
                {
                    float follow = 1 - Mathf.Exp(-30 * dt);
                    leg.opticalThigh = Vector3.Slerp(leg.opticalThigh, thigh, follow).normalized;
                    leg.opticalShin = Vector3.Slerp(leg.opticalShin, shin, follow).normalized;
                }
                opticalArm[s] = false;
                if (colourPose == null || !colourPose.TryVector(s, 4+s, .63f, out var ray)) continue;
                float chain = .51f;
                if (colourPose.TryVector(s, 2+s, .50f, out var upper) &&
                    colourPose.TryVector(2+s, 4+s, .50f, out var fore))
                    chain = Mathf.Clamp(upper.magnitude+fore.magnitude, .40f, .67f);
                if (ray.magnitude > chain*1.09f) continue;
                opticalRay[s] = CameraVector(ray) * (sourceArmLength[s]/chain);
                opticalArm[s] = true;
            }
            Vector3 origin = Measure(body, JointType.ShoulderSpine, out int core);
            Vector3 wl = Measure(body,Wrists[0],out int lq)-origin;
            Vector3 wr = Measure(body,Wrists[1],out int rq)-origin;
            Vector3 ol = Measure(body,Shoulders[0],out _) + opticalRay[0]-origin;
            Vector3 oright = Measure(body,Shoulders[1],out _) + opticalRay[1]-origin;
            if (opticalArm[0] && opticalArm[1] && !armIdentity.ColourContinuous(ol,oright,dt))
                opticalArm[0] = opticalArm[1] = false;
            for (int side = 0; side < 2; ++side)
            {
                if (opticalArm[side] && colourPose.TryVector(side, 4 + side, .76f, out var measuredRay))
                    restingHands[side].Observe(measuredRay, colourPose.capturedMs, now);
            }
            armIdentity.Observe(wl,wr,core > 0 && lq==2 && rq==2,dt,ol,oright,opticalArm[0] && opticalArm[1]);
            var k0 = Measure(body, Knees[0], out int q0); var a0 = Measure(body, Ankles[0], out int q1);
            var k1 = Measure(body, Knees[1], out int q2); var a1 = Measure(body, Ankles[1], out int q3);
            var h0 = Measure(body, Hips[0], out int q4); var h1 = Measure(body, Hips[1], out int q5);
            Vector3 cue = default;
            bool seen = colourPose != null && colourPose.TryVector(11, 10, .68f, out cue);
            legIdentity.Observe(k0,a0,k1,a1,h0,h1, q0==2 && q1==2 && q2==2 && q3==2 && q4>0 && q5>0,
                dt, CameraVector(cue), seen);
            Vector3 bodyRight = Vector3.ProjectOnPlane(h1 - h0, Vector3.up);
            if (q4 == 0 || q5 == 0 || bodyRight.sqrMagnitude < .01f) bodyRight = sourceRight;
            bodyRight.Normalize();
            float across = Vector3.Dot((a1-a0)*(legIdentity.Swapped ? -1 : 1), bodyRight);
            bool crosses = q1==2 && q3==2 && across < -.035f &&
                (!seen || Vector3.Dot(CameraVector(-cue),bodyRight) < -.02f);
            crossTime = Mathf.Clamp(crossTime + (crosses ? dt : -2*dt), 0, .24f);
        }

        bool TryColourLeg(int side, out Vector3 thigh, out Vector3 shin)
        {
            thigh = shin = default;
            if (colourPose == null ||
                !colourPose.TryVector(6 + side, 8 + side, .72f, out var upper) ||
                !colourPose.TryVector(8 + side, 10 + side, .72f, out var lower)) return false;
            if (upper.magnitude is < .20f or > .68f || lower.magnitude is < .20f or > .68f) return false;
            thigh = MapSensorOffset(CameraVector(upper)).normalized;
            shin = MapSensorOffset(CameraVector(lower)).normalized;
            return true;
        }

        void SampleColourLeg(SkeletonBody body, float dt)
        {
            colourIntent = -1;
            var packet = handReceiver != null && handReceiver.IsReceiving ? handReceiver.LatestFrame : null;
            var cue = packet?.leg;
            if (cue != null && cue.Matches(body.id, packet.timestampMs, handReceiver.AgeSeconds))
            {
                Vector3 hip = Measure(body, Hips[cue.side], out int quality);
                if (quality == 2)
                {
                    Vector3 Direction(float[] v) => receiver.transform.TransformDirection(
                        receiver.ToLocalDirection(new Vector3(v[0],v[1],v[2]))).normalized;
                    // RGB supplies directions. The metric hip and the player's
                    // own segment scale stay anchored in the depth skeleton.
                    if (colourSide != cue.side) colourBlend = 0;
                    colourSide = cue.side;
                    colourHip = hip;
                    colourBendView = cue.bendView;
                    colourKnee = colourHip + Direction(cue.thigh) * (sourceLegLength * .51f);
                    colourAnkle = colourKnee + Direction(cue.shin) * (sourceLegLength * .49f);
                    if (cue.capturedMs != previousColourStamp)
                    {
                        long gap = cue.capturedMs - previousColourStamp;
                        if (previousColourSide == cue.side && gap is > 0 and <= 185 &&
                            cue.lift > .47f && cue.lift - previousColourLift > .09f &&
                            Vector3.ProjectOnPlane(colourAnkle - hip,Vector3.up).magnitude > sourceLegLength * .22f)
                            colourIntent = cue.side;
                        previousColourStamp = cue.capturedMs;
                        previousColourLift = cue.lift;
                        previousColourSide = cue.side;
                    }
                    float weight = Mathf.SmoothStep(0, 1, Mathf.InverseLerp(.18f, .54f, cue.lift)) *
                        Mathf.InverseLerp(.51f, .78f, cue.score);
                    colourBlend = Mathf.MoveTowards(colourBlend, weight, dt * 19f);
                    return;
                }
            }
            colourBlend = Mathf.MoveTowards(colourBlend, 0, dt * 8f);
            if (colourBlend <= 0) colourSide = -1;
        }

        Vector3 LegObservation(SkeletonBody body, JointType type, out int quality)
        {
            JointType source = type;
            if (armIdentity.Swapped)
                source = type switch { JointType.LeftWrist => JointType.RightWrist, JointType.RightWrist => JointType.LeftWrist,
                    JointType.LeftElbow => JointType.RightElbow, JointType.RightElbow => JointType.LeftElbow,
                    JointType.LeftHand => JointType.RightHand, JointType.RightHand => JointType.LeftHand, _ => type };
            if (legIdentity.Swapped)
                source = type switch { JointType.LeftKnee => JointType.RightKnee, JointType.RightKnee => JointType.LeftKnee,
                    JointType.LeftFoot => JointType.RightFoot, JointType.RightFoot => JointType.LeftFoot, _ => source };
            Vector3 observed = Measure(body, source, out quality);
            if (legIdentity.Ambiguous && (type == Ankles[0] || type == Ankles[1]))
                quality = Mathf.Min(quality, 1);
            if (colourSide < 0 || (type != Knees[colourSide] && type != Ankles[colourSide])) return observed;
            Vector3 colour = type == Knees[colourSide] ? colourKnee : colourAnkle;
            if (quality == 0 && colourBlend < .45f) return observed;
            observed = quality == 0 ? colour : Vector3.Lerp(observed, colour, colourBlend);
            if (colourBlend >= .66f) quality = 2;
            return observed;
        }

        Vector3 DesiredHip()
        {
            Vector3 delta = StationOffset(Point(JointType.BaseSpine) - sensorHip);
            delta.y -= groundReference.Tilt(Point(JointType.BaseSpine) - sensorHip);
            var desired = baseHip + delta * legScale;
            desired.y = baseHip.y + Mathf.Clamp((delta.y < 0 ? -confirmedDrop : delta.y) * legScale,
                -.57f, jumpEvidence ? .32f : .055f);
            desired.y = Mathf.Max(FloorHeight() + .38f, desired.y);
            return desired;
        }

        Vector3 StationOffset(Vector3 delta) => modelRight * Vector3.Dot(delta, stationRight) +
            Vector3.up * delta.y + modelDepth * (flipArmDepth ? 1 : -1) * Vector3.Dot(delta, stationDepth);

        float AnkleLift(int side) => Point(Ankles[side]).y - supports[side].sourceHome.y -
            groundReference.Offset - groundReference.Tilt(Point(Ankles[side]) - sourceFloorPoint);

        void UpdateVerticalEvidence(float dt)
        {
            Vector3 pelvis = Point(JointType.BaseSpine);
            float rise = pelvis.y - sensorHip.y - groundReference.Tilt(pelvis - sensorHip);
            float shortestDrop = float.PositiveInfinity;
            int above = 0, seen = 0;
            int lowSide = AnkleLift(0) <= AnkleLift(1) ? 0 : 1;
            bool bothSeen = Joint(Ankles[0]).Measured && Joint(Ankles[1]).Measured;
            if (bothSeen && supports[lowSide].hadSample)
            {
                Vector3 low = Point(Ankles[lowSide]);
                Vector3 velocity = (low - supports[lowSide].lastMeasured) / dt;
                float height = low.y - supports[lowSide].sourceHome.y;
                if (!jumpEvidence && rise < .09f && Mathf.Abs(velocity.y) < .30f &&
                    Joint(Hips[lowSide]).Measured && Point(Hips[lowSide]).y - low.y > sourceLegLength * .76f)
                    groundReference.ObserveSlope(low - sourceFloorPoint, height, dt);
                groundReference.Observe(height - groundReference.Tilt(low - sourceFloorPoint),
                    Vector3.ProjectOnPlane(velocity, Vector3.up).magnitude, velocity.y, rise, dt);
            }
            for (int side = 0; side < 2; ++side)
            {
                var foot = Joint(Ankles[side]);
                if (!foot.Measured) continue;
                float lift = AnkleLift(side);
                if (lift > .085f) above++;
                if (lift > .10f) continue;
                shortestDrop = Mathf.Min(shortestDrop, lift - rise);
                seen++;
            }
            float lowLift = AnkleLift(lowSide), highLift = AnkleLift(1 - lowSide);
            jumpEvidence = takeoff.Step(rise, lowLift, highLift,
                bothSeen && colourBlend < .40f && Joint(JointType.BaseSpine).Measured, dt);
            if (colourPose?.ankleUV?.Length == 4 && colourPose.pelvisUV?.Length == 2 &&
                colourPose.score[10] > .70f && colourPose.score[11] > .70f && Joint(JointType.BaseSpine).Measured)
            {
                float distance = Mathf.Abs(Vector3.Dot(pelvis-receiver.transform.position, stationDepth));
                bool raisedLeg = colourPose.TryVector(10,11,.70f,out var gap) &&
                    Mathf.Abs(gap.y) > .25f*sourceLegLength;
                float floorFoot = bothSeen ? Mathf.Min(Point(Ankles[0]).y,Point(Ankles[1]).y) : float.NaN;
                bool usable = opticalFlight.Observe(colourPose.capturedMs, Mathf.Max(colourPose.ankleUV[1],colourPose.ankleUV[3]),
                    colourPose.pelvisUV[1], colourPose.torsoHeight, pelvis.y, sourceLegLength*.62f,
                    distance, floorFoot, jumpEvidence || raisedLeg);
                if (usable) jumpEvidence = opticalFlight.Flying;
            }
            else if (colourPose == null) opticalFlight.Reset();
            bilateralOcclusion = above == 2 && rise < -.055f;
            confirmedDrop = LiveBalance.PelvisDrop(-rise, shortestDrop, seen > 0, confirmedDrop);
            SelectBearingFoot(lowSide, lowLift, highLift, dt);
        }

        void SelectBearingFoot(int lowSide, float lowLift, float highLift, float dt)
        {
            if (jumpEvidence) { bearingSide = -1; bearingAge = 0; return; }
            bearingAge += dt;
            int swing = movePlayer.IsKick && movePlayer.Weight > .08f ? movePlayer.Side :
                colourSide >= 0 && colourBlend > .4f ? colourSide : -1;
            if (swing >= 0)
            {
                if (bearingSide != 1 - swing) bearingAge = 0;
                bearingSide = 1 - swing;
                return;
            }
            bool left = Joint(Ankles[0]).Measured, right = Joint(Ankles[1]).Measured;
            if ((!left && !right) || bilateralOcclusion) return;
            int candidate = lowSide;
            if (left != right)
            {
                int visible = left ? 0 : 1;
                candidate = coherentLift[visible] && AnkleLift(visible) > .16f ? 1-visible : visible;
            }
            else if (bearingSide >= 0 && highLift - lowLift < .065f)
            {
                var hip = game.LimitCameraDriver(Slot, DesiredHip());
                var current = supports[bearingSide];
                bool overextended = Vector3.ProjectOnPlane(RestFoot(bearingSide, hip) - current.contact.Anchor,
                    Vector3.up).magnitude > current.reach * .32f;
                candidate = overextended && bearingAge > .22f ? 1-bearingSide : bearingSide;
            }
            if (bearingSide == candidate || (bearingSide >= 0 && bearingAge < .085f)) return;
            bearingSide = candidate; bearingAge = 0;
        }

        Vector3 IntentAxes(Vector3 mapped, int side) =>
            new Vector3(Vector3.Dot(mapped, modelRight) * (side == 0 ? -1f : 1f), mapped.y,
                        Vector3.Dot(mapped, modelDepth));

        void ForEachFoot(int side, Vector3 root, float dt, float now)
        {
            var support = supports[side];
            var ankle = Joint(Ankles[side]);
            var limited = game.LimitCameraDriver(Slot, root);
            bool observed = ankle.Measured && !bilateralOcclusion;
            float clearance = 0;
            if (observed && Joint(Ankles[1-side]).Measured && !jumpEvidence &&
                Joint(Knees[side]).Measured && Joint(Hips[side]).Measured)
            {
                float restGap = side == 0 ? restAnkleDifference : -restAnkleDifference;
                float gap = ankle.Position.y - Point(Ankles[1-side]).y - restGap;
                // Floor slope fits can drift as a player traverses the capture area.
                // For a held foot use the simultaneous ankle gap and hysteresis.
                float release = support.clearance > .044f ? .082f : .116f;
                if (gap < sourceLegLength * release) gap = 0;
                float shortening = 1 - (Point(Hips[side]).y - ankle.Position.y) / sourceLegLength;
                clearance = LiveAnatomy.LiftEvidence(gap, AnkleLift(side), shortening, sourceLegLength) * legScale;
            }
            if (!jumpEvidence && support.opticalWeight > .64f && supports[1-side].opticalWeight > .64f)
            {
                var otherLeg = supports[1-side];
                float relativeY = support.upperLength * support.opticalThigh.y + support.lowerLength * support.opticalShin.y;
                float oppositeY = otherLeg.upperLength * otherLeg.opticalThigh.y + otherLeg.lowerLength * otherLeg.opticalShin.y;
                float rise = relativeY - oppositeY;
                float opticalClearance = LiveAnatomy.LiftEvidence(rise, rise, 1 + relativeY / support.reach, support.reach);
                if (soleWitness[side].Planted && opticalClearance < .125f) opticalClearance = 0;
                clearance = Mathf.Lerp(clearance, opticalClearance, support.opticalWeight * otherLeg.opticalWeight);
            }
            support.clearance = Mathf.MoveTowards(support.clearance, clearance, dt * (clearance > support.clearance ? 2.8f : 3.6f));
            support.measuredBend = observed && Joint(Hips[side]).Measured && Joint(Knees[side]).Measured;
            if (support.measuredBend)
            {
                Vector3 thigh = Point(Knees[side]) - Point(Hips[side]);
                Vector3 shin = ankle.Position - Point(Knees[side]);
                support.legSpan = LiveBalance.LegSpan(thigh, shin, support.upperLength, support.lowerLength);
            }
            if (!observed)
            {
                support.quietFoot = 0;
                legIntent[side].Step(default, false, true, dt);
                if (now - support.lastSeen >= .12f)
                {
                    support.travel.Reset();
                    if (soleWitness[side].Planted && support.gaitActive && !jumpEvidence &&
                        !(movePlayer.IsKick && movePlayer.Side == side))
                    {
                        support.target = support.gait.Position;
                        support.target.y = support.modelHome.y;
                        support.lift = 0;
                        support.contact.BearWeight(support.target);
                        return;
                    }
                    SupportMissingFoot(side, limited, dt);
                }
                return;
            }
            support.lastSeen = now;
            if (!support.hadSample) support.lastMeasured = ankle.Position;
            support.hadSample = true;
            if (support.hidden)
            {
                support.stepFrom = support.target;
                support.regain = .18f;
                support.hidden = support.stepping = false;
            }
            Vector3 modelDelta = StationOffset(ankle.Position - support.sourceHome);
            support.lift = Mathf.Clamp(AnkleLift(side), -.045f, sourceLegLength * 1.45f);
            bool onFloor = !jumpEvidence && soleWitness[side].Planted &&
                !(side == colourSide && colourBlend > .43f) && !(movePlayer.IsKick && movePlayer.Side == side);
            Vector3 step = Vector3.ProjectOnPlane(ankle.Position - support.lastMeasured, Vector3.up);
            float speed = step.magnitude / dt;
            support.travel.Observe(ankle.Position*legScale,dt);
            bool quietStance = !jumpEvidence && !coherentLift[side] && support.measuredBend &&
                speed < .23f && Mathf.Abs(ankle.Position.y - support.lastMeasured.y) < dt * .26f &&
                Point(Hips[side]).y-ankle.Position.y > sourceLegLength * .74f &&
                Mathf.Abs(AnkleLift(side)-AnkleLift(1-side)) < .18f;
            support.quietFoot = quietStance ? support.quietFoot+dt : 0;
            onFloor |= colourPose == null && support.quietFoot >= .19f &&
                !(movePlayer.IsKick && movePlayer.Side == side);
            if (support.clearance > .037f) onFloor = false;
            if (onFloor) support.lift = 0;
            if (ankle.Measured && speed > .16f)
                support.stepDirection = Vector3.Lerp(support.stepDirection, StationOffset(step / dt), .38f);
            support.lastMeasured = ankle.Position;
            // The pelvis owns arena travel. Feet move relative to it in the
            // current facing frame, including after the opponent moves sideways.
            Vector3 pelvis = Point(JointType.BaseSpine);
            Vector3 stance = support.modelHome - baseHip + modelDelta * legScale -
                StationOffset(pelvis-sensorHip)*legScale;
            if (Joint(JointType.BaseSpine).Measured && !legIdentity.Ambiguous)
            {
                float lateral = Vector3.Dot(ankle.Position-Point(JointType.BaseSpine), stationRight) * legScale;
                stance += modelRight * .78f * (lateral - Vector3.Dot(stance, modelRight));
            }
            if (support.opticalWeight > 0)
            {
                // Use segment directions on this rig's own lengths. This also supplies
                // stance width when the SDK merged the two ankles on a landing.
                Vector3 hipOffset = MapSensorOffset(Point(Hips[side]) - pelvis) * legScale;
                Vector3 opticalStance = hipOffset + support.opticalThigh * support.upperLength +
                    support.opticalShin * support.lowerLength;
                stance = Vector3.Lerp(stance, opticalStance, .88f * support.opticalWeight);
            }
            support.target = limited + liveFacing * Vector3.ProjectOnPlane(stance, Vector3.up);
            support.target.y = support.modelHome.y + Mathf.Max(0, support.lift * legScale);
            // The camera can report a plausible ankle from an older body pose
            // as its pelvis leaves the image. The shoe stays within the reach
            // of this hip even while the arena clamps the player's travel.
            Vector3 neutral = RestFoot(side, limited);
            var offset = Vector3.ProjectOnPlane(support.target - neutral, Vector3.up);
            support.target += Vector3.ClampMagnitude(offset, support.reach * .80f) - offset;
            if (support.regain > 0)
            {
                support.regain = Mathf.Max(0, support.regain - dt);
                support.target = Vector3.Lerp(support.stepFrom, support.target, Mathf.SmoothStep(0, 1, 1 - support.regain / .18f));
            }
            var anchor = support.target;
            anchor.y = support.modelHome.y;
            if ((side == bearingSide || onFloor) && support.clearance < .038f)
            {
                support.lift = 0;
                support.target.y = anchor.y;
                // A foot that was swinging between the two observations lands
                // here. A turn alone must not drag the planted anchor along.
                support.contact.BearWeight(anchor);
            }
            else support.contact.Observe(anchor, support.lift, speed, ankle.Measured, dt);
            Vector3 local = IntentAxes(MapSensorOffset((ankle.Position - Point(JointType.BaseSpine)) -
                (support.sourceHome - sensorHip)), side);
            local.y = support.lift;
            if (Joint(Knees[side]).Measured && Joint(Hips[side]).Measured &&
                Point(Knees[side]).y - Point(Hips[side]).y - kneeRest[side] > sourceLegLength * .10f)
                chamberAt[side] = now;
            // A step can move the ankle quickly across the screen. A lifted
            // knee and relative clearance distinguish a kick from travelling.
            var other = Joint(Ankles[1 - side]);
            float otherLift = other.Measured ? AnkleLift(1 - side) : supports[1 - side].lift;
            bool chamber = now - chamberAt[side] < .24f && support.lift - otherLift > .075f && !jumpEvidence;
            var intent = legIntent[side].Step(local / sourceLegLength, true, true, dt, liftedKnee: chamber);
            if (now > support.opticalAxisUntil)
                AcceptKick(intent, side, now, Vector3.Distance(ankle.Position, Point(Hips[side])) / sourceLegLength);
        }

        void AcceptKick(LiveMove intent, int side, float now, float reach, bool recovering = false)
        {
            if (!Calibrated || trackingHeld || now < blendUntil) return;
            if (intent == LiveMove.None || now - lastKickAt[side] < .53f) return;
            if (movePlayer.Trigger(intent, side, now, reach, recovering: recovering)) lastKickAt[side] = now;
        }

        Vector3 RestFoot(int side, Vector3 hip)
        {
            var support = supports[side];
            Vector3 result = hip + BodyFacing * Vector3.ProjectOnPlane(support.modelHome - baseHip, Vector3.up);
            result.y = support.modelHome.y;
            return result;
        }

        // Re-place one hidden foot only when its last support no longer fits
        // under the moving pelvis. A stationary torso does not run a walk cycle.
        void SupportMissingFoot(int side, Vector3 hip, float dt)
        {
            var s = supports[side];
            if (!s.hidden)
            {
                s.hidden = true;
                s.target = Vector3.Lerp(s.target, s.contact.Anchor, s.contact.Weight);
            }
            var neutral = RestFoot(side, hip);
            var travel = Vector3.ProjectOnPlane(neutral - s.target, Vector3.up);
            if (!s.stepping && !supports[1 - side].stepping &&
                (travel.magnitude > s.reach * .23f || s.target.y > neutral.y + .045f))
            {
                if (side == bearingSide && !supports[1-side].contact.Planted) return;
                if (side == bearingSide) { bearingSide = 1-side; bearingAge = 0; }
                s.stepFrom = s.target;
                s.stepTo = neutral + Vector3.ClampMagnitude(travel * .23f, .065f);
                s.fallbackDuration = Mathf.Clamp(.19f + .44f*travel.magnitude/s.reach, .21f, .54f);
                s.stepTime = 0;
                s.stepping = true;
                s.contact.Reset(s.target, false);
            }
            if (s.stepping)
            {
                s.stepTime += dt;
                float phase = Mathf.Clamp01(s.stepTime / s.fallbackDuration);
                Vector3 stride = s.stepTo-s.stepFrom;
                int direction = LiveActionPlayer.GaitDirection(stride, liveFacing*modelDepth);
                Vector2 curve = LiveActionPlayer.GaitSample(direction,phase);
                s.target = Vector3.Lerp(s.stepFrom, s.stepTo, curve.x) +
                    Vector3.up * (curve.y * Vector3.ProjectOnPlane(stride,Vector3.up).magnitude);
                if (phase >= 1) { s.stepping = false; s.contact.Reset(s.target, true); }
            }
            else if (!s.contact.Planted)
            {
                s.target.y = Mathf.MoveTowards(s.target.y, neutral.y, dt * .85f);
                if (s.target.y <= neutral.y + .003f) s.contact.Reset(s.target, true);
            }
            s.lift = Mathf.Max(0, s.target.y - neutral.y);
        }

        Quaternion BodyFacing => Quaternion.AngleAxis(hipTurn, Vector3.up) * liveFacing;

        bool ReadHeading(JointType left, JointType right, Vector3 reference, int colourIndex, out float yaw)
        {
            Vector3 axis = Vector3.ProjectOnPlane(Point(right) - Point(left), Vector3.up);
            bool valid = Joint(left).Measured && Joint(right).Measured && axis.magnitude > reference.magnitude * .46f;
            if (colourPose != null && colourPose.TryVector(colourIndex, colourIndex+1, .74f, out var across))
            {
                Vector3 seen = Vector3.ProjectOnPlane(CameraVector(across), Vector3.up);
                if (seen.magnitude > reference.magnitude * .50f)
                {
                    axis = valid && Vector3.Dot(axis.normalized, seen.normalized) > .40f ?
                        Vector3.Slerp(axis.normalized, seen.normalized, .72f) : seen;
                    valid = true;
                }
            }
            yaw = valid ? Vector3.SignedAngle(MapSensorOffset(reference), MapSensorOffset(axis), Vector3.up) : 0;
            return valid;
        }

        void RenderStablePose(float now)
        {
            float dt = Mathf.Clamp(now - lastRenderStateAt, 0, .05f);
            lastRenderStateAt = now;
            var bones = actor.Bones;
            var wanted = game.LimitCameraDriver(Slot, DesiredHip());
            if (now - lastSampleAt > .24f)
                for (int side = 0; side < 2; ++side)
                    if (!supports[side].contact.Planted || supports[side].hidden)
                        SupportMissingFoot(side, wanted, dt);
            foreach (var support in supports) support.contact.Blend(dt);
            float supportWeight = Mathf.Max(supports[0].Load, supports[1].Load);
            Vector3 first = supports[0].Anchor + .40f * (supports[0].facing * supports[0].toeOffset);
            Vector3 second = supports[1].Anchor + .40f * (supports[1].facing * supports[1].toeOffset);
            if (solesSampled && supports[0].Load > .75f && lastSole[0]-FloorHeight() < .022f)
                first += lastAnkle[0]-supports[0].Anchor;
            if (solesSampled && supports[1].Load > .75f && lastSole[1]-FloorHeight() < .022f)
                second += lastAnkle[1]-supports[1].Anchor;
            if (supports[0].Load < .30f) first = second;
            if (supports[1].Load < .30f) second = first;
            Vector3 upper = liveFacing * MapSensorOffset(Point(JointType.ShoulderSpine)-Point(JointType.BaseSpine));
            Vector3 center = wanted + Vector3.ClampMagnitude(Vector3.ProjectOnPlane(upper, Vector3.up), .28f) * .28f;
            bool transferring = footwork.RecentLead >= 0 || jumpEvidence;
            Vector3 balanced = LiveBalance.KeepOverSupport(center, first, second,
                jumpEvidence ? 0 : supportWeight, transferring ? .13f : .065f);
            balanceOffset = Vector3.MoveTowards(balanceOffset, Vector3.ClampMagnitude(balanced-center,
                transferring ? .14f : .26f), 1.25f * dt);
            wanted += balanceOffset;
            DriveFromStance(bones, ref wanted, now, dt);
            if (haveTravelHip && dt > .0001f)
                legVelocity = Vector3.Lerp(legVelocity, Vector3.ClampMagnitude(
                    Vector3.ProjectOnPlane(liveHip-lastTravelHip, Vector3.up)/dt, 2.6f), 1-Mathf.Exp(-14f*dt));
            haveTravelHip = true; lastTravelHip = liveHip;
            wanted = game.LimitCameraDriver(Slot, wanted);
            liveHip = Vector3.Lerp(liveHip, wanted, 1 - Mathf.Exp(-dt * 24f));
            if (DirectionToOpponent(liveHip, out var toward))
                liveFacing = Quaternion.RotateTowards(liveFacing, FaceDirection(modelDepth, toward), 175f * dt);
            if (now - lastSampleAt < .20f)
            {
                bool hipsSeen = ReadHeading(Hips[0], Hips[1], sourceHipRight, 6, out float hips);
                bool chestSeen = ReadHeading(Shoulders[0], Shoulders[1], sourceRight * .41f, 0, out float chest);
                hipTurn = LiveAnatomy.Heading(hipTurn, hips, hipsSeen, chest, chestSeen, 255f, dt);
                chestTurn = LiveAnatomy.Heading(chestTurn, chest, chestSeen, hips, hipsSeen, 320f, dt);
                chestTurn = hipTurn + Mathf.Clamp(Mathf.DeltaAngle(hipTurn, chestTurn), -57f, 57f);
            }
            Vector3 forward = BodyFacing * modelDepth;
            bones[0].position = liveHip;
            bones[0].rotation = liveFacing * Quaternion.AngleAxis(hipTurn, Vector3.up) * bindRotations[0];
            Vector3 lumbar = MapSensorOffset(Point(JointType.MidSpine) - Point(JointType.BaseSpine));
            Vector3 torso = MapSensorOffset(Point(JointType.ShoulderSpine) - Point(JointType.MidSpine));
            if (lumbar.sqrMagnitude > .018f)
                lowerTilt = Quaternion.RotateTowards(lowerTilt, Tilt(baseline[0], lumbar, 23f), 105f * dt);
            if (torso.sqrMagnitude > .018f)
                chestTilt = Quaternion.RotateTowards(chestTilt, Tilt(baseline[1], torso, 27f), 115f * dt);
            bones[1].rotation = liveFacing * lowerTilt * Quaternion.AngleAxis(Mathf.Lerp(hipTurn, chestTurn, .42f), Vector3.up)
                * bindRotations[1];
            bones[2].rotation = liveFacing * chestTilt * Quaternion.AngleAxis(chestTurn, Vector3.up) * bindRotations[2];
            // The torso can lean as the pelvis drops. Extra neck pitch/roll
            // is limited relative to it so an unstable head estimate does not
            // amplify that lean again.
            Vector3 head = Point(JointType.Head) - Point(JointType.Neck);
            if (Joint(JointType.Head).Measured && Joint(JointType.Neck).Measured &&
                head.magnitude > headLength * .60f && head.magnitude < headLength * 1.45f &&
                now - lastSampleAt < .20f)
            {
                var target = Tilt(torso, MapSensorOffset(head), 17f);
                headTilt = Quaternion.RotateTowards(headTilt, liveFacing * target * Quaternion.Inverse(liveFacing), 95f * dt);
            }
            bones[3].rotation = headTilt * bones[2].rotation * (Quaternion.Inverse(bindRotations[2]) * bindRotations[3]);
            bones[4].rotation = bones[3].rotation * (Quaternion.Inverse(bindRotations[3]) * bindRotations[4]);

            // Absolute baselines each frame keep IK and the following
            // secondary clothing pass from accumulating prior corrections.
            for (int i = 11; i < bones.Length; ++i) bones[i].rotation = BodyFacing * bindRotations[i];
            for (int side = 0; side < 2; ++side) SolveLiveArm(bones, side, now, dt);
            movePlayer.Apply(actor, forward, now);
            MatchTorsoIncline(bones, now, dt);
            if (movePlayer.Weight > 0 && supportWeight > .5f)
            {
                Vector3 shifted = bones[0].position;
                shifted.y = Mathf.Lerp(shifted.y, liveHip.y, .74f * supportWeight);
                bones[0].position = shifted;
            }
            if (game.CameraDuel != null)
            {
                Vector3 lean = game.CameraDuel.Reaction(Slot, now);
                if (lean.sqrMagnitude > .0001f)
                {
                    Vector3 axis = Vector3.Cross(Vector3.up, lean.normalized);
                    bones[1].rotation = Quaternion.AngleAxis(lean.magnitude * .38f, axis) * bones[1].rotation;
                    bones[2].rotation = Quaternion.AngleAxis(lean.magnitude * .62f, axis) * bones[2].rotation;
                }
            }
            bones[0].position = game.LimitCameraDriver(Slot, bones[0].position);
            SolveLiveFeet(bones, forward, dt);
            for (int side = 0; side < 2; ++side)
            {
                int arm = 5 + side * 3;
                Vector3 targetRay = bones[arm + 2].position - bones[arm].position;
                Vector3 pole = (bones[arm + 1].position - bones[arm].position).normalized;
                if (aimReady[side] && movePlayer.Weight > 0)
                {
                    float confidence = 1 - Mathf.SmoothStep(0, 1, Mathf.Clamp01((now - lastWristAt[side] - .035f) / .12f));
                    bool striking = !movePlayer.IsKick && movePlayer.Side == side;
                    float w = confidence * movePlayer.Weight * (striking ? .23f : .91f);
                    Vector3 measured = liveFacing * lastAim[side];
                    if (striking && targetRay.sqrMagnitude > .001f && measured.sqrMagnitude > .001f)
                    {
                        // Guide the direction of a committed animation. Its extension,
                        // impact and recovery keep their measured timing through occlusion.
                        targetRay = Vector3.RotateTowards(targetRay, measured.normalized * targetRay.magnitude,
                            w * 1.30f, 0);
                    }
                    else targetRay = Vector3.Lerp(targetRay, measured, w);
                    pole = Vector3.Lerp(pole, liveFacing * rememberedElbow[side], w);
                }
                int layer = movePlayer.Side >= 0 ? movePlayer.Serial : 0;
                Vector3 joined = liveFacing * armJoins[side].Apply(
                    Quaternion.Inverse(liveFacing) * targetRay, layer, now);
                PoseClavicle(bones, side, dt);
                if (movePlayer.Weight > 0 || (targetRay-joined).sqrMagnitude > .000001f)
                    HumanoidLimbIK.Solve(bones[arm],bones[arm+1],bones[arm+2],bones[arm].position+joined,pole);
            }
            if (game.CameraDuel == null) PoseLiveHands(bones, now);
        }

        void PoseClavicle(Transform[] bones, int side, float dt)
        {
            Transform clavicle = actor.Clavicle(side);
            if (clavicle == null) return;
            int arm = 5 + 3 * side;
            Quaternion chest = bones[2].rotation * Quaternion.Inverse(bindRotations[2]);
            Vector3 upper = Quaternion.Inverse(chest) * (bones[arm+1].position - bones[arm].position);
            Quaternion swing = LiveAnatomy.ClavicleSwing(upper, side == 0 ? -modelRight : modelRight, modelDepth);
            Quaternion parent = clavicle.parent.rotation;
            Quaternion target = Quaternion.Inverse(parent) * chest * swing * Quaternion.Inverse(chest) * parent * clavicleRest[side];
            // Move the shoulder socket while preserving the arm and wrist directions already solved by the clip/IK.
            Quaternion solvedArm = bones[arm].rotation;
            clavicle.localRotation = Quaternion.RotateTowards(clavicle.localRotation, target, 150f * dt);
            bones[arm].rotation = solvedArm;
        }

        void MatchTorsoIncline(Transform[] bones, float now, float dt)
        {
            Vector3 left = default, right = default, across = default;
            bool measured = colourPose != null && now < colourPoseUntil &&
                colourPose.TryVector(6,0,.73f,out left) && colourPose.TryVector(7,1,.73f,out right) &&
                colourPose.TryVector(6,7,.73f,out across);
            Vector3 up = MapSensorOffset(CameraVector((left+right)*.5f));
            measured &= up.y > .17f && up.sqrMagnitude is > .04f and < .64f;
            torsoTrust = Mathf.MoveTowards(torsoTrust, measured ? 1 : 0, dt * (measured ? 14 : 7));
            if (torsoTrust <= 0) return;
            if (measured)
            {
                up = Vector3.RotateTowards(Vector3.up, up.normalized, 41f*Mathf.Deg2Rad, 0);
                torsoUp = Vector3.RotateTowards(torsoUp, up, 250f*Mathf.Deg2Rad*dt, 0);
                float bank = Mathf.Atan2(across.y, Vector3.ProjectOnPlane(across,Vector3.up).magnitude)*Mathf.Rad2Deg;
                pelvisBank = Mathf.MoveTowards(pelvisBank, Mathf.Clamp(bank,-21f,21f), 145f*dt);
            }
            Vector3 direction = liveFacing * torsoUp;
            Vector3 hipAxis = bones[15].position - bones[11].position;
            Vector3 lateral = Vector3.ProjectOnPlane(hipAxis,Vector3.up);
            if (lateral.sqrMagnitude > .003f)
            {
                float current = Mathf.Atan2(hipAxis.y,lateral.magnitude)*Mathf.Rad2Deg;
                bones[0].rotation = Quaternion.AngleAxis(torsoTrust * Mathf.Clamp(pelvisBank-current,-23f,23f),
                    Vector3.Cross(lateral, Vector3.up).normalized) * bones[0].rotation;
            }
            // Aim the shoulder midpoint above the actual hip midpoint. Sharing
            // this correction lets the pelvis and rib cage incline together.
            Vector3 hips = (bones[11].position + bones[15].position)*.5f;
            Vector3 shoulders = (bones[5].position + bones[8].position)*.5f;
            Quaternion aim = Quaternion.FromToRotation(shoulders-hips, direction);
            bones[0].rotation = Quaternion.Slerp(Quaternion.identity,aim,.36f*torsoTrust) * bones[0].rotation;
            hips = (bones[11].position + bones[15].position)*.5f;
            shoulders = (bones[5].position + bones[8].position)*.5f;
            Vector3 endpoint = hips + direction * Vector3.Distance(shoulders,hips);
            var spine = bones[1];
            Quaternion spineAim = Quaternion.FromToRotation(shoulders-spine.position, endpoint-spine.position);
            spine.rotation = Quaternion.Slerp(Quaternion.identity,
                Quaternion.RotateTowards(Quaternion.identity,spineAim,33f),torsoTrust) * spine.rotation;
        }

        void FinishLiveContacts()
        {
            if (!Calibrated || trackingHeld || !hasStablePose || actor == null) return;
            float now = Time.unscaledTime;
            ConstrainPalms(actor.Bones,liveFacing*modelDepth);
            PoseLiveHands(actor.Bones, now);
            for (int side = 0; side < 2; side++)
            {
                int arm = 5 + 3*side;
                Vector3 ray = actor.Bones[arm+2].position - actor.Bones[arm].position;
                armJoins[side].Record(Quaternion.Inverse(liveFacing)*ray,now);
            }
            if (now >= blendUntil) SaveRenderedPose();
            PublishStrike(actor.Bones,now);
        }

        void ConstrainPalms(Transform[] bones, Vector3 forward)
        {
            float now = Time.unscaledTime, dt = now-lastContactAt;
            if (dt < .0001f) return;
            bool continuous = dt <= .09f;
            var other = game.Actors[1-Slot]?.Bones;
            Vector3 torso = .5f*(bones[5].position+bones[8].position), pelvis = bones[0].position;
            float width = Vector3.Distance(bones[5].position,bones[8].position);
            float chestRadius = Mathf.Clamp(.53f*width,.115f,.175f);
            float headRadius = Mathf.Clamp(.44f*width,.12f,.16f);
            Vector3 head = bones[4].position + .48f*(bones[4].position-bones[3].position);
            Vector3 separation = bones[7].position-bones[10].position;
            Vector3 separate = separation.sqrMagnitude > .0004f ? separation.normalized : -(liveFacing*modelRight);
            separate *= .5f*Mathf.Max(0,.087f-separation.magnitude);
            Vector3 approach = other == null ? -forward :
                Vector3.ProjectOnPlane(pelvis-other[0].position,Vector3.up).normalized;
            for (int s=0; s<2; s++)
            {
                int upper = 5+3*s;
                Transform forearm = bones[upper + 1], palm = bones[upper + 2];
                Quaternion grip = Quaternion.Inverse(forearm.rotation) * palm.rotation;
                Vector3 shoulder = bones[upper].position;
                Vector3 outward = liveFacing*modelRight*(s==0 ? -1 : 1);
                Vector3 guard = (forward+.40f*outward).normalized;
                for (int pass=0; pass<2; pass++)
                {
                    Vector3 elbow = bones[upper+1].position, wrist = bones[upper+2].position;
                    Vector3 handOffset = (wrist-elbow).normalized*.065f;
                    Vector3 tip = wrist+handOffset;
                    Vector3 target = tip + (pass==0 ? (s==0 ? separate : -separate) : Vector3.zero);
                    target = LiveBodySurface.Outside(target,pelvis,torso,chestRadius+.035f,guard,false);
                    target = LiveBodySurface.Outside(target,head,head,headRadius+.035f,guard,false);
                    Vector3 pole = LiveBodySurface.Outside(elbow,pelvis,torso,chestRadius+.018f,outward,false);
                    if (other != null && (pelvis-other[0].position).sqrMagnitude < 1.35f)
                    {
                        float breadth = Vector3.Distance(other[5].position,other[8].position);
                        float bodyShell = Mathf.Clamp(.53f*breadth+.036f,.16f,.198f);
                        float faceShell = Mathf.Clamp(.42f*breadth+.031f,.138f,.166f);
                        Vector3 face = other[4].position + .48f*(other[4].position-other[3].position);
                        Vector3 upperChest = .5f*(other[5].position+other[8].position);
                        target = continuous ? LiveBodySurface.Slide(priorGlove[s],target,other[0].position,upperChest,bodyShell,approach)
                            : LiveBodySurface.Outside(target,other[0].position,upperChest,bodyShell,approach,false);
                        target = continuous ? LiveBodySurface.Slide(priorGlove[s],target,face,face,faceShell,approach)
                            : LiveBodySurface.Outside(target,face,face,faceShell,approach,false);
                        pole = LiveBodySurface.Outside(pole,other[0].position,upperChest,bodyShell-.012f,approach,false);
                        for (int arm=5;arm<=8;arm+=3)
                        {
                            Vector3 e=other[arm+1].position, w=other[arm+2].position;
                            Vector3 glove=w+(w-e).normalized*.065f;
                            target=LiveBodySurface.Outside(target,e,glove,.077f,approach,false);
                            Vector3 mid=(elbow+wrist)*.5f;
                            Vector3 clear=LiveBodySurface.Outside(mid,e,w,.061f,approach,false);
                            pole+=clear-mid;
                        }
                    }
                    if ((target-tip).sqrMagnitude < .000002f && (pole-elbow).sqrMagnitude < .000004f) break;
                    HumanoidLimbIK.Solve(bones[upper],bones[upper+1],bones[upper+2],target-handOffset,pole-shoulder);
                }
                // The limb solver keeps its endpoint's world rotation for foot IK.
                // A contact correction should carry the player's grip with the forearm.
                palm.rotation = forearm.rotation * grip;
                priorGlove[s] = palm.position+(palm.position-forearm.position).normalized*.065f;
            }
            lastContactAt = now;
        }

        void PoseLiveHands(Transform[] bones, float now)
        {
            float dt = Mathf.Clamp(now-lastHandPoseAt, 0, .05f);
            lastHandPoseAt = now;
            var packet = handReceiver != null && handReceiver.IsReceiving && handReceiver.AgeSeconds < .15f
                ? handReceiver.LatestFrame : null;
            actor.handPoseOverridden = actor.wristOverridden = true;
            for (int side = 0; side < 2; ++side)
            {
                int wrist = 7 + side * 3, forearm = wrist - 1;
                Transform shoulder = bones[forearm - 1];
                Vector3 target = Quaternion.Inverse(liveFacing) * (bones[wrist].position - shoulder.position);
                Vector3 displayed = restingHands[side].Sample(target, now, dt, !movePlayer.IsKick && movePlayer.Side == side);
                if ((displayed - target).sqrMagnitude > .00000025f)
                    HumanoidLimbIK.Solve(shoulder, bones[forearm], bones[wrist], shoulder.position + liveFacing * displayed,
                        bones[forearm].position - shoulder.position);
                Vector3 ray = bones[wrist].position - bones[forearm].position;
                Quaternion frame = forearms[side].Step(ray, forearmAxes[side], BodyFacing * bindRotations[forearm], dt);
                bones[forearm].rotation = frame;
                float guarded = GuardedGrip(side);
                float active = !movePlayer.IsKick && movePlayer.Side == side ? movePlayer.Weight : 0;
                // All poses in the duel have one owner for wrist rotation. The hand
                // channel can still locate an occluded wrist and report finger closure.
                float roll = Mathf.Lerp(7f * guarded, movePlayer.IsHook ? 4f : 0f, active);
                wristRoll[side] = Mathf.MoveTowards(wristRoll[side], roll, 75f * dt);
                bones[wrist].rotation = frame * Quaternion.AngleAxis(wristRoll[side] * (side == 0 ? 1 : -1),
                    forearmAxes[side]) * Quaternion.Inverse(bindRotations[forearm]) * bindRotations[wrist];
                float closure = Mathf.Lerp(.21f, .80f, guarded);
                if (packet?.hands != null)
                    foreach (var hand in packet.hands)
                        if (hand.IsLeft == (side == 0) && !hand.Repeated && hand.confidence >= .78f && hand.Grip >= 0)
                            closure = Mathf.Clamp01(hand.Grip);
                actor.EaseUnseenGrip(side, Mathf.Lerp(closure, .98f, active), dt);
            }
        }

        float GuardedGrip(int side)
        {
            Vector3 reach = IntentAxes(lastAim[side], side) / Mathf.Max(.15f, sourceArmLength[side] * armScale[side]);
            return Mathf.InverseLerp(-.80f, -.28f, reach.y) * Mathf.InverseLerp(.04f, .29f, reach.z);
        }

        static Quaternion Tilt(Vector3 reference, Vector3 direction, float limit)
        {
            if (reference.sqrMagnitude < 1e-6f || direction.sqrMagnitude < 1e-6f) return Quaternion.identity;
            return Quaternion.RotateTowards(Quaternion.identity, Quaternion.FromToRotation(reference, direction), limit);
        }

        void SolveLiveArm(Transform[] bones, int side, float now, float dt)
        {
            int upper = 5 + side * 3;
            if (Joint(Wrists[side]).Initialized && Joint(Shoulders[side]).Initialized)
            {
                Vector3 aim = armTargets[side].Ready ? armTargets[side].Sample(now-lastWristAt[side])
                    : MapSensorOffset(Point(Wrists[side]) - Point(Shoulders[side])) * armScale[side];
                Quaternion torsoHeading = Quaternion.AngleAxis(chestTurn, Vector3.up);
                Vector3 torsoForward = torsoHeading * modelDepth;
                float back = Vector3.Dot(aim, torsoForward);
                if (back < -.19f) aim += torsoForward * (-.19f - back);
                float lost = Mathf.SmoothStep(0, 1, Mathf.Clamp01((now - lastWristAt[side] - .23f) / .40f));
                Vector3 guard = modelRight * (side == 0 ? -.13f : .13f) + modelDepth * .23f + Vector3.down * .10f;
                aim = Vector3.Lerp(aim, torsoHeading * guard, lost);
                lastAim[side] = aimReady[side]
                    ? Vector3.Lerp(lastAim[side], aim, 1 - Mathf.Exp(-38f * dt)) : aim;
                aimReady[side] = true;
                if (Joint(Elbows[side]).Measured && Joint(Wrists[side]).Measured)
                {
                    Vector3 direction = MapSensorOffset(Point(Elbows[side]) - Point(Shoulders[side]));
                    Vector3 bend = Vector3.ProjectOnPlane(direction, aim.normalized);
                    // Near extension, landmarks provide little evidence for the bend plane.
                    float armLength = sourceArmLength[side] * armScale[side];
                    if (bend.magnitude > sourceArmLength[side]*.14f && aim.magnitude < armLength*.975f)
                        rememberedElbow[side] = Vector3.RotateTowards(rememberedElbow[side], bend.normalized,
                            dt*Mathf.Lerp(3.8f,8f,Mathf.Clamp01(strokes[side].Speed/4)),0);
                }
            }
            else
            {
                lastAim[side] = modelRight * (side == 0 ? -.07f : .07f) + modelDepth * .21f + Vector3.down * .15f;
                aimReady[side] = true;
            }
            Quaternion torsoFrame = Quaternion.AngleAxis(chestTurn, Vector3.up) * liveFacing;
            bones[upper].rotation = torsoFrame * bindRotations[upper];
            bones[upper + 1].rotation = torsoFrame * bindRotations[upper + 1];
            if (aimReady[side])
                HumanoidLimbIK.Solve(bones[upper], bones[upper + 1], bones[upper + 2],
                    bones[upper].position + liveFacing * lastAim[side], liveFacing * rememberedElbow[side]);
            // If a bend is close to a straight line, the stored arm is still
            // in front of the chest and does not flip its elbow direction.
        }

        void DriveFromStance(Transform[] bones, ref Vector3 wanted, float now, float dt)
        {
            Vector3 correction = Vector3.zero;
            float total = 0;
            if (jumpEvidence) lastFlightAt = now;
            int misplaced = -1;
            Vector3 axis = Vector3.ProjectOnPlane(bones[15].position-bones[11].position,Vector3.up).normalized;
            if (solesSampled && !jumpEvidence && now-lastFlightAt < .95f && colourPose != null &&
                colourPose.TryVector(10,11,.73f,out var shoes) && colourPose.TryVector(6,7,.73f,out var hips))
            {
                Vector3 opticalRight = Vector3.ProjectOnPlane(hips,Vector3.up).normalized;
                float required = Vector3.Dot(shoes,opticalRight)*legScale;
                float current = Vector3.Dot(lastAnkle[1]-lastAnkle[0],axis);
                // A foot may have been pinned while the other shoe was still
                // crossing it in the image. Release just the ankle that missed
                // its observed landing position, keeping the opposite shoe loaded.
                if (required > .26f && required-current > .115f &&
                    colourPose.TryVector(6,10,.73f,out var left) && colourPose.TryVector(7,11,.73f,out var right))
                {
                    float leftError = Vector3.Dot(lastAnkle[0]-bones[11].position,axis) -
                        Vector3.Dot(left,opticalRight)*legScale;
                    float rightError = Vector3.Dot(right,opticalRight)*legScale -
                        Vector3.Dot(lastAnkle[1]-bones[15].position,axis);
                    misplaced = rightError > leftError ? 1 : 0;
                }
            }
            for (int side = 0; side < 2; side++)
            {
                var leg = supports[side];
                leg.landingCorrection = Mathf.MoveTowards(leg.landingCorrection, side == misplaced ? 1 : 0,
                    dt * (side == misplaced ? 15 : 6));
                var foot = Joint(Ankles[side]);
                bool observed = solesSampled && now - lastSampleAt < .16f &&
                    foot.Measured && Joint(JointType.BaseSpine).Measured && !legIdentity.Ambiguous;
                bool moving = leg.travel.Speed > .43f && !soleWitness[side].Planted;
                bool leaving = jumpEvidence || leg.landingCorrection > .12f || leg.clearance > .054f || leg.lift > .11f ||
                    (movePlayer.IsKick && movePlayer.Side == side && movePlayer.Weight > .14f) || moving;
                bool quiet = soleWitness[side].Planted || leg.quietFoot > .012f || leg.travel.Still;
                bool settled = quiet && leg.Load > .55f && lastSole[side] - FloorHeight() < .035f;
                Vector3 relative = StationOffset(Point(JointType.BaseSpine) - foot.Position) * legScale;
                leg.stance.Step(liveHip, relative, bones[14 + side * 4].position,
                    observed, settled, leaving, dt);
                float w = leg.stance.Weight * (jumpEvidence ? 0 : leg.Load);
                if (w <= 0) continue;
                correction += w * Vector3.ProjectOnPlane(leg.stance.Root - wanted, Vector3.up);
                total += w;
            }
            if (total > 0)
                wanted += Vector3.ClampMagnitude(correction / Mathf.Max(1, total), .145f) * .86f;
        }

        void SolveLiveFeet(Transform[] bones, Vector3 forward, float dt)
        {
            var soles = Soles();
            float floor = FloorHeight();
            if (!movePlayer.IsKick || jumpEvidence) kickRelease = 1;
            else if (movePlayer.Serial != transferSerial)
            {
                transferSerial = movePlayer.Serial;
                int side = movePlayer.Side;
                landingGap = Mathf.Max(0, lastSole[1 - side] - floor);
                takeoffAnchor = lastAnkle[side];
                kickRelease = solesSampled && landingGap > .022f && lastSole[side] - floor < .018f ? 0 : 1;
            }
            // If the new kicking foot is the only one on the floor, finish
            // loading its partner before releasing it. Use last frame's shoe
            // surfaces so the result is independent of the IK loop order.
            if (kickRelease < 1)
            {
                landingGap = Mathf.MoveTowards(landingGap, 0, 2.25f * dt);
                if (landingGap < .006f) kickRelease = Mathf.MoveTowards(kickRelease, 1, dt / .065f);
            }
            float drop = 0f, bendDrop = 0f, bendWeight = 0f, minimumDrop = -.16f;
            for (int side = 0; side < 2; side++)
            {
                var support = supports[side];
                Vector3 hip = bones[11 + side * 4].position;
                Vector3 anchor = LiveBalance.ReachableAnchor(support.Anchor, hip, support.reach);
                Vector3 distance = hip - anchor;
                float maxY = Mathf.Sqrt(Mathf.Max(0, support.reach * support.reach - distance.x * distance.x - distance.z * distance.z));
                float weight = support.Load * (movePlayer.IsKick && movePlayer.Side == side ? 1 - movePlayer.Weight : 1);
                drop = Mathf.Max(drop, Mathf.Clamp(distance.y - maxY, 0, .145f) * weight);
                if (!jumpEvidence && (weight > .55f || support.gaitActive))
                {
                    // The trailing ankle still needs to be reachable as the
                    // sole unloads. Its actual clearance changes continuously;
                    // an abrupt loss of contact weight must not lift the torso.
                    Vector3 ankle = support.Anchor;
                    ankle.y = support.gaitActive ? Mathf.Max(support.modelHome.y,ankle.y) : support.modelHome.y;
                    minimumDrop = Mathf.Max(minimumDrop,Mathf.Lerp(-.16f,
                        LiveBalance.PelvisDropForShoe(hip,ankle,support.reach),support.gaitActive ? 1f : weight));
                }
                if (support.measuredBend && !support.hidden && lastRenderStateAt - lastSampleAt < .16f)
                {
                    float stanceSpan = Mathf.Max(support.legSpan, support.reach *
                        Mathf.Lerp(.94f, .46f, Mathf.InverseLerp(.055f, .34f, confirmedDrop)));
                    float y = Mathf.Sqrt(Mathf.Max(0, stanceSpan * stanceSpan -
                        distance.x * distance.x - distance.z * distance.z));
                    weight *= side == bearingSide ? 1 : .28f;
                    bendDrop += (distance.y - y) * weight;
                    bendWeight += weight;
                }
            }
            if (bendWeight > .30f)
            {
                float squat = Mathf.InverseLerp(.08f, .30f, confirmedDrop);
                // A falsely low pelvis needs to rise again. Keep the camera's
                // independently confirmed deep crouch while restoring a long support leg.
                drop = Mathf.Max(drop - Mathf.Lerp(.16f, .025f, squat),
                    Mathf.Clamp(bendDrop / bendWeight, -Mathf.Lerp(.16f,.025f,squat), .055f));
            }
            float targetDrop = jumpEvidence ? 0 : Mathf.Max(drop,minimumDrop);
            // A bilateral observation determines how high the active rig's hips sit
            // above its lower shoe. A stale world anchor must not pull a standing
            // performer down into a squat after a fast lateral step.
            float pair = Mathf.Min(supports[0].opticalWeight, supports[1].opticalWeight);
            float leftY = bones[11].position.y + supports[0].OpticalLeg.y - supports[0].modelHome.y;
            float rightY = bones[15].position.y + supports[1].OpticalLeg.y - supports[1].modelHome.y;
            if (!jumpEvidence && pair > 0)
                targetDrop = Mathf.Lerp(targetDrop, Mathf.Clamp(Mathf.Min(leftY,rightY), -.22f, .24f), pair);

            if (!jumpEvidence && pair > .55f)
            {
                for (int side = 0; side < 2; side++)
                {
                    var leg = supports[side];
                    if (leg.observedWeight < .55f || leg.observed.Contact < .84f || !soleWitness[side].Planted) continue;
                    float required = LiveBalance.PelvisDropForShoe(bones[11+4*side].position,
                        leg.observed.Position, leg.reach);
                    targetDrop = Mathf.Max(targetDrop, required);
                }
            }
            float rate = confirmedDrop > .10f ? 1.65f : targetDrop < supportDrop && !jumpEvidence ? .65f : 1.05f;
            supportDrop = Mathf.MoveTowards(supportDrop,targetDrop,dt*Mathf.Lerp(rate,2.65f,pair));
            bones[0].position -= Vector3.up * supportDrop;
            soleLift = -supportDrop;
            soleTilt = soleResidual = soleYaw = toeFix = 0;
            for (int side = 0; side < 2; ++side)
            {
                int upper = 11 + side * 4, foot = upper + 2;
                var support = supports[side];
                Vector3 thighOrigin = bones[upper].position;
                Vector3 authoredLeg = bones[foot].position - thighOrigin;
                Vector3 authoredThigh = bones[upper+1].position - thighOrigin;
                Vector3 outward = BodyFacing * modelRight * (side == 0 ? -1 : 1);
                Vector3 proposed = Vector3.Lerp(support.target, support.contact.Anchor, support.contact.Weight);
                bool kicking = movePlayer.IsKick && movePlayer.Side == side && movePlayer.Weight > .01f;
                if (kicking)
                {
                    float authored = support.measuredBend && !support.hidden ? .74f : 1f;
                    Vector3 pivotHip = bones[upper].position;
                    proposed = pivotHip + Vector3.Slerp(proposed - pivotHip, bones[foot].position - pivotHip, movePlayer.Weight * authored);
                }
                float ground = kicking ? support.contact.Weight * (1 - movePlayer.Weight) : support.contact.Weight;
                bool carriesKick = !jumpEvidence && movePlayer.IsKick && movePlayer.Side != side &&
                    (movePlayer.Weight > .01f || kickRelease < 1);
                float optical = side == colourSide && !jumpEvidence && !carriesKick ? colourBlend : 0;
                if (carriesKick)
                {
                    // A kick can be identified between depth samples, before
                    // the previous swing foot has been marked as load-bearing.
                    ground = kickRelease < 1 ? 1 : Mathf.Max(ground, movePlayer.Weight);
                    Vector3 loaded = proposed;
                    loaded.y = support.modelHome.y + (kickRelease < 1 ? landingGap : 0);
                    proposed = Vector3.Lerp(proposed, loaded, ground);
                }
                ground *= 1 - optical;
                if (ground > 0)
                {
                    Vector3 reachable = LiveBalance.ReachableAnchor(proposed, bones[upper].position, support.reach);
                    float width = Vector3.Dot(reachable - bones[0].position, outward);
                    float minimum = Mathf.Lerp(.045f,-.16f,Mathf.SmoothStep(0,1,crossTime/.14f));
                    reachable += outward * Mathf.Clamp(minimum - width, 0, .15f);
                    proposed = Vector3.Lerp(proposed, reachable, ground);
                }
                if (!kicking && crossTime < .075f && optical < .30f && !jumpEvidence)
                {
                    Vector3 outside = outward;
                    float offset = Vector3.Dot(proposed-bones[0].position,outside);
                    proposed += outside * Mathf.Clamp(.034f-offset,0,.24f);
                }
                float witness = support.measuredBend && !support.hidden && lastRenderStateAt - lastSampleAt < .16f ?
                    Mathf.SmoothStep(0, 1, Mathf.InverseLerp(.11f, .40f, support.lift)) * (1 - ground) : 0;
                if (witness > 0)
                {
                    Vector3 direction = liveFacing * MapSensorOffset(Point(Ankles[side]) - Point(Hips[side]));
                    Vector3 limb = LiveBalance.SwingLeg(direction, bones[foot].position - bones[upper].position,
                        kicking ? .18f * movePlayer.Weight : 0, support.legSpan);
                    proposed = bones[upper].position + Vector3.Slerp(proposed - bones[upper].position, limb, witness);
                }
                if (optical > 0)
                {
                    Vector3 seen = liveFacing * MapSensorOffset(colourAnkle - colourHip);
                    float length = LiveBalance.LegSpan(colourKnee - colourHip, colourAnkle - colourKnee,
                        support.upperLength, support.lowerLength);
                    Vector3 current = proposed - bones[upper].position;
                    proposed = bones[upper].position + LiveBalance.SwingLeg(current, seen, optical,
                        Mathf.Lerp(current.magnitude, length, optical));
                }
                if (kicking && authoredLeg.sqrMagnitude > .001f)
                {
                    // Keep the captured hip-knee-ankle relationship through chamber,
                    // reach and recoil. A reliable observed foot can steer the whole
                    // chain; one ambiguous endpoint cannot straighten the knee.
                    Vector3 measured = proposed - thighOrigin;
                    float authority = Mathf.Lerp(.90f, .61f, Mathf.Max(optical * colourBendView, witness));
                    Quaternion steer = Quaternion.RotateTowards(Quaternion.identity,
                        Quaternion.FromToRotation(authoredLeg, measured), 30f);
                    Vector3 prior = steer * authoredLeg;
                    authoredThigh = steer * authoredThigh;
                    proposed = thighOrigin + Vector3.Lerp(measured, prior, authority * movePlayer.Weight);
                }
                if (kicking)
                {
                    // A high-confidence shoe can still cover its own knee. At
                    // contact borrow the captured performer's changing reach
                    // along the observed line, then allow a continuous recoil.
                    Vector3 limb = proposed - bones[upper].position;
                    float length = support.upperLength + support.lowerLength;
                    float prior = movePlayer.Extension * (1 - optical * colourBendView);
                    float span = Mathf.Lerp(limb.magnitude, Mathf.Max(limb.magnitude, movePlayer.SourceReach * length), prior);
                    if (support.swingSerial == movePlayer.Serial)
                        span = Mathf.Clamp(span, support.swingSpan - length * 4.8f * dt, support.swingSpan + length * 6f * dt);
                    support.swingSpan = span;
                    support.swingSerial = movePlayer.Serial;
                    proposed = bones[upper].position + limb.normalized * span;
                }
                else support.swingSerial = -1;
                if (kickRelease < 1 && side == movePlayer.Side)
                {
                    proposed = Vector3.Lerp(takeoffAnchor, proposed, Mathf.SmoothStep(0, 1, kickRelease));
                    ground = Mathf.Max(ground, 1 - kickRelease);
                }
                bool clearLift = support.lift > sourceLegLength*.25f && coherentLift[side] &&
                    (support.legSpan < support.reach*.86f || support.lift > sourceLegLength*.37f);
                support.freeLegTime = clearLift ? Mathf.Min(.16f,support.freeLegTime+dt)
                    : Mathf.Max(0,support.freeLegTime-2*dt);
                bool gait = !support.hidden && !kicking && !carriesKick && !jumpEvidence &&
                    optical < .22f && support.freeLegTime < .065f;
                support.gaitActive = gait;
                if (gait)
                {
                    Vector3 hipPosition = bones[upper].position;
                    bool still = soleWitness[side].Planted || support.travel.Still;
                    if (still && solesSampled)
                        still = Vector3.ProjectOnPlane(hipPosition-support.gait.Position,Vector3.up).magnitude < .76f*support.reach;
                    Vector3 destination = support.travel.Speed < .20f ?
                        LiveBalance.ReachableAnchor(support.target,hipPosition,support.reach) :
                        hipPosition + Vector3.ClampMagnitude(Vector3.ProjectOnPlane(
                            support.target-hipPosition,Vector3.up),support.reach*.66f);
                    Vector3 across = outward;
                    if (crossTime < .09f)
                        destination += across * Mathf.Clamp(.053f - Vector3.Dot(destination-bones[0].position,across),0,.20f);
                    // A stationary image point can belong to the previous step. Once
                    // the bilateral leg solve sees a different stance, catch up with a step.
                    if (support.opticalWeight > .72f && Vector3.ProjectOnPlane(
                        destination - support.gait.Position, Vector3.up).magnitude > .17f * support.reach)
                        still = false;
                    proposed = support.gait.Step(destination,support.modelHome.y,forward,
                        support.reach,supports[1-side].gait.CanSupport,still,dt,support.travel.Speed,
                        support.clearance);
                    ground = support.gait.Contact;
                }
                else
                {
                    Vector3 current = solesSampled ? lastAnkle[side] : proposed;
                    support.gait.Reset(current,support.modelHome.y);
                }
                if (support.clearance > .018f && !gait && !kicking && !carriesKick && !jumpEvidence)
                {
                    proposed.y = Mathf.Max(proposed.y, support.modelHome.y + support.clearance);
                    ground *= 1-Mathf.InverseLerp(.018f,.052f,support.clearance);
                }
                // Use the two visible, scaled bone chains together. Feet are relative
                // to the current hip during travel and attach to the arena on contact.
                // The same solution supplies the next frame's support for the pelvis.
                float chain = pair;
                if (chain > .01f)
                {
                    float height = Mathf.Max(0, (side == 0 ? leftY - rightY : rightY - leftY));
                    bool fixedSole = soleWitness[side].Planted;
                    if (fixedSole && height < .13f) height = 0;
                    if (jumpEvidence) height += opticalFlight.Flying ? opticalFlight.Height*legScale : Mathf.Max(0, liveHip.y-baseHip.y);
                    Vector3 opticalEnd = thighOrigin + liveFacing * support.OpticalLeg;
                    support.observed.Step(opticalEnd, support.modelHome.y, height, fixedSole && !jumpEvidence,
                        support.reach, dt);
                    // Visible endpoints steer swing reach, while the captured wind-up,
                    // leg plane and recovery still define an identified kick.
                    float committed = kicking ? movePlayer.Weight : 0;
                    Vector3 visible = support.observed.Position;
                    float w = chain * (1 - .50f * committed);
                    if (support.landingCorrection > 0)
                        visible += Vector3.ProjectOnPlane(opticalEnd-visible, Vector3.up) * support.landingCorrection;
                    proposed = Vector3.Lerp(proposed, visible, w);
                    ground = Mathf.Lerp(ground, support.observed.Contact, w);
                    if (kicking) ground *= 1-movePlayer.Weight;
                }
                else support.observed.Reset();
                support.observedWeight = chain * (kicking ? 1-movePlayer.Weight : 1);
                if (jumpEvidence) ground = 0;
                bool air = ground < .4f || (carriesKick && kickRelease < 1 && landingGap > .018f);
                if (side == 0) soleAirLeft = air; else soleAirRight = air;

                bool pivoting = gait ? support.gait.Swinging : ground < .75f;
                float stepYaw = 0;
                if (pivoting && support.stepDirection.sqrMagnitude > .045f)
                {
                    Vector3 travel = support.stepDirection;
                    if (Vector3.Dot(travel, forward) < 0) travel = -travel;
                    stepYaw = Mathf.Clamp(Vector3.SignedAngle(forward, travel, Vector3.up), -24f, 24f) * .62f;
                }
                Quaternion shoeHeading = Quaternion.AngleAxis(stepYaw, Vector3.up) * BodyFacing;
                float turnGap = Quaternion.Angle(support.facing, shoeHeading);
                float turnRate = pivoting ? 245f : turnGap > 17f ? 155f : 30f;
                support.facing = Quaternion.RotateTowards(support.facing, shoeHeading, turnRate * dt);
                Vector3 plantedToe = support.facing * support.toeOffset;
                Vector3 clipToe = Vector3.ProjectOnPlane(bones[foot + 1].position - bones[foot].position, Vector3.up);
                float authoredTurn = Vector3.SignedAngle(plantedToe, clipToe, Vector3.up);
                float pivot = Mathf.Clamp(authoredTurn, -30f, 30f) * movePlayer.Weight;
                support.pivot = Mathf.Lerp(support.pivot, pivot, 1 - Mathf.Exp(-17f * dt));
                float propulsion = takeoff.Push;
                if (legVelocity.sqrMagnitude > .035f && !jumpEvidence)
                {
                    float trailing = Vector3.Dot(Vector3.ProjectOnPlane(thighOrigin - proposed, Vector3.up),
                        legVelocity.normalized) / support.reach;
                    propulsion = Mathf.Max(propulsion, Mathf.InverseLerp(.11f,.42f,trailing)
                        * Mathf.InverseLerp(.17f,.62f,legVelocity.magnitude) * support.stance.Weight * .64f);
                }
                float measuredPitch = 0;
                if (colourPose?.shoeScore?.Length == 2 && colourPose.shoePitch?.Length == 2 &&
                    colourPose.shoeScore[side] > .70f && lastRenderStateAt < colourPoseUntil)
                    measuredPitch = Mathf.Clamp(colourPose.shoePitch[side], 0, 44);
                float heel = Mathf.Clamp((turnGap + Mathf.Abs(pivot) - 8f) * .25f, 0, 13f) * ground;
                heel = Mathf.Max(heel, Mathf.Max(54f*takeoff.Push, Mathf.Lerp(25f,44f,measuredPitch/44f) * propulsion));
                if (jumpEvidence) heel = Mathf.Max(heel, Mathf.Max(measuredPitch, support.roll - 108f*dt));
                support.roll = Mathf.Lerp(support.roll, heel, 1 - Mathf.Exp(-(takeoff.Push > .15f ? 48f : 20f) * dt));
                var yaw = Quaternion.AngleAxis(support.pivot, Vector3.up);
                var rollAxis = Vector3.Cross(Vector3.up, yaw * plantedToe);
                var pivotTurn = Quaternion.AngleAxis(support.roll, rollAxis.normalized) * yaw;
                proposed += (plantedToe - pivotTurn * plantedToe) * ground;
                Vector3 axis = (proposed - bones[upper].position).normalized;
                if (support.measuredBend && !support.hidden && !kicking && !gait && lastRenderStateAt - lastSampleAt < .16f)
                {
                    float currentSpan = Vector3.Distance(proposed, bones[upper].position);
                    proposed += axis * (Mathf.Clamp(support.legSpan - currentSpan, -.045f, .045f) * (1 - ground));
                }
                var knee = Joint(Knees[side]);
                var hip = Joint(Hips[side]);
                Vector3 hint = liveFacing * MapSensorOffset(knee.Position - hip.Position);
                if (!knee.Measured || !hip.Measured) hint = Vector3.zero;
                if (support.opticalWeight > 0)
                    hint = Vector3.Lerp(hint, liveFacing * support.opticalThigh * support.upperLength, support.opticalWeight);
                if (optical > 0)
                    hint = Vector3.Lerp(hint, liveFacing * MapSensorOffset(colourKnee - colourHip), optical);
                float priorWeight = kicking ? .85f * movePlayer.Weight : .28f * movePlayer.Weight;
                hint = Vector3.Lerp(hint, authoredThigh, priorWeight);
                float crossing = Mathf.SmoothStep(0, 1, crossTime / .16f);
                float load = jumpEvidence ? 0 : Mathf.Clamp01(ground);
                float active = kicking ? movePlayer.Weight : 0;
                if (pair > .25f && load < .85f)
                {
                    // Scale both measured bones first. Directional clipping alone
                    // silently changes the knee angle during a fast swing.
                    Vector3 ray = proposed - thighOrigin;
                    float span = support.OpticalLeg.magnitude;
                    if (ray.sqrMagnitude > .001f)
                        proposed = thighOrigin + ray.normalized * Mathf.Lerp(ray.magnitude, span,
                            pair * (1-load) * (1-.28f*active));
                }
                Vector3 delta = LiveAnatomy.LegTarget(proposed-thighOrigin, forward, outward,
                    support.upperLength, support.lowerLength, load, crossing, active);
                proposed = thighOrigin + delta;
                bool seenShoe = colourPose?.ankleUV?.Length == 4 && colourPose.score[10+side] >= .67f &&
                    lastRenderStateAt < colourPoseUntil;
                Vector2 pixel = seenShoe ? new Vector2(colourPose.ankleUV[side*2], colourPose.ankleUV[side*2+1]) : default;
                bool visiblyUp = jumpEvidence || support.landingCorrection > .12f || active > .16f || (seenShoe && !soleWitness[side].Planted &&
                    support.clearance > support.reach * .18f);
                bool quietShoe = soleWitness[side].Planted;
                bool settled = solesSampled && quietShoe && lastSole[side] < floor+.023f && ground > .70f &&
                    Vector3.ProjectOnPlane(lastAnkle[side] - proposed, Vector3.up).sqrMagnitude < .012f;
                proposed = support.pin.Apply(proposed, lastAnkle[side], support.modelHome.y, pixel,
                    seenShoe, settled, visiblyUp, dt);
                load = Mathf.Max(load, support.pin.Weight);
                if (support.pin.Weight > .6f) { if (side == 0) soleAirLeft = false; else soleAirRight = false; }
                delta = proposed - thighOrigin;
                support.solvedPole = LiveAnatomy.HingePole(delta, forward, yaw * plantedToe, hint,
                    support.solvedPole, load * (1-active), kicking && movePlayer.IsSideKick, dt);
                if (load < .95f)
                {
                    Quaternion hipLimit = LiveAnatomy.LimitSwingHip(delta, support.solvedPole, forward, outward,
                        support.upperLength, support.lowerLength, kicking && movePlayer.IsSideKick);
                    hipLimit = Quaternion.Slerp(Quaternion.identity, hipLimit, 1-load);
                    proposed = thighOrigin + hipLimit * delta;
                    support.solvedPole = hipLimit * support.solvedPole;
                }
                HumanoidLimbIK.Solve(bones[upper], bones[upper + 1], bones[foot], proposed, support.solvedPole);
                if (!kicking) FollowAnkle(bones, side);
                Quaternion swing = bones[foot].rotation;
                var flat = support.facing * bindRotations[foot];
                float ankleRange = kicking ? 49f : gait ? 16f : Mathf.Lerp(29f, 45f, optical);
                swing = Quaternion.RotateTowards(flat, swing, ankleRange);
                float toeWeight = jumpEvidence || takeoff.Push > .10f ? Mathf.Max(ground, Mathf.InverseLerp(1,9,support.roll)) : ground;
                bones[foot].rotation = Quaternion.Slerp(swing, pivotTurn * flat, toeWeight);
                PairToe(bones, side);
            }
            if (soles == null) return;
            // Use actual shoe surfaces on both imported rigs. When the heel is
            // already at maximum leg reach, lowering its IK target alone has
            // no effect; solve the common pelvis height before either leg.
            soles.ReadSoleHeights(out float left, out float right);
            Vector3 leftAnkle = bones[13].position, rightAnkle = bones[17].position;
            float SurfaceCorrection(int side, float height)
            {
                var leg = supports[side];
                bool air = side == 0 ? soleAirLeft : soleAirRight;
                bool landing = kickRelease < 1 && side != movePlayer.Side;
                if (jumpEvidence && opticalFlight.Flying)
                {
                    // Only the lower shoe measures common flight clearance.
                    // The other foot keeps its own chamber and swing trajectory.
                    if (height > Mathf.Min(left,right)+.055f) return Mathf.Clamp(floor-height, 0, .085f);
                    return Mathf.Clamp(floor + opticalFlight.Height*legScale-height, -.11f, .15f);
                }
                if (takeoff.Landing > .05f && !opticalFlight.Flying)
                {
                    float clearance = Mathf.Max(0, AnkleLift(side)-Mathf.Min(AnkleLift(0),AnkleLift(1))) * legScale;
                    float correction = Mathf.Clamp(floor+clearance-height, -.16f, .085f);
                    return Mathf.Lerp(Mathf.Max(0,correction), correction, takeoff.Landing);
                }
                if (air && !landing)
                {
                    if (!jumpEvidence && !movePlayer.IsKick && leg.gaitActive && leg.opticalWeight < .25f &&
                        leg.clearance > .05f)
                        return Mathf.Clamp(floor + leg.clearance - height, -.08f, .08f);
                    return Mathf.Clamp(floor-height, 0, .085f);
                }
                return Mathf.Clamp(floor + (landing ? landingGap : 0) - height, -.13f, .09f);
            }
            leftAnkle.y += SurfaceCorrection(0, left);
            rightAnkle.y += SurfaceCorrection(1, right);
            Vector3 LockHorizontal(Vector3 ankle, Support leg)
            {
                var anchor = leg.pin.Anchor;
                anchor.y = ankle.y;
                return Vector3.Lerp(ankle, anchor, leg.pin.Weight);
            }
            leftAnkle = LockHorizontal(leftAnkle, supports[0]);
            rightAnkle = LockHorizontal(rightAnkle, supports[1]);
            // Hold the toe in world space while the heel can roll around it.
            Vector3 StanceAnkle(int side, Vector3 ankle)
            {
                var leg = supports[side];
                Vector3 fixedToe = leg.stance.Toe - bones[14 + side*4].position;
                return ankle + Vector3.ClampMagnitude(Vector3.ProjectOnPlane(fixedToe, Vector3.up), .20f)
                    * leg.stance.Weight;
            }
            leftAnkle = StanceAnkle(0, leftAnkle);
            rightAnkle = StanceAnkle(1, rightAnkle);
            Vector3 shift = Vector3.zero;
            if (!jumpEvidence && !soleAirLeft && !soleAirRight && !movePlayer.IsKick && pair > .55f)
            {
                shift = LiveAnatomy.ShiftBetweenFeet(bones[11].position-leftAnkle, bones[15].position-rightAnkle,
                    supports[0].OpticalLeg.magnitude, supports[1].OpticalLeg.magnitude);
                shift *= pair * Mathf.Min(supports[0].Load, supports[1].Load);
            }
            pairedSupportShift = Vector3.MoveTowards(pairedSupportShift, shift, 1.65f*dt);
            bones[0].position = game.LimitCameraDriver(Slot, bones[0].position+pairedSupportShift);
            float adjust = 0;
            if (!jumpEvidence)
            {
                if (!soleAirLeft && (left-floor > .004f || supports[0].pin.Weight > .8f)) adjust = Mathf.Max(adjust, LiveBalance.PelvisDropForShoe(bones[11].position, leftAnkle, supports[0].reach));
                if (!soleAirRight && (right-floor > .004f || supports[1].pin.Weight > .8f)) adjust = Mathf.Max(adjust, LiveBalance.PelvisDropForShoe(bones[15].position, rightAnkle, supports[1].reach));
            }
            if (!jumpEvidence && pair > .3f)
            {
                float preferred = 0, sum = 0, reachFloor = -.14f;
                for (int side = 0; side < 2; side++)
                {
                    var leg = supports[side];
                    bool air = side == 0 ? soleAirLeft : soleAirRight;
                    if (air || leg.Load < .45f || (movePlayer.IsKick && movePlayer.Side == side)) continue;
                    Vector3 hip = bones[11+4*side].position, ankle = side == 0 ? leftAnkle : rightAnkle;
                    float span = Mathf.Min(leg.OpticalLeg.magnitude, leg.reach-.0035f);
                    float full = LiveAnatomy.HeightFromStance(hip, ankle, leg.reach-.003f);
                    reachFloor = Mathf.Max(reachFloor, hip.y-full);
                    float weight = leg.Load * Mathf.Lerp(.25f, 1,
                        Mathf.InverseLerp(.84f, .985f, span/leg.reach));
                    preferred += weight * (hip.y-LiveAnatomy.HeightFromStance(hip, ankle, span));
                    sum += weight;
                }
                if (sum > 0)
                    adjust = Mathf.Lerp(adjust, Mathf.Clamp(Mathf.Max(reachFloor, preferred/sum), -.12f, .14f), pair);
            }
            // A just-reachable sole can alternate either side of the tolerance on
            // adjacent frames. Release the common height correction continuously.
            shoeSupportDrop = Mathf.MoveTowards(shoeSupportDrop, Mathf.Min(adjust,.14f),
                dt * (adjust > shoeSupportDrop ? 2.1f : jumpEvidence ? 2.6f : Mathf.Lerp(.55f,1.65f,pair)));
            bones[0].position -= Vector3.up * shoeSupportDrop;
            for (int side = 0; side < 2; ++side)
            {
                int upper = 11 + side * 4, foot = upper + 2;
                Vector3 goal = side == 0 ? leftAnkle : rightAnkle;
                if ((goal - bones[foot].position).sqrMagnitude < .000004f) continue;
                HumanoidLimbIK.Solve(bones[upper], bones[upper+1], bones[foot], goal, supports[side].solvedPole);
                PairToe(bones, side);
            }
            soles.ReadSoleHeights(out left, out right);
            lastSole[0] = left; lastSole[1] = right;
            lastAnkle[0] = bones[13].position; lastAnkle[1] = bones[17].position;
            solesSampled = true;
            soleHeightError = Mathf.Max(soleAirLeft ? 0 : Mathf.Abs(floor - left), soleAirRight ? 0 : Mathf.Abs(floor - right));
        }

        void PublishStrike(Transform[] bones, float now)
        {
            var duel = game.CameraDuel;
            if (duel == null) return;
            bool tracked = Calibrated && now - lastSampleAt < .38f;
            duel.SetTracking(Slot, tracked);
            bool guard = tracked && movePlayer.Side < 0;
            for (int side = 0; guard && side < 2; side++)
            {
                Vector3 wrist = IntentAxes(lastAim[side] / (sourceArmLength[side] * armScale[side]), side);
                guard = now - lastWristAt[side] < .21f && wrist.y is > -.45f and < .33f &&
                    wrist.z is > .23f and < .61f && Mathf.Abs(wrist.x) < .49f;
            }
            duel.SetDefense(Slot, guard, tracked && liveHip.y < baseHip.y - .15f);
            if (!tracked || now < blendUntil || movePlayer.Side < 0) return;
            if (movePlayer.Serial != publishedStrike)
            {
                publishedStrike = movePlayer.Serial;
                duel.SetAction(Slot, movePlayer.Name, now);
            }
            int end = movePlayer.IsKick ? 14 + movePlayer.Side * 4 : 7 + movePlayer.Side * 3;
            Vector3 point = bones[end].position;
            if (!movePlayer.IsKick) point += (point - bones[end - 1].position).normalized * .065f;
            if (sampledStrike != movePlayer.Serial) lastStrikePoint = point;
            if (movePlayer.ActiveWindow)
                duel.SampleStrike(Slot, movePlayer.Serial, movePlayer.IsKick, lastStrikePoint, point);
            lastStrikePoint = point;
            sampledStrike = movePlayer.Serial;
        }
    }
}
