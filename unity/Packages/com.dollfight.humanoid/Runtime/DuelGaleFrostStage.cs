using UnityEngine;

namespace DollFight
{
    sealed partial class DuelUltimateStage
    {
        static readonly Color Pearl = new Color(.82f,.95f,1);
        static readonly Color Vermilion = new Color(1,.136f,.095f);
        static readonly Color Sun = new Color(1,.79f,.24f);

        // Tapered, world-space ribbon with a helical centreline and a bright inner filament.
        // Use the same winding from side and end-on camera angles.
        void Silk(Vector3 center,Vector3 x,Vector3 y,Vector3 axial,float radius,float angle,
            float sweep,float drift,float breadth,Color tint,float gain)
        {
            if(gain<.002f)return;
            Vector3 previous=default,edge=default;
            const int steps=24;
            for(int i=0;i<=steps;i++)
            {
                float u=i/(float)steps,a=angle+sweep*u, bell=Mathf.Sin(Mathf.PI*u);
                Vector3 radial=x*Mathf.Cos(a)+y*Mathf.Sin(a);
                Vector3 point=center+radial*(radius*(.68f+.32f*bell))+axial*((u-.5f)*drift);
                Vector3 lip=point+radial*(breadth*(.04f+.96f*bell));
                if(i>0)
                {
                    lightStreaks.Quad(previous,edge,lip,point,Tint(tint,bell*gain),18);
                    if(i%2==0)Stroke(previous,point,.009f+bell*.012f,Tint(Ivory,bell*gain*.89f));
                }
                previous=point;edge=lip;
            }
        }

        void DrawGaleFrost(float t,Transform[] a,Transform[] b,DuelSkillAnimation motion)
        {
            bool gale=art.Style==DuelUltimateStyle.Gale;
            float f=(gale?DuelSkillAnimation.GaleIn:DuelSkillAnimation.FrostIn)+t*30;
            bool solo=gale?f<78:(f<73 || (f>=145 && f<168));
            SetOpponentVisible(!solo);
            mist.SetFloat(Age,t);
            if(gale) DrawGale(t,f,a,b,motion); else DrawFrost(t,f,a,b);
        }

        void DrawGale(float t,float f,Transform[] a,Transform[] b,DuelSkillAnimation motion)
        {
            Vector3 hip=a[0].position-origin;
            Vector3 legA=a[14].position-origin,legB=a[18].position-origin;
            Vector3 side=camera.transform.right, up=camera.transform.up, depth=camera.transform.forward;
            float opening=Gate(28,32,48,54,f);
            for(int i=0;i<3;i++)
            {
                float phase=t*(i==1?-5.3f:6.2f)+i*2.12f;
                Silk(hip,side,up,depth,.67f+i*.14f,phase,4.2f,.43f,.055f, i==1?Ivory:Sun,opening*.90f);
            }
            float wind=Mathf.Max(Gate(29,34,48,55,f),Mathf.Max(Gate(82,87,139,144,f),Gate(153,159,193,201,f)));
            HoldTrail(t,legA,legB,wind*(f>174?.65f:.40f),Color.Lerp(Sun,Ivory,.44f));
            FloorBurst(13,t,(54-DuelSkillAnimation.GaleIn)/30f,a[7].position-origin,.31f,false);
            for(int i=0;i<DuelSkillAnimation.GaleStrikes.Length;i++)
            {
                var stroke=DuelSkillAnimation.GaleStrikes[i];
                float at=(stroke.frame-DuelSkillAnimation.GaleIn)/30f;
                float seconds=i==12?.40f:i==9?.26f:.145f;
                Vector3 site=motion.GaleStrikeTarget(stroke)-origin;
                ImpactAtSite(i,t,at,site,seconds,stroke.strength*(i==12?.85f:.92f),(stroke.left?-1:1)*(19+i*1.7f));
                float u=(t-at)/seconds;
                if(u<0 || u>1 || (i!=9 && i!=12))continue;
                for(int j=0;j<16;j++)
                {
                    float k=Noise(j+37);
                    Vector3 vector=(facing*(i==12?1.20f:.37f)+up*(i==9?.85f:.09f)+side*(k-.5f)*1.2f+up*(Noise(j+81)-.5f)*1.37f).normalized;
                    Vector3 end=eventSites[i]+vector*(.12f+u*(.75f+k*.91f));
                    Stroke(end-vector*(.19f+.38f*k)*(1-u),end,.021f+.024f*(1-u),Tint(j%3==0?Ivory:Amber,(1-u)*.92f));
                }
            }
            FloorBurst(14,t,(219-DuelSkillAnimation.GaleIn)/30f,b[0].position-origin,.63f,false);
        }

