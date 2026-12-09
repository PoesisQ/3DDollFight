using UnityEngine;
using Finish = DollFight.ArenaMesh.Finish;

namespace DollFight
{
    sealed partial class DuelArenaScenery
    {
        static Vector3 ArcPoint(float radius,float angle,float y) => P(radius*Mathf.Cos(angle),y,radius*Mathf.Sin(angle));
        static void Cable(ArenaMesh g,Vector3 a,Vector3 b,float sag,float wire,Color color)
        {
            Vector3 prev=a;
            for(int i=1;i<=12;i++)
            {
                float u=i/12f;Vector3 next=Vector3.Lerp(a,b,u)+Vector3.down*(4*u*(1-u)*sag);
                g.Tube(prev,next,wire,wire,color,Finish.Iron,6);prev=next;
            }
        }
        static void Pennants(ArenaMesh g,Vector3 a,Vector3 b,float sag,int count,bool longFlags)
        {
            Cable(g,a,b,sag,.011f,Iron);
            Color[] dyes={C(159,52,38),C(208,169,92),C(59,111,131),C(194,188,157),C(68,125,108)};
            for(int i=0;i<count;i++)
            {
                float u=(i+.52f)/count;
                Vector3 p=Vector3.Lerp(a,b,u)-Vector3.up*(4*u*(1-u)*sag);
                Vector3 across=(b-a).normalized*((b-a).magnitude/count*.34f);
                float length=(longFlags?.54f:.24f)*(.82f+.46f*Hash(130+i));
                Vector3 hem=P(.075f,-length,.11f);
                for(int fold=0;fold<7;fold++)
                {
                    Vector3 Cloth(int k,float drop)
                    {
                        float u=k/7f;
                        return p+across*((2*u-1)*(1-.12f*drop))+hem*drop+
                            P(0,-.032f*Mathf.Sin(4*u+i)*drop,.061f*Mathf.Sin(2.7f*Mathf.PI*u+.85f*i)*(.24f+.76f*drop));
                    }
                    for(int v=0;v<2;v++)
                    {
                        float upper=v*.5f,lower=(v+1)*.5f;
                        g.Quad(Cloth(fold,upper),Cloth(fold+1,upper),Cloth(fold+1,lower),Cloth(fold,lower),
                            dyes[i%dyes.Length],Finish.Cloth,upper,upper,lower,lower);
                    }
                }
            }
        }

