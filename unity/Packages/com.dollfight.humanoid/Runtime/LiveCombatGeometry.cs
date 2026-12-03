using System.Collections.Generic;
using UnityEngine;

namespace DollFight
{
    /// <summary>One post-retarget, pre-reaction pose, in Unity world metres and HumanoidReplay.BoneOrder.</summary>
    public sealed class LiveCombatFrame
    {
        public readonly Vector3[] bones = new Vector3[19];
        public readonly bool[] visible = new bool[19];
        public int guardMask, parryMask;
        // Bits 0/1 are left/right hands; bits 2/3 are left/right legs.
        public int windupMask;
        public bool windingUp, crouching, dodging, overdriveGesture;

        public LiveCombatFrame()
        {
            for (int i = 0; i < visible.Length; i++) visible[i] = true;
        }

        internal void CopyPose(LiveCombatFrame source)
        {
            System.Array.Copy(source.bones, bones, 19);
            System.Array.Copy(source.visible, visible, 19);
        }

        internal void Interpolate(LiveCombatFrame from, LiveCombatFrame to, float t)
        {
            for (int i = 0; i < bones.Length; i++)
            {
                visible[i] = to.visible[i] && (from.visible[i] || t >= 1);
                bones[i] = Vector3.LerpUnclamped(from.bones[i], to.bones[i], t);
            }
        }
    }

    internal static class LiveCombatGeometry
    {
        // Head first resolves an exact tie at the neck. A guard is tested before any hurt volume.
        static readonly int[] HurtStart = { 4, 0, 11, 12, 15, 16 };
        static readonly int[] HurtEnd = { 4, 2, 12, 13, 16, 17 };

        internal struct Volume
        {
            public Vector3 a, b;
            public float radius;
            public string zone;

            public Volume(Vector3 a, Vector3 b, float radius, string zone)
            {
                this.a = a; this.b = b; this.radius = radius; this.zone = zone;
            }
        }

        const float HandExtend = .10f, HeadBottom = .02f, HeadTop = .12f;

        static bool Weapon(LiveCombatFrame pose, bool kick, int side, bool knee, out Volume volume)
        {
            if (kick)
            {
                int joint = (knee ? 12 : 13) + side * 4;
                int end = !knee && pose.visible[joint + 1] ? joint + 1 : joint;
                volume = new Volume(pose.bones[joint], pose.bones[end], .12f, knee ? "knee" : "foot");
                return pose.visible[joint];
            }
            int wrist = 7 + side * 3;
            Vector3 root = pose.bones[wrist], tip = root;
            if (pose.visible[wrist - 1]) tip += (root - pose.bones[wrist - 1]).normalized * HandExtend;
            volume = new Volume(root, tip, .10f, "hand");
            return pose.visible[wrist];
        }

        static bool Guard(LiveCombatFrame pose, int side, bool palm, out Volume volume)
        {
            int wrist = 7 + side * 3;
            int start = palm ? wrist : wrist - 1;
            volume = new Volume(pose.bones[start], pose.bones[wrist], palm ? .12f : .11f, "guard");
            return pose.visible[start] && pose.visible[wrist];
        }

        static bool Hurt(LiveCombatFrame pose, int index, out Volume volume)
        {
            int a = HurtStart[index], b = HurtEnd[index];
            if (index == 0)
            {
                // HumanBodyBones.Head sits at the skull base; extend along the head axis to cover the face and crown.
                Vector3 up = pose.visible[3] ? pose.bones[4] - pose.bones[3] : Vector3.up;
                up = up.sqrMagnitude > 1e-6f ? up.normalized : Vector3.up;
                volume = new Volume(pose.bones[4] + up * HeadBottom, pose.bones[4] + up * HeadTop, .16f, "head");
                return pose.visible[4];
            }
            volume = new Volume(pose.bones[a], pose.bones[b], index == 1 ? .19f : .09f,
                index == 1 ? "torso" : "leg");
            return pose.visible[a] && pose.visible[b];
        }

