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
        public float bloomThreshold = 1.0f, bloomKnee = .5f, bloomIntensity = .7f;
        public float saturation = 1.14f, contrast = 1.07f, vignette = .38f, shoulder = .78f;
        public Color shadowTint = new Color(.94f, .95f, 1.07f);
        public Color highlightTint = new Color(1.05f, 1.0f, .96f);
        public Color vignetteColor = new Color(.045f, .018f, .085f);

        static readonly int ThresholdId = Shader.PropertyToID("_Threshold"), BloomTexId = Shader.PropertyToID("_BloomTex");
        static readonly int BloomIntensityId = Shader.PropertyToID("_BloomIntensity"), SaturationId = Shader.PropertyToID("_Saturation");
        static readonly int ContrastId = Shader.PropertyToID("_Contrast"), VignetteId = Shader.PropertyToID("_Vignette");
        static readonly int FlashId = Shader.PropertyToID("_Flash"), AberrationId = Shader.PropertyToID("_Aberration");
        static readonly int RadialId = Shader.PropertyToID("_Radial"), ShoulderId = Shader.PropertyToID("_Shoulder");
        static readonly int ShadowTintId = Shader.PropertyToID("_ShadowTint"), HighlightTintId = Shader.PropertyToID("_HighlightTint");
        static readonly int VignetteColorId = Shader.PropertyToID("_VignetteColor"), FlashColorId = Shader.PropertyToID("_FlashColor");
        static readonly int ImpactFrameId = Shader.PropertyToID("_ImpactFrame");
        const int MaxLevels = 7;
        readonly RenderTexture[] levels = new RenderTexture[MaxLevels];
        bool packedBloom;
        Material material;
        DuelFeedback feedback;
        int impactFrames;
        float flash, flashRate, aberration, aberrationRate, radial, radialRate;
        Color flashColor = Color.white;

        public bool Supported => material != null;

        public void ApplyStageGrade(string stage)
        {
            // The scanned stages already contain baked light in their colour.
            if (stage == "saint-maurice")
            {
                saturation = 1.05f; contrast = 1.04f; vignette = .28f; bloomIntensity = .42f;
                shadowTint = new Color(.96f, .98f, 1.04f);
                highlightTint = new Color(1.045f, 1.01f, .95f);
                vignetteColor = new Color(.055f, .038f, .032f);
            }
            else if (stage == "cloud")
            {
                saturation = 1.07f; contrast = 1.025f; vignette = .18f; bloomIntensity = .38f;
                shadowTint = new Color(.95f, 1f, 1.055f);
                highlightTint = new Color(1.035f, 1.015f, .98f);
                vignetteColor = new Color(.06f, .09f, .14f);
            }
        }

        void Awake()
        {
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
            if (Enabled && impact.kind == DuelImpactKind.Parry) impactFrames = 2;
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

        public void ClearKicks() { flash = aberration = radial = 0; impactFrames = 0; }

        void Update()
        {
            float dt = Time.unscaledDeltaTime;
            flash = Mathf.Max(0, flash - flashRate * dt);
            aberration = Mathf.Max(0, aberration - aberrationRate * dt);
            radial = Mathf.Max(0, radial - radialRate * dt);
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
            material.SetFloat(ShoulderId, Mathf.Clamp(shoulder, .3f, .98f));
            material.SetFloat(FlashId, flash);
            material.SetFloat(AberrationId, aberration);
            material.SetFloat(RadialId, radial);
            material.SetColor(ShadowTintId, shadowTint);
            material.SetColor(HighlightTintId, highlightTint);
            material.SetColor(VignetteColorId, vignetteColor);
            material.SetColor(FlashColorId, flashColor);
            material.SetFloat(ImpactFrameId, impactFrames > 0 ? 1 : 0);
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
