using System;
using UnityEngine;
using UnityEngine.Rendering;

namespace DollFight
{
    // A temporary world-space set lit around the actual pair. Each material uses
    // a single batched mesh so the effects never add another camera or physics step.
    sealed partial class DuelUltimateStage : IDisposable
    {
        const int Layer = 26;
        const int FighterLayers = (1 << 8) | (1 << 10) | (1 << 12) | (1 << 13);
        static readonly int Ground = Shader.PropertyToID("_Ground"), Theme = Shader.PropertyToID("_Theme");
        static readonly int Lamp = Shader.PropertyToID("_Lamp");
        static readonly int Pulse = Shader.PropertyToID("_Pulse"), FogTint = Shader.PropertyToID("_FogTint");
        static readonly int FighterA = Shader.PropertyToID("_FighterA"), FighterB = Shader.PropertyToID("_FighterB");
        static readonly int FootContact = Shader.PropertyToID("_FootContact");
        static readonly int DstBlend = Shader.PropertyToID("_DstBlend");
        static readonly int Age = Shader.PropertyToID("_Age");
        static readonly int Accent = Shader.PropertyToID("_Accent");
        static readonly Color Slate = new Color(.14f, .23f, .30f);
        static readonly Color Dust = new Color(.48f, .39f, .30f);

        readonly GameObject root;
        readonly Material ground, rock, ion, mist, sky;
        readonly Batch floor, set, fragments, lightStreaks, haze, skyBox;
        readonly AudioClip[] tracks;
        readonly AudioSource audio;
        readonly Light rim;
        readonly Vector3[] rockCorners = new Vector3[10];
        Camera camera;
        int oldMask, attacker;
        Color oldBackground;
        CameraClearFlags oldClear;
        CharacterUltimate art;
        bool StoneCourt => art.Style == DuelUltimateStyle.Stone;
        Vector3 origin, facing, impact, stomp;
        float hitAt;
        bool hit, stepped, audioPaused, alternateCut;
        public bool Active => camera != null;

        public DuelUltimateStage(Transform parent)
        {
            var groundShader = Resources.Load<Shader>("DollFight/Shaders/UltimateGround");
            var atmosphere = Resources.Load<Shader>("DollFight/Shaders/UltimateAtmosphere");
            var skyShader = Resources.Load<Shader>("DollFight/Shaders/UltimateSky");
            if (groundShader == null || atmosphere == null || skyShader == null || !groundShader.isSupported ||
                !atmosphere.isSupported || !skyShader.isSupported)
                return;
            root = new GameObject("Duel ultimate set") { layer = Layer };
            root.transform.SetParent(parent, false);
            ground = new Material(groundShader);
            ground.SetFloat(Ground, 1);
            rock = new Material(groundShader);
            AssignSurface(ground, "paving");
            AssignSurface(rock, "crag");
            ion = new Material(atmosphere);
            mist = new Material(atmosphere) { renderQueue = 3010 };
            sky = new Material(skyShader);
            mist.SetFloat(DstBlend, (float)BlendMode.OneMinusSrcAlpha);
            floor = new Batch(root.transform, "Engraved floor", ground, 4, 6);
            set = new Batch(root.transform, "Architectural set", rock, 14400, 21600);
            fragments = new Batch(root.transform, "Thrown rock fragments", rock, 2400, 2400);
            lightStreaks = new Batch(root.transform, "Embers and light ribbons", ion, 1800, 2700);
            haze = new Batch(root.transform, "Fog and dust", mist, 384, 720);
            skyBox = new Batch(root.transform, "Distant sky", sky, 24, 36);
            BuildSky();
            floor.Quad(new Vector3(-19, 0, -19), new Vector3(19, 0, -19),
                new Vector3(19, 0, 19), new Vector3(-19, 0, 19), Color.white);
            floor.Upload();
            var key = new GameObject("Ultimate edge light") { layer = Layer };
            key.transform.SetParent(root.transform, false);
            rim = key.AddComponent<Light>();
            rim.type = LightType.Point;
            rim.range = 4.9f;
            rim.cullingMask = FighterLayers;
            rim.shadows = LightShadows.None;
            audio = root.AddComponent<AudioSource>();
            audio.playOnAwake = false;
            audio.spatialBlend = 0;
            tracks = new[]
            {
                Resources.Load<AudioClip>("DollFight/Audio/ultimate-ember"),
                Resources.Load<AudioClip>("DollFight/Audio/ultimate-stone")
            };
            root.SetActive(false);
        }

