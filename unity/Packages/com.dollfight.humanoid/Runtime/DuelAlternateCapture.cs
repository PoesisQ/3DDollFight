using System;
using System.Collections;
using System.IO;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

namespace DollFight
{
    // Offline render of the same actors, pose sampler, camera and stage used after a successful live hit.
    // An explicit time per frame makes motion review independent of disk speed or camera availability.
    sealed class DuelAlternateCapture : MonoBehaviour
    {
        IEnumerator frames;
        RenderTexture target;
        Texture2D pixels;
        DuelUltimateStage stage;
        public void Begin(DollFightDemo demo, string output)
        {
            frames=Render(demo,Path.GetFullPath(output));
            StartCoroutine(Run());
        }

        IEnumerator Run()
        {
            while(true)
            {
                bool more;
                try { more=frames.MoveNext(); }
                catch(Exception error) { Debug.LogException(error); Application.Quit(1); yield break; }
                if(!more) break;
                yield return frames.Current;
            }
            Application.Quit(0);
        }

        [Serializable] sealed class CapturedPerformer
        {
            public string id,displayName,asset,modelName;
            public CapturedPerformer(CharacterDefinition selected,HumanoidReplay actor)
            {
                id=selected.id;displayName=selected.displayName;
                if(selected.modelKind=="vrm" && actor.LoadedModelFile!=Path.GetFileName(selected.modelFile))
                    throw new InvalidDataException("Performance avatar does not match selected VRM: "+id);
                asset=actor.LoadedModelFile ?? selected.resourcePath;
                modelName=actor.Instance?.Vrm?.Meta?.Name ?? actor.ModelRoot.name;
            }
        }

        [Serializable] sealed class CapturedCast
        {
            public CapturedPerformer attacker,defender;
        }

