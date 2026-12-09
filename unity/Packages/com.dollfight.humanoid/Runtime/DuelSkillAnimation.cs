using UnityEngine;

namespace DollFight
{
    // The opening lunge and the paired performance share the rig used by live tracking.
    // Both actors keep their own bone lengths, even when different characters are selected.
    sealed partial class DuelSkillAnimation
    {
        public const float LungeDuration = .52f, ComboDuration = 2.22f;
        public const float EmberImpact = 2.76f, StoneImpact = 2.96f, StoneStomp = 1.00f;
        static readonly float[] HitTimes = { .18f, .43f, .69f, .97f, 1.44f };
        static readonly float[] HitHeights = { .26f, .43f, .20f, .35f, .20f };
        static readonly float[] HitSides = { .09f, -.07f, .08f, -.12f, .02f };
        static readonly float[] ClosedFists =
        {
            .55f, .72f, .75f, .89f, .98f, .95f, .93f, .98f, .95f, .93f, .98f, .95f, .92f, .98f, .95f,
            .55f, .72f, .75f, .89f, .98f, .95f, .93f, .98f, .95f, .93f, .98f, .95f, .92f, .98f, .95f
        };
        readonly FighterPose[] poses = { new FighterPose(), new FighterPose() };
        Vector3 direction, start, pairCenter, cameraPosition, cameraSide;
        Vector3 attackerExit, receiverExit;
        Quaternion cameraRotation;
        float startAt, approachDistance, pairDistance, cameraFov;
        int nextBeat;
        DuelSkill skill;

        public int Attacker { get; private set; } = -1;
        public bool Cinematic { get; private set; }
        public bool Ultimate => Cinematic && skill == DuelSkill.Super;
        public CharacterUltimate UltimateArt { get; private set; }
        bool StoneThrow => UltimateArt.Style == DuelUltimateStyle.Stone;
        public bool AlternateCut { get; private set; }
        public float Duration => !Ultimate ? ComboDuration : GaleCut ? GaleEnd : FrostCut ? FrostEnd :
            AlternateCut ? (StoneThrow ? SwingEnd : QuakeEnd) : (StoneThrow ? 4.80f : 4.62f);
        public float ImpactAt => GaleCut ? GaleHit : FrostCut ? FrostHit : AlternateCut ? (StoneThrow ? SwingImpact : QuakeImpact) : (StoneThrow ? StoneImpact : EmberImpact);
        public Vector3 Center => pairCenter;
        public Vector3 Direction => direction;
        public float Age(float clock) => clock - startAt;
        public bool Owns(int player) => Attacker == player || Cinematic;
        public float ContactStart => startAt + .19f;
        public float ContactEnd => startAt + LungeDuration;
        public bool IsContactWindow(float clock) => OverlapsContactWindow(clock, clock);
        public bool OverlapsContactWindow(float from, float to) => from <= ContactEnd && to >= ContactStart;
        public bool TakeBeat(float clock, out int beat)
        {
            beat = nextBeat;
            if (nextBeat >= HitTimes.Length || Age(clock) < HitTimes[nextBeat]) return false;
            nextBeat++;
            return true;
        }

        public static bool IsFinisher(int beat) => beat == HitTimes.Length - 1;

        public void BeginLunge(HumanoidReplay[] actors, int attacker, DuelSkill move, CharacterUltimate art, float clock, LiveStageCover cover = null)
        {
            Attacker = attacker;
            UltimateArt = art;
            AlternateCut = move == DuelSkill.Super && art?.PerformanceId != null;
            skill = move;
            startAt = clock;
            Cinematic = false;
            poses[attacker].Capture(actors[attacker]);
            start = poses[attacker].Origin;
            Vector3 otherHip = actors[1 - attacker].Bones[0].position;
            Vector3 gap = Vector3.ProjectOnPlane(otherHip - start, Vector3.up);
            direction = gap.sqrMagnitude > .0001f ? gap.normalized : poses[attacker].Forward;
            approachDistance = Mathf.Clamp(gap.magnitude - LiveArena.MinimumGap, 0, .82f);
            if (cover != null)
            {
                Vector3 feet = new Vector3(start.x, 0, start.z);
                cover.Move(feet, feet + direction * approachDistance, out var hit);
                if (hit.collider != null) approachDistance = Mathf.Max(0, hit.distance - .004f);
            }
        }

