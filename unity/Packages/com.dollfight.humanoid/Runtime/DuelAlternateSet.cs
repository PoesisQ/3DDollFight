using UnityEngine;

namespace DollFight
{
    sealed partial class DuelUltimateStage
    {
        static readonly Color Amber=new Color(1,.56f,.12f), Ivory=new Color(1,.94f,.72f);
        static readonly Color Silver=new Color(.88f,.92f,1), Sienna=new Color(.48f,.25f,.17f);
        readonly Vector3[] eventSites=new Vector3[16];
        readonly bool[] startedEvent=new bool[16];
        readonly Vector3[,] history=new Vector3[2,36];
        readonly float[] historyTimes=new float[36];
        int historyCursor,historyCount;

        void ResetTrails()
        {
            historyCursor=historyCount=0;
            trailHead=trailLength=0;
            System.Array.Clear(startedEvent,0,startedEvent.Length);
        }

        void BuildAlternateSet(bool harbor)
        {
            set.Begin();
            var vista=Resources.Load<Texture2D>("DollFight/UltimateMaterials/"+(harbor?"performance-harbor":"cut-b-pavilion"));
            sky.SetTexture("_Vista",vista); ground.SetTexture("_Vista",vista);
            sky.SetFloat("_VistaReady",vista!=null?1:0); ground.SetFloat("_VistaReady",vista!=null?1:0);
            var sparks=Resources.Load<Texture2D>("DollFight/UltimateMaterials/performance-sparks");
            ion.SetTexture("_ImpactMap",sparks); mist.SetTexture("_ImpactMap",sparks);
            set.Upload();
        }

        void DrawAlternateSet(bool harbor,float time,Transform[] actor,Transform[] other,DuelSkillAnimation motion)
        {
            Vector3 head=actor[4].position-origin, pelvis=actor[0].position-origin;
            Vector3 left=actor[7].position-origin,right=actor[10].position-origin;
            Vector3 target=other[0].position-origin, chest=other[2].position-origin;
            bool solo=harbor ? (time<1.73f || (time>=206f/30f && time<224f/30f) || (time>=7.97f && time<8.60f)) :
                time<1.27f || (time>=6.20f && time<7f);
            int enemy=1-attacker;
            int enemyLayers=(1<<(8+2*enemy))|(1<<(12+enemy));
            camera.cullingMask=(FighterLayers|(1<<Layer)|(1<<DuelParticleDirector.ArenaFxLayer)) & ~(solo?enemyLayers:0);
            mist.SetFloat(Age,time);
            if(harbor)
            {
                float charge=Gate(.18f,.37f,1.03f,1.32f,time);
                ChargeHalo(head-Vector3.up*.11f,time,charge);
                float rush=Gate(1.77f,1.91f,2.19f,2.36f,time);
                if(rush>.001f)
                {
                    for(int i=0;i<18;i++)
                    {
                        Vector3 p=pelvis+Vector3.up*(Noise(i+11)*.87f-.32f)+camera.transform.right*(Noise(i+52)*.55f-.28f);
                        Stroke(p-facing*(.42f+.75f*Noise(i+88)),p,.023f+.023f*Noise(i),Tint(Ivory,.36f*rush));
                    }
                }
                HoldTrail(time,left,right,Gate(1.80f,2.01f,2.26f,2.38f,time),Amber);
                ImpactAtSite(0,time,DuelSkillAnimation.PalmCharge,Vector3.Lerp(pelvis,target,.66f),.24f,.90f,-32);
                FloorBurst(1,time,2.17f,pelvis-facing*.19f,.58f,false);
                ImpactAtSite(2,time,DuelSkillAnimation.PalmBody,Vector3.Lerp(left,chest,.5f),.41f,1.53f,18);
                DrawQuakeContacts(time,motion,actor);
                Vector3 down=new Vector3(target.x,.04f,target.z);
                ImpactAtSite(5,time,DuelSkillAnimation.QuakeImpact,down+Vector3.up*.16f,.45f,2.75f,56);
                FloorBurst(6,time,DuelSkillAnimation.QuakeImpact,down,1.69f,true);
            }
            else
            {
                ChargeHalo(head-Vector3.up*.08f,time,Gate(.13f,.38f,.95f,1.33f,time));
                ImpactAtSite(0,time,1.81f,Vector3.Lerp(pelvis,chest,.54f),.25f,1,-17);
                ImpactAtSite(1,time,2.91f,Vector3.Lerp(right,target,.54f),.22f,.72f,29);
                ImpactAtSite(2,time,DuelSkillAnimation.SwingSlam,Vector3.Lerp(target,pelvis,.34f),.44f,2.68f,-22);
                FloorBurst(3,time,DuelSkillAnimation.SwingSlam,target,1.19f,true);
                float grip=Gate(4.04f,4.20f,4.52f,4.78f,time);
                BladeArc(Vector3.Lerp(left,right,.5f),camera.transform.right,camera.transform.up,grip,.33f,time*9,time*9+5.2f,time,Amber);
                float spin=Gate(4.58f,4.86f,7.18f,7.48f,time);
                HoldTrail(time,target,(other[13].position+other[17].position)*.50f-origin,spin,Silver);
                if(spin>.001f)
                {
                    for(int j=0;j<3;j++)
                    {
                        float h=.12f+j*.11f;
                        Vector3 center=new Vector3(pelvis.x,h,pelvis.z);
                        float start=time*(j==1?-8.2f:8.7f)+2.1f*j;
                        BladeArc(center,Vector3.right,Vector3.forward,spin*(.68f-.12f*j),1.06f+.24f*j,start,start+3.72f,time,Silver);
                        WindSpiral(center,1.02f+.26f*j,start+.46f,time,spin*(.47f-.07f*j));
                    }
                }
                ImpactAtSite(4,time,5.05f,target,.24f,1.12f,12);
                ImpactAtSite(5,time,5.61f,target,.24f,1.28f,-18);
                ImpactAtSite(6,time,5.99f,target,.26f,1.35f,22);
                ImpactAtSite(7,time,6.17f,target,.16f,.78f,-24);
                ImpactAtSite(8,time,DuelSkillAnimation.SwingRelease,Vector3.Lerp(right,target,.65f),.30f,1.64f,45);
                FloorBurst(9,time,DuelSkillAnimation.SwingImpact,target,.94f,true);
            }
        }