        IEnumerator Render(DollFightDemo demo,string output)
        {
            bool proof=Array.IndexOf(Environment.GetCommandLineArgs(),"-dollfightProof")>=0;
            bool audit = Array.IndexOf(Environment.GetCommandLineArgs(), "-dollfightAuditMotion") >= 0;
            bool firstOnly=Array.IndexOf(Environment.GetCommandLineArgs(),"-dollfightQuakeOnly")>=0 ||
                Array.IndexOf(Environment.GetCommandLineArgs(),"-dollfightFirstOnly")>=0;
            bool reverse=Array.IndexOf(Environment.GetCommandLineArgs(),"-dollfightMirrorCapture")>=0;
            bool pinProfile=Array.IndexOf(Environment.GetCommandLineArgs(),"-dollfightPinProfile")>=0;
            int w=proof?960:1920,h=proof?540:1080, fps=proof?6:60;
            while (!demo.EnvironmentReady && !demo.LoadFailed) yield return null;
            if (demo.LoadFailed) throw new InvalidOperationException("The selected arena could not be loaded.");
            var scenery = demo.GetComponentInChildren<DuelArenaScenery>();
            var camera=demo.MainCamera;
            Vector3 screenRight = Vector3.Dot(camera.transform.right, Vector3.right) >= 0 ? Vector3.right : Vector3.left;
            demo.showPlayerViews=false;
            demo.Soundscape.enabled=false;
            foreach(var actor in demo.Actors)
                foreach(var skin in actor.GetComponentsInChildren<SkinnedMeshRenderer>(true)) skin.updateWhenOffscreen=true;
            foreach(var c in Camera.allCameras) c.enabled=false;
            target=new RenderTexture(w,h,24,RenderTextureFormat.ARGB32,RenderTextureReadWrite.sRGB) {antiAliasing=proof?1:2};
            target.Create();
            camera.rect=new Rect(0,0,1,1);
            camera.nearClipPlane=.035f;
            camera.farClipPlane=95;
            camera.targetTexture=target;
            camera.aspect=w/(float)h;
            pixels=new Texture2D(w,h,TextureFormat.RGB24,false,false);
            stage=new DuelUltimateStage(demo.transform);
            int previousCaptureRate=Time.captureFramerate;
            Time.captureFramerate=fps;
            for(int player=0;player<(firstOnly?1:2);player++)
            {
                var art=demo.SelectedCharacter(player).ultimate;
                string name=art.PerformanceId ?? throw new InvalidOperationException("No recorded performance for "+art.displayName);
                string take = player==1 && demo.SelectedCharacter(0).ultimate.PerformanceId==name ? name+"-p2" : name;
                string folder=Path.Combine(output,take);Directory.CreateDirectory(folder);
                var cast=new CapturedCast {
                    attacker=new CapturedPerformer(demo.SelectedCharacter(player),demo.Actors[player]),
                    defender=new CapturedPerformer(demo.SelectedCharacter(1-player),demo.Actors[1-player])
                };
                File.WriteAllText(Path.Combine(folder,"cast.json"),JsonUtility.ToJson(cast,true));
                Debug.Log($"PERFORMANCE_CAST {name} attacker={cast.attacker.asset} defender={cast.defender.asset}");
                for(int slot=0;slot<2;slot++)
                {
                    var actor=demo.Actors[slot]; actor.RestoreBindPose();
                    var b=actor.Bones;
                    bool source=slot==player;
                    Vector3 forward=source!=reverse?screenRight:-screenRight;
                    Vector3 heading=Vector3.Cross(b[8].position-b[5].position,Vector3.up).normalized;
                    b[0].rotation=Quaternion.FromToRotation(heading,forward)*b[0].rotation;
                    float sole=actor.SoleContact?.LowestSole() ?? Mathf.Min(b[13].position.y,b[17].position.y)-.07f;
                    b[0].position=-forward*.53f+Vector3.up*(b[0].position.y-sole);
                }
                var anim=new DuelSkillAnimation();
                anim.BeginLunge(demo.Actors,player,DuelSkill.Super,art,0);
                anim.BeginCinematic(demo.Actors,0,camera);
                if(!anim.AlternateCut) throw new InvalidOperationException("The selected ultimate has no paired performance.");
                stage.Begin(camera,demo.Actors,art,player,anim.Center,anim.Direction,anim.ImpactAt,demo.Feedback,true);
                if(!stage.Active) throw new InvalidOperationException("The cinematic shaders did not load.");
                if(StageModelStudy.Requested)
                    StageModelStudy.Record(camera,scenery.transform,demo.SelectedStageId,scenery.transform.rotation,Path.Combine(output,"study-"+take));
                if(!audit && Array.IndexOf(Environment.GetCommandLineArgs(),"-dollfightPerformanceIntro")>=0)
                {
                    var entry=RecordEstablishing(camera,scenery.transform,demo.SelectedStageId,Path.Combine(output,"entrances",take),fps,proof);
                    while(entry.MoveNext()) yield return entry.Current;
                }
                string profile=pinProfile && name=="frost" && !audit ? Path.Combine(output,"profile-"+take) : null;
                if(profile!=null)Directory.CreateDirectory(profile);
                using var marks=profile==null?null:new StreamWriter(Path.Combine(profile,"ankles.csv"));
                marks?.WriteLine("frame,riderX,riderY,rivalX,rivalY,rider2X,rider2Y,rival2X,rival2Y");
                bool hit=false; int count=Mathf.RoundToInt(anim.Duration*fps);
                float worstGrip=0,slamGrip=0,slamFloorGap=0,maxLimbStep=0,stepAt=0;
                int stepBone=0,stepRole=0;
                int[] ends={5,6,7,8,9,10,11,12,13,15,16,17};
                var prior=new Quaternion[2,ends.Length];
                var quakeAudit = name=="quake" && fps==60 ? new QuakeAudit() : null;
                var pairAudit = (name=="gale" || name=="frost") && fps==60 ? new PairAudit() : null;
                for(int i=0;i<count;i++)
                {
                    float t=i/(float)fps;
                    anim.PoseCinematic(t);
                    if(name=="gale" || name=="frost")
                    {
                        foreach(var actor in demo.Actors)actor.ProcessSecondary();
                    }
                    if(!hit && t>=anim.ImpactAt) { stage.RecordImpact(anim.UltimateContactPoint);hit=true; }
                    anim.PositionCamera(camera,t);
                    stage.Draw(t,demo.Actors,anim);
                    for(int role=0;role<2;role++) for(int j=0;j<ends.Length;j++)
                    {
                        Quaternion q=demo.Actors[role].Bones[ends[j]].localRotation;
                        float step=i==0?0:Quaternion.Angle(prior[role,j],q);
                        if(!float.IsFinite(step)) throw new InvalidDataException("Non-finite joint in "+name);
                        if(audit && step>45f) Debug.Log("PERFORMANCE_JOINT_STEP "+name+" t="+t+" bone="+ends[j]+" role="+role+" degrees="+step);
                        if(step>maxLimbStep){maxLimbStep=step;stepAt=t;stepBone=ends[j];stepRole=role;}
                        prior[role,j]=q;
                    }
                    if(name=="quake" && t>=7.48f && t<=8.36f)
                    {
                        var a=demo.Actors[player].Bones;var b=demo.Actors[1-player].Bones;
                        float left=Vector3.Distance(a[7].position,Vector3.Lerp(b[0].position,b[15].position,.50f));
                        float right=Vector3.Distance(a[10].position,Vector3.Lerp(b[2].position,b[8].position,.65f));
                        worstGrip=Mathf.Max(worstGrip,Mathf.Max(left,right));
                    }
                    else if(name=="swing" && t>=4.85f && t<=7.20f)
                    {
                        var a=demo.Actors[player].Bones;var b=demo.Actors[1-player].Bones;
                        float left=Vector3.Distance(a[7].position,b[17].position);
                        float right=Vector3.Distance(a[10].position,b[13].position);
                        worstGrip=Mathf.Max(worstGrip,Mathf.Max(left,right));
                    }
                    if(name=="swing" && t>=3.41f && t<=3.67f)
                    {
                        var carrier=demo.Actors[player].Bones; var rival=demo.Actors[1-player].Bones;
                        float left=Vector3.Distance(carrier[7].position,rival[17].position);
                        float right=Vector3.Distance(carrier[10].position,rival[13].position);
                        slamGrip=Mathf.Max(slamGrip,Mathf.Max(left,right));
                        if(i==Mathf.RoundToInt(3.53f*fps)) slamFloorGap=Mathf.Min(rival[4].position.y,rival[2].position.y)-demo.Actors[1-player].transform.position.y;
                    }
                    pairAudit?.Sample(name,i,anim,demo.Actors[player],demo.Actors[1-player],camera);
                    quakeAudit?.Sample(i,anim,demo.Actors[player],demo.Actors[1-player],camera);
                    if(audit) continue;
                    yield return null;
                    camera.Render();
                    SaveFrame(folder,i,proof);
                    float sourceFrame=DuelSkillAnimation.FrostIn+t*30;
                    if(profile!=null && sourceFrame>=222 && sourceFrame<302)
                        RecordPinProfile(camera,anim,demo.Actors[player].Bones,demo.Actors[1-player].Bones,profile,marks,i,proof);
                    if(i%150==0) Debug.Log("CUT_B_FRAME "+name+" "+i+"/"+count);
                }
                pairAudit?.Report(name,audit);
                quakeAudit?.Report(audit);
                if(name=="swing") Debug.Log($"STONE_SWING firstSlamGrip={slamGrip:F3} firstSlamHeadHeight={slamFloorGap:F3} turnGrip={worstGrip:F3}");
                if(audit && worstGrip>.085f) throw new InvalidDataException(name+" lost contact during the carry.");
                if(audit && name=="swing" && (slamGrip>.085f || slamFloorGap<.015f || slamFloorGap>.18f))
                    throw new InvalidDataException("Stone's first slam lost its ankle grip or ground contact.");
                stage.End(); anim.Clear(camera);
                Debug.Log("CUT_B_SHOT_OK "+name+" frames="+count+" gripErrorMeters="+worstGrip.ToString("F5")+
                    " maxLimbStep="+maxLimbStep.ToString("F2")+" at="+stepAt.ToString("F3")+" bone="+stepBone+" player="+stepRole);
            }
            Time.captureFramerate=previousCaptureRate;
            camera.targetTexture=null;
            // D3D12 queues draw and readback resource destruction on the render thread.
            // Finish those commands and retire the scene resources before stopping the player loop.
            if (SystemInfo.supportsGraphicsFence)
            {
                var fence=Graphics.CreateGraphicsFence(GraphicsFenceType.CPUSynchronisation,SynchronisationStageFlags.AllGPUOperations);
                while(!fence.passed) yield return null;
            }
            ReleaseCaptureResources();
            // Retire the last rendered world while its graphics device is still alive.
            // The capture driver lives on a separate root so it can await scene teardown.
            var previousScene=gameObject.scene;
            var finishedScene=SceneManager.CreateScene("Finished cinematic capture");
            SceneManager.MoveGameObjectToScene(gameObject,finishedScene);
            SceneManager.SetActiveScene(finishedScene);
            var finalView=new GameObject("Capture shutdown camera").AddComponent<Camera>();
            finalView.cullingMask=0;
            finalView.clearFlags=CameraClearFlags.SolidColor;
            finalView.backgroundColor=Color.black;
            yield return SceneManager.UnloadSceneAsync(previousScene);
            yield return Resources.UnloadUnusedAssets();
            if(SystemInfo.supportsGraphicsFence)
            {
                var releaseFence=Graphics.CreateGraphicsFence(GraphicsFenceType.CPUSynchronisation,SynchronisationStageFlags.AllGPUOperations);
                while(!releaseFence.passed)yield return null;
            }
            yield return null;
            Debug.Log("CUT_B_RENDER_COMPLETE "+output);
        }

