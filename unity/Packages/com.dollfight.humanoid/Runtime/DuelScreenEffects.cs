using UnityEngine;
using UnityEngine.Experimental.Rendering;

namespace DollFight
{
    /// <summary>
    /// Built-in pipeline image effect for the arena camera only. Player-view insets
    /// stay unprocessed and cheap. Toggling <see cref="Enabled"/> reverts to the raw
    /// camera image without rebuilding anything.
    /// </summary>
    [RequireComponent(typeof(Camera))]
    public sealed class DuelScreenEffects : MonoBehaviour
    {
        /// <summary>Session-wide switch shared by the HUD settings and every scene reload.</summary>
        public static bool Enabled = true;
        public float bloomThreshold = 1.18f, bloomKnee = .42f, bloomIntensity = .24f;
        public float saturation = 1.14f, contrast = 1.06f, vignette = .15f, ambientOcclusion = .24f;
        public Color shadowTint = new Color(.94f,.97f,1.08f);
        public Color highlightTint = new Color(1.03f,1.01f,.97f);
        public Color vignetteColor = new Color(.05f,.09f,.18f);

        static readonly int ThresholdId = Shader.PropertyToID("_Threshold"), BloomTexId = Shader.PropertyToID("_BloomTex");
        static readonly int BloomIntensityId = Shader.PropertyToID("_BloomIntensity"), SaturationId = Shader.PropertyToID("_Saturation");
        static readonly int ContrastId = Shader.PropertyToID("_Contrast"), VignetteId = Shader.PropertyToID("_Vignette");
        static readonly int FlashId = Shader.PropertyToID("_Flash"), AberrationId = Shader.PropertyToID("_Aberration");
        static readonly int RadialId = Shader.PropertyToID("_Radial"), AmbientOcclusionId = Shader.PropertyToID("_AmbientOcclusion");
        static readonly int ShadowTintId = Shader.PropertyToID("_ShadowTint"), HighlightTintId = Shader.PropertyToID("_HighlightTint");
        static readonly int VignetteColorId = Shader.PropertyToID("_VignetteColor"), FlashColorId = Shader.PropertyToID("_FlashColor");
        static readonly int ImpactFrameId = Shader.PropertyToID("_ImpactFrame"), ShockwaveId = Shader.PropertyToID("_Shockwave");
        const int MaxLevels = 7;
        DollFightDemo scene;
        Camera arenaCamera;
        Color impactTint = DuelUiArt.P2Cyan;
        internal void BindScene(DollFightDemo owner) => scene=owner;
        readonly RenderTexture[] levels = new RenderTexture[MaxLevels];
        bool packedBloom;
        Material material;
        DuelFeedback feedback;
        int impactFrames, impactLength;
        float flash, flashRate, aberration, aberrationRate, radial, radialRate;
        Vector2 impactUv = new Vector2(.5f, .5f);
        float shockAge = -1, shockDuration = .26f, shockStrength;
        Color flashColor = Color.white;

        public bool Supported => material != null;

        public void ApplyStageGrade(string stage)
        {
            switch (stage)
            {
                case "saint-maurice":
                    bloomIntensity = .22f; saturation = 1.12f; contrast = 1.06f; vignette = .15f;
                    shadowTint = new Color(.97f, .94f, 1.06f); highlightTint = new Color(1.04f, 1.00f, .94f);
                    vignetteColor = new Color(.08f, .06f, .14f); break;
                case "cloud":
                    bloomIntensity = .20f; saturation = 1.13f; contrast = 1.05f; vignette = .11f;
                    shadowTint = new Color(.92f, .99f, 1.10f); highlightTint = new Color(1.03f, 1.01f, .96f);
                    vignetteColor = new Color(.06f, .12f, .22f); break;
                case "dohyo":
                    bloomIntensity = .24f; saturation = 1.14f; contrast = 1.06f; vignette = .15f;
                    shadowTint = new Color(.94f, .93f, 1.09f); highlightTint = new Color(1.05f, .99f, .92f);
                    vignetteColor = new Color(.07f, .07f, .17f); break;
                case "orrery":
                    bloomIntensity = .25f; saturation = 1.13f; contrast = 1.06f; vignette = .18f;
                    shadowTint = new Color(.91f, .95f, 1.11f); highlightTint = new Color(1.04f, 1.01f, .95f);
                    vignetteColor = new Color(.04f, .07f, .15f); break;
                default: // underground
                    bloomIntensity = .24f; saturation = 1.14f; contrast = 1.06f; vignette = .17f;
                    shadowTint = new Color(.90f, .96f, 1.12f); highlightTint = new Color(1.02f, 1.00f, .97f);
                    vignetteColor = new Color(.04f, .08f, .17f); break;
            }
        }

