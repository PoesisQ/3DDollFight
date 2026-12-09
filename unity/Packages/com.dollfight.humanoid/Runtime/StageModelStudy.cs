using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace DollFight
{
    // Offline inspection of the placed game meshes. Both takes use the same camera transform per frame.
    static class StageModelStudy
    {
        const int StudyLayer = 24, Width = 1280, Height = 720, Frames = 96;
        internal static bool Requested => Array.IndexOf(Environment.GetCommandLineArgs(), "-dollfightModelStudy") >= 0;

        internal static void Record(Camera camera, Transform set, string id, Quaternion orientation, string folder)
        {
            if (!Requested) return;
            if (set == null) throw new InvalidDataException("No active 3D model for " + id);
            var water=set.GetComponentInChildren<HarbourWater>();
            bool performance = id=="quake" || id=="swing" || id=="gale" || id=="frost";
            if(id=="gale") id="underground";
            else if(id=="frost") id="cloud";
            int colorMask = performance ? 1<<set.gameObject.layer : camera.cullingMask & ~((1<<8)|(1<<10)|(1<<12)|(1<<13));
            if(Array.IndexOf(Environment.GetCommandLineArgs(),"-dollfightWaterProbe")>=0 && water!=null)
            {
                water.Bake(camera,colorMask,Path.Combine(folder,"probes"));
                return;
            }
            bool details=Array.IndexOf(Environment.GetCommandLineArgs(),"-dollfightConstructionDetails")>=0;
            int frames=details ? 144 : Frames;
            var arena=set.GetComponent<DuelArenaScenery>();
            var clay = Resources.Load<Shader>("DollFight/Shaders/StageClay");
            if (clay == null || !clay.isSupported) throw new InvalidDataException("Missing clay study shader");
            var members = new List<(GameObject item, int layer)>();
            foreach (var renderer in set.GetComponentsInChildren<MeshRenderer>())
            {
                if (!renderer.enabled || renderer.name.EndsWith(" horizon", StringComparison.Ordinal) || renderer.name=="Stage air") continue;
                members.Add((renderer.gameObject,renderer.gameObject.layer));
            }

            var prior = camera.targetTexture;
            var oldActive = RenderTexture.active;
            Vector3 prev = camera.transform.position;
            Quaternion rot = camera.transform.rotation;
            float fov = camera.fieldOfView, aspect = camera.aspect;
            Rect rect = camera.rect;
            int mask = camera.cullingMask;
            Color background = camera.backgroundColor;
            var clear = camera.clearFlags;
            var target = new RenderTexture(Width,Height,24,RenderTextureFormat.ARGB32,RenderTextureReadWrite.sRGB){antiAliasing=2};
            var pixels = new Texture2D(Width,Height,TextureFormat.RGB24,false,false);
            try
            {
                target.Create();
                camera.targetTexture = target;
                camera.aspect = 16f/9;
                camera.rect = new Rect(0,0,1,1);
                camera.fieldOfView = 44;
                string colorFolder = Path.Combine(folder,"material");
                Directory.CreateDirectory(colorFolder);
                for (int pass=0; pass<2; pass++)
                {
                    bool study = pass==1;
                    if (study)
                    {
                        foreach (var member in members) member.item.layer = StudyLayer;
                        camera.clearFlags = CameraClearFlags.SolidColor;
                        camera.backgroundColor = new Color(.13f,.16f,.19f);
                        camera.cullingMask = 1<<StudyLayer;
                    }
                    else camera.cullingMask=colorMask;
                    for (int frame=0; frame<frames; frame++)
                    {
                        float t = Mathf.SmoothStep(0,1,frame/(frames-1f));
                        Vector3 aim,eye;float cameraSettings=44;
                        if(details) DetailView(id,frame,out aim,out eye,out cameraSettings);
                        else View(id,t,out aim,out eye);
                        camera.fieldOfView=details ? cameraSettings : 44;
                        float age=frame/30f;
                        if(arena!=null)arena.SampleModel(age);
                        else if(water!=null)water.SetTime(age);
                        camera.transform.SetPositionAndRotation(set.position+orientation*eye,orientation*Quaternion.LookRotation(aim-eye));
                        if (study) camera.RenderWithShader(clay,""); else camera.Render();
                        RenderTexture.active = target;
                        pixels.ReadPixels(new Rect(0,0,Width,Height),0,0,false);
                        File.WriteAllBytes(Path.Combine(study ? folder : colorFolder,frame.ToString("D4")+".jpg"),pixels.EncodeToJPG(94));
                    }
                }
                Debug.Log($"STAGE_MODEL_STUDY {id} visibleMeshRenderers={members.Count} frames={frames} passes=2");
            }
            finally
            {
                foreach (var member in members) member.item.layer = member.layer;
                camera.targetTexture = prior; RenderTexture.active = oldActive;
                camera.transform.SetPositionAndRotation(prev,rot); camera.rect=rect; camera.aspect=aspect; camera.fieldOfView=fov;
                camera.clearFlags=clear;camera.cullingMask=mask;camera.backgroundColor=background;
                target.Release();UnityEngine.Object.Destroy(target);UnityEngine.Object.Destroy(pixels);
            }
        }

        // Cross-water closeups, the nave floor and the bridge abutments need lower cameras than the combat view.
        static void DetailView(string id,int frame,out Vector3 aim,out Vector3 eye,out float fov)
        {
            int cut=frame/48;
            float t=Mathf.SmoothStep(0,1,(frame%48)/47f);
            fov=47;
            Vector3 A(float x,float y,float z)=>new Vector3(x,y,z);
            Vector3 from,to;
            if(id=="quake")
            {
                if(cut==0){aim=A(-.4f,.85f,.18f);from=A(-12,4.1f,-10.7f);to=A(-10,3.48f,-11.7f);fov=54;}
                else if(cut==1){aim=A(-3.95f,-.46f,-3.2f);from=A(-6.05f,.19f,-7.05f);to=A(-5.07f,.12f,-7.47f);}
                else{aim=A(1.27f,.18f,11.8f);from=A(6.60f,-.13f,5.91f);to=A(5.96f,-.23f,6.20f);fov=62;}
            }
            else if(id=="underground")
            {
                if(cut==0){aim=A(1.2f,1.00f,5.65f);from=A(-3.2f,3.21f,-4.6f);to=A(-1.35f,2.91f,-4.21f);fov=56;}
                else if(cut==1){aim=A(5.25f,1.27f,5.51f);from=A(1.15f,1.07f,2.47f);to=A(1.73f,1.28f,2.14f);fov=54;}
                else{aim=A(-1.45f,-.10f,7.76f);from=A(1.99f,-.10f,4.41f);to=A(1.21f,-.14f,4.15f);fov=54;}
            }
            else if(id=="saint-maurice")
            {
                if(cut==0){aim=A(-.60f,1.44f,5.95f);from=A(.68f,1.44f,-2.16f);to=A(1.22f,1.33f,-1.34f);fov=57;}
                else if(cut==1){aim=A(-1.49f,1.54f,5.55f);from=A(.93f,1.49f,3.12f);to=A(.65f,1.37f,2.80f);fov=54;}
                else{aim=A(1.15f,1.07f,8.38f);from=A(-.14f,.71f,2.09f);to=A(-.03f,.60f,3.52f);fov=61;}
            }
            else
            {
                if(cut==0){aim=A(-.16f,-.40f,3.21f);from=A(-1.75f,2.82f,-7.68f);to=A(-.49f,2.53f,-7.49f);fov=57;}
                else if(cut==1){aim=A(2.94f,1.13f,4.17f);from=A(.24f,1.32f,1.56f);to=A(1.28f,1.27f,1.09f);fov=54;}
                else{aim=A(-2.91f,-.56f,3.99f);from=A(.85f,.23f,5.71f);to=A(.29f,.14f,5.53f);fov=64;}
            }
            eye=Vector3.Lerp(from,to,t);
        }

        static void View(string id,float t,out Vector3 focus,out Vector3 eye)
        {
            bool quake = id=="quake", stone=id=="swing", dock=id=="underground", church=id=="saint-maurice";
            focus = quake ? new Vector3(0,Mathf.Lerp(2.22f,1.23f,t),0) : stone ? new Vector3(.25f,2.65f,2.33f) :
                dock ? new Vector3(-.12f,1.24f,3.55f) : church ? new Vector3(0,1.94f,4.22f) : new Vector3(-.12f,.62f,1.88f);
            float radius = quake ? Mathf.Lerp(15.2f,7.85f,t) : stone ? 6.5f : dock ? 8.6f : church ? 8.1f : 8.7f;
            float height = quake ? Mathf.Lerp(8.4f,2.04f,t) : stone ? Mathf.Lerp(2.40f,1.74f,t) : dock ? 2.55f : church ? 2.25f : 2.71f;
            float angle = Mathf.Lerp(quake?-40:-31,quake?20:28,t)*Mathf.Deg2Rad;
            eye = new Vector3(focus.x+Mathf.Sin(angle)*radius,height+.20f*Mathf.Sin(Mathf.PI*t),focus.z-Mathf.Cos(angle)*radius);
        }
    }
}
