using UnityEngine;

namespace DollFight
{
    sealed partial class DuelSkillAnimation
    {
        // Reference windows [43,389) and [29,318), both at 30 fps.
        internal const float QuakeEnd=346f/30f, SwingEnd=289f/30f;
        internal const float QuakeImpact=264f/30f, SwingImpact=240f/30f;
        internal const float PalmCharge=2.17f, PalmBody=106f/30f, HeelPlant=StampContact;
        internal const float SwingSlam=3.40f, SwingRelease=7.29f;

        readonly DuelPerformanceRig[] performers = new DuelPerformanceRig[2];
        static RecordedArmDirections quakeReference, swingReference;
        RecordedArmDirections reference;
        float mirror;
        Vector3 stageRight, carryCameraAxis;

        void PreparePerformance(HumanoidReplay[] actors)
        {
            reference=GaleCut || FrostCut ? null : StoneThrow ? (swingReference ??= new RecordedArmDirections("swing")) :
                (quakeReference ??= new RecordedArmDirections("quake"));
            mirror=Vector3.Dot(Vector3.Cross(Vector3.up,direction),cameraSide)>=0 ? 1 : -1;
            stageRight=Vector3.Cross(Vector3.up,direction)*mirror;
            carryCameraAxis=Vector3.zero;
            for(int player=0;player<2;player++)
            {
                var rig=new DuelPerformanceRig(actors[player],GaleCut || FrostCut);
                performers[player]=rig;
                Vector3 hip=poses[player].Origin;
                hip.y=rig.Floor+rig.HipHeight;
                rig.Frame(hip,player==Attacker?direction:-direction,Vector3.zero,Vector3.zero,Vector3.zero);
            }
        }

        readonly struct Mark
        {
            public readonly float t;
            public readonly Vector3 v;
            public Mark(float time,Vector3 value){t=time;v=value;}
        }

        sealed class Path
        {
            readonly AnimationCurve[] channels={new AnimationCurve(),new AnimationCurve(),new AnimationCurve()};
            public Path(params Mark[] keys)
            {
                for(int i=0;i<keys.Length;i++)for(int axis=0;axis<3;axis++)
                {
                    float speed=0;
                    if(i>0 && i+1<keys.Length)
                    {
                        float before=(keys[i].v[axis]-keys[i-1].v[axis])/(keys[i].t-keys[i-1].t);
                        float after=(keys[i+1].v[axis]-keys[i].v[axis])/(keys[i+1].t-keys[i].t);
                        if(before*after>0) speed=2*before*after/(before+after);
                    }
                    channels[axis].AddKey(new Keyframe(keys[i].t,keys[i].v[axis],speed,speed));
                }
            }
            public Vector3 At(float t)=>new Vector3(channels[0].Evaluate(t),channels[1].Evaluate(t),channels[2].Evaluate(t));
        }

