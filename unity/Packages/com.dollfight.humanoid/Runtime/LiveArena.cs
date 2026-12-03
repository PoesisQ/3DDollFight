using System.Collections.Generic;
using UnityEngine;

namespace DollFight
{
    public sealed class LiveArena
    {
        public const float HalfWidth = 2.2f, MinimumGap = .55f, OpeningGap = 1.45f, SingleCameraOpeningGap = 1.20f;
        const float KnockTime = .25f, AnchorShare = .8f;
        readonly float[] anchors = new float[2], lane = new float[2], lunge = new float[2];
        readonly float[] advanceEarned = new float[2];
        readonly Vector2[] steps = new Vector2[2];
        readonly bool[] assisting = new bool[2], outside = new bool[2];
        readonly List<Impulse> impulses = new List<Impulse>(8);
        struct Impulse { public int player; public float distance, age; }

        public LiveArena() { Reset(); }
        public float Gap => lane[1] - lane[0];
        public bool Outside(int player) => outside[player];
        public Vector3 Horizontal(int player) =>
            new Vector3(-lane[player], 0, (player == 0 ? 1 : -1) * steps[player].x);

        public void Reset(float openingGap = OpeningGap)
        {
            impulses.Clear();
            for (int i = 0; i < 2; i++)
            {
                anchors[i] = lane[i] = (i == 0 ? -.5f : .5f) * openingGap;
                steps[i] = Vector2.zero;
                lunge[i] = 0;
                advanceEarned[i] = 0;
                assisting[i] = outside[i] = false;
            }
        }

        public void PushBack(int player, float metres)
        {
            if (metres <= 0) return;
            impulses.Add(new Impulse { player = player, distance = (player == 0 ? -1 : 1) * metres });
            advanceEarned[1 - player] = Mathf.Min(HalfWidth, advanceEarned[1 - player] + metres * AnchorShare);
        }

        internal void LandLunge(int player, float worldX)
        {
            float destination = player == 0
                ? Mathf.Clamp(-worldX, lane[0], lane[1] - MinimumGap)
                : Mathf.Clamp(-worldX, lane[0] + MinimumGap, lane[1]);
            anchors[player] = Mathf.Clamp(anchors[player] + destination - lane[player], -HalfWidth, HalfWidth);
            lane[player] = destination;
        }

        static float DeadZone(float value, float limit) =>
            Mathf.Sign(value) * Mathf.Min(limit, Mathf.Max(0, Mathf.Abs(value) - .03f));

        public void SetStep(int player, Vector2 sensorStep, float gain, bool strikingAndLeaning, float dt)
        {
            Vector2 target = new Vector2(DeadZone(sensorStep.x, .35f), DeadZone(sensorStep.y, .55f) * gain);
            float oldAdvance = Mathf.Max(0, steps[player].y);
            steps[player] = Vector2.Lerp(steps[player], target, 1f - Mathf.Exp(-dt / .065f));
            // After winning ground, the attacker can bring their feet back to the camera
            // centre, then take another step. Each metre claimed must first be earned by
            // knockback and physically recovered. A held lean cannot walk down the stage.
            float recovered = Mathf.Max(0, oldAdvance - Mathf.Max(0, steps[player].y));
            float claimed = Mathf.Min(advanceEarned[player], recovered);
            advanceEarned[player] -= claimed;
            anchors[player] = Mathf.Clamp(anchors[player] + (player == 0 ? claimed : -claimed), -HalfWidth, HalfWidth);
            assisting[player] = strikingAndLeaning && (assisting[player] || (Gap >= MinimumGap && Gap <= 1.35f));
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

            int pushing = 0;
            for (int i = impulses.Count - 1; i >= 0; i--)
            {
                var impulse = impulses[i];
                int slot = impulse.player;
                impulse.age += dt;
                float u = Mathf.Clamp01(impulse.age / KnockTime);
                float offset = impulse.distance * (1 - (1 - u) * (1 - u));
                if (impulse.age <= KnockTime) pushing |= 1 << slot;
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
            if (Gap >= MinimumGap) return;
            // At a wall, give the inside player the part of the separation the wall absorbed.
            float half = MinimumGap * .5f;
            float center = Mathf.Clamp((lane[0] + lane[1]) * .5f, -HalfWidth + half, HalfWidth - half);
            lane[0] = center - half;
            lane[1] = center + half;
        }
    }
}
