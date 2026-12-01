using UnityEngine;

namespace DollFight
{
    // Camera-driven matches have their own frame state. Never read hit windows
    // or health from the offline timeline while a camera owns the fight.
    public sealed class LiveDuel
    {
        readonly bool[] tracked = new bool[2];
        readonly bool[] guarding = new bool[2], crouching = new bool[2];
        readonly int[] hitSerial = { -1, -1 };
        readonly Strike[] strikes = new Strike[2];
        readonly string[] actions = new string[2];
        readonly float[] actionUntil = new float[2];
        readonly float[] guardRecoverAt = new float[2];
        readonly Vector3[] impulses = new Vector3[2];
        readonly float[] impactAt = { -100, -100 };
        public event System.Action<DuelContact> Impact;
        float contactUntil, lastTick;
        readonly DuelFrame frame = new DuelFrame {
            health = new[] { 100f, 100f }, guardEnergy = new[] { 100f, 100f },
            wins = new int[2], round = 1, matchWinner = -1, roundWinner = -1,
            roundState = "live", matchState = "live"
        };

        struct Strike
        {
            public int serial;
            public bool valid, kick;
            public Vector3 previous, current;
        }

        public DuelFrame Frame => frame;
        public void SetTracking(int player, bool value) => tracked[player] = value;

        public string Status(int player, float now)
        {
            if (!tracked[player]) return "等待身体追踪";
            return now <= actionUntil[player] && !string.IsNullOrEmpty(actions[player])
                ? actions[player] : crouching[player] ? "下蹲" : guarding[player] ? "防守" : "实时跟随";
        }

        public string Contact(float now) => now < contactUntil ? frame.lastContact : null;

        public Vector3 Reaction(int player, float now)
        {
            float t = (now - impactAt[player]) / .068f;
            return t is < 0 or > 8 ? Vector3.zero : impulses[player] * (t * Mathf.Exp(1 - t));
        }

        public void SetDefense(int player, bool guard, bool crouch)
        {
            guarding[player] = guard;
            crouching[player] = crouch;
        }

        public void SetAction(int player, string action, float now)
        {
            actions[player] = action;
            actionUntil[player] = now + .95f;
        }

        public void SampleStrike(int player, int serial, bool kick, Vector3 previous, Vector3 current)
            => strikes[player] = new Strike { serial = serial, valid = true, kick = kick, previous = previous, current = current };

        public void Tick(Transform[] p1, Transform[] p2, float now)
        {
            var gap = Vector3.ProjectOnPlane(p1[0].position - p2[0].position, Vector3.up);
            frame.distance = gap.magnitude;
            float dt = Mathf.Clamp(now - lastTick, 0, .1f);
            lastTick = now;
            for (int i = 0; i < 2; i++)
            {
                if (now > guardRecoverAt[i])
                    frame.guardEnergy[i] = Mathf.MoveTowards(frame.guardEnergy[i], 100, 27 * dt);
                Strike strike = strikes[i];
                strikes[i].valid = false;
                if (!strike.valid || strike.serial == hitSerial[i] || !tracked[i] || !tracked[1 - i] ||
                    frame.health[0] <= 0 || frame.health[1] <= 0) continue;
                Transform[] target = i == 0 ? p2 : p1;
                if (!ContactPoint(strike.previous, strike.current, target[0].position,
                    (target[5].position + target[8].position) * .5f, target[4].position, strike.kick, out var point)) continue;
                hitSerial[i] = strike.serial;
                int defender = 1 - i;
                float cost = strike.kick ? 32 : 22;
                bool blocked = guarding[defender] && frame.guardEnergy[defender] >= cost &&
                    strike.current.y >= target[1].position.y;
                if (blocked)
                {
                    frame.guardEnergy[defender] -= cost;
                    guardRecoverAt[defender] = now + .85f;
                }
                float damage = blocked ? (strike.kick ? 3 : 1) : (strike.kick ? 12 : 8);
                frame.health[defender] = Mathf.Max(0, frame.health[defender] - damage);
                frame.lastContact = blocked ? $"P{defender + 1} 格挡" : $"P{i + 1} 命中";
                contactUntil = now + .72f;
                impactAt[defender] = now;
                impulses[defender] = (defender == 0 ? gap : -gap).normalized * (blocked ? 3.5f : strike.kick ? 9f : 7f);
                Impact?.Invoke(new DuelContact {
                    id = $"live-{i}-{strike.serial}", time = now, round = frame.round,
                    attacker = i, defender = defender, action = actions[i], damage = damage,
                    outcome = blocked ? "block" : "hit", position = HumanoidReplay.StageToUnity(point)
                });
                if (frame.health[1 - i] == 0)
                {
                    frame.matchWinner = frame.roundWinner = i;
                    frame.matchState = frame.roundState = "finished";
                }
            }
        }

        // Segment sampling is bounded to a few centimetres to avoid tunnelling
        // across a target between two output frames.
        public static bool TouchesBody(Vector3 first, Vector3 last, Vector3 hip, Vector3 chest, Vector3 head, bool kick)
            => ContactPoint(first, last, hip, chest, head, kick, out _);

        static bool ContactPoint(Vector3 first, Vector3 last, Vector3 hip, Vector3 chest, Vector3 head, bool kick, out Vector3 point)
        {
            if ((last - first).sqrMagnitude > .45f * .45f) first = last;
            int steps = Mathf.Max(1, Mathf.CeilToInt((last - first).magnitude / .04f));
            float radius = kick ? .235f : .20f;
            for (int i = 0; i <= steps; i++)
            {
                Vector3 sample = Vector3.Lerp(first, last, (float)i / steps);
                if (SegmentDistanceSquared(sample, hip, chest) <= radius * radius ||
                    (sample - head).sqrMagnitude <= .155f * .155f) { point = sample; return true; }
            }
            point = default;
            return false;
        }

        static float SegmentDistanceSquared(Vector3 point, Vector3 a, Vector3 b)
        {
            Vector3 axis = b - a;
            float t = Mathf.Clamp01(Vector3.Dot(point - a, axis) / Mathf.Max(1e-6f, axis.sqrMagnitude));
            return (point - (a + t * axis)).sqrMagnitude;
        }
    }
}