        void DrawFrost(float t,float f,Transform[] a,Transform[] b)
        {
            Vector3 head=a[4].position-origin,right=a[10].position-origin, rival=b[2].position-origin;
            Vector3 pair=(a[0].position+b[0].position)*.5f-origin;
            Vector3 x=camera.transform.right,y=camera.transform.up,z=camera.transform.forward;
            float opening=Gate(38,46,68,73,f);
            Vector3 halo=Vector3.Lerp(head,a[7].position-origin,Ramp(49,59,f)*.49f)+z*.19f;
            for(int i=0;i<3;i++)
                Silk(halo,x,y,z,.47f+i*.12f,t*(i==1?-6:5.4f)+i*1.92f,4.7f,.16f,.056f,
                    i==1?Ivory:Sun,opening*.99f);
            float pull=Gate(85,89,97,103,f);
            Vector3 grab=Vector3.Lerp(right,rival,.53f);
            for(int i=0;i<3;i++)
                Silk(grab,x,y,z,.34f+i*.115f,-t*12+i*1.82f,5.04f,.47f,.08f,
                    i==1?Ivory:Vermilion,pull);
            ImpactAtSite(0,t,(89-DuelSkillAnimation.FrostIn)/30f,grab,.19f,.86f,11);
            ImpactAtSite(1,t,(121-DuelSkillAnimation.FrostIn)/30f,b[4].position-origin,.26f,1.31f,-28);
            FloorBurst(2,t,(121-DuelSkillAnimation.FrostIn)/30f,b[4].position-origin,.74f,false);
            ImpactAtSite(3,t,(139-DuelSkillAnimation.FrostIn)/30f,b[1].position-origin,.24f,1.32f,34);
            float descent=Gate(222,230,245,250,f);
            for(int i=0;i<3;i++)
            {
                Vector3 h=(x*.87f+z*(i==0?.40f:-.34f)).normalized;
                Vector3 v=(y*.72f+z*.64f).normalized;
                Silk(pair,h,v,y,.58f+i*.17f,t*5.9f+i*2.1f,5.21f,1.41f+i*.16f,.045f,
                    i==1?Ivory:Pearl,descent*(.65f+.10f*i));
            }
            HoldTrail(t,b[14].position-origin,b[18].position-origin,descent*.66f,Pearl);
            Vector3 floorContact=b[0].position-origin;
            floorContact.y=.085f;
            ImpactAtSite(4,t,DuelSkillAnimation.FrostHit,floorContact,.21f,1.02f,18);
            float fall=t-DuelSkillAnimation.FrostHit;
            if(fall>=0 && fall<.57f)
            {
                Vector3 site=Site(5,floorContact);
                for(int i=0;i<19;i++)
                {
                    float n=Noise(i+252);
                    Vector3 axis=Polar(2.39996f*i);
                    Vector3 pos=site+axis*(.07f+(.65f+2*n)*fall)+Vector3.up*Mathf.Max(-.055f,fall*(.77f+n*1.66f)-4.8f*fall*fall);
                    float size=(.022f+n*.035f)*(1-Ramp(.35f,.57f,fall));
                    Stone(fragments,pos,Vector3.one*size,Quaternion.Euler(i*19,fall*290,i*37+fall*187),Slate,i);
                    if(i%3!=0)continue;
                    Vector3 puff=site+axis*(.18f+fall*1.36f);
                    Billboard(haze,puff,.29f+fall*.53f,.09f+fall*.11f,Tint(Silver,.29f*(1-Ramp(.08f,.46f,fall))));
                }
            }
        }

    }
}
