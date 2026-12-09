using UnityEngine;

namespace DollFight
{
    sealed partial class DuelSkillAnimation
    {
        public Vector3 UltimateContactPoint
        {
            get
            {
                FighterPose target = poses[1 - Attacker];
                if (GaleCut) return GaleStrikeTarget(GaleStrikes[GaleStrikes.Length-1]);
                if (FrostCut) return target.Joint(2);
                if (AlternateCut) return target.Joint(StoneThrow ? 1 : 2);
                return target.At(0, StoneThrow ? -.39f : .20f, .10f);
            }
        }

        void PoseArc(float time)
        {
            var dancer = poses[Attacker];
            var target = poses[1 - Attacker];
            float entry = Ease(0, .23f, time);
            float draw = Wave(.10f, .57f, 1.20f, time);
            float coil = Wave(.43f, .94f, 1.41f, time);
            float flight = Wave(1.00f, 1.87f, 2.56f, time);
            float knee = Wave(1.10f, 1.57f, 2.16f, time);
            float reach = Wave(2.14f, ImpactAt, 3.48f, time);
            float settle = Ease(3.49f, 4.36f, time);
            float landing = Wave(2.35f, 2.59f, 2.91f, time);
            float victimAir = Wave(ImpactAt, 3.17f, 3.84f, time);
            float escape = Ease(ImpactAt, 3.85f, time);
            float victimFall = Wave(3.55f, 3.88f, 4.47f, time);
            Vector3 side = Vector3.Cross(Vector3.up, direction);
            float gap = Mathf.Lerp(pairDistance, Mathf.Max(pairDistance, .88f), entry);

            Vector3 launch = pairCenter - direction * (gap * .5f + .14f * coil) - side * .13f;
            Vector3 advance = direction * (.39f * Ease(1.04f, 2.69f, time) - .17f * settle);
            Vector3 hip = launch + advance + side * (-.17f * coil + .22f * flight);
            hip.y = dancer.Origin.y + (-.14f * coil + .75f * flight - .14f * landing + .042f * settle) * dancer.Scale;
            float turn = 351 * Ease(.93f, 2.25f, time) + 9 * Ease(2.25f, 2.62f, time);
            Vector3 facing = Quaternion.AngleAxis(turn, Vector3.up) * direction;
            dancer.Body(hip, facing, new Vector3(-10 * entry + 23 * coil - 13 * flight + 16 * reach,
                12 * draw, -12 * draw + 19 * flight - 10 * reach), entry);
            dancer.TurnTorso(new Vector3(7 * coil - 12 * flight, -24 * draw + 28 * reach, 18 * coil - 15 * flight));
            dancer.TiltHead(-13 * draw + 12 * reach, 24 * draw - 13 * flight);
            dancer.Hand(true, dancer.At(-.29f + .43f * draw - .26f * flight, .43f + .16f * draw + .34f * flight - .12f * settle,
                .27f + .41f * reach), entry);
            dancer.Hand(false, dancer.At(.28f + .32f * flight - .18f * reach, .25f + .56f * knee + .22f * reach,
                .23f - .17f * coil + .37f * reach), entry);
            dancer.TurnPalm(true, -38 * draw + 31 * reach, -16 * flight);
            dancer.TurnPalm(false, 32 * draw - 28 * flight, 22 * reach);
            dancer.ShapeHands(Mathf.Clamp01(.61f * draw + .15f * settle), Mathf.Clamp01(.72f * coil + .19f * settle));

            Vector3 leftPlant = launch + advance - side * (.17f * dancer.Scale) + direction * (.23f * dancer.Scale);
            Vector3 rightPlant = launch + advance + side * (.16f * dancer.Scale) - direction * (.24f * dancer.Scale);
            dancer.GuideFoot(true, Vector3.Lerp(leftPlant, dancer.At(-.25f, 0, .26f + .28f * knee), flight),
                .72f * flight + .18f * knee, 29 * knee + 12 * flight, entry);
            dancer.GuideFoot(false, Vector3.Lerp(rightPlant, dancer.At(.23f, 0, -.36f), flight),
                .71f * flight, -24 * flight, entry);

            Vector3 targetHip = pairCenter + direction * (gap * .5f + 1.38f * escape) + side * (.43f * escape);
            targetHip.y = target.Origin.y + (.96f * victimAir - .45f * victimFall) * target.Scale;
            Vector3 targetFacing = Quaternion.AngleAxis(-33 * victimAir + 19 * victimFall, Vector3.up) * -direction;
            target.Body(targetHip, targetFacing, new Vector3(-56 * victimAir - 36 * victimFall,
                18 * victimAir, -39 * victimAir + 17 * victimFall), entry);
            target.TurnTorso(new Vector3(-18 * victimAir, 10 * victimFall, 16 * victimAir));
            target.TiltHead(-20 * victimAir + 10 * victimFall, 14 * victimAir);
            target.Hand(true, target.At(-.25f - .36f * victimAir, .26f + .32f * victimAir - .24f * victimFall,
                .23f - .29f * victimAir), entry);
            target.Hand(false, target.At(.27f + .40f * victimAir, .25f + .21f * victimAir - .28f * victimFall,
                .19f - .29f * victimAir), entry);
            target.Feet(.18f + .34f * victimFall + .13f * victimAir, -.26f - .11f * victimAir,
                .89f * victimAir, .79f * victimAir, entry);
            target.ShapeHands(.35f * victimFall, .42f * victimFall);
            Vector3 contact = UltimateContactPoint - direction * (.09f * dancer.Scale);
            if (UltimateArt.Style == DuelUltimateStyle.Gale)
            {
                // Both open palms drive through the target as the front foot plants.
                float thrust = Wave(2.44f, ImpactAt, 3.20f, time);
                dancer.Hand(true, contact - side * (.12f * dancer.Scale), thrust);
                dancer.Hand(false, contact + side * (.12f * dancer.Scale), thrust);
                dancer.TurnPalm(true, -23 * thrust, -50 * thrust);
                dancer.TurnPalm(false, 23 * thrust, -50 * thrust);
            }
            else if (UltimateArt.Style == DuelUltimateStyle.Frost)
            {
                // Two alternating jabs cover the landing before the rising kick.
                float left = Wave(2.03f, 2.19f, 2.36f, time);
                float right = Wave(2.23f, 2.39f, 2.53f, time);
                float kick = Wave(2.47f, ImpactAt, 3.09f, time);
                dancer.Hand(true, contact + Vector3.up * .09f, left);
                dancer.Hand(false, contact, right);
                dancer.ShapeHands(.65f + .35f * left, .65f + .35f * right);
                dancer.Kick(Vector3.Lerp(dancer.Ankle(false), contact, kick), .25f * dancer.Scale, kick);
            }
            dancer.GroundToFloor();
            target.GroundToFloor();
        }