        public void PoseLunge(HumanoidReplay opponent, float clock)
        {
            float age = Age(clock), wind = Ease(0, .15f, age), step = Ease(.10f, .39f, age);
            float release = Ease(.16f, .30f, age);
            var actor = poses[Attacker];
            Vector3 targetHip = opponent.Bones[0].position;
            float room = Vector3.Dot(targetHip - start, direction) - LiveArena.MinimumGap;
            Vector3 hip = start + direction * Mathf.Clamp(approachDistance * step, 0, Mathf.Max(0, room)) +
                Vector3.down * (.12f * wind - .055f * step) * actor.Scale;
            actor.Body(hip, direction, new Vector3(13 * wind + 9 * release, 12 * release, -6 * wind), wind);
            Vector3 left = actor.At(-.23f, .36f - .06f * wind, .31f);
            Vector3 right = actor.At(.19f, .27f, .17f + .12f * wind);
            if (skill == DuelSkill.Super)
            {
                left = actor.At(-.31f, .46f - .24f * release, .23f);
                right = actor.At(.30f, .65f, -.14f);
            }
            Vector3 chest = opponent.Bones[2].position;
            Vector3 fist = chest - direction * .135f;
            actor.Hand(true, left, wind);
            actor.Hand(false, Vector3.Lerp(right, fist, release), wind);
            actor.Feet(.35f * step - .08f, -.25f + .18f * step, .12f * Wave(.10f, .28f, .40f, age), 0, wind);
            actor.Curl();
            actor.GroundToFloor();
        }

        public void BeginCinematic(HumanoidReplay[] actors, float clock, Camera camera, LiveArena arena = null)
        {
            Cinematic = true;
            startAt = clock;
            nextBeat = 0;
            for (int player = 0; player < 2; player++) poses[player].Capture(actors[player]);
            var source = poses[Attacker];
            var receiver = poses[1 - Attacker];
            Vector3 gap = Vector3.ProjectOnPlane(receiver.Origin - source.Origin, Vector3.up);
            if (gap.sqrMagnitude > .0001f) direction = gap.normalized;
            pairCenter = (source.Origin + receiver.Origin) * .5f;
            pairDistance = gap.magnitude;
            cameraPosition = camera.transform.position;
            cameraRotation = camera.transform.rotation;
            cameraFov = camera.fieldOfView;
            cameraSide = Vector3.Cross(direction, Vector3.up);
            if (Vector3.Dot(cameraSide, cameraPosition - pairCenter) < 0) cameraSide = -cameraSide;
            // Live tracking resumes at the arena marks. A recorded performance uses its entry marks.
            attackerExit = arena?.Horizontal(Attacker) ?? source.Origin;
            receiverExit = arena?.Horizontal(1-Attacker) ?? receiver.Origin;
            if (AlternateCut) PreparePerformance(actors);
        }

