using UnityEngine;

namespace DollFight
{
    sealed partial class DuelSkillAnimation
    {
        internal readonly struct QuakeStrike
        {
            public readonly float Time, Height, Side, Strength;
            public readonly bool Left;

            public QuakeStrike(int sourceFrame, bool left, float height, float side, float strength)
            {
                Time = (sourceFrame - 43) / 30f;
                Left = left;
                Height = height;
                Side = side;
                Strength = strength;
            }

            public float Extension(float time)
            {
                float age = time - Time;
                return Window(-.113f, -.007f, .014f, .095f, age);
            }

            public float Reaction(float time) => Window(-.002f, .038f, .049f, .145f, time - Time);
        }

        // First visible contact frames in the supplied 30 fps clip. Each hand has its
        // own recovery, so the opposite fist can strike while this elbow folds back.
        internal static readonly QuakeStrike[] QuakePunches =
        {
            new QuakeStrike(180, true,  .70f, -.050f, .81f),
            new QuakeStrike(185, false, .42f,  .070f, .89f),
            new QuakeStrike(189, true,  .62f, -.080f, .77f),
            new QuakeStrike(192, false, .89f,  .025f, .98f),
            new QuakeStrike(195, true,  .45f, -.025f, .84f),
            new QuakeStrike(198, false, .66f,  .055f, .91f),
            new QuakeStrike(202, true,  .84f, -.046f, .88f),
            new QuakeStrike(205, false, .50f,  .063f, .93f),
            new QuakeStrike(209, true,  .91f, -.020f, 1.18f)
        };

        static float PunchStance(float t) => Window(4.19f, 4.49f, 5.59f, 5.89f, t);
        static float StampStance(float t) => Window(5.71f, 6.02f, 7.16f, 7.54f, t);
        const float StampContact = 208f / 30f; // Source frame 251, the first sole contact.

        // Polar angle from straight down, fraction of the actual leg length, toe pitch.
        // Changing the angle sweeps around the hip instead of cutting through the knee.
        static readonly Path StampArc = new Path(
            K(5.78f, 16,.87f,10), K(5.95f,43,.60f,13), K(6.07f,72,.56f,5),
            K(6.16f,108,.79f,-17), K(6.24f,148,.97f,-51), K(6.31f,154,.987f,-65),
            K(6.55f,155,.987f,-65), K(6.70f,154,.985f,-62), K(6.77f,141,.98f,-54),
            K(6.83f,113,.97f,-34), K(6.88f,72,.97f,-10), K(6.92f,38,.96f,-4),
            K(StampContact,25,.96f,0), K(7.38f,22,.92f,0));

        static readonly Path StampBalance = new Path(
            K(5.78f,.88f, .02f, 3), K(5.97f,.83f, .06f, 8), K(6.23f,.96f,.04f, 19),
            K(6.56f,.97f, .035f,19), K(6.75f,.965f,.045f,13), K(6.87f,.91f,.076f,10),
            K(StampContact,.83f,.10f,6), K(7.015f,.74f,.12f,4), K(7.18f,.82f,.07f,5),
            K(7.47f,.91f,.03f,7));

        Vector3 StampOutward => Quaternion.AngleAxis(42f * mirror, Vector3.up) * Vector3.Cross(Vector3.up,direction);
        Vector3 SupportingAnkle(DuelPerformanceRig rig)
        {
            Vector3 anchor = pairCenter + (direction * .14f - StampOutward * .105f) * rig.Scale;
            anchor.y = rig.Floor + rig.AnkleClearance(true);
            return anchor;
        }

        internal Vector3 StampLanding
        {
            get
            {
                var rig = performers[Attacker];
                Vector3 anchor = SupportingAnkle(rig) + StampOutward * (.48f * rig.Scale) + direction * (.105f * rig.Scale);
                anchor.y = rig.Floor;
                return anchor;
            }
        }

        internal Vector3 StrikeTarget(int index)
        {
            var victim = performers[1-Attacker];
            var strike = QuakePunches[index];
            return Vector3.Lerp(victim.Hip, victim.Joint(3), strike.Height)
                + (stageRight * strike.Side + cameraSide*.075f - direction * .13f) * victim.Scale;
        }

        internal Vector3 StrikeFist(bool left) => performers[Attacker].Knuckle(left);

