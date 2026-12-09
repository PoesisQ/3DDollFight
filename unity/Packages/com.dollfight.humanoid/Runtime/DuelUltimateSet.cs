using UnityEngine;

namespace DollFight
{
    sealed partial class DuelUltimateStage
    {
        static void AssignSurface(Material material, string name)
        {
            string path = "DollFight/UltimateMaterials/" + name;
            material.SetTexture("_BaseTex", Resources.Load<Texture2D>(path + "-color"));
            material.SetTexture("_DetailTex", Resources.Load<Texture2D>(path + "-normal"));
            material.SetTexture("_SurfaceTex", Resources.Load<Texture2D>(path + "-surface"));
        }

        void SetOpponentVisible(bool visible)
        {
            int opponent = 1 - attacker;
            int opponentLayers = (1 << (8 + 2 * opponent)) | (1 << (12 + opponent));
            int mask = oldMask | (1 << Layer);
            camera.cullingMask = visible ? mask : mask & ~opponentLayers;
        }
    }
}