        void SaveFrame(string folder,int frame,bool proof)
        {
            var previous=RenderTexture.active;
            RenderTexture.active=target;
            pixels.ReadPixels(new Rect(0,0,target.width,target.height),0,0,false);
            RenderTexture.active=previous;
            File.WriteAllBytes(Path.Combine(folder,frame.ToString("D5")+".jpg"),pixels.EncodeToJPG(proof?85:95));
        }

        static readonly int[] silhouette={0,4,7,10,12,13,14,16,17,18};

        void RecordPinProfile(Camera cam,DuelSkillAnimation anim,Transform[] rider,Transform[] rival,
            string folder,StreamWriter marks,int frame,bool proof)
        {
            var eye=cam.transform.position;var look=cam.transform.rotation;float lens=cam.fieldOfView;
            var forward=anim.PinForward;
            var side=Vector3.Cross(Vector3.up,forward).normalized;
            Vector3 offset=(side+.36f*forward+.40f*Vector3.up).normalized;
            Quaternion rotation=Quaternion.LookRotation(-offset,Vector3.up);
            var bounds=new Bounds(rider[0].position,Vector3.zero);
            foreach(int j in silhouette){bounds.Encapsulate(rider[j].position);bounds.Encapsulate(rival[j].position);}
            Vector3 focus=bounds.center;
            float leg=Vector3.Distance(rider[11].position,rider[12].position)+Vector3.Distance(rider[12].position,rider[13].position);
            float distance=1.88f*leg;
            const float vertical=.468f; // 56-degree lens, with a silhouette margin
            foreach(int j in silhouette)
            {
                Fit(rider[j].position);Fit(rival[j].position);
            }
            void Fit(Vector3 world)
            {
                var p=Quaternion.Inverse(rotation)*(world-focus);
                distance=Mathf.Max(distance,Mathf.Max(Mathf.Abs(p.x)/(vertical*cam.aspect),Mathf.Abs(p.y)/vertical)-p.z);
            }
            try
            {
                cam.transform.SetPositionAndRotation(focus+offset*distance,rotation);cam.fieldOfView=56;
                cam.Render(); SaveFrame(folder,frame,proof);
                Vector3 a=cam.WorldToViewportPoint(Vector3.Lerp(rider[13].position,rider[14].position,.46f));
                Vector3 b=cam.WorldToViewportPoint(Vector3.Lerp(rival[17].position,rival[18].position,.46f));
                Vector3 c=cam.WorldToViewportPoint(Vector3.Lerp(rider[17].position,rider[18].position,.46f));
                Vector3 d=cam.WorldToViewportPoint(Vector3.Lerp(rival[13].position,rival[14].position,.46f));
                marks.WriteLine(FormattableString.Invariant($"{frame},{a.x:F6},{1-a.y:F6},{b.x:F6},{1-b.y:F6},{c.x:F6},{1-c.y:F6},{d.x:F6},{1-d.y:F6}"));
            }
            finally {cam.transform.SetPositionAndRotation(eye,look);cam.fieldOfView=lens;}
        }