        public void Begin(Camera view, HumanoidReplay[] actors, CharacterUltimate ultimate,
            int player, Vector3 center, Vector3 direction, float impactAt, DuelFeedback settings, bool alternate = false)
        {
            if (root == null) return;
            End();
            art = ultimate;
            alternateCut = alternate;
            attacker = player;
            facing = direction;
            hitAt = impactAt;
            hit = stepped = audioPaused = false;
            float floorY = Mathf.Min(LowestSole(actors[0]), LowestSole(actors[1]));
            origin = new Vector3(center.x, floorY - .008f, center.z);
            root.transform.SetPositionAndRotation(origin, Quaternion.identity);
            camera = view;
            oldMask = view.cullingMask;
            floor.Visible = set.Visible = skyBox.Visible = true;
            oldBackground = view.backgroundColor;
            oldClear = view.clearFlags;
            view.clearFlags = CameraClearFlags.SolidColor;
            bool ember = !StoneCourt;
            var fog = ember ? new Color(.022f, .033f, .056f) : new Color(.036f, .062f, .086f);
            view.backgroundColor = fog;
            view.cullingMask = FighterLayers | (1 << Layer) | (1 << DuelParticleDirector.ArenaFxLayer);
            ground.SetColor(FogTint, fog);
            ground.SetColor(Accent, art.color);
            sky.SetColor(Accent, art.color);
            rock.SetColor(Accent, art.color);
            ground.SetFloat(Theme, ember ? 0 : 1);
            sky.SetFloat(Theme, ember ? 0 : 1);
            rock.SetColor(FogTint, fog);
            rock.SetFloat(Theme, ember ? 0 : 1);
            rim.color = art.color;
            float alternateTheme = alternate ? (ember ? 3 : 2) : 0;
            ground.SetFloat("_CutB", alternateTheme);
            rock.SetFloat("_CutB", alternateTheme);
            sky.SetFloat("_CutB", alternateTheme);
            if (alternate) BuildAlternateSet(ember);
            else BuildBackdrop(ember);
            ResetTrails();
            fragments.Begin();
            fragments.Upload();
            root.SetActive(true);
            audio.clip = alternate ? Resources.Load<AudioClip>("DollFight/Audio/performance-" +
                (StoneCourt ? "swing" : "quake")) : tracks[StoneCourt ? 1 : 0];
            audio.priority = 24;
            audio.dopplerLevel = 0;
            if (audio.clip != null) audio.clip.LoadAudioData();
            SyncAudio(true, settings);
            if (audio.clip != null) audio.Play();
        }

        public void RecordImpact(Vector3 point)
        {
            impact = point - origin;
            hit = true;
        }

        public void RevealScan(int layers)
        {
            if (!Active || alternateCut || (layers & oldMask) == 0) return;
            camera.cullingMask |= layers & oldMask;
            floor.Visible = set.Visible = skyBox.Visible = false;
        }

        public void SyncAudio(bool playing, DuelFeedback settings)
        {
            if (!Active) return;
            audio.mute = !settings.soundEnabled;
            audio.volume = settings.volume;
            if (audioPaused == !playing) return;
            audioPaused = !playing;
            if (audioPaused) audio.Pause(); else audio.UnPause();
        }

