using UnityEngine;

namespace DollFight
{
    sealed partial class DuelSkillAnimation
    {
        // Contact ticks on the performance score, in 30 Hz source frames. Half ticks
        // resolve to exact 60 Hz game frames. The same cues drive the foot, spark and camera.
        const float EntryKick=89, LeftHigh=94, LeftLow=98.5f, RightHigh=105,
            RightMiddle=109.5f, RightLow=114, ReturnHigh=119, JumpKick=125.5f;

        // Shoe extension, strike height, foot off the floor. Holding the last channel
        // up lets the knee carry through multiple snaps without replanting between hits.
        static readonly Path GaleLeftBoot=new Path(
            K(82,0,.28f,0),K(87,0,.55f,.25f),K(90.5f,.06f,.66f,1),
            K(92,.29f,.78f,1),K(LeftHigh,1,.78f,1),K(95,.67f,.62f,1),K(96.5f,.12f,-.39f,1),
            K(LeftLow,1,-.69f,1),K(99.5f,.31f,-.64f,.55f),K(100.5f,0,-.2f,0),
            K(115.7f,0,.28f,0),K(117.3f,.16f,.68f,1),K(ReturnHigh,1,.88f,1),
            K(120,.78f,.85f,1),K(121.5f,.09f,.48f,.80f),K(122.5f,0,.30f,0),
            K(125,0,.36f,1),K(128,0,.25f,1),K(130,0,.15f,.40f));
        static readonly Path GaleRightBoot=new Path(
            K(81,0,.28f,.35f),K(84.5f,.06f,.48f,1),K(87,.70f,.50f,1),K(EntryKick,1,.50f,1),
            K(90,.16f,.32f,.38f),K(91,0,.24f,0),K(100.5f,0,.41f,0),
            K(102.5f,.08f,.83f,1),K(RightHigh,1,.93f,1),K(106,.72f,.89f,1),K(107.5f,.11f,.68f,1),
            K(RightMiddle,1,.69f,1),K(110.5f,.71f,.59f,1),K(111.5f,.06f,-.39f,1),
            K(RightLow,1,-.76f,1),K(114.7f,.24f,-.54f,.33f),K(115.25f,0,.20f,0),
            K(121,0,.34f,0),K(123.5f,.06f,.72f,1),K(JumpKick,1,.82f,1),K(127.5f,.92f,.78f,1),K(130,.10f,.40f,.71f));
        static readonly Path GaleBalance=new Path(K(84,-12,-3,-2),K(89,-19,-5,3),
            K(LeftHigh,-29,10,6),K(LeftLow,-4,4,2),K(101,3,-4,-1),
            K(RightHigh,-34,-14,-6),K(RightMiddle,-26,-9,-5),K(RightLow,1,-4,-2),
            K(116,2,3,1),K(ReturnHigh,-32,12,6),K(122,-7,5,2));
        static float GroundSeries(float f)=>Window(82,87,121,126,f);

        Vector3 GaleMarker(float height,bool left)
        {
            var b=performers[1-Attacker];
            Vector3 nearKnee=Vector3.Lerp(b.Joint(12),b.Joint(16),.50f);
            Vector3 point=height<0?Vector3.Lerp(b.Hip,nearKnee,-height):Vector3.Lerp(b.Hip,b.Joint(4),height);
            Vector3 across=Vector3.Cross(Vector3.up,direction);
            return point-direction*(.070f*b.Scale)+across*((left?-1:1)*.22f*b.ShoulderSpan);
        }

        Vector3 SupportSpot(DuelPerformanceRig rig,bool left,float f)
        {
            float forward=left?.018f:Mathf.Lerp(-.15f,.30f,Ease(103,111,f));
            Vector3 across=Vector3.Cross(Vector3.up,direction);
            var spot=pairCenter+direction*(forward*rig.Scale)+across*((left?-1:1)*1.10f*rig.HipHalfWidth);
            spot.y=rig.Floor+rig.AnkleClearance(left);
            return spot;
        }

        void GroundKickSeries(DuelPerformanceRig a,float f)
        {
            float weight=Window(80,86,126,130,f);
            if(weight<=0)return;
            for(int i=0;i<2;i++)
            {
                bool left=i==0;
                Vector3 track=(left?GaleLeftBoot:GaleRightBoot).At(f);
                float carry=Mathf.Clamp01(track.z);
                Vector3 plant=SupportSpot(a,left,f);
                if(carry<=.001f)
                {
                    a.FloorAnkle(left,plant,weight,1.26f);
                    continue;
                }
                int thigh=left?11:15,ankle=thigh+2;
                float length=a.LegReach(left);
                float height=Mathf.InverseLerp(-.76f,.93f,track.y);
                Vector3 chamber=a.Joint(thigh)+length*(direction*Mathf.Lerp(.12f,.18f,height)
                    -Vector3.up*Mathf.Lerp(.44f,.27f,height));
                Vector3 local=a.ProportionedLeg(left,GaleFrostPoses.Gale.At(i+2,f));
                float snap=Mathf.Clamp01(track.x);
                Vector3 site=GaleMarker(track.y,left);
                for(int pass=0;pass<2;pass++)
                {
                    Vector3 extended=site-(Shoe(a,left)-a.Joint(ankle));
                    Vector3 swing=Vector3.Lerp(chamber,extended,snap);
                    a.Leg(left,local,weight*(1-carry),3,0,Vector3.Lerp(plant,swing,carry),
                        weight,Mathf.Lerp(10,-16,snap),1.26f);
                }
            }
        }

