using System.Collections;
using GaussianSplatting.Runtime;
using UnityEngine;
using UnityEngine.Rendering;

namespace DollFight.Environments
{
    /// <summary>The supplied floating rune platform, aligned to the unchanged combat floor.</summary>
    public sealed class CloudEnvironment : MonoBehaviour
    {
        public GaussianSplatRenderer scan;
        public DollFightDemo duel;
        public Vector3 duelCameraPosition = new(0, 2.5f, -5.1f);
        public Vector3 duelCameraTarget = new(0, 0.95f, 0);
        public float duelCameraFieldOfView = 46;
        string status = "Loading cloud platform...";
        GUIStyle statusStyle;
        bool fallback;

        void Awake()
        {
            QualitySettings.antiAliasing = 0;
            Application.runInBackground = true;
            if (duel != null) duel.playing = false;
        }

        IEnumerator Start()
        {
            yield return DuelScanStage.WaitForScene(scan, duel);
            if (duel != null && duel.LoadFailed) yield break;
            if (scan == null || !scan.HasValidRenderSetup)
            {
                status = scan == null ? "Cloud scan renderer is missing" : scan.loadError ?? "Cloud scan is unavailable";
                if (duel == null || (!duel.LiveMode && gameObject.scene.name != StageCatalog.Get("cloud").sceneName))
                {
                    duel?.MarkLoadFailed(status);
                    Debug.LogError("CLOUD_LOAD_FAILED " + status);
                    yield break;
                }
                fallback = true;
                var floor = GetComponentInChildren<BoxCollider>();
                if (floor != null) floor.size = new Vector3(LiveArena.HalfWidth * 2, floor.size.y, floor.size.z);
                Debug.LogWarning("Cloud is using the authored summit observatory. " + status);
            }
            if (duel != null)
            {
                duel.GetComponent<DuelArtDirection>().BuildScenery("cloud", !fallback);
                if (!fallback) ScanCombatEffects.Bind(scan, duel);
                BuildCloudLighting();
                var camera = duel.MainCamera;
                Vector3 eye = fallback ? new Vector3(.13f, 1.66f, -4.71f) : duelCameraPosition;
                camera.transform.SetPositionAndRotation(eye,
                    Quaternion.LookRotation((fallback ? new Vector3(0, 1.12f, 0) : duelCameraTarget) - eye, Vector3.up));
                camera.fieldOfView = duelCameraFieldOfView;
                camera.farClipPlane = 160;
                camera.allowMSAA = false;
                camera.backgroundColor = fallback ? new Color(.51f, .61f, .70f) : new Color(0.35f, 0.31f, 0.36f);
                duel.Seek(0);
                // The demo owns playback, including menu and scene transition state.
                duel.MarkEnvironmentReady();
            }
            if (fallback) yield break;
            status = $"{scan.splatCount:N0} splats / SH{scan.sourceSHDegree}";
            Debug.Log($"CLOUD_READY {status} bounds={scan.localBounds} " +
                $"scanPosition={scan.transform.position} scanRotation={scan.transform.rotation} " +
                $"scanScale={scan.transform.localScale}");
        }

        void BuildCloudLighting()
        {
            // Match the bright warm clouds while keeping the inherited key and cool rim.
            // Run after the demo's shared lighting setup, which otherwise supplies the
            // darker church ambient. Gaussian scan colours are already baked in the PLY.
            RenderSettings.ambientMode = AmbientMode.Trilight;
            RenderSettings.ambientSkyColor = new Color(0.48f, 0.47f, 0.48f);
            RenderSettings.ambientEquatorColor = new Color(0.31f, 0.30f, 0.34f);
            RenderSettings.ambientGroundColor = new Color(0.19f, 0.18f, 0.21f);
            var fill = new GameObject("Cloud warm camera-side character fill").AddComponent<Light>();
            fill.transform.SetParent(transform, false);
            fill.transform.localRotation = Quaternion.Euler(12, 0, 0);
            fill.type = LightType.Directional;
            fill.color = new Color(1, 0.91f, 0.79f);
            fill.intensity = 0.62f;
            fill.shadows = LightShadows.None;
            fill.renderMode = LightRenderMode.ForcePixel;
            fill.cullingMask = (1 << 8) | (1 << 10) | (1 << 12) | (1 << 13);
        }

        void OnGUI()
        {
            if (Event.current != null && Event.current.type != EventType.Repaint) return;
            if (fallback || (duel != null && (duel.SelectionOpen || duel.LoadFailed))) return;
            if (scan != null && scan.HasValidRenderSetup) return;
            Matrix4x4 previousMatrix = GUI.matrix;
            Color previousColor = GUI.color;
            try
            {
                GUI.matrix = Matrix4x4.identity;
                GUI.color = Color.white;
                statusStyle ??= new GUIStyle(GUI.skin.label) { fontSize = 16, wordWrap = true };
                GUI.Label(new Rect(24, 120, Screen.width - 48, 90), "Cloud: " + status, statusStyle);
            }
            finally
            {
                GUI.matrix = previousMatrix;
                GUI.color = previousColor;
            }
        }
    }

    // A valid scan may already have GPU buffers while its camera sidecar is still
    // loading. Let the renderer finish, independently of the fighters' async load.
    internal static class DuelScanStage
    {
        internal static IEnumerator WaitForScene(GaussianSplatRenderer scan, DollFightDemo duel)
        {
            while (scan != null && scan.isActiveAndEnabled && scan.isLoading) yield return null;
            // The ready and fallback paths both use the fighters' cameras and stage materials.
            while (duel != null && !duel.Ready && !duel.LoadFailed) yield return null;
        }
    }
}