        static Vector3 V(float x,float y,float z)=>new Vector3(x,y,z);
        static Mark K(float t,float x,float y,float z)=>new Mark(t,V(x,y,z));
        // Travel is downstage distance, hip elevation, lateral offset. Torso angles are continuous.
        static readonly Path QuakeTravel=new Path(K(0,-.92f,-.09f,0),K(.42f,-.94f,.04f,.02f),
            K(1.18f,-.95f,-.14f,.05f),K(1.67f,-1.04f,-.31f,.01f),K(1.98f,-.72f,-.35f,.03f),
            K(PalmCharge,-.18f,-.29f,.06f),K(2.69f,-.11f,-.24f,.06f),K(3.36f,-.23f,-.30f,.09f),
            K(PalmBody,-.08f,-.08f,.06f),K(4.04f,-.19f,-.18f,.08f),K(4.67f,-.32f,-.16f,.06f),
            K(4.93f,-.05f,-.105f,.03f),K(5.63f,.04f,-.19f,-.03f),K(6.05f,.13f,-.16f,-.06f),
            K(6.40f,.20f,.05f,-.08f),K(6.76f,.19f,.07f,-.08f),K(HeelPlant,.26f,-.28f,-.04f),
            K(7.37f,.30f,-.20f,-.07f),K(7.91f,.36f,-.11f,-.09f),K(8.39f,.39f,-.15f,-.12f),
            K(8.59f,.24f,.42f,-.03f),K(8.74f,.14f,.63f,.06f),K(8.92f,.04f,.50f,.08f),
            K(9.35f,-.05f,.72f,.04f),K(9.72f,0,-.23f,0),K(10.18f,0,-.09f,0),K(QuakeEnd,0,-.04f,0));
        static readonly Path QuakeTurn=new Path(K(0,11,62,-4),K(.46f,-8,70,-7),K(1.0f,4,45,2),K(1.57f,22,30,-11),
            K(2.10f,30,7,-4),K(2.74f,20,-5,3),K(3.34f,27,9,6),K(3.61f,14,43,-11),
            K(4.13f,11,64,-3),K(4.72f,9,57,7),K(4.98f,13,-37,-8),K(5.50f,4,-23,-3),
            K(6.07f,16,34,12),K(6.43f,-2,43,-10),K(6.85f,1,52,-8),K(7.25f,12,67,-13),
            K(8.27f,2,69,-11),K(8.52f,38,61,-14),K(8.73f,144,43,-22),K(8.98f,263,23,-14),
            K(9.34f,327,6,-9),K(9.73f,378,-5,4),K(10.31f,361,0,0),K(QuakeEnd,364,0,0));
        static readonly Path QuakeOtherTravel=new Path(K(0,.69f,0,0),K(2.10f,.67f,-.02f,0),K(2.30f,.69f,-.13f,-.04f),
            K(3.46f,.65f,-.08f,-.06f),K(3.78f,.86f,.05f,-.08f),K(4.55f,.86f,-.02f,-.07f),
            K(5.14f,1.03f,.06f,-.03f),K(5.84f,.91f,-.04f,-.16f),K(6.46f,.70f,-.08f,-.12f),
            K(6.65f,.53f,-.10f,-.08f),K(6.79f,.44f,.19f,-.10f),K(HeelPlant,.40f,.69f,-.12f),
            K(7.33f,.44f,.82f,-.12f),K(8.36f,.47f,.93f,-.18f),K(8.61f,.53f,1.02f,-.14f),
            K(QuakeImpact,.58f,-.59f,-.01f),K(9.07f,.63f,-.40f,-.04f),K(9.48f,.66f,-.65f,-.06f),
            K(10.57f,.66f,-.65f,-.06f),K(10.96f,.32f,-.37f,-.03f),K(11.38f,0,-.02f,0),K(QuakeEnd,0,0,0));
        static readonly Path QuakeOtherTurn=new Path(K(0,4,0,0),K(2.22f,23,-10,7),K(2.93f,20,-4,-1),
            K(3.61f,-28,20,-15),K(4.35f,10,-3,6),K(4.98f,-31,-17,8),K(5.60f,-12,7,4),
            K(6.32f,-9,14,7),K(6.63f,-17,22,10),K(6.79f,-47,43,25),K(HeelPlant,-77,56,37),
            K(7.42f,-81,57,39),K(8.35f,-83,66,41),K(8.62f,-143,95,122),
            K(8.80f,-92,141,175),K(9.10f,-76,155,193),K(9.49f,-91,163,180),K(10.56f,-90,163,177),
            K(10.98f,-55,83,90),K(QuakeEnd,-3,0,2));