        public void FollowScore(float age)
        {
            if (!Active || !alternateCut || audioPaused || !audio.isPlaying || audio.clip == null) return;
            int wanted = Mathf.Clamp(Mathf.RoundToInt(age * audio.clip.frequency),0,audio.clip.samples - 1);
            if (Mathf.Abs(audio.timeSamples - wanted) > audio.clip.frequency * .10f) audio.timeSamples = wanted;
        }

        public void Draw(float age, HumanoidReplay[] actors, DuelSkillAnimation motion)
        {
            if (!Active) return;
            bool ember = !StoneCourt;
            var actor = actors[attacker].Bones;
            var other = actors[1 - attacker].Bones;
            Vector3 source = actor[0].position - origin;
            Vector3 target = other[0].position - origin;
            float after = age - hitAt;
            float accent = hit ? Mathf.Exp(-Mathf.Max(0, after) * 5.3f) : .20f + .18f * Mathf.Sin(age * 4);
            ground.SetFloat(Pulse, accent);
            ion.SetFloat(Age, age);
            ground.SetVector(FighterA, FootPlacement(actor));
            ground.SetVector(FighterB, FootPlacement(other));
            ground.SetVector(FootContact, new Vector4(FootShadow(actors[attacker], 0), FootShadow(actors[attacker], 1),
                FootShadow(actors[1 - attacker], 0), FootShadow(actors[1 - attacker], 1)));
            rim.transform.localPosition = (hit ? impact : (source + target) * .50f) +
                Vector3.up * .50f - camera.transform.forward * 1.30f;
            rim.intensity = ember ? .6f + 2.7f * accent : .44f + 2.0f * accent;
            ground.SetVector(Lamp, rim.transform.localPosition + Vector3.up * .35f);
            rock.SetVector(Lamp, new Vector3(0, 3.8f, 0) - camera.transform.forward * 1.18f);
            rock.SetFloat(Pulse, accent * .63f);

            lightStreaks.Begin();
            fragments.Begin();
            haze.Begin();
            if (alternateCut)
            {
                sky.SetFloat(Age, age);
                DrawAlternateSet(ember, age, actor, other, motion);
            }
            else if (ember)
            {
                DrawEmberBackdrop(age);
                DrawEmberArcs(source, actor[7].position - origin, actor[10].position - origin, age);
                if (hit) DrawEmberBurst(after);
            }
            else
            {
                DrawStoneBackdrop(age);
                if (!stepped && age >= DuelSkillAnimation.StoneStomp)
                {
                    stomp = actor[13].position - origin;
                    stomp.y = .03f;
                    stepped = true;
                }
                if (stepped) DrawStoneBurst(stomp, age - DuelSkillAnimation.StoneStomp, 13, .57f, 77);
                if (hit) DrawStoneBurst(new Vector3(impact.x, .04f, impact.z), after, 38, 1.15f, 101);
            }
            lightStreaks.Upload();
            fragments.Upload();
            haze.Upload();
        }

        void DrawEmberBackdrop(float time)
        {
            for (int i = 0; i < 74; i++)
            {
                float p = Noise(i + 11), a = Noise(i + 71) * 6.28318f;
                float height = Mathf.Repeat(Noise(i + 4) * 4.2f + time * (.28f + p * .71f), 4.2f);
                Vector3 position = Polar(a + time * .04f) * (2.05f + Noise(i + 7) * 4.7f) +
                    Vector3.up * height;
                float fade = Mathf.Sin(Mathf.PI * height / 4.2f);
                Billboard(lightStreaks, position, .017f + p * .027f, .027f + p * .11f,
                    Tint(Color.Lerp(art.color, art.highlight, p), fade * (.19f + .70f * p)));
            }
            for (int i = 0; i < 6; i++)
            {
                Vector3 point = Polar(i * Mathf.PI / 3 + time * .03f) * 4.0f + Vector3.up * .88f;
                Billboard(lightStreaks, point, 2.3f, 1.34f, Tint(art.color, .032f));
            }
            for (int i = 0; i < forgeLamps.Length; i++)
            {
                Vector3 center = forgeLamps[i];
                float flicker = .73f + Mathf.Sin(time * 10 + i * 4.02f) * .17f;
                Billboard(lightStreaks, center + Vector3.up * .27f, .43f, .69f, Tint(art.color, flicker), 4);
                Billboard(lightStreaks, center + Vector3.up * .18f, .31f, .44f, Tint(art.highlight, flicker * .75f), 4);
                Billboard(lightStreaks, center + Vector3.up * .19f, 1.85f, 1.17f, Tint(art.color, flicker * .14f));
            }
        }

