using UnityEngine;

namespace DollFight
{
    sealed partial class DuelSkillAnimation
    {
        internal readonly struct GaleStrike
        {
            internal readonly float frame;
            internal readonly bool left;
            internal readonly float height, strength;
            internal GaleStrike(float frame, bool left, float height, float strength)
            { this.frame=frame; this.left=left; this.height=height; this.strength=strength; }

            internal float Extension(float f)
            {
                bool finish=frame==181;
                float before=finish?6:frame==136?4:3;
                return Window(frame-before,frame-.25f,finish?195:frame+.45f,
                    finish?202:frame+before,f);
            }
        }

        // The short kicks have independent chamber, contact and release phases. Only the
        // last contact is the game damage event. Height runs from the hips to the head.
        internal static readonly GaleStrike[] GaleStrikes = {
            new GaleStrike(EntryKick,false,.50f,.86f),new GaleStrike(LeftHigh,true,.78f,.70f),
            new GaleStrike(LeftLow,true,-.69f,.64f),new GaleStrike(RightHigh,false,.93f,.77f),
            new GaleStrike(RightMiddle,false,.69f,.66f),new GaleStrike(RightLow,false,-.76f,.73f),
            new GaleStrike(ReturnHigh,true,.88f,.71f),new GaleStrike(JumpKick,false,.82f,.82f),
            new GaleStrike(132,false,.28f,.71f),new GaleStrike(136,true,.56f,1.14f),
            new GaleStrike(160,false,.65f,.84f),new GaleStrike(165,true,.73f,.97f),
            new GaleStrike(181,false,.90f,1.48f)
        };

        internal Vector3 GaleStrikeTarget(GaleStrike strike)
        {
            var b=performers[1-Attacker];
            if(strike.frame==181)
            {
                Vector3 cheek=(b.Joint(8)-b.Joint(5)).normalized;
                if(Vector3.Dot(cheek,cameraSide)<0)cheek=-cheek;
                return b.EyeCenter+(b.FaceForward*.54f+cheek*1.17f-b.FaceUp*.32f)*b.EyeSpan;
            }
            return GaleMarker(strike.height,strike.left);
        }

        internal void CheckHinges(ref float side,ref float minimum,ref float maximum)
        {
            performers[0].CheckHinges(ref side,ref minimum,ref maximum);
            performers[1].CheckHinges(ref side,ref minimum,ref maximum);
        }

        static Vector3 Shoe(DuelPerformanceRig a,bool left)
        {
            int ankle=left?13:17;
            return Vector3.Lerp(a.Joint(ankle),a.Joint(ankle+1),.64f);
        }

        static float AirWindow(float lift,float airborne,float approach,float land,float f)
            => Window(lift,airborne,approach,land,f);