        public void PoseCinematic(float clock)
        {
            float age = Age(clock);
            if (Ultimate)
            {
                if (GaleCut) PoseGale(age);
                else if (FrostCut) PoseFrost(age);
                else if (AlternateCut) PoseAlternate(age);
                else if (StoneThrow) PoseStone(age);
                else PoseArc(age);

                // Enter continuously from the actual contact pose, including the horizontal lunge.
                float entry = 1 - Ease(0, .85f, age);
                if (entry > 0)
                    foreach (var pose in poses)
                        AlignToMark(pose, pose.Origin, entry);
                if (!AlternateCut)
                {
                    float landing = Ease(Duration - .7f, Duration - .06f, age);
                    AlignToMark(poses[Attacker], attackerExit, landing);
                    AlignToMark(poses[1 - Attacker], receiverExit, landing);
                }
                return;
            }
            float enter = Ease(0, .12f, age);
            var source = poses[Attacker];
            var receiver = poses[1 - Attacker];
            float scale = (source.Scale + receiver.Scale) * .5f;
            // Give both silhouettes room at contact before the finishing knockback.
            float reach = Mathf.Max(.67f * scale, pairDistance + .02f * scale);
            float gap = Mathf.Lerp(pairDistance, reach, enter);
            float wind = Wave(1.06f, 1.31f, HitTimes[4], age);
            float kick = Wave(1.22f, HitTimes[4], 1.66f, age);
            float release = Ease(HitTimes[4], 1.88f, age);
            float air = Wave(HitTimes[4], 1.62f, 1.96f, age);
            float fall = Ease(1.66f, 1.94f, age);
            float recovery = Ease(1.94f, ComboDuration, age);
            float rightStrike = Mathf.Max(Strike(0, age), Strike(2, age));
            float leftStrike = Mathf.Max(Strike(1, age), Strike(3, age));
            float recoil = 0;
            for (int i = 0; i < 4; i++) recoil = Mathf.Max(recoil, Wave(HitTimes[i] - .01f, HitTimes[i] + .05f, HitTimes[i] + .18f, age));
            Vector3 side = Vector3.Cross(Vector3.up, direction);
            Vector3 sourceHip = pairCenter - direction * (gap * .5f + .16f * wind + .13f * release) +
                side * (.07f * (rightStrike - leftStrike) * scale);
            sourceHip.y = source.Origin.y + (-.04f * enter - .11f * wind + .10f * kick + .035f * recovery) * scale;
            Vector3 receiverHip = pairCenter + direction * (gap * .5f + (.08f * recoil + .67f * release) * scale) -
                side * (.07f * release * scale);
            receiverHip.y = receiver.Origin.y + (-.06f * enter + .28f * air - .32f * fall + .29f * recovery) * scale;

            receiver.Body(receiverHip, -direction, new Vector3(7 * wind - 19 * recoil - 40 * air - 31 * fall + 25 * recovery,
                13 * (rightStrike - leftStrike), -14 * recoil + 12 * air), enter);
            receiver.Hand(true, receiver.At(-.35f - .12f * air, .32f + .16f * recoil, .24f), enter);
            receiver.Hand(false, receiver.At(.39f + .15f * air, .18f + .15f * air, .17f), enter);
            receiver.Feet(.22f + .26f * fall, -.22f - .35f * fall, .22f * air, .26f * air, enter);

            source.Body(sourceHip, direction, new Vector3(-8 * enter + 16 * wind - 22 * kick - 4 * recovery,
                26 * (rightStrike - leftStrike) - 21 * wind + 26 * kick, 7 * (leftStrike - rightStrike)), enter);
            int rightHit = age < .49f ? 0 : 2, leftHit = age < .71f ? 1 : 3;
            source.Hand(true, Vector3.Lerp(source.At(-.26f - .10f * kick, .32f, .26f),
                Target(receiver, leftHit) - direction * (.14f * scale), leftStrike), enter);
            source.Hand(false, Vector3.Lerp(source.At(.25f + .12f * kick, .28f, .27f),
                Target(receiver, rightHit) - direction * (.14f * scale), rightStrike), enter);
            source.Feet(.29f, -.33f + .29f * recovery, .026f * leftStrike, 0, enter);
            source.Kick(Vector3.Lerp(source.Ankle(false), Target(receiver, 4) - direction * (.12f * scale), kick),
                (.1f + .25f * wind) * scale, kick);
            source.Curl();
            receiver.GroundToFloor();
            source.GroundToFloor();
        }

        public Vector3 ContactPoint(int beat) => Target(poses[1 - Attacker], beat);

        Vector3 Target(FighterPose defender, int beat) => defender.At(HitSides[beat], HitHeights[beat], .13f);

