using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace DollFight
{
    // Prefabs are imported native meshes. Each set owns its materials and moving fixtures.
    // Props share their imported mesh and PBR maps across all instances.
    sealed class StageCraftSet : IDisposable
    {
        const string Path = "DollFight/StageCraft/";
        readonly GameObject root;
        readonly Dictionary<string,Material> finishes = new Dictionary<string,Material>();
        readonly List<Fixture> fixtures = new List<Fixture>();
        readonly Dictionary<string,Bounds> propBounds = new Dictionary<string,Bounds>();
        readonly bool quake, stone;
        readonly int layer;
        readonly Shader shader;
        readonly Vector4 key, sky;
        readonly Vector3 lightDirection;
        readonly Dictionary<string,Transform> seats = new Dictionary<string,Transform>();
        HarbourWater water;
        Material floor;
        Vector3 Seat(string name) => root.transform.InverseTransformPoint(seats["Seat_"+name].position);
        Vector3 strike;
        float lastAge = -1, eventAt = -8;
        int strikeIndex;
        public bool HasStructure { get; private set; }
        public Transform ModelRoot => root.transform;
        public bool Visible { set => root.SetActive(value); }
        enum Motion { Drum, Tassel, Pendulum, Wheel, Pinion, Hook, Armillary }
        readonly struct Fixture
        {
            public readonly Transform part;
            public readonly Quaternion bind;
            public readonly Vector3 scale;
            public readonly Motion motion;
            public readonly float phase;
            public Fixture(Transform t, Motion type, int index)
            { part=t;bind=t.localRotation;scale=t.localScale;motion=type;phase=index*.81f; }
        }

        public StageCraftSet(Transform parent,string id,int renderLayer)
        {
            layer=renderLayer;quake=id=="QuakeDohyo";stone=id=="StoneOrrery";
            root=new GameObject(id+" | modelled set"){layer=layer};
            root.transform.SetParent(parent,false);
            shader=Resources.Load<Shader>("DollFight/Shaders/StageCraft");
            bool dock=id=="QuayMachinery", church=id=="BelfryVault";
            key=quake?new Vector4(1.24f,.90f,.69f,1):stone?new Vector4(.90f,.86f,.86f,1):
                dock?new Vector4(.93f,.80f,.64f,1):church?new Vector4(1.18f,.81f,.5f,1):new Vector4(1.13f,1.0f,.83f,1);
            sky=quake?new Vector4(.64f,.72f,.85f,1):stone?new Vector4(.33f,.40f,.53f,1):
                dock?new Vector4(.39f,.53f,.63f,1):church?new Vector4(.43f,.41f,.47f,1):new Vector4(.58f,.68f,.76f,1);
            lightDirection=parent.TransformDirection(new Vector3(-.53f,.79f,-.32f).normalized);
            var structure=Resources.Load<GameObject>(Path+"Sets/"+id);
            if(structure==null || shader==null) { Debug.LogError("Missing authored stage "+id); return; }
            var model=Object.Instantiate(structure,root.transform,false);
            long triangles=Prepare(model,true);
            HasStructure=triangles>0;
            if(quake)
            {
                triangles+=Prop("dutch_ship_medium",new Vector3(1.1f,-1.65f,12.1f),14.6f,-15,true);
                triangles+=Prop("wooden_crate_01",new Vector3(-4.83f,-.581f,3.57f),.61f,19);
                triangles+=Prop("wooden_crate_01",new Vector3(-4.32f,-.581f,4.11f),.45f,-11);
                triangles+=Prop("barrel_03",new Vector3(4.21f,-.581f,3.88f),.79f,19);
                triangles+=Prop("wooden_crate_01",new Vector3(4.78f,-.581f,-3.52f),.56f,46);
                floor=Finish("earth");
            }
            else if(stone)
            {
                foreach(int sign in new[]{-1,1})
                {
                    triangles+=Prop("gothic_statue",new Vector3(sign*4.39f,.448f,3.75f),2.22f,sign*-38+168);
                    triangles+=Prop("gothic_statue",new Vector3(sign*4.40f,.448f,-3.88f),1.95f,sign*39);
                    triangles+=Prop("brass_diya_lantern",new Vector3(sign*3.21f,3.99f,-3.96f),.96f,sign*16,false,true);
                    triangles+=Prop("lantern_chandelier_01",new Vector3(sign*2.18f,4.45f,5.2f),1.29f,sign*22,false,true);
                }
                floor=Finish("basalt");
            }
            else if(dock)
            {
                triangles+=Prop("industrial_storage_cart",new Vector3(-2.83f,.017f,2.17f),1.13f,-24);
                triangles+=Prop("wooden_crate_01",new Vector3(-3.93f,.006f,1.78f),.53f,7);
                triangles+=Prop("wooden_crate_01",new Vector3(3.91f,.01f,2.32f),.63f,-19);
                triangles+=Prop("barrel_03",new Vector3(2.74f,.004f,2.71f),.77f,32);
                triangles+=Prop("barrel_03",new Vector3(4.35f,.006f,2.03f),.88f,-9);
                foreach(float x in new[]{-3.68f,-1.99f,1.08f,2.64f}) triangles+=Prop("old_tyre",new Vector3(x,-.24f,3.21f),.53f,4);
            }
            else if(church)
            {
                foreach(int sign in new[]{-1,1})
                {
                    triangles+=Prop("gothic_statue",Seat(sign<0?"WestFront":"EastFront")-Vector3.up*.021f,1.74f,180-sign*24);
                    triangles+=Prop("gothic_statue",Seat(sign<0?"WestRear":"EastRear")-Vector3.up*.023f,1.90f,180-sign*31);
                }
                triangles+=Prop("lantern_chandelier_01",Seat("LampFront"),1.25f,21,false,true);
                triangles+=Prop("lantern_chandelier_01",Seat("LampRear"),.97f,-24,false,true);
            }
            else
            {
                triangles+=Prop("brass_diya_lantern",Seat("SummitLamp"),.56f,6,false,true);
            }
            Debug.Log($"STAGE_CRAFT {id} triangles={triangles} articulated={fixtures.Count} model={HasStructure}");
        }

        long Prepare(GameObject group,bool authored)
        {
            long n=0;
            foreach(var t in group.GetComponentsInChildren<Transform>(true))
            {
                t.gameObject.layer=layer;
                if(!authored)continue;
                if(t.name.StartsWith("Seat_",StringComparison.Ordinal))seats.Add(t.name,t);
                Motion? motion=t.name.StartsWith("QuakeDrum")?Motion.Drum:t.name.StartsWith("QuakePendant")?Motion.Tassel:
                    t.name.StartsWith("StonePendulum")?Motion.Pendulum:t.name.StartsWith("ClockWheel")?Motion.Wheel:
                    t.name.StartsWith("ClockPinion")?Motion.Pinion:t.name=="CraneTackle"?Motion.Hook:t.name=="ArmillaryRotor"?Motion.Armillary:null;
                if(motion.HasValue)fixtures.Add(new Fixture(t,motion.Value,fixtures.Count));
            }
            foreach(var r in group.GetComponentsInChildren<MeshRenderer>(true))
            {
                var mesh=r.GetComponent<MeshFilter>()?.sharedMesh;
                if(mesh==null)continue;
                for(int i=0;i<mesh.subMeshCount;i++) n+=mesh.GetIndexCount(i)/3;
                r.shadowCastingMode=ShadowCastingMode.On;r.receiveShadows=true;
                if(!authored)continue;
                var m=r.sharedMaterials;
                for(int i=0;i<m.Length;i++) if(m[i]!=null)m[i]=Finish(m[i].name);
                r.sharedMaterials=m;
                if(r.name=="WaterSurface"){r.shadowCastingMode=ShadowCastingMode.Off;r.receiveShadows=false;}
            }
            return n;
        }

        Material Finish(string name)
        {
            if(finishes.TryGetValue(name,out var material))return material;
            if(name=="water")
            {
                water=root.AddComponent<HarbourWater>();
                material=water.Initialize(quake);
                finishes.Add(name,material);
                return material;
            }
            if(name=="bedrock")
            {
                const string stone="DollFight/UltimateMaterials/crag-";
                material=new Material(Resources.Load<Shader>("DollFight/Shaders/SummitBedrock")){name="Summit weathered granite"};
                material.SetTexture("_Rock",Resources.Load<Texture2D>(stone+"color"));
                material.SetTexture("_Normal",Resources.Load<Texture2D>(stone+"normal"));
                material.SetVector("_KeyDir",lightDirection);
                finishes.Add(name,material);
                return material;
            }
            string tex=name;
            float scale=.82f,relief=.57f,rough=.73f,metal=0,glow=0;
            switch(name)
            {
                case "earth": scale=1.02f;relief=.68f;break;
                case "wood": scale=.94f;break;
                case "basalt": scale=.84f;relief=.59f;rough=.53f;break;
                case "iron": scale=.68f;rough=.62f;metal=.27f;break;
                case "weave": scale=2.1f;relief=.32f;break;
                case "hide": scale=1.7f;relief=.36f;break;
                case "brass": tex="iron";scale=1.32f;relief=.22f;rough=.33f;metal=.67f;break;
                case "glass": tex="basalt";scale=.53f;relief=.09f;rough=.22f;metal=.34f;glow=.13f;break;
                case "lamp": tex="weave";relief=.02f;glow=1.1f;break;
                case "masonry": scale=.65f;break;
            }
            string path=Path+"Surfaces/"+tex+"-";
            material=new Material(shader){name=name+" workshop finish",enableInstancing=true};
            var albedo=Resources.Load<Texture2D>(path+"color");
            if(albedo==null)Debug.LogWarning("Unknown stage finish "+name);
            material.SetTexture("_MainTex",albedo);
            material.SetTexture("_Relief",Resources.Load<Texture2D>(path+"normal"));
            material.SetTexture("_Packed",Resources.Load<Texture2D>(path+"orm"));
            material.SetVector("_Finish",new Vector4(relief,rough,metal,glow));
            material.SetFloat("_Tile",scale);material.SetVector("_KeyDir",lightDirection);
            material.SetVector("_KeyTint",key);material.SetVector("_SkyTint",sky);
            material.SetFloat("_Room",stone?1:0);
            material.SetFloat("_Floor",quake && name=="earth" || stone && name=="basalt"?1:0);
            finishes.Add(name,material);return material;
        }

        (GameObject item, Bounds bounds, long triangles) Model(string name)
        {
            var source=Resources.Load<GameObject>(Path+"Props/"+name);
            if(source==null)throw new InvalidOperationException("Missing stage model "+name);
            var item=Object.Instantiate(source,root.transform,false);
            if(!propBounds.TryGetValue(name,out var bounds))
            {
                bool first=true;Matrix4x4 local=item.transform.worldToLocalMatrix;
                foreach(var mesh in item.GetComponentsInChildren<MeshFilter>(true))
                {
                    if(mesh.sharedMesh==null)continue;
                    var b=mesh.sharedMesh.bounds;var m=local*mesh.transform.localToWorldMatrix;
                    for(int i=0;i<8;i++)
                    {
                        var p=m.MultiplyPoint3x4(b.center+Vector3.Scale(b.extents,new Vector3((i&1)==0?-1:1,(i&2)==0?-1:1,(i&4)==0?-1:1)));
                        if(first){bounds=new Bounds(p,Vector3.zero);first=false;}else bounds.Encapsulate(p);
                    }
                }
                propBounds.Add(name,bounds);
            }
            return (item,bounds,Prepare(item,false));
        }
        static void Place(Transform t,Bounds b,Vector3 p,Vector3 scale,float yaw,bool top)
        {
            var rotation=Quaternion.Euler(0,yaw,0);
            Vector3 anchor=b.center;anchor.y=top?b.max.y:b.min.y;
            t.localScale=scale;t.localRotation=rotation;t.localPosition=p-rotation*Vector3.Scale(anchor,scale);
        }
        long Prop(string name,Vector3 p,float size,float yaw,bool longest=false,bool top=false)
        {
            var (item,b,count)=Model(name);Vector3 v=b.size;
            float extent=longest?Mathf.Max(v.x,v.y,v.z):v.y;
            Place(item.transform,b,p,Vector3.one*(size/Mathf.Max(.001f,extent)),yaw,top);return count;
        }
        public void ResetCues()
        {
            lastAge=-1;eventAt=-8;strikeIndex=0;
            if(stone)foreach(var finish in finishes.Values)finish.SetVector("_SetOrigin",root.transform.position);
            foreach(var f in fixtures){f.part.localRotation=f.bind;f.part.localScale=f.scale;}
        }
        public void Performance(float age,Transform[] fighter,Transform[] rival,Vector4 feetA,Vector4 feetB,Vector4 weights,Vector3 origin)
        {
            water?.SetTime(age);
            if(floor==null)return;
            if(age<lastAge)ResetCues();
            lastAge=age;
            float early=quake?DuelSkillAnimation.HeelPlant:DuelSkillAnimation.SwingSlam;
            float late=quake?DuelSkillAnimation.QuakeImpact:DuelSkillAnimation.SwingImpact;
            int cue=age>=late?2:age>=early?1:0;
            if(cue>strikeIndex)
            {
                eventAt=cue==2?late:early;
                strike=cue==2?rival[0].position:quake?fighter[17].position:rival[4].position;strikeIndex=cue;
            }
            float elapsed=age-eventAt;
            floor.SetFloat("_GroundY",origin.y);
            floor.SetVector("_Strike",new Vector4(strike.x,origin.y,strike.z,elapsed));
            var offset=new Vector4(origin.x,origin.z,origin.x,origin.z);
            floor.SetVector("_ContactA",feetA+offset);floor.SetVector("_ContactB",feetB+offset);
            floor.SetVector("_ContactWeights",weights);
            float ring=Mathf.Exp(-elapsed*2.6f)*Mathf.Sin(elapsed*18f);
            float pendulum=Mathf.Exp(-elapsed*1.13f)*Mathf.Sin(elapsed*5.3f);
            float turn=Mathf.SmoothStep(0,1,Mathf.InverseLerp(4.64f,7.32f,age));
            foreach(var f in fixtures)
            {
                switch(f.motion)
                {
                    case Motion.Drum: f.part.localScale=f.scale*(1+.036f*ring);break;
                    case Motion.Tassel: f.part.localRotation=f.bind*Quaternion.Euler(2*Mathf.Sin(age*1.7f+f.phase)+10*pendulum,0,3.0f*Mathf.Sin(age+f.phase));break;
                    case Motion.Pendulum: f.part.localRotation=f.bind*Quaternion.Euler(2*Mathf.Sin(age+f.phase),0,13*pendulum+1.8f*Mathf.Sin(.85f*age+f.phase));break;
                    case Motion.Wheel: f.part.localRotation=f.bind*Quaternion.AngleAxis(age*3.3f+turn*92,Vector3.forward);break;
                    case Motion.Pinion: f.part.localRotation=f.bind*Quaternion.AngleAxis(-age*6.6f-turn*184,Vector3.forward);break;
                }
            }
        }
        public void Ambient(float age)
        {
            water?.SetTime(age);
            foreach(var f in fixtures)
                if(f.motion==Motion.Armillary) f.part.localRotation=f.bind*Quaternion.AngleAxis(age*5.5f,Vector3.right);
                else if(f.motion==Motion.Hook) f.part.localRotation=f.bind*Quaternion.Euler(.94f*Mathf.Sin(age*.64f),0,1.7f*Mathf.Sin(age*.83f));
        }
        public void Dispose()
        {
            Object.Destroy(root);
            foreach(var mat in finishes.Values)Object.Destroy(mat);
            finishes.Clear();
        }
    }
}