        void ReferenceBody(DuelPerformanceRig rig,Vector3 travel,Vector3 turn,Gestures pose,float f,
            bool attacking,float planted,float supine)
        {
            float breath=Mathf.Sin(f*.115f+(attacking?0:2));
            var performer=performers[Attacker];
            Vector3 hip=pairCenter+(direction*travel.x+stageRight*travel.z)*performer.Scale;
            if (GaleCut) hip += LandingOffset(attacking, Ease(196, attacking ? 216 : 220, f));
            hip.y=rig.Floor+rig.HipHeight+(travel.y+breath*.005f)*rig.Scale;
            Vector3 spine=pose.At(4,f);
            float attackBias=0;
            if(GaleCut)
            {
                foreach(var strike in GaleStrikes)
                {
                    float w=attacking?strike.Extension(f):Window(strike.frame-.2f,strike.frame+1,strike.frame+1.4f,strike.frame+4.1f,f);
                    float hand=strike.left?-1:1;
                    if(attacking) { spine+=V(-2.5f,-8*hand,4*hand)*w; attackBias+=w*hand; }
                    else { spine+=V(-10,12*hand,-6*hand)*w; turn.x-=5*w; }
                }
            }
            Vector3 head=V(-.42f*spine.x,-.54f*spine.y,-.45f*spine.z);
            if(GaleCut && attacking) head+=V(-27,-11,-4)*Window(52,60,74,81,f);
            if(FrostCut && attacking) head+=V(7,-18,5)*Window(26,37,62,76,f)
                +V(16,-23,6)*Window(183,196,223,231,f);
            if(GaleCut)
            {
                float portrait=Window(168,179,196,207,f);
                if(attacking)
                {
                    head.y+=32*mirror*portrait;
                    if(portrait>0)
                    {
                        var target=GaleStrikeTarget(GaleStrikes[GaleStrikes.Length-1]);
                        Vector3 approach=Vector3.ProjectOnPlane(target-hip,Vector3.up);
                        float aim=Vector3.SignedAngle(direction,approach,Vector3.up);
                        turn.y=Mathf.LerpAngle(turn.y,(aim-6)*mirror,portrait);
                    }
                }
                else
                {
                    turn.y-=69*portrait;
                    head+=V(6,-11*mirror,-4)*portrait;
                }
            }
            if(FrostCut)FrostLandingFrame(rig,f,attacking,ref hip,ref turn,ref spine,ref head);
            turn.y*=mirror;
            rig.Frame(hip,attacking?direction:-direction,turn,spine+Vector3.right*breath*.9f,head);
            for(int side=0;side<2;side++)
            {
                bool left=side==0;
                var hand=pose.At(side,f);
                if(GaleCut && attacking)
                {
                    float feet=GroundSeries(f);
                    float lead=(GaleLeftBoot.At(f).z-GaleRightBoot.At(f).z)*(left?1:-1);
                    Vector3 guard=V(left?-.25f:.25f,.46f-.12f*lead,.21f-.15f*lead);
                    hand=Vector3.Lerp(hand,guard,.88f*feet);
                }
                hand.y+=.008f*breath;
                var elbow=V(left?-1:1,-.38f,-.58f);
                float grip=attacking?(GaleCut?.67f:.46f):.27f;
                rig.Arm(left,hand,elbow,Vector3.zero,Vector3.zero,0,grip,left?-15:13);
                var ankle=rig.ProportionedLeg(left,pose.At(side+2,f));
                float toe=GaleCut && attacking?15+attackBias*(left?-6:6):12;
                float sole=planted*(1-Mathf.InverseLerp(-.55f,-.12f,ankle.y));
                rig.Leg(left,ankle,sole,toe,supine,Vector3.zero,0,0);
            }
            rig.Settle(planted);
        }

