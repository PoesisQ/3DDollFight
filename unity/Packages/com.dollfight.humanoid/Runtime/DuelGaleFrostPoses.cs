using UnityEngine;

namespace DollFight
{
    sealed partial class DuelSkillAnimation
    {
        // All four targets are local to the performer. Wrist poles, planted soles and
        // opponent-relative contact points are solved after these silhouette keys.
        static class GaleFrostPoses
        {
            static readonly Shape Star = S(V(-.62f,.48f,.04f),V(.62f,.61f,-.05f),V(-.21f,-.48f,.13f),V(.22f,-.41f,-.21f),V(-10,18,-13));
            static readonly Shape Split = S(V(-.47f,.76f,-.08f),V(.59f,.11f,.11f),V(-.18f,-.31f,.50f),V(.19f,-.43f,-.22f),V(-13,-24,10));
            static readonly Shape Touchdown = S(V(-.29f,-.37f,.51f),V(.60f,.63f,-.29f),V(-.19f,-.60f,.25f),V(.19f,-.38f,-.24f),V(23,-29,-11));
            static readonly Shape Absorb = S(V(-.29f,-.39f,.51f),V(.54f,.54f,-.20f),V(-.18f,-.48f,.27f),V(.18f,-.34f,-.19f),V(28,-22,-8));
            static readonly Shape PushOff = S(V(-.27f,-.22f,.41f),V(.48f,.55f,-.18f),V(-.18f,-.62f,.20f),V(.17f,-.51f,-.17f),V(18,-19,-7));
            static readonly Shape DriveKnee = S(V(-.31f,.64f,.23f),V(.42f,.17f,-.26f),V(-.15f,-.78f,-.10f),V(.18f,-.27f,.46f),V(-8,-24,11));
            static readonly Shape SwitchKnee = S(V(-.43f,.18f,-.30f),V(.24f,.66f,.25f),V(-.16f,-.26f,.46f),V(.16f,-.76f,-.10f),V(-6,23,-12));
            static readonly Shape Chamber = S(V(-.18f,.51f,.32f),V(.31f,.65f,.07f),V(-.16f,-.31f,.26f),V(.17f,-.38f,.01f),V(12,-18,-6));
            static readonly Shape FinishKick = S(V(-.29f,.60f,.27f),V(.38f,.19f,-.19f),V(-.16f,-.39f,.04f),V(.19f,.27f,.69f),V(-12,26,-9));
            static readonly Shape Sprawl = S(V(-.49f,.48f,-.23f),V(.46f,.41f,-.07f),V(-.18f,-.71f,.17f),V(.20f,-.64f,-.15f),V(-8,18,9));
            static readonly Shape Kneel = S(V(-.31f,-.17f,.46f),V(.28f,.19f,.36f),V(-.16f,-.56f,.29f),V(.17f,-.40f,-.24f),V(17,11,-7));
            static readonly Shape Gather = S(V(-.24f,.39f,.22f),V(.22f,.58f,.23f),V(-.16f,-.82f,.13f),V(.16f,-.82f,-.15f),V(5,8,4));
            static readonly Shape Crown = S(V(-.24f,.72f,.12f),V(.25f,.68f,.10f),V(-.16f,-.83f,.13f),V(.16f,-.82f,-.15f),V(-7,15,-8));
            static readonly Shape OpenPalm = S(V(-.24f,.53f,.61f),V(.12f,.38f,.24f),V(-.21f,-.82f,.11f),V(.19f,-.82f,-.23f),V(4,-23,7));
            static readonly Shape Cinch = S(V(-.19f,.32f,.41f),V(.20f,.25f,.44f),V(-.16f,-.40f,.20f),V(.18f,-.40f,-.09f),V(14,-4,-8));
            static readonly Shape Handstand = S(V(-.26f,.91f,.01f),V(.28f,.90f,-.04f),V(-.18f,-.59f,.22f),V(.19f,-.68f,-.11f),V(-10,9,-6));
            static readonly Shape Butterfly = S(V(-.41f,.38f,.40f),V(.46f,.30f,.22f),V(-.20f,-.20f,.41f),V(.20f,-.15f,.38f),V(11,-3,6));
            static readonly Shape Pin = S(V(-.23f,.28f,.45f),V(.25f,.32f,.43f),V(-.18f,-.39f,.29f),V(.18f,-.38f,.07f),V(10,-5,-4));
            static readonly Shape AirCapture = S(V(-.36f,.42f,.36f),V(.44f,.31f,.26f),V(-.17f,-.53f,-.22f),V(.19f,-.49f,-.26f),V(7,-7,3));
            static readonly Shape DeckProne = S(V(-.35f,.57f,.24f),V(.38f,.53f,.26f),V(-.17f,-.79f,-.20f),V(.18f,-.74f,-.25f),V(-12,2,-3));
            static readonly Shape Rider = S(V(-.22f,.19f,.44f),V(.24f,.21f,.46f),V(-.20f,-.09f,.79f),V(.21f,.02f,.77f),V(13,-5,2));
            static readonly Shape Fold = S(V(-.20f,.22f,.39f),V(.22f,.30f,.39f),V(-.155f,-.36f,.08f),V(.16f,-.38f,.13f),V(9,-2,-2));
            static readonly Shape Salute = S(V(-.30f,.32f,.05f),V(.19f,.73f,.10f),V(-.17f,-.86f,.05f),V(.17f,-.82f,-.19f),V(-7,22,7));

