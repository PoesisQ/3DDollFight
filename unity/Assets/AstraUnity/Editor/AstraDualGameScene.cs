using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace AstraUnity.Editor
{
    /// <summary>
    /// Builds <c>DualCameraGame</c>: the arcade scene plus one Astra object per
    /// fighter, listening on 7001 and 7002.
    ///
    /// Two cameras, two characters, body only. The bridge's dual mode has no
    /// colour stream (--color-port and --dual are mutually exclusive), so the
    /// fingers are not driven on either side yet; the pose, the arms and the
    /// legs are.
    /// </summary>
    public static class AstraDualGameScene
    {
        public const string ScenePath = "Assets/AstraUnity/DualCameraGame.unity";
        const string ArcadeScene = "Assets/Scenes/DollFight.unity";

        [MenuItem("DollFight/Astra/Open Dual Camera Game")]
        public static void Open()
        {
            if (!File.Exists(ScenePath)) Create();
            if (EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) EditorSceneManager.OpenScene(ScenePath);
        }

        [MenuItem("DollFight/Astra/Create Dual Camera Game Scene")]
        public static void Create()
        {
            if (File.Exists(ScenePath))
                throw new System.InvalidOperationException("DualCameraGame already exists; will not overwrite it.");
            if (EditorApplication.isPlayingOrWillChangePlaymode)
                throw new System.InvalidOperationException("Stop Play mode before creating the dual scene.");
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
            Scene scene = EditorSceneManager.OpenScene(ArcadeScene);
            AddPlayer(0, 7001, true);
            AddPlayer(1, 7002, false);
            if (!EditorSceneManager.SaveScene(scene, ScenePath))
                throw new System.InvalidOperationException("Scene save failed");
        }

        static void AddPlayer(int index, int port, bool ownsPipeline)
        {
            var obj = new GameObject("Astra Live P" + (index + 1));
            var receiver = obj.AddComponent<AstraSkeletonReceiver>();
            receiver.port = port;
            var player = obj.AddComponent<AstraLivePlayer>();
            player.playerIndex = index;
            player.dualCamera = true;
            // Only one process may own the cameras: P1 starts the dual bridge,
            // P2 just listens on the second port.
            player.autoStartPipeline = ownsPipeline;
        }
    }
}
