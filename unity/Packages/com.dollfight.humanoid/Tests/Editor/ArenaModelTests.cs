using System.Linq;
using NUnit.Framework;
using UnityEngine;

namespace DollFight.Tests
{
    public sealed class ArenaModelTests
    {
        [TestCase("QuakeDohyo","QuakeDrumEast")]
        [TestCase("StoneOrrery","ClockWheel1")]
        [TestCase("QuayMachinery","CraneTackle")]
        [TestCase("BelfryVault","Structure")]
        [TestCase("SummitSanctum","Structure")]
        public void PlayableAndUltimateSetsShipVolumetricMeshes(string id,string fixture)
        {
            var model=Resources.Load<GameObject>("DollFight/StageCraft/Sets/"+id);
            Assert.That(model,Is.Not.Null,id);
            var renderers=model.GetComponentsInChildren<MeshRenderer>(true);
            var meshes=renderers.Select(r=>r.GetComponent<MeshFilter>().sharedMesh).Distinct().ToArray();
            Assert.That(meshes,Is.Not.Empty);
            long triangles=0;
            var bounds=new Bounds();
            bool first=true;
            foreach(var renderer in renderers)
            {
                if(first){bounds=renderer.bounds;first=false;}else bounds.Encapsulate(renderer.bounds);
                Assert.That(renderer.sharedMaterials,Has.None.Null);
            }
            foreach(var mesh in meshes)
                for(int i=0;i<mesh.subMeshCount;i++)triangles+=mesh.GetIndexCount(i)/3;
            Assert.That(triangles,Is.GreaterThan(15000),id);
            Assert.That(bounds.size.y,Is.GreaterThan(2.5f),id+" height");
            Assert.That(bounds.size.x,Is.GreaterThan(4f),id+" width");
            Assert.That(bounds.size.z,Is.GreaterThan(3f),id+" depth");
            Assert.That(model.GetComponentsInChildren<Transform>(true).Any(t=>t.name==fixture),Is.True,fixture);
        }

        [TestCase("QuakeDohyo","dohyo")]
        [TestCase("QuayMachinery","quay")]
        public void WaterHasItsOwnMeshWavesShoreMaskAndBothReflections(string id,string water)
        {
            const string assets="DollFight/StageCraft/";
            var set=Resources.Load<GameObject>(assets+"Sets/"+id);
            var surface=set.GetComponentsInChildren<MeshFilter>().Single(m=>m.name=="WaterSurface");
            Assert.That(surface.sharedMesh.subMeshCount,Is.EqualTo(1));
            Assert.That(surface.sharedMesh.GetIndexCount(0),Is.GreaterThan(12000u));
            Assert.That(Resources.Load<Shader>("DollFight/Shaders/HarbourWater"),Is.Not.Null);
            foreach(string asset in new[]{"wind-slope","shore-"+water,water+"-a",water+"-b"})
            {
                var texture=Resources.Load<Texture2D>(assets+"Water/"+asset);
                Assert.That(texture,Is.Not.Null,asset);
                Assert.That(texture.mipmapCount,Is.GreaterThan(1),asset);
            }
        }

        [TestCase(true)]
        [TestCase(false)]
        public void BelfryFloorReachesTheRearHorizonWithEitherFloorSource(bool scan)
        {
            var assembly=typeof(DuelArtDirection).Assembly;
            var meshType=assembly.GetType("DollFight.ArenaMesh",true);
            var builder=System.Activator.CreateInstance(meshType,true);
            var build=assembly.GetType("DollFight.DuelArenaScenery",true).GetMethod("Belfry",
                System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic);
            build.Invoke(null,new object[]{builder,scan});
            var mesh=(Mesh)meshType.GetMethod("Bake").Invoke(builder,new object[]{"belfry contact audit"});
            var fixture=new GameObject("Floor audit");
            try
            {
                var floor=fixture.AddComponent<MeshCollider>();floor.sharedMesh=mesh;
                foreach(float x in new[]{-4.6f,-2.05f,0f,2.05f,4.6f})
                    foreach(float z in new[]{5.53f,8.40f,12.06f,18.01f,23.37f,28.1f})
                    {
                        // Start below furniture so the ray can only hit the nave floor.
                        bool hit=floor.Raycast(new Ray(new Vector3(x,.024f,z),Vector3.down),out var point,.075f);
                        Assert.That(hit,Is.True,$"Floor at {x}, {z}");
                        Assert.That(point.point.y,Is.InRange(-.04f,.008f));
                    }
            }
            finally { Object.DestroyImmediate(fixture);Object.DestroyImmediate(mesh); }
        }
    }
}