        static void Port(ArenaMesh g)
        {
            Color dark=C(41,52,61),ochre=C(198,145,68);
            g.Box(P(0,-.27f,-.15f),P(13,.50f,7.40f),dark,Finish.Iron);
            for(int x=-4;x<=4;x++) for(int z=-3;z<=2;z++)
            {
                float xx=x*1.5f+(z%2)*.13f, zz=z*1.19f+.35f;
                g.Box(P(xx,-.04f,zz),P(1.494f,.08f,1.182f),Patina(C(88,94,103),x*23+z+112,.10f),Finish.Deck);
                for(int corner=0;corner<4;corner++)
                {
                    Vector3 bolt=P(xx+((corner&1)==0?-.69f:.69f),.002f,zz+(corner<2?-.52f:.52f));
                    g.Tube(bolt,bolt+Vector3.up*.004f,.022f,.019f,C(66,69,70),Finish.Iron,6);
                }
            }
            foreach(int side in new[]{-1,1})
            {
                float x=side*2.38f;
                g.Box(P(x,.003f,.11f),P(.028f,.004f,4.1f),ochre,Finish.Enamel);
                for(int j=0;j<13;j++)
                    g.Box(P(x+side*.16f,.004f,-1.8f+j*.31f),P(.17f,.005f,.045f),j%3==0?C(207,189,143):ochre,Finish.Enamel,Quaternion.Euler(0,side*28,0));
            }
            // An inlaid two-digit berth stencil reads from the approach to the quay.
            Vector3 mark=P(-1.93f,.009f,-.57f);
            Vector3 Arm(float x,float z)=>mark+P(x,0,z);
            foreach(var edge in new[]{new Vector4(0,0,.21f,0),new Vector4(.21f,0,.21f,.34f),new Vector4(.21f,.34f,0,.34f),new Vector4(0,.34f,0,0),
                new Vector4(.29f,.34f,.51f,.34f),new Vector4(.51f,.34f,.37f,0)})
                g.Bar(Arm(edge.x,edge.y),Arm(edge.z,edge.w),.025f,.006f,C(174,166,134),Finish.Enamel);
            // Recessed drain across the quay; zinc teeth and cast-iron bollards break the silhouette.
            g.Box(P(0,.004f,1.73f),P(11.8f,.009f,.19f),dark,Finish.Iron);
            for(int i=-44;i<=44;i++) g.Bar(P(i*.131f,.013f,1.65f),P(i*.131f+.021f,.013f,1.81f),.027f,.025f,Steel,Finish.Iron);
            for(int i=-3;i<=3;i++)
            {
                float x=i*2.06f;
                var p=P(x,0,2.80f);
                g.Lathe(p,new[]{new Vector2(.155f,.005f),new Vector2(.16f,.08f),new Vector2(.092f,.10f),new Vector2(.085f,.26f),new Vector2(.145f,.28f),new Vector2(.148f,.34f),new Vector2(0,.35f)},Iron,Finish.Iron);
                if(i<3)Cable(g,p+P(0,.28f,0),p+P(2.06f,.28f,0),.16f,.022f,Brass);
            }
            for(int bank=0;bank<2;bank++)
            {
                int side=bank==0?-1:1;
                Vector3 basePost=P(side*3.92f,0,3.05f),top=basePost+Vector3.up*2.52f;
                g.Tube(basePost,top,.061f,.036f,Steel,Finish.Iron);
                Vector3 hood=top+P(-side*.36f,-.02f,0);
                g.Tube(top,hood,.038f,.038f,Steel,Finish.Iron);
                g.Box(hood-Vector3.up*.07f,P(.43f,.14f,.25f),Iron,Finish.Iron);
                g.Box(hood-Vector3.up*.15f,P(.37f,.025f,.19f),C(255,207,128),Finish.Lamp);
            }

        }

        static void Pillar(ArenaMesh g,Vector3 p,float height,float r)
        {
            g.Lathe(p,new[]{new Vector2(r*1.6f,0),new Vector2(r*1.62f,.12f),new Vector2(r*1.23f,.20f),
                new Vector2(r*1.13f,.33f),new Vector2(r*.92f,.41f),new Vector2(r*.79f,height-.33f),
                new Vector2(r*1.17f,height-.24f),new Vector2(r*1.55f,height-.11f),new Vector2(r*1.57f,height)},Limestone,Finish.Stone,16);
            for(int i=0;i<8;i++)
            {
                Vector3 radial=ArcPoint(r*.84f,i*Mathf.PI*.25f,0);
                g.Tube(p+radial+Vector3.up*.36f,p+radial*.86f+Vector3.up*(height-.27f),r*.27f,r*.22f,C(166,145,121),Finish.Stone,8);
            }
        }

        // A pointed two-centre arch made of individual tapered voussoirs, with a second moulding in front.
        static void Arch(ArenaMesh g,Vector3 p,float span,float shoulder,float rise,float band)
        {
            for(int sign=-1;sign<=1;sign+=2)
            {
                Vector3 prev=p+P(sign*span,shoulder,0);
                for(int i=1;i<=12;i++)
                {
                    float u=i/12f;
                    Vector3 next=p+P(sign*span*(1-u*u),shoulder+rise*(1.48f*u-.48f*u*u),0);
                    Vector3 delta=next-prev;var color=Patina(Limestone,71*i+sign);
                    g.Bar(prev+delta*.013f,next-delta*.013f,band,.42f,color,Finish.Stone);
                    g.Bar(prev+P(0,.018f,-.234f),next+P(0,.018f,-.234f),band*.29f,.053f,Brass*.78f,Finish.Brass);
                    prev=next;
                }
            }
        }

