using UnityEngine;

namespace DollFight
{
    public sealed class LiveStageCover
    {
        public const int Layer = 25;
        const int Mask = 1 << Layer;
        const float BodyRadius = .19f, Skin = .004f;
        readonly PhysicsScene scene;
        readonly Collider[] overlaps = new Collider[4];
        public event System.Action<int, Vector3> WaveAbsorbed;
        public LiveStageCover(PhysicsScene scene) { this.scene = scene; }

        public bool Trace(Vector3 from, Vector3 to, out RaycastHit hit, float radius = .02f)
        {
            Vector3 delta = to - from;
            if (delta.sqrMagnitude < 1e-12f) { hit = default; return false; }
            return scene.SphereCast(from, radius, delta.normalized, out hit, delta.magnitude, Mask, QueryTriggerInteraction.Ignore);
        }

        internal bool StopsWave(int owner, Vector3 from, Vector3 to, float radius, bool launch)
        {
            if (Trace(from, to, out var hit, radius))
            {
                WaveAbsorbed?.Invoke(owner, hit.point);
                return true;
            }
            if (!launch || scene.OverlapSphere(to, radius, overlaps, Mask, QueryTriggerInteraction.Ignore) == 0) return false;
            WaveAbsorbed?.Invoke(owner, overlaps[0].ClosestPoint(to));
            return true;
        }

        public Vector3 Move(Vector3 from, Vector3 to, out RaycastHit firstHit)
        {
            firstHit = default;
            Vector3 delta = to - from;
            for (int pass = 0; pass < 2; pass++)
            {
                float length = delta.magnitude;
                if (length < .00001f) break;
                Vector3 direction = delta / length;
                if (!scene.CapsuleCast(from + Vector3.up * .32f, from + Vector3.up * 1.45f, BodyRadius,
                    direction, out var hit, length + Skin, Mask, QueryTriggerInteraction.Ignore))
                    return from + delta;
                if (pass == 0) firstHit = hit;
                float travel = Mathf.Clamp(hit.distance - Skin, 0, length);
                from += direction * travel;
                delta = Vector3.ProjectOnPlane(direction * (length - travel), hit.normal);
                delta.y = 0;
            }
            return from;
        }
    }
}