        void DrawEmberArcs(Vector3 source, Vector3 leftHand, Vector3 rightHand, float age)
        {
            float glow = Ramp(.19f, .86f, age) * (1 - Ramp(hitAt + .04f, hitAt + .50f, age));
            if (glow <= .001f) return;
            for (int strand = 0; strand < 3; strand++)
            {
                Vector3 from = default, oldSide = default;
                for (int i = 0; i <= 27; i++)
                {
                    float u = i / 27f;
                    float a = age * 4.2f + strand * 2.0944f + u * 2.72f;
                    float r = .50f + .42f * u + .20f * Mathf.Sin(age * 2.1f + strand);
                    Vector3 point = source + Polar(a) * r + Vector3.up * (u * .71f - .65f + .19f * Mathf.Sin(a));
                    Vector3 hand = strand == 0 ? leftHand : rightHand;
                    point = Vector3.Lerp(point, hand, Mathf.Pow(u, 3) * (strand < 2 ? .83f : .49f));
                    Vector3 side = Vector3.Cross(Polar(a + Mathf.PI * .5f) + .37f * Vector3.up,
                        (camera.transform.position - origin - point).normalized).normalized;
                    // Sin(PI) can round just below zero at the last vertex.
                    float envelope = Mathf.Pow(Mathf.Max(0f, Mathf.Sin(u * Mathf.PI)), .70f);
                    side *= (.065f + .085f * u) * envelope;
                    if (i > 0)
                    {
                        Color color = Tint(Color.Lerp(art.color, art.highlight, u * .82f), glow * (.26f + .57f * envelope));
                        lightStreaks.Quad(from - oldSide * 2.3f, from + oldSide * 2.3f, point + side * 2.3f, point - side * 2.3f,
                            Tint(art.color, glow * envelope * .22f), 2);
                        lightStreaks.Quad(from - oldSide, from + oldSide, point + side, point - side, color, 2);
                    }
                    from = point;
                    oldSide = side;
                }
            }
        }

        void DrawEmberBurst(float age)
        {
            if (age < 0 || age > 1.18f) return;
            float glow = Mathf.Exp(-age * 5.8f);
            Vector3 basePoint = new Vector3(impact.x, .06f, impact.z);
            float column = Ramp(0, .075f, age) * (1 - Ramp(.23f, .70f, age));
            Vector3 columnBase = basePoint + camera.transform.forward * .23f;
            for (int i = 0; i < 11; i++)
            {
                float spread = Noise(i + 4), height = (1.47f + 1.24f * spread) * Mathf.Lerp(.56f, 1, Ramp(0, .15f, age));
                Vector3 flame = columnBase + Polar(i * 2.40f + age * 1.6f) *
                    (.08f + spread * .39f + .18f * age) + Vector3.up * (height * .51f);
                Color hue = Color.Lerp(art.color, art.highlight, i / 12f);
                Billboard(lightStreaks, flame, .55f + spread * .73f, height, Tint(hue, column * (.22f + .22f * spread)), 4);
            }
            float flare = Ramp(.025f, .12f, age) * (1 - Ramp(.29f, .79f, age));
            for (int i = 0; i < 5; i++)
            {
                Vector3 flame = columnBase + facing * (.12f + age * .58f) +
                    Polar(i * 2.399f + age * 2.8f) * (.34f + .60f * age) +
                    Vector3.up * (1.06f + i * .22f + age * 1.22f);
                Billboard(lightStreaks, flame, .76f + .39f * age, 1.85f, Tint(i % 2 == 0 ? art.color : art.highlight, .44f * flare), 4);
            }
            Billboard(lightStreaks, basePoint + Vector3.up * .68f, 1.28f, 1.65f,
                Tint(Color.Lerp(art.highlight, Color.white, .35f), .79f * Mathf.Exp(-18 * age)));
            for (int i = 0; i < 82; i++)
            {
                float p = Noise(i + 67), q = Noise(i + 109);
                float a = p * 6.28318f + age * (1.8f + 2.4f * q);
                float radius = .08f + age * (.31f + 1.47f * p);
                float h = .14f + q * .47f + age * (.91f + 3.65f * q);
                Vector3 position = basePoint + Polar(a) * radius + Vector3.up * h + facing * (.39f * age);
                float fade = (1 - Ramp(.58f + p * .20f, 1.18f, age)) * (1 - q * .4f);
                Color hue = Color.Lerp(art.color, art.highlight, .23f + q * .71f);
                float width = .023f + .102f * p * glow;
                Billboard(lightStreaks, position, width, width * (1.9f + q * 3.1f), Tint(hue, fade * .90f));
            }
        }

