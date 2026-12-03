using System;
using UnityEngine;

namespace DollFight
{
    sealed class DuelImpactEffects
    {
        const string EffectsPath = "DollFight/CombatFX/";
        const int InstancesPerStrike = 2;
        const double ImpactLifetime = .54;
        readonly GameObject root;
        readonly Impact[] punches, kicks;
        public int PunchCount { get; private set; }
        public int KickCount { get; private set; }

        sealed class Impact
        {
            public GameObject Object;
            public ParticleSystem Emitter;
            public ParticleSystem LightEmitter;
            public double Expires;
        }

        public DuelImpactEffects(Transform parent)
        {
            root = new GameObject("Duel combat effect pools");
            root.SetActive(false);
            root.transform.SetParent(parent, false);
            punches = BuildPool("PunchImpact3D");
            kicks = BuildPool("KickImpact3D");
            root.SetActive(true);
        }

        Impact[] BuildPool(string name)
        {
            var prefab = Resources.Load<GameObject>(EffectsPath + "Prefabs/" + name);
            if (prefab == null)
            {
                Debug.LogWarning("DollFight combat effect prefab unavailable: " + name);
                return Array.Empty<Impact>();
            }

            var instances = new Impact[InstancesPerStrike];
            for (int i = 0; i < instances.Length; i++)
            {
                GameObject instance = UnityEngine.Object.Instantiate(prefab, root.transform);
                instance.SetActive(false);
                var entry = new Impact { Object = instance, Emitter = instance.GetComponent<ParticleSystem>() };
                foreach (ParticleSystem system in instance.GetComponentsInChildren<ParticleSystem>(true))
                {
                    var main = system.main;
                    main.playOnAwake = false;
                    main.stopAction = ParticleSystemStopAction.None;
                    main.useUnscaledTime = true;
                    var lights = system.lights;
                    if (lights.enabled)
                    {
                        entry.LightEmitter = system;
                        lights.enabled = false;
                    }
                }
                instances[i] = entry;
            }
            return instances;
        }

        public void Play(Vector3 position, Vector3 direction, bool kick, float intensity, bool extraViews, double now)
        {
            Impact[] pool = kick ? kicks : punches;
            if (pool.Length == 0 || intensity <= 0) return;
            Impact slot = pool[0];
            for (int i = 1; i < pool.Length; i++)
                if (pool[i].Expires < slot.Expires) slot = pool[i];
            Stop(slot);
            slot.Object.transform.SetPositionAndRotation(position, Quaternion.LookRotation(direction, Vector3.up));
            slot.Object.transform.localScale = Vector3.one * Mathf.Lerp(.58f, 1.23f, intensity / 1.5f);
            if (slot.LightEmitter != null)
            {
                var lights = slot.LightEmitter.lights;
                // One gameplay view can afford a brief local light. Extra views
                // retain the emissive core and halo with fewer additive light passes.
                lights.enabled = !extraViews;
            }
            slot.Object.SetActive(true);
            slot.Emitter.Play(true);
            slot.Expires = now + ImpactLifetime;
            if (kick) KickCount++; else PunchCount++;
        }

        public void Tick(double now)
        {
            Expire(punches, now);
            Expire(kicks, now);
        }

        static void Expire(Impact[] pool, double now)
        {
            foreach (var slot in pool)
                if (slot.Expires > 0 && now >= slot.Expires) Stop(slot);
        }

        static void Stop(Impact slot)
        {
            if (slot.Expires <= 0) return;
            slot.Emitter.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            slot.Object.SetActive(false);
            slot.Expires = 0;
        }

        public void Clear()
        {
            foreach (var slot in punches) Stop(slot);
            foreach (var slot in kicks) Stop(slot);
        }

        public void Dispose()
        {
            UnityEngine.Object.Destroy(root);
        }
    }
}