        void TransferGaleWeight(DuelPerformanceRig a,float f)
        {
            float transfer=Window(RightLow,116,116.5f,118.5f,f);
            if(transfer<=0)return;
            float sole=Mathf.Max(0,a.ShoeHeight(false)-a.Floor);
            // Let the pelvis settle onto the landed right foot before the left knee lifts.
            float lower=Mathf.Min(sole,.073f*a.Scale)*transfer;
            a.Move(Vector3.down*lower);
            if(a.ShoeHeight(true)<a.Floor)a.FloorAnkle(true,a.Joint(13),1);
        }

        float GaleReceivingRoom(float f) =>
            .26f*performers[Attacker].LegReach(false)*(1-Ease(126,133,f));

        void SetReceivingStance(DuelPerformanceRig b,float f)
        {
            float w=Window(77,84,125,132,f);
            if(w<=0)return;
            float recoil=0;
            foreach(var beat in GaleStrikes)
            {
                if(beat.frame>JumpKick)break;
                recoil+=beat.strength*Wave(beat.frame,beat.frame+1.1f,beat.frame+3.6f,f);
            }
            float dip=.195f+.058f*recoil+.043f*Window(99,101,103,105,f);
            var center=b.Hip;
            center.y=b.Floor+b.HipHeight-dip*b.Scale;
            b.Move((center-b.Hip+direction*(.042f*b.Scale*recoil))*w);
            for(int k=0;k<2;k++)
            {
                bool left=k==0;
                Vector3 across=Vector3.Cross(Vector3.up,-direction);
                Vector3 foot=pairCenter+direction*((left?.54f:.93f)*performers[Attacker].Scale+GaleReceivingRoom(f))
                    +across*((left?-1:1)*1.18f*b.HipHalfWidth);
                b.FloorAnkle(left,foot,w);
            }
        }

        // A shorter or taller opponent changes the spacing at impact. Share the
        // residual between both bodies over the authored strike envelope, retaining
        // planted soles and the hand support on the cartwheel.
        void MatchKickTravel(DuelPerformanceRig a,DuelPerformanceRig b,float f)
        {
            foreach(var strike in GaleStrikes)
            {
                bool standing=strike.frame>=LeftHigh && strike.frame<=ReturnHigh;
                float w=standing?Window(strike.frame-1.4f,strike.frame,strike.frame+.25f,strike.frame+1.55f,f):strike.Extension(f);
                if(w<=0)continue;
                Vector3 offset=GaleStrikeTarget(strike)-Shoe(a,strike.left);
                offset=Vector3.ClampMagnitude(offset,.37f*Mathf.Min(a.Scale,b.Scale))*w;
                if(offset.sqrMagnitude<.000004f)continue;
                bool handsDown=strike.frame==132 || strike.frame==136;
                float give=standing?.78f:handsDown?.85f:0;
                Vector3 support=a.Joint(strike.left?17:13);
                Vector3 left=b.Joint(13),right=b.Joint(17);
                Vector3 push=offset*(1-give);
                if(standing)push.y=0;
                a.Move(push);
                if(standing)a.FloorAnkle(!strike.left,support,1);
                if(give<=0)continue;
                b.Move(push-offset);
                float grounded=standing?1:1-Ease(132,138,f);
                b.FloorAnkle(true,left,w*grounded);
                b.FloorAnkle(false,right,w*grounded);
                if(standing && strike.height<0)
                {
                    // Planting the receiver's soles changes the position of the knee itself.
                    // Close the remaining gap against that new surface on low-line kicks.
                    Vector3 residual=GaleStrikeTarget(strike)-Shoe(a,strike.left);
                    b.Move(-Vector3.ClampMagnitude(residual,.12f*b.Scale)*w);
                    b.FloorAnkle(true,left,w);
                    b.FloorAnkle(false,right,w);
                }
            }
        }

        void HandspringSupport(DuelPerformanceRig a,float f,bool positionBody)
        {
            float plant=Window(128,132,136.5f,140,f);
            if(plant<=0)return;
            Vector3 center=pairCenter-direction*.31f*a.Scale;
            Vector3 shoulders=Vector3.Lerp(a.Joint(5),a.Joint(8),.5f);
            float height=a.Floor+.058f*a.Scale+.85f*a.ArmReach(true);
            if(positionBody)
            {
                a.Move(Vector3.up*((height-shoulders.y)*plant));
                return;
            }
            for(int i=0;i<2;i++)
            {
                bool left=i==0;
                Vector3 touch=center+stageRight*((left?-.20f:.20f)*a.Scale);
                touch.y=a.Floor+.056f*a.Scale;
                a.Reach(left,touch,plant,.06f,left?-10:10);
            }
        }
    }
}
