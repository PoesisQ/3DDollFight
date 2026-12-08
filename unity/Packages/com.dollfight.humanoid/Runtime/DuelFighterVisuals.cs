using System;
using System.Collections.Generic;
using UnityEngine;

namespace DollFight
{
    /// <summary>Per-renderer faction rim and two/three rendered-frame hit confirmation.</summary>
    [DefaultExecutionOrder(13600)]
    public sealed class DuelFighterVisuals : MonoBehaviour
    {
        static readonly int RimColorId = Shader.PropertyToID("_RimColor");
        static readonly int RimPowerId = Shader.PropertyToID("_RimPower");
        static readonly int RimStrengthId = Shader.PropertyToID("_RimStrength");
        static readonly int HitFlashId = Shader.PropertyToID("_HitFlash");
        static readonly int HitColorId = Shader.PropertyToID("_HitColor");
        static readonly int HitPointId = Shader.PropertyToID("_HitPoint");
        readonly List<Renderer> targets = new List<Renderer>();
        readonly List<MaterialPropertyBlock> blocks = new List<MaterialPropertyBlock>();
        DuelFeedback feedback;
        int player, flashFrames, flashLength;
        float flashStrength, displayedFlash = -1;
        Vector3 hitPoint;
        Color hitColor = Color.white;

        public void Initialize(DollFightDemo demo, HumanoidReplay actor, int slot)
        {
            player = slot;
            feedback = demo.Feedback;
            if (actor == null || actor.ModelRoot == null) return;
            Color team = slot == 0 ? new Color(1f, .28f, .66f) : new Color(.30f, .84f, 1f);
            Color rim = Color.Lerp(team, new Color(1f, .91f, .78f), .42f);
            hitColor = Color.Lerp(team, Color.white, .72f);
            foreach (var renderer in actor.ModelRoot.GetComponentsInChildren<Renderer>(true))
            {
                bool supported = false;
                foreach (var material in renderer.sharedMaterials)
                    if (material != null && material.shader != null && material.shader.name == "DollFight/Fighter Rim")
                    { supported = true; break; }
                if (!supported) continue;
                var block = new MaterialPropertyBlock();
                renderer.GetPropertyBlock(block);
                block.SetColor(RimColorId, rim);
                block.SetFloat(RimPowerId, 3.1f);
                block.SetFloat(RimStrengthId, .68f);
                block.SetColor(HitColorId, hitColor);
                block.SetFloat(HitFlashId, 0);
                renderer.SetPropertyBlock(block);
                targets.Add(renderer);
                blocks.Add(block);
            }
            if (feedback != null) { feedback.Impacted += OnImpact; feedback.Cleared += OnCleared; }
        }

        void OnImpact(DuelImpact impact)
        {
            var contact = impact.contact;
            if (contact == null || impact.kind == DuelImpactKind.Dodge) return;
            if (feedback != null && feedback.intensity <= 0) return;
            if (impact.kind == DuelImpactKind.Glancing && contact.damage <= 0) return;
            int victim = impact.kind == DuelImpactKind.Parry ? contact.attacker : contact.defender;
            if (victim != player && impact.kind != DuelImpactKind.Clash) return;
            hitPoint = impact.world;
            float strength = impact.kind == DuelImpactKind.Block ? .38f : impact.heavy ? 1f : .78f;
            flashStrength = strength * Mathf.Clamp01(feedback.intensity);
            flashFrames = flashLength = impact.heavy || impact.kind == DuelImpactKind.GuardBreak ? 3 : 2;
            displayedFlash = -1; // Consecutive contacts may have equal strength at different positions.
        }

        void OnCleared() { flashFrames = 0; flashStrength = 0; }

        void LateUpdate()
        {
            float value = flashFrames > 0 ? flashStrength * flashFrames / flashLength : 0;
            if (!Mathf.Approximately(value, displayedFlash))
            {
                displayedFlash = value;
                for (int i = 0; i < targets.Count; i++)
                {
                    if (targets[i] == null) continue;
                    blocks[i].SetFloat(HitFlashId, value);
                    if (value > 0) blocks[i].SetVector(HitPointId, hitPoint);
                    targets[i].SetPropertyBlock(blocks[i]);
                }
            }
            if (flashFrames > 0) flashFrames--;
        }

        void OnDestroy()
        {
            if (feedback != null) { feedback.Impacted -= OnImpact; feedback.Cleared -= OnCleared; }
        }
    }
}
