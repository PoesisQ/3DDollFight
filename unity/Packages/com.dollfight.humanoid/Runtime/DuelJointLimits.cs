using UnityEngine;

namespace DollFight
{
    sealed partial class DuelPerformanceRig
    {
        // Express the flexion axis on each avatar in its neutral character frame.
        // The upper segment carries the plane of the hinge. The lower segment
        // can then bend on that hinge without introducing a sideways knee/elbow.
        readonly struct Hinge
        {
            public readonly Vector3 upper, lower, axis;
            public readonly float first, second;
            public readonly Quaternion straight, reference;
            public Hinge(Vector3 a,Vector3 b,Vector3 flexToward)
            {
                first=a.magnitude;second=b.magnitude;upper=a/first;lower=b/second;
                axis=Vector3.Cross(upper,flexToward).normalized;
                straight=Quaternion.FromToRotation(lower,upper);
                reference=Quaternion.Inverse(Quaternion.LookRotation(upper,axis));
            }
        }
        readonly Hinge[] hinges = new Hinge[19];
        readonly bool referenceJoints;

        void CalibrateHinges()
        {
            foreach(int i in new[]{5,8,11,15})
                hinges[i]=new Hinge(rest[i+1]-rest[i],rest[i+2]-rest[i+1],i<11?Vector3.forward:Vector3.back);
        }

        Quaternion gripFrame=Quaternion.identity,previousGripFrame=Quaternion.identity,priorChest=Quaternion.identity;
        float gripMotionDegrees;

        // A wrist held against a turning opponent travels in their frame. Allow the
        // shoulder to counter that relative rotation while retaining the hinge limits.
        public void FollowGripFrame(Quaternion surface,float weight)
        {
            gripFrame=surface;
            if(sampleStep<=0 || weight<=0)return;
            Quaternion delta=Quaternion.Inverse(chest)*surface*Quaternion.Inverse(previousGripFrame)*priorChest;
            gripMotionDegrees=weight*Mathf.Min(Quaternion.Angle(Quaternion.identity,delta),1250*sampleStep);
        }

        static readonly int[] bendJoints={5,8,11,15};
        internal void CheckHinges(ref float side,ref float minimum,ref float maximum)
        {
            foreach(int i in bendJoints)
            {
                Hinge h=hinges[i];
                Quaternion upper=bones[i].rotation*Quaternion.Inverse(bind[i]);
                Vector3 lower=Quaternion.Inverse(upper)*(Joint(i+2)-Joint(i+1)).normalized;
                float outOfPlane=Mathf.Abs(Mathf.Asin(Mathf.Clamp(Vector3.Dot(h.axis,lower),-1,1))*Mathf.Rad2Deg);
                float angle=Vector3.SignedAngle(h.upper,lower,h.axis);
                side=Mathf.Max(side,outOfPlane);minimum=Mathf.Min(minimum,angle);maximum=Mathf.Max(maximum,angle);
            }
        }

        static float Twist(Quaternion q,Vector3 axis)
        {
            float dot=q.x*axis.x+q.y*axis.y+q.z*axis.z;
            return Mathf.DeltaAngle(0,2*Mathf.Atan2(dot,q.w)*Mathf.Rad2Deg);
        }

        // Rotating the bent limb about its root-to-target line preserves its end position.
        // Select the nearest such solution whose upper segment respects the roll limit.
        static Quaternion LimitSwivel(Quaternion upper,Vector3 line,Vector3 restAxis,float limit)
        {
            float twist=Twist(upper,restAxis);
            if(Mathf.Abs(twist)<=limit)return upper;
            float bound=Mathf.Sign(twist)*limit*.5f*Mathf.Deg2Rad;
            float c=Mathf.Cos(bound),s=Mathf.Sin(bound);
            Quaternion quarter=new Quaternion(line.x,line.y,line.z,0)*upper;
            float a=(upper.x*restAxis.x+upper.y*restAxis.y+upper.z*restAxis.z)*c-upper.w*s;
            float b=(quarter.x*restAxis.x+quarter.y*restAxis.y+quarter.z*restAxis.z)*c-quarter.w*s;
            if(a*a+b*b<1e-10f)return upper;
            return Quaternion.AngleAxis(2*Mathf.Atan2(-a,b)*Mathf.Rad2Deg,line)*upper;
        }