        static void Candles(ArenaMesh g,Vector3 p,int stems)
        {
            g.Lathe(p,new[]{new Vector2(.25f,0),new Vector2(.26f,.08f),new Vector2(.14f,.16f),new Vector2(.08f,.25f),
                new Vector2(.048f,.88f),new Vector2(.12f,.96f),new Vector2(.105f,1.02f)},Brass,Finish.Brass,14);
            for(int i=0;i<stems;i++)
            {
                float angle=2*Mathf.PI*i/stems;Vector3 off=ArcPoint(.255f,angle,0);
                Vector3 wick=p+off+Vector3.up*(1.03f+.11f*Hash(i+33));
                g.Tube(p+Vector3.up*.76f,wick-Vector3.up*.09f,.028f,.016f,Brass,Finish.Brass,6);
                g.Tube(wick-Vector3.up*.11f,wick+Vector3.up*.05f,.050f,.046f,C(223,190,141),Finish.Stone,8);
                g.Tube(wick+Vector3.up*.055f,wick+Vector3.up*.17f,.033f,.002f,C(255,187,70),Finish.Lamp,8);
            }
        }

        static void Belfry(ArenaMesh g,bool scan)
        {
            // A continuous foundation intersects the 28 m horizon shell in every direction.
            // The centre of the scan has its own paving. Keep mortar underneath it.
            const float radiusFloor=29.35f;
            for(int i=0;i<96;i++)
            {
                float a=i*Mathf.PI/48,b=(i+1)*Mathf.PI/48;
                g.Triangle(P(0,-.038f,0),ArcPoint(radiusFloor,b,-.038f),ArcPoint(radiusFloor,a,-.038f),C(69,62,64),Finish.Stone);
            }
            for(int z=-7;z<=29;z++)for(int x=-12;x<=12;x++)
            {
                float xx=x*1.43f+((z&1)==1?.715f:0),zz=z*1.03f;
                if(scan && Mathf.Abs(xx)<2.3f && Mathf.Abs(zz)<2.45f)continue;
                g.Box(P(xx,-.040f,zz),P(1.422f,.08f,1.022f),Patina(C(128,110,106),x*43+z+352,.13f),Finish.Marble);
            }
            foreach(float x in new[]{-3.77f,3.77f})
                g.Box(P(x,.002f,15.2f),P(.048f,.004f,27.98f),C(147,124,90),Finish.Brass);
            if(!scan)
            {
                foreach(float radius in new[]{1.57f,1.65f,2.05f})
                    g.Ring(P(0,.006f,0),Vector3.right,Vector3.forward,radius,.010f,Brass,Finish.Brass,80);
                for(int i=0;i<16;i++)
                {
                    float a=i*Mathf.PI/8;g.Bar(ArcPoint(1.67f,a,.008f),ArcPoint(i%2==0?1.97f:1.82f,a,.008f),.019f,.013f,Brass,Finish.Brass);
                }
            }
            for(int aisle=0;aisle<3;aisle++)
            {
                float z=3.7f+aisle*2.70f,side=2.95f+aisle*.20f;
                foreach(int sign in new[]{-1,1})
                {
                    Pillar(g,P(sign*side,0,z),2.38f,.21f);
                    if(aisle<2)
                    {
                        Vector3 top=P(sign*side,2.23f,z+.45f);
                        g.Bar(top+P(0,.08f,-.45f),top,.096f,.087f,Brass,Finish.Brass);
                        g.Bar(top+P(0,-.28f,-.45f),top,.053f,.055f,Brass,Finish.Brass);
                        g.Bar(top-Vector3.right*.50f,top+Vector3.right*.50f,.062f,.08f,Brass,Finish.Brass);
                        g.Quad(top+P(-.37f,0,0),top+P(.37f,0,0),top+P(.34f,-1.31f,.07f),top+P(-.35f,-1.52f,.09f),Wine,Finish.Cloth,0,0,.26f,.34f);
                        g.Bar(top+P(-.25f,-.31f,-.014f),top+P(.25f,-.31f,-.014f),.03f,.017f,Brass,Finish.Brass);
                    }
                }
                Arch(g,P(0,0,z),side,2.38f,2.03f,.27f);
            }
            foreach(int sign in new[]{-1,1})
            {
                Candles(g,P(sign*3.13f,0,1.58f),5);
                Candles(g,P(sign*3.42f,0,5.55f),7);
                for(int j=0;j<4;j++)g.Box(P(sign*4.35f,.12f+j*.105f,3.45f+j*.41f),P(2.75f,.24f+j*.21f,.43f),Patina(Limestone,j+27),Finish.Stone);
            }
            // Recessed rose window with a real brass mullion cage.
            Vector3 rose=P(0,2.67f,10.25f);
            g.Tube(rose+P(0,0,.10f),rose+P(0,0,.15f),.82f,0,C(43,43,56),Finish.Iron,48);
            Color[] glass={C(151,55,34),C(70,86,124),C(157,104,47),C(103,50,63),C(68,109,113)};
            for(int band=0;band<3;band++)
                for(int petal=0;petal<16;petal++)
                {
                    float a=petal*Mathf.PI/8+.023f,b=(petal+1)*Mathf.PI/8-.023f;
                    float min=.05f+.245f*band,max=min+.23f;
                    Vector3 Glass(float angle,float r)=>rose+P(r*Mathf.Cos(angle),r*Mathf.Sin(angle),.054f);
                    g.Quad(Glass(a,min),Glass(a,max),Glass(b,max),Glass(b,min),glass[(petal+band*2)%glass.Length],Finish.Lamp);
                }
            g.Ring(rose,Vector3.right,Vector3.up,.84f,.064f,Limestone,Finish.Stone,48);
            g.Ring(rose,Vector3.right,Vector3.up,.56f,.019f,Brass,Finish.Brass);
            for(int i=0;i<8;i++)
            {
                float a=i*Mathf.PI/4;Vector3 radial=P(Mathf.Cos(a),Mathf.Sin(a),0);
                g.Ring(rose+radial*.43f,Vector3.right,Vector3.up,.27f,.023f,Brass,Finish.Brass,20);
            }
        }