        void PoseGale(float age)
        {
            float f=GaleIn+age*30;
            var a=performers[Attacker]; var b=performers[1-Attacker];
            a.BeginSample(age);b.BeginSample(age);
            float ap=1-Mathf.Max(AirWindow(28,32,50,54,f),Mathf.Max(AirWindow(79,85,90,94,f),AirWindow(119,124,211,217,f)));
            float bp=1-AirWindow(133,139,214,221,f);
            ReferenceBody(b,GaleRivalTravel.At(f),GaleRivalTurn.At(f),GaleFrostPoses.GaleRival,f,false,bp,Window(215,224,246,259,f));
            b.Move(direction*GaleReceivingRoom(f));
            SetReceivingStance(b,f);
            float stance=GroundSeries(f);
            var travel=GaleTravel.At(f);var turn=GaleTurn.At(f);
            float high=Window(90,93,95,99,f)+Window(101,104,110,114,f)+Window(116,118.5f,120,122,f);
            float stepDown=Window(110,114.5f,116,118.5f,f);
            travel.y=Mathf.Lerp(travel.y,-.11f+.069f*high-.115f*stepDown,stance);
            float transfer=(GaleRightBoot.At(f).z-GaleLeftBoot.At(f).z)*stance;
            travel.z+=transfer*(a.HipHalfWidth/a.Scale)*.43f*mirror;
            Vector3 balance=GaleBalance.At(f);
            balance.x-=360;
            // The kicking hip leads in character space, including when P2 faces left.
            balance.y*=mirror;
            turn=Vector3.Lerp(turn,balance,stance);
            ReferenceBody(a,travel,turn,GaleFrostPoses.Gale,f,true,ap*(1-stance),0);
            float brace=Window(50,54,74,81,f);
            if(brace>0)
            {
                Vector3 touch=a.Hip+(direction*.34f+stageRight*.16f)*a.Scale;
                touch.y=a.Floor+.055f*a.Scale;
                a.Reach(true,touch,brace,.06f,-40);
            }
            HandspringSupport(a,f,true);
            GroundKickSeries(a,f);
            for(int k=0;k<2;k++)
            {
                bool left=k==0;
                GaleStrike selected=default;
                float envelope=0, bestDistance=1000;
                foreach(var candidate in GaleStrikes)
                {
                    if(candidate.left!=left || candidate.frame<=JumpKick)continue;
                    float since=f-candidate.frame;
                    float lead=candidate.frame==160 ? 8 : 6;
                    float hold=candidate.frame==181?14:.5f;
                    float active=Window(-lead,-2.4f,hold,hold+5,since);
                    // Where two chambers overlap, keep the closest contact in source time.
                    if(active<=0 || Mathf.Abs(since)>bestDistance)continue;
                    envelope=active; selected=candidate; bestDistance=Mathf.Abs(since);
                }
                if(envelope<=0)continue;
                float extension=selected.Extension(f);
                int thigh=left?11:15,ankle=thigh+2;
                Vector3 site=GaleStrikeTarget(selected);
                Vector3 chamber=site-(direction*.37f+Vector3.up*.23f)*a.Scale+stageRight*(left?.07f:-.07f)*a.Scale;
                if(selected.frame==132 || selected.frame==136)
                {
                    Vector3 across=(a.Joint(15)-a.Joint(11)).normalized;
                    float lateral=Vector3.Dot(chamber-a.Hip,across);
                    chamber+=across*((left?-1:1)*a.HipHalfWidth-lateral);
                }
                Vector3 toe=Vector3.Lerp(chamber,site,extension);
                Vector3 offset=Shoe(a,left)-a.Joint(ankle);
                Vector3 axis=toe-offset-a.Joint(thigh);
                float excess=axis.magnitude-a.LegReach(left)*.96f;
                if(excess>0)
                {
                    Vector3 adjust=axis.normalized*Mathf.Min(excess,.64f*a.Scale)*envelope;
                    a.Move(adjust);
                }
                Vector3 local=a.ProportionedLeg(left,GaleFrostPoses.Gale.At(left?2:3,f));
                // Ballistic footwork has a short acceleration peak. Pelvis and knee still
                // follow the same length and twist constraints as the regular rig.
                float speed=1+.90f*envelope;
                a.Leg(left,local,0,0,0,toe-offset,envelope,-48,speed);
                offset=Shoe(a,left)-a.Joint(ankle);
                a.Leg(left,local,0,0,0,toe-offset,envelope,-48,speed);
            }
            MatchKickTravel(a,b,f);
            TransferGaleWeight(a,f);
            HandspringSupport(a,f,false);
            float recoil=0;
            foreach(var k in GaleStrikes)recoil=Mathf.Max(recoil,Window(k.frame-1,k.frame+1,k.frame+2,k.frame+6,f));
            float finish=Window(176,182,195,204,f);
            a.SetFace(.49f+.33f*finish,.65f*Window(55,56,57,59,f),.34f*Window(175,180,187,196,f));
            b.SetFace(.20f+.55f*recoil,Mathf.Max(.79f*recoil,.85f*finish),.48f*recoil+.20f*finish);
            a.Fingers();b.Fingers();
        }

        // Anchors are evaluated on the opponent after its spine and head have moved.
        internal Vector3 FrostGripSite(bool left,float chin)
        {
            var b=performers[1-Attacker];
            Vector3 across=(b.Joint(8)-b.Joint(5)).normalized*(left?-1:1);
            Vector3 waist=Vector3.Lerp(b.Joint(0),b.Joint(1),.45f)+across*.135f*b.Scale
                +(b.At(Vector3.forward)-b.Hip).normalized*.065f*b.Scale;
            Vector3 cheek=Vector3.Lerp(b.Joint(3),b.Joint(4),left?.47f:.21f)
                +across*(left?.075f:.087f)*b.Scale+(b.At(Vector3.forward)-b.Hip).normalized*.070f*b.Scale;
            if(frostPinAmount>0)
            {
                // The actual eye line follows head motion on the selected avatar.
                // Place the wrists outside the cheeks so the fingers wrap around them.
                float side=left?-1:1;
                Vector3 jaw=b.EyeCenter+(b.FaceRight*side*(left?1.74f:1.82f)+b.FaceForward*.25f
                    -b.FaceUp*(left?.81f:1.09f))*b.EyeSpan;
                cheek=Vector3.Lerp(cheek,jaw,frostPinAmount);
            }
            return Vector3.Lerp(waist,cheek,chin);
        }