        static readonly Path SwingTravel=new Path(K(0,-.80f,-.05f,0),K(.49f,-.86f,-.10f,-.05f),
            K(1.15f,-.71f,-.09f,-.03f),K(1.53f,-.43f,-.30f,.01f),K(1.85f,-.12f,-.12f,.03f),
            K(2.39f,.06f,.91f,.06f),K(2.92f,.14f,1.57f,.10f),K(3.16f,.12f,1.37f,.08f),
            K(SwingSlam,.10f,-.30f,.03f),K(3.72f,.09f,-.19f,.02f),K(4.18f,.08f,-.07f,.01f),
            K(4.67f,.03f,-.22f,.04f),K(5.33f,-.02f,-.16f,.02f),K(6.16f,-.09f,-.17f,-.01f),
            K(6.86f,-.14f,-.15f,-.02f),K(7.17f,-.16f,-.26f,-.02f),K(7.40f,-.12f,-.065f,.02f),
            K(7.79f,0,-.18f,0),K(8.45f,0,-.10f,0),K(SwingEnd,0,-.035f,0));
        static readonly Path SwingTurn=new Path(K(0,7,42,0),K(.51f,13,84,-8),K(1.08f,-7,24,8),K(1.59f,23,7,-7),
            K(2.23f,-12,32,8),K(2.93f,-37,57,-13),K(3.19f,-10,84,3),K(SwingSlam,26,124,8),
            K(4.10f,8,145,1),K(4.62f,18,177,5),K(5.14f,-8,287,-8),K(5.63f,-13,458,-10),
            K(6.09f,-9,646,-9),K(6.54f,-8,823,-8),K(6.93f,-5,958,-7),K(7.25f,8,1071,8),
            K(7.51f,19,1102,14),K(8.20f,3,1101,3),K(SwingEnd,1,1080,1));
        static readonly Path SwingOtherTravel=new Path(K(0,.58f,0,0),K(1.67f,.54f,-.08f,0),
            K(2.34f,.62f,1.19f,.06f),K(2.90f,.49f,2.19f,.02f),K(3.19f,.61f,1.32f,.10f),K(SwingSlam,.71f,-.29f,.10f),
            K(4.62f,.77f,-.33f,.04f),K(6.74f,1.04f,-.27f,-.04f),K(7.24f,1.08f,-.16f,-.04f),
            K(7.55f,1.13f,.86f,-.12f),K(7.78f,1.18f,1.22f,-.14f),K(SwingImpact,1.21f,-.62f,-.13f),
            K(8.28f,1.27f,-.37f,-.13f),K(8.55f,1.29f,-.63f,-.13f),K(8.98f,1.29f,-.59f,-.13f),
            K(9.33f,.65f,-.30f,-.07f),K(9.59f,0,0,0),K(SwingEnd,0,0,0));
        static readonly Path SwingOtherTurn=new Path(K(0,3,0,0),K(1.70f,22,1,-6),K(2.28f,-64,31,-11),
            K(2.91f,-135,66,8),K(SwingSlam,-177,122,1),K(4.18f,-179,146,4),K(4.69f,-134,180,2),
            K(5.06f,-88,256,0),K(6.91f,-89,936,0),K(7.27f,-90,1065,-3),K(7.68f,-159,1113,79),
            K(SwingImpact,-94,1143,166),K(8.33f,-77,1152,189),K(8.97f,-90,1151,176),K(9.33f,-50,1120,86),K(SwingEnd,-3,1080,0));

