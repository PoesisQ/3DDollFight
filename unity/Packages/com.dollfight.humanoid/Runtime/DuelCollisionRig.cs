using System.Collections.Generic;
using UnityEngine;

namespace DollFight
{
    public enum DuelVolumeKind { Head, Torso, Leg, Punch, Kick, Stance }

    public readonly struct DuelCollisionVolume
    {
        public readonly int Player;
        public readonly DuelVolumeKind Kind;
        public readonly bool Left;
        public readonly Vector3 A, B;
        public readonly float Radius;

        public DuelCollisionVolume(int player, DuelVolumeKind kind, bool left, Vector3 a, Vector3 b, float radius)
        {
            Player = player; Kind = kind; Left = left;
            A = a; B = b; Radius = radius;
        }
    }

    public sealed class DuelCollisionRig
    {
        // The avatar's canonical array is HumanoidReplay.BoneOrder.
        readonly List<DuelCollisionVolume> volumes = new List<DuelCollisionVolume>(22);
        public IReadOnlyList<DuelCollisionVolume> Volumes => volumes;

        public void Refresh(HumanoidReplay[] actors)
        {
            volumes.Clear();
            if (actors == null) return;
            for (int player = 0; player < actors.Length; player++)
            {
                var actor = actors[player];
                if (actor == null || !actor.Ready) continue;
                var bones = actor.Bones;
                float scale = Scale(bones);
                Vector3 neck = bones[3].position, head = bones[4].position;
                Vector3 headUp = (head - neck).normalized;
                Add(player, DuelVolumeKind.Head, false, head, head + headUp * (.11f * scale), .105f * scale);
                Add(player, DuelVolumeKind.Torso, false, bones[0].position, bones[2].position, .178f * scale);
                AddSide(player, true, bones, 6, 7, 11, scale);
                AddSide(player, false, bones, 9, 10, 15, scale);
                Vector3 ground = bones[0].position;
                ground.y = .025f;
                Add(player, DuelVolumeKind.Stance, false, ground, ground + Vector3.up * (.7f * scale), StanceRadius(bones));
            }
        }

        void AddSide(int player, bool left, Transform[] bones, int elbow, int wrist, int thigh, float scale)
        {
            var upper = bones[thigh].position;
            var knee = bones[thigh + 1].position;
            var ankle = bones[thigh + 2].position;
            var toe = bones[thigh + 3];
            Add(player, DuelVolumeKind.Leg, left, upper, knee, .105f * scale);
            Add(player, DuelVolumeKind.Leg, left, knee, ankle, .077f * scale);
            Vector3 fist = bones[wrist].position + (bones[wrist].position - bones[elbow].position).normalized * (.055f * scale);
            Add(player, DuelVolumeKind.Punch, left, fist, fist, .082f * scale);
            Add(player, DuelVolumeKind.Kick, left, ankle, toe != null ? toe.position : ankle, .105f * scale);
        }

        void Add(int player, DuelVolumeKind kind, bool left, Vector3 a, Vector3 b, float radius)
            => volumes.Add(new DuelCollisionVolume(player, kind, left, a, b, radius));

        static float Scale(Transform[] bones)
            => Mathf.Clamp(Vector3.Distance(bones[0].position, bones[3].position) / .52f, .65f, 1.5f);

        internal static float StanceRadius(Transform[] bones) => .24f * Scale(bones);

        // Ask only for the attacking limb of an active strike. A contact result
        // supplies geometry, leaving attack timing and damage to the caller.
        public bool TryHit(int player, DuelVolumeKind strike, bool left, out DuelCollisionVolume target)
            => TryHit(player, strike, left, null, out target);