        static float Gate(float a,float b,float c,float d,float time) =>
            Ramp(a,b,time)*(1-Ramp(c,d,time));

        void ChargeHalo(Vector3 center,float t,float gain)
        {
            if(gain<=.001f)return;
            center+=camera.transform.forward*.35f;
            Vector3 x=camera.transform.right,y=camera.transform.up;
            for(int band=0;band<3;band++)
            {
                float radius=.54f+band*.115f;
                float angle=t*(band==1?-6.8f:7.3f)+band*2.09f;
                BladeArc(center,x,y,gain,radius,angle,angle+4.3f,t,band==1?Ivory:Amber);
            }
        }

        void BladeArc(Vector3 center,Vector3 x,Vector3 y,float gain,float radius,float start,float end,float t,Color tint)
        {
            if(gain<=.001f)return;
            const int steps=30;
            Vector3 lastInner=default,lastOuter=default;
            for(int i=0;i<=steps;i++)
            {
                float u=i/(float)steps,a=Mathf.Lerp(start,end,u);
                Vector3 radial=x*Mathf.Cos(a)+y*Mathf.Sin(a);
                float flicker=.96f+.045f*Mathf.Sin(a*5-t*9);
                float shape=Mathf.Sin(u*Mathf.PI);
                float r=radius*flicker;
                Vector3 inner=center+radial*(r-radius*.057f*shape);
                Vector3 outer=center+radial*(r+radius*.057f*shape);
                if(i>0)lightStreaks.Quad(lastInner,lastOuter,outer,inner,Tint(tint,gain*shape*.8f),2);
                lastInner=inner;lastOuter=outer;
            }
        }

        void WindSpiral(Vector3 center,float radius,float angle,float time,float gain)
        {
            const int strips=19;
            Vector3 lastBottom=default,lastTop=default;
            for(int i=0;i<=strips;i++)
            {
                float u=i/(float)strips, a=angle+u*3.75f;
                Vector3 radial=Polar(a);
                float width=Mathf.Sin(Mathf.PI*u);
                Vector3 bottom=center+radial*(radius-.11f*width);
                bottom.y+=.19f*u*u+.035f*Mathf.Sin(a*3-time*11);
                Vector3 top=bottom+Vector3.up*(.13f+.16f*width)+radial*.17f;
                if(i>0) haze.Quad(lastBottom,lastTop,top,bottom,Tint(Silver,gain*width),12);
                lastBottom=bottom;lastTop=top;
            }
        }

        Vector3 Site(int id,Vector3 actual)
        {
            if(!startedEvent[id]){startedEvent[id]=true;eventSites[id]=actual;}
            return eventSites[id];
        }