        void Awake()
        {
            arenaCamera=GetComponent<Camera>();
            arenaCamera.depthTextureMode |= DepthTextureMode.Depth;
            var shader = Resources.Load<Shader>("DollFight/Shaders/ScreenEffects");
            if (shader == null || !shader.isSupported) { enabled = false; return; }
            material = new Material(shader) { name = "DollFight screen effects", hideFlags = HideFlags.HideAndDontSave };
            // The pyramid stores positive HDR light. Its upsample pass uses source alpha
            // as a blend factor, but never reads or stores destination alpha.
            packedBloom = SystemInfo.IsFormatSupported(GraphicsFormat.B10G11R11_UFloatPack32,
                GraphicsFormatUsage.Render | GraphicsFormatUsage.Blend | GraphicsFormatUsage.Sample | GraphicsFormatUsage.Linear);
        }

        public void BindFeedback(DuelFeedback events)
        {
            if (feedback != null) { feedback.Impacted -= OnImpact; feedback.Cleared -= OnCleared; }
            feedback = events;
            if (feedback != null) { feedback.Impacted += OnImpact; feedback.Cleared += OnCleared; }
        }

        void OnImpact(DuelImpact impact)
        {
            NotifyWorldImpact(impact.world, 0f);
            if (impact.kind == DuelImpactKind.Parry || impact.kind == DuelImpactKind.Clash ||
                impact.kind == DuelImpactKind.GuardBreak || impact.kind == DuelImpactKind.Hit &&
                (impact.heavy || impact.contact?.critical == true))
            {
                impactTint=DuelUiArt.TeamPrimary(impact.contact?.attacker??0);
                StartImpact(2);
            }
        }

        public void NotifyWorldImpact(Vector3 worldPos, float shockPower)
        {
            if (!Enabled || !enabled || arenaCamera == null) return;
            Vector3 vp = arenaCamera.WorldToViewportPoint(worldPos);
            if (vp.z > 0) impactUv = new Vector2(Mathf.Clamp01(vp.x), Mathf.Clamp01(vp.y));
            if (shockPower > 0 && (feedback == null || feedback.intensity > 0))
            {
                float gain = feedback != null ? Mathf.Clamp(feedback.intensity, 0f, 1.5f) : 1f;
                shockAge = 0f;
                shockDuration = Mathf.Lerp(.22f, .32f, Mathf.Clamp01(shockPower - .5f));
                shockStrength = shockPower * gain;
            }
        }

        internal void StartImpact(int frames)
        {
            if (Enabled && isActiveAndEnabled && (feedback == null || feedback.intensity > 0))
                impactFrames = impactLength = frames;
        }

        void OnCleared() { ClearKicks(); }

        /// <summary>Short presentation kicks. Each value decays to zero over its own duration.</summary>
        public void Kick(float flashAmount, float flashSeconds, float aberrationAmount, float radialAmount, float seconds, Color? color = null)
        {
            if (!Enabled || !enabled) return;
            if (flashAmount > flash) { flash = flashAmount; flashRate = flashAmount / Mathf.Max(.02f, flashSeconds); flashColor = color ?? Color.white; }
            if (aberrationAmount > aberration) { aberration = aberrationAmount; aberrationRate = aberrationAmount / Mathf.Max(.02f, seconds); }
            if (radialAmount > radial) { radial = radialAmount; radialRate = radialAmount / Mathf.Max(.02f, seconds); }
        }

        public void ClearKicks() { flash = aberration = radial = 0; impactFrames = 0; shockAge = -1; shockStrength = 0; }

