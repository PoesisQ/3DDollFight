using UnityEngine;

namespace DollFight
{
    sealed partial class DuelUltimateStage
    {
        readonly Vector3[] forgeLamps = new Vector3[8];

        static void AssignSurface(Material material, string name)
        {
            string path = "DollFight/UltimateMaterials/" + name;
            material.SetTexture("_BaseTex", Resources.Load<Texture2D>(path + "-color"));
            material.SetTexture("_DetailTex", Resources.Load<Texture2D>(path + "-normal"));
            material.SetTexture("_SurfaceTex", Resources.Load<Texture2D>(path + "-surface"));
        }

        void BuildSky()
        {
            Vector3 a = new Vector3(-18,-5,-18), b = new Vector3(18,-5,-18);
            Vector3 c = new Vector3(18,18,-18), d = new Vector3(-18,18,-18);
            Vector3 e = new Vector3(-18,-5,18), f = new Vector3(18,-5,18);
            Vector3 g = new Vector3(18,18,18), h = new Vector3(-18,18,18);
            skyBox.Quad(a,b,c,d,Color.white);
            skyBox.Quad(b,f,g,c,Color.white);
            skyBox.Quad(f,e,h,g,Color.white);
            skyBox.Quad(e,a,d,h,Color.white);
            skyBox.Quad(d,c,g,h,Color.white);
            skyBox.Upload();
        }

        void BuildBackdrop(bool ember)
        {
            set.Begin();
            if (ember) BuildForge();
            else BuildStoneCourt();
            set.Upload();
        }

        void BuildForge()
        {
            var stone = new Color(.48f, .45f, .48f);
            var pilaster = new Color(.57f, .41f, .34f);
            var bronze = new Color(.86f, .49f, .21f);
            Ring(3.12f, .078f, -.012f, .011f, bronze);
            Ring(4.63f, .62f, -.054f, .15f, stone);
            Ring(5.31f, .67f, -.043f, .32f, pilaster);
            Ring(6.31f, 1.35f, -.10f, .55f, stone);
            for (int bay = 0; bay < forgeLamps.Length; bay++)
            {
                float angle = bay * (Mathf.PI * .25f) + .18f;
                Vector3 radial = Polar(angle);
                Vector3 beam = 7.6f * radial;
                Vector3 across = Vector3.Cross(Vector3.up, radial);
                for (int support = -1; support <= 1; support += 2)
                {
                    Vector3 feet = beam + across * (support * 1.29f);
                    Box(feet + Vector3.up * .24f, radial, .75f, .48f, .84f, stone);
                    Box(feet + Vector3.up * 1.61f, radial, .48f, 2.58f, .53f, pilaster);
                    Box(feet + Vector3.up * 2.96f, radial, .72f, .26f, .74f, stone);
                    Box(feet + Vector3.up * 1.11f, radial, .53f, .13f, .62f, bronze);
                    Box(feet + Vector3.up * 2.16f, radial, .52f, .09f, .57f, bronze);
                }
                Box(beam + Vector3.up * 3.16f, radial, 3.69f, .37f, .77f, stone);
                Box(beam + Vector3.up * 3.45f, radial, 4.14f, .19f, 1.01f, pilaster);
                Box(beam + Vector3.up * 3.58f, radial, 4.46f, .12f, 1.15f, stone * .78f);
                for (int panel = -1; panel <= 1; panel++)
                {
                    Vector3 wall = beam + radial * 1.18f + across * (panel * 1.04f);
                    float height = 2.34f + Noise(bay * 3 + panel + 30) * .65f;
                    Box(wall + Vector3.up * (height * .5f), radial, 1.03f, height, .52f, stone * .52f);
                }
                Vector3 lamp = radial * 5.24f;
                Box(lamp + Vector3.up * .20f, radial, .75f, .40f, .75f, stone);
                Box(lamp + Vector3.up * .51f, radial, .38f, .31f, .38f, pilaster);
                Box(lamp + Vector3.up * .73f, radial, .58f, .15f, .58f, bronze);
                forgeLamps[bay] = lamp + Vector3.up * .80f;
            }
        }