        IEnumerator RecordEstablishing(Camera cam,Transform model,string id,string folder,int fps,bool proof)
        {
            Directory.CreateDirectory(folder);
            var arena=model.GetComponent<DuelArenaScenery>();
            var previousMask=cam.cullingMask;
            cam.cullingMask=previousMask & ~((1<<8)|(1<<10)|(1<<12)|(1<<13)|(1<<26));
            bool quay=id=="underground";
            Vector3 aim=quay?new Vector3(.16f,.90f,4.30f):new Vector3(-.09f,.87f,3.46f);
            Vector3 from=quay?new Vector3(-3.17f,1.91f,-5.2f):new Vector3(2.95f,1.73f,-5.36f);
            Vector3 to=quay?new Vector3(-2.09f,1.71f,-4.17f):new Vector3(2.15f,1.53f,-4.63f);
            for(int i=0;i<2*fps;i++)
            {
                float u=i/(2f*fps-1);
                arena?.SampleModel(u*2);
                var eye=Vector3.Lerp(from,to,Mathf.SmoothStep(0,1,u));
                cam.transform.SetPositionAndRotation(model.TransformPoint(eye),model.rotation*Quaternion.LookRotation(aim-eye));
                cam.fieldOfView=52-3*u;
                yield return null; cam.Render(); SaveFrame(folder,i,proof);
            }
            cam.cullingMask=previousMask;
        }