        void Update()
        {
            float dt = Time.unscaledDeltaTime;
            flash = Mathf.Max(0, flash - flashRate * dt);
            aberration = Mathf.Max(0, aberration - aberrationRate * dt);
            radial = Mathf.Max(0, radial - radialRate * dt);
            if (shockAge >= 0)
            {
                shockAge += dt;
                if (shockAge >= shockDuration) { shockAge = -1; shockStrength = 0; }
            }
        }

        void OnRenderImage(RenderTexture source, RenderTexture destination)
        {
            if (!Enabled || material == null)
            {
                Graphics.Blit(source, destination);
                return;
            }
            int width = Mathf.Max(1, source.width / 2), height = Mathf.Max(1, source.height / 2);
            var format = packedBloom ? RenderTextureFormat.RGB111110Float : source.format;
            if (!packedBloom && format != RenderTextureFormat.ARGBHalf && format != RenderTextureFormat.ARGBFloat)
                format = RenderTextureFormat.DefaultHDR;
            float knee = Mathf.Max(.0001f, bloomThreshold * bloomKnee);
            material.SetVector(ThresholdId, new Vector4(bloomThreshold, knee, 24, 0));
            int count = 0;
            RenderTexture current = levels[0] = RenderTexture.GetTemporary(width, height, 0, format);
            current.filterMode = FilterMode.Bilinear;
            Graphics.Blit(source, current, material, 0);
            count = 1;
            for (; count < MaxLevels; count++)
            {
                width /= 2; height /= 2;
                if (width < 8 || height < 8) break;
                var next = levels[count] = RenderTexture.GetTemporary(width, height, 0, format);
                next.filterMode = FilterMode.Bilinear;
                Graphics.Blit(current, next, material, 1);
                current = next;
            }
            for (int i = count - 2; i >= 0; i--)
            {
                Graphics.Blit(current, levels[i], material, 2);
                current = levels[i];
            }
            material.SetTexture(BloomTexId, current);
            material.SetFloat(BloomIntensityId, bloomIntensity);
            material.SetFloat(SaturationId, saturation);
            material.SetFloat(ContrastId, contrast);
            material.SetFloat(VignetteId, vignette);
            material.SetFloat(AmbientOcclusionId, ambientOcclusion);
            material.SetFloat(FlashId, flash);
            material.SetFloat(AberrationId, aberration);
            material.SetFloat(RadialId, radial);
            material.SetColor(ShadowTintId, shadowTint);
            material.SetColor(HighlightTintId, highlightTint);
            material.SetColor(VignetteColorId, vignetteColor);
            material.SetColor(FlashColorId, flashColor);
            float shockT = shockAge >= 0 && shockDuration > 1e-4f ? Mathf.Clamp01(shockAge / shockDuration) : -1f;
            material.SetVector(ShockwaveId, new Vector4(impactUv.x, impactUv.y, shockT, shockStrength));
            // Eye-space depth keeps the focus attached during dollies and camera cuts.
            float focus=arenaCamera.farClipPlane;
            var actors=scene?.Actors;
            if (actors != null && actors.Length == 2 && actors[0] != null && actors[1] != null &&
                actors[0].isActiveAndEnabled && actors[1].isActiveAndEnabled && actors[0].Ready && actors[1].Ready)
            {
                Vector3 midpoint=(actors[0].Bones[2].position+actors[1].Bones[2].position)*.5f;
                focus=Vector3.Dot(midpoint-arenaCamera.transform.position,arenaCamera.transform.forward);
            }
            material.SetFloat("_FocusDepth",focus);
            material.SetColor("_ImpactTint",impactTint);
            material.SetFloat(ImpactFrameId, impactFrames <= 0 ? 0 : impactLength - impactFrames + 1);
            Graphics.Blit(source, destination, material, 3);
            if (impactFrames > 0) impactFrames--;
            for (int i = 0; i < count; i++) { RenderTexture.ReleaseTemporary(levels[i]); levels[i] = null; }
        }

        void OnDisable()
        {
            ClearKicks();
        }

        void OnDestroy()
        {
            if (feedback != null) { feedback.Impacted -= OnImpact; feedback.Cleared -= OnCleared; }
            if (material != null) Destroy(material);
        }
    }
}
