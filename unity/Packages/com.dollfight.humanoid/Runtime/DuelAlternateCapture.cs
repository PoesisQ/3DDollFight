using System;
using System.Collections;
using System.IO;
using UnityEngine;
using UnityEngine.Rendering;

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

        IEnumerator Render(DollFightDemo demo,string output)
        {
            bool proof=Array.IndexOf(Environment.GetCommandLineArgs(),"-dollfightProof")>=0;
            bool audit = Array.IndexOf(Environment.GetCommandLineArgs(), "-dollfightAuditMotion") >= 0;
            bool quakeOnly=Array.IndexOf(Environment.GetCommandLineArgs(),"-dollfightQuakeOnly")>=0;
            bool reverse=Array.IndexOf(Environment.GetCommandLineArgs(),"-dollfightMirrorCapture")>=0;
            int w=proof?960:1920,h=proof?540:1080, fps=proof?6:60;
            var camera=demo.MainCamera;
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
            for(int player=0;player<(quakeOnly?1:2);player++)
            {
                string name=player==0?"quake":"swing";
                string folder=Path.Combine(output,name);Directory.CreateDirectory(folder);
                for(int slot=0;slot<2;slot++)
                {
                    var actor=demo.Actors[slot]; actor.RestoreBindPose();
                    var b=actor.Bones;
                    bool source=slot==player;
                    Vector3 forward=source!=reverse?Vector3.right:Vector3.left;
                    Vector3 heading=Vector3.Cross(b[8].position-b[5].position,Vector3.up).normalized;
                    b[0].rotation=Quaternion.FromToRotation(heading,forward)*b[0].rotation;
                    float sole=actor.SoleContact?.LowestSole() ?? Mathf.Min(b[13].position.y,b[17].position.y)-.07f;
                    b[0].position=new Vector3(source!=reverse?-.53f:.53f,b[0].position.y-sole,0);
                }
                camera.transform.position=new Vector3(.6f,1.42f,-5.5f);
                camera.transform.LookAt(new Vector3(.6f,.94f,0));
                camera.fieldOfView=42;
                var anim=new DuelSkillAnimation();
                var art=demo.SelectedCharacter(player).ultimate;
                anim.BeginLunge(demo.Actors,player,DuelSkill.Super,art,0);
                anim.BeginCinematic(demo.Actors,0,camera);
                if(!anim.AlternateCut) throw new InvalidOperationException("The review requires the Quake and Stone actors.");
                stage.Begin(camera,demo.Actors,art,player,anim.Center,anim.Direction,anim.ImpactAt,demo.Feedback,true);
                if(!stage.Active) throw new InvalidOperationException("The cinematic shaders did not load.");
                bool hit=false; int count=Mathf.RoundToInt(anim.Duration*fps);
                float worstGrip=0,maxLimbStep=0,stepAt=0;
                int stepBone=0,stepRole=0;
                int[] ends={5,6,7,8,9,10,11,12,13,15,16,17};
                var prior=new Quaternion[2,ends.Length];
                var quakeAudit = player==0 && fps==60 ? new QuakeAudit() : null;
                for(int i=0;i<count;i++)
                {
                    float t=i/(float)fps;
                    anim.PoseCinematic(t);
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
                    if(player==0 && t>=7.48f && t<=8.36f)
                    {
                        var a=demo.Actors[player].Bones;var b=demo.Actors[1-player].Bones;
                        float left=Vector3.Distance(a[7].position,Vector3.Lerp(b[0].position,b[15].position,.50f));
                        float right=Vector3.Distance(a[10].position,Vector3.Lerp(b[2].position,b[8].position,.65f));
                        worstGrip=Mathf.Max(worstGrip,Mathf.Max(left,right));
                    }
                    else if(player==1 && t>=4.85f && t<=7.20f)
                    {
                        var a=demo.Actors[player].Bones;var b=demo.Actors[1-player].Bones;
                        float left=Vector3.Distance(a[7].position,b[17].position);
                        float right=Vector3.Distance(a[10].position,b[13].position);
                        worstGrip=Mathf.Max(worstGrip,Mathf.Max(left,right));
                    }
                    quakeAudit?.Sample(i,anim,demo.Actors[player],camera);
                    if(audit) continue;
                    yield return null;
                    camera.Render();
                    var previous=RenderTexture.active;
                    RenderTexture.active=target;
                    pixels.ReadPixels(new Rect(0,0,w,h),0,0,false);
                    RenderTexture.active=previous;
                    File.WriteAllBytes(Path.Combine(folder,i.ToString("D5")+".jpg"),pixels.EncodeToJPG(proof?85:95));
                    if(i%150==0) Debug.Log("CUT_B_FRAME "+name+" "+i+"/"+count);
                }
                quakeAudit?.Report(audit);
                stage.End(); anim.Clear(camera);
                Debug.Log("CUT_B_SHOT_OK "+name+" frames="+count+" gripErrorMeters="+worstGrip.ToString("F5")+
                    " maxLimbStep="+maxLimbStep.ToString("F2")+" at="+stepAt.ToString("F3")+" bone="+stepBone+" player="+stepRole);
            }
            camera.targetTexture=null;
            // D3D12 queues draw and readback resource destruction on the render thread.
            // Finish those commands and retire the scene resources before stopping the player loop.
            if (SystemInfo.supportsGraphicsFence)
            {
                var fence=Graphics.CreateGraphicsFence(GraphicsFenceType.AsyncQueueSynchronisation,SynchronisationStageFlags.AllGPUOperations);
                while(!fence.passed) yield return null;
            }
            ReleaseCaptureResources();
            yield return null;
            yield return null;
            Debug.Log("CUT_B_RENDER_COMPLETE "+output);
        }

        sealed class QuakeAudit
        {
            readonly Vector3[] chambers = new Vector3[DuelSkillAnimation.QuakePunches.Length];
            float largestGap, minimumTravel=float.PositiveInfinity, maximumSlide, plantedError;
            float topHeight, fastestDrop, previousHeight;
            Vector3 support;
            int count, firstGround=-1;

            public void Sample(int frame,DuelSkillAnimation anim,HumanoidReplay actor,Camera camera)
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
                int expectedGround=Mathf.RoundToInt(DuelSkillAnimation.HeelPlant*60);
                if(enforce && (count!=DuelSkillAnimation.QuakePunches.Length || largestGap>.06f ||
                    minimumTravel<.105f || maximumSlide>.013f || Mathf.Abs(firstGround-expectedGround)>1 || plantedError>.025f))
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