        void BendLimb(int i,Vector3 target,Vector3 pole,Quaternion basis,float speed)
        {
            var joint=hinges[i];
            bool leg=i>=11, left=i==5 || i==11;
            float side=left?-1:1;
            float follow=leg?0:gripMotionDegrees;
            var local=Quaternion.Inverse(basis);
            Vector3 delta=local*(target-Joint(i));
            var line=delta.sqrMagnitude>1e-9f?delta.normalized:joint.upper;
            float minFlex=leg?8:12, maxFlex=leg?132:134;
            float dist=Mathf.Clamp(delta.magnitude,ReachLength(joint.first,joint.second,maxFlex),
                ReachLength(joint.first,joint.second,minFlex));
            float flex=Mathf.Acos(Mathf.Clamp((dist*dist-joint.first*joint.first-joint.second*joint.second)/
                (2*joint.first*joint.second),-1,1))*Mathf.Rad2Deg;
            if(sampleStep>0)
            {
                line=Vector3.RotateTowards(lastAxes[i],line,((leg?990:900)*sampleStep+follow)*Mathf.Deg2Rad,0);
                flex=Mathf.MoveTowards(lastFlexion[i],flex,(leg?840:730)*sampleStep*Mathf.Clamp(speed,1,1.28f)+follow*.55f);
            }
            flexion[i]=flex;axes[i]=line;
            dist=ReachLength(joint.first,joint.second,flex);
            float along=(joint.first*joint.first-joint.second*joint.second+dist*dist)/(2*dist);
            float height=Mathf.Sqrt(Mathf.Max(0,joint.first*joint.first-along*along));
            Vector3 bend=Vector3.ProjectOnPlane(local*pole,line);
            if(leg)
            {
                float turnout=Mathf.Clamp(Mathf.Atan2(line.x,Mathf.Abs(line.z)+.38f)*Mathf.Rad2Deg,-44,44);
                Vector3 hinge=Quaternion.AngleAxis(turnout,Vector3.up)*Vector3.right;
                Vector3 neutral=Vector3.Cross(line,hinge).normalized;
                float swivel=bend.sqrMagnitude>.005f?Vector3.SignedAngle(neutral,bend,line):0;
                bend=Quaternion.AngleAxis(Mathf.Clamp(swivel,-23,23),line)*neutral;
            }
            if(bend.sqrMagnitude<.002f)bend=Vector3.ProjectOnPlane(Vector3.right*side,line);
            if(bend.sqrMagnitude<.002f)bend=Vector3.ProjectOnPlane(Vector3.up,line);
            bend.Normalize();
            if(sampleStep>0)
            {
                Vector3 transported=Quaternion.FromToRotation(lastAxes[i],line)*lastPoles[i];
                bend=Quaternion.AngleAxis(Mathf.Clamp(Vector3.SignedAngle(transported,bend,line),
                    -410*sampleStep,410*sampleStep),line)*transported;
            }
            Vector3 upperDir=(line*along+bend*height).normalized;
            Quaternion proximal=Quaternion.LookRotation(upperDir,Vector3.Cross(bend,line))*joint.reference;
            proximal=LimitSwivel(proximal,line,joint.upper,leg?39:70);
            upperDir=proximal*joint.upper;
            // A high side kick gets its height from the pelvis and torso. Do not
            // let the thigh travel backwards over the shoulder to reach a marker.
            if(leg)
            {
                float pitch=HipPitch(upperDir);
                float spread=Mathf.Clamp(Mathf.Asin(Mathf.Clamp(upperDir.x*side,-1,1))*Mathf.Rad2Deg,-20,57);
                float roll=Mathf.Clamp(Twist(proximal,joint.upper),-39,39);
                if(sampleStep>0)
                {
                    Vector3 last=lastRotations[i]*joint.upper;
                    pitch=Mathf.MoveTowards(HipPitch(last),pitch,1030*sampleStep);
                    spread=Mathf.MoveTowards(Mathf.Asin(Mathf.Clamp(last.x*side,-1,1))*Mathf.Rad2Deg,spread,610*sampleStep);
                    roll=Mathf.MoveTowardsAngle(Twist(lastRotations[i],joint.upper),roll,440*sampleStep);
                }
                pitch*=Mathf.Deg2Rad;spread*=Mathf.Deg2Rad;
                Vector3 allowed=new Vector3(side*Mathf.Sin(spread),-Mathf.Cos(pitch)*Mathf.Cos(spread),
                    Mathf.Sin(pitch)*Mathf.Cos(spread));
                proximal=Quaternion.FromToRotation(joint.upper,allowed)*Quaternion.AngleAxis(roll,joint.upper);
            }
            else
            {
                if(upperDir.z<-.63f)
                {
                    Vector2 lateral=new Vector2(upperDir.x,upperDir.y).normalized*.7766f;
                    proximal=Quaternion.FromToRotation(upperDir,new Vector3(lateral.x,lateral.y,-.63f))*proximal;
                }
                if(sampleStep>0)proximal=Quaternion.RotateTowards(lastRotations[i],proximal,930*sampleStep+follow);
            }
            // Rebuild the elbow/knee from the actual accepted upper orientation.
            Quaternion relHinge=Quaternion.AngleAxis(flex,joint.axis)*joint.straight;
            Quaternion world=basis*proximal;
            bones[i].rotation=world*bind[i];
            bones[i+1].rotation=world*relHinge*bind[i+1];
            rotations[i]=proximal;rotations[i+1]=relHinge;
            // Store the pole of the accepted solution, including after swivel limiting.
            Vector3 actual=Vector3.ProjectOnPlane(proximal*joint.upper,line);
            poles[i]=actual.sqrMagnitude>.00001f?actual.normalized:bend;
        }

