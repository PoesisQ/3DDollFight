using UnityEngine;

namespace DollFight
{
    sealed partial class DuelSkillAnimation
    {
        float frostPinAmount;
        Vector3 FrostMatAnchor
        {
            get
            {
                var landing=FrostRivalTravel.At(250);
                return pairCenter+(direction*landing.x+stageRight*landing.z)*performers[Attacker].Scale;
            }
        }

        Vector3 FrostSeat(DuelPerformanceRig a,DuelPerformanceRig b) =>
            Vector3.Lerp(b.Hip,b.Joint(2),.69f)-PinForward*.027f*a.Scale;

        void ReturnFromFrostPin(DuelPerformanceRig a,DuelPerformanceRig b,float f)
        {
            if(f<=173)return;
            // Carry the locked pair onto the defender's original side during flight.
            // A common horizontal translation leaves the airborne grip and mat contact intact.
            Vector3 drift=Vector3.ProjectOnPlane(receiverExit-FrostMatAnchor,Vector3.up)*Ease(173,249,f);
            a.Move(drift);
            b.Move(drift);
            if(f<=278)return;

            float release=Ease(278,284,f);
            b.Move(Vector3.ProjectOnPlane(receiverExit-b.Hip,Vector3.up)*release);
            // Leave the back in the direction of the rider's own entry mark. Her vertical
            // arc and half-turn are animated separately; both soles land in their live lane.
            Vector3 exit=Vector3.Lerp(FrostSeat(a,b),attackerExit,Ease(279,296,f));
            a.Move(Vector3.ProjectOnPlane(exit-a.Hip,Vector3.up)*release);
        }
        static float PronePose(float frame)=>Window(245,251,307,322,frame);
        static float SeatedPose(float frame)=>Window(246,251,278,286,frame);
        internal Vector3 PinForward=>Quaternion.AngleAxis(9*mirror,Vector3.up)*-direction;

        void FrostLandingFrame(DuelPerformanceRig rig,float f,bool attacker,ref Vector3 hip,ref Vector3 turn,
            ref Vector3 spine,ref Vector3 head)
        {
            float w=attacker?SeatedPose(f):PronePose(f);
            if(w<=0)return;
            float jolt=Window(248,251,253,263,f);
            if(attacker)
            {
                // Keep the authored angular velocity in flight. Blending pitch to
                // upright a second time here used to whip the wrists past the jaw.
                turn=Vector3.Lerp(turn,V(382+6*jolt,189,-3),w*Ease(249,252,f));
                spine=Vector3.Lerp(spine,V(12+3*jolt,-6,2),w);
                head=Vector3.Lerp(head,V(10,-8,1),w);
                return;
            }
            // At impact the defender's sternum lands towards the floor. With +90 degrees
            // pitch their vertebral column points along the mat and their toes trail behind.
            turn=Vector3.Lerp(turn,V(87-4*jolt,369,3),w*Ease(248,251,f));
            float release=Ease(278,291,f);
            spine=Vector3.Lerp(spine,V(-23+6*release,2,-2),w);
            head=Vector3.Lerp(head,V(-40+17*release,-5,3),w);
            var anchor=FrostMatAnchor;
            anchor.y=rig.Floor+(.19f-.023f*jolt)*rig.Scale;
            float floor=Window(245,251,307,322,f);
            hip=Vector3.Lerp(hip,anchor,floor);
        }

        void LandProne(DuelPerformanceRig b,float f,float weight)
        {
            if(weight<=0)return;
            Vector3 forward=PinForward,lateral=Vector3.Cross(Vector3.up,forward);
            float kickUp=Window(244,252,256,271,f);
            for(int k=0;k<2;k++)
            {
                bool left=k==0;float side=left?-1:1;
                float leg=b.LegReach(left);
                Vector3 thigh=b.Joint(left?11:15);
                // The knees stay behind the pelvis, and the heels rebound behind the knees.
                Vector3 rear=(-forward+lateral*side*(left?.055f:.085f)).normalized;
                float shinLift=(left?.76f:.94f)+.23f*kickUp;
                Vector3 knee=thigh+rear*(leg*.49f);
                knee.y=Mathf.Lerp(thigh.y-.025f*b.Scale,b.Floor+.068f*b.Scale,Ease(244,250,f));
                Vector3 ankle=knee+(rear*Mathf.Cos(shinLift)+Vector3.up*Mathf.Sin(shinLift))*(leg*.50f);
                Vector3 planted=Vector3.Lerp(b.Joint(left?13:17),ankle,weight);
                b.Leg(left,Vector3.zero,0,0,0,planted,1,24);
                Vector3 hand=b.Hip+(forward*(left?.67f:.61f)+lateral*(side*(left?.38f:.36f)))*b.Scale;
                hand.y=b.Floor+.065f*b.Scale;
                b.Reach(left,hand,weight,.13f,left?-8:11);
            }
            float settle=Window(245,250,306,319,f);
            if(settle>0)
            {
                float low=Mathf.Min(SolidLow(b),Mathf.Min(b.Joint(12).y,b.Joint(16).y)-.050f*b.Scale);
                b.Move(Vector3.up*((b.Floor-low)*settle));
            }
        }

        void SitOnBack(DuelPerformanceRig a,DuelPerformanceRig b,float f,float seated)
        {
            if(seated<=0)return;
            Vector3 forward=PinForward,right=Vector3.Cross(Vector3.up,forward);
            // Use the actual lower chest / upper back as a seat on every avatar.
            Vector3 seat=FrostSeat(a,b);
            // Include the thickness of both characters at their shared surface.
            seat.y+=.145f*b.Scale+.153f*a.Scale;
            a.Move((seat-a.Hip)*seated);
            float heelBeat=Window(245,251,254,268,f);
            Vector3 head=b.Joint(4);
            float headClearance=1.63f*b.EyeSpan+.067f*a.LegReach(true);
            float gather=Ease(277,283,f);
            for(int k=0;k<2;k++)
            {
                bool left=k==0;
                float length=a.LegReach(left);
                Vector3 hip=a.Joint(left?11:15);
                float side=left?-1:1;
                float toFace=Mathf.Max(.29f*length,Vector3.Dot(head-hip,forward));
                float lane=side*Vector3.Dot(hip-head,right);
                // Each knee clears its own side of the jaw. Beyond the face the
                // shins point forwards; distinguish the shoes by height and depth.
                float flare=Mathf.Clamp((headClearance-lane)/toFace,.067f,.18f);
                float lift=(left?.055f:.23f)+.064f*heelBeat;
                Vector3 ahead=(forward+right*(side*flare)+Vector3.up*lift).normalized;
                Vector3 goal=hip+ahead*length*(left?.989f:.977f);
                Vector3 tucked=a.At(a.ProportionedLeg(left,V(side*.16f,-.37f,left?.08f:.13f)));
                goal=Vector3.Lerp(goal,tucked,gather);
                goal=Vector3.Lerp(a.Joint(left?13:17),goal,seated);
                a.Leg(left,Vector3.zero,0,0,0,goal,1,Mathf.Lerp(15,4,gather));
            }
        }
    }
}
