using UnityEngine;

namespace DollFight
{
    sealed partial class DuelUltimateStage
    {
        struct StrikeTrailSample
        {
            public float time;
            public Vector3 left, right, shin, toe;
        }

        readonly StrikeTrailSample[] strikeTrail = new StrikeTrailSample[40];
        int trailHead, trailLength;

        void DrawQuakeContacts(float time, DuelSkillAnimation motion, Transform[] actor)
        {
            if (time < 4.25f || time > DuelSkillAnimation.HeelPlant+1.15f) return;
            var sample = new StrikeTrailSample {
                time = time, left = motion.StrikeFist(true)-origin, right = motion.StrikeFist(false)-origin,
                shin = Vector3.Lerp(actor[17].position, actor[16].position,.26f)-origin,
                toe = actor[18].position-origin
            };
            int capacity = strikeTrail.Length;
            int last = (trailHead+capacity-1)%capacity;
            if (trailLength==0 || time-strikeTrail[last].time >= 1f/144f)
            {
                strikeTrail[trailHead]=sample;
                trailHead=(trailHead+1)%capacity;
                trailLength=Mathf.Min(trailLength+1,capacity);
            }

            bool punching = time<5.77f;
            bool swinging = time>=5.92f && time<=DuelSkillAnimation.HeelPlant+.032f;
            for (int i=1; i<trailLength && (punching || swinging); i++)
            {
                int j=(trailHead+capacity-i)%capacity;
                StrikeTrailSample newer=strikeTrail[j], older=strikeTrail[(j+capacity-1)%capacity];
                float life=punching ? .063f : time>6.72f ? .133f : .24f;
                float fade=1-(time-older.time)/life;
                if (fade<=0 || newer.time-older.time>.065f) break;
                float dt=Mathf.Max(.001f,newer.time-older.time);
                if (punching)
                {
                    DrawKnuckleTrail(older.left,newer.left,dt,fade);
                    DrawKnuckleTrail(older.right,newer.right,dt,fade);
                }
                else
                {
                    // Trace the actual shoe and lower shin. There is no ribbon when
                    // the kick holds its apex, and no completed circle at the hip.
                    float speed=(newer.toe-older.toe).magnitude/dt;
                    float strength=Mathf.InverseLerp(.65f,3.8f,speed)*fade*(1-Ramp(DuelSkillAnimation.HeelPlant-.014f,DuelSkillAnimation.HeelPlant+.025f,time));
                    if(strength<=.015f) continue;
                    bool falling=time>6.69f;
                    Color hue=falling ? new Color(1,.85f,.60f) : new Color(.77f,.87f,1);
                    haze.Quad(older.shin,older.toe,newer.toe,newer.shin,Tint(hue,strength*.86f),18);
                    Stroke(Vector3.Lerp(older.shin,older.toe,.72f),Vector3.Lerp(newer.shin,newer.toe,.72f),.017f*fade,Tint(hue,.46f*strength));
                    Stroke(older.toe,newer.toe,.035f*fade,Tint(Ivory,.80f*strength));
                }
            }
            for (int i=0;i<DuelSkillAnimation.QuakePunches.Length;i++)
            {
                var beat=DuelSkillAnimation.QuakePunches[i];
                float age=time-beat.Time;
                if (age>=-.00001f && age<.25f)
                    DrawPunchSpark(i,Mathf.Max(0,age),motion.StrikeTarget(i)-origin,beat);
            }
            float landed=time-DuelSkillAnimation.HeelPlant;
            if(landed>=-.00001f) DrawHeelMark(Mathf.Max(0,landed),motion.StampLanding-origin);
        }

        void DrawKnuckleTrail(Vector3 from,Vector3 to,float dt,float fade)
        {
            float speed=Vector3.Dot(to-from,facing)/dt;
            if(speed<=.8f) return;
            float intensity=Mathf.InverseLerp(.8f,4.4f,speed)*fade;
            Stroke(from,to,.058f*fade,Tint(new Color(1,.70f,.36f),intensity*.68f));
            Stroke(from,to,.018f*fade,Tint(Ivory,intensity));
        }

