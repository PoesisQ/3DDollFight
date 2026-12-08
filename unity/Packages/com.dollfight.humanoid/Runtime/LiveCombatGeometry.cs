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
        public readonly Vector3[] palmCenter = new Vector3[2], shieldNormal = new Vector3[2];
        // Bits 0/1 are left/right hands; bits 2/3 are left/right legs.
        public int windupMask;
        public bool windingUp, crouching, dodging;

        public LiveCombatFrame()
        {
            for (int i = 0; i < visible.Length; i++) visible[i] = true;
        }

        internal void CopyPose(LiveCombatFrame source)
        {
            System.Array.Copy(source.bones, bones, 19);
            System.Array.Copy(source.visible, visible, 19);
            System.Array.Copy(source.palmCenter, palmCenter, 2);
            System.Array.Copy(source.shieldNormal, shieldNormal, 2);
        }

        internal void Interpolate(LiveCombatFrame from, LiveCombatFrame to, float t)
        {
            for (int i = 0; i < bones.Length; i++)
            {
                visible[i] = to.visible[i] && (from.visible[i] || t >= 1);
                bones[i] = Vector3.LerpUnclamped(from.bones[i], to.bones[i], t);
            }
            for (int side = 0; side < 2; side++)
            {
                palmCenter[side] = Vector3.Lerp(from.palmCenter[side], to.palmCenter[side], t);
                Vector3 a = from.shieldNormal[side], b = to.shieldNormal[side];
                shieldNormal[side] = b == Vector3.zero || (a == Vector3.zero && t < 1) ? Vector3.zero :
                    Vector3.Lerp(a, b, t).normalized;
            }
        }

        public Vector3 ShieldCenter(int side) => palmCenter[side] + shieldNormal[side] * .045f;
    }

    internal static class LiveCombatGeometry
    {
        // Head first resolves an exact tie at the neck. A guard is tested before any hurt volume.
        static readonly int[] HurtStart = { 4, 0, 11, 12, 15, 16 };
        static readonly int[] HurtEnd = { 4, 2, 12, 13, 16, 17 };

        // The two capsules for each leg run from thigh to knee and knee to ankle.
        internal static int LegSide(int hurtIndex) => hurtIndex < 2 ? -1 : (hurtIndex - 2) / 2;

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

        internal const float HandExtend = .22f, HandRadius = .17f;
        internal const float ShieldRadius = .23f;
        const float HeadBottom = .02f, HeadTop = .12f, TorsoNeckBlend = .80f;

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
            int parent = pose.visible[wrist - 1] ? wrist - 1 : pose.visible[wrist - 2] ? wrist - 2 : -1;
            if (parent >= 0)
            {
                Vector3 axis = root - pose.bones[parent];
                if (axis.sqrMagnitude > 1e-6f) tip += axis.normalized * HandExtend;
            }
            volume = new Volume(root, tip, HandRadius, "hand");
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
            if (index == 1)
            {
                // HumanBodyBones.Chest sits at the lower ribcage on rigs with an UpperChest bone.
                // Extend towards Neck so shoulder-height punches hit the upper chest instead of a gap.
                Vector3 top = pose.visible[3] ? Vector3.Lerp(pose.bones[b], pose.bones[3], TorsoNeckBlend) : pose.bones[b];
                volume = new Volume(pose.bones[a], top, .19f, "torso");
                return pose.visible[a] && pose.visible[b];
            }
            volume = new Volume(pose.bones[a], pose.bones[b], .09f, "leg");
            return pose.visible[a] && pose.visible[b];
        }

        // Closest pair on two closed line segments, including point-point, point-segment
        // and parallel segments. Both parameters are clamped to the segments' endpoints.
        static bool Touches(Volume weapon, Volume target, out Vector3 contact, out float distance, bool midpoint = false)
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
            float sqr = delta.sqrMagnitude;
            contact = center + (midpoint ? delta * .5f : Vector3.ClampMagnitude(delta, target.radius));
            if (sqr > radius * radius) { distance = float.PositiveInfinity; return false; }
            distance = Mathf.Sqrt(sqr);
            return true;
        }

        internal static bool FistContact(LiveCombatFrame first, int firstSide, LiveCombatFrame second, int secondSide,
            out Vector3 point)
        {
            point = default;
            return Weapon(first, false, firstSide, false, out var a) && Weapon(second, false, secondSide, false, out var b) &&
                Touches(a, b, out point, out _, midpoint: true);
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
                        if (Guard(target, side, part == 0, out var guard) && Touches(weapon, guard, out point, out _))
                        { guardSide = side; return true; }
                }
            }
            guardSide = -1; point = default; return false;
        }

        internal static bool HurtContact(LiveCombatFrame source, int side, bool both, bool kick, bool knee,
            LiveCombatFrame target, bool legs, out int hurtIndex, out string zone, out Vector3 point)
        {
            hurtIndex = -1; zone = ""; point = default;
            float best = float.PositiveInfinity;
            for (int i = 0; i < (legs ? HurtStart.Length : 2); i++)
            {
                if (!Hurt(target, i, out var hurt)) continue;
                for (int hand = 0; hand < (both ? 2 : 1); hand++)
                    if (Weapon(source, kick, both ? hand : side, knee, out var weapon) &&
                        Touches(weapon, hurt, out var hit, out float distance) && distance < best - 1e-4f)
                    { best = distance; hurtIndex = i; zone = hurt.zone; point = hit; }
            }
            return hurtIndex >= 0;
        }

        internal static bool HurtVisible(LiveCombatFrame pose, int index) =>
            pose.visible[HurtStart[index]] && pose.visible[HurtEnd[index]];

        internal static bool ShieldContact(LiveCombatFrame target, Vector3 center, float radius,
            Vector3 incoming, bool obliqueOnly, out int side, out Vector3 point)
        {
            float closest = float.PositiveInfinity;
            side = -1; point = default;
            for (int i = 0; i < 2; i++)
            {
                Vector3 n = target.shieldNormal[i];
                float incidence = -Vector3.Dot(incoming, n);
                if (incidence <= .015f || (obliqueOnly && (incidence < .18f || incidence > .83f))) continue;
                Vector3 origin = target.ShieldCenter(i), delta = center - origin;
                float height = Vector3.Dot(delta, n);
                if (height < -.005f || height > radius) continue;
                Vector3 nearest = origin + Vector3.ClampMagnitude(delta - n * height, ShieldRadius);
                float distance = (center - nearest).sqrMagnitude;
                if (distance > radius * radius || distance >= closest) continue;
                side = i; point = nearest; closest = distance;
            }
            return side >= 0;
        }

        internal static bool DeflectHeavy(LiveCombatFrame source, LiveCombatFrame from, LiveCombatFrame to,
            int hand, LiveCombatFrame target, out int side, out Vector3 point, out Vector3 slide)
        {
            side = -1; point = slide = default;
            if (!Weapon(source, false, hand, false, out var fist)) return false;
            Vector3 travel = to.bones[7 + 3 * hand] - from.bones[7 + 3 * hand];
            Vector3 incoming = (travel.sqrMagnitude > .000001f ? travel : fist.b - fist.a).normalized;
            if (!ShieldContact(target, fist.b, fist.radius, incoming, true, out side, out point)) return false;
            slide = Vector3.ProjectOnPlane(incoming, target.shieldNormal[side]).normalized;
            return true;
        }

        internal static bool WaveHurt(LiveCombatFrame target, Vector3 center, float radius, bool legs,
            out Vector3 point, out string zone, out int leg)
        {
            var sphere = new Volume(center, center, radius, "energy_wave");
            for (int i = 0; i < (legs ? HurtStart.Length : 2); i++)
                if (Hurt(target, i, out var hurt) && Touches(sphere, hurt, out point, out _))
                { zone = hurt.zone; leg = LegSide(i); return true; }
            point = default; zone = ""; leg = -1; return false;
        }

        internal static float MaxTravel(LiveCombatFrame from, LiveCombatFrame to)
        {
            float largest = 0;
            for (int i = 0; i < 19; i++)
                if (from.visible[i] && to.visible[i])
                    largest = Mathf.Max(largest, (from.bones[i] - to.bones[i]).sqrMagnitude);
            // A rotating forearm or neck also moves the fist face and head crown.
            for (int side = 0; side < 2; side++)
            {
                if (Weapon(from, false, side, false, out var a) && Weapon(to, false, side, false, out var b))
                    largest = Mathf.Max(largest, (a.b - b.b).sqrMagnitude);
                if (from.shieldNormal[side] != Vector3.zero && to.shieldNormal[side] != Vector3.zero)
                {
                    float rimTravel = Vector3.Distance(from.ShieldCenter(side), to.ShieldCenter(side)) +
                        ShieldRadius * Vector3.Distance(from.shieldNormal[side], to.shieldNormal[side]);
                    largest = Mathf.Max(largest, rimTravel * rimTravel);
                }
            }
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