        void ShapeQuakeBody(float t, bool attacking, ref Vector3 travel, ref Vector3 turn, ref Vector3 spine, ref Vector3 head)
        {
            float stance = PunchStance(t);
            if (stance > 0)
            {
                float left = 0, right = 0, hit = 0, side = 0;
                foreach (var strike in QuakePunches)
                {
                    float reach = strike.Extension(t);
                    if (strike.Left) left += reach; else right += reach;
                    float response = strike.Reaction(t) * strike.Strength;
                    hit += response;
                    side += strike.Left ? response : -response;
                }
                float twist = left - right;
                if (attacking)
                {
                    turn = Vector3.Lerp(turn, V(8 + 4*(left+right), 5 + 8*twist, -2*twist), stance);
                    spine = Vector3.Lerp(spine, V(3, 21*twist, -5*twist), stance);
                    head = Vector3.Lerp(head, V(-6, -10*twist, 3*twist), stance);
                    travel.y -= .022f * (left+right) * stance;
                }
                else
                {
                    turn = Vector3.Lerp(turn, V(-8-13*hit, -3+10*side, 7*side), stance);
                    spine += V(-5*hit, 9*side, 4*side)*stance;
                    head += V(-10*hit, 12*side, 5*side)*stance;
                    float finish = Window(5.53f,5.62f,5.70f,5.89f,t);
                    turn.x-=finish*11;
                    head.x-=finish*6;
                    travel.x += (.072f*hit+.08f*finish)*stance;
                }
            }
            if (!attacking) return;
            float planted = StampStance(t);
            if (planted <= 0) return;
            float apex=Window(6.02f,6.29f,6.68f,6.94f,t);
            turn = Vector3.Lerp(turn, V(5, 39, StampBalance.At(t).z+6*apex), planted);
            spine = Vector3.Lerp(spine, V(3+7*apex, -9*mirror, 5+7*apex), planted);
            head = Vector3.Lerp(head, V(-4, 22*mirror, -6), planted);
        }

        void PlaceBarrage(DuelPerformanceRig a, float t)
        {
            float stance = PunchStance(t);
            if (stance <= 0) return;
            // Bring the bodies into the attacker's own reach before the first punch.
            // Use the nearest shoulder on each side, independent of either avatar's height.
            float advance = float.NegativeInfinity;
            for (int i = 0; i < QuakePunches.Length; i++)
            {
                bool left = QuakePunches[i].Left;
                Vector3 delta = StrikeTarget(i) - a.Joint(left ? 5 : 8);
                float along = Vector3.Dot(delta,direction);
                float span = .95f*a.ArmReach(left) + a.KnuckleLength(left);
                float depth = Mathf.Sqrt(Mathf.Max(.012f,span*span-(delta-direction*along).sqrMagnitude));
                advance = Mathf.Max(advance,along-depth);
            }
            a.Move(direction * advance * stance);
            for (int side = 0; side < 2; side++)
            {
                bool left = side == 0;
                float extension = 0; int beat = side;
                for (int i = side; i < QuakePunches.Length; i += 2)
                {
                    float weight = QuakePunches[i].Extension(t);
                    if (weight > extension) { extension = weight; beat = i; }
                }
                Vector3 shoulder = a.Joint(left ? 5 : 8);
                Vector3 lateral = (a.Joint(left ? 5 : 8) - a.Joint(left ? 8 : 5)).normalized;
                Vector3 chamber = shoulder + (direction*.27f - Vector3.up*(left ? .24f : .38f) + lateral*.22f) * a.ArmReach(left);
                a.Punch(left, Vector3.Lerp(chamber, StrikeTarget(beat), extension), stance);
            }
        }

        Vector3 StampLeg(DuelPerformanceRig rig, bool left, Vector3 arc, float t)
        {
            if (left) return SupportingAnkle(rig);
            float radians = arc.x * Mathf.Deg2Rad;
            Vector3 outward = (StampOutward + direction*.055f).normalized;
            Vector3 foot = rig.Joint(15) + (outward*Mathf.Sin(radians) - Vector3.up*Mathf.Cos(radians))
                * (arc.y*rig.LegReach(false));
            Vector3 landing = StampLanding + Vector3.up * rig.AnkleClearance(false);
            return Vector3.Lerp(foot, landing, Ease(6.865f, StampContact, t));
        }
    }
}

