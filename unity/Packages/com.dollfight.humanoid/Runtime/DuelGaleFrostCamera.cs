using UnityEngine;

namespace DollFight
{
    sealed partial class DuelSkillAnimation
    {
        void Lens(Camera view,Vector3 focus,Vector3 offset,float fov,float roll)
        {
            var rig=performers[Attacker];
            var eye=focus+offset*rig.Scale;
            eye.y=Mathf.Max(eye.y,rig.Floor+.075f*rig.Scale);
            view.transform.SetPositionAndRotation(eye,Quaternion.LookRotation(focus-eye,Vector3.up)*Quaternion.Euler(0,0,roll));
            view.fieldOfView=fov;
        }

        void PositionGaleCamera(Camera view,float t)
        {
            float f=GaleIn+t*30;
            var a=performers[Attacker];var b=performers[1-Attacker];
            Vector3 face=a.Joint(4), chest=a.Joint(2);
            Vector3 pair=Vector3.Lerp(a.Hip,b.Hip,.51f);
            if(f<33)
                StageShot(view,Vector3.Lerp(a.Joint(17),a.Joint(16),.43f),1.55f,-.30f,-.49f,39,-6);
            else if(f<51)
            {
                float u=Ease(33,51,f);
                StageShot(view,a.Hip+Vector3.up*.045f*a.Scale,2.32f+.40f*u,.23f-.64f*u,-1.38f-.23f*u,48,17-32*u);
            }
            else if(f<60)
                StageShot(view,Vector3.Lerp(a.Joint(7),a.Joint(12),.40f),1.38f,-.24f,-.22f,43,8);
            else if(f<78)
                Lens(view,Vector3.Lerp(face,chest,.18f),(a.Forward*.91f+cameraSide*.69f).normalized*(1.41f+.12f*Ease(60,78,f))+Vector3.up*.18f,38,-10);
            else if(f<139)
            {
                float approach=Ease(78,90,f);
                StageShot(view,pair+Vector3.up*.08f*a.Scale,4.82f-.48f*approach,.12f,-.02f,43,-1.8f*Ease(131,138,f));
            }
            else if(f<150)
                StageShot(view,Vector3.Lerp(a.Hip,b.Joint(2),.52f),2.27f,-.73f,-1.18f,55,-9);
            else if(f<172)
                StageShot(view,Vector3.Lerp(a.Hip,b.Hip,.52f),3.12f+.95f*Ease(150,171,f),.28f,-1.65f,47,-7+9*Ease(150,171,f));
            else if(f<179)
                FaceShot(view,a,face,chest,1.18f, .39f,-7);
            else if(f<199)
            {
                float hit=Ease(179,182,f);
                Vector3 point=Vector3.Lerp(Vector3.Lerp(a.Joint(4),b.Joint(4),.52f),a.Joint(18),.25f);
                // Look across the foot into the opponent; retain both faces during hit-stop.
                Lens(view,point,(cameraSide*.90f+b.FaceForward*.61f).normalized*(2.10f-.12f*hit)-Vector3.up*.09f,40,10-2*hit);
            }
            else if(f<212)
                StageShot(view,pair,3.47f+.49f*Ease(199,211,f),-.94f,-1.53f,50,-6);
            else StageShot(view,pair+Vector3.up*.11f*a.Scale,4.89f,-.15f,.12f,44,0,Ease(264,270,f));
            float bump=0;
            foreach(var hit in GaleStrikes)bump+=hit.strength*Shake(t,(hit.frame-GaleIn)/30f,.10f);
            RecoilLens(view,t,bump*.8f);
        }

