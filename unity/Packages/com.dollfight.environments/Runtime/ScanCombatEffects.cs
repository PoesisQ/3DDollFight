using GaussianSplatting.Runtime;
using UnityEngine;

namespace DollFight.Environments
{
    public sealed class ScanCombatEffects : MonoBehaviour
    {
        GaussianSplatRenderer scan;
        DollFightDemo duel;

        internal static void Bind(GaussianSplatRenderer renderer, DollFightDemo owner)
        {
            var effects = renderer.gameObject.AddComponent<ScanCombatEffects>();
            effects.scan = renderer;
            effects.duel = owner;
            effects.Subscribe();
        }

        void OnEnable() { if (duel != null) Subscribe(); }

        void Subscribe()
        {
            duel.ScanLayerMask = 1 << scan.gameObject.layer;
            duel.Feedback.Impacted += OnImpact;
            duel.Feedback.Cleared += scan.ClearImpacts;
        }

        void OnDisable()
        {
            if (duel != null)
            {
                duel.ScanLayerMask = 0;
                if (duel.Feedback != null)
                {
                    duel.Feedback.Impacted -= OnImpact;
                    duel.Feedback.Cleared -= scan.ClearImpacts;
                }
            }
            if (scan != null) scan.ClearImpacts();
        }

        void OnImpact(DuelImpact hit)
        {
            float radius;
            if (hit.kind == DuelImpactKind.GuardBreak) radius = 2.55f;
            else if (hit.kind != DuelImpactKind.Hit) return;
            else if (hit.contact.action == "ultimate") radius = 3;
            else if (hit.heavy) radius = 2.1f;
            else return;
            scan.AddImpact(hit.world, radius, hit.contact.attacker == 0 ? DuelUiArt.P1Rose : DuelUiArt.P2Cyan);
        }
    }
}