        public void PositionCamera(Camera camera, float clock)
        {
            float age = Age(clock);
            if (Ultimate)
            {
                if (GaleCut) PositionGaleCamera(camera, age);
                else if (FrostCut) PositionFrostCamera(camera, age);
                else if (AlternateCut) PositionAlternateCamera(camera, age);
                else PositionUltimateCamera(camera, age);
                return;
            }
            float zoom = Ease(0, .16f, age) * (1 - Ease(1.85f, ComboDuration, age));
            float slide = Ease(.98f, 1.79f, age);
            Vector3 center = pairCenter + Vector3.up * .11f + direction * (.22f * slide);
            Vector3 position = center + cameraSide * (3.42f + .22f * slide) - direction * (.66f - .98f * slide) + Vector3.up * .42f;
            camera.transform.SetPositionAndRotation(Vector3.Lerp(cameraPosition, position, zoom),
                Quaternion.Slerp(cameraRotation, Quaternion.LookRotation(center - position, Vector3.up), zoom));
            camera.fieldOfView = Mathf.Lerp(cameraFov, 39, zoom);
        }

        public void Clear(Camera camera)
        {
            if (Cinematic && camera != null)
            {
                camera.transform.SetPositionAndRotation(cameraPosition, cameraRotation);
                camera.fieldOfView = cameraFov;
            }
            if(Cinematic && (GaleCut || FrostCut))
            {
                foreach(var rig in performers)rig?.RestoreFace();
            }
            Attacker = -1;
            UltimateArt = null;
            Cinematic = false;
        }

        static void AlignToMark(FighterPose pose, Vector3 mark, float weight)
        {
            if (weight > 0) pose.Translate(Vector3.ProjectOnPlane(mark - pose.Joint(0), Vector3.up) * weight);
        }

        Vector3 LandingOffset(bool attacking, float weight) =>
            Vector3.ProjectOnPlane((attacking ? attackerExit : receiverExit) - pairCenter, Vector3.up) * weight;

        static float Strike(int beat, float age) => Wave(HitTimes[beat] - .15f, HitTimes[beat], HitTimes[beat] + .10f, age);
        static float Ease(float from, float to, float time) => Mathf.SmoothStep(0, 1, Mathf.InverseLerp(from, to, time));
        static float Wave(float from, float peak, float to, float time) =>
            time < peak ? Ease(from, peak, time) : 1 - Ease(peak, to, time);

        sealed class FighterPose
        {
            readonly Quaternion[] rotations = new Quaternion[19];
            readonly Vector3[] ankles = new Vector3[2];
            readonly float[] handShape = new float[30];
            Transform[] bones;
            HumanoidReplay actor;
            Vector3 facing, side;
            Quaternion yaw;
            public Vector3 Origin { get; private set; }
            public Vector3 Forward { get; private set; }
            public float Scale { get; private set; }

            public void Capture(HumanoidReplay target)
            {
                actor = target;
                bones = target.Bones;
                for (int i = 0; i < bones.Length; i++) rotations[i] = bones[i].rotation;
                Origin = bones[0].position;
                ankles[0] = bones[13].position;
                ankles[1] = bones[17].position;
                Vector3 across = Vector3.ProjectOnPlane(bones[8].position - bones[5].position, Vector3.up);
                Forward = across.sqrMagnitude > .0001f ? Vector3.Cross(across.normalized, Vector3.up) : Vector3.forward;
                Scale = Mathf.Clamp(Vector3.Distance(Origin, bones[3].position) / .52f, .72f, 1.38f);
            }

            public Vector3 At(float x, float y, float z) => bones[0].position +
                (side * x + Vector3.up * y + facing * z) * Scale;
            public Vector3 Joint(int index) => bones[index].position;
            public Vector3 Ankle(bool left) => bones[left ? 13 : 17].position;