            internal static readonly Gestures Gale = new Gestures((28,Drive),(33,Star),(38,Split),(43,Star),(49,Overhead),
                (54,Touchdown),(59,Absorb),(68,Touchdown),(76,PushOff),(83,DriveKnee),(89,FinishKick),(96,DriveKnee),
                (101,SwitchKnee),(105,DriveKnee),(109,DriveKnee),(114,Guard),(119,SwitchKnee),(125,Split),(130,Handstand),(135,Handstand),
                (139,Split),(147,Star),(154,Chamber),(160,FinishKick),(163,SwitchKnee),(168,Split),(174,Chamber),
                (178,Chamber),(182,FinishKick),(196,FinishKick),(205,Star),(216,Kneel),(225,Guard),(270,Guard));
            internal static readonly Gestures GaleRival = new Gestures((28,Guard),(86,Guard),(90,HitRight),(97,HitLeft),
                (105,HitRight),(112,HitLeft),(120,Tuck),(126,HitRight),(133,Tuck),(139,Sprawl),(153,Drag),
                (160,Sprawl),(170,HitLeft),(183,Sprawl),(197,Sprawl),(208,Wide),(219,Down),(246,Down),(258,Kneel),(270,Guard));
            internal static readonly Gestures Frost = new Gestures((23,Guard),(29,Gather),(39,Crown),(43,Crown),(49,Crown),
                (54,OpenPalm),(59,OpenPalm),(68,OpenPalm),(75,Drive),(79,Kneel),(88,Cinch),(100,Cinch),(115,Tuck),
                (123,Cinch),(134,Handstand),(145,Handstand),(153,Kneel),(163,Wide),(171,Drive),(178,Overhead),
                (187,Cinch),(197,Cinch),(223,Cinch),(239,Cinch),(246,Pin),(250,Rider),(277,Rider),(282,Fold),(286,Fold),(290,Tuck),
                (296,Kneel),(306,Guard),(315,Salute),(322,Salute),(327,Guard));
            internal static readonly Gestures FrostRival = new Gestures((23,Guard),(79,Guard),(89,HitLeft),(103,Tuck),
                (118,Butterfly),(127,Tuck),(139,Butterfly),(149,Sprawl),(163,Down),(177,Butterfly),(190,AirCapture),
                (222,AirCapture),(242,AirCapture),(250,DeckProne),(278,DeckProne),(288,DeckProne),(307,DeckProne),(317,Kneel),(327,Guard));
        }
    }
}