        void PoseStone(float time)
        {
            var lifter = poses[Attacker];
            var target = poses[1 - Attacker];
            float entry = Ease(0, .25f, time);
            float riseFoot = Wave(.13f, .70f, StoneStomp, time);
            float compress = Wave(.94f, 1.09f, 1.49f, time);
            float gather = Ease(1.00f, 1.73f, time);
            float lift = Wave(1.47f, 2.24f, ImpactAt, time);
            float throwForward = Ease(2.24f, ImpactAt + .22f, time);
            float follow = Wave(2.38f, ImpactAt + .06f, 3.55f, time);
            float drop = Wave(2.66f, ImpactAt + .045f, 4.16f, time);
            float recovery = Ease(3.79f, 4.57f, time);
            Vector3 side = Vector3.Cross(Vector3.up, direction);
            float gap = Mathf.Lerp(pairDistance, Mathf.Max(.55f, pairDistance - .25f), gather);
            Vector3 targetHip = pairCenter + direction * (gap * .50f + 1.48f * throwForward - .10f * lift) +
                side * (.45f * throwForward + .16f * lift);
            targetHip.y = target.Origin.y + (1.12f * lift - .52f * drop) * target.Scale;
            target.Body(targetHip, -direction, new Vector3(-71 * lift - 50 * drop, 30 * lift + 38 * follow,
                57 * lift - 19 * drop), entry);
            target.TurnTorso(new Vector3(13 * lift - 19 * drop, 12 * follow, 18 * lift));
            target.TiltHead(-19 * lift + 17 * drop, -20 * lift);
            target.Hand(true, target.At(-.29f - .18f * lift, .30f + .15f * lift - .39f * drop, .23f + .15f * drop), entry);
            target.Hand(false, target.At(.29f + .22f * lift, .26f + .19f * lift - .37f * drop, .21f + .11f * drop), entry);
            target.TurnPalm(true, -29 * lift, -14 * drop);
            target.TurnPalm(false, 37 * lift, -11 * drop);
            target.GuideFoot(true, target.At(-.19f, 0, .19f + .44f * drop + .30f * lift),
                .93f * lift, -19 * lift, entry);
            target.GuideFoot(false, target.At(.23f, 0, -.22f - .17f * drop - .24f * lift),
                1.02f * lift, 27 * lift, entry);
            target.ShapeHands(.22f * gather, .17f * gather);

            Vector3 stance = pairCenter - direction * (gap * .50f - .23f * follow + .16f * recovery);
            Vector3 lifterHip = stance - side * (.15f * riseFoot - .12f * lift);
            lifterHip.y = lifter.Origin.y + (-.14f * riseFoot - .24f * compress + .29f * lift -
                .23f * follow + .066f * recovery) * lifter.Scale;
            lifter.Body(lifterHip, direction, new Vector3(-10 * entry + 20 * compress - 29 * lift + 35 * follow,
                -19 * riseFoot + 28 * follow, -18 * riseFoot - 11 * lift + 13 * follow), entry);
            lifter.TurnTorso(new Vector3(13 * compress - 19 * lift + 21 * follow,
                -10 * riseFoot + 23 * lift, 15 * riseFoot - 7 * follow));
            lifter.TiltHead(17 * compress - 24 * lift + 12 * follow, -13 * riseFoot);
            float hold = Window(1.07f, 1.75f, 2.20f, 2.54f, time);
            Vector3 hipHold = target.Joint(0) - direction * .12f;
            Vector3 waistHold = Vector3.Lerp(target.Joint(0), target.Joint(2), .38f) - direction * .10f;
            lifter.Hand(true, Vector3.Lerp(lifter.At(-.33f - .25f * riseFoot, .30f - .22f * follow, .23f + .14f * follow),
                hipHold - side * .12f, hold), entry);
            lifter.Hand(false, Vector3.Lerp(lifter.At(.28f + .18f * riseFoot, .30f - .27f * follow, .26f + .29f * follow),
                waistHold + side * .12f, hold), entry);
            lifter.TurnPalm(true, -30 * hold + 24 * follow, -21 * lift);
            lifter.TurnPalm(false, 38 * hold - 30 * follow, 15 * follow);
            lifter.ShapeHands(.84f * hold, .72f * hold);
            Vector3 planted = stance + direction * (.20f + .06f * follow);
            lifter.GuideFoot(true, planted - side * (.31f + .28f * riseFoot),
                .51f * riseFoot, -27 * riseFoot + 10 * compress, entry);
            lifter.GuideFoot(false, stance + side * .24f - direction * .34f, 0, 0, entry);
            target.GroundToFloor();
            lifter.GroundToFloor();
        }