        void DrawStoneBackdrop(float time)
        {
            for (int i = 0; i < 19; i++)
            {
                float a = Noise(i + 30) * 6.28318f + time * .06f;
                Vector3 point = Polar(a) * (2.5f + Noise(i + 165) * 4.9f);
                point.y = .36f + Noise(i + 11) * .69f;
                Billboard(haze, point, 2.8f, .42f + Noise(i + 2) * .52f, Tint(new Color(.12f, .24f, .31f), .18f));
            }
        }

        void DrawStoneBurst(Vector3 site, float age, int amount, float strength, int seed)
        {
            if (age < 0 || age > 1.15f) return;
            for (int i = 0; i < amount; i++)
            {
                float p = Noise(i + seed), q = Noise(i + seed + 77);
                Vector3 axis = Polar(p * 6.28318f);
                float lift = age * (1.13f + q * 2.58f) * strength - 4.3f * age * age;
                float travel = .13f + strength * (.43f + p * 2.16f) * age;
                float size = (.047f + q * .079f) * strength * (1 - Ramp(.48f, 1.10f, age));
                if (size <= .004f) continue;
                Vector3 center = site + axis * travel + Vector3.up * Mathf.Max(size * .45f, lift);
                if (alternateCut)
                {
                    float depth = Vector3.Dot(origin+center-camera.transform.position,camera.transform.forward);
                    size *= Mathf.SmoothStep(0,1,Mathf.InverseLerp(.50f,1.33f,depth));
                    if(size<.004f) continue;
                }
                Stone(fragments, center, new Vector3(size * 1.18f, size, size * .63f),
                    Quaternion.Euler(130 * age + p * 120, i * 29 + age * 299, age * 490 * q),
                    Color.Lerp(Slate, Dust, .28f + .47f * q), i + seed);
            }
            for (int i = 0; i < 22; i++)
            {
                float a = Noise(i + seed + 9) * 6.28318f;
                float p = Noise(i + seed + 53);
                Vector3 point = site + Polar(a) * (age * (1.05f + p * 1.03f) * strength) +
                    Vector3.up * (.10f + age * (.37f + p * .42f)) * strength;
                Billboard(haze, point, (.30f + age * 1.18f) * strength, (.19f + age * .61f) * strength,
                    Tint(Dust, (.21f + p * .14f) * (1 - Ramp(.13f, 1.14f, age))));
            }
            if (strength > 1)
            {
                Billboard(lightStreaks, site + Vector3.up * .28f, .92f, .65f, Tint(art.highlight, .6f * Mathf.Exp(-age * 21)));
            }
        }