            public void StageFoot(bool left, Vector3 local, float pitch)
            {
                int i = left ? 11 : 15;
                Bend(i, At(local.x, local.y, local.z), facing + side * (left ? -.26f : .26f));
                bones[i + 2].rotation = Quaternion.AngleAxis(pitch, side) * yaw * rotations[i + 2];
            }

            public void RotatePelvis(Quaternion rotation) => bones[0].rotation = rotation * bones[0].rotation;
            public void Translate(Vector3 move) => bones[0].position += move;
            public float Floor => actor.transform.position.y;

            public void Settle(float weight)
            {
                if (weight <= .001f) return;
                float sole=actor.SoleContact?.LowestSole() ?? Mathf.Min(Ankle(true).y,Ankle(false).y)-.08f*Scale;
                float upper=Mathf.Min(bones[4].position.y-.115f*Scale,bones[2].position.y-.12f*Scale);
                float knees=Mathf.Min(bones[12].position.y,bones[16].position.y)-.06f*Scale;
                float support=Mathf.Min(Mathf.Min(sole,knees), Mathf.Min(upper,bones[0].position.y-.14f*Scale));
                if(float.IsFinite(support)) Translate(Vector3.up*((Floor-support)*weight));
            }

            public void PlantLanding(float weight)
            {
                if(weight<=.001f) return;
                Translate(Vector3.up*((Floor+.32f*Scale-bones[0].position.y)*weight));
                Vector3 left=At(-.45f,0,.36f),right=At(.29f,0,-.27f);
                left.y=right.y=Floor+.095f*Scale;
                Bend(11,Vector3.Lerp(Ankle(true),left,weight),facing-side*.45f);
                Bend(15,Vector3.Lerp(Ankle(false),right,weight),facing+side*.54f);
                bones[13].rotation=Quaternion.Slerp(bones[13].rotation,yaw*rotations[13],weight);
                bones[17].rotation=Quaternion.Slerp(bones[17].rotation,yaw*rotations[17],weight);
                Vector3 palm=At(-.27f,0,.35f);palm.y=Floor+.045f*Scale;
                Hand(true,palm,weight);
            }

            public void TurnTorso(Vector3 angles)
            {
                Quaternion basis = Quaternion.LookRotation(facing, Vector3.up);
                bones[1].rotation = basis * Quaternion.Euler(angles * .62f) * Quaternion.Inverse(basis) * bones[1].rotation;
                bones[2].rotation = basis * Quaternion.Euler(angles * .38f) * Quaternion.Inverse(basis) * bones[2].rotation;
            }

            public void TiltHead(float pitch, float lookSide)
            {
                bones[4].rotation = Quaternion.AngleAxis(lookSide, Vector3.up) *
                    Quaternion.AngleAxis(pitch, side) * bones[4].rotation;
            }

            public void Body(Vector3 hip, Vector3 forward, Vector3 angles, float weight)
            {
                facing = forward;
                side = Vector3.Cross(Vector3.up, facing);
                Quaternion orientation = Quaternion.LookRotation(forward);
                yaw = Quaternion.AngleAxis(Vector3.SignedAngle(Forward, forward, Vector3.up) * weight, Vector3.up);
                Quaternion tilt = orientation * Quaternion.Euler(angles) * Quaternion.Inverse(orientation);
                Quaternion turn = tilt * yaw;
                bones[0].position = hip;
                for (int i = 0; i < bones.Length; i++) bones[i].rotation = turn * rotations[i];
            }

            public void Hand(bool left, Vector3 position, float weight)
            {
                int index = left ? 5 : 8;
                Vector3 pole = side * (left ? -.62f : .62f) - Vector3.up;
                Bend(index, Vector3.Lerp(bones[index + 2].position, position, weight), pole);
            }

            public void TurnPalm(bool left, float turn, float pitch)
            {
                int wrist = left ? 7 : 10;
                Vector3 forearm = bones[wrist].position - bones[wrist - 1].position;
                bones[wrist].rotation = Quaternion.AngleAxis(pitch, side) *
                    Quaternion.AngleAxis(turn, forearm.normalized) * bones[wrist].rotation;
            }