        void ImpactAtSite(int id,float t,float at,Vector3 actual,float duration,float metres,float roll)
        {
            float age=t-at;
            if(age<0 || age>=duration)return;
            Vector3 center=Site(id,actual)-camera.transform.forward*.13f;
            float u=age/duration, size=metres*(.71f+.68f*(1-Mathf.Exp(-u*7)));
            float fade=1-Ramp(.18f,1,u);
            Quaternion rotate=Quaternion.AngleAxis(roll+u*12,camera.transform.forward);
            Vector3 x=rotate*camera.transform.right*size*.53f,y=rotate*camera.transform.up*size*.53f;
            // Two banks of sparks expand from a fixed world contact while the camera can keep moving.
            haze.Quad(center-x-y,center+x-y,center+x+y,center-x+y,Tint(Color.white,fade),10);
            Vector3 core=center-camera.transform.forward*.012f;
            lightStreaks.Quad(core-x-y,core+x-y,core+x+y,core-x+y,Tint(Ivory,fade*.62f),10);
            for(int i=0;i<17;i++)
            {
                Vector3 dir=Polar(i*2.39996f+roll);dir.y=Noise(i+23)*2-.8f;dir.Normalize();
                float n=Noise(i+39), r=(.19f+.81f*u)*metres*(.54f+.64f*n);
                Vector3 end=center+dir*r+Vector3.down*(u*u*.12f);
                Stroke(end-dir*(.09f+.32f*n)*(1-u),end,(.014f+n*.022f)*fade,Tint(Color.Lerp(Amber,Ivory,n),fade));
            }
        }

        void FloorBurst(int id,float t,float at,Vector3 actual,float strength,bool cracks)
        {
            float age=t-at;
            if(age<0 || age>1.56f)return;
            actual.y=.017f;
            Vector3 center=Site(id,actual);
            DrawStoneBurst(center,age,Mathf.RoundToInt(13+9*strength),strength*.84f,143+17*id);
            float alpha=Gate(0,.035f,.59f,1.50f,age);
            for(int i=0;i<14;i++)
            {
                float n=Noise(i+id*14), a=i*2.39996f;
                Vector3 dir=Polar(a);
                Vector3 puff=center+dir*(.08f+strength*(.20f+age*(.33f+n*.93f)));
                puff.y+=.08f+age*(.31f+n*.25f);
                float size=(.31f+.49f*age)*strength;
                Billboard(haze,puff,size,size*(.37f+.23f*n),Tint(Color.Lerp(Sienna,Silver,.32f+.39f*n),alpha*.53f));
                if(!cracks)continue;
                Vector3 last=center;
                for(int j=1;j<=4;j++)
                {
                    float part=j*.25f;
                    Vector3 p=center+dir*strength*(.22f+n*.72f)*part+
                        Polar(a+1.57f)*Mathf.Sin(j*3.1f+n*15)*.075f*strength;
                    Vector3 width=Polar(a+1.57f)*(.023f*(1-part*.76f)*strength*alpha);
                    fragments.Quad(last-width,last+width,p+width*.7f,p-width*.7f,new Color(.10f,.067f,.052f));
                    if(age<.30f)Stroke(last+Vector3.up*.006f,p+Vector3.up*.006f,width.magnitude*.78f,Tint(Amber,(1-age/.30f)*.85f));
                    last=p;
                }
            }
        }

        void HoldTrail(float t,Vector3 a,Vector3 b,float strength,Color tint)
        {
            if(historyCount==0 || t-historyTimes[(historyCursor+35)%36]>=1f/120)
            {
                historyTimes[historyCursor]=t;history[0,historyCursor]=a;history[1,historyCursor]=b;
                historyCursor=(historyCursor+1)%36;historyCount=Mathf.Min(36,historyCount+1);
            }
            if(strength<.001f)return;
            for(int i=1;i<historyCount;i++)
            {
                int newer=(historyCursor+36-i)%36,older=(newer+35)%36;
                float fade=1-(t-historyTimes[older])/.24f;
                if(fade<=0)break;
                for(int k=0;k<2;k++)
                    Stroke(history[k,older],history[k,newer],(.025f+.083f*fade)*strength,Tint(tint,fade*.75f*strength));
            }
        }

        void Stroke(Vector3 a,Vector3 b,float width,Color tint)
        {
            Vector3 across=Vector3.Cross(camera.transform.forward,b-a).normalized*(width*.5f);
            lightStreaks.Quad(a-across,a+across,b+across,b-across,tint,2);
        }
    }
}