        void Stone(Batch batch, Vector3 center, Vector3 size, Quaternion rotation, Color color, int seed)
        {
            for (int i = 0; i < 5; i++)
            {
                Vector3 dir = Polar(i * 6.28318f / 5);
                float r = .78f + .36f * Noise(seed + i);
                rockCorners[i] = center + rotation * Vector3.Scale(dir * r + Vector3.down * (.58f + Noise(i + seed + 7) * .35f), size);
                rockCorners[i + 5] = center + rotation * Vector3.Scale(dir * (r * .71f) + Vector3.up * (.53f + Noise(i + seed + 23) * .4f), size);
            }
            Vector3 top = center + rotation * Vector3.up * (size.y * .75f);
            for (int i = 0; i < 5; i++)
            {
                int j = (i + 1) % 5;
                Color shade = color * (.71f + .30f * Noise(i + seed + 36));
                batch.Quad(rockCorners[i], rockCorners[j], rockCorners[j + 5], rockCorners[i + 5], shade);
                batch.Triangle(rockCorners[i + 5], rockCorners[j + 5], top, color * (1.11f + .15f * Noise(i + seed)));
            }
        }

        void Billboard(Batch batch, Vector3 point, float width, float height, Color tint, float shape = 0)
        {
            Vector3 horizontal = camera.transform.right * (width * .5f);
            Vector3 vertical = camera.transform.up * (height * .5f);
            batch.Quad(point - horizontal - vertical, point + horizontal - vertical,
                point + horizontal + vertical, point - horizontal + vertical, tint, shape);
        }

        public void End()
        {
            if (camera != null)
            {
                camera.cullingMask = oldMask;
                camera.backgroundColor = oldBackground;
                camera.clearFlags = oldClear;
            }
            camera = null;
            if (audio != null) audio.Stop();
            if (root != null) root.SetActive(false);
        }

        public void Dispose()
        {
            End();
            if (ground == null) return;
            foreach (var item in new[] { floor, set, fragments, lightStreaks, haze, skyBox }) item.Dispose();
            foreach (var item in new[] { ground, rock, ion, mist, sky }) UnityEngine.Object.Destroy(item);
            UnityEngine.Object.Destroy(root);
        }

        Vector4 FootPlacement(Transform[] bones)
        {
            Vector3 left = Vector3.Lerp(bones[13].position, bones[14].position, .49f) - origin;
            Vector3 right = Vector3.Lerp(bones[17].position, bones[18].position, .49f) - origin;
            return new Vector4(left.x, left.z, right.x, right.z);
        }

        float FootShadow(HumanoidReplay actor, int side)
        {
            float floor = actor.SoleContact?.SoleHeight(side) ?? (actor.Bones[13 + 4 * side].position.y - .073f);
            return 1 - Mathf.Clamp01((floor - origin.y) * 2.25f);
        }
        static float LowestSole(HumanoidReplay actor) => actor.SoleContact?.LowestSole() ?? 0;
        static Vector3 Polar(float angle) => new Vector3(Mathf.Cos(angle), 0, Mathf.Sin(angle));
        static float Noise(int seed) => Mathf.Repeat(Mathf.Sin(seed * 141.87f + 9.21f) * 29274.08f, 1);
        static float Ramp(float start, float end, float value) => Mathf.SmoothStep(0, 1, Mathf.InverseLerp(start, end, value));
        static Color Tint(Color color, float alpha) => new Color(color.r, color.g, color.b, alpha);

        sealed class Batch : IDisposable
        {
            static readonly Vector2[] puffRim = MakePuffRim();
            readonly MeshRenderer renderer;
            public bool Visible { set => renderer.enabled = value; }
            readonly Mesh mesh;
            readonly Vector3[] positions;
            readonly Vector3[] normals;
            readonly Color[] colors;
            readonly Vector2[] uv;
            readonly int[] indices;
            int vertices, faces;