        sealed class Shape
        {
            internal readonly Vector3 left,right,front,back,chest;
            public Shape(Vector3 l,Vector3 r,Vector3 f,Vector3 b,Vector3 c){left=l;right=r;front=f;back=b;chest=c;}
        }
        static readonly Vector3 FrontFoot=V(-.16f,-.83f,.20f), BackFoot=V(.20f,-.83f,-.24f);
        static Shape S(Vector3 l,Vector3 r,Vector3 f,Vector3 b,Vector3 spine)=>new Shape(l,r,f,b,spine);
        static readonly Shape Guard=S(V(-.24f,.35f,.29f),V(.24f,.35f,.23f),FrontFoot,BackFoot,V(0,-8,0));
        static readonly Shape Overhead=S(V(-.22f,.86f,.04f),V(.24f,.89f,.08f),FrontFoot,BackFoot,V(-7,12,-4));
        static readonly Shape Cross=S(V(.09f,.51f,.30f),V(-.17f,.54f,.30f),FrontFoot,BackFoot,V(-2,-14,3));
        static readonly Shape Wide=S(V(-.52f,.32f,.06f),V(.56f,.34f,.08f),FrontFoot,BackFoot,V(4,18,-5));
        static readonly Shape Drive=S(V(-.21f,.16f,.48f),V(.25f,.12f,.41f),V(-.20f,-.52f,.37f),V(.22f,-.59f,-.41f),V(16,-13,-6));
        static readonly Shape Brace=S(V(-.18f,.28f,.55f),V(.19f,.30f,.55f),V(-.21f,-.59f,.39f),V(.23f,-.72f,-.44f),V(9,0,0));
        static readonly Shape PalmL=S(V(-.07f,.44f,.68f),V(.29f,.23f,-.10f),FrontFoot,BackFoot,V(8,29,-7));
        static readonly Shape PalmR=S(V(-.38f,.30f,-.12f),V(.04f,.52f,.67f),FrontFoot,BackFoot,V(5,-28,6));
        static readonly Shape Scoop=S(V(-.29f,.24f,.38f),V(.33f,.19f,.41f),V(-.21f,-.52f,.27f),V(.25f,-.62f,-.29f),V(15,17,9));
        static readonly Shape HighLeg=S(V(-.31f,.74f,.19f),V(.36f,.64f,.16f),V(-.23f,-.84f,.02f),V(.42f,.81f,.15f),V(1,-11,-4));
        static readonly Shape Carry=S(V(-.36f,.79f,.10f),V(.42f,.78f,.12f),V(-.23f,-.66f,.20f),V(.25f,-.64f,-.22f),V(-3,8,-5));
        static readonly Shape Leap=S(V(-.17f,.62f,.31f),V(.19f,.65f,.32f),V(-.23f,-.36f,.31f),V(.18f,-.33f,-.31f),V(-6,-9,3));
        static readonly Shape Grip=S(V(-.11f,.05f,.53f),V(.11f,.06f,.53f),V(-.28f,-.73f,.17f),V(.27f,-.71f,-.17f),V(-7,8,-3));
        static readonly Shape Release=S(V(-.49f,.41f,.24f),V(.42f,.68f,.30f),V(-.24f,-.80f,.33f),V(.25f,-.70f,-.31f),V(10,-21,8));
        static readonly Shape Tuck=S(V(-.27f,.40f,.21f),V(.31f,.56f,.18f),V(-.18f,-.27f,.34f),V(.23f,-.35f,.29f),V(10,7,-4));
        static readonly Shape HitLeft=S(V(-.42f,.52f,.21f),V(.50f,.22f,-.09f),V(-.24f,-.72f,.17f),V(.23f,-.61f,-.21f),V(2,-22,10));
        static readonly Shape HitRight=S(V(-.44f,.16f,-.13f),V(.46f,.62f,.19f),FrontFoot,BackFoot,V(-7,24,-14));
        static readonly Shape Drag=S(V(-.46f,.65f,-.12f),V(.39f,.73f,.06f),V(-.09f,-.82f,.03f),V(.09f,-.83f,.025f),V(-8,13,-5));
        static readonly Shape Down=S(V(-.55f,.20f,-.05f),V(.51f,.21f,-.02f),V(-.23f,-.78f,.21f),V(.27f,-.65f,-.13f),V(2,-6,4));

        sealed class Gestures
        {
            readonly Path[] curves=new Path[5];
            public Gestures(params (float t,Shape p)[] keys)
            {
                for(int channel=0;channel<curves.Length;channel++)
                {
                    var marks=new Mark[keys.Length];
                    for(int i=0;i<marks.Length;i++)
                    {
                        Shape p=keys[i].p;
                        Vector3 v=channel==0?p.left:channel==1?p.right:channel==2?p.front:channel==3?p.back:p.chest;
                        marks[i]=new Mark(keys[i].t,v);
                    }
                    curves[channel]=new Path(marks);
                }
            }
            public Vector3 At(int i,float t)=>curves[i].At(t);
        }
        static readonly Gestures QuakePose=new Gestures((0,Guard),(.19f,Wide),(.51f,Overhead),(.83f,Cross),(1.16f,Wide),
            (1.49f,Scoop),(1.80f,Drive),(2.19f,Brace),(3.10f,Brace),(3.39f,Scoop),(3.60f,PalmL),(3.84f,PalmL),
            (4.16f,Wide),(4.72f,Cross),(4.94f,PalmR),(5.31f,PalmR),(5.65f,Wide),(5.96f,Scoop),
            (6.39f,HighLeg),(6.75f,HighLeg),(6.94f,Carry),(8.32f,Carry),(8.56f,Leap),(8.82f,Release),(9.27f,Tuck),
            (9.75f,Drive),(10.17f,Wide),(10.62f,Guard),(QuakeEnd,Guard));
        static readonly Gestures QuakeOtherPose=new Gestures((0,Guard),(2.09f,Guard),(2.26f,Tuck),(3.41f,Tuck),
            (3.64f,HitLeft),(4.25f,Guard),(4.98f,HitRight),(5.62f,HitLeft),(6.08f,Guard),(6.48f,Guard),(6.76f,Tuck),(7.05f,Drag),
            (7.42f,Down),(8.36f,Down),(8.67f,Tuck),(8.82f,Down),(9.07f,HitRight),(9.55f,Down),(10.55f,Down),
            (11.02f,Scoop),(QuakeEnd,Guard));
        static readonly Gestures SwingPose=new Gestures((0,Guard),(.44f,Cross),(.68f,Cross),(1.12f,Wide),(1.61f,Drive),
            (1.87f,Brace),(2.53f,Leap),(3.12f,Leap),(3.44f,Scoop),(3.85f,Carry),(4.23f,Carry),(4.80f,Grip),
            (6.93f,Grip),(7.21f,Grip),(7.47f,Release),(7.91f,Release),(8.69f,Guard),(SwingEnd,Guard));
        static readonly Gestures SwingOtherPose=new Gestures((0,Guard),(1.64f,Guard),(1.91f,Tuck),(2.77f,HitLeft),
            (3.43f,Drag),(4.71f,Drag),(6.99f,Drag),(7.28f,Drag),(7.71f,Tuck),(8.04f,Down),(8.30f,HitRight),
            (8.55f,Down),(8.98f,Down),(9.34f,Scoop),(SwingEnd,Guard));