        sealed class PairAudit
        {
            int contacts,pinFrames,supportFrames,diveFrames,releaseFrames;
            float worstSide,minimumBend=180,maximumBend,worstSupport;
            float minimumFront=10,minimumRear=10,worstProne=-1,worstSeatDrift,minSeatHeight=10,maxSeatHeight;
            float lowestDive=10,highestDiveHead=-10,worstRecovery;
            float riderAngle,proneAngle,gatherWidth,flipWidth;
            float entryScreenOrder,minimumExitGap=float.MaxValue,minimumScreenGap=1;
            float openingMargin=1,templeClearance=1,palmSeparation=1;
            int exitSamples;
            static float PlanarLegAngle(Transform[] bones)
            {
                Vector3 left=Vector3.ProjectOnPlane(bones[13].position-bones[11].position,Vector3.up);
                Vector3 right=Vector3.ProjectOnPlane(bones[17].position-bones[15].position,Vector3.up);
                return Vector3.Angle(left,right);
            }

            static float LateralSpan(Transform[] bones)
            {
                Vector3 across=(bones[15].position-bones[11].position).normalized;
                return Mathf.Abs(Vector3.Dot(bones[17].position-bones[13].position,across))/LegLength(bones);
            }
            static float LegLength(Transform[] b)=>Vector3.Distance(b[11].position,b[12].position)+Vector3.Distance(b[12].position,b[13].position);

            float furthest,viewportMargin=1,groundClearance;
            static float Margin(Camera cam,Vector3 p)
            {
                var v=cam.WorldToViewportPoint(p);
                return v.z<cam.nearClipPlane?-1:Mathf.Min(Mathf.Min(v.x,1-v.x),Mathf.Min(v.y,1-v.y));
            }

