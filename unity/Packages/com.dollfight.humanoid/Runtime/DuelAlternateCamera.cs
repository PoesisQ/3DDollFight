using UnityEngine;

namespace DollFight
{
    sealed partial class DuelSkillAnimation
    {
        void PositionAlternateCamera(Camera view,float t)
        {
            var a=performers[Attacker]; var b=performers[1-Attacker];
            Vector3 center=Vector3.Lerp(a.Hip,b.Hip,.5f), chest=a.Joint(2);
            Vector3 face=Vector3.Lerp(chest,a.Joint(4),.94f)+Vector3.up*.03f*a.Scale;
            if(!StoneThrow)
            {
                float frame=t*30+43;
                if(frame<51) StageShot(view,chest,2.75f,.47f,.12f,43,0);
                else if(frame<76) FaceShot(view,a,face,chest,1.32f-.11f*Ease(.25f,.9f,t),-.31f,-3);
                else if(frame<95) FaceShot(view,a,face,chest,1.43f,.56f,-12+4*Ease(1.08f,1.69f,t));
                else if(frame<108) StageShot(view,center,4.76f,-.11f,.16f,43,0);
                else if(frame<138)
                {
                    Vector3 hold=Vector3.Lerp(a.Joint(4),Vector3.Lerp(a.Joint(7),a.Joint(10),.5f),.44f);
                    StageShot(view,hold,1.58f,-.66f-.18f*Ease(2.18f,3.14f,t),-.03f,42,-6);
                }
                else if(frame<150) StageShot(view,center,2.93f,-1.05f,.38f,43,-10);
                else if(frame<169) StageShot(view,Vector3.Lerp(a.Joint(2),b.Joint(2),.43f),2.32f,.20f,-.19f,46,-8);
                else if(frame<179) StageShot(view,Vector3.Lerp(a.Joint(2),b.Joint(2),.28f),2.09f,.77f,.14f,43,5);
                else if(frame<218)
                {
                    float dolly=Ease(4.49f,5.66f,t);
                    Vector3 focus=Vector3.Lerp(a.Joint(2),b.Joint(2),.47f)+Vector3.up*.04f*a.Scale;
                    StageShot(view,focus,2.38f+.22f*dolly,.63f-1.78f*dolly,.22f-.37f*dolly,42,-3-4*dolly);
                }
                else if(frame<240)
                {
                    float lift=Ease(5.85f,6.27f,t);
                    Vector3 focus=Vector3.Lerp(a.Hip,a.Joint(4),.29f)+direction*.12f*a.Scale;
                    focus+=(-direction*.41f+Vector3.up*.17f)*lift*a.Scale;
                    StampShot(view,focus,3.22f-.43f*lift,-.56f-.23f*lift,42-2*lift,-6-3*lift,.43f);
                }
                else if(frame<267)
                {
                    // Cut before the downstroke. Keep the boot, both hands and the entire
                    // defender in one profile as the two bodies travel in opposite directions.
                    Quaternion heading=Quaternion.AngleAxis(56*mirror,Vector3.up)*Quaternion.LookRotation(-direction);
                    Vector3 atPlant=heading*Quaternion.Euler(-77,0,37)*Vector3.up;
                    Vector3 headToFeet=b.Joint(4)-(b.Joint(13)+b.Joint(17))*.5f;
                    Vector3 span=Vector3.Slerp(Vector3.ProjectOnPlane(atPlant,Vector3.up).normalized,
                        Vector3.ProjectOnPlane(headToFeet,Vector3.up).normalized,Ease(6.69f,6.86f,t));
                    Vector3 side=Vector3.Cross(Vector3.up,span).normalized;
                    if(Vector3.Dot(side,direction+.32f*cameraSide)<0) side=-side;
                    carryCameraAxis=(side-.20f*span).normalized;
                    float top=Mathf.Max(Mathf.Max(a.Joint(17).y,b.Joint(4).y),Mathf.Max(b.Joint(13).y,b.Joint(17).y))+.25f*b.Scale;
                    Vector3 focus=Vector3.Lerp(a.Hip,b.Hip,.47f);
                    focus.y=(top+a.Floor-.07f*a.Scale)*.5f;
                    float distance=Mathf.Max(3.03f,(top-a.Floor)/a.Scale*1.60f);
                    Vector3 eye=focus+(carryCameraAxis*distance+Vector3.up*.11f)*a.Scale;
                    view.transform.SetPositionAndRotation(eye,Quaternion.LookRotation(focus-eye)*Quaternion.Euler(0,0,2));
                    view.fieldOfView=43;
                }
                else if(frame<282)
                {
                    // From this three-quarter angle the defender's wide hat stays
                    // behind the carrier's face while the audience can see both grips.
                    if(carryCameraAxis.sqrMagnitude<.01f)
                    {
                        Vector3 span=Vector3.ProjectOnPlane(b.Joint(4)-a.Joint(4),Vector3.up).normalized;
                        Vector3 broadside=Vector3.Cross(Vector3.up,span);
                        if(Vector3.Dot(broadside,a.Forward+.45f*cameraSide)<0) broadside=-broadside;
                        carryCameraAxis=(.87f*broadside-.59f*span+.18f*a.Forward).normalized;
                    }
                    Vector3 focus=Vector3.Lerp(a.Joint(2),b.Hip,.51f);
                    Vector3 eye=focus+(carryCameraAxis*2.96f+Vector3.up*.03f)*a.Scale;
                    view.transform.SetPositionAndRotation(eye,Quaternion.LookRotation(focus-eye)*Quaternion.Euler(0,0,4));
                    view.fieldOfView=44;
                }
                else if(frame<301) FaceShot(view,a,face,chest,.99f+.09f*Ease(7.9f,8.52f,t),-.31f,11);
                else if(frame<330)
                {
                    float fall=Ease(8.62f,8.97f,t);
                    StageShot(view,Vector3.Lerp(b.Joint(1),a.Hip,.22f)+Vector3.up*.07f,2.98f+.31f*fall,-.77f,-.30f,48,-11+5*fall);
                }
                else StageShot(view,center+Vector3.up*.15f,5.11f,-.12f,.25f,43,0,Ease(QuakeEnd-.23f,QuakeEnd,t));
            }
            else
            {
                float frame=t*30+29;
                if(frame<41) StageShot(view,chest,2.20f,.45f,-.075f,43,0);
                else if(frame<67) FaceShot(view,a,face,chest,1.28f-.10f*Ease(.40f,1.10f,t),-.54f,-4);
                else if(frame<84) StageShot(view,center,4.02f,-.65f,.15f,45,1);
                else if(frame<130)
                {
                    float u=Ease(1.82f,3.32f,t);
                    StageShot(view,center+Vector3.up*.10f,2.65f+.48f*u,-.77f+1.37f*u,-.89f-.49f*u,50,-7+13*u);
                }
                else if(frame<147) StageShot(view,Vector3.Lerp(a.Hip,b.Hip,.50f),2.48f,-.51f,-.24f,49,3);
                else if(frame<173) StageShot(view,Vector3.Lerp(a.Joint(2),b.Hip,.50f),2.65f,.37f,-.18f,44,-2);
                else if(frame<215)
                {
                    float u=Ease(4.79f,6.21f,t);
                    StageShot(view,a.Hip+Vector3.up*.03f,3.90f,-.62f+1.32f*u,.02f+.46f*Mathf.Sin(u*Mathf.PI),49,-3+5*u);
                }
                else if(frame<239) FaceShot(view,a,face,chest,1.15f+.14f*Ease(6.22f,6.86f,t),.41f,-6);
                else if(frame<248)
                {
                    Vector3 focus=Vector3.Lerp((a.Joint(7)+a.Joint(10))*.50f,b.Hip,.38f);
                    StageShot(view,focus,2.44f,-.91f,.07f,45,-9);
                }
                else if(frame<271)
                {
                    float flight=Ease(SwingRelease,SwingImpact,t);
                    Vector3 spot=Vector3.Lerp(a.Joint(2),b.Hip,.51f+.22f*flight);
                    StageShot(view,spot,3.37f+1.16f*flight,-.46f+1.00f*flight,-.63f+.68f*flight,48,10-12*flight);
                }
                else StageShot(view,center+Vector3.up*.12f,4.95f,.42f,.23f,45,0,Ease(SwingEnd-.24f,SwingEnd,t));
            }
            float impact=StoneThrow ? Shake(t,SwingSlam,.17f)+.57f*Shake(t,SwingRelease,.12f)+.73f*Shake(t,SwingImpact,.18f)
                : .52f*Shake(t,PalmBody,.13f)+.80f*Shake(t,HeelPlant,.15f)+Shake(t,QuakeImpact,.24f);
            if(!StoneThrow && t>4.50f && t<5.69f)
                foreach(var beat in QuakePunches) impact+=.22f*beat.Strength*Shake(t,beat.Time,.059f);
            view.transform.position+=(view.transform.right*Mathf.Sin(116*t)+view.transform.up*.7f*Mathf.Cos(91*t))*(.033f*impact);
            view.fieldOfView-=1.25f*impact;
        }