        static float Window(float from, float hold, float release, float until, float time) =>
            Ease(from, hold, time) * (1 - Ease(release, until, time));

        void PositionUltimateCamera(Camera camera, float time)
        {
            if (StoneThrow) StoneCamera(camera, time);
            else EmberCamera(camera, time);
        }

        void EmberCamera(Camera camera, float t)
        {
            FighterPose source = poses[Attacker], target = poses[1 - Attacker];
            if (t < .81f)
            {
                float u = Ease(0, .81f, t);
                Vector3 focus = Vector3.Lerp(source.Joint(2), source.Joint(4), .56f) + direction * .18f;
                PlaceShot(camera, focus, 1.93f - .22f * u, .92f + .13f * u, .17f + .05f * u, 43, -4, 0);
            }
            else if (t < 1.96f)
            {
                float u = Ease(.81f, 1.96f, t);
                Vector3 focus = Vector3.Lerp(source.Joint(0), target.Joint(0), .37f) + Vector3.up * (.04f + .10f * u);
                PlaceShot(camera, focus, 3.30f + .18f * u, -1.33f + .87f * u, -.37f + .38f * u, 49, 3, 0);
            }
            else if (t < 3.23f)
            {
                float u = Ease(1.96f, 3.23f, t);
                float hit = Wave(ImpactAt, ImpactAt + .048f, ImpactAt + .22f, t);
                Vector3 focus = (source.Joint(0) + target.Joint(0)) * .5f + Vector3.up * .35f;
                PlaceShot(camera, focus, 3.25f + .68f * u, 1.17f - .38f * u, .97f - .10f * hit, 46 + u * 2, -4 + hit * 4, 0);
            }
            else
            {
                float u = Ease(3.23f, Duration, t);
                Vector3 focus = (source.Joint(0) + target.Joint(0)) * .5f + Vector3.up * .15f;
                PlaceShot(camera, focus, 4.61f - .36f * u, -.90f + .51f * u, .73f, 44, 0, Ease(4.27f, Duration, t));
            }
        }