        void PositionFrostCamera(Camera view,float t)
        {
            float f=FrostIn+t*30;
            var a=performers[Attacker];var b=performers[1-Attacker];
            Vector3 chest=a.Joint(2),face=a.Joint(4),rival=b.Joint(4);
            Vector3 pair=Vector3.Lerp(a.Hip,b.Hip,.50f);
            if(f<29)
                StageShot(view,a.Hip+Vector3.up*.13f*a.Scale,3.15f,.30f,-.12f,43,0);
            else if(f<51)
            {
                float u=Ease(29,49,f);
                Vector3 front=Vector3.ProjectOnPlane(a.FaceForward,Vector3.up).normalized;
                Vector3 cheek=Vector3.Cross(Vector3.up,front);
                Vector3 focus=Vector3.Lerp(a.EyeCenter,chest,.29f);
                Lens(view,focus,(front+cheek*(.57f-.27f*u)).normalized*(1.35f-.13f*u)
                    +Vector3.up*(-.12f+.11f*u),40,-6+4*u);
            }
            else if(f<72)
            {
                Vector3 across=Vector3.ProjectOnPlane(a.Joint(8)-a.Joint(5),Vector3.up).normalized;
                Vector3 front=Vector3.Cross(across,Vector3.up);
                Vector3 focus=Vector3.Lerp(Vector3.Lerp(a.EyeCenter,chest,.19f),a.Knuckle(true),.29f);
                Lens(view,focus,(front-across*.21f).normalized*(1.30f-.17f*Ease(51,65,f))
                    +Vector3.up*.245f,45,3);
            }
            else if(f<87)
                StageShot(view,pair+Vector3.up*.08f*a.Scale,4.45f,.37f,.11f,43,-1);
            else if(f<114)
            {
                float u=Ease(87,113,f);
                Vector3 look=Vector3.Lerp(chest,b.Joint(1),.56f);
                Lens(view,look,(cameraSide*Mathf.Cos(u*1.39f)+direction*Mathf.Sin(u*1.39f))*(1.97f-.31f*u)+Vector3.up*(-.26f+1.79f*u),49,-19+33*u);
            }
            else if(f<140)
                StageShot(view,Vector3.Lerp(pair,rival,.28f),2.18f+.25f*Ease(119,138,f),-.93f,-.68f,48,-12);
            else if(f<145)
                StageShot(view,Vector3.Lerp(a.Hip,b.Hip,.44f),2.28f,.27f,-1.0f,50,9);
            else if(f<169)
                StageShot(view,Vector3.Lerp(a.Hip,chest,.18f),2.14f,.61f,.28f,44,7-6*Ease(145,165,f));
            else if(f<181)
                StageShot(view,Vector3.Lerp(a.Joint(4),b.Hip,.43f),3.26f,-.55f,.16f,47,-5);
            else if(f<198)
                StageShot(view,Vector3.Lerp(a.Hip,b.Joint(2),.43f),2.68f,.49f,-1.09f,47,-9);
            else if(f<224)
            {
                Vector3 focus=Vector3.Lerp(face,rival,.54f);
                Vector3 span=Vector3.ProjectOnPlane(face-rival,Vector3.up);
                Vector3 side=Vector3.Cross(Vector3.up,span).normalized;
                if(Vector3.Dot(side,a.FaceForward+b.FaceForward)<0)side=-side;
                Lens(view,focus,(side*.86f+b.FaceForward*.22f).normalized*(1.30f-.07f*Ease(198,222,f))+Vector3.up*.145f,37,9);
            }
            else if(f<247)
            {
                float pull=Ease(224,246,f);
                StageShot(view,pair-Vector3.up*(.71f-.64f*pull)*a.Scale,6.50f-4.70f*pull,-.80f+.43f*pull,-4.24f+3.16f*pull,54-8*pull,-13+20*pull);
            }
            else if(f<248.5f)
            {
                Vector3 faces=Vector3.Lerp(face,rival,.50f);
                Lens(view,faces,(cameraSide*.65f+PinForward*.77f).normalized*1.52f-Vector3.up*.235f,48,12);
            }
            else if(f<280)
            {
                float hold=Ease(250,271,f);
                Vector3 focus=Vector3.Lerp(b.EyeCenter,a.EyeCenter,.35f)-Vector3.up*.055f*a.Scale;
                Vector3 across=Vector3.ProjectOnPlane(cameraSide,PinForward).normalized;
                // Look between the two forward shins. A shallow drift preserves
                // the clear view of the defender's face as the impact settles.
                Lens(view,focus,(PinForward+across*(.035f+.16f*hold)).normalized*(2.19f+.10f*hold)
                    +Vector3.up*(.38f+.06f*hold),43,-3f+2f*hold);
            }
            else StageShot(view,pair+Vector3.up*.16f*a.Scale,4.42f,.21f,.07f,44,0,Ease(321,327,f));
            float bump=Shake(t,(89-FrostIn)/30f,.10f)*.6f+Shake(t,(121-FrostIn)/30f,.15f)
                +Shake(t,(139-FrostIn)/30f,.11f)*.8f+Shake(t,FrostHit,.19f)*1.25f;
            RecoilLens(view,t,bump);
        }

        static void RecoilLens(Camera camera,float t,float strength)
        {
            camera.transform.position+=(camera.transform.right*Mathf.Sin(t*119)+camera.transform.up*.65f*Mathf.Cos(t*97))*(strength*.022f);
            camera.fieldOfView-=strength*.83f;
        }
    }
}