        void PoseAlternate(float t)
        {
            bool swing=StoneThrow;
            float lag=swing ? ContactHold(t,SwingSlam,.068f)+ContactHold(t,SwingRelease,.045f)
                : ContactHold(t,PalmBody,.060f)+ContactHold(t,QuakeImpact,.067f);
            var a=performers[Attacker]; var b=performers[1-Attacker];
            a.BeginSample(t); b.BeginSample(t);
            t-=lag;
            Vector3 turn=(swing?SwingTurn:QuakeTurn).At(t);
            Vector3 recoil=(swing?SwingOtherTurn:QuakeOtherTurn).At(t);
            if(swing)
            {
                recoil.y=Mathf.Lerp(recoil.y,turn.y,Window(4.15f,4.79f,7.28f,7.56f,t));
                float scuff = Window(4.90f,5.05f,5.07f,5.31f,t) + Window(5.44f,5.61f,5.63f,5.82f,t)
                    + Window(5.84f,5.99f,6.01f,6.18f,t);
                recoil.x -= scuff * 14;
                recoil.z += scuff * 6;
            }
            float aFloor=swing?1-Window(1.68f,2.00f,3.32f,3.44f,t):1-Window(8.43f,8.59f,9.58f,9.75f,t);
            float bFloor=swing?1-Window(1.64f,1.89f,7.94f,8.04f,t):1-Window(6.61f,6.82f,8.74f,8.82f,t);
            PoseBody(a,(swing?SwingTravel:QuakeTravel).At(t),turn,swing?SwingPose:QuakePose,t,true,aFloor);
            PoseBody(b,(swing?SwingOtherTravel:QuakeOtherTravel).At(t),recoil,swing?SwingOtherPose:QuakeOtherPose,t,false,bFloor);
            a.Settle(aFloor);
            b.Settle(bFloor);
            if(swing)
            {
                a.PinSupportingFoot(StonePivot(a),StonePivotWeight(t));
                SwingContact(a,b,t);
            }
            else
            {
                a.PinSupportingFoot(SupportingAnkle(a),StampStance(t));
                QuakeContact(a,b,t);
            }
            a.Fingers(); b.Fingers();
        }

        static float ContactHold(float t,float hit,float hold)
        {
            float elapsed=t-hit;
            if(elapsed<=0 || elapsed>=hold+.16f) return 0;
            return elapsed<=hold ? elapsed*.82f : hold*.82f*(1-Ease(hold,hold+.16f,elapsed));
        }