            internal void Sample(string id,int i,DuelSkillAnimation anim,HumanoidReplay fighter,HumanoidReplay rival,Camera cam)
            {
                var a=fighter.Bones;var b=rival.Bones;
                anim.CheckHinges(ref worstSide,ref minimumBend,ref maximumBend);
                if(id=="gale")
                {
                    int source=i/2+DuelSkillAnimation.GaleIn;
                    if((source>=33 && source<=49) || (source>=55 && source<=76) || (source>=130 && source<=145))
                        gatherWidth=Mathf.Max(gatherWidth,LateralSpan(a));
                    if(i%2==0 && source>=93 && source<=119 && source!=100 && source!=115)
                    {
                        int supporting=(source<=99 || source>=116)?1:0;
                        float sole=fighter.SoleContact?.SoleHeight(supporting) ?? fighter.Bones[supporting==0?13:17].position.y-.06f;
                        worstSupport=Mathf.Max(worstSupport,Mathf.Abs(sole-fighter.transform.position.y));
                        supportFrames++;
                    }
                    foreach(var kick in DuelSkillAnimation.GaleStrikes)
                    {
                        if(i!=Mathf.RoundToInt(2*(kick.frame-DuelSkillAnimation.GaleIn)))continue;
                        var k=kick.left?13:17;
                        var goal=anim.GaleStrikeTarget(kick);
                        float error=Vector3.Distance(Vector3.Lerp(a[k].position,a[k+1].position,.64f),goal);
                        furthest=Mathf.Max(furthest,error);
                        viewportMargin=Mathf.Min(viewportMargin,Margin(cam,goal));
                        contacts++; Debug.Log($"GALE_KICK frame={kick.frame} miss={error:F4}");
                    }
                }
                else
                {
                    int f=i/2+DuelSkillAnimation.FrostIn;
                    float floor=rival.transform.position.y;
                    if(i==0)
                        entryScreenOrder=Mathf.Sign(cam.WorldToViewportPoint(b[0].position).x-cam.WorldToViewportPoint(a[0].position).x);
                    if(f>=38 && f<=49)
                    {
                        var across=a[8].position-a[5].position;
                        var head=a[4].position;
                        float left=Vector3.Dot(head-a[7].position,across)/across.sqrMagnitude;
                        float right=Vector3.Dot(a[10].position-head,across)/across.sqrMagnitude;
                        templeClearance=Mathf.Min(templeClearance,Mathf.Min(left,right));
                        openingMargin=Mathf.Min(openingMargin,Mathf.Min(Margin(cam,a[7].position),Margin(cam,a[10].position)));
                    }
                    if(f>=57 && f<=68)
                    {
                        var palm=a[7].position;
                        openingMargin=Mathf.Min(openingMargin,Mathf.Min(Margin(cam,a[4].position),Margin(cam,palm)));
                        palmSeparation=Mathf.Min(palmSeparation,Mathf.Abs(cam.WorldToViewportPoint(a[4].position).x-cam.WorldToViewportPoint(palm).x));
                    }
                    if(f>=296)
                    {
                        exitSamples++;
                        minimumExitGap=Mathf.Min(minimumExitGap,Vector3.Dot(b[0].position-a[0].position,anim.Direction));
                        float screen=cam.WorldToViewportPoint(b[0].position).x-cam.WorldToViewportPoint(a[0].position).x;
                        minimumScreenGap=Mathf.Min(minimumScreenGap,screen*entryScreenOrder);
                    }
                    if(f>=241 && f<=244)
                    {
                        diveFrames++;
                        lowestDive=Mathf.Min(lowestDive,Mathf.Min(a[0].position.y,b[0].position.y)-floor);
                        highestDiveHead=Mathf.Max(highestDiveHead,Mathf.Max(a[4].position.y-a[0].position.y,b[4].position.y-b[0].position.y));
                    }
                    if(f>=252 && f<=276)
                    {
                        pinFrames++;
                        riderAngle=Mathf.Max(riderAngle,PlanarLegAngle(a));
                        proneAngle=Mathf.Max(proneAngle,PlanarLegAngle(b));
                        Vector3 forward=Vector3.ProjectOnPlane(b[4].position-b[0].position,Vector3.up).normalized;
                        Vector3 normal=Vector3.Cross(b[8].position-b[5].position,b[2].position-b[0].position).normalized;
                        float lengthA=LegLength(a),lengthB=LegLength(b);
                        for(int j=13;j<=17;j+=4)
                        {
                            minimumFront=Mathf.Min(minimumFront,Vector3.Dot(a[j].position-a[0].position,forward)/lengthA);
                            minimumRear=Mathf.Min(minimumRear,-Vector3.Dot(b[j].position-b[0].position,forward)/lengthB);
                        }
                        worstProne=Mathf.Max(worstProne,normal.y);
                        Vector3 seat=a[0].position-b[2].position;
                        worstSeatDrift=Mathf.Max(worstSeatDrift,Vector3.ProjectOnPlane(seat,Vector3.up).magnitude/lengthB);
                        minSeatHeight=Mathf.Min(minSeatHeight,seat.y/lengthA);maxSeatHeight=Mathf.Max(maxSeatHeight,seat.y/lengthA);
                    }
                    if(f>=285 && f<=293)
                    {
                        releaseFrames++;
                        flipWidth=Mathf.Max(flipWidth,LateralSpan(a));
                        worstRecovery=Mathf.Max(worstRecovery,(b[2].position.y-floor)/LegLength(b));
                    }
                    if(i%2!=0)return;
                    bool waist=f>=94 && f<=127, chin=f>=189 && f<=277;
                    if(waist || chin)
                    {
                        float error=Mathf.Max(Vector3.Distance(a[7].position,anim.FrostGripSite(true,chin?1:0)),
                            Vector3.Distance(a[10].position,anim.FrostGripSite(false,chin?1:0)));
                        furthest=Mathf.Max(furthest,error);
                        viewportMargin=Mathf.Min(viewportMargin,Margin(cam,(a[7].position+a[10].position)*.5f));
                        contacts++; if(f%10==0 || error>.09f)Debug.Log($"FROST_GRIP frame={f} miss={error:F4}");
                    }
                    if(f==252)groundClearance=(b[2].position.y-floor)/LegLength(b);
                }
            }

