using System.Collections.Generic;
using UnityEngine;

namespace DollFight
{
    public sealed class LiveArena
    {
        public const float HalfWidth = 2.2f, MinimumGap = .55f, OpeningGap = 1.45f, SingleCameraOpeningGap = 1.20f;
        public const float TeleportGap = .8f;
        const float KnockTime = .25f, AnchorShare = .8f;
        readonly float[] anchors = new float[2], lane = new float[2], lunge = new float[2];
        readonly float[] advanceEarned = new float[2];
        readonly Vector2[] steps = new Vector2[2];
        readonly float[] lateralOrigin = new float[2];
        readonly bool[] assisting = new bool[2], outside = new bool[2];
        readonly List<Impulse> impulses = new List<Impulse>(8);
        struct Impulse { public int player; public float distance, age; public bool wallSplat; }
        readonly Vector3[] placed = new Vector3[2];
        public LiveStageCover Cover { get; set; }
        public event System.Action<int, RaycastHit> WallSplatted;

        public LiveArena() { Reset(); }
        public float Gap => lane[1] - lane[0];
        public bool Outside(int player) => outside[player];
        public Vector3 Horizontal(int player) => placed[player];

        public void Reset(float openingGap = OpeningGap)
        {
            impulses.Clear();
            for (int i = 0; i < 2; i++)
            {
                anchors[i] = lane[i] = (i == 0 ? -.5f : .5f) * openingGap;
                steps[i] = Vector2.zero;
                lateralOrigin[i] = 0;
                placed[i] = Vector3.left * lane[i];
                lunge[i] = 0;
                advanceEarned[i] = 0;
                assisting[i] = outside[i] = false;
            }
        }

        public void PushBack(int player, float metres, bool wallSplat = false)
        {
            if (metres <= 0) return;
            impulses.Add(new Impulse { player = player, distance = (player == 0 ? -1 : 1) * metres, wallSplat = wallSplat });
            advanceEarned[1 - player] = Mathf.Min(HalfWidth, advanceEarned[1 - player] + metres * AnchorShare);
        }

        public bool TeleportNearOpponent(int player)
        {
            int other = 1 - player, side = player == 0 ? 1 : -1;
            Vector3 opponent = placed[other];
            var target = new Vector3(opponent.x + side * TeleportGap, 0, opponent.z);
            if (Mathf.Abs(target.x) > HalfWidth) return false;
            if (Cover != null &&
                ((Cover.Move(placed[player], target, out _) - target).sqrMagnitude > .00001f ||
                 Cover.Trace(target + Vector3.up, opponent + Vector3.up, out _))) return false;
            placed[player] = target;
            anchors[player] = lane[player] = -target.x;
            lateralOrigin[player] = target.z;
            steps[player] = Vector2.zero;
            lunge[player] = advanceEarned[player] = 0;
            assisting[player] = outside[player] = false;
            impulses.RemoveAll(impulse => impulse.player == player);
            return true;
        }

        internal void LandLunge(int player, float worldX)
        {
            float destination = player == 0
                ? Mathf.Clamp(-worldX, lane[0], lane[1] - MinimumGap)
                : Mathf.Clamp(-worldX, lane[0] + MinimumGap, lane[1]);
            Vector3 target = placed[player];
            target.x = -destination;
            placed[player] = Cover == null ? target : Cover.Move(placed[player], target, out _);
            destination = -placed[player].x;
            anchors[player] = Mathf.Clamp(anchors[player] + destination - lane[player], -HalfWidth, HalfWidth);
            lane[player] = destination;
        }

        static float DeadZone(float value, float limit) =>
            Mathf.Sign(value) * Mathf.Min(limit, Mathf.Max(0, Mathf.Abs(value) - .03f));

        public void SetStep(int player, Vector2 sensorStep, float gain, bool strikingAndLeaning, float dt,
            bool confirmedFootwork = false)
        {
            float strideLimit = confirmedFootwork ? OpeningGap : .55f;
            Vector2 target = new Vector2(DeadZone(sensorStep.x, .35f), DeadZone(sensorStep.y, strideLimit) * gain);
            if (Cover != null) target.x *= 3; // A station sidestep must clear a scan pillar.
            float oldAdvance = Mathf.Max(0, steps[player].y);
            steps[player] = Vector2.Lerp(steps[player], target, 1f - Mathf.Exp(-dt / .065f));
            // After winning ground, the attacker can bring their feet back to the camera
            // centre, then take another step. Each metre claimed must first be earned by
            // knockback and physically recovered. A held lean cannot walk down the stage.
            float recovered = Mathf.Max(0, oldAdvance - Mathf.Max(0, steps[player].y));
            float claimed = Mathf.Min(advanceEarned[player], recovered);
            advanceEarned[player] -= claimed;
            anchors[player] = Mathf.Clamp(anchors[player] + (player == 0 ? claimed : -claimed), -HalfWidth, HalfWidth);
            assisting[player] = strikingAndLeaning && (assisting[player] || (Gap >= MinimumGap && Gap <= 1.48f));
            lunge[player] = Mathf.MoveTowards(lunge[player], assisting[player] ? .12f : 0, dt * (assisting[player] ? 1.5f : .6f));
        }