        void BuildStoneCourt()
        {
            var granite = new Color(.51f, .57f, .61f);
            var seam = new Color(.46f, .42f, .35f);
            Ring(3.17f, .10f, -.025f, .015f, seam);
            Ring(3.88f, .21f, -.040f, .027f, granite * .67f);
            Ring(4.43f, .43f, -.06f, .13f, granite);
            Ring(4.97f, .57f, -.02f, .29f, granite * .81f);
            Ring(5.61f, .68f, .03f, .54f, granite * .72f);
            for (int sector = 0; sector < 12; sector++)
            {
                float a = sector * (Mathf.PI / 6);
                Vector3 radial = Polar(a);
                Vector3 across = Vector3.Cross(Vector3.up, radial);
                Vector3 basePosition = radial * 5.80f;
                var shade = granite * (.76f + .18f * Noise(sector + 60));
                Box(basePosition + Vector3.up * .31f, radial, 1.07f, .54f, .79f, shade);
                Box(basePosition + Vector3.up * .63f, radial, .85f, .16f, .60f, granite);
                for (int tier = 0; tier < 4; tier++)
                    Box(basePosition + Vector3.up * (.81f + .29f * tier) + across * (.045f * (tier & 1)),
                        radial, .61f - .032f * tier, .28f, .44f, shade * (1.06f - .077f * tier));
                Box(basePosition + Vector3.up * 1.86f, radial, .78f, .15f, .55f, granite);
                Box(basePosition + across * 1.41f + Vector3.up * .91f, radial, 2.20f, .16f, .24f, seam);
                for (int peak = 0; peak < 2; peak++)
                {
                    int seed = sector * 2 + peak;
                    Vector3 position = Polar(a + peak * .24f) * (7.35f + peak * 1.63f);
                    float height = 1.62f + 2.65f * Noise(seed + 87);
                    position.y = height * .40f;
                    Stone(set, position, new Vector3(1.10f + .82f * Noise(seed + 2), height * .62f, 1.33f),
                        Quaternion.Euler(4 + seed, seed * 21f, -24 + seed * 2.1f), shade * .81f, seed + 34);
                }
            }
        }

        void Ring(float radius, float width, float floorY, float top, Color color)
        {
            const int segments = 64;
            for (int i = 0; i < segments; i++)
            {
                Vector3 a = Polar(i * Mathf.PI * 2 / segments), b = Polar((i + 1) * Mathf.PI * 2 / segments);
                float outer = radius + width;
                Vector3 innerA = radius * a + Vector3.up * top, innerB = radius * b + Vector3.up * top;
                Vector3 outerA = outer * a + Vector3.up * top, outerB = outer * b + Vector3.up * top;
                Color tint = color * (.83f + .25f * Noise(i + 81));
                set.Quad(innerA, innerB, outerB, outerA, tint);
                set.Quad(a * radius + Vector3.up * floorY, b * radius + Vector3.up * floorY, innerB, innerA, tint * .79f);
                set.Quad(outerA, outerB, b * outer + Vector3.up * floorY, a * outer + Vector3.up * floorY, tint * .69f);
            }
        }

        void Box(Vector3 center, Vector3 radial, float width, float height, float thickness, Color stone)
        {
            Vector3 x = Vector3.Cross(Vector3.up, radial) * (width * .5f);
            Vector3 y = Vector3.up * (height * .5f), z = radial * (thickness * .5f);
            Vector3 a = center - x - y - z, b = center + x - y - z;
            Vector3 c = center + x + y - z, d = center - x + y - z;
            Vector3 e = a + 2 * z, f = b + 2 * z, g = c + 2 * z, h = d + 2 * z;
            set.Quad(a, d, c, b, stone);
            set.Quad(b, c, g, f, stone * .87f);
            set.Quad(f, g, h, e, stone * .79f);
            set.Quad(e, h, d, a, stone * .90f);
            set.Quad(d, h, g, c, stone * 1.06f);
        }
    }
}