            internal void Report(string id,bool validate)
            {
                Debug.Log($"PAIR_SCORE {id} contacts={contacts} maximumMiss={furthest:F4} viewportMargin={viewportMargin:F3} ground={groundClearance:F3}");
                Debug.Log($"JOINT_PLANES {id} lateralDegrees={worstSide:F3} flexRange={minimumBend:F2}..{maximumBend:F2}");
                if(validate && (worstSide>1 || minimumBend<5 || maximumBend>136))
                    throw new InvalidDataException(id+" elbow or knee left its allowed hinge.");
                if(id=="frost")
                {
                    Debug.Log($"FROST_OPENING margin={openingMargin:F3} templeClearance={templeClearance:F2} palmScreenGap={palmSeparation:F3}");
                    Debug.Log($"FROST_EXIT samples={exitSamples} orderedGap={minimumExitGap:F3} screenGap={minimumScreenGap:F3}");
                    if(validate && (openingMargin<.025f || templeClearance<.29f || palmSeparation<.07f))
                        throw new InvalidDataException("Frost portrait lost the hands or obscured the face.");
                    if(validate && (exitSamples!=62 || minimumExitGap<LiveArena.MinimumGap || minimumScreenGap<.025f))
                        throw new InvalidDataException("Frost lost the original fighting sides on recovery.");
                    Debug.Log($"FROST_PIN frames={pinFrames} diveHip={lowestDive:F2} diveHeadAbovePelvis={highestDiveHead:F2} front={minimumFront:F2} behind={minimumRear:F2} chestNormalY={worstProne:F2} seatHeight={minSeatHeight:F2}..{maxSeatHeight:F2} seatOffset={worstSeatDrift:F2} proneChest={groundClearance:F2} recoveryChest={worstRecovery:F2}");
                    Debug.Log($"FROST_FOOTWORK riderAngle={riderAngle:F1} defenderAngle={proneAngle:F1} releaseWidthInLegLengths={flipWidth:F3}");
                    if(validate && (riderAngle>25 || proneAngle>16 || flipWidth>.53f))
                        throw new InvalidDataException("Frost feet spread outside the seated or release pose.");
                    if(validate && (pinFrames!=50 || diveFrames!=8 || releaseFrames!=18 || lowestDive<.65f || highestDiveHead>-.085f ||
                        minimumFront<.50f || minimumRear<.60f || worstProne>-.80f || minSeatHeight<.15f || maxSeatHeight>.49f ||
                        worstSeatDrift>.30f || groundClearance<.015f || groundClearance>.36f || worstRecovery>.40f))
                        throw new InvalidDataException("Frost lost the aerial inversion, prone defender, seated rider or release.");
                }
                else
                {
                    Debug.Log($"GALE_STANCE samples={supportFrames} maxSoleHeightMeters={worstSupport:F3}");
                    Debug.Log($"GALE_GATHER maximumLateralSpanInLegLengths={gatherWidth:F3}");
                    if(validate && gatherWidth>.47f)
                        throw new InvalidDataException("Gale opened her feet too far during the flip or landing.");
                    if(validate && (supportFrames!=25 || worstSupport>.070f))
                        throw new InvalidDataException("Gale lost her supporting sole during the standing kick series.");
                }
                if(validate && (contacts!=(id=="gale"?13:123) || furthest>.065f || viewportMargin<.015f))
                    throw new InvalidDataException(id+" contact or camera framing failed");
            }
        }

        sealed class QuakeAudit
        {
            readonly Vector3[] chambers = new Vector3[DuelSkillAnimation.QuakePunches.Length];
            float largestGap, minimumTravel=float.PositiveInfinity, maximumSlide, plantedError;
            float topHeight, fastestDrop, previousHeight;
            float pickupHip, liftAtStamp, soleClearance, liftGrip, profileWidth, cameraMargin=1;
            Vector3 support;
            int count, firstGround=-1;