            public Batch(Transform parent, string name, Material material, int vertexLimit, int indexLimit)
            {
                positions = new Vector3[vertexLimit];
                normals = new Vector3[vertexLimit];
                colors = new Color[vertexLimit];
                uv = new Vector2[vertexLimit];
                indices = new int[indexLimit];
                mesh = new Mesh { name = name };
                mesh.MarkDynamic();
                var item = new GameObject(name) { layer = Layer };
                item.transform.SetParent(parent, false);
                item.AddComponent<MeshFilter>().sharedMesh = mesh;
                renderer = item.AddComponent<MeshRenderer>();
                renderer.sharedMaterial = material;
                renderer.shadowCastingMode = ShadowCastingMode.Off;
                renderer.receiveShadows = false;
            }

            public void Begin() { vertices = faces = 0; }

            static Vector2[] MakePuffRim()
            {
                var rim = new Vector2[9];
                for (int i = 0; i < rim.Length; i++)
                {
                    float angle = i * (2 * Mathf.PI / rim.Length);
                    rim[i] = new Vector2(Mathf.Cos(angle), Mathf.Sin(angle));
                }
                return rim;
            }

            public void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Color tint, float u = 0)
            {
                if (vertices + 4 > positions.Length || faces + 6 > indices.Length) return;
                int first = vertices;
                Vector3 normal = Vector3.Cross(b - a, c - a).normalized;
                Add(a, normal, tint, u, 0);
                Add(b, normal, tint, u + 1, 0);
                Add(c, normal, tint, u + 1, 1);
                Add(d, normal, tint, u, 1);
                Indices(first, first + 1, first + 2);
                Indices(first, first + 2, first + 3);
            }

            public void SoftPuff(Vector3 center, Vector3 horizontal, Vector3 vertical, Color tint)
            {
                int lobes = puffRim.Length;
                if (vertices + lobes + 1 > positions.Length || faces + lobes * 3 > indices.Length) return;
                int first = vertices;
                Vector3 normal = Vector3.Cross(horizontal, vertical).normalized;
                Add(center, normal, tint, 16.5f, .5f);
                tint.a = 0;
                for (int i = 0; i < lobes; i++)
                {
                    float x = puffRim[i].x, y = puffRim[i].y;
                    Add(center + x * horizontal + y * vertical, normal, tint, 16.5f + .5f * x, .5f + .5f * y);
                    Indices(first, first + 1 + i, first + 1 + (i + 1) % lobes);
                }
            }

            public void Triangle(Vector3 a, Vector3 b, Vector3 c, Color tint)
            {
                if (vertices + 3 > positions.Length || faces + 3 > indices.Length) return;
                int first = vertices;
                Vector3 normal = Vector3.Cross(b - a, c - a).normalized;
                Add(a, normal, tint, 0, 0);
                Add(b, normal, tint, 0, 0);
                Add(c, normal, tint, 0, 0);
                Indices(first, first + 1, first + 2);
            }

            void Add(Vector3 position, Vector3 normal, Color color, float u, float v)
            {
                positions[vertices] = position;
                normals[vertices] = normal;
                colors[vertices] = color;
                uv[vertices++] = new Vector2(u, v);
            }

            void Indices(int a, int b, int c)
            {
                indices[faces++] = a;
                indices[faces++] = b;
                indices[faces++] = c;
            }

            public void Upload()
            {
                // The preceding frame's indices can still reference the vertices that are about to disappear.
                if (vertices < mesh.vertexCount) mesh.Clear();
                mesh.SetVertices(positions, 0, vertices, MeshUpdateFlags.DontRecalculateBounds);
                mesh.SetNormals(normals, 0, vertices);
                mesh.SetColors(colors, 0, vertices);
                mesh.SetUVs(0, uv, 0, vertices);
                mesh.SetIndices(indices, 0, faces, MeshTopology.Triangles, 0, false);
                mesh.bounds = new Bounds(Vector3.zero, new Vector3(40, 21, 40));
            }

            public void Dispose() => UnityEngine.Object.Destroy(mesh);
        }
    }
}