        // Closest pair on two closed line segments, including point-point, point-segment
        // and parallel segments. Both parameters are clamped to the segments' endpoints.
        static bool Touches(Volume weapon, Volume target, out Vector3 contact)
        {
            Vector3 u = weapon.b - weapon.a, v = target.b - target.a, w = weapon.a - target.a;
            float uu = Vector3.Dot(u, u), vv = Vector3.Dot(v, v), uv = Vector3.Dot(u, v);
            float uw = Vector3.Dot(u, w), vw = Vector3.Dot(v, w);
            float s = 0, t = 0;
            if (uu > 1e-10f)
            {
                float det = uu * vv - uv * uv;
                if (det > 1e-12f) s = Mathf.Clamp01((uv * vw - vv * uw) / det);
                else if (vv <= 1e-10f) s = Mathf.Clamp01(-uw / uu);
            }
            if (vv > 1e-10f)
            {
                t = (uv * s + vw) / vv;
                if (t < 0 || t > 1)
                {
                    t = Mathf.Clamp01(t);
                    if (uu > 1e-10f) s = Mathf.Clamp01((uv * t - uw) / uu);
                }
            }
            Vector3 center = target.a + t * v;
            Vector3 delta = weapon.a + s * u - center;
            float radius = weapon.radius + target.radius;
            contact = center + Vector3.ClampMagnitude(delta, target.radius);
            return delta.sqrMagnitude <= radius * radius;
        }

        internal static bool GuardContact(LiveCombatFrame source, int attackSide, bool both, bool kick, bool knee,
            LiveCombatFrame target, int mask, out int guardSide, out Vector3 point)
        {
            for (int hand = 0; hand < (both ? 2 : 1); hand++)
            {
                if (!Weapon(source, kick, both ? hand : attackSide, knee, out var weapon)) continue;
                for (int side = 0; side < 2; side++)
                {
                    if ((mask & (1 << side)) == 0) continue;
                    for (int part = 0; part < 2; part++)
                        if (Guard(target, side, part == 0, out var guard) && Touches(weapon, guard, out point))
                        { guardSide = side; return true; }
                }
            }
            guardSide = -1; point = default; return false;
        }

        internal static bool HurtContact(LiveCombatFrame source, int side, bool both, bool kick, bool knee,
            LiveCombatFrame target, bool legs, out int hurtIndex, out string zone, out Vector3 point)
        {
            for (int i = 0; i < (legs ? HurtStart.Length : 2); i++)
            {
                if (!Hurt(target, i, out var hurt)) continue;
                for (int hand = 0; hand < (both ? 2 : 1); hand++)
                    if (Weapon(source, kick, both ? hand : side, knee, out var weapon) && Touches(weapon, hurt, out point))
                    { hurtIndex = i; zone = hurt.zone; return true; }
            }
            hurtIndex = -1; zone = ""; point = default; return false;
        }

        internal static bool HurtVisible(LiveCombatFrame pose, int index) =>
            pose.visible[HurtStart[index]] && pose.visible[HurtEnd[index]];

        internal static float MaxTravel(LiveCombatFrame from, LiveCombatFrame to)
        {
            float largest = 0;
            for (int i = 0; i < 19; i++)
                if (from.visible[i] && to.visible[i])
                    largest = Mathf.Max(largest, (from.bones[i] - to.bones[i]).sqrMagnitude);
            // A rotating forearm or neck also moves the fist face and head crown.
            for (int side = 0; side < 2; side++)
                if (Weapon(from, false, side, false, out var a) && Weapon(to, false, side, false, out var b))
                    largest = Mathf.Max(largest, (a.b - b.b).sqrMagnitude);
            if (Hurt(from, 0, out var headFrom) && Hurt(to, 0, out var headTo))
                largest = Mathf.Max(largest, (headFrom.b - headTo.b).sqrMagnitude);
            return Mathf.Sqrt(largest);
        }

        internal static void AddDefense(List<DuelCapsule> target, int player, LiveCombatFrame pose, bool legs, int guardMask)
        {
            for (int i = 0; i < (legs ? HurtStart.Length : 2); i++)
                if (Hurt(pose, i, out var hurt)) target.Add(Display(player, hurt));
            for (int side = 0; side < 2; side++)
                if ((guardMask & (1 << side)) != 0)
                    for (int part = 0; part < 2; part++)
                        if (Guard(pose, side, part == 0, out var guard)) target.Add(Display(player, guard));
        }

        internal static void AddWeapon(List<DuelCapsule> target, int player, LiveCombatFrame pose, bool kick, int side, bool knee)
        {
            if (Weapon(pose, kick, side, knee, out var volume)) target.Add(Display(player, volume));
        }

        // StageToUnity is an X reflection and therefore its own inverse.
        static DuelCapsule Display(int player, Volume shape) => new DuelCapsule {
            player = player, zone = shape.zone, radius = shape.radius,
            a = HumanoidReplay.StageToUnity(shape.a), b = HumanoidReplay.StageToUnity(shape.b)
        };
    }
}