            public void Sample(int frame,DuelSkillAnimation anim,HumanoidReplay actor,HumanoidReplay defender,Camera camera)
            {
                for(int i=0;i<chambers.Length;i++)
                {
                    var beat=DuelSkillAnimation.QuakePunches[i];
                    int contact=Mathf.RoundToInt(beat.Time*60);
                    if(frame==contact-6) chambers[i]=anim.StrikeFist(beat.Left);
                    if(frame!=contact) continue;
                    Vector3 fist=anim.StrikeFist(beat.Left);
                    float gap=Vector3.Distance(fist,anim.StrikeTarget(i));
                    float travel=Vector3.Distance(fist,chambers[i]);
                    Vector2 screen=camera.WorldToViewportPoint(fist);
                    Vector2 ready=camera.WorldToViewportPoint(chambers[i]);
                    Debug.Log($"QUAKE_PUNCH {i+1} hand={(beat.Left?"L":"R")} frame={frame} gap={gap:F4} travel={travel:F4} viewportMotion={(screen-ready).magnitude:F4}");
                    largestGap=Mathf.Max(largestGap,gap);
                    minimumTravel=Mathf.Min(minimumTravel,travel); count++;
                }
                if(frame==396) pickupHip=defender.Bones[0].position.y;
                if(frame>=406 && frame<=430)
                {
                    var a=actor.Bones; var b=defender.Bones;
                    float left=Vector3.Distance(a[7].position,Vector3.Lerp(b[0].position,b[15].position,.5f));
                    float right=Vector3.Distance(a[10].position,Vector3.Lerp(b[2].position,b[8].position,.65f));
                    liftGrip=Mathf.Max(liftGrip,Mathf.Max(left,right));
                    if(frame==Mathf.RoundToInt(DuelSkillAnimation.HeelPlant*60))
                    {
                        liftAtStamp=b[0].position.y-pickupHip;
                        soleClearance=(defender.SoleContact?.LowestSole() ?? Mathf.Min(b[13].position.y,b[17].position.y)) - defender.transform.position.y;
                        Vector3 head=camera.WorldToViewportPoint(b[4].position);
                        Vector3 ankles=camera.WorldToViewportPoint((b[13].position+b[17].position)*.5f);
                        profileWidth=Mathf.Abs(head.x-ankles.x);
                        foreach(var joint in new[]{a[17],a[13],a[7],a[10],b[0],b[4],b[13],b[17]})
                        {
                            Vector3 uv=camera.WorldToViewportPoint(joint.position);
                            cameraMargin=Mathf.Min(cameraMargin,Mathf.Min(Mathf.Min(uv.x,1-uv.x),Mathf.Min(uv.y,1-uv.y)));
                        }
                        bool drawn=false;
                        foreach(var skin in defender.ModelRoot.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                            drawn|=skin.enabled && skin.gameObject.activeInHierarchy && (camera.cullingMask & (1<<skin.gameObject.layer))!=0;
                        if(!drawn) cameraMargin=-1;
                    }
                }
                if(frame<355 || frame>439) return;
                Vector3 ankle=actor.Bones[13].position;
                float floor=actor.transform.position.y;
                float height=(actor.SoleContact?.SoleHeight(1) ?? actor.Bones[17].position.y-.07f)-floor;
                if(frame==365) support=ankle;
                if(frame>=365 && frame<=427)
                    maximumSlide=Mathf.Max(maximumSlide,Vector3.ProjectOnPlane(ankle-support,Vector3.up).magnitude);
                if(frame>=374 && frame<=405) topHeight=Mathf.Max(topHeight,height);
                if(frame>=404 && frame<=421)
                {
                    fastestDrop=Mathf.Max(fastestDrop,60*(previousHeight-height));
                    if(height<=.018f && firstGround<0) firstGround=frame;
                }
                if(frame>=419 && frame<=428) plantedError=Mathf.Max(plantedError,Mathf.Abs(height));
                if(frame>=404 && frame<=424 && frame%2==0)
                    Debug.Log($"QUAKE_SOLE frame={frame} height={height:F4}");
                previousHeight=height;
            }

            public void Report(bool enforce)
            {
                Debug.Log($"QUAKE_CHOREOGRAPHY punches={count} maxKnuckleGap={largestGap:F4} minTravel={minimumTravel:F4} supportSlide={maximumSlide:F4} apex={topHeight:F3} dropMps={fastestDrop:F2} soleFrame={firstGround} settledError={plantedError:F4}");
                Debug.Log($"QUAKE_HOIST atStampRise={liftAtStamp:F3} defenderFeet={soleClearance:F3} maxGrip={liftGrip:F3} viewportMargin={cameraMargin:F3} profileWidth={profileWidth:F3}");
                int expectedGround=Mathf.RoundToInt(DuelSkillAnimation.HeelPlant*60);
                if(enforce && (count!=DuelSkillAnimation.QuakePunches.Length || largestGap>.06f ||
                    minimumTravel<.105f || maximumSlide>.013f || Mathf.Abs(firstGround-expectedGround)>1 || plantedError>.025f ||
                    liftAtStamp<.34f || soleClearance<.35f || liftGrip>.085f || cameraMargin<.018f || profileWidth<.16f))
                    throw new System.InvalidOperationException("Quake fist contact or planted shoe exceeded the replay tolerance.");
            }
        }

        void ReleaseCaptureResources()
        {
            stage?.Dispose();
            stage=null;
            if(target!=null)
            {
                if(RenderTexture.active==target) RenderTexture.active=null;
                target.Release();
                Destroy(target);
                target=null;
            }
            if(pixels!=null){Destroy(pixels);pixels=null;}
        }

        void OnDestroy() => ReleaseCaptureResources();
    }
}