            public void Feet(float staggerLeft, float staggerRight, float liftLeft, float liftRight, float weight)
            {
                Foot(true, staggerLeft, liftLeft, weight);
                Foot(false, staggerRight, liftRight, weight);
            }

            void Foot(bool left, float stagger, float lift, float weight)
            {
                Vector3 target = At(left ? -.16f : .16f, 0, stagger);
                GuideFoot(left, target, lift, 0, weight);
            }

            public void GuideFoot(bool left, Vector3 target, float lift, float toePitch, float weight)
            {
                int index = left ? 11 : 15, which = left ? 0 : 1;
                target.y = Mathf.Min(ankles[0].y, ankles[1].y) + lift * Scale;
                Bend(index, Vector3.Lerp(ankles[which], target, weight), facing + side * (left ? -.32f : .32f));
                Quaternion ankle = Quaternion.AngleAxis(toePitch, side) * yaw;
                bones[index + 2].rotation = ankle * rotations[index + 2];
                bones[index + 3].rotation = ankle * rotations[index + 3];
            }

            public void Kick(Vector3 target, float sideBend, float weight)
            {
                if (weight <= 0) return;
                Bend(15, target, Vector3.up + side * (sideBend * 3));
                Quaternion tipped = Quaternion.AngleAxis(-72 * weight, side) * yaw;
                bones[17].rotation = tipped * rotations[17];
                bones[18].rotation = tipped * rotations[18];
            }

            public void Curl() => actor.ApplyFingerCurls(ClosedFists);
            public void ShapeHands(float leftGrip, float rightGrip)
            {
                for (int i = 0; i < handShape.Length; i++)
                    handShape[i] = ClosedFists[i] * (i < 15 ? leftGrip : rightGrip);
                actor.ApplyFingerCurls(handShape);
            }

            public void GroundToFloor()
            {
                if (actor == null || bones == null) return;
                float floor = actor.transform.position.y;
                float lowestShoe = actor.SoleContact != null
                    ? actor.SoleContact.LowestSole()
                    : Mathf.Min(bones[13].position.y, bones[17].position.y) - .05f;
                float lift = float.IsFinite(lowestShoe) ? floor - lowestShoe : 0f;
                float lowestKnee = Mathf.Min(bones[12].position.y, bones[16].position.y);
                lift = Mathf.Max(lift, floor + .05f - lowestKnee);
                lift = Mathf.Max(lift, floor + .12f - bones[0].position.y);
                lift = Mathf.Max(lift, floor + .12f - bones[2].position.y);
                lift = Mathf.Max(lift, floor + .12f - bones[4].position.y);
                if (lift > .001f && float.IsFinite(lift)) bones[0].position += Vector3.up * lift;
            }

            void Bend(int index, Vector3 target, Vector3 pole)
            {
                Transform upper = bones[index], lower = bones[index + 1], end = bones[index + 2];
                Vector3 offset = target - upper.position;
                if (offset.sqrMagnitude < 1e-6f) return;
                float a = Vector3.Distance(upper.position, lower.position);
                float b = Vector3.Distance(lower.position, end.position);
                Vector3 line = offset.normalized;
                float reach = Mathf.Clamp(offset.magnitude, Mathf.Abs(a - b) + .001f, a + b - .001f);
                Vector3 bend = Vector3.ProjectOnPlane(pole, line);
                if (bend.sqrMagnitude < .0001f) bend = Vector3.ProjectOnPlane(side, line);
                float along = (a * a - b * b + reach * reach) / (2 * reach);
                Vector3 joint = upper.position + line * along + bend.normalized * Mathf.Sqrt(Mathf.Max(0, a * a - along * along));
                upper.rotation = Quaternion.FromToRotation(lower.position - upper.position, joint - upper.position) * upper.rotation;
                lower.rotation = Quaternion.FromToRotation(end.position - lower.position, upper.position + line * reach - lower.position) * lower.rotation;
            }
        }
    }
}