        static float HipPitch(Vector3 dir)
        {
            float value=Mathf.Atan2(dir.z,-dir.y)*Mathf.Rad2Deg;
            if(value< -90 && dir.y>.16f)value+=360;
            return Mathf.Clamp(value,-31,125);
        }

        readonly float[] foreRoll=new float[2], previousRoll=new float[2];
        float ArmRoll(bool left,float wanted)
        {
            int n=left?0:1;
            return foreRoll[n]=sampleStep>0?Mathf.MoveTowards(previousRoll[n],wanted,405*sampleStep):wanted;
        }

        Quaternion WristLocal(int wrist,Quaternion wanted)
        {
            var value=sampleStep>0?Quaternion.RotateTowards(lastRotations[wrist],wanted,380*sampleStep):wanted;
            rotations[wrist]=value;
            return value;
        }

        Quaternion PairShoe(int i,Quaternion desired)
        {
            // Pitch, bank and yaw are relative to the shin, including when upside down.
            Quaternion shin=bones[i+1].rotation*Quaternion.Inverse(bind[i+1]);
            Quaternion local=Quaternion.Inverse(shin)*desired;
            Vector3 front=local*Vector3.forward;
            float yaw=Mathf.Atan2(front.x,front.z)*Mathf.Rad2Deg;
            float pitch=Mathf.Asin(Mathf.Clamp(-front.y,-1,1))*Mathf.Rad2Deg;
            Quaternion noBank=Quaternion.Euler(pitch,yaw,0);
            float bank=Twist(Quaternion.Inverse(noBank)*local,Vector3.forward);
            Quaternion next=Quaternion.Euler(Mathf.Clamp(pitch,-27,43),Mathf.Clamp(yaw,-13,13),Mathf.Clamp(bank,-15,15));
            if(sampleStep>0)next=Quaternion.RotateTowards(lastRotations[i+2],next,440*sampleStep);
            rotations[i+2]=next;
            return shin*next;
        }