        public void Place(float dt, bool ringOut)
        {
            outside[0] = outside[1] = false;
            // Sample each impulse at maximum displacement even across a long render frame.
            float remaining = dt;
            do
            {
                float step = remaining;
                foreach (var impulse in impulses)
                {
                    float untilPeak = KnockTime - impulse.age;
                    if (untilPeak > 0 && untilPeak < step) step = untilPeak;
                }
                Advance(step, ringOut);
                remaining -= step;
            } while (remaining > .000001f && !(outside[0] || outside[1]));
        }

        void Advance(float dt, bool ringOut)
        {
            for (int i = 0; i < 2; i++)
                lane[i] = anchors[i] + (i == 0 ? 1 : -1) * (steps[i].y + lunge[i]);

            int pushing = 0, wallSplats = 0;
            for (int i = impulses.Count - 1; i >= 0; i--)
            {
                var impulse = impulses[i];
                int slot = impulse.player;
                impulse.age += dt;
                float u = Mathf.Clamp01(impulse.age / KnockTime);
                float offset = impulse.distance * (1 - (1 - u) * (1 - u));
                if (impulse.age <= KnockTime + .00001f)
                {
                    pushing |= 1 << slot;
                    if (impulse.wallSplat) wallSplats |= 1 << slot;
                }
                // Settle the transient part after the full knock distance is reached.
                float settle = Mathf.Clamp01((impulse.age - KnockTime) / .18f);
                lane[slot] += offset * Mathf.Lerp(1, AnchorShare, settle);
                if (settle >= 1)
                {
                    anchors[slot] = Mathf.Clamp(anchors[slot] + impulse.distance * AnchorShare, -HalfWidth, HalfWidth);
                    impulses.RemoveAt(i);
                }
                else impulses[i] = impulse;
            }
            for (int i = 0; i < 2; i++)
            {
                outside[i] = ringOut && (pushing & (1 << i)) != 0 && Mathf.Abs(lane[i]) > HalfWidth;
                if (!outside[i]) lane[i] = Mathf.Clamp(lane[i], -HalfWidth, HalfWidth);
            }
            if (Gap < MinimumGap)
            {
                float half = MinimumGap * .5f;
                float center = Mathf.Clamp((lane[0] + lane[1]) * .5f, -HalfWidth + half, HalfWidth - half);
                lane[0] = center - half;
                lane[1] = center + half;
            }
            for (int i = 0; i < 2; i++)
            {
                int sign = i == 0 ? 1 : -1;
                float lateralLimit = Cover != null ? 1.05f : .35f;
                float z = Mathf.Clamp(lateralOrigin[i] + sign * steps[i].x, -lateralLimit, lateralLimit);
                Vector3 target = new Vector3(-lane[i], 0, z);
                if (Cover == null) { placed[i] = target; continue; }
                Vector3 previous = placed[i];
                placed[i] = Cover.Move(previous, target, out var hit);
                lane[i] = -placed[i].x;
                if (hit.collider == null || (wallSplats & (1 << i)) == 0 ||
                    (target.x - previous.x) * sign <= 0 || hit.normal.x * sign > -.35f) continue;
                for (int j = impulses.Count - 1; j >= 0; j--)
                    if (impulses[j].player == i) impulses.RemoveAt(j);
                anchors[i] = lane[i] - sign * (steps[i].y + lunge[i]);
                impulses.Add(new Impulse { player = i, distance = sign * .21f });
                WallSplatted?.Invoke(i, hit);
            }
            // If cover absorbed one half of the separation, give the other fighter room.
            for (int i = 0; Cover != null && i < 2 && Gap < MinimumGap - .00001f; i++)
            {
                Vector3 target = placed[i] + Vector3.right * ((i == 0 ? 1 : -1) * (MinimumGap - Gap));
                target.x = Mathf.Clamp(target.x, -HalfWidth, HalfWidth);
                placed[i] = Cover.Move(placed[i], target, out _);
                lane[i] = -placed[i].x;
            }
        }
    }
}
