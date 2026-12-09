using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace DollFight
{
    // The shipped water uses two baked views of its own set. Runtime work is a single opaque surface pass.
    sealed class HarbourWater : MonoBehaviour
    {
        const string Assets = "DollFight/StageCraft/Water/";
        static readonly int Clock = Shader.PropertyToID("_Clock");
        static readonly Vector3[] Face = {Vector3.right,Vector3.left,Vector3.up,Vector3.down,Vector3.forward,Vector3.back};
        static readonly string[] Suffix = {"px","nx","py","ny","pz","nz"};
        Vector3 a,b;
        Material surface;
        string location;

        internal Material Initialize(bool day)
        {
            location=day?"dohyo":"quay";
            a=day?new Vector3(5.95f,-.92f,6.0f):new Vector3(-2.75f,-.61f,5.35f);
            b=day?new Vector3(-6.55f,-.92f,-6.35f):new Vector3(2.75f,-.61f,5.35f);
            surface=new Material(Resources.Load<Shader>("DollFight/Shaders/HarbourWater")){name=location+" water"};
            surface.SetVector("_ProbeA",a);surface.SetVector("_ProbeB",b);
            surface.SetFloat("_Day",day?1:0);
            surface.SetTexture("_Slope",Resources.Load<Texture2D>(Assets+"wind-slope"));
            surface.SetTexture("_Shore",Resources.Load<Texture2D>(Assets+"shore-"+location));
            var first=Resources.Load<Texture2D>(Assets+location+"-a");
            var second=Resources.Load<Texture2D>(Assets+location+"-b");
            if(first!=null && second!=null)
            {
                surface.SetTexture("_NearReflection",first);surface.SetTexture("_FarReflection",second);
                surface.SetFloat("_Baked",1);
            }
            return surface;
        }
        internal void SetTime(float seconds) => surface.SetFloat(Clock,seconds);

        // Used only by the explicit offline study entry point. All six faces use the same stage-local axes as the shader.
        internal void Bake(Camera source,int mask,string folder)
        {
            Directory.CreateDirectory(folder);
            var suppressed=new List<Renderer>();
            foreach(var renderer in GetComponentsInChildren<MeshRenderer>())
                if(renderer.enabled && Array.IndexOf(renderer.sharedMaterials,surface)>=0){renderer.enabled=false;suppressed.Add(renderer);}
            var go=new GameObject("Water reflection bake");
            var probe=go.AddComponent<Camera>();
            probe.enabled=false;probe.CopyFrom(source);probe.enabled=false;
            probe.nearClipPlane=.04f;probe.farClipPlane=110;probe.cullingMask=mask;
            probe.fieldOfView=90;probe.aspect=1;probe.rect=new Rect(0,0,1,1);probe.useOcclusionCulling=false;
            var target=new RenderTexture(512,512,24,RenderTextureFormat.ARGB32,RenderTextureReadWrite.sRGB){antiAliasing=1};
            var pixels=new Texture2D(512,512,TextureFormat.RGB24,false,false);
            var previous=RenderTexture.active;
            try
            {
                target.Create();probe.targetTexture=target;
                for(int index=0;index<2;index++)
                {
                    var p=transform.TransformPoint(index==0?a:b);
                    string prefix=location+(index==0?"-a-":"-b-");
                    for(int i=0;i<Face.Length;i++)
                    {
                        Vector3 up=i==2?Vector3.back:i==3?Vector3.forward:Vector3.up;
                        go.transform.SetPositionAndRotation(p,transform.rotation*Quaternion.LookRotation(Face[i],up));
                        probe.Render();RenderTexture.active=target;
                        pixels.ReadPixels(new Rect(0,0,512,512),0,0,false);
                        File.WriteAllBytes(Path.Combine(folder,prefix+Suffix[i]+".png"),pixels.EncodeToPNG());
                    }
                }
            }
            finally
            {
                foreach(var r in suppressed)r.enabled=true;
                probe.targetTexture=null;RenderTexture.active=previous;
                target.Release();Destroy(target);Destroy(pixels);Destroy(go);
            }
            Debug.Log("STAGE_WATER_PROBES "+location+" faces=12");
        }
    }
}