        void PoseBody(DuelPerformanceRig rig,Vector3 travel,Vector3 angle,Gestures pose,float t,bool attacking,float floor)
        {
            float breath=Mathf.Sin(3.2f*t+(attacking?0:1));
            float still=attacking?1-Mathf.Clamp01(Mathf.Abs(angle.z)/23f):.52f;
            Vector3 upper=pose.At(4,t)+V(1.3f*breath,2.3f*Mathf.Sin(2.9f*t),1.1f*breath);
            Vector3 head=V(-upper.x*.42f-3,-upper.y*.44f+3.5f*Mathf.Sin(t*2.4f),-upper.z*.35f);
            if(attacking)
            {
                if(StoneThrow)
                {
                    head += V(4, -17, -6) * Window(.06f,.41f,.65f,1.12f,t);
                    head += V(-5, 29, 8) * Window(6.12f,6.53f,6.97f,7.31f,t);
                    float coil=Window(6.64f,6.99f,7.10f,SwingRelease,t);
                    upper+=V(11,-22*mirror,-7)*coil;
                    travel.y-=.075f*coil;
                }
                else
                {
                    head += V(13, -18, -4) * Window(1.10f,1.34f,1.52f,1.86f,t);
                    head += V(-13, 14, -8) * Window(7.90f,8.12f,8.35f,8.62f,t);
                }
            }
            if (!StoneThrow) ShapeQuakeBody(t,attacking,ref travel,ref angle,ref upper,ref head);
            Vector3 hip=pairCenter+(direction*travel.x+stageRight*travel.z)*performers[Attacker].Scale;
            // The release carries each fighter toward their own mark while airborne.
            float release = StoneThrow ? SwingRelease : 8.39f;
            float landed = StoneThrow ? (attacking ? 7.79f : SwingImpact) : (attacking ? 9.72f : QuakeImpact);
            hip += LandingOffset(attacking, Ease(release, landed, t));
            hip.y=rig.Floor+rig.HipHeight+(travel.y+.009f*breath*still)*rig.Scale;
            float stamp = attacking && !StoneThrow ? StampStance(t) : 0;
            Vector3 arc = Vector3.zero;
            if (stamp > 0)
            {
                arc = StampArc.At(t);
                Vector3 balance=StampBalance.At(t);
                Vector3 load=SupportingAnkle(rig)+(StampOutward*balance.y+direction*.035f)*rig.Scale;
                load.y=rig.Floor+rig.HipHeight*balance.x;
                hip=Vector3.Lerp(hip,load,stamp);
            }
            angle.y*=mirror;
            rig.Frame(hip,attacking?direction:-direction,angle,upper,head);
            float handGrip=attacking?(StoneThrow?.75f:.22f):.32f;
            float plantCycle=attacking && StoneThrow?Window(4.56f,4.95f,6.93f,7.31f,t):0;
            float supine = attacking ? 0 : StoneThrow ? Window(7.89f,8.12f,8.92f,9.29f,t)
                : Window(8.75f,9.08f,10.57f,10.97f,t);
            for(int i=0;i<2;i++)
            {
                bool left=i==0;
                Vector3 arm=pose.At(i,t), foot=pose.At(i+2,t);
                Vector3 pole=V(left?-.91f:.91f,-.44f,-.53f);
                Vector3 trackedUpper=Vector3.zero,trackedFore=Vector3.zero; float w=0;
                if(attacking) reference.Sample(t,left,out trackedUpper,out trackedFore,out w);
                if(attacking && !StoneThrow)
                {
                    w *= 1-Mathf.Max(PunchStance(t),stamp);
                    float overhead = Window(5.75f,6.10f,6.77f,7.01f,t);
                    arm = Vector3.Lerp(arm,left ? V(-.13f,1f,-.06f) : V(.48f,.20f,.30f),overhead);
                    if(left) pole=Vector3.Slerp(pole,V(-.99f,.52f,-.30f),overhead);
                }
                if(!attacking && !StoneThrow)
                {
                    float flurry=PunchStance(t);
                    if(flurry>0)
                    {
                        float scatter=0;
                        foreach(var strike in QuakePunches)
                            scatter+=strike.Reaction(t)*(left==strike.Left ? 1 : .30f);
                        Vector3 recoilHand=V(left ? -.47f : .47f,.22f+.18f*scatter,-.08f-.22f*scatter);
                        arm=Vector3.Lerp(arm,recoilHand,flurry);
                        foot=Vector3.Lerp(foot,left ? V(-.20f,-.80f,.22f) : V(.23f,-.77f,-.32f),flurry);
                    }
                }
                arm.y+=.012f*breath*still;
                rig.Arm(left,arm,pole,trackedUpper,trackedFore,w,handGrip,left?-11:15);
                float phase=(angle.y*mirror+(left?0:180))*Mathf.Deg2Rad;
                foot.y+=.12f*Mathf.Max(0,Mathf.Sin(phase))*plantCycle;
                foot.z+=.10f*Mathf.Cos(phase)*plantCycle;
                float planted=floor*(1-Mathf.InverseLerp(-.55f,-.10f,foot.y));
                Vector3 goal = Vector3.zero;
                if(stamp > 0)
                {
                    goal = StampLeg(rig,left,arc,t);
                    planted = Mathf.Lerp(planted,left ? 1 : Ease(6.89f,StampContact+.035f,t),stamp);
                }
                float footLock=stamp;
                if(StoneThrow && attacking && left)
                {
                    footLock=StonePivotWeight(t);
                    goal=StonePivot(rig);
                    planted=Mathf.Lerp(planted,1,footLock);
                }
                rig.Leg(left,foot,planted,Mathf.Lerp(4,26,1-planted),supine,goal,footLock,left ? 0 : arc.z);
            }
        }