        void StampShot(Camera view,Vector3 focus,float distance,float height,float lens,float roll,float sideView)
        {
            // Look across the leg's swing plane so the raised shin clears the head
            // in projection and the planted shoe is separated from the falling one.
            Vector3 broadside=Vector3.ProjectOnPlane(cameraSide,StampOutward).normalized;
            Vector3 axis=Vector3.Slerp(cameraSide,(broadside+StampOutward*.09f).normalized,sideView);
            Vector3 eye=focus+(axis*distance+Vector3.up*height)*performers[Attacker].Scale;
            eye.y=Mathf.Max(performers[Attacker].Floor+.08f,eye.y);
            view.transform.SetPositionAndRotation(eye,Quaternion.LookRotation(focus-eye)*Quaternion.Euler(0,0,roll));
            view.fieldOfView=lens;
        }

        static float Shake(float time,float at,float duration)
        {
            float u=(time-at)/duration;
            return u>=0 && u<1 ? (1-u)*(1-u) : 0;
        }

        void StageShot(Camera view,Vector3 focus,float distance,float pan,float height,float lens,float roll,float exit=0)
        {
            float scale=performers[Attacker].Scale;
            Vector3 eye=focus+(cameraSide*distance+direction*pan+Vector3.up*height)*scale;
            eye.y=Mathf.Max(eye.y,performers[Attacker].Floor+.09f*scale);
            Quaternion aim=Quaternion.LookRotation(focus-eye)*Quaternion.Euler(0,0,roll);
            view.transform.SetPositionAndRotation(Vector3.Lerp(eye,cameraPosition,exit),Quaternion.Slerp(aim,cameraRotation,exit));
            view.fieldOfView=Mathf.Lerp(lens,cameraFov,exit);
        }

        static void FaceShot(Camera view,DuelPerformanceRig actor,Vector3 face,Vector3 chest,float distance,float bias,float roll)
        {
            Vector3 facing=actor.Forward, right=Vector3.Cross(Vector3.up,facing);
            Vector3 focus=Vector3.Lerp(face,chest,.21f)+Vector3.up*.035f*actor.Scale;
            Vector3 eye=focus+((facing+right*bias).normalized*distance+Vector3.up*.055f)*actor.Scale;
            view.transform.SetPositionAndRotation(eye,Quaternion.LookRotation(focus-eye)*Quaternion.Euler(0,0,roll));
            view.fieldOfView=40;
        }
    }
}