        void Summit(ArenaMesh g,bool scan)
        {
            if(!scan)
            {
                // A carved round rim. The edge in X coincides with the ring-out rule.
                const int sides=40;float radius=LiveArena.HalfWidth;
                for(int i=0;i<sides;i++)
                {
                    float a=i*Mathf.PI*2/sides,b=(i+1)*Mathf.PI*2/sides;
                    Vector3 pos(float angle,float factor,float y)=>P(radius*Mathf.Cos(angle)*factor,y,1.77f*Mathf.Sin(angle)*factor);
                    Color top=Patina(C(103,110,112),61+i,.07f);
                    g.Triangle(pos(a,0,-.001f),pos(b,.72f,-.001f),pos(a,.72f,-.001f),top,Finish.Slate);
                    g.Quad(pos(a,.72f,-.001f),pos(b,.72f,-.001f),pos(b,.994f,-.001f),pos(a,.994f,-.001f),top,Finish.Slate);
                    g.Quad(pos(a,1,-.024f),pos(a,.994f,0),pos(b,.994f,0),pos(b,1,-.024f),Brass,Finish.Brass);
                    g.Quad(pos(a,.97f,-.31f),pos(a,1,-.024f),pos(b,1,-.024f),pos(b,.97f,-.31f),Patina(Basalt,i),Finish.Stone);
                    g.Quad(pos(a,.78f,-.78f-.28f*Hash(i)),pos(a,.97f,-.31f),pos(b,.97f,-.31f),pos(b,.78f,-.78f-.28f*Hash((i+1)%sides)),C(74,77,81),Finish.Slate);
                }
                foreach(float radiusDial in new[]{.42f,1.09f,1.18f,1.53f})
                    g.Ring(P(0,.004f,0),Vector3.right,Vector3.forward,radiusDial,.011f,Brass,Finish.Brass,72);
                for(int i=0;i<32;i++)
                {
                    float a=i*Mathf.PI/16;
                    g.Bar(ArcPoint(1.20f,a,.008f),ArcPoint(i%4==0?1.47f:1.31f,a,.008f),i%4==0?.025f:.012f,.013f,Brass,Finish.Brass);
                }
            }
            for(int i=0;i<2;i++)
            {
                Vector3 p=i==0?P(-5.39f,-.049f,6.03f):P(4.02f,.195f,5.04f);
                float h=i==0?2.68f:3.00f;
                g.Lathe(p,new[]{new Vector2(.21f,0),new Vector2(.22f,.14f),new Vector2(.13f,.20f),new Vector2(.09f,h-.22f),
                    new Vector2(.15f,h-.17f),new Vector2(.10f,h-.08f),new Vector2(.023f,h+.13f)},C(110,103,79),Finish.Brass,12);
            }
            Pennants(g,P(-5.39f,2.481f,6.03f),P(4.02f,3.055f,5.04f),.54f,23,true);
        }
    }
}