        void QuakeContact(DuelPerformanceRig a,DuelPerformanceRig b,float t)
        {
            float brace=Window(1.99f,2.17f,3.03f,3.34f,t);
            Vector3 waist=Vector3.Lerp(b.Joint(0),b.Joint(2),.30f);
            a.Reach(true,waist+stageRight*.105f-direction*.12f,brace,.13f,-13);
            a.Reach(false,waist-stageRight*.10f-direction*.12f,brace,.16f,15);
            float palm1=Window(3.39f,PalmBody,3.67f,3.95f,t);
            a.Reach(true,b.Joint(2)-direction*.13f,palm1,.14f,-19);
            PlaceBarrage(a,t);
            float carry=Window(6.19f,6.58f,8.41f,8.73f,t);
            if(carry<=0) return;
            Vector3 leftGrip=Vector3.Lerp(b.Joint(0),b.Joint(15),.50f);
            Vector3 rightGrip=Vector3.Lerp(b.Joint(2),b.Joint(8),.65f);
            // The arms scoop underneath the defender before the shoe descends.
            // The downstroke drives the overhead lift; both hands stay on the same body landmarks.
            float hoist=Ease(6.65f,HeelPlant+.025f,t);
            Vector3 shoulders=(a.Joint(5)+a.Joint(8))*.5f;
            float reach=Mathf.Min(a.ArmReach(true),a.ArmReach(false));
            Vector3 perch=shoulders+a.Forward*((Mathf.Lerp(.65f,.13f,hoist)+.32f*Mathf.Sin(Mathf.PI*hoist))*reach)
                +Vector3.up*(Mathf.Lerp(-.38f,.90f,hoist)*reach);
            Vector3 lift=perch-(leftGrip+rightGrip)*.5f;
            // The carrier's reach bounds the hoist, including for unequal character sizes.
            for(int pass=0;pass<3;pass++)
            for(int side=0;side<2;side++)
            {
                Vector3 offset=(side==0?leftGrip:rightGrip)+lift-a.Joint(side==0?5:8);
                float excess=offset.magnitude-.925f*a.ArmReach(side==0);
                if(excess>0) lift-=offset.normalized*excess;
            }
            lift*=carry;
            b.Move(lift);
            a.Reach(true,leftGrip+lift,carry,.81f,-12);
            a.Reach(false,rightGrip+lift,carry,.79f,15);
            b.FitCarriedGrips(leftGrip+lift,rightGrip+lift,a.Joint(7),a.Joint(10),carry);
        }

        static float StonePivotWeight(float t) => Window(4.72f,4.98f,6.70f,7.09f,t);

        Vector3 StonePivot(DuelPerformanceRig carrier)
        {
            Vector3 anchor=pairCenter+(-direction*.10f+stageRight*.09f)*carrier.Scale;
            anchor.y=carrier.Floor+carrier.AnkleClearance(true);
            return anchor;
        }

        void SwingContact(DuelPerformanceRig a,DuelPerformanceRig b,float t)
        {
            Vector3 grip=(a.Joint(7)+a.Joint(10))*.5f;
            float clinch=Window(1.56f,1.82f,2.37f,2.77f,t);
            b.Move((grip-Vector3.Lerp(b.Hip,b.Joint(1),.37f))*clinch);
            float lockFeet=Window(2.42f,2.91f,7.24f,7.57f,t);
            if(lockFeet<=0) return;
            b.Move((grip-(b.Joint(13)+b.Joint(17))*.5f)*lockFeet);
            // Ground the inverted body first, then reach its ankles at their corrected height.
            b.Settle(Window(SwingSlam-.055f,SwingSlam+.018f,3.68f,4.02f,t));
            a.Reach(true,b.Joint(17),lockFeet,.88f,-8);
            a.Reach(false,b.Joint(13),lockFeet,.88f,10);
        }
    }
}
