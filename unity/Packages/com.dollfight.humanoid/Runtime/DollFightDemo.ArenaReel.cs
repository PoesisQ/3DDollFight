using System.Collections;
using System.IO;
using UnityEngine;
using UnityEngine.Rendering;

namespace DollFight
{
    public sealed partial class DollFightDemo
    {
        // An explicit native review command, also used for the three selection-card photographs.
        IEnumerator CaptureArenaReel(string folder)
        {
            while(!EnvironmentReady && !LoadFailed) yield return null;
            if(LoadFailed){Application.Quit(1);yield break;}
            Directory.CreateDirectory(folder);
            capturingStagePreview=true;showPlayerViews=false;playing=false;
            cameraDirector?.RestoreBaseline();
            var camera=MainCamera; camera.enabled=false;
            foreach(var other in Camera.allCameras)other.enabled=false;
            var target=new RenderTexture(1440,810,24,RenderTextureFormat.ARGB32,RenderTextureReadWrite.sRGB){antiAliasing=2};
            target.Create();
            var pixels=new Texture2D(target.width,target.height,TextureFormat.RGB24,false,false);
            Quaternion stage=SelectedStageId=="underground"?Quaternion.Euler(0,180,0):Quaternion.identity;
            if(StageModelStudy.Requested)
                StageModelStudy.Record(camera,artDirection.GetComponentInChildren<DuelArenaScenery>().transform,
                    SelectedStageId,stage,Path.Combine(folder,"study"));
            var shadows=new System.Collections.Generic.List<Renderer>();
            foreach(var rend in artDirection.GetComponentsInChildren<Renderer>(true))
                if(rend.enabled && (rend.name=="Primary weight ground contact" || rend.name=="Soft sole ground contact"))shadows.Add(rend);
            for(int f=-1;f<120;f++)
            {
                bool postcard=f<0;
                if(f<=0)
                {
                    foreach(var actor in Actors)actor.gameObject.SetActive(!postcard);
                    foreach(var shadow in shadows)shadow.enabled=!postcard;
                }
                float u=Mathf.Clamp01(f/119f);
                Seek((SelectedStageId=="cloud"?10.40f:SelectedStageId=="saint-maurice"?3.08f:0)+Mathf.Max(0,f)/30f);
                yield return null;
                float push=Mathf.SmoothStep(0,1,u);
                Vector3 eye=postcard?new Vector3(-.23f,1.65f,-5.05f):
                    new Vector3(Mathf.Lerp(-1.26f,.54f,push),Mathf.Lerp(1.80f,1.38f,push),Mathf.Lerp(-5.32f,-3.84f,push));
                Vector3 at=new Vector3(postcard?0:Mathf.Lerp(-.12f,.09f,push),postcard?1.39f:1.14f,.20f);
                camera.transform.SetPositionAndRotation(stage*eye,stage*Quaternion.LookRotation(at-eye));
                camera.rect=new Rect(0,0,1,1);camera.aspect=16f/9;camera.fieldOfView=postcard?50:46;
                camera.targetTexture=target; camera.Render();
                var previous=RenderTexture.active;RenderTexture.active=target;
                pixels.ReadPixels(new Rect(0,0,target.width,target.height),0,0,false);RenderTexture.active=previous;
                File.WriteAllBytes(Path.Combine(folder,postcard?"preview.jpg":f.ToString("D4")+".jpg"),pixels.EncodeToJPG(93));
            }
            camera.targetTexture=null;
            if(SystemInfo.supportsGraphicsFence)
            {
                var fence=Graphics.CreateGraphicsFence(GraphicsFenceType.CPUSynchronisation,SynchronisationStageFlags.AllGPUOperations);
                while(!fence.passed)yield return null;
            }
            target.Release();Destroy(target);Destroy(pixels);yield return null;yield return null;
            Debug.Log("ARENA_REEL_COMPLETE "+SelectedStageId+" frames=120");
            Application.Quit();
        }
    }
}