        static float SolidLow(DuelPerformanceRig rig)
        {
            float head=rig.Joint(4).y-.105f*rig.Scale;
            return Mathf.Min(Mathf.Min(rig.ShoeHeight(true),rig.ShoeHeight(false)),
                Mathf.Min(head,Mathf.Min(rig.Hip.y-.14f*rig.Scale,rig.Joint(2).y-.115f*rig.Scale)));
        }

        // In the portrait both elbows open before the wrists arrive at the temples.
        // The left hand then opens towards the lens; the right hand folds to the collar.
        static void PoseFrostOpening(DuelPerformanceRig a,float f,out Vector3 thrust,out float palm)
        {
            Vector3 across=Vector3.ProjectOnPlane(a.Joint(8)-a.Joint(5),Vector3.up).normalized;
            Vector3 front=Vector3.Cross(across,Vector3.up);
            thrust=(front*.88f-across*.47f+Vector3.up*.14f).normalized;
            palm=Window(51,57,68,75,f);
            if(f<=23 || f>=76)return;
            Vector3 eyes=a.EyeCenter;
            float width=a.ShoulderSpan;
            for(int side=0;side<2;side++)
            {
                bool left=side==0;
                Vector3 outside=across*(left?-1:1);
                float gather=Window(left?27:23,left?39:31,50,58,f);
                float charge=Ease(left?33:30,left?47:44,f);
                int shoulder=left?5:8;
                // An outside arc leaves the fringe and cheeks clear, even on a large-headed VRM.
                Vector3 temple=eyes+outside*(Mathf.Lerp(1.10f,left?.74f:.67f,charge)*width)
                    +Vector3.up*(Mathf.Lerp(left?-.26f:.04f,left?.21f:-.02f,charge)*width)
                    +front*(Mathf.Lerp(.73f,left?.24f:.29f,charge)*width);
                Vector3 elbow=(outside*.54f+Vector3.up*Mathf.Lerp(.31f,.85f,charge)+front*1.02f).normalized;
                if(gather>0)a.Reach(left,temple,gather,left?.52f:.59f,left?13:19,elbow);
                if(palm<=0)continue;
                Vector3 goal=left?a.Joint(shoulder)+thrust*(.975f*a.ArmReach(true)):
                    Vector3.Lerp(a.Joint(2),a.Joint(3),.67f)+across*(.31f*width)+front*(.72f*width);
                Vector3 lowElbow=outside*.72f-Vector3.up*.63f-front*.21f;
                a.Reach(left,goal,palm,left?.10f:.42f,left?-16:21,Vector3.Slerp(elbow,lowElbow,palm));
            }
        }