        public Vector3 ProportionedLeg(bool left,Vector3 authored)
        {
            // Stance keys were drawn on a figure with a neutral ankle 0.84 below
            // its hips. A long-legged avatar must stand on its own neutral sole.
            int ankle=left?13:17;
            float factor=-rest[ankle].y/(.84f*Scale);
            // Set the neutral lane from this rig's femoral socket. The lateral
            // excursion is separate from attack depth and available leg length.
            float hip=rest[ankle-2].x/Scale;
            float referenceHip=left?-.12f:.12f;
            float lane=hip+(authored.x-referenceHip)*.54f;
            return new Vector3(lane,authored.y*factor,authored.z);
        }

        public void FloorAnkle(bool left,Vector3 anchor,float weight,float speed=1)
        {
            if(weight<=0)return;
            int k=left?13:17;
            anchor.y=Floor+AnkleClearance(left);
            anchor=Vector3.Lerp(Joint(k),anchor,weight);
            Leg(left,Vector3.zero,weight,0,0,anchor,1,0,speed);
            // The surface of each shoe is offset from its skeleton. Use the real sole for the second pass.
            anchor.y+=(Floor-ShoeHeight(left))*weight;
            Leg(left,Vector3.zero,weight,0,0,anchor,1,0,speed);
        }

        void AimPalm(bool left,float weight,Quaternion desired)
        {
            int shoulder=left?5:8, elbow=shoulder+1, wristIndex=shoulder+2;
            var hinge=hinges[shoulder];
            Quaternion upper=bones[shoulder].rotation*Quaternion.Inverse(bind[shoulder]);
            Quaternion neutralFore=upper*(Quaternion.AngleAxis(flexion[shoulder],hinge.axis)*hinge.straight);
            Quaternion handGoal=desired*bones[wristIndex].rotation*Quaternion.Inverse(bind[wristIndex]);
            Quaternion handLocal=Quaternion.Inverse(neutralFore)*handGoal;
            float roll=Mathf.Clamp(Twist(handLocal,hinge.lower),-67,67);
            float turn=ArmRoll(left,Mathf.Lerp(foreRoll[left?0:1],roll,weight));
            Quaternion fore=neutralFore*Quaternion.AngleAxis(turn,hinge.lower);
            bones[elbow].rotation=fore*bind[elbow];
            // The forearm supplies palm rotation. The wrist extends and deviates in its own plane.
            Vector3 normal=Vector3.up;
            Vector3 spread=Vector3.Cross(hinge.lower,normal).normalized;
            Vector3 goal=(Quaternion.Inverse(fore)*handGoal)*hinge.lower;
            float extension=Mathf.Clamp(Mathf.Atan2(Vector3.Dot(goal,normal),Vector3.Dot(goal,hinge.lower))*Mathf.Rad2Deg,-48,58)*Mathf.Deg2Rad;
            float deviation=Mathf.Clamp(Mathf.Asin(Mathf.Clamp(Vector3.Dot(goal,spread),-1,1))*Mathf.Rad2Deg,-18,22)*Mathf.Deg2Rad;
            Vector3 fingers=(hinge.lower*Mathf.Cos(extension)+normal*Mathf.Sin(extension))*Mathf.Cos(deviation)+spread*Mathf.Sin(deviation);
            Quaternion wrist=Quaternion.FromToRotation(hinge.lower,fingers.normalized);
            bones[wristIndex].rotation=fore*WristLocal(wristIndex,Quaternion.Slerp(Quaternion.identity,wrist,weight))*bind[wristIndex];
        }
    }
}
