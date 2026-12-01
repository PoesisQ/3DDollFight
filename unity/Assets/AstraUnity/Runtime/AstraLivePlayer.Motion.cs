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
            public Vector3 sourceHome, modelHome, lastMeasured, target, bend, stepDirection;
            public Quaternion facing;
            public bool hadSample;
            public float lift, reach;
        }

        readonly LiveJointFilter[] joints = CreateFilters();
        readonly Support[] supports = { new Support(), new Support() };
        readonly LiveStrikeIntent[] armIntent = { new LiveStrikeIntent(), new LiveStrikeIntent() };
        readonly LiveStrikeIntent[] legIntent = { new LiveStrikeIntent(), new LiveStrikeIntent() };
        readonly LivePalmDepth[] palmDepth = { new LivePalmDepth(), new LivePalmDepth() };
        readonly long[] handSequence = { -1, -1 };
        readonly string[] handSession = new string[2];
        readonly Vector3[] handSensor = new Vector3[2];
        readonly LiveActionPlayer movePlayer = new LiveActionPlayer();
        readonly Vector3[] rememberedElbow = new Vector3[2], lastAim = new Vector3[2];
        readonly float[] armScale = new float[2], sourceArmLength = new float[2], grip = new float[2], lastWristAt = new float[2];
        readonly bool[] aimReady = new bool[2];
        Quaternion headTilt = Quaternion.identity, lowerTilt = Quaternion.identity, chestTilt = Quaternion.identity;
        float sourceLegLength, legScale, hipTurn, chestTurn, headLength, supportDrop;
        float lastSampleAt, lastRenderStateAt;
        long sampleIndex = -1, sampleStamp;
        string sampleSession;
        bool hasStablePose, actionBankTried;
        Vector3 sourceHipRight, lastStrikePoint;
        int sampledStrike = -1, publishedStrike = -1;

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
            for (int i = 0; i < 2; i++)
            {
                armIntent[i].Reset();
                legIntent[i].Reset();
                palmDepth[i].Reset();
                handSequence[i] = -1;
                handSession[i] = null;
                aimReady[i] = false;
                lastWristAt[i] = -100;
            }
        }

        void BindStablePose(SkeletonBody body)
        {
            ResetStablePose();
            var bones = actor.Bones;
            var soles = Soles();
            float floor = FloorHeight();
            headTilt = lowerTilt = chestTilt = Quaternion.identity;
            hipTurn = chestTurn = supportDrop = 0f;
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

            sourceLegLength = 0;
            float modelLegLength = 0;
            float sourceFloor = float.PositiveInfinity;
            for (int side = 0; side < 2; ++side)
            {
                int upper = 11 + side * 4, foot = upper + 2;
                sourceLegLength += SourceLength(body, Hips[side], Knees[side], Ankles[side], .80f) * .5f;
                var support = supports[side];
                support.reach = ChainLength(bones, upper) - .008f;
                modelLegLength += support.reach * .5f;
                sourceArmLength[side] = SourceLength(body, Shoulders[side], Elbows[side], Wrists[side], .53f);
                armScale[side] = Mathf.Clamp(ChainLength(bones, 5 + side * 3) / sourceArmLength[side], .60f, 1.45f);
                support.sourceHome = Measure(body, Ankles[side], out int quality);
                support.hadSample = quality > 0;
                if (support.hadSample) sourceFloor = Mathf.Min(sourceFloor, support.sourceHome.y);
                support.modelHome = bones[foot].position;
                support.lift = 0;
                support.bend = modelDepth;
                support.facing = Quaternion.identity;
                support.stepDirection = Vector3.zero;
                rememberedElbow[side] = Vector3.down + modelDepth * .20f;
                if (soles != null && soles.TrySoleUp(side, out Vector3 localUp))
                    AimSole(bones[foot], bones[foot + 1], bones[foot].rotation * localUp);
                bones[foot + 1].rotation = bones[foot].rotation * toeBindings[side];
                bindRotations[foot] = bones[foot].rotation;
            }
            legScale = Mathf.Clamp(modelLegLength / sourceLegLength, .65f, 1.40f);
            soles?.Refresh();
            for (int side = 0; side < 2; ++side)
            {
                var support = supports[side];
                support.sourceHome.y = float.IsFinite(sourceFloor) ? sourceFloor : sensorHip.y - sourceLegLength;
                support.lastMeasured = Point(Ankles[side]);
                if (soles != null) support.modelHome.y += floor - soles.SoleHeight(side);
                support.target = support.modelHome;
                support.contact.Reset(support.modelHome, true);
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
                if (hand.IsLeft != (side == 0) || hand.confidence < .56f || hand.stale) continue;
                if (!hand.HasWrist) continue;
                bool fresh = frame.sequence != handSequence[side] || frame.session != handSession[side];
                handSequence[side] = frame.sequence;
                handSession[side] = frame.session;
                grip[side] = hand.Grip;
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

            for (int i = 0; i < joints.Length; ++i)
            {
                JointType type = (JointType)i;
                Vector3 point = Measure(body, type, out int q);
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
                        Vector3 palm = Measure(body, Palms[side], out int palmQuality);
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
                }
                if (type is JointType.LeftKnee or JointType.RightKnee)
                {
                    int leg = type == JointType.LeftKnee ? 0 : 1;
                    Vector3 hip = Measure(body, Hips[leg], out int hipQ);
                    Vector3 ankle = Measure(body, Ankles[leg], out int footQ);
                    if (hipQ > 0 && footQ > 0)
                    {
                        float length = Vector3.Distance(hip, point) + Vector3.Distance(point, ankle);
                        if (length < sourceLegLength * .63f || length > sourceLegLength * 1.38f) confidence = 0;
                    }
                }
                joints[i].Update(point, confidence, dt, arm ? 6f : type == JointType.Head ? 1.8f : 3.4f,
                    arm ? .09f : .055f);
            }

            Vector3 root = DesiredHip();
            for (int side = 0; side < 2; ++side)
            {
                ForEachFoot(side, root, dt, now);
                bool seen = Joint(Wrists[side]).Measured && Joint(Shoulders[side]).Initialized;
                if (seen) lastWristAt[side] = now;
                Vector3 relative = MapSensorOffset(Point(Wrists[side]) - Point(Shoulders[side]));
                var intent = armIntent[side].Step(IntentAxes(relative, side) / sourceArmLength[side],
                    seen, false, dt, grip[side]);
                movePlayer.Trigger(intent, side, now);
            }
        }

        Vector3 DesiredHip()
        {
            Vector3 delta = MapSensorOffset(Point(JointType.BaseSpine) - sensorHip);
            var desired = baseHip + delta * legScale;
            bool jump = !supports[0].contact.Planted && !supports[1].contact.Planted &&
                        supports[0].lift > .07f && supports[1].lift > .07f;
            desired.y = baseHip.y + Mathf.Clamp(delta.y * legScale, -.57f, jump ? .32f : .07f);
            desired.y = Mathf.Max(FloorHeight() + .38f, desired.y);
            return desired;
        }

        Vector3 IntentAxes(Vector3 mapped, int side) =>
            new Vector3(Vector3.Dot(mapped, modelRight) * (side == 0 ? -1f : 1f), mapped.y,
                        Vector3.Dot(mapped, modelDepth));

        void ForEachFoot(int side, Vector3 root, float dt, float now)
        {
            var support = supports[side];
            var ankle = Joint(Ankles[side]);
            if (!ankle.Initialized) return;
            if (!support.hadSample)
            {
                // The initial crop may have hidden a foot. Acquire its XY
                // station coordinates only after it comes back into view.
                if (!ankle.Measured) return;
                support.sourceHome.x = ankle.Position.x;
                support.sourceHome.z = ankle.Position.z;
                if (Mathf.Abs(support.sourceHome.y - ankle.Position.y) > .18f)
                    support.sourceHome.y = ankle.Position.y;
                support.lastMeasured = ankle.Position;
                support.hadSample = true;
            }
            Vector3 modelDelta = MapSensorOffset(ankle.Position - support.sourceHome);
            support.lift = Mathf.Clamp(modelDelta.y, -.045f, .77f);
            Vector3 step = Vector3.ProjectOnPlane(ankle.Position - support.lastMeasured, Vector3.up);
            float speed = step.magnitude / dt;
            if (ankle.Measured && speed > .16f)
                support.stepDirection = Vector3.Lerp(support.stepDirection, MapSensorOffset(step / dt), .38f);
            support.lastMeasured = ankle.Position;
            Vector3 boundaryShift = Vector3.ProjectOnPlane(game.LimitCameraDriver(Slot, root) - root, Vector3.up);
            support.target = support.modelHome + modelDelta * legScale + boundaryShift;
            support.target.y = support.modelHome.y + Mathf.Max(0, support.lift * legScale);
            var anchor = support.target;
            anchor.y = support.modelHome.y;
            support.contact.Observe(anchor, support.lift, speed, ankle.Measured, dt);
            Vector3 local = IntentAxes(modelDelta - Vector3.ProjectOnPlane(
                MapSensorOffset(Point(JointType.BaseSpine) - sensorHip), Vector3.up), side);
            var intent = legIntent[side].Step(local / sourceLegLength, ankle.Measured, true, dt);
            movePlayer.Trigger(intent, side, now);
        }

        float ReliableTurn(JointType left, JointType right, Vector3 reference, float previous, float limit, float rate, float dt)
        {
            if (!(Joint(left).Measured && Joint(right).Measured)) return previous;
            Vector3 axis = Vector3.ProjectOnPlane(Point(right) - Point(left), Vector3.up);
            if (axis.magnitude < reference.magnitude * .48f || Vector3.Dot(axis.normalized, reference.normalized) < .35f)
                return previous;
            float value = Mathf.Clamp(-Vector3.SignedAngle(reference, axis, Vector3.up), -limit, limit);
            return Mathf.MoveTowards(previous, value, rate * dt);
        }

        void RenderStablePose(float now)
        {
            float dt = Mathf.Clamp(now - lastRenderStateAt, 0, .05f);
            lastRenderStateAt = now;
            var bones = actor.Bones;
            var wanted = game.LimitCameraDriver(Slot, DesiredHip());
            foreach (var support in supports) support.contact.Blend(dt);
            float supportWeight = Mathf.Max(supports[0].contact.Weight, supports[1].contact.Weight);
            Vector3 first = supports[0].contact.Anchor;
            Vector3 second = supports[1].contact.Anchor;
            if (supports[0].contact.Weight < .30f) first = second;
            if (supports[1].contact.Weight < .30f) second = first;
            wanted = LiveBalance.KeepOverSupport(wanted, first, second, .65f * supportWeight);
            wanted = game.LimitCameraDriver(Slot, wanted);
            liveHip = Vector3.Lerp(liveHip, wanted, 1 - Mathf.Exp(-dt * 24f));
            if (DirectionToOpponent(liveHip, out var toward))
                liveFacing = Quaternion.RotateTowards(liveFacing, FaceDirection(modelDepth, toward), 175f * dt);
            Vector3 forward = liveFacing * modelDepth;
            if (now - lastSampleAt < .20f)
            {
                hipTurn = ReliableTurn(Hips[0], Hips[1], sourceHipRight, hipTurn, 40, 165f, dt);
                chestTurn = ReliableTurn(Shoulders[0], Shoulders[1], sourceRight * .41f, chestTurn, 53, 235f, dt);
            }
            bones[0].position = liveHip;
            bones[0].rotation = liveFacing * Quaternion.AngleAxis(hipTurn, Vector3.up) * bindRotations[0];
            Vector3 lumbar = MapSensorOffset(Point(JointType.MidSpine) - Point(JointType.BaseSpine));
            Vector3 torso = MapSensorOffset(Point(JointType.ShoulderSpine) - Point(JointType.MidSpine));
            if (lumbar.sqrMagnitude > .018f)
                lowerTilt = Quaternion.RotateTowards(lowerTilt, Tilt(baseline[0], lumbar, 23f), 105f * dt);
            if (torso.sqrMagnitude > .018f)
                chestTilt = Quaternion.RotateTowards(chestTilt, Tilt(baseline[1], torso, 27f), 115f * dt);
            bones[1].rotation = liveFacing * Quaternion.AngleAxis(Mathf.Lerp(hipTurn, chestTurn, .42f), Vector3.up)
                * lowerTilt * bindRotations[1];
            bones[2].rotation = liveFacing * Quaternion.AngleAxis(chestTurn, Vector3.up) * chestTilt * bindRotations[2];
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
            for (int i = 11; i < bones.Length; ++i) bones[i].rotation = liveFacing * bindRotations[i];
            for (int side = 0; side < 2; ++side) SolveLiveArm(bones, side, now, dt);
            ApplyHands();
            movePlayer.Apply(actor, forward, now);
            bones[0].position = game.LimitCameraDriver(Slot, bones[0].position);
            SolveLiveFeet(bones, forward, dt);
            PublishStrike(bones, now);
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
                Vector3 aim = MapSensorOffset(Point(Wrists[side]) - Point(Shoulders[side])) * armScale[side];
                float back = Vector3.Dot(aim, modelDepth);
                if (back < -.19f) aim += modelDepth * (-.19f - back);
                float lost = Mathf.SmoothStep(0, 1, Mathf.Clamp01((now - lastWristAt[side] - .23f) / .40f));
                Vector3 guard = modelRight * (side == 0 ? -.13f : .13f) + modelDepth * .23f + Vector3.down * .10f;
                aim = Vector3.Lerp(aim, guard, lost);
                lastAim[side] = aimReady[side]
                    ? Vector3.Lerp(lastAim[side], aim, 1 - Mathf.Exp(-38f * dt)) : aim;
                aimReady[side] = true;
                if (Joint(Elbows[side]).Measured && Joint(Wrists[side]).Measured)
                {
                    Vector3 direction = MapSensorOffset(Point(Elbows[side]) - Point(Shoulders[side]));
                    Vector3 bend = Vector3.ProjectOnPlane(direction, aim.normalized);
                    if (bend.sqrMagnitude > .003f)
                        rememberedElbow[side] = Vector3.Slerp(rememberedElbow[side], bend.normalized, .22f);
                }
            }
            bones[upper].rotation = liveFacing * bindRotations[upper];
            bones[upper + 1].rotation = liveFacing * bindRotations[upper + 1];
            if (aimReady[side])
                HumanoidLimbIK.Solve(bones[upper], bones[upper + 1], bones[upper + 2],
                    bones[upper].position + liveFacing * lastAim[side], liveFacing * rememberedElbow[side]);
            // If a bend is close to a straight line, the stored arm is still
            // in front of the chest and does not flip its elbow direction.
        }

        void SolveLiveFeet(Transform[] bones, Vector3 forward, float dt)
        {
            var soles = Soles();
            float floor = FloorHeight();
            float drop = 0f;
            for (int side = 0; side < 2; side++)
            {
                var support = supports[side];
                Vector3 distance = bones[11 + side * 4].position - support.contact.Anchor;
                float maxY = Mathf.Sqrt(Mathf.Max(0, support.reach * support.reach - distance.x * distance.x - distance.z * distance.z));
                float weight = support.contact.Weight * (movePlayer.IsKick && movePlayer.Side == side ? 1 - movePlayer.Weight : 1);
                drop = Mathf.Max(drop, Mathf.Clamp(distance.y - maxY, 0, .145f) * weight);
            }
            supportDrop = Mathf.Lerp(supportDrop, drop, 1 - Mathf.Exp(-39f * dt));
            bones[0].position -= Vector3.up * supportDrop;
            soleLift = -supportDrop;
            soleTilt = soleResidual = soleYaw = toeFix = 0;
            for (int side = 0; side < 2; ++side)
            {
                int upper = 11 + side * 4, foot = upper + 2;
                var support = supports[side];
                Vector3 proposed = Vector3.Lerp(support.target, support.contact.Anchor, support.contact.Weight);
                bool kicking = movePlayer.IsKick && movePlayer.Side == side && movePlayer.Weight > .01f;
                if (kicking) proposed = Vector3.Lerp(proposed, bones[foot].position, movePlayer.Weight);
                float ground = kicking ? support.contact.Weight * (1 - movePlayer.Weight) : support.contact.Weight;
                if (side == 0) soleAirLeft = ground < .4f; else soleAirRight = ground < .4f;

                Vector3 axis = (proposed - bones[upper].position).normalized;
                var knee = Joint(Knees[side]);
                var hip = Joint(Hips[side]);
                Vector3 hint = Vector3.ProjectOnPlane(liveFacing * MapSensorOffset(knee.Position - hip.Position), axis);
                Vector3 forwardBend = Vector3.ProjectOnPlane(forward, axis);
                if (knee.Measured && hip.Initialized && hint.sqrMagnitude > .0015f &&
                    Vector3.Dot(hint.normalized, forwardBend.normalized) > .21f)
                    support.bend = Vector3.Slerp(support.bend, hint.normalized, 1 - Mathf.Exp(-12f * dt));
                else
                    support.bend = Vector3.Slerp(support.bend, forward, 1 - Mathf.Exp(-8f * dt));
                Vector3 pole = kicking ? Vector3.Slerp(support.bend,
                    bones[upper + 1].position - bones[upper].position, movePlayer.Weight) : support.bend;
                HumanoidLimbIK.Solve(bones[upper], bones[upper + 1], bones[foot], proposed, pole);
                if (!kicking) FollowAnkle(bones, side);
                Quaternion swing = bones[foot].rotation;
                if (!support.contact.Planted || support.contact.Weight < .85f)
                {
                    Vector3 direction = support.stepDirection;
                    if (Vector3.Dot(direction, forward) < -.10f) direction = -direction;
                    float yaw = direction.sqrMagnitude > .045f
                        ? Mathf.Clamp(Vector3.SignedAngle(forward, direction, Vector3.up), -25f, 25f) * .68f : 0f;
                    var target = Quaternion.AngleAxis(yaw + (side == 0 ? -6f : 6f), Vector3.up) * liveFacing;
                    support.facing = Quaternion.RotateTowards(support.facing, target, 165f * dt);
                }
                bones[foot].rotation = Quaternion.Slerp(swing, support.facing * bindRotations[foot], ground);
                PairToe(bones, side);
            }
            if (soles == null) return;
            // Independent ankle correction from the actual shoe surface. The
            // pelvis has already been set by the observation and never moves
            // upwards to compensate for a single bad contact.
            soles.ReadSoleHeights(out float left, out float right);
            for (int side = 0; side < 2; ++side)
            {
                int upper = 11 + side * 4, foot = upper + 2;
                bool air = side == 0 ? soleAirLeft : soleAirRight;
                float error = floor - (side == 0 ? left : right);
                if ((air && error <= 0) || Mathf.Abs(error) <= .0025f) continue;
                var ankle = bones[foot].position + Vector3.up * Mathf.Clamp(error, -.065f, .085f);
                HumanoidLimbIK.Solve(bones[upper], bones[upper + 1], bones[foot], ankle, supports[side].bend);
                PairToe(bones, side);
            }
            soles.ReadSoleHeights(out left, out right);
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
            if (movePlayer.Side < 0) return;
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