        void StoneCamera(Camera camera, float t)
        {
            FighterPose source = poses[Attacker], target = poses[1 - Attacker];
            if (t < 1.14f)
            {
                float u = Ease(0, 1.14f, t);
                Vector3 focus = (source.Ankle(true) * .72f + source.Ankle(false) * .28f) + Vector3.up * .27f;
                PlaceShot(camera, focus, 1.77f - .16f * u, -.83f + .26f * u, .24f - .15f * u, 41, -6, 0);
            }
            else if (t < 1.98f)
            {
                float u = Ease(1.14f, 1.98f, t);
                Vector3 focus = Vector3.Lerp(source.Joint(2), target.Joint(2), .48f) + Vector3.up * .10f;
                PlaceShot(camera, focus, 2.51f + .58f * u, 1.15f - .77f * u, .13f + .24f * u, 47, 4, 0);
            }
            else if (t < 3.22f)
            {
                float u = Ease(1.98f, 3.22f, t);
                float hit = Wave(ImpactAt, ImpactAt + .037f, ImpactAt + .23f, t);
                Vector3 focus = Vector3.Lerp(source.Joint(0), target.Joint(0), .56f) + Vector3.up * .22f;
                PlaceShot(camera, focus, 3.60f + .36f * u, -.92f + .82f * u, 2.25f - .37f * u - .14f * hit, 51, -3 + 5 * hit, 0);
            }
            else
            {
                float u = Ease(3.22f, Duration, t);
                Vector3 focus = (source.Joint(0) + target.Joint(0)) * .5f + Vector3.up * .24f;
                PlaceShot(camera, focus, 4.70f - .38f * u, 1.02f - .56f * u, .49f + .20f * u, 43, 0, Ease(4.45f, Duration, t));
            }
        }

        void PlaceShot(Camera camera, Vector3 focus, float distance, float pan, float height, float lens, float roll, float exit)
        {
            Vector3 position = focus + cameraSide * distance + direction * pan + Vector3.up * height;
            if (AlternateCut) position.y = Mathf.Max(position.y,poses[Attacker].Floor+.13f);
            Quaternion rotation = Quaternion.LookRotation(focus - position, Vector3.up) * Quaternion.Euler(0, 0, roll);
            camera.transform.SetPositionAndRotation(Vector3.Lerp(position, cameraPosition, exit),
                Quaternion.Slerp(rotation, cameraRotation, exit));
            camera.fieldOfView = Mathf.Lerp(lens, cameraFov, exit);
        }
    }
}
