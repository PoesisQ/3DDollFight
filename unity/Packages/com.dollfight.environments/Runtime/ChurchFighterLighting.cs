using System.Collections.Generic;
using GaussianSplatting.Runtime;
using UnityEngine;

namespace DollFight.Environments
{
    // Read the final duel pose, once for all cameras, before the art pass updates its shadows.
    [DefaultExecutionOrder(12400)]
    public sealed class ChurchFighterLighting : MonoBehaviour
    {
        const int SampleBudget = 131072, MaxGroups = 256, Lanes = 64, Lobes = 6;
        const float SampleInterval = .10f;
        const string ProbeKeyword = "DOLLFIGHT_SCAN_PROBE";
        readonly HashSet<Material>[] surfaces = { new(), new() };
        readonly Vector4[] soles = new Vector4[4], torso = new Vector4[2];
        readonly Vector4[] probeFeet = new Vector4[2], probeChest = new Vector4[2];
        GaussianSplatRenderer scan;
        DollFightDemo duel;
        DuelArtDirection art;
        ComputeShader sample;
        GraphicsBuffer partials;
        RenderTexture atlas;
        int gather, fit;
        float nextSample;
        Matrix4x4 lastScanMatrix;
        bool probeDirty;

        internal static void Bind(GaussianSplatRenderer scan, DollFightDemo duel)
        {
            var shader = Resources.Load<ComputeShader>("ChurchLightProbes");
            if (shader == null || !SystemInfo.SupportsRandomWriteOnRenderTextureFormat(RenderTextureFormat.ARGBFloat)) return;
            int gather = shader.FindKernel("Gather"), fit = shader.FindKernel("Fit");
            if (!shader.IsSupported(gather) || !shader.IsSupported(fit)) return;
            var lighting = scan.gameObject.AddComponent<ChurchFighterLighting>();
            lighting.scan = scan;
            lighting.duel = duel;
            lighting.art = duel.GetComponent<DuelArtDirection>();
            lighting.sample = shader;
            lighting.gather = gather;
            lighting.fit = fit;
            for (int p = 0; p < duel.Actors.Length; p++)
            {
                // ApplyLitSurfaces creates per-actor materials, also shared by that actor's own-view rig.
                // Leaving renderer property blocks to DuelFighterVisuals preserves hit flashes.
                foreach (var renderer in duel.Actors[p].ModelRoot.GetComponentsInChildren<Renderer>(true))
                foreach (var material in renderer.sharedMaterials)
                    if (material != null && material.HasProperty("_ScanProbeAtlas")) lighting.surfaces[p].Add(material);
            }
        }

        void LateUpdate()
        {
            if (scan == null || !scan.HasValidRenderSetup || duel == null || !duel.Ready)
            {
                ReleaseProbes();
                return;
            }
            if (atlas == null)
            {
                atlas = new RenderTexture(4, 2, 0, RenderTextureFormat.ARGBFloat, RenderTextureReadWrite.Linear) {
                    name = "Saint Maurice fighter light probes", enableRandomWrite = true,
                    filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp
                };
                if (!atlas.Create()) { enabled = false; return; }
                partials = new GraphicsBuffer(GraphicsBuffer.Target.Structured, 2 * MaxGroups * Lobes, 16);
                BindSurfaces(atlas);
                art.SetSplatContactShadows(true);
                probeDirty = true;
                nextSample = 0;
            }
            for (int p = 0; p < 2; p++) UpdatePose(p);
            Matrix4x4 matrix = scan.transform.localToWorldMatrix;
            probeDirty |= matrix != lastScanMatrix;
            if (probeDirty && Time.unscaledTime >= nextSample)
            {
                FitProbes();
                lastScanMatrix = matrix;
                nextSample = Time.unscaledTime + SampleInterval;
                probeDirty = false;
                scan.InvalidateTemporalHistory();
            }
            scan.SetContactShadows(atlas, soles, torso);
        }

        void UpdatePose(int p)
        {
            var actor = duel.Actors[p];
            Vector4 feetAnchor = default, chestAnchor = default;
            torso[p] = default;
            if (actor != null && actor.isActiveAndEnabled && actor.Ready)
            {
                var bones = actor.Bones;
                var contact = actor.SoleContact;
                contact?.Refresh();
                for (int side = 0; side < 2; side++)
                {
                    int foot = side == 0 ? 13 : 17;
                    Vector3 ankle = bones[foot].position, toes = bones[foot + 1].position;
                    Vector3 sole = (ankle + toes) * .5f;
                    sole.y = contact?.SoleHeightCached(side) ?? Mathf.Min(ankle.y - .07f, toes.y - .025f);
                    soles[2 * p + side] = new Vector4(sole.x, sole.y, sole.z, .23f);
                }
                Vector3 feet = (soles[2 * p] + soles[2 * p + 1]) * .5f;
                Vector3 chest = bones[2].position;
                if (float.IsFinite(feet.sqrMagnitude) && float.IsFinite(chest.sqrMagnitude))
                {
                    feetAnchor = new Vector4(feet.x, feet.y + .18f, feet.z, 1 / (2.4f * 2.4f));
                    chestAnchor = new Vector4(chest.x, chest.y, chest.z, 1 / (4f * 4f));
                    torso[p] = new Vector4(chest.x, chest.y, chest.z, .34f);
                }
            }
            probeDirty |= probeFeet[p] != feetAnchor || probeChest[p] != chestAnchor;
            probeFeet[p] = feetAnchor;
            probeChest[p] = chestAnchor;
        }

        void FitProbes()
        {
            int stride = (scan.splatCount + SampleBudget - 1) / SampleBudget;
            int count = (scan.splatCount + stride - 1) / stride;
            int groups = Mathf.Min(MaxGroups, (count + Lanes - 1) / Lanes);
            scan.BindRadiance(sample, gather);
            sample.SetInt("_SampleStride", stride);
            sample.SetInt("_GroupCount", groups);
            sample.SetVectorArray("_ProbeFeet", probeFeet);
            sample.SetVectorArray("_ProbeChest", probeChest);
            sample.SetBuffer(gather, "_Partials", partials);
            sample.Dispatch(gather, groups, 2, 1);
            sample.SetBuffer(fit, "_Partials", partials);
            sample.SetTexture(fit, "_ProbeAtlas", atlas);
            sample.Dispatch(fit, 1, 2, 1);
        }

        void BindSurfaces(Texture probes)
        {
            for (int p = 0; p < surfaces.Length; p++)
            foreach (var material in surfaces[p])
            {
                if (material == null) continue;
                material.SetTexture("_ScanProbeAtlas", probes);
                material.SetFloat("_ScanProbeV", (p + .5f) / surfaces.Length);
                if (probes != null) material.EnableKeyword(ProbeKeyword);
                else material.DisableKeyword(ProbeKeyword);
            }
        }

        void ReleaseProbes()
        {
            if (atlas == null) return;
            if (scan != null) scan.ClearContactShadows();
            if (art != null) art.SetSplatContactShadows(false);
            BindSurfaces(null);
            partials?.Dispose();
            partials = null;
            atlas.Release();
            if (Application.isPlaying) Destroy(atlas);
            else DestroyImmediate(atlas);
            atlas = null;
        }

        void OnDisable() => ReleaseProbes();
    }
}