        void PoseFrost(float age)
        {
            float f=FrostIn+age*30;
            var a=performers[Attacker]; var b=performers[1-Attacker];
            a.BeginSample(age);b.BeginSample(age);
            float wrap=Window(82,90,131,142,f),clasp=Window(173,185,278,284,f);
            float prone=PronePose(f),seat=SeatedPose(f);
            frostPinAmount=seat;
            float ap=1-Mathf.Max(AirWindow(84,92,119,123,f),Mathf.Max(AirWindow(169,177,246,250,f),AirWindow(279,284,293,297,f)));
            float bp=1-Mathf.Max(AirWindow(84,92,118,122,f),AirWindow(131,139,246,251,f));
            ReferenceBody(a,FrostTravel.At(f),FrostTurn.At(f),GaleFrostPoses.Frost,f,true,ap*(1-wrap)*(1-clasp)*(1-seat)*(1-Window(134,141,151,157,f)),0);
            ReferenceBody(b,FrostRivalTravel.At(f),FrostRivalTurn.At(f),GaleFrostPoses.FrostRival,f,false,bp*(1-wrap)*(1-clasp)*(1-prone),
                Window(283,291,307,318,f));
            PoseFrostOpening(a,f,out Vector3 thrust,out float palm);
            if(wrap>0)b.Move((a.At(V(.015f,.11f,.31f))-b.Hip)*wrap);
            float airClasp=clasp*(1-Ease(244,251,f));
            if(airClasp>0)
            {
                Vector3 latch=a.At(V(.115f,.44f,.30f));
                b.Move((latch-b.Joint(3))*airClasp);
            }
            LandProne(b,f,prone);
            SitOnBack(a,b,f,seat);
            float groundTogether=Window(115,121,124,133,f);
            if(groundTogether>0)
            {
                Vector3 shift=Vector3.up*((a.Floor-Mathf.Min(SolidLow(a),SolidLow(b)))*groundTogether);
                a.Move(shift);b.Move(shift);
            }
            float hands=Window(136,143,151,157,f);
            if(hands>0)
            {
                float room=a.Floor+.055f*a.Scale+.89f*a.ArmReach(true);
                float shoulder=Mathf.Lerp(a.Joint(5).y,a.Joint(8).y,.5f);
                a.Move(Vector3.up*((room-shoulder)*hands));
                for(int k=0;k<2;k++)
                {
                    Vector3 floor=a.Joint(k==0?5:8)+direction*(.065f*a.Scale);
                    floor.y=a.Floor+.065f*a.Scale;
                    a.Reach(k==0,floor,hands,.04f,k==0?-44:44);
                }
            }
            a.FollowGripFrame(b.HeadOrientation,Window(241,246,252,256,f)*clasp);
            float lockWeight=Mathf.Max(wrap,clasp);
            if(lockWeight>0)
            {
                Vector3 left=FrostGripSite(true,clasp),right=FrostGripSite(false,clasp);
                a.Reach(true,left,lockWeight,.59f,-24);
                a.Reach(false,right,lockWeight,.63f,26);
                float follow=Window(222,230,252,256,f);
                if(follow>0)
                {
                    // The rider follows the captured shoulders while both rotate.
                    // Once seated, her weight is carried by the opponent's back.
                    Vector3 shift=((left-a.Joint(7))+(right-a.Joint(10)))*.5f;
                    a.Move(Vector3.ClampMagnitude(shift,.53f*a.Scale)*follow);
                    a.Reach(true,left,lockWeight,.59f,-24);
                    a.Reach(false,right,lockWeight,.63f,26);
                    // Transport the remaining grip error as a rigid pair. In flight
                    // the captive follows the wrists; at landing the mat takes her
                    // weight and the rider follows through into the seat instead.
                    Vector3 residual=((left-a.Joint(7))+(right-a.Joint(10)))*(.5f*follow);
                    float onMat=Ease(248,251,f);
                    b.Move(-residual*(1-onMat));
                    a.Move(residual*onMat);
                }
            }
            a.Fingers();b.Fingers();
            float slam=Mathf.Max(Window(117,121,125,133,f),Window(246,250,266,278,f));
            a.SetFace(.24f+.51f*clasp,.27f*clasp,.31f*Window(51,56,63,69,f)+.18f*slam);
            b.SetFace(.20f+.42f*clasp,Mathf.Max(.87f*slam,.45f*clasp),.53f*Mathf.Max(slam,clasp));
            if(f>23 && f<76)
            {
                Vector3 right=Vector3.ProjectOnPlane(a.Joint(8)-a.Joint(5),Vector3.up).normalized;
                Vector3 front=Vector3.Cross(right,Vector3.up);
                for(int hand=0;hand<2;hand++)
                {
                    bool left=hand==0;
                    Vector3 outside=left?-right:right;
                    float fold=Window(left?27:23,left?40:34,50,56,f)*(1-palm);
                    Vector3 inward=(-outside*.60f-Vector3.up*.65f-front*.46f).normalized;
                    Vector3 fingers=Vector3.ProjectOnPlane(-outside*.68f-front*.40f+Vector3.up*.49f,inward).normalized;
                    a.PresentPalm(left,inward,fingers,fold,0);
                }
                Vector3 normal=(thrust*.67f+Vector3.up*.75f).normalized;
                a.PresentPalm(true,normal,Vector3.ProjectOnPlane(thrust-right*.73f,normal).normalized,palm,9);
            }
            ReturnFromFrostPin(a,b,f);
        }
    }
}
