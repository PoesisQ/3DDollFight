using System.Reflection;
using NUnit.Framework;
using UnityEngine;

namespace DollFight.Tests
{
    public sealed class DuelHudSidesTests
    {
        [TestCase(4)]
        [TestCase(-4)]
        public void RailsAndPlayerWindowsStayWithTheirPlayerAcrossCameraCuts(float startZ)
        {
            var scene = new GameObject("HUD match fixture");
            scene.SetActive(false);
            try
            {
                var game = scene.AddComponent<DollFightDemo>();
                var camera = scene.AddComponent<Camera>();
                var actors = new HumanoidReplay[2];
                for (int i = 0; i < actors.Length; i++)
                {
                    var root = new GameObject("Fighter");
                    root.transform.SetParent(scene.transform);
                    actors[i] = root.AddComponent<HumanoidReplay>();
                    typeof(HumanoidReplay).GetField("bones", BindingFlags.Instance | BindingFlags.NonPublic)
                        .SetValue(actors[i], new[] { root.transform });
                }
                typeof(DollFightDemo).GetProperty("Actors").SetValue(game, actors);
                typeof(DollFightDemo).GetProperty("MainCamera").SetValue(game, camera);
                var hud = new DuelHud();
                var area = new Rect(0, 0, 1440, 810);
                foreach (float z in new[] { startZ, -startZ, startZ })
                {
                    camera.transform.position = new Vector3(0, 1.6f, z);
                    camera.transform.LookAt(Vector3.up);
                    foreach (float x in new[] { .8f, 0f, -.8f })
                    {
                        actors[0].Bones[0].position = new Vector3(x, 1, 0);
                        actors[1].Bones[0].position = new Vector3(-x, 1, 0);
                        Assert.That(hud.DisplaySide(game, 0), Is.EqualTo(0));
                        Assert.That(hud.DisplaySide(game, 1), Is.EqualTo(1));
                        var p1 = DuelPresentationLayout.PlayerView(area, hud.DisplaySide(game, 0));
                        var p2 = DuelPresentationLayout.PlayerView(area, hud.DisplaySide(game, 1));
                        Assert.That(p1.xMax, Is.LessThan(p2.xMin));
                    }
                }
            }
            finally { Object.DestroyImmediate(scene); }
        }
    }
}