        void DrawPunchSpark(int i,float age,Vector3 contact,DuelSkillAnimation.QuakeStrike beat)
        {
            Vector3 point=Site(7+i,contact)-camera.transform.forward*.095f;
            float strength=beat.Strength;
            float flash=1-Ramp(.015f,.098f,age);
            if(flash>0)
            {
                float size=(.83f+.54f*Ramp(0,.028f,age))*strength;
                Vector3 bounce=point-camera.transform.forward*.82f+Vector3.up*.15f;
                rim.transform.localPosition=Vector3.Lerp(rim.transform.localPosition,bounce,.36f);
                rim.intensity+=.32f*flash*strength;
                Quaternion turn=Quaternion.AngleAxis((i*47+13)%167-80,camera.transform.forward);
                Vector3 x=turn*camera.transform.right*size*.85f;
                Vector3 y=turn*camera.transform.up*size*.72f;
                haze.Quad(point-x-y,point+x-y,point+x+y,point-x+y,Tint(Color.white,flash),10);
                lightStreaks.Quad(point-x-y,point+x-y,point+x+y,point-x+y,Tint(Amber,flash*.40f),10);
                Billboard(lightStreaks,point,size*.59f,size*.42f,Tint(Ivory,.92f*flash));
            }
            Vector3 cameraRight=camera.transform.right, up=camera.transform.up;
            float sign=beat.Left ? 1 : -1;
            for(int k=0;k<15;k++)
            {
                float seed=Noise(51*i+7*k+31);
                float duration=.095f+seed*.14f;
                if(age>duration) continue;
                float u=age/duration;
                float angle=(k*2.39996f+i*.73f);
                Vector3 outwards=(cameraRight*Mathf.Cos(angle)+up*Mathf.Sin(angle)*.84f
                    +facing*(.53f+seed*.43f)+up*(sign*.25f)+camera.transform.forward*(seed-.51f)*.52f).normalized;
                float radius=(.075f+(1-(1-u)*(1-u))*(.51f+seed*.56f))*strength;
                Vector3 end=point+outwards*radius-Vector3.up*(age*age*1.6f);
                float tail=(.085f+.24f*seed)*(1-u)*strength;
                Vector3 start=end-outwards*tail;
                Stroke(start,end,(.017f+.025f*seed)*(1-u),Tint(Color.Lerp(Amber,Ivory,seed*.77f),1-u));
                if(k%4==0) Billboard(lightStreaks,end,.018f,.022f,Tint(Ivory,1-u));
            }
        }

        void DrawHeelMark(float age,Vector3 site)
        {
            site.y=.015f;
            Vector3 center=Site(4,site);
            float remain=1-Ramp(.75f,1.14f,age);
            Vector3 x=Vector3.Cross(Vector3.up,facing)*.34f, z=facing*.40f;
            haze.Quad(center-x-z,center+x-z,center+x+z,center-x+z,Tint(new Color(.13f,.085f,.060f),remain*.93f),14);
            for(int i=0;i<23;i++)
            {
                float n=Noise(297+i),a=i*2.39996f;
                Vector3 along=Polar(a),cross=Polar(a+1.5708f);
                Vector3 fleck=center+along*(.025f+.24f*Mathf.Sqrt(n))+Vector3.up*(.003f+n*.002f);
                float length=(.009f+.017f*Noise(211+i))*remain;
                fragments.Triangle(fleck-along*length,fleck+along*length, fleck+cross*(length*.68f),
                    Color.Lerp(new Color(.12f,.10f,.08f),new Color(.37f,.29f,.22f),n));
            }
            for(int i=0;i<9;i++)
            {
                float a=i*2.39996f, n=Noise(136+i);
                Vector3 radial=Polar(a), lateral=Polar(a+1.5708f);
                Vector3 start=center+radial*.072f, bend=start+radial*(.07f+.05f*n)+lateral*.018f;
                Vector3 end=bend+radial*(.05f+.074f*n)-lateral*.025f;
                Vector3 width=lateral*.0037f*remain;
                Color crevice=new Color(.11f,.076f,.053f);
                fragments.Quad(start-width,start+width,bend+width*.53f,bend-width*.53f,crevice);
                fragments.Quad(bend-width*.53f,bend+width*.53f,end,end,crevice);
            }
            for(int i=0;i<16;i++)
            {
                float n=Noise(337+i*3), angle=i*2.39996f+.17f;
                Vector3 dir=Polar(angle);
                float life=.31f+n*.34f;
                if(age>=life) continue;
                float u=age/life;
                Vector3 puff=center+dir*(.07f+(.17f+.42f*n)*(1-(1-u)*(1-u)));
                bool vertical=i%5==1;
                puff.y+=.024f+(.10f+.17f*n+(vertical?.10f:0))*Mathf.Sin(u*Mathf.PI*.74f);
                float width=(.12f+.34f*u)*(.79f+n*.47f);
                float alpha=(1-u)*(.63f+.31f*n);
                Color dust=Color.Lerp(new Color(.32f,.28f,.23f),new Color(.77f,.72f,.65f),.20f+.58f*n);
                haze.SoftPuff(puff,camera.transform.right*(width*(vertical?.34f:.60f)),camera.transform.up*(width*(vertical?.62f:.29f+.15f*n)),Tint(dust,alpha));
                if(i%2!=0 || age>.36f) continue;
                float height=Mathf.Max(.004f,(1.1f+n*.84f)*age-5.9f*age*age);
                Vector3 chip=center+dir*(.07f+age*(.40f+n*.84f))+Vector3.up*height;
                float size=(.006f+n*.010f)*(1-Ramp(.24f,.36f,age));
                Stone(fragments,chip,new Vector3(size*1.45f,size*.32f,size*.82f),Quaternion.Euler(90*n+age*300,75*i,age*180),Sienna*.78f,i+44);
            }
        }
    }
}