        internal bool TryHit(int player, DuelVolumeKind strike, bool left, Vector3? sweepFrom,
            out DuelCollisionVolume target)
        {
            target = default;
            if (strike != DuelVolumeKind.Punch && strike != DuelVolumeKind.Kick) return false;
            foreach (var attack in volumes)
            {
                if (attack.Player != player || attack.Kind != strike || attack.Left != left) continue;
                float closest = float.PositiveInfinity;
                foreach (var hurt in volumes)
                {
                    if (hurt.Player == player ||
                        (hurt.Kind != DuelVolumeKind.Head && hurt.Kind != DuelVolumeKind.Torso && hurt.Kind != DuelVolumeKind.Leg))
                        continue;
                    float distance = SegmentDistanceSquared(sweepFrom ?? attack.A, attack.B, hurt.A, hurt.B);
                    float radius = attack.Radius + hurt.Radius;
                    if (distance <= radius * radius && distance < closest)
                    { closest = distance; target = hurt; }
                }
                return !float.IsPositiveInfinity(closest);
            }
            return false;
        }

        internal Vector3 Fist(int player, bool left)
        {
            foreach (var volume in volumes)
                if (volume.Player == player && volume.Kind == DuelVolumeKind.Punch && volume.Left == left)
                    return volume.B;
            return Vector3.zero;
        }

        public static float SegmentDistanceSquared(Vector3 p, Vector3 q, Vector3 a, Vector3 b)
        {
            const float epsilon = 1e-7f;
            Vector3 u = q - p, v = b - a, r = p - a;
            float uu = Vector3.Dot(u,u), vv = Vector3.Dot(v,v), vr = Vector3.Dot(v,r);
            float s = 0, t = 0;
            if (uu > epsilon)
            {
                float ur = Vector3.Dot(u,r);
                if (vv <= epsilon) s = Mathf.Clamp01(-ur / uu);
                else
                {
                    float uv = Vector3.Dot(u,v), denominator = uu * vv - uv * uv;
                    if (denominator > epsilon * uu * vv) s = Mathf.Clamp01((uv * vr - ur * vv) / denominator);
                    t = (uv * s + vr) / vv;
                    if (t < 0) { t = 0; s = Mathf.Clamp01(-ur / uu); }
                    else if (t > 1) { t = 1; s = Mathf.Clamp01((uv - ur) / uu); }
                }
            }
            else if (vv > epsilon) t = Mathf.Clamp01(vr / vv);
            return (r + s * u - t * v).sqrMagnitude;
        }

        // Sweep the relative displacement of two horizontal discs. Resolve on
        // the approaching side even when the requested endpoints already crossed.
        public static void ResolveStance(Vector3 previous0, Vector3 previous1,
            ref Vector3 position0, ref Vector3 position1, float separation)
        {
            Vector3 start = previous1 - previous0, end = position1 - position0;
            start.y = end.y = 0;
            Vector3 motion = end - start;
            float radiusSquared = separation * separation;
            Vector3 normal = Vector3.zero;
            float speedSquared = motion.sqrMagnitude;
            float startGap = start.sqrMagnitude - radiusSquared;
            if (startGap >= -1e-5f && speedSquared > 1e-8f)
            {
                float approach = Vector3.Dot(start, motion);
                float discriminant = approach * approach - speedSquared * Mathf.Max(0, startGap);
                if (approach < 0 && discriminant >= 0)
                {
                    float contact = (-approach - Mathf.Sqrt(discriminant)) / speedSquared;
                    if (contact >= 0 && contact <= 1) normal = (start + contact * motion).normalized;
                }
            }
            else if (start.sqrMagnitude > 1e-8f && Vector3.Dot(end, start) < 0)
                normal = start.normalized;
            if (normal == Vector3.zero && end.sqrMagnitude < radiusSquared)
                normal = end.sqrMagnitude > 1e-8f ? end.normalized :
                    start.sqrMagnitude > 1e-8f ? start.normalized : Vector3.right;
            if (normal == Vector3.zero) return;
            Vector3 correction = normal * Mathf.Max(0, separation - Vector3.Dot(end, normal)) * .5f;
            position0 -= correction;
            position1 += correction;
        }
    }
}
